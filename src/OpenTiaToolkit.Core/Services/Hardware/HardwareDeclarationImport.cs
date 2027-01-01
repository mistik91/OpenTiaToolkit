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

internal sealed partial class HardwareDeclarationImport
{
    private const string Requirement = "Hardware declaration import requires the native V21.1 worker and TIA Portal V21.1.";

    internal static object NativeCapability()
    {
        bool available = TiaPortalAssemblyResolver.SupportsNativeV211;
        return new { available, previewOnly = false, applyAvailable = available, unavailableReason = available ? null : Requirement };
    }

    internal Task<CommandResult> ExecuteAsync(CommandArgs args, CommandExecutionContext execution, bool provision = false)
    {
#if OPENTIA_NATIVE_V211
        if (TiaPortalAssemblyResolver.SupportsNativeV211)
        {
            execution.CancellationToken.ThrowIfCancellationRequested();
            return _session.RunExclusiveAsync(() => Task.FromResult(Run(args, execution, provision)));
        }
#endif
        return Task.FromResult(CommandResult.CreateValidationFailure(Requirement, NativeCapability()));
    }

#if OPENTIA_NATIVE_V211
    private readonly EngineeringSessionContext _session;
    private readonly ConditionalWeakTable<Project, HardwareReview> _sessions = new();

    public HardwareDeclarationImport(EngineeringSessionContext session) => _session = session;

    private CommandResult Run(CommandArgs args, CommandExecutionContext execution, bool provision)
    {
        try
        {
            execution.CancellationToken.ThrowIfCancellationRequested();
            if (provision && !PlcCredentialPair.ValidRequest(args))
                return Blocked("Supply the device name and credential GUID. Only empty-project import is supported.");
            var requestError = ValidateRequest(args);
            if (requestError != null) return Blocked(requestError);
            var expected = args.GetString("expected-project-path");
            bool dryRun = args.GetBool("dry-run", true);
            _session.ThrowIfProjectUnavailable();
            if (_session.Session != null || _session.Project is not Project project || _session.Portal == null)
                return Blocked("Open a standalone project before previewing hardware declaration import.");

            using var access = _session.Portal.ExclusiveAccess("Hardware declaration import");
            var review = _sessions.GetValue(project, _ => new HardwareReview());
            string? previous = review.Take();
            var reader = new HardwareDeclarationInspection();
            var result = reader.ReadSource(args);
            if (!result.Success) return Blocked(result.Message, result.Data);
            var source = (JsonElement)result.Data!;
            var path = project.Path.FullName;
            if (!MatchesProject(expected, path))
                return Blocked("The selected project does not match expected-project-path.", projectPath: path);
            var devices = HardwareDeclarationExport.AllDevices(project);
            var proxies = devices.Where(d => HardwareDeclarationExport.IsDeviceProxy(d.TypeIdentifier)).Select(d => d.Name).ToArray();
            var subnets = project.Subnets.Select(s => s.Name).ToArray();
            var provider = project.GetService<HwdProvider>();
            if (provider == null)
                return Blocked("The hardware declaration provider is unavailable.", projectPath: path);
            execution.CancellationToken.ThrowIfCancellationRequested();
            var input = reader.Input;
            bool additive = args.GetBool("additive", false);
            HardwareDeclarationDocument? baseline = null;
            if (additive && devices.Length != 0 && proxies.Length == 0 && !project.IsModified)
            {
                if (HardwareDeclarationExport.Tree(devices.SelectMany(d => d.DeviceItems)).Any(item =>
                    HardwareDeclarationSafety.IsKnownType(item.TypeIdentifier) || HardwareDeclarationExport.IsDriveItem(item)))
                    return Blocked("Additive import cannot verify existing failsafe or Startdrive hardware.", projectPath: path);
                var member = args.Has("existing-station") ? args.GetString("existing-station") : null;
                baseline = CaptureBaseline(provider, execution.CancellationToken, member?.Split('/')[0]);
                if (args.Has("existing-controller"))
                {
                    var reference = args.GetString("existing-controller");
                    input.Extension = new HardwareDeclarationExtension(reference,
                        ExistingRanges(project, baseline, reference.Split('/')[0], execution.CancellationToken), member);
                }
            }
            using var pair = provision
                ? new PlcCredentialPair(args.GetString("device-name"), args.GetString("credential-id"))
                : null;
            var preview = Preview(source, path, review.Session, project.IsModified,
                devices.Select(d => d.Name).ToArray(), proxies, subnets, input, additive, baseline, pair);
            if (!preview.Success) return preview;
            var data = (JsonElement)preview.Data!;
            if (!data.GetProperty("applyAvailable").GetBoolean())
                return dryRun ? preview : CommandResult.CreateValidationFailure("This declaration is inspection-only. Review applyBlockers.", data);

            if (input.Extension != null)
            {
                try { ExistingSystem(project, input.Extension); }
                catch (InvalidDataException ex) { return Blocked(ex.Message, source, path); }
            }
            var hash = data.GetProperty("previewHash").GetString()!;
            if (dryRun)
            {
                review.Remember(hash);
                return preview;
            }
            if (!HardwareReview.Matches(previous, hash, args.GetString("preview-sha256")))
                return Blocked("Missing, consumed or stale preview. Review a new dry run.");
            review.Rotate();
            return Apply(project, access, provider, input, hash, execution, baseline, pair);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var failure = _session.RecordReadFailure(ex);
            if (provision) return CommandResult.CreateFailure("PLC provisioning failed. Verify project state before retrying.");
            return CommandResult.CreateFailure(EngineeringFailure.Describe(failure), failure);
        }
    }
#endif

    internal static string? ValidateRequest(CommandArgs args)
    {
        if (args.Has("additive") && !bool.TryParse(args.GetString("additive"), out _))
            return "Specify a boolean additive.";
        if (args.Has("existing-station") && (!args.Has("existing-controller") || string.IsNullOrWhiteSpace(args.GetString("existing-station"))))
            return "An existing-station interface Ref requires existing-controller.";
        if (args.Has("existing-controller") && (!args.GetBool("additive") || string.IsNullOrWhiteSpace(args.GetString("existing-controller"))))
            return "An existing-controller reference requires additive=true and an exact interface Ref.";
        if (args.Has("dry-run") && !bool.TryParse(args.GetString("dry-run"), out _))
            return "Specify a boolean dry-run.";
        if (!args.GetBool("dry-run", true) && (!args.GetBool("confirm") ||
            string.IsNullOrWhiteSpace(args.GetString("preview-sha256"))))
            return "Apply requires confirm=true and preview-sha256 from a reviewed dry run.";
        if (!IsAbsolutePath(args.GetString("expected-project-path")) || !IsAbsolutePath(args.GetString("source-path")))
            return "Use absolute paths for expected-project-path and source-path.";
        return null;
    }

    private static CommandResult Blocked(string message, object? source = null, string? projectPath = null) =>
        CommandResult.CreateValidationFailure(message, CommandArtifactSupport.SerializeJson(new
        {
            dryRun = true,
            applyAvailable = false,
            nativeImportPerformed = false,
            hardwareApiInvoked = false,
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
        string[] devices, string[] deviceProxies, string[] subnets, HardwareDeclarationInput input,
        bool additive = false, HardwareDeclarationDocument? baseline = null, PlcCredentialPair? pair = null)
    {
        var target = new
        {
            projectPath,
            modified,
            devices,
            deviceProxies,
            subnets,
            additive,
            provisionStation = pair?.Station,
            existingController = input.Extension?.Reference,
            existingStation = input.Extension?.Member,
            existingIoSha256 = input.Extension?.ExistingIoHash,
            method = additive ? "hardwareApi" : "nativeDeclaration",
            baselineSha256 = baseline?.YamlHash,
            baselineLockSha256 = baseline?.LockHash
        };
        var provenance = source.GetProperty("provenance");
        var blockers = new List<string>();
        if (additive)
        {
            if (baseline == null || devices.Length == 0 || deviceProxies.Length != 0)
                blockers.Add("Additive import requires a saved, populated target without device proxies.");
            else
                blockers.AddRange(HardwareDeclarationAddition.Check(baseline, devices, subnets, input.Document, input.Extension));
        }
        else if (devices.Length != 0 || deviceProxies.Length != 0 || subnets.Length != 0)
            blockers.Add("The target must have no devices, device proxies or subnets.");
        if (modified) blockers.Add("The target has unsaved changes. Use a clean disposable project.");
        if (provenance.GetProperty("status").GetString() == "stale")
            blockers.Add("The export manifest is stale.");
        if (provenance.GetProperty("deviceCoverage").GetString() == "partial")
            blockers.Add("The export is partial. Review the skipped devices.");

        if (provenance.TryGetProperty("startdriveDevices", out var drives) &&
            drives.ValueKind == JsonValueKind.Array && drives.GetArrayLength() > 0)
            blockers.Add("Startdrive configuration cannot be verified from a hardware declaration. Review the source drive telegrams.");

        var applyBlockers = input.Check(source);
        if (pair != null && blockers.Count == 0 && applyBlockers.Length == 0)
        {
            if (additive || !PlcCredentialPair.Supports(input.Document, pair.Station))
                return Blocked("Select the declared CPU 1511-1 PN V2.9 station by exact device name in a new project.");
            if (!pair.Load())
                return Blocked("Two distinct Windows generic credentials are required for this PLC.");
        }
        string? previewHash = blockers.Count == 0 && applyBlockers.Length == 0 ? TextExchangeFiles.Hash(new
        {
            session,
            target,
            mode = pair == null ? "None" : "Provision",
            credentialId = pair?.Id,
            accessRevision = pair?.AccessRevision,
            confidentialRevision = pair?.ConfidentialRevision,
            sourcePath = input.Path,
            yaml = source.GetProperty("sourceSha256").GetString(),
            lockFile = source.GetProperty("lockFile"),
            manifest = source.TryGetProperty("manifestSha256", out var manifest) ? manifest.GetString() : null
        }) : null;
        var report = CommandArtifactSupport.SerializeJson(new
        {
            dryRun = true,
            applyAvailable = previewHash != null,
            applyBlockers,
            nativeImportPerformed = false,
            hardwareApiInvoked = false,
            previewHash,
            target,
            blockers,
            source
        });
        if (blockers.Count != 0) return CommandResult.CreateValidationFailure(string.Join(" ", blockers), report);
        if (applyBlockers.Length != 0) return CommandResult.CreateSuccess(report, "Inspection only. Review applyBlockers.");
        return CommandResult.CreateSuccess(report, pair == null
            ? "Review coverage and settings before applying. Compilation and native importability are unverified."
            : "Review the import and both password writes on the new PLC. Compile separately after commit.");
    }
}
