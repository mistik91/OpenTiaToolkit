using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using static OpenTiaToolkit.Tests.Integration.HardwareDeclarationAcceptanceTests;

namespace OpenTiaToolkit.Tests.Integration;

[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class SafetyDeclarationAcceptanceTests
{
    [TestMethod]
    public async Task NativeFailsafeInventorySurvivesOmissionAndBlocksApply()
    {
        var worker = Environment.GetEnvironmentVariable("OPEN_TIA_SAFETY_DECLARATION_WORKER_EXE");
        if (string.IsNullOrWhiteSpace(worker))
            Assert.Inconclusive("Set OPEN_TIA_SAFETY_DECLARATION_WORKER_EXE to an authorized native V21.1 worker.");
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "fs-" + Guid.NewGuid().ToString("N").Substring(0, 10)));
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
            var source = await CreateEmpty("Source");
            await Call("add-device", new() { ["order-number"] = "OrderNumber:6ES7 511-1FK01-0AB0/V2.9", ["name"] = "ControllerA", ["confirm"] = true });
            var only = Path.Combine(root.FullName, "only");
            var failure = await Call("export-hardware-declaration", new()
            {
                ["expected-project-path"] = source,
                ["output-path"] = only
            }, false);
            Assert.AreEqual("Success", failure.GetProperty("nativeState").GetString());
            Assert.AreEqual("ControllerA", failure.GetProperty("knownFailsafeDevices").EnumerateArray().Single().GetString());
            StringAssert.Contains(failure.GetProperty("messages").GetRawText(), "511-1FK01-0AB0");
            Assert.IsFalse(Directory.Exists(only));

            await Call("add-device", new() { ["order-number"] = "OrderNumber:6ES7 511-1AK02-0AB0/V2.9", ["name"] = "ControllerB", ["confirm"] = true });
            var mixed = await Call("export-hardware-declaration", new()
            {
                ["expected-project-path"] = source,
                ["output-path"] = Path.Combine(root.FullName, "mixed")
            });
            Assert.AreEqual("Success", mixed.GetProperty("nativeState").GetString());
            Assert.AreEqual("partial", mixed.GetProperty("deviceCoverage").GetString());
            Assert.AreEqual("ControllerB", mixed.GetProperty("exportedDevices").EnumerateArray().Single().GetString());
            foreach (var key in new[] { "knownFailsafeDevices", "skippedDevices" })
                Assert.AreEqual("ControllerA", mixed.GetProperty(key).EnumerateArray().Single().GetString());
            Assert.IsTrue(mixed.GetProperty("safety").GetProperty("blocksImport").GetBoolean());
            await Call("close-project", new() { ["confirm"] = true });

            var target = await CreateEmpty("Target");
            var preview = await Call("import-hardware-declaration", new()
            {
                ["expected-project-path"] = target,
                ["source-path"] = mixed.GetProperty("yamlPath").GetString()!
            }, false);
            Assert.IsFalse(preview.GetProperty("nativeImportPerformed").GetBoolean());
            Assert.IsFalse(preview.GetProperty("applyAvailable").GetBoolean());
            Assert.IsFalse(preview.TryGetProperty("previewHash", out _));
            Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());
            Assert.AreEqual(0, (await Call("get-hardware-networks")).GetArrayLength());
            var inspected = preview.GetProperty("source");
            Assert.AreEqual("matched", inspected.GetProperty("provenance").GetProperty("status").GetString());
            Assert.AreEqual("ControllerA", inspected.GetProperty("provenance").GetProperty("knownFailsafeDevices")[0].GetString());
            Assert.IsTrue(inspected.GetProperty("safety").GetProperty("blocksImport").GetBoolean());

            var path = Path.Combine(root.FullName, "Station.yml");
            var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Et200Mp.yml"));
            foreach (var field in new[] { "F_Dest_Add", "FDestAdd", "Authentication", "MasterSecretConfiguration" })
            {
                File.WriteAllText(path, text);
                var args = new Dictionary<string, object> { ["expected-project-path"] = target, ["source-path"] = path };
                var valid = await Call("import-hardware-declaration", args);
                Assert.IsTrue(valid.GetProperty("applyAvailable").GetBoolean());
                args["preview-sha256"] = valid.GetProperty("previewHash").GetString()!;
                args["dry-run"] = false;
                args["confirm"] = true;
                File.WriteAllText(path, text.Replace("  - Name: SeedCPU", $"  - Name: SeedCPU\n    Parameters: {{{field}: privateValue}}"));
                var rejected = await Call("import-hardware-declaration", args, false);
                Assert.IsFalse(rejected.GetProperty("nativeImportPerformed").GetBoolean());
                Assert.IsFalse(rejected.GetProperty("applyAvailable").GetBoolean());
                Assert.IsFalse(rejected.TryGetProperty("previewHash", out _));
                Assert.IsTrue(rejected.GetProperty("applyBlockers").GetArrayLength() > 0);
                Assert.IsTrue(rejected.GetProperty("source").GetProperty("safety").GetProperty("blocksImport").GetBoolean());
                Assert.IsFalse(rejected.GetRawText().Contains("privateValue"));
                Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());
                Assert.AreEqual(0, (await Call("get-hardware-networks")).GetArrayLength());
            }
        }
        finally { await Call("close-tia-portal", new() { ["confirm"] = true }); }
    }
}
