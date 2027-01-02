using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;

// Read-only qualification helper. Never use these projections as a write approval.
internal static class ScopedInventoryProbe
{
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    public static int Main(string[] args)
    {
        RegisterApi();
        try { Run(new FileInfo(args[0])); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    internal static void RegisterApi()
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs request)
        {
            var name = new AssemblyName(request.Name).Name;
            if (!name.StartsWith("Siemens.Engineering.", StringComparison.Ordinal) ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                @"Siemens\Automation\Portal V21.1\PublicAPI\V21.1\net48", name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
    }

    private static void Run(FileInfo file)
    {
        if (!file.Exists || file.Extension != ".ap21_1") throw new InvalidDataException("Expected disposable V21.1 project.");
        using (var portal = new TiaPortal(TiaPortalMode.WithoutUserInterface))
        {
            for (int pass = 0; pass < 2; pass++)
            {
                var project = portal.Projects.Open(file);
                try
                {
                    if (!String.Equals(project.Path.FullName, file.FullName, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Project path mismatch.");
                    using (portal.ExclusiveAccess("Read scoped hardware inventory"))
                    {
                        var rows = Capture(project);
                        Console.WriteLine("[" + string.Join(",", rows) + "]");
                    }
                }
                finally { project.Close(); }
            }
        }
    }

    internal static List<string> Capture(Project project)
    {
        var rows = new List<string>();
        Add(rows, new[] { "root" }, project.Devices);
        Add(rows, new[] { "ungrouped" }, project.UngroupedDevicesGroup.Devices);
        foreach (var group in project.DeviceGroups) Group(rows, new[] { "groups" }, group);
        foreach (var subnet in project.Subnets) rows.Add(Json.Serialize(new object[] { "subnet", subnet.Name }));
        rows.Sort(StringComparer.Ordinal);
        return rows;
    }

    private static void Group(List<string> rows, string[] parent, DeviceUserGroup group)
    {
        var path = parent.Concat(new[] { group.Name }).ToArray();
        Add(rows, path, group.Devices);
        foreach (var child in group.Groups) Group(rows, path, child);
    }

    private static void Add(List<string> rows, string[] path, IEnumerable<Device> devices)
    {
        foreach (var device in devices)
        {
            var id = path.Concat(new[] { device.Name }).ToArray();
            rows.Add(Json.Serialize(new object[] { "device", id, device.TypeIdentifier }));
            Items(rows, id, device.DeviceItems);
            foreach (var item in device.DeviceItems)
            {
                if (item.PositionNumber != 1) continue;
                if (item.TypeIdentifier == "OrderNumber:6ES7 511-1AK02-0AB0/V2.9")
                {
                    var access = item.GetService<PlcAccessLevelProvider>();
                    var secret = item.GetService<PlcMasterSecretConfigurator>();
                    rows.Add(Json.Serialize(new object[] { "protection", id, Physical(item),
                        access == null ? null : access.PlcProtectionAccessLevel.ToString(),
                        secret == null ? null : secret.MasterSecretConfiguration.ToString() }));
                }
                if (item.TypeIdentifier == "OrderNumber:6ES7 155-5AA01-0AB0/V4.1")
                {
                    const string article = "OrderNumber:6ES7 521-1BL00-0AB0/V1.0";
                    var rack = item.Container as DeviceItem;
                    rows.Add(Json.Serialize(new object[] { "candidate", id, Physical(item), article,
                        "ExtraInputs", 7, rack != null && rack.CanPlugNew(article, "ExtraInputs", 7) }));
                }
            }
        }
    }

    private static object Attribute(IEngineeringObject obj, string name)
    {
        return obj.GetAttributeInfos().Any(a => a.Name == name) ? obj.GetAttribute(name) : null;
    }

    // DeviceItems describes logical ownership. Repeated GSD submodules can have the
    // same logical owner, name and position but different physical containers.
    private static object[] Physical(DeviceItem item)
    {
        var path = new List<object>();
        HardwareObject cursor = item;
        while (cursor is DeviceItem)
        {
            if (path.Count >= 64) throw new InvalidDataException("Invalid hardware container chain.");
            var part = (DeviceItem)cursor;
            path.Add(new object[] { part.PositionNumber, part.Name, part.TypeIdentifier });
            cursor = part.Container;
        }
        path.Add(cursor == null ? null : cursor.Name);
        path.Reverse();
        return path.ToArray();
    }

    private static void Items(List<string> rows, string[] parent, IEnumerable<DeviceItem> items)
    {
        foreach (var item in items)
        {
            var logical = parent.Concat(new[] { item.Name }).ToArray();
            var path = new object[] { logical, Physical(item) };
            rows.Add(Json.Serialize(new object[] { "item", path, item.PositionNumber, item.TypeIdentifier,
                item.HwIdentifiers.Select(h => h.Identifier).OrderBy(n => n).ToArray() }));
            foreach (var address in item.Addresses)
                rows.Add(Json.Serialize(new object[] { "io", path, address.IoType.ToString(), address.StartAddress,
                    address.Length, address.AddressControllers.Select(c => Json.Serialize(Physical(c.OwnedBy))).OrderBy(s => s, StringComparer.Ordinal).ToArray() }));
            var network = item.GetService<NetworkInterface>();
            if (network != null)
            {
                foreach (var node in network.Nodes)
                    rows.Add(Json.Serialize(new object[] { "node", path, node.Name,
                        node.ConnectedSubnet == null ? null : node.ConnectedSubnet.Name,
                        Attribute(node, "Address"), Attribute(node, "SubnetMask") }));
                foreach (var controller in network.IoControllers)
                    rows.Add(Json.Serialize(new object[] { "controller", path,
                        controller.IoSystem == null ? null : new object[] { controller.IoSystem.Name, controller.IoSystem.Number } }));
                foreach (var connector in network.IoConnectors)
                    rows.Add(Json.Serialize(new object[] { "member", path,
                        connector.ConnectedToIoSystem == null ? null : new object[] { connector.ConnectedToIoSystem.Name, connector.ConnectedToIoSystem.Number },
                        Attribute(connector, "PnDeviceNumber") }));
            }
            Items(rows, logical, item.DeviceItems);
        }
    }
}
