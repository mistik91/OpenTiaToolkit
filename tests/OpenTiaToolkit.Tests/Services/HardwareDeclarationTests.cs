using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTiaToolkit.Core.Services;
using System;
using System.IO;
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
            var names = ReadDeviceNames(dir);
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
            Assert.ThrowsException<InvalidDataException>(() => ReadDeviceNames(dir));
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
            CollectionAssert.AreEqual(new[] { "My PLC" }, ReadDeviceNames(dir));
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
            Assert.ThrowsException<OperationCanceledException>(() => ReadDeviceNames(dir, cancellation.Token));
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
            Assert.ThrowsException<InvalidDataException>(() => ReadDeviceNames(dir));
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
            CollectionAssert.AreEqual(new[] { "My PLC" }, ReadDeviceNames(destination));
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

    private static DirectoryInfo Destination(DirectoryInfo dir) => new(Path.Combine(dir.Parent!.FullName, "output"));

    private static void WithPackage(Action<DirectoryInfo> check)
    {
        var root = TextExchangeFiles.CreateStage();
        var dir = root.CreateSubdirectory("stage");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, Yaml), "Devices:\n- Name: MyPLC\n");
            File.WriteAllText(Path.Combine(dir.FullName, Log), "INFO");
            File.WriteAllText(Path.Combine(dir.FullName, Lock), """
                {"TiaImExEntries":[{"Ref":"MyPLC","Parameters":{"Name":"My PLC"}},
                {"Ref":"MyPLC/Module","Parameters":{"Name":"Module"}},
                {"Ref":"PN","Parameters":{"Name":"PN/IE"}}]}
                """);
            check(dir);
        }
        finally { TextExchangeFiles.Cleanup(root); }
    }
}
