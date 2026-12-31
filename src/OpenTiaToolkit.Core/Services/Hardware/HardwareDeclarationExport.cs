using OpenTiaToolkit.Core.Commands;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static OpenTiaToolkit.Core.Services.HardwareDeclarationPackage;
#if OPENTIA_NATIVE_V211
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.MC.Drives;
#endif

namespace OpenTiaToolkit.Core.Services;

internal sealed class HardwareDeclarationExport
{
    private const string Requirement = "Hardware declaration export requires the native V21.1 worker and TIA Portal V21.1.";

    internal static object NativeCapability()
    {
        bool available = TiaPortalAssemblyResolver.SupportsNativeV211;
        return new { available, unavailableReason = available ? null : Requirement };
    }

    internal Task<CommandResult> ExecuteAsync(CommandArgs args, CommandExecutionContext execution)
    {
#if OPENTIA_NATIVE_V211
        if (TiaPortalAssemblyResolver.SupportsNativeV211)
            return _session.RunExclusiveAsync(() => Task.FromResult(Run(args, execution)));
#endif
        return Task.FromResult(CommandResult.CreateFailure(Requirement, NativeCapability()));
    }

#if OPENTIA_NATIVE_V211
    private readonly EngineeringSessionContext _session;

    public HardwareDeclarationExport(EngineeringSessionContext session) => _session = session;

    private CommandResult Run(CommandArgs args, CommandExecutionContext execution)
    {
        try
        {
            _session.ThrowIfProjectUnavailable();
            if (_session.Session != null || _session.Project is not Project project || _session.Portal == null)
                return CommandResult.CreateFailure("Open a standalone project before exporting hardware declarations.");
            using var access = _session.Portal.ExclusiveAccess("OpenTiaToolkit hardware declaration export");
            string projectPath = project.Path.FullName;
            string expected = args.GetString("expected-project-path");
            if (string.IsNullOrWhiteSpace(expected) ||
                !string.Equals(Path.GetFullPath(expected), projectPath, StringComparison.OrdinalIgnoreCase))
                return CommandResult.CreateFailure("The selected project does not match expected-project-path.", new { projectPath });

            var destination = TextExchangeFiles.NewDirectory(args.GetString("output-path"), args.RequireResolvedFileAccess);
            if (destination.FullName.StartsWith(project.Path.DirectoryName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return CommandResult.CreateFailure("Choose an output directory outside the open project.");

            // Read all three collections directly. A failed traversal must never silently omit a proxy.
            var devices = AllDevices(project);
            var proxies = devices.Where(d => IsDeviceProxy(d.TypeIdentifier))
                .Select(d => d.Name).ToArray();
            if (proxies.Length != 0)
                return CommandResult.CreateFailure("Export blocked because device proxies can terminate TIA Portal V21.1.",
                    new { projectPath, deviceProxies = proxies });
            var inventory = devices.Select(d => d.Name).ToArray();
            var drives = new List<string>();
            var failsafe = new List<string>();
            foreach (var device in devices)
            {
                bool hasDrive = false, hasFailsafe = false;
                foreach (var item in Tree(device.DeviceItems))
                {
                    execution.CancellationToken.ThrowIfCancellationRequested();
                    hasDrive = hasDrive || IsDriveItem(item);
                    hasFailsafe = hasFailsafe || HardwareDeclarationSafety.IsKnownType(item.TypeIdentifier);
                    if (hasDrive && hasFailsafe) break;
                }
                if (hasDrive) drives.Add(device.Name);
                if (hasFailsafe) failsafe.Add(device.Name);
            }
            var provider = project.GetService<HwdProvider>() ??
                throw new InvalidOperationException("Hardware declaration export is unavailable for this project.");
            execution.CancellationToken.ThrowIfCancellationRequested();
            var stage = TextExchangeFiles.CreateStage(destination.Parent, args.RequireResolvedFileAccess);
            try
            {
                var files = new[] { Yaml, Lock, Log, Manifest };
                foreach (var file in files)
                {
                    args.RequireResolvedFileAccess?.Invoke(Path.Combine(stage.FullName, file), true);
                    args.RequireResolvedFileAccess?.Invoke(Path.Combine(destination.FullName, file), true);
                }
                var result = provider.ExportAsDocuments(stage, BaseName);
                return Publish(stage, destination, projectPath, inventory, result.State.ToString(),
                    () => result.Messages.Select(m => m.Message).ToArray(),
                    args.RequireResolvedFileAccess, execution.CancellationToken, drives.ToArray(), failsafe.ToArray());
            }
            finally { TextExchangeFiles.Cleanup(stage); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var failure = _session.RecordReadFailure(ex);
            return CommandResult.CreateFailure(EngineeringFailure.Describe(failure), failure);
        }
    }

    internal static bool IsDriveItem(DeviceItem item) => item.GetService<DriveObjectContainer>() != null;

    internal static IEnumerable<DeviceItem> Tree(IEnumerable<DeviceItem> items) =>
        items.SelectMany(item => new[] { item }.Concat(Tree(item.DeviceItems)));
#endif

    internal static Device[] AllDevices(Project project) =>
        project.Devices.Concat(project.UngroupedDevicesGroup.Devices)
            .Concat(project.DeviceGroups.SelectMany(GroupDevices)).ToArray();

    private static IEnumerable<Device> GroupDevices(DeviceUserGroup group) =>
        group.Devices.Concat(group.Groups.SelectMany(GroupDevices));

    internal static bool IsDeviceProxy(string typeIdentifier)
    {
        if (string.IsNullOrWhiteSpace(typeIdentifier))
            throw new InvalidOperationException("Cannot check for device proxies without a device type identifier.");

        // System:IPIProxy.Device is a Portal proxy. GSD identifiers include arbitrary vendor filenames.
        return typeIdentifier.StartsWith("System:", StringComparison.OrdinalIgnoreCase)
            && typeIdentifier.IndexOf("Proxy", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    internal static CommandResult Publish(DirectoryInfo stage, DirectoryInfo destination, string projectPath,
        string[] inventory, string nativeState, Func<string[]> messages, Action<string, bool>? check, CancellationToken token,
        string[]? startdriveDevices = null, string[]? knownFailsafeDevices = null)
    {
        CommandResult Reject(string reason) => CommandResult.CreateFailure(reason,
            new { projectPath, nativeState, messages = messages(), startdriveDevices, knownFailsafeDevices });

        if (nativeState is not ("Success" or "PartialSuccess"))
            return Reject("Siemens hardware declaration export failed.");

        HardwareDeclarationDocument document;
        string[] exported;
        string[] skipped;
        try
        {
            document = ReadExport(stage, token);
            exported = document.DeviceNames;
            skipped = Skipped(inventory, exported);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Reject($"Hardware declaration package validation failed. {ex.Message}");
        }

        document.Safety.HasKnownDevices = knownFailsafeDevices?.Length > 0;
        bool complete = skipped.Length == 0 && nativeState == "Success";
        var data = CommandArtifactSupport.SerializeJson(new
        {
            projectPath,
            nativeState,
            deviceCoverage = complete ? "complete" : "partial",
            safety = document.Safety.Report(),
            deviceCount = inventory.Length,
            exportedDeviceCount = exported.Length,
            exportedDevices = exported,
            skippedDevices = skipped,
            startdriveDevices,
            knownFailsafeDevices,
            outputPath = destination.FullName,
            yamlPath = Path.Combine(destination.FullName, Yaml),
            lockPath = Path.Combine(destination.FullName, Lock),
            manifestPath = Path.Combine(destination.FullName, Manifest),
            logPath = Path.Combine(destination.FullName, Log)
        });
        token.ThrowIfCancellationRequested();
        TextExchangeFiles.NewDirectory(destination.FullName, check);
        WriteManifest(stage, nativeState, inventory, document, startdriveDevices, knownFailsafeDevices);
        token.ThrowIfCancellationRequested();
        Directory.Move(stage.FullName, destination.FullName);
        return CommandResult.CreateSuccess(data, (complete ? "Exported" : "Partial hardware declaration export for") +
            $" {exported.Length} of {inventory.Length} devices. Review the Siemens log for unsupported details.");
    }
}
