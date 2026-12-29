using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenTiaToolkit.Core.Commands;
using OpenTiaToolkit.Contracts.Outcomes;
using OpenTiaToolkit.Contracts.Protocol;

namespace OpenTiaToolkit.Worker.V21;

internal sealed class WorkerServer
{
    private static readonly JsonSerializerOptions JsonOptions = ContractJson.CreateOptions();

    private readonly string _pipeName;
    private readonly WorkerCommandExecutor _executor;

    public WorkerServer(string pipeName, WorkerCommandExecutor executor)
    {
        _pipeName = pipeName;
        _executor = executor;
    }

    public async Task RunAsync()
    {
        using (var pipe = new NamedPipeServerStream(
            _pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous))
        {
            await pipe.WaitForConnectionAsync().ConfigureAwait(false);
            using (var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, leaveOpen: true))
            using (var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true })
            {
                bool shutdown = false;
                while (!shutdown && pipe.IsConnected)
                {
                    string? line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (line == null) break;

                    WorkerResponse response;
                    try
                    {
                        if (Encoding.UTF8.GetByteCount(line) > ProtocolConstants.DefaultMaxMessageBytes)
                        {
                            throw new InvalidDataException("Worker IPC request exceeded the maximum message size.");
                        }

                        WorkerRequest request = JsonSerializer.Deserialize<WorkerRequest>(line, JsonOptions)
                            ?? throw new InvalidDataException("Worker IPC request was empty.");
                        response = await HandleAsync(request, reader, writer).ConfigureAwait(false);
                        shutdown = request.Operation == WorkerOperation.Shutdown;
                    }
                    catch (Exception ex)
                    {
                        response = new WorkerResponse
                        {
                            Success = false,
                            Error = new ErrorDetail { Code = ErrorCode.InvalidRequest, Message = ex.Message }
                        };
                    }

                    await writer.WriteLineAsync(JsonSerializer.Serialize(response, JsonOptions)).ConfigureAwait(false);
                }
            }
        }
    }

    private async Task<WorkerResponse> HandleAsync(WorkerRequest request, StreamReader reader, StreamWriter writer)
    {
        if (!string.Equals(request.ProtocolVersion, ProtocolConstants.Version, StringComparison.Ordinal))
        {
            return Error(request, ErrorCode.ProtocolMismatch,
                $"Worker protocol '{request.ProtocolVersion}' is incompatible with '{ProtocolConstants.Version}'.");
        }

        switch (request.Operation)
        {
            case WorkerOperation.Health:
                return new WorkerResponse { RequestId = request.RequestId, Success = true };
            case WorkerOperation.Catalog:
                return new WorkerResponse { RequestId = request.RequestId, Success = true, Catalog = _executor.GetCatalog() };
            case WorkerOperation.Execute:
                {
                    if (request.Invocation == null) return Error(request, ErrorCode.InvalidRequest, "Execute requires an invocation.");
                    Action<WorkerMilestone>? reportMilestone = request.ReportMilestones
                        ? milestone => writer.WriteLine(JsonSerializer.Serialize(
                            new WorkerResponse { RequestId = request.RequestId, Milestone = milestone }, JsonOptions))
                        : null;
                    bool importing = request.ReportImportCheckpoints &&
                        string.Equals(request.Invocation.CommandName, "import-hardware-declaration", StringComparison.OrdinalIgnoreCase);
                    using var cancellation = importing || (request.ReportTagProgress &&
                        string.Equals(request.Invocation.CommandName, "list-hmi-tags", StringComparison.OrdinalIgnoreCase))
                        ? new CancellationTokenSource() : null;
                    var context = cancellation == null ? null : new CommandExecutionContext(cancellation.Token,
                        new Checkpoints(request.RequestId, reader, writer, cancellation, importing));
                    CommandOutcome outcome = await _executor.ExecuteAsync(request.Invocation, reportMilestone, context).ConfigureAwait(false);
                    return new WorkerResponse { RequestId = request.RequestId, Success = outcome.Success, Outcome = outcome, Error = outcome.Error };
                }
            case WorkerOperation.Shutdown:
                return new WorkerResponse { RequestId = request.RequestId, Success = true };
            default:
                return Error(request, ErrorCode.InvalidRequest, "Unsupported worker operation.");
        }
    }

    // The executing command owns the pipe until its terminal response. Keep each progress
    // exchange synchronous so a late cancellation can never apply to a subsequent command.
    private sealed class Checkpoints(string requestId, StreamReader reader, StreamWriter writer,
        CancellationTokenSource cancellation, bool importing) : IProgress<CommandProgressUpdate>
    {
        public void Report(CommandProgressUpdate update)
        {
            var response = new WorkerResponse { RequestId = requestId, ImportCheckpoint = importing };
            if (!importing)
            {
                if (update.Scanned is not int scanned || update.Matched is not int matched) return;
                response.TagProgress = new TagScanProgress { Scanned = scanned, Matched = matched };
            }
            writer.WriteLine(JsonSerializer.Serialize(response, JsonOptions));
            string line = reader.ReadLine() ?? throw new EndOfStreamException("Host disconnected during checkpoint.");
            var reply = JsonSerializer.Deserialize<TagScanAcknowledgement>(line, JsonOptions);
            if (reply == null || reply.RequestId != requestId)
                throw new InvalidDataException("Unexpected checkpoint acknowledgement.");
            if (reply.CancelRequested) cancellation.Cancel();
        }
    }

    private static WorkerResponse Error(WorkerRequest request, ErrorCode code, string message)
    {
        return new WorkerResponse
        {
            RequestId = request.RequestId,
            Success = false,
            Error = new ErrorDetail { Code = code, Message = message }
        };
    }
}
