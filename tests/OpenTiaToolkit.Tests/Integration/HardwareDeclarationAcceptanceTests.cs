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
