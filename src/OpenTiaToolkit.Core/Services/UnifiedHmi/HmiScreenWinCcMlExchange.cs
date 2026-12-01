using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Commands;
using OpenTiaToolkit.Core.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
#if OPENTIA_NATIVE_V211
using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.UI.ScreenGroup;
using Siemens.Engineering.HmiUnified.UI.Screens;
using Siemens.Engineering.Library.MasterCopies;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
#endif

namespace OpenTiaToolkit.Core.Services;

internal sealed class HmiScreenWinCcMlExchange
{
    internal const string NativeRequirement = "Standalone WinCCML screen exchange requires the native V21.1 worker and TIA Portal V21.1.";
#if OPENTIA_NATIVE_V211
    private readonly EngineeringSessionContext _session;
    private readonly V21UnifiedHmiAdapter _hmi;

    public HmiScreenWinCcMlExchange(EngineeringSessionContext session, ILogger<HmiScreenWinCcMlExchange> logger)
    {
        _session = session;
        _hmi = new V21UnifiedHmiAdapter(logger);
    }
#endif

    internal Task<CommandResult> ExportAsync(string hmiName, string screenPath, string destinationPath,
        Action<string, bool>? requireFileAccess, CommandExecutionContext execution)
    {
        if (!TiaPortalAssemblyResolver.SupportsNativeScreenExchange)
            return Task.FromResult(CommandResult.CreateFailure(NativeRequirement));
#if OPENTIA_NATIVE_V211
        return _session.RunExclusiveAsync(() => Task.FromResult(Export(hmiName, screenPath, destinationPath, requireFileAccess, execution)));
#else
        return Task.FromResult(CommandResult.CreateFailure(NativeRequirement));
#endif
    }

    internal Task<CommandResult> ImportAsync(string hmiName, string targetPath, string inputPath, bool dryRun, string previewHash,
        Action<string, bool>? requireFileAccess, CommandExecutionContext execution)
    {
        if (!TiaPortalAssemblyResolver.SupportsNativeScreenExchange)
            return Task.FromResult(CommandResult.CreateFailure(NativeRequirement));
#if OPENTIA_NATIVE_V211
        return _session.RunExclusiveAsync(() => Task.FromResult(Import(hmiName, targetPath, inputPath, dryRun, previewHash,
            requireFileAccess, execution)));
#else
        return Task.FromResult(CommandResult.CreateFailure(NativeRequirement));
#endif
    }

#if OPENTIA_NATIVE_V211
    private (TiaPortal Portal, ProjectBase Project, HmiSoftware Software, string Device) ResolveHmi(string hmiName)
    {
        _session.ThrowIfProjectUnavailable();
        var portal = _session.Portal ?? throw new InvalidOperationException("No TIA Portal is currently connected.");
        var project = _session.Project ?? throw new InvalidOperationException("No TIA project is currently open.");
        if (!_hmi.TryResolveUnifiedHmi(project, hmiName, out var device, out _, out var software) ||
            software == null || device == null ||
            !string.Equals(software.Name, hmiName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Unified HMI '{hmiName}' was not found. Use the exact software name from list-hmis.");
        return (portal, project, software, device.Name);
    }

    private CommandResult Export(string hmiName, string screenPath, string destinationPath, Action<string, bool>? requireFileAccess,
        CommandExecutionContext execution)
    {
        var (portal, project, software, device) = ResolveHmi(hmiName);
        var destination = new DirectoryInfo(destinationPath);
        var parent = destination.Parent ?? throw new ArgumentException("Choose a new package directory below an existing directory.");
        RequireNewDestination(destination, requireFileAccess);
        for (var ancestor = parent; ancestor != null; ancestor = ancestor.Parent)
            VciObjectPackage.RejectReparsePoint(ancestor);

        using var access = portal.ExclusiveAccess("OpenTiaToolkit WinCCML export");
        if (!_hmi.TryGetScreen(software, screenPath, out var screen, out var normalized) || screen == null)
            throw new InvalidOperationException($"Unified screen '{screenPath}' was not found.");

        var stem = screen.Name;
        try { VciObjectPackage.ValidatePackageSegment(stem); }
        catch (ArgumentException) { stem = "screen"; }
        var stagePath = Path.Combine(parent.FullName, ".ott-winccml-" + Guid.NewGuid().ToString("N"));
        requireFileAccess?.Invoke(stagePath, true);
        var stage = Directory.CreateDirectory(stagePath);
        try
        {
            execution.Checkpoint("Exporting and verifying the WinCCML screen package.", 50, "export-hmi-screen-winccml");
            var package = ReadNativeExport(screen, stage, stem);
            foreach (var file in package.Files)
                requireFileAccess?.Invoke(Path.Combine(destination.FullName, file.RelativePath), true);
            execution.CancellationToken.ThrowIfCancellationRequested();
            RequireNewDestination(destination, requireFileAccess);
            Directory.Move(stage.FullName, destination.FullName);
            return CommandResult.CreateSuccess(new
            {
                projectPath = project.Path.FullName,
                hmiName = software.Name,
                device,
                screenPath = normalized,
                packageDirectory = destination.FullName,
                primaryPath = Path.Combine(destination.FullName, stem + WinCcMlScreenPackage.Suffix),
                files = package.Files,
                packageFingerprint = package.Fingerprint,
                verified = true
            }, $"Exported the verified WinCCML screen package to '{destination.FullName}'.");
        }
        finally
        {
            Cleanup(stage);
        }
    }

    private CommandResult Import(string hmiName, string targetPath, string inputPath, bool dryRun, string previewHash,
        Action<string, bool>? requireFileAccess, CommandExecutionContext execution)
    {
        var (portal, project, software, device) = ResolveHmi(hmiName);
        if (project is not Project || _session.Session != null)
            throw new InvalidOperationException("Standalone WinCCML import requires a standalone TIA project.");

        var target = targetPath.Split('/', '\\');
        if (target.Any(part => string.IsNullOrWhiteSpace(part) || part != part.Trim()))
            throw new ArgumentException("Provide an exact target-screen-path with no empty or whitespace-padded segments.");
        var normalized = string.Join("/", target);
        var source = WinCcMlScreenPackage.Read(inputPath, requireFileAccess, captureBytes: !dryRun);
        if (!string.Equals(source.ScreenName, target.Last(), StringComparison.Ordinal))
            throw new InvalidOperationException($"The package declares screen '{source.ScreenName}'. The target path must end in that exact name.");

        using var access = portal.ExclusiveAccess("OpenTiaToolkit WinCCML import");
        var group = target.Length == 1
            ? null
            : V21HmiScreenInventory.FindGroup(software, target.Take(target.Length - 1))
                ?? throw new InvalidOperationException("The selected target screen group was not found.");

        var baseline = _hmi.ListScreenPaths(software).ToArray();
        var collisions = baseline.Where(path => string.Equals(path.Split('/').Last(), source.ScreenName,
            StringComparison.OrdinalIgnoreCase)).ToArray();
        var tags = source.TagReferences.Where(reference => !reference.StartsWith("@", StringComparison.Ordinal)).ToArray();
        var missing = tags.Where(tag => !_hmi.TryGetTag(software, tag, out _, out _)).ToArray();
        var unverified = source.TagReferences.Except(tags, StringComparer.Ordinal).ToList();
        if (source.Files.Any(file => file.RelativePath.EndsWith(".hmi.js", StringComparison.OrdinalIgnoreCase)))
            unverified.Add("Dependencies referenced from JavaScript at runtime.");

        var preview = new HmiScreenWinCcMlImportResult
        {
            DryRun = dryRun,
            ProjectPath = project.Path.FullName,
            HmiName = software.Name,
            Device = device,
            TargetScreenPath = normalized,
            Files = source.Files,
            ExistingScreens = collisions,
            MissingTags = missing,
            UnverifiedReferences = unverified.ToArray(),
            PackageFingerprint = source.Fingerprint,
            CanApply = collisions.Length == 0 && missing.Length == 0,
            PreviewSha256 = PlcWorkflowPrimitives.Hash(JsonSerializer.SerializeToUtf8Bytes(new
            {
                project = project.Path.FullName,
                portal = portal.GetCurrentProcess().Id,
                attachment = RuntimeHelpers.GetHashCode(portal),
                projectHandle = RuntimeHelpers.GetHashCode(project),
                hmi = software.Name,
                device,
                target = normalized,
                baseline,
                tags,
                missing,
                package = source.Fingerprint,
                input = Path.GetFullPath(inputPath)
            }))
        };

        if (dryRun)
            return CommandResult.CreateSuccess(preview, preview.CanApply
                ? "Reviewed the WinCCML package and selected target."
                : "WinCCML import is blocked by an existing screen or missing tag references.");
        if (!preview.CanApply)
            return CommandResult.CreateFailure("WinCCML validation failed because the destination or referenced tags changed.", preview);
        if (!PlcWorkflowPrimitives.FixedEquals(previewHash, preview.PreviewSha256))
            return CommandResult.CreateFailure("WinCCML preview is stale. Review a new dry run before applying.", preview);

        var temporary = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-winccml-" + Guid.NewGuid().ToString("N")));
        try
        {
            var input = temporary.CreateSubdirectory("input");
            source.Stage(input);
            var baselineMasters = MasterCopyNames(project);
            execution.Checkpoint("Importing the reviewed WinCCML package.", 55, "import-hmi-screen-winccml");
            try
            {
                using (var transaction = access.Transaction(project, "Create and verify one Unified WinCCML screen"))
                {
                    if (!software.Screens.Import(input, source.Stem + WinCcMlScreenPackage.Suffix))
                        throw new InvalidOperationException("Siemens returned false for WinCCML screen import.");

                    if (group != null)
                    {
                        var rootScreen = software.Screens.Find(source.ScreenName)
                            ?? throw new InvalidOperationException("The imported screen was not found at the HMI root.");
                        var master = project.ProjectLibrary.MasterCopyFolder.MasterCopies.Create(rootScreen);
                        rootScreen.Delete();
                        var copied = group.Screens.CreateFrom(master, MasterCopyMode.ThrowIfExists);
                        if (!string.Equals(copied.Name, source.ScreenName, StringComparison.Ordinal))
                            throw new InvalidOperationException("Siemens changed the screen name during group placement.");
                        master.Delete();
                    }

                    if (!_hmi.TryGetScreen(software, normalized, out var observed, out _) || observed == null)
                        throw new InvalidOperationException("The imported screen was not found at the reviewed path.");
                    var readback = ReadNativeExport(observed, temporary.CreateSubdirectory("readback"), source.Stem);
                    preview.ReadbackDifferences = source.Compare(readback)
                        .Select(file => new HmiScreenWinCcMlReadbackDifference
                        {
                            RelativePath = file.RelativePath,
                            InputSha256 = file.ProjectSha256,
                            ReadbackSha256 = file.WorkspaceSha256
                        }).ToArray();
                    if (preview.ReadbackDifferences.Count != 0 ||
                        !SameNames(_hmi.ListScreenPaths(software), baseline.Append(normalized)) ||
                        !SameNames(MasterCopyNames(project), baselineMasters))
                        throw new InvalidOperationException("Independent WinCCML readback or HMI inventory did not match the reviewed import.");
                    execution.CancellationToken.ThrowIfCancellationRequested();
                    transaction.CommitOnDispose();
                }
            }
            catch (Exception ex)
            {
                bool restored;
                try
                {
                    restored = SameNames(_hmi.ListScreenPaths(software), baseline) &&
                        SameNames(MasterCopyNames(project), baselineMasters);
                }
                catch
                {
                    restored = false;
                }

                preview.RollbackVerified = restored;
                return CommandResult.CreateFailure(restored
                    ? $"WinCCML import failed and the screen inventory was restored. {EngineeringFailure.Describe(ex)}"
                    : $"WinCCML import failed and rollback could not be verified. Inspect the target before retrying. {EngineeringFailure.Describe(ex)}",
                    preview, ex);
            }

            preview.Applied = true;
            preview.Verified = true;
            return CommandResult.CreateSuccess(preview, $"Created and verified Unified screen '{normalized}'.");
        }
        finally
        {
            Cleanup(temporary);
        }
    }

    private static string[] MasterCopyNames(ProjectBase project) =>
        project.ProjectLibrary.MasterCopyFolder.MasterCopies.Select(copy => copy.Name).ToArray();

    private static bool SameNames(IEnumerable<string> observed, IEnumerable<string> expected) =>
        observed.OrderBy(value => value, StringComparer.Ordinal).SequenceEqual(expected.OrderBy(value => value, StringComparer.Ordinal));

    internal static WinCcMlScreenPackage ReadNativeExport(HmiScreen screen, DirectoryInfo directory, string stem)
    {
        var files = screen.Export(directory, stem).Select(file => file.FullName).ToArray();
        var package = WinCcMlScreenPackage.Read(Path.Combine(directory.FullName, stem + WinCcMlScreenPackage.Suffix));
        if (!string.Equals(package.ScreenName, screen.Name, StringComparison.Ordinal) ||
            !SameNames(files, package.Files.Select(file => Path.Combine(directory.FullName, file.RelativePath))) ||
            !SameNames(files, directory.EnumerateFileSystemInfos().Select(file => file.FullName)))
            throw new InvalidOperationException("Siemens returned an incomplete or unexpected WinCCML export inventory.");
        return package;
    }

    private static void RequireNewDestination(DirectoryInfo destination, Action<string, bool>? requireFileAccess)
    {
        requireFileAccess?.Invoke(destination.FullName, true);
        if (Directory.Exists(destination.FullName) || File.Exists(destination.FullName))
            throw new IOException("The WinCCML destination already exists. Choose a new package directory.");
    }

    private static void Cleanup(DirectoryInfo directory)
    {
        try
        {
            if (Directory.Exists(directory.FullName))
                Directory.Delete(directory.FullName, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
#endif
}

internal sealed class HmiScreenWinCcMlImportResult
{
    public bool DryRun { get; set; }
    public bool CanApply { get; set; }
    public bool Applied { get; set; }
    public bool Verified { get; set; }
    public bool? RollbackVerified { get; set; }
    public string ProjectPath { get; set; } = "";
    public string HmiName { get; set; } = "";
    public string Device { get; set; } = "";
    public string TargetScreenPath { get; set; } = "";
    public string PackageFingerprint { get; set; } = "";
    public string PreviewSha256 { get; set; } = "";
    public string[] ExistingScreens { get; set; } = Array.Empty<string>();
    public string[] MissingTags { get; set; } = Array.Empty<string>();
    public string[] UnverifiedReferences { get; set; } = Array.Empty<string>();
    public IReadOnlyList<VciPackageFile> Files { get; set; } = Array.Empty<VciPackageFile>();
    public IReadOnlyList<HmiScreenWinCcMlReadbackDifference> ReadbackDifferences { get; set; } = Array.Empty<HmiScreenWinCcMlReadbackDifference>();
}

internal sealed class HmiScreenWinCcMlReadbackDifference
{
    public string RelativePath { get; set; } = "";
    public string? InputSha256 { get; set; }
    public string? ReadbackSha256 { get; set; }
}
