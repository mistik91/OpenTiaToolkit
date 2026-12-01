#if NET48
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenTiaToolkit.Application.Audit;
using OpenTiaToolkit.Contracts.Commands;
using OpenTiaToolkit.Contracts.Outcomes;
using OpenTiaToolkit.Contracts.Protocol;

namespace OpenTiaToolkit.Application.Execution;

public interface IToolkitClient
{
    CommandDescriptor[] Commands { get; }
    Task<CommandOutcome> ExecuteAsync(CommandInvocation invocation, CancellationToken cancellationToken);
}

public sealed partial class ToolkitSession : IToolkitClient, IDisposable
{
    private WorkerProcessTransport _transport;
    private CommandDispatcher _dispatcher;
    private readonly object _transportSync = new object();
    private bool _stopped;

    private ToolkitSession(
        WorkerProcessTransport transport,
        CommandDescriptor[] commands,
        CommandDispatcher dispatcher)
    {
        _transport = transport;
        Commands = commands;
        _dispatcher = dispatcher;
    }

    public CommandDescriptor[] Commands { get; }

    public static async Task<ToolkitSession> StartAsync(
        string workerExecutablePath,
        string auditJournalPath,
        CancellationToken cancellationToken)
        => await StartAsync(workerExecutablePath, auditJournalPath, cancellationToken, null).ConfigureAwait(false);

    private static async Task<ToolkitSession> StartAsync(string workerExecutablePath, string auditJournalPath,
        CancellationToken cancellationToken, string? resumeRoot)
    {
        var installations = PortalInstallation.Discover();
        string? root = Environment.GetEnvironmentVariable("OPEN_TIA_PORTAL_ROOT");
        if (!Directory.Exists(root)) root = Environment.GetEnvironmentVariable("TiaPortalLocation");
        bool rootPinned = !string.IsNullOrWhiteSpace(root) && Directory.Exists(root);
        string? version = Environment.GetEnvironmentVariable("OPEN_TIA_PORTAL_VERSION");
        bool versionPinned = !string.IsNullOrWhiteSpace(version) &&
            !string.Equals(version!.Trim(), "auto", StringComparison.OrdinalIgnoreCase);
        PortalInstallation? installation = rootPinned
            ? installations.FirstOrDefault(item => string.Equals(item.Root, Path.GetFullPath(root!), StringComparison.OrdinalIgnoreCase))
            : installations.FirstOrDefault(item => string.Equals(item.Root, resumeRoot, StringComparison.OrdinalIgnoreCase))
                ?? installations.FirstOrDefault();
        if (versionPinned)
        {
            var requested = PortalInstallation.Select(version!, installations);
            if (rootPinned && !ReferenceEquals(installation, requested))
                throw new InvalidOperationException("The configured Portal root conflicts with OPEN_TIA_PORTAL_VERSION.");
            installation = requested;
        }

        var session = await StartWorkerAsync(WorkerPackageResolver.SelectForPortal(workerExecutablePath, installation), auditJournalPath,
            rootPinned ? Path.GetFullPath(root!) : installation?.Root, cancellationToken).ConfigureAwait(false);
        session._workerPath = workerExecutablePath;
        session._auditPath = auditJournalPath;
        session._installations = installations;
        session._installation = installation;
        session._pinned = rootPinned || versionPinned;
        return session;
    }

    public Task<ToolkitSession> RestartAsync(CancellationToken cancellationToken) =>
        StartAsync(_workerPath, _auditPath, cancellationToken, _installation?.Root);

    private static async Task<ToolkitSession> StartWorkerAsync(string workerExecutablePath, string auditJournalPath,
        string? portalRoot, CancellationToken cancellationToken)
    {
        WorkerProcessTransport transport = await WorkerProcessTransport.StartAsync(
            workerExecutablePath,
            TimeSpan.FromSeconds(30),
            cancellationToken,
            portalRoot == null ? null : new Dictionary<string, string> { ["OPEN_TIA_PORTAL_ROOT"] = portalRoot }).ConfigureAwait(false);
        try
        {
            CommandDescriptor[] commands = await transport.GetCommandsAsync(cancellationToken).ConfigureAwait(false);
            var dispatcher = new CommandDispatcher(
                transport,
                new MutationPolicy(),
                new JsonLinesAuditJournal(auditJournalPath),
                commands);
            return new ToolkitSession(transport, commands, dispatcher);
        }
        catch
        {
            transport.Dispose();
            throw;
        }
    }

    public Task<CommandOutcome> ExecuteAsync(CommandInvocation invocation, CancellationToken cancellationToken)
    {
        return ExecuteRoutedAsync(invocation, cancellationToken, null);
    }

    public Task<CommandOutcome> ExecuteAsync(CommandInvocation invocation, CancellationToken cancellationToken,
        Action<WorkerMilestone>? reportMilestone)
    {
        return ExecuteRoutedAsync(invocation, cancellationToken, reportMilestone);
    }

    public CommandDescriptor? FindCommand(string name)
    {
        return Commands.FirstOrDefault(command => string.Equals(command.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose()
    {
        lock (_transportSync)
        {
            _stopped = true;
            _transport.Dispose();
        }
    }

    public void Terminate()
    {
        lock (_transportSync)
        {
            _stopped = true;
            _transport.Terminate();
        }
    }

    public static string ResolveWorkerPath(string hostExecutablePath)
    {
        return ResolveWorkerPath(hostExecutablePath, "V21");
    }

    public static string ResolveWorkerPath(string hostExecutablePath, string tiaVersion) =>
        WorkerPackageResolver.Resolve(hostExecutablePath, tiaVersion);

    public static string ResolveDefaultAuditPath()
    {
        string? configured = Environment.GetEnvironmentVariable("OPEN_TIA_AUDIT_JOURNAL");
        if (!string.IsNullOrWhiteSpace(configured)) return Path.GetFullPath(configured);
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OpenTiaToolkit",
            "audit",
            "mutations.jsonl");
    }
}
#endif
