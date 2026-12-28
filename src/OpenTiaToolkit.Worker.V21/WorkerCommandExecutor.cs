using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Contracts.Commands;
using OpenTiaToolkit.Contracts.Outcomes;
using OpenTiaToolkit.Contracts.Protocol;
using OpenTiaToolkit.Application.Execution;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Commands;
using OpenTiaToolkit.Core.Models;
using OpenTiaToolkit.Core.Services;

namespace OpenTiaToolkit.Worker.V21;

internal sealed class WorkerCommandExecutor
{
    private readonly IReadOnlyDictionary<string, ICommand> _commands;
    private readonly ILogger<WorkerCommandExecutor> _logger;
    private readonly AsyncLocal<ResolvedFileAccessPolicy?> _filePolicy = new();

    public WorkerCommandExecutor(IEnumerable<ICommand> commands, ILogger<WorkerCommandExecutor> logger)
    {
        _commands = commands.ToDictionary(command => command.Name, StringComparer.OrdinalIgnoreCase);
        _logger = logger;
    }

    public CommandDescriptor[] GetCatalog()
    {
        return _commands.Values
            .Select(CommandContractMapper.ToDescriptor)
            .OrderBy(command => command.Category, StringComparer.OrdinalIgnoreCase)
            .ThenBy(command => command.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public Task<CommandOutcome> ExecuteAsync(CommandInvocation invocation) => ExecuteAsync(invocation, null);

    public async Task<CommandOutcome> ExecuteAsync(CommandInvocation invocation, Action<WorkerMilestone>? reportMilestone,
        CommandExecutionContext? context = null)
    {
        DateTimeOffset started = DateTimeOffset.UtcNow;
        if (!_commands.TryGetValue(invocation.CommandName, out ICommand command))
        {
            return Failure(invocation, started, ErrorCode.NotFound, $"Unknown command '{invocation.CommandName}'.");
        }

        var inheritedPolicy = _filePolicy.Value;
        try
        {
            ApplyFailureInjection("before-execute");
            var values = invocation.Arguments.ToDictionary(
                pair => pair.Key,
                pair => (object?)pair.Value.Clone(),
                StringComparer.OrdinalIgnoreCase);
            var args = new CommandArgs(values);
            // A blueprint's nested invocations inherit the policy supplied by the host.
            var policy = inheritedPolicy ?? (invocation.FilePolicy == null ? null : new ResolvedFileAccessPolicy(invocation.FilePolicy));
            _filePolicy.Value = policy;
            if (policy != null)
                args.RequireResolvedFileAccess = policy.Require;
            if (reportMilestone != null)
            {
                args.ReportAlarmTransactionCompleted = committed =>
                {
                    reportMilestone(committed
                        ? WorkerMilestone.AlarmTransactionCommitted
                        : WorkerMilestone.AlarmTransactionRolledBack);
                    ApplyFailureInjection("after-alarm-transaction");
                };
            }
            CommandResult result = context != null && command is IContextualCommand contextual
                ? await contextual.ExecuteAsync(args, _logger, context).ConfigureAwait(false)
                : await command.ExecuteAsync(args, _logger).ConfigureAwait(false);
            var outcome = new CommandOutcome
            {
                CorrelationId = invocation.CorrelationId,
                Success = result.Success,
                Message = result.Message,
                Data = SerializeData(result.Data, invocation),
                Error = result.Success ? null : new ErrorDetail
                {
                    Code = result.FailureException is FilePolicyDeniedException ? ErrorCode.PolicyDenied :
                        result.FailureException is EngineeringSessionUnavailableException ? ErrorCode.NotConnected :
                        result.IsValidationFailure ? ErrorCode.ValidationFailed : ClassifyError(result.Message),
                    Message = result.Error ?? result.Message,
                    Metadata = FailureMetadata(result)
                },
                StartedAtUtc = started,
                CompletedAtUtc = DateTimeOffset.UtcNow
            };
            ApplyFailureInjection("after-execute");
            return outcome;
        }
        catch (OperationCanceledException) when (context?.CancellationToken.IsCancellationRequested == true)
        {
            return Failure(invocation, started, ErrorCode.Cancelled, "Tag scan cancelled. No partial results were written.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Worker command {CommandName} failed.", invocation.CommandName);
            var outcome = Failure(invocation, started, ex is FilePolicyDeniedException ? ErrorCode.PolicyDenied :
                ex is EngineeringSessionUnavailableException ? ErrorCode.NotConnected : ErrorCode.InternalError, ex.InnerException?.Message ?? ex.Message);
            if (ex is EngineeringSessionUnavailableException)
                outcome.Error!.Metadata = new Dictionary<string, string> { ["recoveryRequired"] = "true", ["exceptionType"] = ex.GetType().FullName! };
            return outcome;
        }
        finally
        {
            _filePolicy.Value = inheritedPolicy;
        }
    }

    private static IReadOnlyDictionary<string, string> FailureMetadata(CommandResult result)
    {
        var metadata = new Dictionary<string, string>();
        if (result.FailureException != null) metadata["exceptionType"] = result.FailureException.GetType().FullName!;
        if (result.Data is HardwarePatchResult patch && patch.FailureType != null)
            metadata["exceptionType"] = patch.FailureType;
        if (result.FailureException is EngineeringSessionUnavailableException || result.Data is HardwarePatchResult { RecoveryRequired: true })
            metadata["recoveryRequired"] = "true";
        return metadata;
    }

    private static JsonElement? SerializeData(object? data, CommandInvocation invocation)
    {
        if (data == null) return null;
        JsonElement serialized = JsonSerializer.SerializeToElement(data);
        if (!invocation.Arguments.TryGetValue("page-size", out JsonElement pageSizeElement) ||
            !pageSizeElement.TryGetInt32(out int pageSize))
            return serialized;
        if (pageSize < 1 || pageSize > 1000)
            throw new ArgumentOutOfRangeException("page-size", "Page size must be between 1 and 1000.");
        if (serialized.ValueKind != JsonValueKind.Array) return serialized;

        int offset = 0;
        if (invocation.Arguments.TryGetValue("continuation-token", out JsonElement tokenElement) &&
            tokenElement.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(tokenElement.GetString()))
        {
            string decoded = Encoding.UTF8.GetString(Convert.FromBase64String(tokenElement.GetString()!));
            if (!int.TryParse(decoded, out offset) || offset < 0)
                throw new FormatException("The continuation token is invalid.");
        }

        JsonElement[] all = serialized.EnumerateArray().Select(item => item.Clone()).ToArray();
        JsonElement[] items = all.Skip(offset).Take(pageSize).ToArray();
        int nextOffset = offset + items.Length;
        string? next = nextOffset < all.Length
            ? Convert.ToBase64String(Encoding.UTF8.GetBytes(nextOffset.ToString()))
            : null;
        return JsonSerializer.SerializeToElement(new
        {
            items,
            continuationToken = next,
            hasMore = next != null,
            totalCount = all.Length
        });
    }

    private static void ApplyFailureInjection(string stage)
    {
        string? configured = Environment.GetEnvironmentVariable("OPEN_TIA_WORKER_FAILURE_INJECTION");
        if (string.IsNullOrWhiteSpace(configured)) return;
        if (string.Equals(configured, "crash:" + stage, StringComparison.OrdinalIgnoreCase))
            Environment.FailFast("Injected V21 worker crash at " + stage + ".");
        if (string.Equals(configured, "throw:" + stage, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Injected V21 worker failure at " + stage + ".");
        string stageDelayPrefix = "delay:" + stage + ":";
        string delayPrefix = configured.StartsWith(stageDelayPrefix, StringComparison.OrdinalIgnoreCase)
            ? stageDelayPrefix : "delay:";
        if (configured.StartsWith(delayPrefix, StringComparison.OrdinalIgnoreCase) &&
            (delayPrefix != "delay:" || stage != "after-alarm-transaction") &&
            int.TryParse(configured.Substring(delayPrefix.Length), out int milliseconds) && milliseconds > 0)
            System.Threading.Thread.Sleep(milliseconds);
    }

    private static ErrorCode ClassifyError(string message)
    {
        if (message.IndexOf("cancel", StringComparison.OrdinalIgnoreCase) >= 0) return ErrorCode.Cancelled;
        if (message.IndexOf("not connected", StringComparison.OrdinalIgnoreCase) >= 0) return ErrorCode.NotConnected;
        if (message.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0) return ErrorCode.NotFound;
        if (message.IndexOf("partial", StringComparison.OrdinalIgnoreCase) >= 0) return ErrorCode.PartialFailure;
        if (message.IndexOf("validation", StringComparison.OrdinalIgnoreCase) >= 0) return ErrorCode.ValidationFailed;
        if (message.IndexOf("required", StringComparison.OrdinalIgnoreCase) >= 0) return ErrorCode.ValidationFailed;
        return ErrorCode.SiemensRejected;
    }

    private static CommandOutcome Failure(CommandInvocation invocation, DateTimeOffset started, ErrorCode code, string message)
    {
        return new CommandOutcome
        {
            CorrelationId = invocation.CorrelationId,
            Success = false,
            Message = message,
            Error = new ErrorDetail { Code = code, Message = message },
            StartedAtUtc = started,
            CompletedAtUtc = DateTimeOffset.UtcNow
        };
    }
}
