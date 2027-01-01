using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using static OpenTiaToolkit.Tests.Integration.HardwareDeclarationAcceptanceTests;

namespace OpenTiaToolkit.Tests.Integration;

[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class AdditiveDeclarationAcceptanceTests
{
    [TestMethod]
    public async Task NativeAdditionPreservesSavedControllerAcrossFailureAndCommit()
    {
        var worker = Environment.GetEnvironmentVariable("OPEN_TIA_ADDITIVE_DECLARATION_WORKER_EXE");
        if (string.IsNullOrWhiteSpace(worker))
            Assert.Inconclusive("Set OPEN_TIA_ADDITIVE_DECLARATION_WORKER_EXE to an authorized native V21.1 worker.");
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "add-" + Guid.NewGuid().ToString("N").Substring(0, 10)));
        using var session = await StartNativeSession(worker!, Path.Combine(root.FullName, "audit.jsonl"));
        Task<JsonElement> Call(string name, Dictionary<string, object>? args = null, bool success = true) =>
            Execute(session, name, args, success);

        async Task<string> CreateEmpty(string name)
        {
            await Call("create-project", new() { ["project-path"] = Path.Combine(root.FullName, name), ["confirm"] = true });
            var info = await Call("get-project-info");
            var target = info.GetProperty("Path").GetString()!;
            Assert.IsTrue(info.GetProperty("IsToolkitOwned").GetBoolean());
            Assert.IsTrue(target.StartsWith(root.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());
            return target;
        }

        await Call("open-tia-portal", new() { ["with-ui"] = false, ["portal-version"] = "V21.1" });
        try
        {
            var project = await CreateEmpty("Target");
            await Call("add-device", new() { ["order-number"] = "OrderNumber:6ES7 511-1AK02-0AB0/V2.9", ["name"] = "Existing", ["confirm"] = true });
            const string command = "import-hardware-declaration";
            var path = Path.Combine(root.FullName, "Station.yml");
            var yaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Et200MpAddition.yml"));
            File.WriteAllText(path, yaml);
            var args = new Dictionary<string, object> { ["expected-project-path"] = project, ["source-path"] = path, ["additive"] = true };
            Assert.IsFalse((await Call(command, args, false)).GetProperty("nativeImportPerformed").GetBoolean());
            await Call("save-project", new() { ["confirm"] = true });
            var original = (await Call("get-hardware-tree")).GetRawText();
            args["additive"] = false;
            await Call(command, args, false);
            args["additive"] = true;
            foreach (var conflict in new[]
            {
                yaml.Replace("MainPLC", "Existing"),
                yaml.Replace("192.168.10.", "192.168.0."),
                yaml.Replace("192.168.10.2/", "192.168.11.2/"),
                yaml.Replace("InputAddress: '32'", "InputAddress: '21'"),
                yaml.Replace("\r\n", "\n").Replace("Remote1Head\n    Slot: 1", "Remote1Head\n    Slot: 0")
            })
            {
                File.WriteAllText(path, conflict);
                var blocked = await Call(command, args, false);
                Assert.IsFalse(blocked.TryGetProperty("previewHash", out _));
                Assert.IsFalse(blocked.GetProperty("nativeImportPerformed").GetBoolean());
                Assert.IsFalse(blocked.GetProperty("hardwareApiInvoked").GetBoolean());
            }

            async Task<JsonElement> Apply(string text, bool success)
            {
                File.WriteAllText(path, text);
                var preview = await Call(command, args);
                Assert.IsTrue(preview.GetProperty("target").GetProperty("additive").GetBoolean());
                return await Call(command, new(args)
                {
                    ["preview-sha256"] = preview.GetProperty("previewHash").GetString()!,
                    ["confirm"] = true,
                    ["dry-run"] = false
                }, success);
            }

            // TIA generates the interface identifier. Force a late mismatch in the verification export.
            var mismatch = yaml.Replace("PROFINETinterface_1_1", "UnmatchedInterface");
            var bad = await Apply(mismatch, false);
            Assert.IsTrue(bad.GetProperty("hardwareApiInvoked").GetBoolean());
            Assert.AreEqual(3, bad.GetProperty("observedDevices").GetInt32());
            var checks = bad.GetProperty("rollbackChecks");
            foreach (var key in new[] { "exportVerified", "yamlMatches", "lockMatches", "inventoryMatches" })
                Assert.IsTrue(checks.GetProperty(key).GetBoolean(), checks.GetRawText());
            // HF1 can keep a just-created project dirty despite identical hardware readback.
            var dirty = checks.GetProperty("modified").GetBoolean();
            Assert.AreEqual(dirty, bad.GetProperty("recoveryRequired").GetBoolean());
            Assert.AreEqual(!dirty, bad.GetProperty("rollbackVerified").GetBoolean());
            Assert.AreEqual(original, (await Call("get-hardware-tree")).GetRawText());

            await Call("close-project", new() { ["confirm"] = true });
            await Call("open-project", new() { ["project-path"] = project });
            Assert.AreEqual(project, (await Call("get-project-info")).GetProperty("Path").GetString());
            Assert.AreEqual(original, (await Call("get-hardware-tree")).GetRawText());
            bad = await Apply(mismatch, false);
            Assert.IsTrue(bad.GetProperty("rollbackVerified").GetBoolean(), bad.GetProperty("rollbackChecks").GetRawText());
            Assert.AreEqual(original, (await Call("get-hardware-tree")).GetRawText());
            var result = await Apply(yaml, true);
            Assert.IsTrue(result.GetProperty("hardwareApiInvoked").GetBoolean());
            Assert.IsFalse(result.GetProperty("nativeImportPerformed").GetBoolean());
            Assert.IsTrue(result.GetProperty("verified").GetBoolean());
            Assert.IsFalse(result.GetProperty("saved").GetBoolean());
            Assert.AreEqual(6, result.GetProperty("verifiedIo").GetArrayLength());
            Assert.AreEqual(3, (await Call("list-devices")).GetArrayLength());

            // Keep the first remote station and extend only its existing controller's IO system.
            await Call("save-project", new() { ["confirm"] = true });
            await Call("close-project", new() { ["confirm"] = true });
            await Call("open-project", new() { ["project-path"] = project });
            Assert.AreEqual(project, (await Call("get-project-info")).GetProperty("Path").GetString());
            var extended = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Et200MpExtension.yml"));
            File.WriteAllText(path, extended);
            await Call(command, args, false);
            args["existing-controller"] = "Existing/Existing_1/PROFINETinterface_1";
            await Call(command, args, false);
            args["existing-controller"] = "MainPLC/SeedCPU/PROFINETinterface_1_1";
            foreach (var conflict in new[]
            {
                extended.Replace("PnDeviceNumber: 18", "PnDeviceNumber: 17"),
                extended.Replace("InputAddress: '100'", "InputAddress: '21'"),
                extended.Replace("192.168.10.3", "192.168.10.2"),
                extended.Replace("SeedPN", "AnotherSubnet")
            })
            {
                File.WriteAllText(path, conflict);
                var blocked = await Call(command, args, false);
                Assert.IsFalse(blocked.TryGetProperty("previewHash", out _));
                Assert.IsFalse(blocked.GetProperty("hardwareApiInvoked").GetBoolean());
            }

            File.WriteAllText(path, extended);
            var eligible = await Call(command, args);
            var target = eligible.GetProperty("target");
            Assert.AreEqual(args["existing-controller"], target.GetProperty("existingController").GetString());
            Assert.AreEqual(64, target.GetProperty("existingIoSha256").GetString()!.Length);
            var changedSelector = new Dictionary<string, object>(args)
            {
                ["existing-controller"] = "Existing/Existing_1/PROFINETinterface_1",
                ["dry-run"] = false,
                ["confirm"] = true,
                ["preview-sha256"] = eligible.GetProperty("previewHash").GetString()!
            };
            var rejected = await Call(command, changedSelector, false);
            Assert.IsFalse(rejected.GetProperty("hardwareApiInvoked").GetBoolean());
            changedSelector["existing-controller"] = args["existing-controller"];
            var replay = await Call(command, changedSelector, false);
            Assert.IsFalse(replay.GetProperty("hardwareApiInvoked").GetBoolean());
            var before = (await Call("get-hardware-networks")).GetRawText();
            var failed = await Apply(extended.Replace("NewInputs_1", "UnexpectedInputName"), false);
            Assert.AreEqual(4, failed.GetProperty("observedDevices").GetInt32());
            Assert.IsTrue(failed.GetProperty("rollbackVerified").GetBoolean());
            Assert.IsTrue(failed.GetProperty("rollbackChecks").GetProperty("ioMatches").GetBoolean());
            Assert.AreEqual(before, (await Call("get-hardware-networks")).GetRawText());
            var added = await Apply(extended, true);
            Assert.IsTrue(added.GetProperty("verified").GetBoolean());
            Assert.IsFalse(added.GetProperty("saved").GetBoolean());
            Assert.AreEqual(2, added.GetProperty("verifiedIo").GetArrayLength());
            Assert.AreEqual(4, (await Call("list-devices")).GetArrayLength());

            // Append to Remote1 while Remote2 shares the controller.
            await Call("save-project", new() { ["confirm"] = true });
            await Call("close-project", new() { ["confirm"] = true });
            await Call("open-project", new() { ["project-path"] = project });
            Assert.AreEqual(project, (await Call("get-project-info")).GetProperty("Path").GetString());
            var modules = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Et200MpModules.yml"));
            // Both selected stations exist, but only Remote1 matches this declaration.
            var network = (await Call("get-hardware-networks")).GetRawText();
            var tree = (await Call("get-hardware-tree")).GetRawText();
            var io = (await Call("get-hardware-io-addresses")).GetRawText();
            File.WriteAllText(path, modules);
            args["existing-station"] = "Remote2/Remote2Head/PROFINETinterface_1";
            var mismatchResult = await Call(command, args, false);
            Assert.IsFalse(mismatchResult.TryGetProperty("previewHash", out _));
            Assert.IsFalse(mismatchResult.GetProperty("hardwareApiInvoked").GetBoolean());
            args["existing-station"] = "Remote1/Remote1Head/PROFINETinterface";
            var controllerLink = "  - Ref: " + args["existing-controller"];
            var stationLink = "  - Ref: " + args["existing-station"];
            modules = modules.Replace("\r\n", "\n");
            StringAssert.Contains(modules, controllerLink + "\n" + stationLink);
            modules = modules.Replace(controllerLink + "\n" + stationLink, stationLink + "\n" + controllerLink);
            foreach (var conflict in new[] { modules.Replace("Slot: 7", "Slot: 6"), modules.Replace("'120'", "'101'"),
                modules.Replace("  - Name: ExtraOutputs\n", "    - Name: Spare\n      Slot: 2\n  - Name: ExtraOutputs\n") })
            {
                File.WriteAllText(path, conflict);
                var blocked = await Call(command, args, false);
                Assert.IsFalse(blocked.TryGetProperty("previewHash", out _));
                Assert.IsFalse(blocked.GetProperty("hardwareApiInvoked").GetBoolean());
            }
            Assert.AreEqual(tree, (await Call("get-hardware-tree")).GetRawText());
            Assert.AreEqual(io, (await Call("get-hardware-io-addresses")).GetRawText());
            Assert.AreEqual(network, (await Call("get-hardware-networks")).GetRawText());
            var rollback = await Apply(modules.Replace("ExtraOutputs_1", "UnexpectedOutputName"), false);
            Assert.IsTrue(rollback.GetProperty("rollbackVerified").GetBoolean());
            Assert.IsTrue(rollback.GetProperty("rollbackChecks").GetProperty("ioMatches").GetBoolean());
            Assert.AreEqual(tree, (await Call("get-hardware-tree")).GetRawText());
            Assert.AreEqual(io, (await Call("get-hardware-io-addresses")).GetRawText());
            var appended = await Apply(modules, true);
            Assert.IsTrue(appended.GetProperty("verified").GetBoolean());
            Assert.IsFalse(appended.GetProperty("saved").GetBoolean());
            Assert.AreEqual(2, appended.GetProperty("verifiedIo").GetArrayLength());
            Assert.AreEqual(4, (await Call("list-devices")).GetArrayLength());
            Assert.AreEqual(network, (await Call("get-hardware-networks")).GetRawText());
        }
        finally { await Call("close-tia-portal", new() { ["confirm"] = true }); }
    }
}
