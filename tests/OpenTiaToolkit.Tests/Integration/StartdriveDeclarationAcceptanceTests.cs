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
public sealed class StartdriveDeclarationAcceptanceTests
{
    [DataTestMethod]
    [DataRow("6SL3210-1KE11-8AF2/4.7.14", "1")]
    [DataRow("6SL5310-1BB10-1xFx/V6.3/S210", "105")]
    public async Task NativeExportIdentifiesSkippedDriveAndBlocksPartialImport(string article, string telegram)
    {
        var worker = Environment.GetEnvironmentVariable("OPEN_TIA_STARTDRIVE_DECLARATION_WORKER_EXE");
        if (string.IsNullOrWhiteSpace(worker))
            Assert.Inconclusive("Set OPEN_TIA_STARTDRIVE_DECLARATION_WORKER_EXE to an authorized native V21.1 worker.");
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "sd-" + Guid.NewGuid().ToString("N").Substring(0, 10)));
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
            await Call("add-device", new() { ["order-number"] = "OrderNumber:" + article, ["name"] = "AxisA", ["confirm"] = true });
            var before = await Call("get-hardware-drive-telegrams");
            Assert.IsTrue(before.EnumerateArray().Any(t =>
                t.GetProperty("Target").GetProperty("DeviceName").GetString() == "AxisA" &&
                t.GetProperty("TelegramType").GetString() == "MainTelegram" &&
                t.GetProperty("TelegramNumber").GetString() == telegram));
            var only = Path.Combine(root.FullName, "only");
            var failure = await Call("export-hardware-declaration", new()
            {
                ["expected-project-path"] = source,
                ["output-path"] = only
            }, false);
            Assert.AreEqual("Success", failure.GetProperty("nativeState").GetString());
            Assert.AreEqual("AxisA", failure.GetProperty("startdriveDevices").EnumerateArray().Single().GetString());
            StringAssert.Contains(failure.GetProperty("messages").GetRawText(), article.Split('/')[0]);
            Assert.IsFalse(Directory.Exists(only));

            await Call("add-device", new()
            {
                ["order-number"] = "OrderNumber:6ES7 511-1AK02-0AB0/V2.9",
                ["name"] = "Line",
                ["confirm"] = true
            });
            var mixed = await Call("export-hardware-declaration", new()
            {
                ["expected-project-path"] = source,
                ["output-path"] = Path.Combine(root.FullName, "mixed")
            });
            Assert.AreEqual("Success", mixed.GetProperty("nativeState").GetString());
            Assert.AreEqual("partial", mixed.GetProperty("deviceCoverage").GetString());
            Assert.AreEqual("Line", mixed.GetProperty("exportedDevices").EnumerateArray().Single().GetString());
            foreach (var key in new[] { "startdriveDevices", "skippedDevices" })
                Assert.AreEqual("AxisA", mixed.GetProperty(key).EnumerateArray().Single().GetString());
            Assert.AreEqual(before.GetRawText(), (await Call("get-hardware-drive-telegrams")).GetRawText());
            await Call("close-project", new() { ["confirm"] = true });

            var target = await CreateEmpty("Target");
            var preview = await Call("import-hardware-declaration", new()
            {
                ["expected-project-path"] = target,
                ["source-path"] = mixed.GetProperty("yamlPath").GetString()!
            }, false);
            var provenance = preview.GetProperty("source").GetProperty("provenance");
            Assert.AreEqual("matched", provenance.GetProperty("status").GetString());
            Assert.AreEqual("AxisA", provenance.GetProperty("startdriveDevices").EnumerateArray().Single().GetString());
            StringAssert.Contains(preview.GetProperty("blockers").GetRawText(), "Startdrive");
            Assert.IsFalse(preview.GetProperty("nativeImportPerformed").GetBoolean());
            Assert.IsFalse(preview.TryGetProperty("previewHash", out var hash) && hash.ValueKind == JsonValueKind.String);
            Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());
            Assert.AreEqual(0, (await Call("get-hardware-networks")).GetArrayLength());

            // A handwritten declaration has no manifest. Keep the entire version suffix, including /S210.
            var parts = article.Split(new[] { '/' }, 2);
            var handwritten = Path.Combine(root.FullName, "Axis.yml");
            File.WriteAllText(handwritten, $"""
                Devices:
                - Name: Station
                  Modules:
                  - Name: Axis
                    Slot: 0
                    TypeIdentifier:
                      OrderNumber: '{parts[0]}'
                      Version: '{parts[1]}'
                """);
            var inspection = await Call("import-hardware-declaration", new()
            {
                ["expected-project-path"] = target,
                ["source-path"] = handwritten
            });
            Assert.IsFalse(inspection.GetProperty("nativeImportPerformed").GetBoolean());
            Assert.IsFalse(inspection.GetProperty("applyAvailable").GetBoolean());
            Assert.IsFalse(inspection.TryGetProperty("previewHash", out hash) && hash.ValueKind == JsonValueKind.String);
            StringAssert.Contains(inspection.GetProperty("applyBlockers").GetRawText(), "SINAMICS");
            Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());
            Assert.AreEqual(0, (await Call("get-hardware-networks")).GetArrayLength());
        }
        finally { await Call("close-tia-portal", new() { ["confirm"] = true }); }
    }
}
