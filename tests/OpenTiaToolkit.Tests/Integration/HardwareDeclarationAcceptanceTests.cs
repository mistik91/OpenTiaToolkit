using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenTiaToolkit.Application.Execution;
using OpenTiaToolkit.Contracts.Commands;

namespace OpenTiaToolkit.Tests.Integration;

[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class HardwareDeclarationAcceptanceTests
{
    internal static async Task<ToolkitSession> StartNativeSession(string worker, string audit)
    {
        // TestAssemblyBootstrap pins the compatibility API root for in-process tests.
        var variables = new[] { "OPEN_TIA_PORTAL_ROOT", "TiaPortalLocation", "OPEN_TIA_PORTAL_VERSION", "OPEN_TIA_WORKER_V211_EXE" };
        var original = variables.ToDictionary(key => key, key => Environment.GetEnvironmentVariable(key));
        try
        {
            Environment.SetEnvironmentVariable("OPEN_TIA_PORTAL_ROOT", null);
            Environment.SetEnvironmentVariable("TiaPortalLocation", null);
            Environment.SetEnvironmentVariable("OPEN_TIA_PORTAL_VERSION", "V21.1");
            Environment.SetEnvironmentVariable("OPEN_TIA_WORKER_V211_EXE", worker);
            return await ToolkitSession.StartAsync(worker, audit, CancellationToken.None);
        }
        finally
        {
            foreach (var pair in original)
                Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        }
    }

    internal static async Task<JsonElement> Execute(ToolkitSession session, string name,
        Dictionary<string, object>? arguments, bool success)
    {
        var outcome = await session.ExecuteAsync(new CommandInvocation
        {
            CommandName = name,
            Arguments = (arguments ?? new()).ToDictionary(p => p.Key, p => JsonSerializer.SerializeToElement(p.Value))
        }, CancellationToken.None);
        Assert.AreEqual(success, outcome.Success, $"{name} {outcome.Message}");
        return outcome.Data.GetValueOrDefault();
    }

    [TestMethod]
    public async Task NativeDualProfinetImportVerifiesBothControllerBindingsAfterRollback()
    {
        var worker = Environment.GetEnvironmentVariable("OPEN_TIA_DUAL_PN_ACCEPTANCE_WORKER_EXE");
        if (string.IsNullOrWhiteSpace(worker))
            Assert.Inconclusive("Set OPEN_TIA_DUAL_PN_ACCEPTANCE_WORKER_EXE to an authorized native V21.1 worker.");
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "pn-" + Guid.NewGuid().ToString("N").Substring(0, 10)));
        using var session = await StartNativeSession(worker!, Path.Combine(root.FullName, "audit.jsonl"));

        Task<JsonElement> Call(string name, Dictionary<string, object>? arguments = null, bool success = true) =>
            Execute(session, name, arguments, success);

        await Call("open-tia-portal", new() { ["with-ui"] = false, ["portal-version"] = "V21.1" });
        try
        {
            await Call("create-project", new() { ["project-path"] = Path.Combine(root.FullName, "Dual"), ["confirm"] = true });
            var info = await Call("get-project-info");
            var target = info.GetProperty("Path").GetString()!;
            Assert.IsTrue(info.GetProperty("IsToolkitOwned").GetBoolean());
            Assert.IsTrue(target.StartsWith(root.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());
            var source = Path.Combine(root.FullName, "DualProfinet.yml");
            var yaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "DualProfinet.yml"));
            const string command = "import-hardware-declaration";
            async Task<JsonElement> Apply(string text, bool success)
            {
                File.WriteAllText(source, text);
                var args = new Dictionary<string, object> { ["expected-project-path"] = target, ["source-path"] = source };
                var preview = await Call(command, args);
                Assert.IsTrue(preview.GetProperty("applyAvailable").GetBoolean());
                args["preview-sha256"] = preview.GetProperty("previewHash").GetString()!;
                args["dry-run"] = false;
                args["confirm"] = true;
                return await Call(command, args, success);
            }

            var rejected = await Apply(yaml.Replace("Label: X2", "Label: X8"), false);
            Assert.IsTrue(rejected.GetProperty("nativeImportPerformed").GetBoolean());
            StringAssert.Contains(rejected.GetProperty("diagnostics").GetRawText(), "X8");
            Assert.IsTrue(rejected.GetProperty("rollbackVerified").GetBoolean());
            Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());
            Assert.AreEqual(0, (await Call("get-hardware-networks")).GetArrayLength());

            var result = await Apply(yaml, true);
            Assert.IsTrue(result.GetProperty("verified").GetBoolean());
            Assert.IsFalse(result.GetProperty("saved").GetBoolean());
            var io = result.GetProperty("verifiedIo").EnumerateArray()
                .ToDictionary(row => row.GetProperty("module").GetString()!);
            Assert.AreEqual(8, io.Count);
            var addresses = await Call("get-hardware-io-addresses");
            var networks = await Call("get-hardware-networks");

            static string? Attribute(JsonElement item, string key) => item.GetProperty("Attributes").EnumerateArray()
                .Single(a => a.GetProperty("Name").GetString() == key).GetProperty("Value").GetString();

            static void CheckNode(JsonElement node, string subnet, string address)
            {
                Assert.AreEqual(subnet, node.GetProperty("ConnectedSubnet").GetString());
                Assert.AreEqual(address, Attribute(node, "Address"));
                Assert.AreEqual("255.255.255.0", Attribute(node, "SubnetMask"));
            }

            foreach (var (label, name, subnet, system, prefix, remote) in new[]
            {
                ("X1", "PROFINETinterface_1", "SeedPN", "SeedIO", "192.168.10.", "Remote1"),
                ("X2", "ControllerTwo", "SecondPN", "SecondIO", "192.168.20.", "Remote2")
            })
            {
                var port = networks.EnumerateArray().Single(n =>
                    n.GetProperty("Target").GetProperty("DeviceName").GetString() == "MainPLC" &&
                    n.GetProperty("Target").GetProperty("ItemPath")[1].GetString() == name);
                var node = port.GetProperty("Nodes").EnumerateArray().Single();
                Assert.AreEqual(label, node.GetProperty("Name").GetString());
                CheckNode(node, subnet, prefix + "1");
                Assert.AreEqual(system, port.GetProperty("IoControllers").EnumerateArray().Single().GetProperty("IoSystemName").GetString());
                var station = networks.EnumerateArray().Single(n =>
                    n.GetProperty("Target").GetProperty("DeviceName").GetString() == remote);
                CheckNode(station.GetProperty("Nodes").EnumerateArray().Single(), subnet, prefix + "2");
                var connector = station.GetProperty("IoConnectors").EnumerateArray()
                    .Single(c => c.TryGetProperty("ConnectedIoSystemName", out var connected) && connected.GetString() == system);
                Assert.AreEqual("17", Attribute(connector, "PnDeviceNumber"));

                foreach (var (module, direction, start, bits) in new[]
                {
                    ("Inputs", "Input", 20, 16), ("Outputs", "Output", 20, 16),
                    ("AnalogIn", "Input", 32, 128), ("AnalogOut", "Output", 32, 64)
                })
                {
                    var item = remote == "Remote1" ? module : "Second" + module;
                    var expectedStart = remote == "Remote1" ? start : start + 100;
                    var row = io[remote + "/" + item];
                    Assert.AreEqual("MainPLC", row.GetProperty("controller").GetString());
                    Assert.AreEqual(expectedStart, row.GetProperty("startAddress").GetInt32());
                    var read = addresses.EnumerateArray().Single(a =>
                        a.GetProperty("Target").GetProperty("DeviceName").GetString() == remote &&
                        a.GetProperty("Target").GetProperty("ItemPath")[0].GetString() == item);
                    Assert.AreEqual(direction, Attribute(read, "IoType"));
                    Assert.AreEqual(expectedStart.ToString(), Attribute(read, "StartAddress"));
                    Assert.AreEqual(bits.ToString(), Attribute(read, "Length"));
                }
            }

            await Call("save-project", new() { ["confirm"] = true });
            await Call("close-project", new() { ["confirm"] = true });
            await Call("open-project", new() { ["project-path"] = target });
            Assert.AreEqual(target, (await Call("get-project-info")).GetProperty("Path").GetString());
            Assert.AreEqual(networks.GetRawText(), (await Call("get-hardware-networks")).GetRawText());
            Assert.AreEqual(addresses.GetRawText(), (await Call("get-hardware-io-addresses")).GetRawText());
        }
        finally { await Call("close-tia-portal", new() { ["confirm"] = true }); }
    }

    [TestMethod]
    public Task NativeEt200SpImportVerifiesMixedIoAndPersistsTheStation() =>
        VerifyEt200SpImport(testOverlap: false);

    [TestMethod]
    public Task NativeEt200SpImportRejectsOverlapAndAcceptsAdjacentInputsAfterRollback() =>
        VerifyEt200SpImport(testOverlap: true);

    private static async Task VerifyEt200SpImport(bool testOverlap)
    {
        var worker = Environment.GetEnvironmentVariable("OPEN_TIA_ET200SP_ACCEPTANCE_WORKER_EXE");
        if (string.IsNullOrWhiteSpace(worker))
            Assert.Inconclusive("Set OPEN_TIA_ET200SP_ACCEPTANCE_WORKER_EXE to an authorized native V21.1 worker.");
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "et-" + Guid.NewGuid().ToString("N").Substring(0, 10)));
        using var session = await StartNativeSession(worker!, Path.Combine(root.FullName, "audit.jsonl"));

        Task<JsonElement> Call(string name, Dictionary<string, object>? arguments = null, bool success = true) =>
            Execute(session, name, arguments, success);

        await Call("open-tia-portal", new() { ["with-ui"] = false, ["portal-version"] = "V21.1" });
        try
        {
            await Call("create-project", new() { ["project-path"] = Path.Combine(root.FullName, "Station"), ["confirm"] = true });
            var info = await Call("get-project-info");
            var target = info.GetProperty("Path").GetString()!;
            Assert.IsTrue(info.GetProperty("IsToolkitOwned").GetBoolean());
            Assert.IsTrue(target.StartsWith(root.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());
            var source = Path.Combine(root.FullName, "Et200Sp.yml");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Et200Sp.yml"), source);
            var args = new Dictionary<string, object> { ["expected-project-path"] = target, ["source-path"] = source };
            const string command = "import-hardware-declaration";
            if (testOverlap)
            {
                // The 16-bit digital input occupies bytes 20 and 21.
                var original = File.ReadAllText(source);
                void MoveAnalogInput(int start) =>
                    File.WriteAllText(source, original.Replace("InputAddress: '32'", $"InputAddress: '{start}'"));

                MoveAnalogInput(20);
                var duplicate = await Call(command, args);
                Assert.IsFalse(duplicate.GetProperty("applyAvailable").GetBoolean());
                Assert.IsFalse(duplicate.GetProperty("nativeImportPerformed").GetBoolean());
                Assert.IsFalse(duplicate.TryGetProperty("previewHash", out _));

                MoveAnalogInput(21);
                var overlap = await Call(command, args);
                Assert.IsTrue(overlap.GetProperty("applyAvailable").GetBoolean());
                var rejected = await Call(command, new Dictionary<string, object>(args)
                {
                    ["preview-sha256"] = overlap.GetProperty("previewHash").GetString()!,
                    ["dry-run"] = false,
                    ["confirm"] = true
                }, success: false);
                Assert.IsTrue(rejected.GetProperty("nativeImportPerformed").GetBoolean());
                Assert.IsTrue(rejected.GetProperty("rollbackVerified").GetBoolean());
                Assert.IsFalse(rejected.GetProperty("saved").GetBoolean());
                Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());
                Assert.AreEqual(0, (await Call("get-hardware-networks")).GetArrayLength());

                MoveAnalogInput(22);
            }
            var preview = await Call(command, args);
            Assert.IsTrue(preview.GetProperty("applyAvailable").GetBoolean());
            var device = preview.GetProperty("source").GetProperty("ioSystems")[0].GetProperty("deviceInterfaces")[0];
            Assert.AreEqual("Remote1/Remote1Head/PROFINETinterface", device.GetProperty("reference").GetString());
            Assert.AreEqual(17, device.GetProperty("pnDeviceNumber").GetInt32());
            args["preview-sha256"] = preview.GetProperty("previewHash").GetString()!;
            args["dry-run"] = false;
            args["confirm"] = true;
            var result = await Call(command, args);
            Assert.AreEqual("committed", result.GetProperty("transactionStatus").GetString());
            Assert.IsTrue(result.GetProperty("applied").GetBoolean());
            Assert.IsTrue(result.GetProperty("verified").GetBoolean());
            Assert.IsFalse(result.GetProperty("saved").GetBoolean());
            var io = result.GetProperty("verifiedIo").EnumerateArray().ToDictionary(row => row.GetProperty("slot").GetInt32());
            Assert.AreEqual(4, io.Count);
            foreach (var (slot, direction, start, length, end) in new[]
            {
                (1, "Input", 20, 16, 21), (2, "Output", 20, 16, 21),
                (3, "Input", testOverlap ? 22 : 32, 128, testOverlap ? 37 : 47), (4, "Output", 32, 64, 39)
            })
            {
                Assert.AreEqual(1, io[slot].GetProperty("submoduleSlot").GetInt32());
                Assert.AreEqual(direction, io[slot].GetProperty("direction").GetString());
                Assert.AreEqual(start, io[slot].GetProperty("startAddress").GetInt32());
                Assert.AreEqual(length, io[slot].GetProperty("lengthBits").GetInt32());
                Assert.AreEqual("MainPLC", io[slot].GetProperty("controller").GetString());
                Assert.AreEqual(end, io[slot].GetProperty("endAddress").GetInt32());
            }

            var reads = new[] { "get-hardware-tree", "get-hardware-networks", "get-hardware-io-addresses" };
            var before = new Dictionary<string, JsonElement>();
            foreach (var read in reads) before[read] = await Call(read);
            var remote = before["get-hardware-networks"].EnumerateArray()
                .Single(n => n.GetProperty("Target").GetProperty("DeviceName").GetString() == "Remote1");
            Assert.AreEqual("SeedPN", remote.GetProperty("Nodes").EnumerateArray().Single().GetProperty("ConnectedSubnet").GetString());
            var connector = remote.GetProperty("IoConnectors").EnumerateArray()
                .Single(c => c.TryGetProperty("ConnectedIoSystemName", out var name) && name.GetString() == "SeedIO");
            var number = connector.GetProperty("Attributes").EnumerateArray()
                .Single(a => a.GetProperty("Name").GetString() == "PnDeviceNumber");
            Assert.AreEqual("17", number.GetProperty("Value").GetString());
            var server = before["get-hardware-tree"].EnumerateArray()
                .Single(d => d.GetProperty("DeviceName").GetString() == "Remote1")
                .GetProperty("Items").EnumerateArray().Single(i => i.GetProperty("PositionNumber").GetInt32() == 5);
            Assert.AreEqual("OrderNumber:6ES7 193-6PA00-0AA0/V1.2", server.GetProperty("TypeIdentifier").GetString());

            await Call("save-project", new() { ["confirm"] = true });
            await Call("close-project", new() { ["confirm"] = true });
            await Call("open-project", new() { ["project-path"] = target });
            Assert.AreEqual(target, (await Call("get-project-info")).GetProperty("Path").GetString());
            Assert.AreEqual(2, (await Call("list-devices")).GetArrayLength());
            foreach (var read in reads) Assert.AreEqual(before[read].GetRawText(), (await Call(read)).GetRawText(), read);
        }
        finally { await Call("close-tia-portal", new() { ["confirm"] = true }); }
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task NativeImportRollsBackLostFieldsAndPersistsOnlyOnExplicitSave(bool persist)
    {
        var worker = Environment.GetEnvironmentVariable("OPEN_TIA_HWD_ACCEPTANCE_WORKER_EXE");
        if (string.IsNullOrWhiteSpace(worker))
            Assert.Inconclusive("Set OPEN_TIA_HWD_ACCEPTANCE_WORKER_EXE to an authorized native V21.1 worker.");
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "hwd-" + Guid.NewGuid().ToString("N").Substring(0, 10)));
        using var session = await StartNativeSession(worker!, Path.Combine(root.FullName, "audit.jsonl"));

        async Task<JsonElement> Call(string name, Dictionary<string, object>? arguments = null, bool? success = true)
        {
            var outcome = await session.ExecuteAsync(new CommandInvocation
            {
                CommandName = name,
                Arguments = (arguments ?? new()).ToDictionary(p => p.Key, p => JsonSerializer.SerializeToElement(p.Value))
            }, CancellationToken.None);
            if (success.HasValue) Assert.AreEqual(success.Value, outcome.Success, $"{name} {outcome.Message}");
            else Assert.AreEqual(outcome.Success, outcome.Data!.Value.GetProperty("success").GetBoolean(), outcome.Message);
            return outcome.Data.GetValueOrDefault();
        }

        Assert.IsTrue((await Call("capabilities")).GetProperty("hardwareDeclarationImport").GetProperty("applyAvailable").GetBoolean());
        await Call("open-tia-portal", new() { ["with-ui"] = false, ["portal-version"] = "V21.1" });
        try
        {
            await Call("create-project", new() { ["project-path"] = Path.Combine(root.FullName, "HwdTarget"), ["confirm"] = true });
            var info = await Call("get-project-info");
            var target = info.GetProperty("Path").GetString()!;
            Assert.IsTrue(info.GetProperty("IsToolkitOwned").GetBoolean());
            Assert.IsTrue(target.StartsWith(root.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());
            var path = Path.Combine(root.FullName, "Station.hwl.yml");
            const string yaml = """
                Devices:
                - Name: HandPLC
                  Modules:
                  - Name: HandCPU
                    Slot: 1
                    TypeIdentifier: {OrderNumber: '6ES7 511-1AK02-0AB0', Version: 'V2.9'}
                """;
            const string command = "import-hardware-declaration";
            var preview = new Dictionary<string, object> { ["expected-project-path"] = target, ["source-path"] = path };
            async Task<JsonElement> Apply(bool success)
            {
                var review = await Call(command, preview);
                Assert.IsTrue(review.GetProperty("applyAvailable").GetBoolean());
                var apply = new Dictionary<string, object>(preview)
                {
                    ["confirm"] = true,
                    ["dry-run"] = false,
                    ["preview-sha256"] = review.GetProperty("previewHash").GetString()!
                };
                var result = await Call(command, apply, success);
                var replay = await Call(command, apply, false);
                Assert.IsFalse(replay.GetProperty("nativeImportPerformed").GetBoolean());
                return result;
            }

            File.WriteAllText(path, yaml + "\n    Parameters: {UnrecognizedSetting: 99}\n");
            var rejected = await Apply(false);
            Assert.AreEqual(1, rejected.GetProperty("observedDevices").GetInt32());
            Assert.IsTrue(rejected.GetProperty("rollbackVerified").GetBoolean());
            Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());

            File.WriteAllText(path, yaml + "\n");
            var committed = await Apply(true);
            Assert.IsTrue(committed.GetProperty("applied").GetBoolean());
            Assert.IsTrue(committed.GetProperty("verified").GetBoolean());
            Assert.IsFalse(committed.GetProperty("saved").GetBoolean());
            Assert.AreEqual(1, (await Call("list-devices")).GetArrayLength());
            Assert.AreEqual(yaml + "\n", File.ReadAllText(path));
            async Task<string[]> Snapshot(string folder)
            {
                var output = Path.Combine(root.FullName, folder);
                var export = await Call("export-hardware-declaration", new()
                {
                    ["expected-project-path"] = target,
                    ["output-path"] = output
                });
                Assert.AreEqual("complete", export.GetProperty("deviceCoverage").GetString());
                return new[] { "Hardware.yml", "Hardware.tia.lock.json" }
                    .Select(file => Convert.ToBase64String(File.ReadAllBytes(Path.Combine(output, file)))).ToArray();
            }

            var before = await Snapshot("before");
            if (persist) await Call("save-project", new() { ["confirm"] = true });
            var args = new Dictionary<string, object>
            {
                ["expected-project-path"] = target,
                ["device-name"] = "HandPLC",
                ["confirm"] = true
            };
            foreach (var invalid in new[]
            {
                new Dictionary<string, object>(args) { ["device-name"] = "Missing" },
                new Dictionary<string, object>(args) { ["device-name"] = "handplc" },
                new Dictionary<string, object>(args) { ["expected-project-path"] = target + ".other" },
                new Dictionary<string, object>(args) { ["expected-project-path"] = Path.GetFileName(target) }
            })
            {
                var blocked = await Call("compile-device", invalid, false);
                Assert.IsFalse(blocked.GetProperty("compilePerformed").GetBoolean());
            }
            CollectionAssert.AreEqual(before, await Snapshot("afterRejectedTargets"));
            await Call("compile-software", new() { ["plc-name"] = "HandPLC" });
            var result = await Call("compile-device", args, null);
            Assert.AreEqual(target, result.GetProperty("projectPath").GetString());
            Assert.AreEqual("HandPLC", result.GetProperty("deviceName").GetString());
            Assert.IsTrue(result.GetProperty("compilePerformed").GetBoolean());
            Assert.IsFalse(result.GetProperty("saved").GetBoolean());
            var errors = result.GetProperty("errorCount").GetInt32();
            var state = result.GetProperty("state").GetString();
            Assert.AreEqual(errors == 0 && state != "Error", result.GetProperty("success").GetBoolean());
            if (errors > 0)
            {
                Assert.IsTrue(result.GetProperty("diagnostics").EnumerateArray().Any(d =>
                    d.GetProperty("Severity").GetString() == "Error" &&
                    !string.IsNullOrWhiteSpace(d.GetProperty("Description").GetString())));
            }
            await Call("close-project", new() { ["confirm"] = true });
            await Call("open-project", new() { ["project-path"] = target });
            Assert.AreEqual(target, (await Call("get-project-info")).GetProperty("Path").GetString());
            Assert.AreEqual(persist ? 1 : 0, (await Call("list-devices")).GetArrayLength());
            if (persist) CollectionAssert.AreEqual(before, await Snapshot("reopened"));
            Assert.AreEqual(yaml + "\n", File.ReadAllText(path));
        }
        finally { await Call("close-tia-portal", new() { ["confirm"] = true }); }
    }
}
