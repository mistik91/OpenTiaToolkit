using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTiaToolkit.Core.Commands;
using OpenTiaToolkit.Core.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using static OpenTiaToolkit.Core.Services.HardwareDeclarationExport;
using static OpenTiaToolkit.Core.Services.HardwareDeclarationPackage;

namespace OpenTiaToolkit.Tests.Services;

[TestClass]
public sealed class HardwareDeclarationTests
{
    [TestMethod]
    public void CoverageUsesTheOriginalDeviceNameAndIgnoresSubnetsAndChildren()
    {
        WithPackage(dir =>
        {
            var names = ReadExport(dir).DeviceNames;
            CollectionAssert.AreEqual(new[] { "My PLC" }, names);
            CollectionAssert.AreEqual(new[] { "Drive" }, Skipped(new[] { "Drive", "My PLC" }, names));
            Assert.AreEqual(0, Skipped(names, names).Length);
            Assert.ThrowsException<InvalidDataException>(() => Skipped(new[] { "Other" }, names));
        });
    }

    [DataTestMethod]
    [DataRow("Devices: []")]
    [DataRow("Devices: [{Name: Unmapped}]")]
    [DataRow("Devices: [{Name: MyPLC}, {Name: MyPLC}]")]
    public void RejectsUnverifiableYaml(string yaml)
    {
        WithPackage(dir =>
        {
            File.WriteAllText(Path.Combine(dir.FullName, Yaml), yaml);
            Assert.ThrowsException<InvalidDataException>(() => ReadExport(dir));
        });
    }

    [TestMethod]
    public void WaitsForPendingLogWriterAndRefreshesFileLength()
    {
        WithPackage(dir =>
        {
            using var writer = File.Create(Path.Combine(dir.FullName, Log));
            var finish = Task.Run(async () =>
            {
                await Task.Delay(150);
                writer.WriteByte(1);
                writer.Dispose();
            });
            CollectionAssert.AreEqual(new[] { "My PLC" }, ReadExport(dir).DeviceNames);
            finish.GetAwaiter().GetResult();
        });
    }

    [TestMethod]
    public void EmptyLogWaitCanBeCancelledWithoutPublication()
    {
        WithPackage(dir =>
        {
            File.WriteAllText(Path.Combine(dir.FullName, Log), "");
            using var cancellation = new CancellationTokenSource(100);
            Assert.ThrowsException<OperationCanceledException>(() => ReadExport(dir, cancellation.Token));
        });
    }

    [DataTestMethod]
    [DataRow(Log)]
    [DataRow(Lock)]
    [DataRow(Yaml)]
    public void RejectsIncompletePackage(string file)
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, file));
            Assert.ThrowsException<InvalidDataException>(() => ReadExport(dir));
        });
    }

    [TestMethod]
    public void ProxyPreflightChecksTheSystemTypeAndFailsClosedOnUnknownTypes()
    {
        Assert.IsTrue(IsDeviceProxy("System:IPIProxy.Device"));
        Assert.IsFalse(IsDeviceProxy("GSD:GSDML-V2.4-Vendor-Proxy-20261201.XML/D"));
        Assert.IsFalse(IsDeviceProxy("System:Device.ET200SP"));
        Assert.ThrowsException<InvalidOperationException>(() => IsDeviceProxy(""));
    }

    [DataTestMethod]
    [DataRow("Success", true, "partial")]
    [DataRow("Success", false, "complete")]
    [DataRow("PartialSuccess", false, "partial")]
    public void PublishedCoverageMatchesInventoryAndNativeState(string state, bool missingDrive, string coverage)
    {
        WithPackage(dir =>
        {
            var destination = Destination(dir);
            var inventory = missingDrive ? new[] { "My PLC", "Drive" } : new[] { "My PLC" };
            var result = Publish(dir, destination, "line.ap21_1", inventory, state, Array.Empty<string>, null, default);
            Assert.IsTrue(result.Success, result.Message);
            var data = (JsonElement)result.Data!;
            Assert.AreEqual(coverage, data.GetProperty("deviceCoverage").GetString());
            Assert.AreEqual(state, data.GetProperty("nativeState").GetString());
            Assert.AreEqual(1, data.GetProperty("exportedDeviceCount").GetInt32());
            Assert.AreEqual(missingDrive ? 1 : 0, data.GetProperty("skippedDevices").GetArrayLength());
            var read = Inspect(destination);
            Assert.AreEqual(coverage, read.GetProperty("provenance").GetProperty("deviceCoverage").GetString());
        });
    }

    [DataTestMethod]
    [DataRow("Success")]
    [DataRow("Failure")]
    [DataRow("PartialSuccess")]
    public void UnusableExportRetainsNativeMessagesWithoutPublishing(string state)
    {
        WithPackage(dir =>
        {
            var destination = Destination(dir);
            File.Delete(Path.Combine(dir.FullName, Yaml));
            var result = Publish(dir, destination, "line.ap21_1", new[] { "Drive" }, state,
                () => new[] { "Unsupported drive" }, null, default);
            Assert.IsFalse(result.Success);
            var data = JsonSerializer.SerializeToElement(result.Data);
            Assert.AreEqual(state, data.GetProperty("nativeState").GetString());
            Assert.AreEqual("Unsupported drive", data.GetProperty("messages")[0].GetString());
            Assert.IsFalse(Directory.Exists(destination.FullName));
        });
    }

    [TestMethod]
    public void PublishingHonorsCancellationAndRechecksDestinationBeforeMoving()
    {
        WithPackage(dir =>
        {
            var destination = Destination(dir);
            void Move(CancellationToken token) => Publish(dir, destination, "line.ap21_1", new[] { "My PLC" },
                "Success", Array.Empty<string>, null, token);
            Assert.ThrowsException<OperationCanceledException>(() => Move(new CancellationToken(true)));
            Assert.IsFalse(Directory.Exists(destination.FullName));
            destination.Create();
            var existing = Path.Combine(destination.FullName, Yaml);
            File.WriteAllText(existing, "original");
            Assert.ThrowsException<IOException>(() => Move(default));
            Assert.AreEqual("original", File.ReadAllText(existing));
            Assert.AreEqual(1, destination.GetFiles().Length);
        });
    }

    [TestMethod]
    public void HandwrittenInputNeedsNoCompanionsAndDoesNotExposeParameters()
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            File.Delete(Path.Combine(dir.FullName, Log));
            var source = Path.Combine(dir.FullName, Yaml);
            var text = File.ReadAllText(source) + "  Parameters: {Failsafe_Activated: True, MasterSecretConfiguration: privateValue}\n";
            File.WriteAllText(source, text);
            var data = Inspect(dir);
            Assert.AreEqual("unknown", data.GetProperty("provenance").GetProperty("deviceCoverage").GetString());
            Assert.IsFalse(data.GetProperty("nativeValidationPerformed").GetBoolean());
            Assert.IsTrue(data.GetProperty("safety").GetProperty("containsFailsafeParameters").GetBoolean());
            Assert.IsTrue(data.GetProperty("safety").GetProperty("containsProtectionSettings").GetBoolean());
            Assert.IsFalse(data.GetRawText().Contains("privateValue"));
            Assert.AreEqual(text, File.ReadAllText(source));
            Assert.AreEqual(1, dir.GetFiles().Length);
        });
    }

    [DataTestMethod]
    [DataRow(Yaml)]
    [DataRow(Lock)]
    public void EditedFileInvalidatesCoverage(string filename)
    {
        WithPackage(dir =>
        {
            var output = Destination(dir);
            Assert.IsTrue(Publish(dir, output, "line.ap21_1", new[] { "My PLC" }, "Success",
                Array.Empty<string>, null, default).Success);
            File.AppendAllText(Path.Combine(output.FullName, filename), "\n");
            var provenance = Inspect(output).GetProperty("provenance");
            Assert.AreEqual("stale", provenance.GetProperty("status").GetString());
            Assert.AreEqual("unknown", provenance.GetProperty("deviceCoverage").GetString());
        });
    }

    [DataTestMethod]
    [DataRow("{bad")]
    [DataRow("""{"Version":1,"TiaImExEntries":[]}""")]
    [DataRow("""{"Version":1,"Version":1,"TiaImExEntries":[]}""")]
    [DataRow("""{"Version":1,"SchemaFilePath":"external","TiaImExEntries":[]}""")]
    public void RejectsMalformedOrUnrelatedLock(string json)
    {
        WithPackage(dir =>
        {
            File.WriteAllText(Path.Combine(dir.FullName, Lock), json);
            Assert.ThrowsException<InvalidDataException>(() => Inspect(dir));
        });
    }

    [DataTestMethod]
    [DataRow("Devices: [{Name: PLC, Modules: [{Name: A, Slot: 1, TypeIdentifier: {OrderNumber: X}}, {Name: B, Slot: 1, TypeIdentifier: {OrderNumber: Y}}]}]")]
    [DataRow("Devices: [{Name: PLC, Modules: [{Name: A, Slot: 1, TypeIdentifier: {OrderNumber: X}, Interfaces: [{Name: X1, Addresses: [{Type: IPv4, Address: 300.1.1.1}]}]}]}]")]
    [DataRow("Devices: [{Name: PLC, Modules: [{Name: A, Slot: 1, TypeIdentifier: {OrderNumber: X}}]}]\nSimaticSubnets: [{Name: PN, Interfaces: [{Ref: Missing}]}]")]
    [DataRow("Devices: [&plc {Name: PLC}, *plc]")]
    public void RejectsStructuralConflicts(string yaml) => AssertInvalidDeclaration(yaml);

    private static void AssertInvalidDeclaration(string yaml)
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            File.WriteAllText(Path.Combine(dir.FullName, Yaml), yaml);
            Assert.ThrowsException<InvalidDataException>(() => Inspect(dir));
        });
    }

    private const string Network = """
        Devices:
        - Name: PLC
          Modules: [{Name: CPU, Slot: 1, TypeIdentifier: {OrderNumber: CPU}, Interfaces: [{Name: X1}], IoConfiguration: {InputAddress: 20}}]
        - Name: Remote
          Modules: [{Name: Head, Slot: 0, TypeIdentifier: {OrderNumber: IM}, Interfaces: [{Name: X1}], IoConfiguration: {InputAddress: 20, OutputAddress: 20}}]
        SimaticSubnets:
        - Name: PN
          Interfaces: [{Ref: PLC/CPU/X1}, {Ref: Remote/Head/X1}]
        IoSystems:
        - Name: IO
          ControllerInterfaces: [{Ref: PLC/CPU/X1}]
          DeviceInterfaces: [{Ref: Remote/Head/X1}]
        """;

    [DataTestMethod]
    [DataRow(2, true)]
    [DataRow(1, false)]
    [DataRow(0, false)]
    public void ReportsStationNumbersAndBlocksAmbiguousProfinetAssignments(int second, bool allowed)
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            var source = Path.Combine(dir.FullName, Yaml);
            var yaml = $$"""
                Devices:
                - Name: PLC
                  Modules: [{Name: CPU, Slot: 1, TypeIdentifier: {OrderNumber: CPU, Version: V2.9}, Interfaces: [{Name: X1}]}]
                - Name: Remote
                  Modules: [{Name: Head, Slot: 0, TypeIdentifier: {OrderNumber: IM, Version: V6.4}, Interfaces: [{Name: X1}]}]
                - Name: Remote2
                  Modules: [{Name: Head, Slot: 0, TypeIdentifier: {OrderNumber: IM, Version: V4.2}, Interfaces: [{Name: X1}]}]
                SimaticSubnets:
                - Name: PN
                  Interfaces: [{Ref: PLC/CPU/X1}, {Ref: Remote/Head/X1}, {Ref: Remote2/Head/X1}]
                IoSystems:
                - Name: IO
                  ControllerInterfaces: [{Ref: PLC/CPU/X1}]
                  DeviceInterfaces:
                  - Ref: Remote/Head/X1
                    Parameters: {PnDeviceNumber: 1}
                  - Ref: Remote2/Head/X1
                    Parameters: {PnDeviceNumber: {{second}} }
                """;
            File.WriteAllText(source, yaml);
            var reader = new HardwareDeclarationInspection();
            var data = (JsonElement)reader.Inspect(source, null).Data!;
            var member = data.GetProperty("ioSystems")[0].GetProperty("deviceInterfaces")[1];
            Assert.AreEqual("Remote2/Head/X1", member.GetProperty("reference").GetString());
            Assert.AreEqual(second, member.GetProperty("pnDeviceNumber").GetInt32());
            var result = HardwareDeclarationImport.Preview(data, "target", "session", false,
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), reader.Input);
            var preview = (JsonElement)result.Data!;
            Assert.AreEqual(allowed, preview.GetProperty("applyAvailable").GetBoolean());
            Assert.AreEqual(allowed, preview.TryGetProperty("previewHash", out _));
            if (!allowed) StringAssert.Contains(data.GetProperty("diagnostics").GetRawText(), "PnDeviceNumber");
        });
    }

    [TestMethod]
    public void VerifiesMultiInterfaceBindingsAndAllowsDeviceNumberReuseAcrossIoSystems()
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            File.WriteAllText(Path.Combine(dir.FullName, Yaml), """
                Devices:
                - Name: PLC
                  Modules: [{Name: CPU, Slot: 1, TypeIdentifier: {OrderNumber: CPU, Version: V2.9}, Interfaces: [{Name: X1, Label: X1}, {Name: X2, Label: X2}]}]
                - Name: Remote
                  Modules: [{Name: Head, Slot: 0, TypeIdentifier: {OrderNumber: IM, Version: V6.4}, Interfaces: [{Name: X1}]}]
                - Name: Remote2
                  Modules: [{Name: Head2, Slot: 0, TypeIdentifier: {OrderNumber: IM, Version: V4.2}, Interfaces: [{Name: X1}]}]
                SimaticSubnets:
                - Name: PN
                  Interfaces: [{Ref: PLC/CPU/X1}, {Ref: Remote/Head/X1}]
                - Name: PN2
                  Interfaces: [{Ref: PLC/CPU/X2}, {Ref: Remote2/Head2/X1}]
                IoSystems:
                - Name: IO
                  ControllerInterfaces: [{Ref: PLC/CPU/X1}]
                  DeviceInterfaces: [{Ref: Remote/Head/X1, Parameters: {PnDeviceNumber: 7}}]
                - Name: IO2
                  ControllerInterfaces: [{Ref: PLC/CPU/X2}]
                  DeviceInterfaces: [{Ref: Remote2/Head2/X1, Parameters: {PnDeviceNumber: 7}}]
                """);
            var path = Path.Combine(dir.FullName, Yaml);
            var original = File.ReadAllText(path);
            JsonElement Preview(string text, bool allowed, string? blocker = null)
            {
                File.WriteAllText(path, text);
                var reader = new HardwareDeclarationInspection();
                var source = (JsonElement)reader.Inspect(path, null).Data!;
                var result = HardwareDeclarationImport.Preview(source, "target", "session", false,
                    Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), reader.Input);
                var preview = (JsonElement)result.Data!;
                Assert.AreEqual(allowed, preview.GetProperty("applyAvailable").GetBoolean(), text);
                Assert.AreEqual(allowed, preview.TryGetProperty("previewHash", out _));
                if (blocker != null) StringAssert.Contains(preview.GetProperty("applyBlockers").GetRawText(), blocker);
                return source;
            }

            var report = Preview(original, true);
            var declared = new HardwareDeclarationDocument(File.ReadAllBytes(path), null);
            void WithMapping(string id, string mapped, bool allowed)
            {
                var entries = declared.Objects.Keys.Select(key => new
                {
                    Ref = key,
                    Parameters = new { Name = key == id ? mapped : key.Split('/').Last() }
                });
                File.WriteAllText(Path.Combine(dir.FullName, Lock),
                    JsonSerializer.Serialize(new { Version = 1, TiaImExEntries = entries }));
                Preview(original, allowed);
            }

            WithMapping("PLC/CPU/X2", "PROFINET interface_2", true);
            WithMapping("PLC/CPU/X2", "x1", false);
            WithMapping("IO2", "IO", false);
            WithMapping("PN2", "PN", false);
            File.Delete(Path.Combine(dir.FullName, Lock));
            var ports = report.GetProperty("devices")[0].GetProperty("modules")[0].GetProperty("interfaces");
            Assert.AreEqual("X2", ports[1].GetProperty("label").GetString());
            Preview(original.Replace("Label: X2", "Label: x1"), false, "distinct nonempty labels");
            Preview(original.Replace("ControllerInterfaces: [{Ref: PLC/CPU/X1}]",
                "ControllerInterfaces: [{Ref: PLC/CPU/X1}, {Ref: PLC/CPU/X2}]"), false, "exactly one controller interface");
            Preview(original.Replace("ControllerInterfaces: [{Ref: PLC/CPU/X2}]", "ControllerInterfaces: [{Ref: PLC/CPU/X1}]"),
                false, "Multiple IO system assignments");
            Preview(original.Replace("Interfaces: [{Ref: PLC/CPU/X2},", "Interfaces: [{Ref: PLC/CPU/X1}, {Ref: PLC/CPU/X2},"),
                false, "Multiple subnet assignments");
            // Swap controller subnet attachments while retaining distinct IO system assignments.
            Preview(original.Replace("PLC/CPU/X1}, {Ref: Remote/", "PLC/CPU/X2}, {Ref: Remote/")
                .Replace("PLC/CPU/X2}, {Ref: Remote2/", "PLC/CPU/X1}, {Ref: Remote2/"), false, "Conflicting subnets");
            Assert.AreEqual(0, report.GetProperty("diagnostics").GetArrayLength());
            Assert.AreEqual(2, report.GetProperty("ioSystems").GetArrayLength());
            foreach (var system in report.GetProperty("ioSystems").EnumerateArray())
                Assert.AreEqual(7, system.GetProperty("deviceInterfaces")[0].GetProperty("pnDeviceNumber").GetInt32());
        });
    }

    [DataTestMethod]
    [DataRow("-1")]
    [DataRow("65536")]
    [DataRow("invalid")]
    public void RejectsMalformedProfinetDeviceNumber(string value)
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            File.WriteAllText(Path.Combine(dir.FullName, Yaml), Network.Replace(
                "DeviceInterfaces: [{Ref: Remote/Head/X1}]", "DeviceInterfaces: [{Ref: Remote/Head/X1, Parameters: {PnDeviceNumber: " + value + "}}]"));
            Assert.ThrowsException<InvalidDataException>(() => Inspect(dir));
        });
    }

    [DataTestMethod]
    [DataRow(1, 20)]
    [DataRow(8, 20)]
    [DataRow(9, 21)]
    [DataRow(16, 21)]
    [DataRow(128, 35)]
    public void ChecksInclusiveIoByteRangesByControllerAndDirection(int bits, int last)
    {
        var first = new HardwareIoRange("PLC", "Input", "Remote/A", 20, bits);
        Assert.AreEqual((long)last, first.End);
        HardwareIoRange.CheckOverlaps(new[]
        {
            new HardwareIoRange("PLC", "Input", "Remote2/B", last + 1, 8),
            new HardwareIoRange("PLC", "Output", "Remote2/C", 20, 16),
            new HardwareIoRange("PLC2", "Input", "Remote2/D", 20, 16),
            first
        });
        var conflict = new HardwareIoRange("PLC", "Input", "Remote2/B", last, 8);
        var error = Assert.ThrowsException<InvalidDataException>(() => HardwareIoRange.CheckOverlaps(new[] { conflict, first }));
        StringAssert.Contains(error.Message, "Remote/A");
        StringAssert.Contains(error.Message, "Remote2/B");
    }

    [TestMethod]
    public void RejectsUnknownIoWidthsAndAvoidsWrappingEndAddresses()
    {
        Assert.ThrowsException<InvalidDataException>(() => new HardwareIoRange("PLC", "Output", "Remote/B", 0, 0));
        Assert.ThrowsException<InvalidDataException>(() => new HardwareIoRange("PLC", "Input", "Remote/A", -1, 8));
        Assert.AreEqual(2147483648L, new HardwareIoRange("PLC", "Input", "Remote/A", int.MaxValue, 9).End);
    }

    [TestMethod]
    public void Et200MpExampleKeepsBothDirectionsAtTheSameSubmoduleAddress()
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            var path = Path.Combine(dir.FullName, Yaml);
            var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Et200Mp.yml"));
            File.WriteAllText(path, text);
            var reader = new HardwareDeclarationInspection();
            var source = (JsonElement)reader.Inspect(path, null).Data!;
            Assert.AreEqual(0, reader.Input.Check(source).Length);
            var modules = source.GetProperty("devices")[1].GetProperty("modules");
            Assert.AreEqual(1, modules[0].GetProperty("slot").GetInt32());
            var combo = modules.EnumerateArray().Single(m => m.GetProperty("slot").GetInt32() == 6);
            Assert.AreEqual("6ES7 523-1BL00-0AA0", combo.GetProperty("orderNumber").GetString());
            var io = combo.GetProperty("submodules")[0].GetProperty("io");
            Assert.AreEqual(64, io.GetProperty("InputAddress").GetInt32());
            Assert.AreEqual(64, io.GetProperty("OutputAddress").GetInt32());

            File.WriteAllText(path, text.Replace("OutputAddress: '64'", "OutputAddress: '20'"));
            StringAssert.Contains(Inspect(dir).GetProperty("diagnostics").GetRawText(), "Repeated OutputAddress 20");
        });
    }

    [TestMethod]
    public void ResolvesIndependentIoOwnersAndBlocksSharedStationBeforeApply()
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            var source = Path.Combine(dir.FullName, Yaml);
            var yaml = """
                Devices:
                - Name: PLC1
                  Modules: [{Name: CPU1, Slot: 1, TypeIdentifier: {OrderNumber: CPU, Version: V2.9}, Interfaces: [{Name: X1}], IoConfiguration: {InputAddress: 10}}]
                - Name: PLC2
                  Modules: [{Name: CPU2, Slot: 1, TypeIdentifier: {OrderNumber: CPU, Version: V2.9}, Interfaces: [{Name: X1}]}]
                - Name: Remote1
                  Modules: [{Name: Head1, Slot: 0, TypeIdentifier: {OrderNumber: IM, Version: V6.4}, Interfaces: [{Name: X1}], IoConfiguration: {InputAddress: 20}}]
                - Name: Remote2
                  Modules: [{Name: Head2, Slot: 0, TypeIdentifier: {OrderNumber: IM, Version: V6.4}, Interfaces: [{Name: X1}], IoConfiguration: {InputAddress: 20}}]
                IoSystems:
                - Name: IO1
                  ControllerInterfaces: [{Ref: PLC1/CPU1/X1}]
                  DeviceInterfaces: [{Ref: Remote1/Head1/X1}]
                - Name: IO2
                  ControllerInterfaces: [{Ref: PLC2/CPU2/X1}]
                  DeviceInterfaces: [{Ref: Remote2/Head2/X1}]
                """;

            HardwareDeclarationInput Preview(string text, bool allowed)
            {
                File.WriteAllText(source, text);
                var reader = new HardwareDeclarationInspection();
                var report = (JsonElement)reader.Inspect(source, null).Data!;
                var result = HardwareDeclarationImport.Preview(report, "target", "session", false,
                    Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), reader.Input);
                var preview = (JsonElement)result.Data!;
                Assert.AreEqual(allowed, preview.GetProperty("applyAvailable").GetBoolean());
                Assert.AreEqual(allowed, preview.TryGetProperty("previewHash", out _));
                return reader.Input;
            }

            var input = Preview(yaml, true);
            Assert.AreEqual("PLC1", input.IoController("PLC1"));
            Assert.AreEqual("PLC1", input.IoController("Remote1"));
            Assert.AreEqual("PLC2", input.IoController("Remote2"));
            var shared = Preview(yaml.Replace("[{Ref: Remote2/Head2/X1}]", "[{Ref: Remote2/Head2/X1}, {Ref: Remote1/Head1/X1}]"), false);
            Assert.ThrowsException<InvalidDataException>(() => shared.IoController("Remote1"));
        });
    }

    [TestMethod]
    public void ComparesStartsByControllerAndDirectionOnlyWhenOwnershipIsKnown()
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            var source = Path.Combine(dir.FullName, Yaml);
            File.WriteAllText(source, Network);
            var report = Inspect(dir);
            var system = report.GetProperty("ioSystems")[0];
            Assert.AreEqual("Remote/Head/X1", system.GetProperty("members")[0].GetString());
            Assert.IsFalse(system.GetProperty("deviceInterfaces")[0].TryGetProperty("pnDeviceNumber", out _));
            Assert.AreEqual("PLC", report.GetProperty("inventory").GetProperty("controllers")[0].GetString());
            var diagnostics = report.GetProperty("diagnostics");
            Assert.AreEqual(1, diagnostics.GetArrayLength());
            StringAssert.Contains(diagnostics[0].GetString(), "Repeated InputAddress 20");

            File.AppendAllText(source, "\n- Name: Other\n  DeviceInterfaces: [{Ref: Remote/Head/X1}]\n");
            var uncertain = Inspect(dir).GetProperty("diagnostics").GetRawText();
            StringAssert.Contains(uncertain, "without confirmed controller ownership");
            Assert.IsFalse(uncertain.Contains("Repeated InputAddress"));
        });
    }

    [DataTestMethod]
    [DataRow("Interfaces: [{Ref: PLC/CPU/X1}, {Ref: Remote/Head/X1}]", "Interfaces: [{Ref: PLC/CPU/X1}, {Ref: PLC/CPU/X1}]")]
    [DataRow("DeviceInterfaces: [{Ref: Remote/Head/X1}]", "DeviceInterfaces: [{Ref: PLC/CPU/X1}]")]
    [DataRow("OrderNumber: IM", "OrderNumber: IM, FileName: vendor.xml, GsdId: X, GsdType: M")]
    [DataRow("OrderNumber: IM", "OrderNumber: IM, Version: [1, 2]")]
    public void RejectsConflictingInterfacesAndModuleTypes(string original, string replacement) =>
        AssertInvalidDeclaration(Network.Replace(original, replacement));

    [TestMethod]
    public void ReportsNestedGsdModuleRepeatedAtStationLevelWithoutDiscardingTheExport()
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            File.WriteAllText(Path.Combine(dir.FullName, Yaml), """
                Devices:
                - Name: Remote
                  Modules:
                  - Name: Head
                    Slot: 0
                    TypeIdentifier: {FileName: vendor.xml, GsdId: head, GsdType: DAP}
                    Submodules:
                    - {Name: Nested, Slot: 2, TypeIdentifier: {FileName: vendor.xml, GsdId: input, GsdType: M}}
                  - {Name: Input, Slot: 2, TypeIdentifier: {FileName: vendor.xml, GsdId: input, GsdType: M}}
                """);
            StringAssert.Contains(Inspect(dir).GetProperty("diagnostics").GetRawText(), "Repeated GSDML module at slot 2");
        });
    }

    private static void WithGsdml(Action<string, string> test)
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            var source = Path.Combine(dir.FullName, Yaml);
            var xml = Path.Combine(dir.FullName, "Vendor.xml");
            File.WriteAllText(source, """
                Devices:
                - Name: Remote
                  Modules:
                  - Name: Head
                    Slot: 0
                    TypeIdentifier: {FileName: vendor.xml, GsdId: head, GsdType: DAP}
                    Submodules:
                    - {Name: Nested, Slot: 2, TypeIdentifier: {FileName: vendor.xml, GsdId: input, GsdType: M}}
                    - {Name: Relative, Slot: 3, TypeIdentifier: {FileName: vendor.xml, GsdId: sub, GsdType: SM}}
                  - {Name: Output, Slot: 1, TypeIdentifier: {FileName: vendor.xml, GsdId: short, GsdType: M}}
                  - {Name: Input, Slot: 2, TypeIdentifier: {FileName: vendor.xml, GsdId: input, GsdType: M}}
                  - {Name: Extra, Slot: 6, TypeIdentifier: {FileName: vendor.xml, GsdId: extra, GsdType: M}}
                - Name: Other
                  Modules:
                  - {Name: OtherHead, Slot: 0, TypeIdentifier: {FileName: other.xml, GsdId: head, GsdType: DAP}}
                """);
            File.WriteAllText(xml, """
                <ISO15745Profile xmlns="http://www.profibus.com/GSDML/2003/11/DeviceProfile">
                  <ProfileBody><ApplicationProcess><DeviceAccessPointList>
                    <DeviceAccessPointItem ID="head"><UseableModules>
                      <ModuleItemRef ModuleItemTarget="long" UsedInSlots="1 3..4"/>
                      <ModuleItemRef ModuleItemTarget="input" FixedInSlots="2"/>
                      <ModuleItemRef ModuleItemTarget="extra" AllowedInSlots="6"/>
                    </UseableModules></DeviceAccessPointItem>
                  </DeviceAccessPointList></ApplicationProcess></ProfileBody>
                </ISO15745Profile>
                """);
            test(source, xml);
        });
    }

    [TestMethod]
    public void ComparesOnlyStationModulesWithExplicitGsdmlDefaults()
    {
        WithGsdml((source, xml) =>
        {
            var data = (JsonElement)new HardwareDeclarationInspection().Inspect(source, null, xml).Data!;
            Assert.IsFalse(data.GetProperty("nativeValidationPerformed").GetBoolean());
            var analysis = data.GetProperty("gsdmlAnalysis");
            Assert.AreEqual("other.xml", analysis.GetProperty("otherFiles")[0].GetString());
            Assert.AreEqual(1, analysis.GetProperty("stations").GetArrayLength());
            var slots = analysis.GetProperty("stations")[0].GetProperty("slots");
            Assert.AreEqual(5, slots.GetArrayLength());
            Assert.AreEqual("differentModule", slots[0].GetProperty("finding").GetString());
            Assert.AreEqual("long", slots[0].GetProperty("catalogModule").GetString());
            Assert.AreEqual("FixedInSlots", slots[1].GetProperty("catalogAttribute").GetString());
            Assert.AreEqual("sameModule", slots[1].GetProperty("finding").GetString());
            Assert.IsTrue(slots[1].GetProperty("multipleDeclarations").GetBoolean());
            Assert.AreEqual(2, slots[1].GetProperty("declarations").GetArrayLength());
            Assert.AreEqual("catalogOnly", slots[2].GetProperty("finding").GetString());
            Assert.AreEqual(4, slots[3].GetProperty("slot").GetInt32());
            Assert.AreEqual("noCatalogDefault", slots[4].GetProperty("finding").GetString());
        });
    }

    [DataTestMethod]
    [DataRow("head", "HEAD")]
    [DataRow("3..4", "4..3")]
    [DataRow("3..4", "1..65535")]
    [DataRow("3..4", "3..65536")]
    [DataRow("3..4", "2")]
    [DataRow("<ISO15745Profile", "<!DOCTYPE ISO15745Profile><ISO15745Profile")]
    [DataRow("</DeviceAccessPointList>", "<DeviceAccessPointItem ID='head'/></DeviceAccessPointList>")]
    public void RejectsUnsafeOrAmbiguousGsdml(string before, string after)
    {
        WithGsdml((source, xml) =>
        {
            File.WriteAllText(xml, File.ReadAllText(xml).Replace(before, after));
            Assert.ThrowsException<InvalidDataException>(() => new HardwareDeclarationInspection().Inspect(source, null, xml));
        });
    }

    [TestMethod]
    public void KeepsStationsSeparateAndLeavesGsdmlApplyBlocked()
    {
        WithGsdml((source, xml) =>
        {
            File.WriteAllText(source, File.ReadAllText(source).Replace("other.xml", "vendor.xml"));
            var reader = new HardwareDeclarationInspection();
            var data = (JsonElement)reader.Inspect(source, null, xml).Data!;
            var stations = data.GetProperty("gsdmlAnalysis").GetProperty("stations");
            Assert.AreEqual(2, stations.GetArrayLength());
            Assert.AreEqual("differentModule", stations[0].GetProperty("slots")[0].GetProperty("finding").GetString());
            Assert.AreEqual("catalogOnly", stations[1].GetProperty("slots")[0].GetProperty("finding").GetString());
            StringAssert.Contains(string.Join(" ", reader.Input.Check(data)), "GSDML");
        });
    }

    [TestMethod]
    public void CountsDeclarationOnlyPositionsAgainstTheGsdmlReportLimit()
    {
        WithGsdml((source, xml) =>
        {
            File.WriteAllText(xml, File.ReadAllText(xml).Replace("3..4", "3..16384"));
            File.WriteAllText(source, File.ReadAllText(source).Replace("Slot: 6", "Slot: 16385"));
            var error = Assert.ThrowsException<InvalidDataException>(() =>
                new HardwareDeclarationInspection().Inspect(source, null, xml));
            StringAssert.Contains(error.Message, "slot analysis limit");
        });
    }

    [DataTestMethod]
    [DataRow("GsdType: SM", "GsdType: unknown")]
    [DataRow("GsdType: SM", "GsdType: DAP")]
    [DataRow("vendor.xml, GsdId: input", "other.xml, GsdId: input")]
    public void RejectsAmbiguousStationOnlyWhenComparingProfiles(string before, string after)
    {
        WithGsdml((source, xml) =>
        {
            File.WriteAllText(source, File.ReadAllText(source).Replace(before, after));
            var plain = (JsonElement)new HardwareDeclarationInspection().Inspect(source, null).Data!;
            Assert.IsFalse(plain.TryGetProperty("gsdmlAnalysis", out _));
            Assert.ThrowsException<InvalidDataException>(() => new HardwareDeclarationInspection().Inspect(source, null, xml));
        });
    }

    [TestMethod]
    public void RequiresFilePolicyAndMatchingNameForGsdml()
    {
        WithGsdml((source, xml) =>
        {
            Assert.ThrowsException<UnauthorizedAccessException>(() =>
                new HardwareDeclarationInspection().Inspect(source, (path, output) =>
                {
                    Assert.IsFalse(output);
                    if (path == xml) throw new UnauthorizedAccessException();
                }, xml));
            var unrelated = Path.ChangeExtension(xml, "unrelated.xml");
            File.Copy(xml, unrelated);
            Assert.ThrowsException<InvalidDataException>(() => new HardwareDeclarationInspection().Inspect(source, null, unrelated));
        });
    }

    [DataTestMethod]
    [DataRow("6SL3210-1KE11-8AF2", true)]
    [DataRow("6sl5310-1BB10-1xFx", true)]
    [DataRow("6ES7 511-1AK02-0AB0", false)]
    public void DetectsPossibleDriveByArticleRatherThanDeviceName(string order, bool blocked)
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            var path = Path.Combine(dir.FullName, Yaml);
            File.WriteAllText(path, SimpleStation.Replace("Name: PLC", "Name: SINAMICS")
                .Replace("OrderNumber: CPU", "OrderNumber: " + order));
            var reader = new HardwareDeclarationInspection();
            var source = (JsonElement)reader.Inspect(path, null).Data!;
            Assert.AreEqual(blocked, source.GetProperty("diagnostics").GetRawText().Contains("SINAMICS"));
            Assert.AreEqual(blocked, string.Join(" ", reader.Input.Check(source)).Contains("SINAMICS"));
            var result = HardwareDeclarationImport.Preview(source, "target", "session", false, [], [], [], reader.Input);
            var report = (JsonElement)result.Data!;
            Assert.AreEqual(!blocked, report.GetProperty("applyAvailable").GetBoolean());
            Assert.AreEqual(!blocked, report.TryGetProperty("previewHash", out var hash) && hash.ValueKind == JsonValueKind.String);
            Assert.IsFalse(report.GetProperty("nativeImportPerformed").GetBoolean());
        });
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void StartdriveCoverageBlocksPreviewEvenWhenDeviceNamesAreComplete(bool skipped)
    {
        WithPackage(dir =>
        {
            var output = Destination(dir);
            WriteSimpleStation(dir);
            var inventory = skipped ? new[] { "PLC", "AxisA" } : new[] { "PLC" };
            var drive = inventory.Last();
            var result = Publish(dir, output, "line.ap21_1", inventory, "Success", Array.Empty<string>, null, default, [drive]);
            Assert.AreEqual(drive, ((JsonElement)result.Data!).GetProperty("startdriveDevices")[0].GetString());
            var reader = new HardwareDeclarationInspection();
            var source = (JsonElement)reader.Inspect(Path.Combine(output.FullName, Yaml), null).Data!;
            Assert.AreEqual(drive, source.GetProperty("provenance").GetProperty("startdriveDevices")[0].GetString());
            var preview = HardwareDeclarationImport.Preview(source, "target", "session", false, [], [], [], reader.Input);
            Assert.IsFalse(preview.Success);
            var report = (JsonElement)preview.Data!;
            StringAssert.Contains(report.GetProperty("blockers").GetRawText(), "Startdrive");
            Assert.IsFalse(report.TryGetProperty("previewHash", out var hash) && hash.ValueKind == JsonValueKind.String);
        });
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void EmptyAndLegacyDriveInventoriesStillAllowAnOrdinaryPlc(bool legacy)
    {
        WithPackage(dir =>
        {
            WriteSimpleStation(dir);
            var output = Destination(dir);
            Assert.IsTrue(Publish(dir, output, "line.ap21_1", ["PLC"], "Success", Array.Empty<string>, null, default,
                legacy ? null : Array.Empty<string>()).Success);
            var reader = new HardwareDeclarationInspection();
            var source = (JsonElement)reader.Inspect(Path.Combine(output.FullName, Yaml), null).Data!;
            Assert.AreEqual(!legacy, source.GetProperty("provenance").TryGetProperty("startdriveDevices", out var names));
            if (!legacy) Assert.AreEqual(0, names.GetArrayLength());
            var preview = HardwareDeclarationImport.Preview(source, "target", "session", false, [], [], [], reader.Input);
            var report = (JsonElement)preview.Data!;
            Assert.IsTrue(report.GetProperty("applyAvailable").GetBoolean());
            Assert.IsFalse(string.IsNullOrEmpty(report.GetProperty("previewHash").GetString()));
        });
    }

    [TestMethod]
    public void NullStartdriveInventoryIsNotALegacyManifest()
    {
        WithPackage(dir =>
        {
            var output = Destination(dir);
            Assert.IsTrue(Publish(dir, output, "line.ap21_1", ["My PLC"], "Success", Array.Empty<string>, null, default).Success);
            var path = Path.Combine(output.FullName, Manifest);
            var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            manifest["startdriveDevices"] = null;
            File.WriteAllText(path, manifest.ToJsonString());
            Assert.ThrowsException<InvalidDataException>(() => Inspect(output));
        });
    }

    [DataTestMethod]
    [DataRow("Other")]
    [DataRow("My PLC", "My PLC")]
    public void RejectsInconsistentStartdriveInventory(params string[] drives)
    {
        WithPackage(dir =>
        {
            var output = Destination(dir);
            Assert.IsTrue(Publish(dir, output, "line.ap21_1", ["My PLC"], "Success", Array.Empty<string>, null, default).Success);
            var path = Path.Combine(output.FullName, Manifest);
            var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            manifest["startdriveDevices"] = JsonSerializer.SerializeToNode(drives);
            File.WriteAllText(path, manifest.ToJsonString());
            Assert.ThrowsException<InvalidDataException>(() => Inspect(output));
        });
    }

    [TestMethod]
    public void RejectsContradictoryManifestEvenWhenHashesMatch()
    {
        WithPackage(dir =>
        {
            var output = Destination(dir);
            Assert.IsTrue(Publish(dir, output, "line.ap21_1", new[] { "My PLC", "Drive" }, "Success",
                Array.Empty<string>, null, default).Success);
            var manifest = Path.Combine(output.FullName, Manifest);
            var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(manifest))!;
            json["skippedDevices"] = new System.Text.Json.Nodes.JsonArray();
            File.WriteAllText(manifest, json.ToJsonString());
            Assert.ThrowsException<InvalidDataException>(() => Inspect(output));
        });
    }

    [DataTestMethod]
    [DataRow(Lock)]
    [DataRow(Manifest)]
    public void AppliesFilePolicyToDiscoveredCompanions(string file)
    {
        WithPackage(dir =>
        {
            var blocked = Path.Combine(dir.FullName, file);
            Assert.ThrowsException<UnauthorizedAccessException>(() =>
                new HardwareDeclarationInspection().Inspect(Path.Combine(dir.FullName, Yaml), (path, output) =>
                {
                    Assert.IsFalse(output);
                    if (path == blocked) throw new UnauthorizedAccessException();
                }));
        });
    }

    [DataTestMethod]
    [DataRow("false", @"C:\Line\Line.ap21_1", @"C:\Export\Hardware.yml")]
    [DataRow("invalid", @"C:\Line\Line.ap21_1", @"C:\Export\Hardware.yml")]
    [DataRow("true", @"C:Line.ap21_1", @"C:\Export\Hardware.yml")]
    [DataRow("true", @"\Line\Line.ap21_1", @"C:\Export\Hardware.yml")]
    [DataRow("true", @"C:\Line\Line.ap21_1", "Hardware.yml")]
    public void PreviewRejectsApplyAndAmbiguousPathsBeforeSourceAccess(string dryRun, string project, string source)
    {
        var args = new CommandArgs(new()
        {
            ["expected-project-path"] = project,
            ["source-path"] = source,
            ["dry-run"] = dryRun,
            ["confirm"] = true
        })
        { RequireResolvedFileAccess = (_, _) => Assert.Fail("Unexpected file access.") };
        Assert.IsNotNull(HardwareDeclarationImport.ValidateRequest(args));
    }

    [TestMethod]
    public void ExistingStationRequiresAdditiveAndBothReferencesBeforeFileAccess()
    {
        var values = new System.Collections.Generic.Dictionary<string, object?>
        {
            ["source-path"] = @"C:\Export\Hardware.yml",
            ["expected-project-path"] = @"C:\Line\Line.ap21_1",
            ["existing-station"] = "Remote1/Remote1Head/PROFINETinterface"
        };
        Assert.IsNotNull(HardwareDeclarationImport.ValidateRequest(new CommandArgs(values)));
        values["existing-controller"] = "MainPLC/SeedCPU/PROFINETinterface_1_1";
        Assert.IsNotNull(HardwareDeclarationImport.ValidateRequest(new CommandArgs(values)));
        values["additive"] = true;
        Assert.IsNull(HardwareDeclarationImport.ValidateRequest(new CommandArgs(values)));
        values["existing-station"] = " ";
        Assert.IsNotNull(HardwareDeclarationImport.ValidateRequest(new CommandArgs(values)));
    }

    [TestMethod]
    public void ApplyRequiresConfirmationAndReviewedHash()
    {
        var values = new System.Collections.Generic.Dictionary<string, object?>
        {
            ["source-path"] = @"C:\Export\Hardware.yml",
            ["expected-project-path"] = @"C:\Line\Line.ap21_1",
            ["dry-run"] = false
        };
        Assert.IsNotNull(HardwareDeclarationImport.ValidateRequest(new CommandArgs(values)));
        values["preview-sha256"] = "review";
        Assert.IsNotNull(HardwareDeclarationImport.ValidateRequest(new CommandArgs(values)));
        values["confirm"] = true;
        Assert.IsNull(HardwareDeclarationImport.ValidateRequest(new CommandArgs(values)));
        var review = new HardwareReview();
        review.Remember("review");
        Assert.IsFalse(HardwareReview.Matches(review.Take(), "changed", "review"));
        Assert.IsFalse(HardwareReview.Matches(review.Take(), "review", "review"));
        review.Remember("review");
        Assert.IsTrue(HardwareReview.Matches(review.Take(), "review", "review"));
        Assert.IsFalse(HardwareReview.Matches(review.Take(), "review", "review"));
    }

    [TestMethod]
    public void AdditivePreviewRequiresCompleteCleanDisjointBaselineAndBindsItsContents()
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            var path = Path.Combine(dir.FullName, Yaml);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Et200MpAddition.yml"), path, true);
            var reader = new HardwareDeclarationInspection();
            var data = (JsonElement)reader.Inspect(path, null).Data!;
            var existing = SimpleStation.Replace("PLC", "Existing");
            JsonElement Preview(string yaml, bool modified = false, string device = "Existing", bool additive = true)
            {
                var baseline = new HardwareDeclarationDocument(System.Text.Encoding.UTF8.GetBytes(yaml), null);
                return (JsonElement)HardwareDeclarationImport.Preview(data, "target", "session", modified,
                    [device], [], [], reader.Input, additive, additive ? baseline : null).Data!;
            }
            var hash = Preview(existing).GetProperty("previewHash").GetString();
            Assert.AreNotEqual(hash, Preview(existing.Replace("Slot: 1", "Slot: 2")).GetProperty("previewHash").GetString());
            foreach (var blocked in new[] { Preview(existing, modified: true), Preview(existing, additive: false),
                Preview(existing, device: "Missing"), Preview(SimpleStation.Replace("PLC", "mainplc"), device: "mainplc"),
                Preview(existing.Replace("Slot: 1", "Slot: 1, SafetyMode: True")) })
                Assert.IsFalse(blocked.TryGetProperty("previewHash", out _));
        });
    }

    [DataTestMethod]
    [DataRow("PROFINETinterface_1_1", "CPU", "identifiers")]
    [DataRow("192.168.10.2/24", "192.168.11.2/24", "same /24")]
    [DataRow("192.168.10.2/24", "192.168.10.01/24", "canonical")]
    [DataRow("192.168.10.2/24", "192.168.10.255/24", "host addresses")]
    [DataRow("192.168.10.2/24", "192.168.10.0/24", "host addresses")]
    [DataRow("Remote1Head\n    Slot: 1", "Remote1Head\n    Slot: 0", "slot 1")]
    [DataRow("Slot: 2", "Slot: 0", "starting at 2")]
    [DataRow("InputAddress: '32'", "InputAddress: '21'", "Overlapping Input")]
    [DataRow("OutputAddress: '64'", "OutputAddress: '39'", "Overlapping Output")]
    [DataRow("InputAddress: '64'", "InputAddress: '47'", "Overlapping Input")]
    [DataRow("InputAddress: '32'", "OutputAddress: '32'", "direction")]
    [DataRow("192.168.10.2/24", "192.168.10.1/24", "duplicate IP")]
    [DataRow("192.168.10.2/24", "192.168.10.2/16", "layout")]
    [DataRow("6ES7 155-5AA01-0AB0", "Other", "layout")]
    [DataRow("Name: SeedPN", "Name: SeedPN\n  S7SubnetId: 123-1", "layout")]
    public void AdditivePreviewBlocksConflictsAndUnqualifiedLayouts(string original, string replacement, string reason)
    {
        HardwareDeclarationDocument Parse(string text) => new(System.Text.Encoding.UTF8.GetBytes(text), null);
        var yaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Et200MpAddition.yml")).Replace("\r\n", "\n");
        var baseline = Parse(SimpleStation);
        var issues = HardwareDeclarationAddition.Check(baseline, ["PLC"], [], Parse(yaml.Replace(original, replacement)));
        StringAssert.Contains(string.Join(" ", issues), reason);
    }

    [TestMethod]
    public void AdditiveVerificationRejectsDriftAndRemovalOfExistingHardware()
    {
        HardwareDeclarationDocument Parse(string text) => new(System.Text.Encoding.UTF8.GetBytes(text), null);
        var existing = SimpleStation.Replace("PLC", "Existing");
        var combined = existing.Substring(0, existing.Length - 1) + ", " + SimpleStation.Substring("Devices: [".Length);
        var baseline = Parse(existing);
        var input = new HardwareDeclarationInput("test", [], null, Parse(SimpleStation),
            new System.Collections.Generic.Dictionary<string, string>());
        input.Compare(Parse(combined), baseline);
        foreach (var changed in new[] { SimpleStation, combined.Replace("Existing", "Changed"),
            combined.Replace("Existing,", "Existing, Extra: true,"), combined.Replace("Slot: 1", "Slot: 2") })
            Assert.ThrowsException<InvalidDataException>(() => input.Compare(Parse(changed), baseline));
    }

    private const string SimpleStation = "Devices: [{Name: PLC, Modules: [{Name: CPU, Slot: 1, TypeIdentifier: {OrderNumber: CPU, Version: V1.0}}]}]";

    [TestMethod]
    public void StagingUsesReviewedBytesAndIgnoresUnrelatedFiles()
    {
        WithPackage(dir =>
        {
            var path = Path.Combine(dir.FullName, Yaml);
            File.WriteAllText(path, SimpleStation);
            File.Delete(Path.Combine(dir.FullName, Lock));
            var reader = new HardwareDeclarationInspection();
            var data = (JsonElement)reader.Inspect(path, null).Data!;
            Assert.AreEqual(0, reader.Input.Check(data).Length);
            Assert.AreEqual("CPU", reader.Input.ProjectName("PLC/CPU"));
            File.WriteAllText(path, "changed");
            File.WriteAllText(Path.Combine(dir.FullName, Lock), "{bad");
            var stage = dir.CreateSubdirectory("apply");
            reader.Input.Stage(stage);
            Assert.AreEqual(1, stage.GetFiles().Length);
            Assert.AreEqual(SimpleStation, File.ReadAllText(Path.Combine(stage.FullName, Yaml)));
            Assert.AreEqual("changed", File.ReadAllText(path));
        });
    }

    [DataTestMethod]
    [DataRow("Parameters: {Fail_Safe_Activated: False}", "failsafeParameter")]
    [DataRow("Parameters: {F_Dest_Add: privateValue}", "failsafeParameter")]
    [DataRow("Parameters: {FAddress: privateValue}", "failsafeParameter")]
    [DataRow("Parameters: {FDestAdd: privateValue}", "failsafeParameter")]
    [DataRow("Parameters: {FDestAddress: privateValue}", "failsafeParameter")]
    [DataRow("Parameters: {FSourAdd: privateValue}", "failsafeParameter")]
    [DataRow("Parameters: {FSourceAdd: privateValue}", "failsafeParameter")]
    [DataRow("Parameters: {FWDTime: privateValue}", "failsafeParameter")]
    [DataRow("Parameters: {FiParCRC: privateValue}", "failsafeParameter")]
    [DataRow("Parameters: {FParCRC: privateValue}", "failsafeParameter")]
    [DataRow("Parameters: {FSIL: privateValue}", "failsafeParameter")]
    [DataRow("Parameters: {FCRCLength: privateValue}", "failsafeParameter")]
    [DataRow("Parameters: {FBlockID: privateValue}", "failsafeParameter")]
    [DataRow("Parameters: {FParVersion: privateValue}", "failsafeParameter")]
    [DataRow("Parameters: {AccessControl: privateValue}", "unsupportedProtection")]
    [DataRow("Parameters: {Authentication: privateValue}", "unsupportedProtection")]
    [DataRow("Parameters: {Authorization: privateValue}", "unsupportedProtection")]
    [DataRow("Parameters: {Passphrase: privateValue}", "unsupportedProtection")]
    [DataRow("Parameters: {AccessRights: privateValue}", "unsupportedProtection")]
    [DataRow("Parameters: {PROFIsafe: privateValue}", "failsafeParameter")]
    [DataRow("Parameters: {SafetyMode: privateValue}", "failsafeParameter")]
    [DataRow("Parameters: {AccessLevel: NoAccess}", "unsupportedProtection")]
    [DataRow("Parameters: {AccessProtection: {AccessLevel: NoAccess}}", "unsupportedProtection")]
    [DataRow("ProtectionLevel: 4", "unsupportedProtection")]
    [DataRow("Parameters: {MasterSecretConfiguration: privateValue}", "unsupportedProtection")]
    [DataRow("Parameters: {Pass_word: privateValue}", "unsupportedProtection")]
    [DataRow("Parameters: {Certificate: privateValue}", "unsupportedProtection")]
    [DataRow("Parameters: {SecuritySettings: privateValue}", "unsupportedProtection")]
    [DataRow("Parameters: {DisplayProtection: False}", "unsupportedProtection")]
    [DataRow("Submodules: [{Name: Panel, Slot: 2, Parameters: {DisplayWriteAccess: False}}]", "unsupportedProtection")]
    public void SafetyScreenRejectsBeforeApplyAndOnUnexpectedReExport(string setting, string kind)
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            var path = Path.Combine(dir.FullName, Yaml);
            File.WriteAllText(path, SimpleStation);
            var baseline = new HardwareDeclarationInspection();
            baseline.Inspect(path, null);
            File.WriteAllText(path, SimpleStation.Replace("Slot: 1", "Slot: 1, " + setting));
            var reader = new HardwareDeclarationInspection();
            var data = (JsonElement)reader.Inspect(path, null).Data!;
            var safety = data.GetProperty("safety");
            Assert.IsTrue(safety.GetProperty("blocksImport").GetBoolean());
            Assert.AreEqual(kind, safety.GetProperty("findings")[0].GetProperty("kind").GetString());
            Assert.AreEqual(1, safety.GetProperty("findings")[0].GetProperty("line").GetInt32());
            var preview = HardwareDeclarationImport.Preview(data, "target", "session", false, [], [], [], reader.Input);
            var report = (JsonElement)preview.Data!;
            Assert.IsFalse(report.GetRawText().Contains("privateValue"));
            Assert.IsFalse(report.GetProperty("nativeImportPerformed").GetBoolean());
            Assert.IsFalse(report.GetProperty("applyAvailable").GetBoolean());
            Assert.IsFalse(report.TryGetProperty("previewHash", out _));
            Assert.ThrowsException<InvalidDataException>(() => baseline.Input.Compare(reader.Input.Document));
        });
    }

    [TestMethod]
    public void DuplicateNestedIdentifiersReportLocationWithoutCredentialValues()
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            File.WriteAllText(Path.Combine(dir.FullName, Yaml), SimpleStation.Replace("Slot: 1",
                "Slot: 1, Parameters: {Credentials: [{Name: privateValue}, {Name: privateValue}]}"));
            var error = Assert.ThrowsException<InvalidDataException>(() => Inspect(dir));
            StringAssert.Contains(error.Message, "line 1");
            Assert.IsFalse(error.Message.Contains("privateValue"));
        });
    }

    [DataTestMethod]
    [DataRow("6ES7 136-6BA01-0CA0")]
    [DataRow("6ES7\u00a0511-1FK01-0AB0")]
    [DataRow("6es7136-6dc00-0ca0")]
    [DataRow("6ES7 511-1FK01-0AB0")]
    public void KnownFailsafeHardwareStaysBlockedWithoutParameters(string article)
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            var path = Path.Combine(dir.FullName, Yaml);
            File.WriteAllText(path, SimpleStation.Replace("OrderNumber: CPU", "OrderNumber: " + article));
            var reader = new HardwareDeclarationInspection();
            var data = (JsonElement)reader.Inspect(path, null).Data!;
            var safety = data.GetProperty("safety");
            Assert.IsFalse(safety.GetProperty("containsFailsafeParameters").GetBoolean());
            Assert.AreEqual(1, safety.GetProperty("knownFailsafeModuleCount").GetInt32());
            Assert.IsTrue(safety.GetProperty("blocksImport").GetBoolean());
            StringAssert.Contains(string.Join(" ", reader.Input.Check(data)), "F-modules");
        });
    }

    [TestMethod]
    public void MatchingFailsafeInventoryBlocksOrdinaryLookingYamlAndRejectsUnknownNames()
    {
        WithPackage(dir =>
        {
            WriteSimpleStation(dir);
            var output = Destination(dir);
            var result = Publish(dir, output, "line.ap21_1", ["PLC"], "Success", Array.Empty<string>, null, default,
                knownFailsafeDevices: ["PLC"]);
            var data = (JsonElement)result.Data!;
            Assert.AreEqual("complete", data.GetProperty("deviceCoverage").GetString());
            Assert.IsTrue(data.GetProperty("safety").GetProperty("blocksImport").GetBoolean());
            var reader = new HardwareDeclarationInspection();
            var source = (JsonElement)reader.Inspect(Path.Combine(output.FullName, Yaml), null).Data!;
            Assert.IsTrue(source.GetProperty("safety").GetProperty("blocksImport").GetBoolean());
            var preview = HardwareDeclarationImport.Preview(source, "target", "session", false, [], [], [], reader.Input);
            var report = (JsonElement)preview.Data!;
            Assert.IsFalse(report.GetProperty("applyAvailable").GetBoolean());
            Assert.IsFalse(report.TryGetProperty("previewHash", out _));
            var path = Path.Combine(output.FullName, Manifest);
            var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            File.WriteAllText(path, manifest.ToJsonString().Replace("knownFailsafeDevices", "KnownFailsafeDevices"));
            Assert.ThrowsException<InvalidDataException>(() => Inspect(output));
            manifest["knownFailsafeDevices"] = JsonSerializer.SerializeToNode(new[] { "Other" });
            File.WriteAllText(path, manifest.ToJsonString());
            Assert.ThrowsException<InvalidDataException>(() => Inspect(output));
        });
    }

    [TestMethod]
    public void SafetyReportLimitsLocationsAndCountsAllSettings()
    {
        WithPackage(dir =>
        {
            var fields = string.Join(", ", Enumerable.Range(1, 50).Select(n => $"Failsafe_{n}: privateValue"));
            var path = Path.Combine(dir.FullName, Yaml);
            File.WriteAllText(path, File.ReadAllText(path).Replace("Slot: 1", "Slot: 1, Parameters: {" + fields + "}"));
            var output = Destination(dir);
            var result = Publish(dir, output, "line.ap21_1", ["My PLC"], "Success", Array.Empty<string>, null, default);
            var safety = ((JsonElement)result.Data!).GetProperty("safety");
            Assert.AreEqual(50, safety.GetProperty("failsafeParameterCount").GetInt32());
            Assert.AreEqual(32, safety.GetProperty("findings").GetArrayLength());
            Assert.IsTrue(safety.GetProperty("findingsTruncated").GetBoolean());
            Assert.IsFalse(safety.GetRawText().Contains("privateValue"));
            Assert.AreEqual(safety.GetRawText(), Inspect(output).GetProperty("safety").GetRawText());
        });
    }

    [DataTestMethod]
    [DataRow("WithoutPassword", true)]
    [DataRow("WithPassword", false)]
    public void CompletePlcExportStillRequiresProtectionReview(string configuration, bool eligible)
    {
        WithPackage(dir =>
        {
            WriteSimpleStation(dir);
            var settings = "AccessProtection: {AccessLevel: NoAccess}, " +
                "Parameters: {ProtectionLevel: 4, MasterSecretConfiguration: " + configuration + "}";
            File.WriteAllText(Path.Combine(dir.FullName, Yaml), SimpleStation.Replace("Slot: 1", "Slot: 1, " + settings));
            var output = Destination(dir);
            Assert.IsTrue(Publish(dir, output, "line.ap21_1", ["PLC"], "Success", Array.Empty<string>, null, default).Success);
            var reader = new HardwareDeclarationInspection();
            var source = (JsonElement)reader.Inspect(Path.Combine(output.FullName, Yaml), null).Data!;
            var provenance = source.GetProperty("provenance");
            Assert.AreEqual("matched", provenance.GetProperty("status").GetString());
            Assert.AreEqual("complete", provenance.GetProperty("deviceCoverage").GetString());
            Assert.AreEqual(!eligible, source.GetProperty("safety").GetProperty("blocksImport").GetBoolean());

            var preview = HardwareDeclarationImport.Preview(source, "target", "session", false, [], [], [], reader.Input);
            var report = (JsonElement)preview.Data!;
            Assert.IsFalse(report.GetProperty("nativeImportPerformed").GetBoolean());
            Assert.AreEqual(eligible, report.GetProperty("applyAvailable").GetBoolean());
            Assert.AreEqual(eligible, report.TryGetProperty("previewHash", out _));
        });
    }

    [TestMethod]
    public void ProvisioningAcceptsOnlyAnExactStationAndPublicCredentialId()
    {
        var request = new Dictionary<string, object?>
        {
            ["device-name"] = "PLC",
            ["credential-id"] = Guid.NewGuid().ToString("D")
        };
        Assert.IsTrue(PlcCredentialPair.ValidRequest(new CommandArgs(request)));
        foreach (var key in new[] { "password", "access-password", "additive", "existing-controller", "existing-station" })
        {
            request[key] = "unexpected";
            Assert.IsFalse(PlcCredentialPair.ValidRequest(new CommandArgs(request)));
            request.Remove(key);
        }
        request["credential-id"] = "arbitrary-vault-target";
        Assert.IsFalse(PlcCredentialPair.ValidRequest(new CommandArgs(request)));
        var yaml = SimpleStation.Replace("OrderNumber: CPU, Version: V1.0", "OrderNumber: 6ES7 511-1AK02-0AB0, Version: V2.9");
        HardwareDeclarationDocument Parse(string text) => new(System.Text.Encoding.UTF8.GetBytes(text), null);
        Assert.IsTrue(PlcCredentialPair.Supports(Parse(yaml), "PLC"));
        Assert.IsFalse(PlcCredentialPair.Supports(Parse(yaml), "plc"));
        Assert.IsFalse(PlcCredentialPair.Supports(Parse(yaml.Replace("V2.9", "V3.0")), "PLC"));
        Assert.IsFalse(PlcCredentialPair.Supports(Parse(yaml.Replace("Slot: 1", "Slot: 2")), "PLC"));
        Assert.IsFalse(PlcCredentialPair.Supports(Parse(SimpleStation), "PLC"));
    }

    private static void WriteProvisioningSource(DirectoryInfo dir, string settings = "")
    {
        WriteSimpleStation(dir);
        File.WriteAllText(Path.Combine(dir.FullName, Yaml), SimpleStation
            .Replace("OrderNumber: CPU, Version: V1.0", "OrderNumber: 6ES7 511-1AK02-0AB0, Version: V2.9")
            .Replace("Slot: 1", "Slot: 1" + settings));
    }

    [TestMethod]
    public void HardwareImportApprovalBindsCredentialPairAndBothRevisions()
    {
        WithPackage(dir =>
        {
            WriteProvisioningSource(dir);
            var reader = new HardwareDeclarationInspection();
            var source = (JsonElement)reader.Inspect(Path.Combine(dir.FullName, Yaml), null).Data!;
            string Hash(string? id, long access = 1, long confidential = 2)
            {
                using var pair = id == null ? null : new PlcCredentialPair("PLC", id, (target, secret) =>
                {
                    bool full = target.EndsWith("/Access", StringComparison.Ordinal);
                    Assert.AreEqual("OpenTiaToolkit/PLC/" + id + (full ? "/Access" : "/Confidential"), target);
                    secret.AppendChar(full ? 'A' : 'B');
                    return full ? access : confidential;
                });
                var response = HardwareDeclarationImport.Preview(source, "target", "session", false, [], [], [], reader.Input, pair: pair);
                return ((JsonElement)response.Data!).GetProperty("previewHash").GetString()!;
            }
            var id = Guid.NewGuid().ToString("D");
            var hash = Hash(id);
            Assert.AreNotEqual(Hash(null), hash);
            Assert.AreNotEqual(Hash(Guid.NewGuid().ToString("D")), hash);
            Assert.AreNotEqual(Hash(id, access: 3), hash);
            Assert.AreNotEqual(Hash(id, confidential: 4), hash);
            Assert.AreEqual(Hash(id), hash);
        });
    }

    [DataTestMethod]
    [DataRow("modified")]
    [DataRow("populated")]
    [DataRow("protected")]
    [DataRow("wrong-station")]
    public void IneligibleImportNeverReadsCredentials(string reason)
    {
        WithPackage(dir =>
        {
            WriteProvisioningSource(dir, reason == "protected" ? ", Parameters: {MasterSecretConfiguration: WithPassword}" : "");
            var reader = new HardwareDeclarationInspection();
            var source = (JsonElement)reader.Inspect(Path.Combine(dir.FullName, Yaml), null).Data!;
            using var pair = new PlcCredentialPair(reason == "wrong-station" ? "Other" : "PLC",
                Guid.NewGuid().ToString("D"), (_, _) => throw new AssertFailedException("Unexpected vault lookup."));
            var response = HardwareDeclarationImport.Preview(source, "target", "session", reason == "modified",
                reason == "populated" ? ["Existing"] : [], [], [], reader.Input, pair: pair);
            var report = (JsonElement)response.Data!;
            Assert.IsFalse(report.GetProperty("applyAvailable").GetBoolean());
            Assert.IsFalse(report.TryGetProperty("previewHash", out _));
        });
    }

    [TestMethod]
    public void UncertainProvisioningCannotClaimCredentialsAreAbsent()
    {
        Assert.IsNull(PlcCredentialPair.Outcome("unknown", false));
        Assert.IsNull(PlcCredentialPair.Outcome("committed", false));
        Assert.AreEqual(false, PlcCredentialPair.Outcome("rolledBack", false));
        Assert.AreEqual(true, PlcCredentialPair.Outcome("committed", true));
    }

    [TestMethod]
    public void QualifiedProtectionDefaultsRemainEligibleInTheirObservedLocations()
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            var path = Path.Combine(dir.FullName, Yaml);
            const string defaults = "AccessProtection: {AccessLevel: NoAccess}, " +
                "Parameters: {MasterSecretConfiguration: WithoutPassword, ProtectionLevel: 4, " +
                "SharedDeviceAccessConfigured: True, EndOfDetectionOfAccessibleDevices: False, " +
                "ProtectionIntervalForSummarizeOfSecurityEvents: 20, ProtectionSummarizeSecurityEventsOnHighLoad: True, " +
                "ProtectionUnitForSummarizeOfSecurityEvents: 2}, " +
                "Submodules: [{Name: Panel, Slot: 3, Parameters: {DisplayProtection: False, DisplayWriteAccess: True}}]";
            File.WriteAllText(path, SimpleStation.Replace("Slot: 1", "Slot: 1, " + defaults));
            var reader = new HardwareDeclarationInspection();
            var data = (JsonElement)reader.Inspect(path, null).Data!;
            var safety = data.GetProperty("safety");
            Assert.AreEqual(8, safety.GetProperty("defaultProtectionCount").GetInt32());
            Assert.IsFalse(safety.GetProperty("blocksImport").GetBoolean());
            Assert.AreEqual(0, reader.Input.Check(data).Length);
        });
    }

    [DataTestMethod]
    [DataRow("Parameters: {Failsafe_Activated: True}")]
    [DataRow("Parameters: {MasterSecretConfiguration: Other}")]
    [DataRow("AccessProtection: {AccessLevel: FullAccess}")]
    [DataRow("Parameters: {Password: sensitive}")]
    [DataRow("Parameters: {FilePath: external}")]
    [DataRow("Submodules: [{Name: Sub, Slot: 1, Interfaces: [{Name: X1}]}]")]
    [DataRow("Submodules: [{Name: Sub, Slot: 1, Submodules: [{Name: Deep, Slot: 1}]}]")]
    [DataRow("Interfaces: [{Name: X1}, {Name: X2}]")]
    [DataRow("Interfaces: [{Name: A, Label: X1}, {Name: a, Label: X2}]")]
    [DataRow("Interfaces: [{Name: A, Label: X1}, {Name: B, Label: ' '}]")]
    public void UnsupportedSettingsAndLayoutsAreInspectionOnly(string setting)
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            var path = Path.Combine(dir.FullName, Yaml);
            File.WriteAllText(path, SimpleStation.Replace("Slot: 1", "Slot: 1, " + setting));
            var reader = new HardwareDeclarationInspection();
            var data = (JsonElement)reader.Inspect(path, null).Data!;
            var result = HardwareDeclarationImport.Preview(data, "target", "session", false,
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), reader.Input);
            var report = (JsonElement)result.Data!;
            Assert.IsTrue(report.GetProperty("applyBlockers").GetArrayLength() > 0);
            Assert.IsFalse(report.GetProperty("applyAvailable").GetBoolean());
            Assert.IsFalse(report.TryGetProperty("previewHash", out _));
        });
    }

    [TestMethod]
    public void VerificationAllowsGeneratedDefaultsButRequiresAllRequestedValuesAndTypes()
    {
        WithPackage(dir =>
        {
            File.Delete(Path.Combine(dir.FullName, Lock));
            var path = Path.Combine(dir.FullName, Yaml);
            File.WriteAllText(path, SimpleStation);
            var reader = new HardwareDeclarationInspection();
            reader.Inspect(path, null);
            void Compare(string actual) => reader.Input.Compare(new HardwareDeclarationDocument(System.Text.Encoding.UTF8.GetBytes(actual), null));
            Compare(SimpleStation.Replace("Slot: 1", "Parameters: {Extra: True}, Slot: 1"));
            Assert.ThrowsException<InvalidDataException>(() => Compare(SimpleStation.Replace("Slot: 1", "Slot: 2")));
            Assert.ThrowsException<InvalidDataException>(() => Compare(SimpleStation.Replace(", Version: V1.0", "")));
            Assert.ThrowsException<InvalidDataException>(() => Compare(SimpleStation.Replace("Slot: 1", "Slot: [1]")));
        });
    }

    [TestMethod]
    public void ImportPreviewRequiresTheExactProjectFile()
    {
        const string path = @"C:\Line\Line.ap21_1";
        Assert.IsTrue(HardwareDeclarationImport.MatchesProject(@"c:\line\Line.ap21_1", path));
        Assert.IsFalse(HardwareDeclarationImport.MatchesProject(@"D:\Line\Line.ap21_1", path));
        Assert.IsFalse(HardwareDeclarationImport.MatchesProject("Line.ap21_1", path));
        Assert.IsFalse(HardwareDeclarationImport.MatchesProject(@"C:\Line", path));
    }

    [DataTestMethod]
    [DataRow("device")]
    [DataRow("proxy")]
    [DataRow("subnet")]
    [DataRow("modified")]
    [DataRow("partial")]
    [DataRow("stale")]
    public void BlockedPreviewNeverIssuesFingerprint(string condition)
    {
        WithPackage(dir =>
        {
            var output = Destination(dir);
            var inventory = condition == "partial" ? new[] { "My PLC", "Drive" } : new[] { "My PLC" };
            Assert.IsTrue(Publish(dir, output, "line.ap21_1", inventory, "Success", Array.Empty<string>, null, default).Success);
            if (condition == "stale") File.AppendAllText(Path.Combine(output.FullName, Yaml), "\n");
            string[] If(string key) => condition == key ? new[] { key } : Array.Empty<string>();
            var reader = new HardwareDeclarationInspection();
            var source = (JsonElement)reader.Inspect(Path.Combine(output.FullName, Yaml), null).Data!;
            var result = HardwareDeclarationImport.Preview(source, "target", "session", condition == "modified",
                If("device"), If("proxy"), If("subnet"), reader.Input);
            Assert.IsFalse(result.Success);
            Assert.IsTrue(result.IsValidationFailure);
            var report = (JsonElement)result.Data!;
            Assert.IsTrue(report.GetProperty("blockers").GetArrayLength() > 0);
            Assert.IsFalse(report.TryGetProperty("previewHash", out var hash) && hash.ValueKind == JsonValueKind.String);
            Assert.IsFalse(report.GetProperty("nativeImportPerformed").GetBoolean());
        });
    }

    [TestMethod]
    public void PreviewTracksSessionTargetAndAllThreeSourceFiles()
    {
        WithPackage(dir =>
        {
            var output = Destination(dir);
            WriteSimpleStation(dir);
            Assert.IsTrue(Publish(dir, output, "line.ap21_1", new[] { "PLC" }, "Success", Array.Empty<string>, null, default).Success);
            string Hash(string session = "one", string target = "line")
            {
                var reader = new HardwareDeclarationInspection();
                var source = (JsonElement)reader.Inspect(Path.Combine(output.FullName, Yaml), null).Data!;
                var result = HardwareDeclarationImport.Preview(source, target, session, false,
                    Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), reader.Input);
                Assert.IsTrue(result.Success, result.Message);
                var report = (JsonElement)result.Data!;
                Assert.IsTrue(report.GetProperty("applyAvailable").GetBoolean());
                return report.GetProperty("previewHash").GetString()!;
            }
            var initial = Hash();
            Assert.AreEqual(initial, Hash());
            Assert.AreNotEqual(initial, Hash("two"));
            Assert.AreNotEqual(initial, Hash(target: "other"));
            var manifest = Path.Combine(output.FullName, Manifest);
            File.AppendAllText(manifest, "\n");
            Assert.AreNotEqual(initial, Hash());
            File.Delete(manifest);
            var legacy = Hash();
            Assert.AreNotEqual(initial, legacy);
            File.AppendAllText(Path.Combine(output.FullName, Lock), "\n");
            Assert.AreNotEqual(legacy, Hash());
            var editedLock = Hash();
            File.Delete(Path.Combine(output.FullName, Lock));
            var handwritten = Hash();
            Assert.AreNotEqual(editedLock, handwritten);
            File.AppendAllText(Path.Combine(output.FullName, Yaml), "\n");
            Assert.AreNotEqual(handwritten, Hash());
        });
    }

    private static void WriteSimpleStation(DirectoryInfo dir)
    {
        File.WriteAllText(Path.Combine(dir.FullName, Yaml), SimpleStation);
        File.WriteAllText(Path.Combine(dir.FullName, Lock), """
            {"Version":1,"TiaImExEntries":[{"Ref":"PLC","Parameters":{"Name":"PLC"}},{"Ref":"PLC/CPU","Parameters":{"Name":"CPU"}}]}
            """);
    }

    private static JsonElement Inspect(DirectoryInfo dir) =>
        (JsonElement)new HardwareDeclarationInspection().Inspect(Path.Combine(dir.FullName, Yaml), null).Data!;

    private static DirectoryInfo Destination(DirectoryInfo dir) => new(Path.Combine(dir.Parent!.FullName, "output"));

    private static void WithPackage(Action<DirectoryInfo> check)
    {
        var root = TextExchangeFiles.CreateStage();
        var dir = root.CreateSubdirectory("stage");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, Yaml), "Devices:\n- Name: MyPLC\n  Modules: [{Name: CPU, Slot: 1, TypeIdentifier: {OrderNumber: CPU}}]\n");
            File.WriteAllText(Path.Combine(dir.FullName, Log), "INFO");
            File.WriteAllText(Path.Combine(dir.FullName, Lock), """
                {"Version":1,"TiaImExEntries":[{"Ref":"MyPLC","Parameters":{"Name":"My PLC"}},{"Ref":"MyPLC/CPU","Parameters":{"Name":"CPU"}}]}
                """);
            check(dir);
        }
        finally { TextExchangeFiles.Cleanup(root); }
    }
}
