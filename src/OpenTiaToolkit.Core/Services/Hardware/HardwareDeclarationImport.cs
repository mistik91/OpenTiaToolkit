using OpenTiaToolkit.Core.Commands;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
#if OPENTIA_NATIVE_V211
using Siemens.Engineering;
using Siemens.Engineering.HW.Features;
using System.Linq;
using System.Runtime.CompilerServices;
#endif

namespace OpenTiaToolkit.Core.Services;

internal sealed class HardwareDeclarationImport
{
    private const string Requirement = "Hardware declaration import preview requires the native V21.1 worker and TIA Portal V21.1.";

    internal static object NativeCapability()
    {
        bool available = TiaPortalAssemblyResolver.SupportsNativeV211;
        return new { available, previewOnly = true, applyAvailable = false, unavailableReason = available ? null : Requirement };
    }

    internal Task<CommandResult> ExecuteAsync(CommandArgs args, CommandExecutionContext execution)
    {
#if OPENTIA_NATIVE_V211
        if (TiaPortalAssemblyResolver.SupportsNativeV211)
        {
            execution.CancellationToken.ThrowIfCancellationRequested();
            var source = ReadPreviewSource(args);
            if (!source.Success) return Task.FromResult(source);
            return _session.RunExclusiveAsync(() => Task.FromResult(Run(args.GetString("expected-project-path"),
                (JsonElement)source.Data!, execution)));
        }
#endif
        return Task.FromResult(CommandResult.CreateValidationFailure(Requirement, NativeCapability()));
    }

#if OPENTIA_NATIVE_V211
    private readonly EngineeringSessionContext _session;
    private readonly ConditionalWeakTable<Project, string> _sessions = new();

    public HardwareDeclarationImport(EngineeringSessionContext session) => _session = session;

    private CommandResult Run(string expected, JsonElement source, CommandExecutionContext execution)
    {
        try
        {
            execution.CancellationToken.ThrowIfCancellationRequested();
            _session.ThrowIfProjectUnavailable();
            if (_session.Session != null || _session.Project is not Project project || _session.Portal == null)
                return Blocked("Open a standalone project before previewing hardware declaration import.");

            using var access = _session.Portal.ExclusiveAccess("Preview hardware declaration import");
            var path = project.Path.FullName;
            if (!MatchesProject(expected, path))
                return Blocked("The selected project does not match expected-project-path.", projectPath: path);
            var devices = HardwareDeclarationExport.AllDevices(project);
            var proxies = devices.Where(d => HardwareDeclarationExport.IsDeviceProxy(d.TypeIdentifier)).Select(d => d.Name).ToArray();
            var subnets = project.Subnets.Select(s => s.Name).ToArray();
            if (project.GetService<HwdProvider>() == null)
                return Blocked("The hardware declaration provider is unavailable.", projectPath: path);
            execution.CancellationToken.ThrowIfCancellationRequested();
            return Preview(source, path, _sessions.GetValue(project, _ => Guid.NewGuid().ToString("N")),
                project.IsModified, devices.Select(d => d.Name).ToArray(), proxies, subnets);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var failure = _session.RecordReadFailure(ex);
            return CommandResult.CreateFailure(EngineeringFailure.Describe(failure), failure);
        }
    }
#endif

    internal static CommandResult ReadPreviewSource(CommandArgs args)
    {
        if (args.Has("dry-run") && !args.GetBool("dry-run"))
            return Blocked("Hardware declaration import is preview-only. Use dry-run=true.");
        if (!IsAbsolutePath(args.GetString("expected-project-path")) || !IsAbsolutePath(args.GetString("source-path")))
            return Blocked("Use absolute paths for expected-project-path and source-path.");

        var source = HardwareDeclarationInspection.Read(args);
        return source.Success ? source : Blocked(source.Message, source.Data);
    }

    private static CommandResult Blocked(string message, object? source = null, string? projectPath = null) =>
        CommandResult.CreateValidationFailure(message, CommandArtifactSupport.SerializeJson(new
        {
            dryRun = true,
            applyAvailable = false,
            nativeImportPerformed = false,
            blockers = new[] { message },
            source,
            target = projectPath == null ? null : new { projectPath }
        }));

    private static bool IsAbsolutePath(string path)
    {
        // On .NET Framework IsPathRooted also accepts drive-relative and root-relative paths.
        try { return Path.IsPathRooted(path) && Path.GetPathRoot(path)!.Length >= 3; }
        catch (ArgumentException) { return false; }
    }

    internal static bool MatchesProject(string expected, string actual) =>
        IsAbsolutePath(expected) && string.Equals(Path.GetFullPath(expected), actual, StringComparison.OrdinalIgnoreCase);

    internal static CommandResult Preview(JsonElement source, string projectPath, string session, bool modified,
        string[] devices, string[] deviceProxies, string[] subnets)
    {
        var target = new { projectPath, modified, devices, deviceProxies, subnets };
        var provenance = source.GetProperty("provenance");
        var blockers = new List<string>();
        if (devices.Length != 0 || deviceProxies.Length != 0 || subnets.Length != 0)
            blockers.Add("The target must have no devices, device proxies or subnets.");
        if (modified) blockers.Add("The target has unsaved changes. Use a clean disposable project.");
        if (provenance.GetProperty("status").GetString() == "stale")
            blockers.Add("The export manifest is stale.");
        if (provenance.GetProperty("deviceCoverage").GetString() == "partial")
            blockers.Add("The export is partial. Review the skipped devices.");

        // This fingerprint identifies a review, never permission to apply.
        string? previewHash = blockers.Count == 0 ? TextExchangeFiles.Hash(new
        {
            session,
            target,
            mode = "None",
            yaml = source.GetProperty("sourceSha256").GetString(),
            lockFile = source.GetProperty("lockFile"),
            manifest = source.TryGetProperty("manifestSha256", out var manifest) ? manifest.GetString() : null
        }) : null;
        var report = CommandArtifactSupport.SerializeJson(new
        {
            dryRun = true,
            applyAvailable = false,
            nativeImportPerformed = false,
            previewHash,
            target,
            blockers,
            source
        });
        return blockers.Count == 0
            ? CommandResult.CreateSuccess(report, "Preview only. Review source coverage, diagnostics and safety flags. Native importability is unverified.")
            : CommandResult.CreateValidationFailure(string.Join(" ", blockers), report);
    }
}
