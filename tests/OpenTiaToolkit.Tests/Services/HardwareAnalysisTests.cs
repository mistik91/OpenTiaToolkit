using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTiaToolkit.Core.Commands;
using OpenTiaToolkit.Core.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OpenTiaToolkit.Tests.Services;

[TestClass]
public sealed class HardwareAnalysisTests
{
    private const string Cpu = "6ES7 511-1AK02-0AB0";
    private const string Plc = """
        Devices:
        - Name: PLC
          Modules:
          - Name: CPU
            Slot: 1
            TypeIdentifier: {OrderNumber: 6ES7 511-1AK02-0AB0, Version: V2.9}
            Interfaces: [{Name: Port, Addresses: [{Type: IPv4, Address: 192.168.10.1/24}]}]
            IoConfiguration: {InputAddress: 20}
        SimaticSubnets:
        - Name: Lan
          Interfaces: [{Ref: PLC/CPU/Port}]
        IoSystems:
        - Name: IO
          ControllerInterfaces: [{Ref: PLC/CPU/Port}]
        """;

    private string _root = null!;
    private string Source => Path.Combine(_root, "source.hwl.yml");
    private string Other => Path.Combine(_root, "other.yml");

    [TestInitialize]
    public void Init()
    {
        _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ha-" + Guid.NewGuid().ToString("N"))).FullName;
        File.WriteAllText(Source, Plc);
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_root, true);

    private CommandArgs Args() => new(new Dictionary<string, object?> { ["source-path"] = Source, ["comparison-path"] = Other });

    private static JsonElement Data(CommandResult result)
    {
        Assert.IsTrue(result.Success, result.Message);
        var data = (JsonElement)result.Data!;
        Assert.IsFalse(data.GetProperty("nativeValidationPerformed").GetBoolean());
        Assert.IsFalse(data.TryGetProperty("previewHash", out _));
        return data;
    }

    private JsonElement Compare(string text)
    {
        File.WriteAllText(Other, text);
        return Data(HardwareDeclarationComparison.Run(Args()));
    }

    [TestMethod]
    public void FormattingAndMappingOrderDoNotChangeTheDeclaration()
    {
        var data = Compare("# another export\n" + Plc.Replace("OrderNumber: " + Cpu + ", Version: V2.9", "Version: 'V2.9', OrderNumber: " + Cpu));
        Assert.IsTrue(data.GetProperty("declarationEqual").GetBoolean());
        Assert.IsFalse(data.GetProperty("yamlBytesEqual").GetBoolean());
        Assert.AreEqual(0, data.GetProperty("changeCount").GetInt32());
    }

    [TestMethod]
    public void ReportsNetworkIoAndFirmwareChangesWithIdentity()
    {
        var data = Compare(Plc.Replace("InputAddress: 20", "InputAddress: 24").Replace("10.1/24", "10.5/24").Replace("V2.9", "V3.0"));
        Assert.AreEqual(3, data.GetProperty("changeCount").GetInt32());
        var io = data.GetProperty("changes").EnumerateArray().Single(r => r.GetProperty("path").GetString()!.EndsWith("/InputAddress"));
        StringAssert.Contains(io.GetProperty("path").GetString()!, "Devices/PLC/Modules/CPU");
        Assert.AreEqual("20", io.GetProperty("oldValue").GetString());
        Assert.AreEqual("24", io.GetProperty("newValue").GetString());
    }

    [TestMethod]
    public void ParameterValuesAndUnrecognizedKeysStayPrivateAndDetailsAreBounded()
    {
        string Params(string value) => Plc + "\n  Parameters: {" +
            string.Join(", ", Enumerable.Range(1, 202).Select(i => "SecretKey" + i + ": " + value)) + "}";
        File.WriteAllText(Source, Params("hiddenOne"));
        var data = Compare(Params("hiddenTwo"));
        Assert.IsFalse(data.GetRawText().Contains("hidden"));
        Assert.IsFalse(data.GetRawText().Contains("SecretKey"));
        Assert.AreEqual(202, data.GetProperty("changeCount").GetInt32());
        Assert.AreEqual(200, data.GetProperty("changes").GetArrayLength());
        Assert.IsTrue(data.GetProperty("truncated").GetBoolean());
    }

    [TestMethod]
    public void MatchedRowsExposeOrderWithoutReportingSpuriousReplacements()
    {
        string Device(string name) => $"- Name: {name}\n  Modules: [{{Name: CPU, Slot: 1, TypeIdentifier: {{OrderNumber: X, Version: V1}}}}]\n";
        File.WriteAllText(Source, "Devices:\n" + Device("A") + Device("B"));
        var data = Compare("Devices:\n" + Device("B") + Device("C") + Device("A"));
        Assert.AreEqual(2, data.GetProperty("changeCount").GetInt32());
        Assert.AreEqual(1, data.GetProperty("counts").GetProperty("orderChanged").GetInt32());
        Assert.AreEqual(1, data.GetProperty("counts").GetProperty("added").GetInt32());
    }

    [TestMethod]
    public void LockNameChangeIsIndependentOfYamlAndMalformedCompanionsFailClosed()
    {
        string Mapping(string label) => JsonSerializer.Serialize(new
        {
            Version = 1,
            TiaImExEntries = new[] { "PLC", "PLC/CPU", "PLC/CPU/Port", "Lan", "IO" }
                .Select(id => new { Ref = id, Parameters = new { Name = id == "PLC" ? label : id.Split('/').Last() } })
        });
        File.WriteAllText(Path.ChangeExtension(Source, ".tia.lock.json"), Mapping("Before"));
        var companion = Path.ChangeExtension(Other, ".tia.lock.json");
        File.WriteAllText(companion, Mapping("After"));
        var data = Compare(Plc);
        Assert.IsTrue(data.GetProperty("declarationEqual").GetBoolean());
        Assert.IsFalse(data.GetProperty("nameMappingsEqual").GetBoolean());
        Assert.AreEqual(1, data.GetProperty("counts").GetProperty("lockName").GetInt32());
        File.WriteAllText(companion, "{");
        Assert.IsFalse(HardwareDeclarationComparison.Run(Args()).Success);
    }

    [DataTestMethod]
    [DataRow(Cpu, "V2.9", "nativePreviewReview", "reviewSourceCoverage")]
    [DataRow("6ES7 157-1AB00-0AB0", "V1.0", "manualReview", "inspectionOnly")]
    [DataRow("6ES7 157-1AB00-0AB0", "V1.1", "catalogReview", "reviewSourceCoverage")]
    [DataRow("6ES7 511-1FK01-0AB0", "V2.9", "preserveAndReview", "inspectionOnly")]
    [DataRow("6ES7 514-2SN03-0AB0", "V4.0", "preserveAndReview", "inspectionOnly")]
    [DataRow("6SL3210-1KE11-8AF2", "V2.9", "driveReview", "inspectionOnly")]
    public void ScreensExactArticlesWithoutGrantingApproval(string article, string version, string route, string step)
    {
        File.WriteAllText(Source, Plc.Replace(Cpu, article).Replace("V2.9", version));
        var data = Data(HardwareCompatibility.Run(Args()));
        Assert.AreEqual(step, data.GetProperty("nextStep").GetString());
        Assert.AreEqual(route, data.GetProperty("devices")[0].GetProperty("route").GetString());
    }

    [DataTestMethod]
    [DataRow("6ES7 155-6AU02-0BN0", "V6.4", "0", "ET 200SP")]
    [DataRow("6ES7 155-5AA01-0AB0", "V4.1", "1", "ET 200MP")]
    public void ReferenceHeadRequiresTheObservedSlot(string order, string firmware, string slot, string family)
    {
        string text = Plc.Replace(Cpu, order).Replace("V2.9", firmware);
        File.WriteAllText(Source, text.Replace("Slot: 1", "Slot: " + slot));
        var device = Data(HardwareCompatibility.Run(Args())).GetProperty("devices")[0];
        Assert.AreEqual(family, device.GetProperty("referenceHead").GetString());
        File.WriteAllText(Source, text.Replace("Slot: 1", "Slot: 2"));
        Assert.IsFalse(Data(HardwareCompatibility.Run(Args())).GetProperty("devices")[0].TryGetProperty("referenceHead", out _));
    }

    [DataTestMethod]
    [DataRow("0", "2", "6ES7 521-1BL00-0AB0", "V1.0", true)]
    [DataRow("1", "2", "6ES7 131-6BF01-0BA0", "V0.0", true)]
    [DataRow("1", "6", "6ES7 131-6BF01-0BA0", "V0.0", true)]
    [DataRow("1", "2", "6ES7 131-6BF01-0BA0", "V0.1", false)]
    [DataRow("1", "2", "6ES7 521-1BL00-0AB0", "V1.0", false)]
    public void RejectedMpLayoutsRequireExactEvidence(string head, string slot, string article, string version, bool rejected)
    {
        File.WriteAllText(Source, $$"""
            Devices:
            - Name: Remote
              Modules:
              - Name: Input
                Slot: {{slot}}
                TypeIdentifier: {OrderNumber: {{article}}, Version: {{version}}}
              - Name: Head
                Slot: {{head}}
                TypeIdentifier: {OrderNumber: 6ES7 155-5AA01-0AB0, Version: V4.1}
            """);
        var data = Data(HardwareCompatibility.Run(Args()));
        Assert.AreEqual(rejected ? "inspectionOnly" : "reviewSourceCoverage", data.GetProperty("nextStep").GetString());
        var device = data.GetProperty("devices")[0];
        Assert.AreEqual(rejected ? "manualReview" : "nativePreviewReview", device.GetProperty("route").GetString());
        Assert.AreEqual(rejected, device.GetProperty("reasons").EnumerateArray()
            .Any(reason => reason.GetString() == "rejectedLayoutOnV211Hotfix1"));
    }

    [TestMethod]
    public void InstallationDateAndProtectionChangesHaveLabelsButNoParameterValues()
    {
        string WithParameters(string date, string state) => Plc.Replace("    Slot: 1",
            $"    Slot: 1\n    Parameters: {{InstallationDate: {date}, MasterSecretConfiguration: {state}}}");
        File.WriteAllText(Source, WithParameters("privateDate1", "WithoutPassword"));
        var result = Compare(WithParameters("privateDate2", "WithPassword"));
        var changes = result.GetProperty("changes");
        Assert.AreEqual(2, changes.GetArrayLength());
        StringAssert.Contains(changes.GetRawText(), "/InstallationDate");
        StringAssert.Contains(changes.GetRawText(), "/MasterSecretConfiguration");
        Assert.IsFalse(changes.GetRawText().Contains("privateDate"));
        Assert.IsFalse(changes.GetRawText().Contains("Password"));
    }

    [TestMethod]
    public void EqualDeclarationsDoNotHideAChangeInDeviceCoverage()
    {
        var path = Path.Combine(_root, "Hardware.yml");
        File.WriteAllText(path, "Devices: [{Name: PLC, Modules: [{Name: CPU, Slot: 1, TypeIdentifier: {OrderNumber: X, Version: V1}}]}]");
        var names = Path.ChangeExtension(path, ".tia.lock.json");
        File.WriteAllText(names, """
            {"Version":1,"TiaImExEntries":[{"Ref":"PLC","Parameters":{"Name":"PLC"}},{"Ref":"PLC/CPU","Parameters":{"Name":"CPU"}}]}
            """);
        var doc = new HardwareDeclarationDocument(File.ReadAllBytes(path), File.ReadAllBytes(names));
        HardwareDeclarationPackage.WriteManifest(new DirectoryInfo(_root), "Success", ["PLC"], doc);
        var args = new CommandArgs(new Dictionary<string, object?> { ["source-path"] = path, ["comparison-path"] = Other });
        var complete = Data(HardwareCompatibility.Run(args));
        Assert.AreEqual("reviewNativePreview", complete.GetProperty("nextStep").GetString());
        File.Copy(path, Other);
        File.Copy(names, Path.ChangeExtension(Other, ".tia.lock.json"));
        var comparison = Data(HardwareDeclarationComparison.Run(args));
        Assert.AreEqual(0, comparison.GetProperty("changeCount").GetInt32());
        Assert.IsFalse(comparison.GetProperty("manifestBytesEqual").GetBoolean());
        Assert.AreEqual("unknown", comparison.GetProperty("comparison").GetProperty("provenance").GetProperty("deviceCoverage").GetString());
    }

    [TestMethod]
    public void MixedPackagePreservesSkippedDriveAndSafetyEvidenceUntilManifestGoesStale()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "export"));
        var path = Path.Combine(folder.FullName, "Hardware.yml");
        File.WriteAllText(path, "Devices: [{Name: Valve, Modules: [{Name: Head, Slot: 0, TypeIdentifier: {FileName: Valve.xml, GsdId: D, GsdType: DAP}}]}]");
        var names = Path.ChangeExtension(path, ".tia.lock.json");
        File.WriteAllText(names, """
            {"Version":1,"TiaImExEntries":[{"Ref":"Valve","Parameters":{"Name":"Valve"}},{"Ref":"Valve/Head","Parameters":{"Name":"Head"}}]}
            """);
        var doc = new HardwareDeclarationDocument(File.ReadAllBytes(path), File.ReadAllBytes(names));
        HardwareDeclarationPackage.WriteManifest(folder, "Success", ["Valve", "Drive", "Safety", "Other"], doc, ["Drive"], ["Safety"]);
        var args = new CommandArgs(new Dictionary<string, object?> { ["source-path"] = path });
        var data = Data(HardwareCompatibility.Run(args));
        Assert.AreEqual("inspectionOnly", data.GetProperty("nextStep").GetString());
        var blockers = data.GetProperty("blockers").EnumerateArray().Select(b => b.GetString()!).ToArray();
        Assert.AreEqual(1, blockers.Count(b => b.Contains("Startdrive configuration")));
        Assert.IsFalse(blockers.Any(b => b.Contains("source.")));
        Assert.IsTrue(blockers.Any(b => b.Contains("inspectionSafety")));
        Assert.AreEqual(4, data.GetProperty("devices").GetArrayLength());
        foreach (var route in new[] { "driveReview", "gsdLayoutReview", "preserveAndReview", "manualReview" })
            Assert.AreEqual(1, data.GetProperty("routes").GetProperty(route).GetInt32());
        File.AppendAllText(path, "\n# edited");
        var stale = Data(HardwareCompatibility.Run(args));
        Assert.AreEqual("stale", stale.GetProperty("provenance").GetProperty("status").GetString());
        Assert.AreEqual(1, stale.GetProperty("devices").GetArrayLength());
    }
}
