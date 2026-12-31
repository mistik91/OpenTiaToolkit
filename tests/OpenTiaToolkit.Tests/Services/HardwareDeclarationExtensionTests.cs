using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using OpenTiaToolkit.Core.Services;

namespace OpenTiaToolkit.Tests.Services;

[TestClass]
public sealed class HardwareDeclarationExtensionTests
{
    private const string Controller = "MainPLC/SeedCPU/PROFINETinterface_1_1";
    private static string Example(string suffix) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Et200Mp" + suffix + ".yml")).Replace("\r\n", "\n");

    private static HardwareDeclarationDocument Parse(string source) => new(Encoding.UTF8.GetBytes(source), null);

    private static string[] Issues(string source, HardwareDeclarationExtension? extension)
    {
        var baseline = Parse(Example("Addition"));
        return HardwareDeclarationAddition.Check(baseline, baseline.DeviceNames, ["SeedPN"], Parse(source), extension).ToArray();
    }

    [TestMethod]
    public void RequiresIndependentExplicitControllerAndNonOverlappingRanges()
    {
        var source = Example("Extension");
        Assert.IsTrue(Issues(source, null).Any());
        Assert.IsTrue(Issues(source, new("MainPLC/Other/X1", [])).Any());
        Assert.AreEqual(0, Issues(source, new(Controller, [new HardwareIoRange("MainPLC", "Input", "Old", 96, 32)])).Length);
        var conflict = Issues(source, new(Controller, [new HardwareIoRange("MainPLC", "Output", "Old", 97, 32)]));
        StringAssert.Contains(string.Join(" ", conflict), "Overlapping Output");
    }

    [DataTestMethod]
    [DataRow("192.168.10.3", "192.168.10.2")]
    [DataRow("192.168.10.1", "192.168.10.9")]
    [DataRow("SeedPN", "AnotherPN")]
    [DataRow("SeedIO", "DifferentIO")]
    [DataRow("Remote2", "Remote1")]
    [DataRow("PnDeviceNumber: 18", "PnDeviceNumber: 17")]
    [DataRow("PnDeviceNumber: 18", "Other: 18")]
    [DataRow("Number: 100", "Number: 200")]
    [DataRow("InputAddress: '100'", "Unknown: 100")]
    public void RejectsConflictsBeforeApply(string original, string replacement)
    {
        var changed = Example("Extension").Replace(original, replacement);
        Assert.IsTrue(Issues(changed, new(Controller, [])).Any());
    }

    [TestMethod]
    public void PreviewResolvesMappedCpuAndInterfaceAndBindsLiveRanges()
    {
        var baseline = Parse(Example("Addition"));
        baseline.Names.Add("MainPLC/SeedCPU", "Seed CPU");
        baseline.Names.Add(Controller, "PROFINET interface_1");
        var reader = new HardwareDeclarationInspection();
        var report = (JsonElement)reader.Inspect(Path.Combine(AppContext.BaseDirectory, "Et200MpExtension.yml"), null).Data!;
        string Preview(params HardwareIoRange[] ranges)
        {
            var extension = new HardwareDeclarationExtension(Controller, ranges);
            reader.Input.Extension = extension;
            var preview = HardwareDeclarationImport.Preview(report, "target", "session", false, baseline.DeviceNames,
                [], ["SeedPN"], reader.Input, true, baseline);
            var data = (JsonElement)preview.Data!;
            Assert.AreEqual("Seed CPU", extension.ModuleName);
            Assert.AreEqual("PROFINET interface_1", extension.InterfaceName);
            Assert.AreEqual(extension.ExistingIoHash, data.GetProperty("target").GetProperty("existingIoSha256").GetString());
            return data.GetProperty("previewHash").GetString()!;
        }

        var input = new HardwareIoRange("MainPLC", "Input", "Remote1/Inputs", 20, 32);
        var output = new HardwareIoRange("MainPLC", "Output", "Remote1/Outputs", 20, 32);
        var hash = Preview(input, output);
        Assert.AreEqual(hash, Preview(output, input));
        Assert.AreNotEqual(hash, Preview(output, new HardwareIoRange("MainPLC", "Input", "Remote1/Inputs", 20, 31)));
        Assert.AreNotEqual(hash, Preview(output, new HardwareIoRange("MainPLC", "Input", "Remote1/Inputs", 21, 32)));
    }

    [TestMethod]
    public void RepeatedInterfaceLeafDoesNotMaskSubnetMismatch()
    {
        var baseline = Parse(Example("Addition").Replace("Name: Inputs_1", "Name: PROFINETinterface_1"));
        var source = Parse(Example("Extension").Replace("SeedPN", "MissingPN"));
        var issues = HardwareDeclarationAddition.Check(baseline, baseline.DeviceNames, ["SeedPN"], source, new(Controller, [])).ToArray();
        Assert.AreEqual(1, issues.Length);
        StringAssert.Contains(issues[0], "matching subnet");
    }

    [TestMethod]
    public void OnlyNewMembershipMayChangeOnReExport()
    {
        var source = Example("Extension");
        var baseline = Parse(Example("Addition"));
        var extension = new HardwareDeclarationExtension(Controller, []);
        Assert.AreEqual(0, Issues(source, extension).Length);
        var reader = new HardwareDeclarationInspection();
        var report = (JsonElement)reader.Inspect(Path.Combine(AppContext.BaseDirectory, "Et200MpExtension.yml"), null).Data!;
        reader.Input.Extension = extension;
        var preview = HardwareDeclarationImport.Preview(report, "target", "session", false, baseline.DeviceNames,
            [], ["SeedPN"], reader.Input, true, baseline);
        Assert.IsTrue(((JsonElement)preview.Data!).GetProperty("applyAvailable").GetBoolean());
        string Between(string start, string end)
        {
            int offset = source.IndexOf(start, StringComparison.Ordinal);
            return source.Substring(offset, source.IndexOf(end, offset, StringComparison.Ordinal) - offset);
        }
        var combined = Example("Addition")
            .Replace("SimaticSubnets:", Between("- Name: Remote2", "SimaticSubnets:") + "SimaticSubnets:")
            .Replace("IoSystems:", Between("  - Ref: Remote2", "IoSystems:") + "IoSystems:");
        var links = source.Substring(source.LastIndexOf("  - Ref: Remote2", StringComparison.Ordinal));
        const string settings = "  Parameters:\n    MultipleUse";
        combined = combined.Replace(settings, links.Substring(0, links.IndexOf(settings, StringComparison.Ordinal)) + settings);
        reader.Input.Compare(Parse(combined), baseline);
        foreach (var drift in new[] { combined.Replace("Number: 17", "Number: 19"), combined.Replace("192.168.10.2", "192.168.10.5"),
            combined.Replace("192.168.10.1", "192.168.10.9"), combined.Replace("InputAddress: '100'", "InputAddress: '110'"),
            combined.Replace("  - Ref: Remote1/Remote1Head/PROFINETinterface\n  - Ref: Remote2/", "  - Ref: Remote2/"),
            combined.Replace("IoSystems:", "  - Ref: Unplanned/Head/Port\nIoSystems:"),
            combined.Replace("Number: 18", "Number: 21") })
        {
            Assert.AreNotEqual(combined, drift);
            Assert.ThrowsException<InvalidDataException>(() => reader.Input.Compare(Parse(drift), baseline));
        }
    }
}
