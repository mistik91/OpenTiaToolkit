using OpenTiaToolkit.Contracts.Commands;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Tests.Integration;

[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class GsdLayoutAcceptanceTests
{
    [TestMethod]
    public async Task NativeLayoutRollsBackWrongWidthAndPersistsVerifiedIo()
    {
        var worker = Environment.GetEnvironmentVariable("OPEN_TIA_GSD_ACCEPTANCE_WORKER_EXE");
        if (string.IsNullOrWhiteSpace(worker))
            Assert.Inconclusive("Requires an authorized native V21.1 worker and the EB80 20210706 profile.");
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gsd-" + Guid.NewGuid().ToString("N").Substring(0, 10)));
        using var session = await HardwareDeclarationAcceptanceTests.StartNativeSession(worker!, Path.Combine(root.FullName, "audit.jsonl"));
        async Task<JsonElement> Call(string name, Dictionary<string, object>? args = null, bool success = true)
        {
            var result = await session.ExecuteAsync(new CommandInvocation
            {
                CommandName = name,
                Arguments = (args ?? new()).ToDictionary(p => p.Key, p => JsonSerializer.SerializeToElement(p.Value))
            }, CancellationToken.None);
            Assert.AreEqual(success, result.Success, $"{name} {result.Message}");
            return result.Data.GetValueOrDefault();
        }

        Task<JsonElement> Patch(bool preview, int bits, bool success) => Call("apply-hardware-patch", new()
        {
            ["operations"] = new[] { new
            {
                op = "create-gsd-layout", deviceName = "Valves", itemName = "ValveHead",
                typeIdentifier = "GSD:GSDML-V2.33-METALWORK-EB80-20210706.XML/DAP/DIM 12",
                gsdSlots = new[]
                {
                    new { slot = 1, action = "replace", expectedModule = "16byteoutput", module = "4byteoutput",
                        submodule = "4byteoutput", ioType = "Output", lengthBits = bits, startAddress = 2128 },
                    new { slot = 2, action = "keep", expectedModule = "Status1byteinput", module = "Status1byteinput",
                        submodule = "Status1byteinput", ioType = "Input", lengthBits = 8, startAddress = 2128 }
                }
            } },
            ["dry-run"] = preview,
            ["confirm-destructive"] = true,
            ["confirm"] = !preview
        }, success);

        await Call("open-tia-portal", new() { ["with-ui"] = false, ["portal-version"] = "V21.1" });
        try
        {
            await Call("create-project", new() { ["project-path"] = Path.Combine(root.FullName, "Target"), ["confirm"] = true });
            var info = await Call("get-project-info");
            var path = info.GetProperty("Path").GetString()!;
            Assert.IsTrue(info.GetProperty("IsToolkitOwned").GetBoolean());
            Assert.IsTrue(path.StartsWith(root.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            async Task Reopen()
            {
                await Call("close-project", new() { ["confirm"] = true });
                await Call("open-project", new() { ["project-path"] = path });
                Assert.AreEqual(path, (await Call("get-project-info")).GetProperty("Path").GetString());
            }

            Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());
            var preview = await Patch(true, 32, true);
            Assert.IsTrue(preview.GetProperty("PreviewIsolated").GetBoolean());
            Assert.IsTrue(preview.GetProperty("PreviewDiscarded").GetBoolean());
            Assert.IsFalse(preview.GetProperty("Applied").GetBoolean());
            Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());

            var rejected = await Patch(false, 31, false);
            Assert.IsTrue(rejected.GetProperty("RolledBack").GetBoolean());
            StringAssert.Contains(rejected.GetProperty("SafetyMessage").GetString(), "IO mismatch");
            Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());
            await Reopen();
            Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());
            Assert.IsTrue((await Patch(false, 32, true)).GetProperty("Applied").GetBoolean());
            var tree = await Call("get-hardware-tree");
            var io = await Call("get-hardware-io-addresses");
            Assert.AreEqual(1, tree.GetArrayLength());
            Assert.IsTrue(io.GetArrayLength() >= 2);
            await Call("save-project", new() { ["confirm"] = true });
            await Reopen();
            Assert.AreEqual(tree.GetRawText(), (await Call("get-hardware-tree")).GetRawText());
            Assert.AreEqual(io.GetRawText(), (await Call("get-hardware-io-addresses")).GetRawText());
        }
        finally { await Call("close-tia-portal", new() { ["confirm"] = true }); }
    }
}
