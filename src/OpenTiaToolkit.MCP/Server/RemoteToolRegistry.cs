using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using OpenTiaToolkit.Application.Execution;
using OpenTiaToolkit.Contracts.Commands;
using OpenTiaToolkit.Contracts.Outcomes;
using OpenTiaToolkit.Contracts.Protocol;

namespace OpenTiaToolkit.MCP.Server;

public sealed class ToolRegistry : IDisposable
{
    private const string ApplyAlarmTool = "apply-unified-discrete-alarms";
    private const string HardwareImportTool = "import-hardware-declaration";
    private const string ListTagsTool = "list-hmi-tags";
    private static readonly HashSet<string> InfrastructureToolNames =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "operation-status",
            "cancel-operation",
            "reset-session"
        };
    private static readonly Regex KebabCaseName =
        new Regex("^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant);

    private readonly Func<IToolSession> _startSession;
    private readonly McpRuntimeOptions _options;
    private readonly ILogger<ToolRegistry> _logger;
    private readonly McpFileAccessPolicy _filePolicy;
    private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
    private readonly object _sync = new object();
    private IToolSession _session;
    private Dictionary<string, CommandDescriptor> _commands;
    private OperationSnapshot? _active;
    private CancellationTokenSource? _activeCancellation;

    public ToolRegistry(string workerPath, string auditPath, McpRuntimeOptions options, ILogger<ToolRegistry> logger)
        : this(
            () => WorkerToolSession.Start(workerPath, auditPath),
            options,
            logger)
    {
    }

    internal ToolRegistry(
        Func<IToolSession> startSession,
        McpRuntimeOptions options,
        ILogger<ToolRegistry> logger)
    {
        _startSession = startSession ?? throw new ArgumentNullException(nameof(startSession));
        _options = options;
        _logger = logger;
        _filePolicy = new McpFileAccessPolicy(options);
        IToolSession session = StartSession();
        try
        {
            _commands = CreateCommandMap(session.Commands);
            _session = session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    internal IReadOnlyCollection<string> CommandNames => _commands.Keys;

    internal IReadOnlyCollection<CommandDescriptor> CommandDescriptors =>
        _commands.Values.ToArray();

    public List<Tool> ListTools()
    {
        var tools = _commands.Values.Select(ToTool).ToList();
        tools.Add(BuiltIn("operation-status", "Reports the active isolated worker operation."));
        tools.Add(BuiltIn("cancel-operation", "Requests a cooperative stop for list-hmi-tags and import-hardware-declaration. Other active commands terminate and replace their worker."));
        tools.Add(BuiltIn("reset-session", "Replaces the isolated V21 worker and its Siemens session."));
        return tools.OrderBy(tool => tool.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async ValueTask<CallToolResult> CallToolAsync(
        string? toolName,
        IReadOnlyDictionary<string, JsonElement>? arguments,
        CancellationToken cancellationToken,
        Func<TagScanProgress, Task>? reportTagProgress = null)
    {
        if (string.IsNullOrWhiteSpace(toolName))
            throw new McpProtocolException("Tool name is required.", McpErrorCode.InvalidParams);
        if (string.Equals(toolName, "operation-status", StringComparison.OrdinalIgnoreCase))
            return Result(StatusOutcome());
        if (string.Equals(toolName, "cancel-operation", StringComparison.OrdinalIgnoreCase))
            return await CancelAsync().ConfigureAwait(false);
        if (string.Equals(toolName, "reset-session", StringComparison.OrdinalIgnoreCase))
            return await ResetAsync(cancellationToken).ConfigureAwait(false);
        if (!_commands.TryGetValue(toolName!, out CommandDescriptor descriptor))
            throw new McpProtocolException($"Tool '{toolName}' not found.", McpErrorCode.InvalidParams);

        if (CommandFilePolicy.RequiresWorkerEnforcement(descriptor.Name) && !descriptor.EnforcesResolvedFilePolicy)
            return Result(Failure("This operation requires a V21 worker that enforces the MCP file policy on resolved paths.", ErrorCode.PolicyDenied));

        string? fileError = _filePolicy.Validate(descriptor, arguments);
        if (fileError != null) return Result(Failure(fileError, ErrorCode.PolicyDenied));
        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return Result(Failure("Another TIA worker operation is active.", ErrorCode.Conflict));

        var operation = new OperationSnapshot
        {
            Id = Guid.NewGuid().ToString("N"),
            ToolName = toolName!,
            StartedAtUtc = DateTimeOffset.UtcNow
        };
        using var operationCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_sync)
        {
            _active = operation;
            _activeCancellation = operationCancellation;
        }
        try
        {
            var invocation = new CommandInvocation
            {
                CorrelationId = operation.Id,
                CommandName = toolName!,
                Arguments = arguments ?? new Dictionary<string, JsonElement>(),
                FilePolicy = _filePolicy.Settings
            };
            if (operation.IsTagScan)
            {
                invocation.ReportTagProgress = progress =>
                {
                    lock (_sync) operation.TagProgress = progress;
                    return reportTagProgress?.Invoke(progress) ?? Task.CompletedTask;
                };
            }
            Action<WorkerMilestone>? reportMilestone = null;
            if (string.Equals(toolName, ApplyAlarmTool, StringComparison.OrdinalIgnoreCase))
            {
                reportMilestone = milestone =>
                {
                    lock (_sync) operation.TransactionMilestone = milestone;
                };
            }
            IToolSession executingSession = _session;
            Task<CommandOutcome> execution =
                executingSession.ExecuteAsync(invocation, operationCancellation.Token, reportMilestone);
            if (_options.ToolTimeout.HasValue)
            {
                Task completed = await Task.WhenAny(execution, Task.Delay(_options.ToolTimeout.Value)).ConfigureAwait(false);
                if (completed != execution)
                {
                    lock (_sync)
                    {
                        operation.TimedOut = true;
                        operation.CancelRequested = true;
                    }
                    TryCancel(operationCancellation);
                    // A synchronous Siemens import can outlast the timeout. Keep the pipe and gate
                    // until rollback or commit is known, including a late cancellation after commit.
                    if (string.Equals(toolName, HardwareImportTool, StringComparison.OrdinalIgnoreCase))
                        return Result(await execution.ConfigureAwait(false));
                    var message = $"Tool '{toolName}' exceeded {_options.ToolTimeout.Value.TotalSeconds:0.###} seconds.";
                    if (operation.IsTagScan &&
                        await Task.WhenAny(execution, Task.Delay(_options.SessionResetGracePeriod)).ConfigureAwait(false) == execution)
                    {
                        try
                        {
                            var completedScan = await execution.ConfigureAwait(false);
                            if (completedScan.Error?.Code != ErrorCode.Cancelled) return Result(completedScan);
                        }
                        catch (OperationCanceledException) { }
                        return Result(InterruptedOutcome(operation, message + " The scan stopped and the session was preserved.", ErrorCode.TimedOut));
                    }
                    try
                    {
                        ReplaceWorker(force: true);
                        message += " Its isolated worker was terminated and replaced.";
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to replace the timed-out worker for {ToolName}.", toolName);
                        try { executingSession.Terminate(); }
                        catch (Exception terminationError)
                        {
                            _logger.LogError(terminationError, "Failed to terminate the timed-out worker for {ToolName}.", toolName);
                        }
                        message += " Worker recovery failed. Reset the session before issuing another command.";
                    }
                    return Result(InterruptedOutcome(operation, message, ErrorCode.TimedOut));
                }
            }

            return Result(await execution.ConfigureAwait(false),
                includeCaptureImage: string.Equals(toolName, "capture-hmi-screen", StringComparison.OrdinalIgnoreCase));
        }
        catch (OperationCanceledException)
        {
            return Result(Failure($"Tool '{toolName}' was cancelled.", ErrorCode.Cancelled, operation.Id));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Remote MCP tool {ToolName} failed.", toolName);
            return Result(Failure(ex.InnerException?.Message ?? ex.Message, ErrorCode.WorkerUnavailable, operation.Id));
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_active, operation))
                    _active = null;
                if (ReferenceEquals(_activeCancellation, operationCancellation))
                    _activeCancellation = null;
            }
            _gate.Release();
        }
    }

    private async ValueTask<CallToolResult> CancelAsync()
    {
        OperationSnapshot? active;
        CancellationTokenSource? activeCancellation;
        lock (_sync)
        {
            active = _active;
            activeCancellation = _activeCancellation;
            if (active != null) active.CancelRequested = true;
        }
        if (active == null) return Result(Success("No operation is active."));
        TryCancel(activeCancellation);
        if (string.Equals(active.ToolName, HardwareImportTool, StringComparison.OrdinalIgnoreCase))
            return Result(Success("Requested cancellation at the next hardware import checkpoint. Wait for the final transaction status."));
        if (active.IsTagScan)
            return Result(Success("Requested cancellation of list-hmi-tags at the next scan checkpoint. Wait for the active call to finish."));
        ReplaceWorker(force: true);
        await Task.Yield();
        return Result(Success($"Terminated the isolated worker running '{active.ToolName}'."));
    }

    private async ValueTask<CallToolResult> ResetAsync(CancellationToken cancellationToken)
    {
        OperationSnapshot? active;
        CancellationTokenSource? activeCancellation;
        lock (_sync)
        {
            active = _active;
            activeCancellation = _activeCancellation;
            if (active != null) active.CancelRequested = true;
        }
        TryCancel(activeCancellation);

        bool entered = await _gate.WaitAsync(
            _options.SessionResetGracePeriod,
            cancellationToken).ConfigureAwait(false);
        if (!entered)
        {
            return Result(Failure(
                $"The active operation did not quiesce within {_options.SessionResetGracePeriod.TotalSeconds:0.###} seconds; reset left the worker and TIA attachment intact.",
                ErrorCode.Conflict,
                active?.Id));
        }

        try
        {
            ReplaceWorker(force: false);
            return Result(Success("The isolated V21 worker and Siemens session were replaced."));
        }
        finally { _gate.Release(); }
    }

    private static void TryCancel(CancellationTokenSource? cancellation)
    {
        if (cancellation == null) return;
        try { cancellation.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private void ReplaceWorker(bool force)
    {
        IToolSession replacement = _session is WorkerToolSession worker ? worker.Restart() : StartSession();
        Dictionary<string, CommandDescriptor> replacementCommands;
        try
        {
            replacementCommands = CreateCommandMap(replacement.Commands);
        }
        catch
        {
            replacement.Dispose();
            throw;
        }

        IToolSession old;
        lock (_sync)
        {
            old = _session;
            _session = replacement;
            _commands = replacementCommands;
        }
        if (force) old.Terminate(); else old.Dispose();
    }

    private IToolSession StartSession() => _startSession();

    private static Dictionary<string, CommandDescriptor> CreateCommandMap(
        IReadOnlyList<CommandDescriptor> commands)
    {
        foreach (CommandDescriptor command in commands)
        {
            if (!KebabCaseName.IsMatch(command.Name))
            {
                throw new InvalidOperationException(
                    $"Runtime command name '{command.Name}' is not kebab-case.");
            }

            string? invalidParameter = command.Parameters
                .Select(parameter => parameter.Name)
                .FirstOrDefault(name => !KebabCaseName.IsMatch(name));
            if (invalidParameter != null)
            {
                throw new InvalidOperationException(
                    $"Runtime command '{command.Name}' parameter '{invalidParameter}' is not kebab-case.");
            }
        }

        var map = commands.ToDictionary(
            command => command.Name,
            StringComparer.OrdinalIgnoreCase);
        string? collision = map.Keys.FirstOrDefault(InfrastructureToolNames.Contains);
        if (collision != null)
        {
            throw new InvalidOperationException(
                $"Runtime command '{collision}' collides with an MCP infrastructure tool.");
        }

        return map;
    }

    private CommandOutcome StatusOutcome()
    {
        lock (_sync)
        {
            return new CommandOutcome
            {
                CorrelationId = _active?.Id ?? Guid.NewGuid().ToString("N"),
                Success = true,
                Message = _active == null ? "No operation is active." : $"'{_active.ToolName}' is active.",
                Data = JsonSerializer.SerializeToElement(_active),
                StartedAtUtc = DateTimeOffset.UtcNow,
                CompletedAtUtc = DateTimeOffset.UtcNow
            };
        }
    }

    private CommandOutcome InterruptedOutcome(OperationSnapshot operation, string message, ErrorCode code)
    {
        if (!string.Equals(operation.ToolName, ApplyAlarmTool, StringComparison.OrdinalIgnoreCase))
            return Failure(message, code, operation.Id);

        string transactionStatus;
        lock (_sync) transactionStatus = operation.TransactionStatus!;
        message += transactionStatus switch
        {
            "committed" => " TIA confirmed the alarm transaction committed. Readback is unconfirmed. Inspect the current project state before retrying.",
            "rolled-back" => " TIA completed the dry-run rollback. Readback is unconfirmed.",
            _ => " The alarm transaction outcome is unknown. Inspect the current project state before retrying."
        };
        var outcome = Failure(message, code, operation.Id);
        outcome.Data = JsonSerializer.SerializeToElement(new { transactionStatus, readbackStatus = "unconfirmed" });
        return outcome;
    }

    private static Tool ToTool(CommandDescriptor descriptor)
    {
        var properties = new Dictionary<string, object?>();
        var required = new List<string>();
        foreach (CommandParameterContract parameter in descriptor.Parameters)
        {
            var parameterSchema = new Dictionary<string, object?>
            {
                ["type"] = JsonType(parameter.Kind),
                ["description"] = parameter.Description
            };
            if (parameter.Kind == CommandParameterKind.StringArray)
                parameterSchema["items"] = new Dictionary<string, object?> { ["type"] = "string" };
            else if (parameter.Kind == CommandParameterKind.ObjectArray)
                parameterSchema["items"] = new Dictionary<string, object?> { ["type"] = "object" };
            if (parameter.DefaultValue.HasValue)
                parameterSchema["default"] = parameter.DefaultValue.Value;
            properties[parameter.Name] = parameterSchema;
            if (parameter.Required) required.Add(parameter.Name);
        }
        var schema = new Dictionary<string, object?>
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = properties
        };
        if (required.Count > 0) schema["required"] = required;
        return new Tool { Name = descriptor.Name, Description = descriptor.Description, InputSchema = JsonSerializer.SerializeToElement(schema) };
    }

    private static string JsonType(CommandParameterKind kind) => kind switch
    {
        CommandParameterKind.Integer => "integer",
        CommandParameterKind.Boolean => "boolean",
        CommandParameterKind.StringArray or CommandParameterKind.ObjectArray => "array",
        CommandParameterKind.Object => "object",
        _ => "string"
    };

    private static Tool BuiltIn(string name, string description) => new Tool
    {
        Name = name,
        Description = description,
        InputSchema = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            additionalProperties = false,
            properties = new Dictionary<string, object?>()
        })
    };

    private CallToolResult Result(CommandOutcome outcome, bool includeCaptureImage = false)
    {
        JsonElement? data = outcome.Data;
        if (data.HasValue && Encoding.UTF8.GetByteCount(data.Value.GetRawText()) > 512 * 1024)
        {
            string directory = Path.Combine(Path.GetTempPath(), "OpenTiaToolkit", "CommandArtifacts");
            Directory.CreateDirectory(directory);
            string outputPath = Path.Combine(directory, "mcp-result-" + outcome.CorrelationId + ".json");
            File.WriteAllText(outputPath, data.Value.GetRawText(), new UTF8Encoding(false));
            data = JsonSerializer.SerializeToElement(new
            {
                outputPath,
                format = "json",
                dataKind = "worker-command-result",
                bytesWritten = new FileInfo(outputPath).Length,
                inlineOutputSuppressed = true,
                reason = "The typed IPC result exceeded the 512 KiB MCP inline limit."
            });
        }

        JsonElement structured = JsonSerializer.SerializeToElement(new
        {
            success = outcome.Success,
            message = outcome.Message,
            error = outcome.Error,
            data,
            correlationId = outcome.CorrelationId
        }, ContractJson.CreateOptions());
        var content = new List<ContentBlock>
        {
            new TextContentBlock
            {
                Text = JsonSerializer.Serialize(structured, new JsonSerializerOptions { WriteIndented = true })
            }
        };
        if (includeCaptureImage && outcome.Success && data.HasValue)
            AppendCaptureImage(content, data.Value);
        return new CallToolResult { IsError = !outcome.Success, StructuredContent = structured, Content = content };
    }

    private void AppendCaptureImage(List<ContentBlock> content, JsonElement artifact)
    {
        const int maxInlineImageBytes = 2 * 1024 * 1024;
        if (!artifact.TryGetProperty("DataKind", out var kind) || kind.GetString() != "unified-hmi-editor-capture" ||
            !artifact.TryGetProperty("OutputPath", out var path) || string.IsNullOrWhiteSpace(path.GetString()) ||
            !artifact.TryGetProperty("BytesWritten", out var length) || !length.TryGetInt32(out var bytes) ||
            bytes < 24 || bytes > maxInlineImageBytes)
            return;

        try
        {
            using var stream = File.Open(path.GetString()!, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length != bytes) return;
            using var image = new MemoryStream(bytes);
            stream.CopyTo(image);
            var png = image.ToArray();
            if (png.Length == bytes && png[0] == 137 && png[1] == 80 && png[2] == 78 && png[3] == 71)
                content.Add(ImageContentBlock.FromBytes(png, "image/png"));
        }
        catch (IOException ex)
        {
            _logger.LogDebug(ex, "HMI capture PNG could not be included inline.");
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogDebug(ex, "HMI capture PNG could not be included inline.");
        }
    }

    private static CommandOutcome Success(string message) => new CommandOutcome
    {
        CorrelationId = Guid.NewGuid().ToString("N"),
        Success = true,
        Message = message,
        StartedAtUtc = DateTimeOffset.UtcNow,
        CompletedAtUtc = DateTimeOffset.UtcNow
    };

    private static CommandOutcome Failure(string message, ErrorCode code, string? correlationId = null) => new CommandOutcome
    {
        CorrelationId = correlationId ?? Guid.NewGuid().ToString("N"),
        Success = false,
        Message = message,
        Error = new ErrorDetail { Code = code, Message = message },
        StartedAtUtc = DateTimeOffset.UtcNow,
        CompletedAtUtc = DateTimeOffset.UtcNow
    };

    public void Dispose()
    {
        _session.Dispose();
        _gate.Dispose();
    }

    private sealed class OperationSnapshot
    {
        public string Id { get; set; } = string.Empty;
        public string ToolName { get; set; } = string.Empty;
        public DateTimeOffset StartedAtUtc { get; set; }
        public bool CancelRequested { get; set; }
        public bool TimedOut { get; set; }
        internal bool IsTagScan => string.Equals(ToolName, ListTagsTool, StringComparison.OrdinalIgnoreCase);
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public TagScanProgress? TagProgress { get; set; }
        internal WorkerMilestone? TransactionMilestone { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? TransactionStatus => TransactionMilestone switch
        {
            WorkerMilestone.AlarmTransactionCommitted => "committed",
            WorkerMilestone.AlarmTransactionRolledBack => "rolled-back",
            _ => string.Equals(ToolName, ApplyAlarmTool, StringComparison.OrdinalIgnoreCase) ? "unknown" : null
        };
    }
}
