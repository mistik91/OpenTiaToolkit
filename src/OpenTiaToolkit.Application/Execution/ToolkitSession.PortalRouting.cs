#if NET48
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenTiaToolkit.Contracts.Commands;
using OpenTiaToolkit.Contracts.Outcomes;
using OpenTiaToolkit.Contracts.Protocol;

namespace OpenTiaToolkit.Application.Execution;

public sealed partial class ToolkitSession
{
    private PortalInstallation[] _installations = Array.Empty<PortalInstallation>();
    private PortalInstallation? _installation;
    private bool _pinned;
    private string _workerPath = "";
    private string _auditPath = "";

    private async Task<CommandOutcome> ExecuteRoutedAsync(CommandInvocation invocation, CancellationToken cancellationToken,
        Action<WorkerMilestone>? reportMilestone)
    {
        string command = invocation.CommandName.ToLowerInvariant();
        if (command == "list-instances" && !_pinned && _installation != null && _installations.Length > 1)
            return await ListAcrossReleasesAsync(invocation, cancellationToken).ConfigureAwait(false);

        PortalInstallation? target = null;
        if (command == "connect-instance" && invocation.Arguments.TryGetValue("instance-id", out var id) &&
            id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out int pid))
        {
            target = _installations.FirstOrDefault(item => item.OwnsProcess(pid));
        }
        else if (command == "open-tia-portal" && invocation.Arguments.TryGetValue("portal-version", out var version) &&
            version.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(version.GetString()))
        {
            try { target = PortalInstallation.Select(version.GetString()!, _installations); }
            catch (InvalidOperationException ex) { return RouteFailure(invocation, ErrorCode.ValidationFailed, ex.Message); }
        }

        if (target == null || string.Equals(_installation?.Root, target.Root, StringComparison.OrdinalIgnoreCase))
            return await _dispatcher.ExecuteAsync(invocation, cancellationToken, reportMilestone).ConfigureAwait(false);

        if (_pinned)
            return RouteFailure(invocation, ErrorCode.Conflict, $"This session is pinned to {_installation?.Release ?? "the configured Portal root"}. The requested target uses {target.Release}.");

        var status = await _dispatcher.ExecuteAsync(new CommandInvocation { CommandName = "portal-status" }, cancellationToken)
            .ConfigureAwait(false);
        if (!status.Success || status.Data is not JsonElement state ||
            !state.TryGetProperty("connected", out var connected) || connected.ValueKind != JsonValueKind.False)
            return RouteFailure(invocation, ErrorCode.Conflict, "Disconnect the current Portal session before switching releases.");

        ToolkitSession replacement;
        try { replacement = await StartWorkerAsync(WorkerPackageResolver.SelectForPortal(_workerPath, target), _auditPath, target.Root, cancellationToken).ConfigureAwait(false); }
        catch (Exception ex) when (!(ex is OperationCanceledException))
        {
            return RouteFailure(invocation, ErrorCode.WorkerUnavailable, $"Could not start a worker for {target.Release}: {ex.Message}");
        }
        using var candidate = replacement;
        var outcome = await ExecuteProvisionalAsync(candidate, invocation, cancellationToken, reportMilestone).ConfigureAwait(false);
        if (outcome.Success)
        {
            lock (_transportSync)
            {
                if (_stopped || cancellationToken.IsCancellationRequested)
                    return RouteFailure(invocation, ErrorCode.Cancelled, "Portal release selection was cancelled.");
                var previous = _transport;
                _transport = candidate._transport;
                _dispatcher = candidate._dispatcher;
                _installation = target;
                candidate._transport = previous;
            }
        }
        return outcome;
    }

    private async Task<CommandOutcome> ListAcrossReleasesAsync(CommandInvocation invocation, CancellationToken cancellationToken)
    {
        var result = await _dispatcher.ExecuteAsync(invocation, cancellationToken).ConfigureAwait(false);
        if (!result.Success) return result;

        var instances = new Dictionary<int, JsonElement>();
        AddInstances(result, instances);
        foreach (var installation in _installations.Where(item => item.Root != _installation!.Root))
        {
            // The OS check skips workers for releases with no Portal process.
            var processes = System.Diagnostics.Process.GetProcessesByName("Siemens.Automation.Portal");
            bool running;
            try { running = processes.Any(process => installation.OwnsProcess(process.Id)); }
            finally { foreach (var process in processes) process.Dispose(); }
            if (!running) continue;

            try
            {
                using var candidate = await StartWorkerAsync(WorkerPackageResolver.SelectForPortal(_workerPath, installation), _auditPath, installation.Root, cancellationToken).ConfigureAwait(false);
                var listed = await ExecuteProvisionalAsync(candidate, invocation, cancellationToken).ConfigureAwait(false);
                if (listed.Success) AddInstances(listed, instances);
                else result.Warnings = result.Warnings.Concat(new[] { $"{installation.Release}: {listed.Message}" }).ToArray();
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                result.Warnings = result.Warnings.Concat(new[] { $"{installation.Release}: {ex.Message}" }).ToArray();
            }
        }

        result.Data = JsonSerializer.SerializeToElement(new { count = instances.Count, instances = instances.OrderBy(item => item.Key).Select(item => item.Value).ToArray() });
        result.Message = instances.Count == 0 ? "No TIA Portal instances found" : $"Found {instances.Count} TIA Portal instance(s)";
        result.CompletedAtUtc = DateTimeOffset.UtcNow;
        return result;
    }

    private static async Task<CommandOutcome> ExecuteProvisionalAsync(ToolkitSession candidate, CommandInvocation invocation,
        CancellationToken cancellationToken, Action<WorkerMilestone>? reportMilestone = null)
    {
        // A provisional worker has not become the session's active transport yet.
        using var registration = cancellationToken.Register(candidate.Terminate);
        return await candidate._dispatcher.ExecuteAsync(invocation, cancellationToken, reportMilestone).ConfigureAwait(false);
    }

    private static void AddInstances(CommandOutcome outcome, Dictionary<int, JsonElement> instances)
    {
        if (outcome.Data is JsonElement data && data.TryGetProperty("instances", out var values))
            foreach (var item in values.EnumerateArray())
            {
                int pid = item.GetProperty("processId").GetInt32();
                if (!instances.ContainsKey(pid)) instances.Add(pid, item);
            }
    }

    private static CommandOutcome RouteFailure(CommandInvocation invocation, ErrorCode code, string message) => new CommandOutcome
    {
        CorrelationId = invocation.CorrelationId,
        StartedAtUtc = invocation.RequestedAtUtc,
        CompletedAtUtc = DateTimeOffset.UtcNow,
        Message = message,
        Error = new ErrorDetail { Code = code, Message = message }
    };
}
#endif
