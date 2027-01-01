#if OPENTIA_NATIVE_V211
using OpenTiaToolkit.Core.Commands;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using YamlDotNet.RepresentationModel;
using static OpenTiaToolkit.Core.Services.HardwareDeclarationDocument;
using static OpenTiaToolkit.Core.Services.HardwareDeclarationPackage;

namespace OpenTiaToolkit.Core.Services;

internal sealed partial class HardwareDeclarationImport
{
    private static HardwareDeclarationDocument CaptureBaseline(HwdProvider provider, CancellationToken token, string? retainedStation)
    {
        var stage = TextExchangeFiles.CreateStage();
        try
        {
            token.ThrowIfCancellationRequested();
            var export = provider.ExportAsDocuments(stage, BaseName);
            if (export.State != HwdDocumentResultState.Success)
                throw new InvalidDataException("Existing hardware requires a complete declaration export.");
            var doc = ReadExport(stage, token);
            var diagnostics = new List<string>();
            CheckLog(stage, Log, diagnostics, token);
            if (diagnostics.Count != 0)
                throw new InvalidDataException("Existing hardware export contains warnings.");
            var reader = new HardwareDeclarationInspection();
            var data = (JsonElement)reader.Inspect(Path.Combine(stage.FullName, Yaml), null).Data!;
            if (reader.Input.Check(data, retainedStation).Length != 0)
                throw new InvalidDataException("Existing hardware declaration is inspection-only.");
            return doc;
        }
        finally { TextExchangeFiles.Cleanup(stage); }
    }

    private CommandResult Apply(Project project, ExclusiveAccess access, HwdProvider provider,
        HardwareDeclarationInput input, string hash, CommandExecutionContext execution, HardwareDeclarationDocument? baseline, PlcCredentialPair? pair)
    {
        var token = execution.CancellationToken;
        void Checkpoint(string stageName)
        {
            execution.ReportProgress(stageName);
            token.ThrowIfCancellationRequested();
        }
        var projectPath = project.Path.FullName;
        var stage = TextExchangeFiles.CreateStage();
        var status = "notStarted";
        string? nativeState = null;
        var messages = new List<string>();
        var diagnostics = new List<string>();
        bool invoked = false;
        object? rollbackChecks = null;
        int? observedDevices = null;
        object[]? verifiedIo = null;
        object Report(bool verified) => CommandArtifactSupport.SerializeJson(new
        {
            additive = baseline != null, dryRun = false, previewHash = hash, projectPath, nativeImportPerformed = invoked && baseline == null,
            hardwareApiInvoked = invoked && baseline != null,
            provisionStation = pair?.Station,
            credentialsProvisioned = pair == null ? null : PlcCredentialPair.Outcome(status, verified),
            transactionStatus = status, nativeState, messages, diagnostics, observedDevices,
            applied = status == "unknown" ? (bool?)null : status == "committed",
            verified, verifiedIo, rollbackChecks, rollbackVerified = status == "rolledBack",
            recoveryRequired = status == "unknown" || (status == "committed" && !verified),
            saved = false, compilePerformed = false
        });

        try
        {
            var directory = stage.CreateSubdirectory("input");
            if (baseline == null) input.Stage(directory);
            Checkpoint("Before hardware import");
            using (var transaction = access.Transaction(project, "Import and verify hardware declaration"))
            {
                status = "pending";
                token.ThrowIfCancellationRequested();
                invoked = true;
                if (baseline == null)
                {
                    var imported = provider.ImportFromDocuments(directory, BaseName, HwdImportDocumentOptions.None);
                    nativeState = imported.State.ToString();
                    messages.AddRange(imported.Messages.Select(m => m.Message));
                    observedDevices = HardwareDeclarationExport.AllDevices(project).Length;
                    CheckLog(directory, "log_import_Hardware.hwd.log", diagnostics, token);
                    if (imported.State != HwdDocumentResultState.Success)
                        throw new InvalidDataException("Siemens did not report complete import success.");
                }
                else
                {
                    AddHardware(project, input.Document, input.Extension, token);
                    observedDevices = HardwareDeclarationExport.AllDevices(project).Length;
                }
                Checkpoint("Before hardware verification");
                VerifyHardware(project, input, baseline, token);
                var output = stage.CreateSubdirectory("verify");
                var exported = provider.ExportAsDocuments(output, BaseName);
                if (exported.State != HwdDocumentResultState.Success)
                    throw new InvalidDataException("Native verification export failed.");
                var actual = ReadExport(output, token);
                CheckLog(output, Log, diagnostics, token);
                if (baseline != null && diagnostics.Count != 0)
                    throw new InvalidDataException("Additive verification export contains warnings.");
                input.Compare(actual, baseline);
                if (pair != null)
                {
                    Checkpoint("Before credential provisioning");
                    ConfigurePlc(project, pair, token, write: true);
                }
                Checkpoint("Before hardware commit");
                transaction.CommitOnDispose();
            }
            status = "committed";
            verifiedIo = VerifyHardware(project, input, baseline);
            if (pair != null)
            {
                ConfigurePlc(project, pair, CancellationToken.None, write: false);
                return CommandResult.CreateSuccess(Report(true),
                    "Imported and provisioned the new PLC in memory. Compile the device before deciding whether to save.");
            }
            return CommandResult.CreateSuccess(Report(true),
                "Imported and verified hardware in memory. Review diagnostics and compile separately before saving.");
        }
        catch (Exception ex)
        {
            var failure = _session.RecordReadFailure(ex);
            if (status == "pending")
            {
                status = "unknown";
                try
                {
                    if (project.Path.FullName == projectPath)
                    {
                        var devices = HardwareDeclarationExport.AllDevices(project);
                        if (baseline == null)
                        {
                            if (devices.Length == 0 && !project.Subnets.Any() && !project.IsModified) status = "rolledBack";
                        }
                        else
                        {
                            rollbackChecks = new { modified = project.IsModified, exportVerified = false };
                            var restored = CaptureBaseline(provider, CancellationToken.None, input.Extension?.Remote);
                            var modified = project.IsModified;
                            var yamlMatches = baseline.YamlHash == restored.YamlHash;
                            var lockMatches = baseline.LockHash == restored.LockHash;
                            var inventoryMatches = HardwareDeclarationAddition.Covers(restored,
                                devices.Select(d => d.Name), project.Subnets.Select(s => s.Name));
                            var ioMatches = ExistingIoMatches(project, input, baseline, CancellationToken.None);
                            rollbackChecks = new { modified, exportVerified = true, yamlMatches, lockMatches, inventoryMatches, ioMatches };
                            if (!modified && yamlMatches && lockMatches && inventoryMatches && ioMatches) status = "rolledBack";
                        }
                    }
                }
                catch (Exception readError) { _session.RecordReadFailure(readError); }
            }
            if (pair != null)
                return CommandResult.CreateFailure($"PLC provisioning transaction {status}. Check the target and credential policy before retrying.", Report(false));
            var reason = ex is OperationCanceledException ? "Import cancelled." : EngineeringFailure.Describe(failure);
            return CommandResult.CreateFailure($"Hardware import {status}. {reason}", Report(false), failure);
        }
        finally { TextExchangeFiles.Cleanup(stage); }
    }

    private static void ConfigurePlc(Project project, PlcCredentialPair pair, CancellationToken token, bool write)
    {
        var station = HardwareDeclarationExport.AllDevices(project).Single(d => d.Name == pair.Station);
        var cpu = station.DeviceItems.Single(i => i.PositionNumber == 1 &&
            i.TypeIdentifier == $"OrderNumber:{PlcCredentialPair.Article}/{PlcCredentialPair.Version}");
        var level = cpu.GetService<PlcAccessLevelProvider>();
        var secret = cpu.GetService<PlcMasterSecretConfigurator>();
        if (level == null || secret == null || level.PlcProtectionAccessLevel != PlcProtectionAccessLevel.NoAccess)
            throw new InvalidDataException("Unexpected PLC access protection.");
        if (write)
        {
            if (secret.MasterSecretConfiguration != MasterSecretConfiguration.WithoutPassword)
                throw new InvalidDataException("PLC already protected.");
            token.ThrowIfCancellationRequested();
            level.SetPassword(PlcProtectionAccessLevel.FullAccess, pair.Access);
            token.ThrowIfCancellationRequested();
            secret.Protect(pair.Confidential);
        }
        if (level.PlcProtectionAccessLevel != PlcProtectionAccessLevel.NoAccess ||
            secret.MasterSecretConfiguration != MasterSecretConfiguration.WithPassword)
            throw new InvalidDataException("PLC protection readback failed.");
    }

    private static void CheckLog(DirectoryInfo directory, string name, List<string> diagnostics, CancellationToken token)
    {
        var file = new FileInfo(Path.Combine(directory.FullName, name));
        WaitForLog(file, token);
        var lines = Encoding.UTF8.GetString(TextExchangeFiles.Read(file)).Split('\n');
        bool failed = false;
        foreach (var line in lines)
        {
            if (line.Contains(" ERROR:") || line.Contains(" ERROR :") || line.Contains(" FATAL:") || line.Contains(" FATAL :"))
                failed = true;
            else if (!line.Contains(" WARN :") && !line.Contains(" WARN:")) continue;
            diagnostics.Add(line.Trim());
        }
        if (failed) throw new InvalidDataException("The native hardware log contains errors.");
    }

    private static bool ExistingIoMatches(Project project, HardwareDeclarationInput input, HardwareDeclarationDocument baseline,
        CancellationToken token) => input.Extension == null ||
        input.Extension.ExistingIoHash == HardwareIoRange.SnapshotHash(ExistingRanges(project, baseline, input.Extension.Station, token));

    private static object[] VerifyHardware(Project project, HardwareDeclarationInput input,
        HardwareDeclarationDocument? baseline, CancellationToken token = default)
    {
        var doc = input.Document;
        var verified = new List<object>();
        var ranges = new List<HardwareIoRange>();
        string Name(string id) => input.Extension != null && baseline != null && baseline.Objects.ContainsKey(id)
            ? baseline.ProjectName(id) : input.ProjectName(id);
        var expectedRanges = input.Extension?.Ranges.ToList();
        var devices = HardwareDeclarationExport.AllDevices(project);
        int expectedDevices = doc.DeviceIds.Length + (baseline?.DeviceIds.Length ?? 0) - (input.Extension == null ? 0 : input.Extension.Member == null ? 1 : 2);
        if (devices.Length != expectedDevices || devices.Any(d => HardwareDeclarationExport.IsDeviceProxy(d.TypeIdentifier)))
            throw new InvalidDataException("Unexpected device inventory or device proxy.");
        var networks = new Dictionary<string, NetworkInterface>(StringComparer.Ordinal);
        foreach (var station in Rows(doc.Root, "Devices"))
        {
            var id = Required(station, "Name");
            var device = devices.Single(d => d.Name == Name(id));
            var items = HardwareDeclarationExport.Tree(device.DeviceItems).Distinct().ToArray();
            foreach (var candidate in items)
            {
                token.ThrowIfCancellationRequested();
                if (HardwareDeclarationSafety.IsKnownType(candidate.TypeIdentifier))
                    throw new InvalidDataException("Known failsafe hardware cannot be verified from a hardware declaration.");
                if (HardwareDeclarationExport.IsDriveItem(candidate))
                    throw new InvalidDataException($"Startdrive configuration on '{device.Name}' cannot be verified from a hardware declaration.");
            }
            foreach (var module in Rows(station, "Modules"))
            {
                var key = id + "/" + Required(module, "Name");
                var type = (YamlMappingNode)module.Children["TypeIdentifier"];
                var identifier = "OrderNumber:" + Required(type, "OrderNumber") + "/" + Required(type, "Version");
                var item = items.SingleOrDefault(i => i.Name == Name(key) && i.PositionNumber.ToString() == Required(module, "Slot")
                    && i.TypeIdentifier == identifier) ?? throw new InvalidDataException($"Module readback failed at {key}.");
                var descendants = HardwareDeclarationExport.Tree(new[] { item }).Distinct().ToArray();
                foreach (var io in Rows(module, "Submodules").Concat(new[] { module }))
                {
                    if (!io.Children.TryGetValue("IoConfiguration", out var config)) continue;
                    foreach (var direction in new[] { "Input", "Output" })
                    {
                        var start = Field((YamlMappingNode)config, direction + "Address");
                        if (start == null) continue;
                        // Generated submodule names can differ from the YAML ID. Bind by
                        // position under this module so a sibling cannot satisfy the check.
                        var subSlot = io == module ? null : Required(io, "Slot");
                        var candidates = subSlot == null ? descendants :
                            item.DeviceItems.Where(child => child.PositionNumber.ToString() == subSlot).ToArray();
                        var matches = candidates.SelectMany(i => i.Addresses, (owner, address) => new { owner, address })
                            .Where(a => a.address.IoType.ToString() == direction && a.address.StartAddress.ToString() == start)
                            .ToArray();
                        if (matches.Length != 1 || (subSlot != null && candidates.Length != 1))
                            throw new InvalidDataException($"IO address readback failed at {key} ({direction} {start}).");
                        var address = matches[0].address;
                        if (baseline != null && address.Length != HardwareDeclarationAddition.LengthBits(identifier, direction))
                            throw new InvalidDataException($"IO length differs from the preview at {key} ({direction}).");
                        var range = new HardwareIoRange(input.IoController(id), direction, key, address.StartAddress, address.Length);
                        ranges.Add(range);
                        if (id == input.Extension?.Remote)
                            expectedRanges!.Add(new HardwareIoRange(input.Extension.Station, direction,
                                device.Name + "/" + matches[0].owner.Name, address.StartAddress, address.Length));
                        verified.Add(new
                        {
                            module = key, typeIdentifier = item.TypeIdentifier, slot = item.PositionNumber,
                            submoduleSlot = subSlot == null ? (int?)null : matches[0].owner.PositionNumber,
                            direction, startAddress = address.StartAddress, lengthBits = address.Length,
                            controller = range.Controller, endAddress = range.End
                        });
                    }
                }
                var ports = Rows(module, "Interfaces").ToArray();
                if (ports.Length == 0) continue;
                var candidatesByName = descendants.Select(i => (i.Name, Network: i.GetService<NetworkInterface>()))
                    .Where(i => i.Network != null).ToArray();
                if (candidatesByName.Length != ports.Length)
                    throw new InvalidDataException($"Network interface count differs at {key}.");
                foreach (var port in ports)
                {
                    var reference = key + "/" + Required(port, "Name");
                    // Preserve single-interface matching. Never guess a multi-interface binding by order or IP.
                    var matches = reference == input.Extension?.Reference
                        ? candidatesByName.Where(i => i.Name == input.Extension.InterfaceName).ToArray()
                        : ports.Length == 1 ? candidatesByName :
                        candidatesByName.Where(i => i.Name == Name(reference)).ToArray();
                    if (matches.Length != 1)
                        throw new InvalidDataException($"Missing or ambiguous interface at {reference}.");
                    var network = matches[0].Network!;
                    if (ports.Length > 1 && (network.Nodes.Count != 1 ||
                        network.Nodes.Single().Name != Required(port, "Label")))
                        throw new InvalidDataException($"Interface node label differs at {reference}.");
                    networks.Add(reference, network);
                    foreach (var address in Rows(port, "Addresses"))
                    {
                        var ip = Required(address, "Address").Split('/')[0];
                        if (!network.Nodes.Any(n => n.GetAttribute("Address")?.ToString() == ip))
                            throw new InvalidDataException($"IP address readback failed at {reference}.");
                    }
                }
            }
        }

        if (project.Subnets.Count != (input.Extension == null ? Rows(doc.Root, "SimaticSubnets").Count() : 0) +
            (baseline == null ? 0 : Rows(baseline.Root, "SimaticSubnets").Count()))
            throw new InvalidDataException("Subnet inventory differs.");
        foreach (var subnet in Rows(doc.Root, "SimaticSubnets"))
        {
            var name = Name(Required(subnet, "Name"));
            if (!project.Subnets.Any(s => s.Name == name) || Rows(subnet, "Interfaces").Any(link =>
                !networks[Required(link, "Ref")].Nodes.Any(n => n.ConnectedSubnet?.Name == name)))
                throw new InvalidDataException("Subnet binding differs.");
        }
        foreach (var system in Rows(doc.Root, "IoSystems"))
        {
            var name = Name(Required(system, "Name"));
            foreach (var controller in Rows(system, "ControllerInterfaces"))
                if (networks[Required(controller, "Ref")].IoControllers.Count(c => c.IoSystem?.Name == name) != 1)
                    throw new InvalidDataException($"Missing or ambiguous IO controller for {name}.");
            foreach (var member in Rows(system, "DeviceInterfaces"))
            {
                var reference = Required(member, "Ref");
                var connectors = networks[reference].IoConnectors.Where(c => c.ConnectedToIoSystem?.Name == name).ToArray();
                if (connectors.Length != 1)
                    throw new InvalidDataException($"Missing or ambiguous IO membership at {reference}.");
                var number = PnDeviceNumber(member);
                if (number.HasValue && connectors[0].GetAttribute("PnDeviceNumber")?.ToString() != number.Value.ToString())
                    throw new InvalidDataException($"PROFINET device number differs at {reference}.");
            }
        }
        if (input.Extension != null && baseline != null &&
            HardwareIoRange.SnapshotHash(expectedRanges!) != HardwareIoRange.SnapshotHash(
                ExistingRanges(project, baseline, input.Extension.Station, token)))
            throw new InvalidDataException("Existing IO ranges changed during extension.");
        HardwareIoRange.CheckOverlaps(ranges);
        return verified.ToArray();
    }
}
#endif
