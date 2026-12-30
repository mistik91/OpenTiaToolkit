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
public sealed class Et200FamilyAcceptanceTests
{
    [DataTestMethod]
    [DataRow("Et200Mp.yml", "155-5AA01-0AB0", "V4.1")]
    [DataRow("Et200Mp.yml", "155-5AA00-0AC0", "V4.4")]
    [DataRow("Et200Sp.yml", "155-6AU02-0BN0", "V6.4")]
    public async Task NativeImportVerifiesModuleVariantsAndPersistence(string example, string head, string version)
    {
        var worker = Environment.GetEnvironmentVariable("OPEN_TIA_ET200_FAMILY_WORKER_EXE");
        if (string.IsNullOrWhiteSpace(worker))
            Assert.Inconclusive("Set OPEN_TIA_ET200_FAMILY_WORKER_EXE to an authorized native V21.1 worker.");
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "io-" + Guid.NewGuid().ToString("N").Substring(0, 10)));
        using var session = await StartNativeSession(worker!, Path.Combine(root.FullName, "audit.jsonl"));
        Task<JsonElement> Call(string name, Dictionary<string, object>? args = null, bool success = true) =>
            Execute(session, name, args, success);

        var mp = example == "Et200Mp.yml";
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, example));
        // Change only scratch copies of the handwritten examples.
        text = text.Replace("\r\n", "\n");
        text = mp ? text.Replace("155-5AA01-0AB0", head).Replace("V4.1", version)
            : text.Replace("131-6BH01", "131-6BF01").Replace("132-6BH01", "132-6BF01");
        var source = Path.Combine(root.FullName, example);
        await Call("open-tia-portal", new() { ["with-ui"] = false, ["portal-version"] = "V21.1" });
        try
        {
            await Call("create-project", new() { ["project-path"] = Path.Combine(root.FullName, "Station"), ["confirm"] = true });
            var info = await Call("get-project-info");
            var target = info.GetProperty("Path").GetString()!;
            Assert.IsTrue(info.GetProperty("IsToolkitOwned").GetBoolean());
            Assert.IsTrue(target.StartsWith(root.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());

            async Task<JsonElement> Import(string yaml, bool success)
            {
                File.WriteAllText(source, yaml);
                const string command = "import-hardware-declaration";
                var args = new Dictionary<string, object> { ["expected-project-path"] = target, ["source-path"] = source };
                var preview = await Call(command, args);
                Assert.IsTrue(preview.GetProperty("applyAvailable").GetBoolean());
                Assert.IsFalse(preview.GetProperty("nativeImportPerformed").GetBoolean());
                args["preview-sha256"] = preview.GetProperty("previewHash").GetString()!;
                args["dry-run"] = false;
                args["confirm"] = true;
                return await Call(command, args, success);
            }

            async Task ExpectSlotRejection(string invalid, string module, int slot)
            {
                Assert.AreNotEqual(text, invalid);
                var rejected = await Import(invalid, false);
                Assert.IsTrue(rejected.GetProperty("nativeImportPerformed").GetBoolean());
                Assert.IsTrue(rejected.GetProperty("rollbackVerified").GetBoolean());
                var diagnostics = rejected.GetProperty("diagnostics");
                Assert.IsTrue(diagnostics.EnumerateArray().Any(d =>
                    d.GetString()!.Contains(module) && d.GetString()!.Contains($"#{slot}")), diagnostics.GetRawText());
                Assert.AreEqual(0, (await Call("list-devices")).GetArrayLength());
                Assert.AreEqual(0, (await Call("get-hardware-networks")).GetArrayLength());
            }

            if (head == "155-5AA01-0AB0")
            {
                await ExpectSlotRejection(text.Replace("Remote1Head\n    Slot: 1", "Remote1Head\n    Slot: 0"), "Remote1Head", 0);
                // Replace a DI with a DI so the only invalid choice is the module family.
                await ExpectSlotRejection(text.Replace("521-1BL00-0AB0\n      Version: V1.0",
                    "131-6BF01-0BA0\n      Version: V0.0"), "Inputs", 2);
            }

            var result = await Import(text, true);
            Assert.AreEqual("committed", result.GetProperty("transactionStatus").GetString());
            Assert.IsTrue(result.GetProperty("verified").GetBoolean());
            Assert.IsFalse(result.GetProperty("saved").GetBoolean());
            var tree = await Call("get-hardware-tree");
            var io = await Call("get-hardware-io-addresses");
            var network = await Call("get-hardware-networks");
            CheckModules(mp, $"OrderNumber:6ES7 {head}/{version}", result.GetProperty("verifiedIo"), tree, io);
            JsonElement CheckInterface(string device, string address)
            {
                var port = network.EnumerateArray().Single(n => n.GetProperty("Target").GetProperty("DeviceName").GetString() == device);
                var node = port.GetProperty("Nodes").EnumerateArray().Single();
                Assert.AreEqual("SeedPN", node.GetProperty("ConnectedSubnet").GetString());
                Assert.AreEqual(address, Attribute(node, "Address"));
                Assert.AreEqual("255.255.255.0", Attribute(node, "SubnetMask"));
                return port;
            }

            var controller = CheckInterface("MainPLC", "192.168.10.1");
            Assert.AreEqual("SeedIO", controller.GetProperty("IoControllers").EnumerateArray().Single().GetProperty("IoSystemName").GetString());
            var remote = CheckInterface("Remote1", "192.168.10.2");
            var connector = remote.GetProperty("IoConnectors").EnumerateArray()
                .Single(c => c.TryGetProperty("ConnectedIoSystemName", out var name) && name.GetString() == "SeedIO");
            Assert.AreEqual("17", Attribute(connector, "PnDeviceNumber"));

            await Call("save-project", new() { ["confirm"] = true });
            await Call("close-project", new() { ["confirm"] = true });
            await Call("open-project", new() { ["project-path"] = target });
            Assert.AreEqual(target, (await Call("get-project-info")).GetProperty("Path").GetString());
            Assert.AreEqual(tree.GetRawText(), (await Call("get-hardware-tree")).GetRawText());
            Assert.AreEqual(io.GetRawText(), (await Call("get-hardware-io-addresses")).GetRawText());
            Assert.AreEqual(network.GetRawText(), (await Call("get-hardware-networks")).GetRawText());
        }
        finally { await Call("close-tia-portal", new() { ["confirm"] = true }); }
    }

    private static string? Attribute(JsonElement item, string name) => item.GetProperty("Attributes").EnumerateArray()
        .Single(a => a.GetProperty("Name").GetString() == name).GetProperty("Value").GetString();

    private static void CheckModules(bool mp, string headType, JsonElement verified, JsonElement tree, JsonElement io)
    {
        var items = tree.EnumerateArray().Single(d => d.GetProperty("DeviceName").GetString() == "Remote1").GetProperty("Items");
        JsonElement Module(string name) => items.EnumerateArray().Single(i => i.GetProperty("Name").GetString() == name);
        var head = Module("Remote1Head");
        Assert.AreEqual(mp ? 1 : 0, head.GetProperty("PositionNumber").GetInt32());
        Assert.AreEqual(headType, head.GetProperty("TypeIdentifier").GetString());
        var rows = verified.EnumerateArray().ToDictionary(r =>
            (r.GetProperty("slot").GetInt32(), r.GetProperty("direction").GetString()!));
        Assert.AreEqual(mp ? 6 : 4, rows.Count);
        void Check(int slot, string module, string type, string direction, int start, int bits)
        {
            var row = rows[(slot, direction)];
            Assert.AreEqual("Remote1/" + module, row.GetProperty("module").GetString());
            Assert.AreEqual("MainPLC", row.GetProperty("controller").GetString());
            Assert.AreEqual(1, row.GetProperty("submoduleSlot").GetInt32());
            Assert.AreEqual(start, row.GetProperty("startAddress").GetInt32());
            Assert.AreEqual(bits, row.GetProperty("lengthBits").GetInt32());
            Assert.AreEqual(start + (bits - 1) / 8, row.GetProperty("endAddress").GetInt32());
            Assert.AreEqual("OrderNumber:6ES7 " + type, row.GetProperty("typeIdentifier").GetString());
            Assert.AreEqual(row.GetProperty("typeIdentifier").GetString(), Module(module).GetProperty("TypeIdentifier").GetString());
            Assert.AreEqual(slot, Module(module).GetProperty("PositionNumber").GetInt32());
            var address = io.EnumerateArray().Single(a =>
                a.GetProperty("Target").GetProperty("DeviceName").GetString() == "Remote1" &&
                a.GetProperty("Target").GetProperty("ItemPath")[0].GetString() == module && Attribute(a, "IoType") == direction);
            Assert.AreEqual(start.ToString(), Attribute(address, "StartAddress"));
            Assert.AreEqual(bits.ToString(), Attribute(address, "Length"));
        }

        if (mp)
        {
            Check(2, "Inputs", "521-1BL00-0AB0/V1.0", "Input", 20, 32);
            Check(3, "Outputs", "522-1BL00-0AB0/V1.0", "Output", 20, 32);
            Check(4, "AnalogIn", "531-7KF00-0AB0/V1.0", "Input", 32, 128);
            Check(5, "AnalogOut", "532-5HD00-0AB0/V1.0", "Output", 32, 64);
            Check(6, "Combo", "523-1BL00-0AA0/V1.0", "Input", 64, 16);
            Check(6, "Combo", "523-1BL00-0AA0/V1.0", "Output", 64, 16);
        }
        else
        {
            var server = Module("Server");
            Assert.AreEqual(5, server.GetProperty("PositionNumber").GetInt32());
            Assert.AreEqual("OrderNumber:6ES7 193-6PA00-0AA0/V1.2", server.GetProperty("TypeIdentifier").GetString());
            Check(1, "Inputs", "131-6BF01-0BA0/V0.0", "Input", 20, 8);
            Check(2, "Outputs", "132-6BF01-0BA0/V0.0", "Output", 20, 8);
            Check(3, "AnalogIn", "134-6GF00-0AA1/V1.0", "Input", 32, 128);
            Check(4, "AnalogOut", "135-6HD00-0BA1/V1.1", "Output", 32, 64);
        }
    }
}
