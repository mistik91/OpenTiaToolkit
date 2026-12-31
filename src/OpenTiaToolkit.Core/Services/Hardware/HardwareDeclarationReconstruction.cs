#if OPENTIA_NATIVE_V211
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using YamlDotNet.RepresentationModel;
using static OpenTiaToolkit.Core.Services.HardwareDeclarationDocument;

namespace OpenTiaToolkit.Core.Services;

internal sealed partial class HardwareDeclarationImport
{
    private static HardwareIoRange[] ExistingRanges(Project project, HardwareDeclarationDocument baseline,
        string controller, CancellationToken token)
    {
        var owned = new HashSet<string>(Rows(baseline.Root, "IoSystems").SelectMany(s => Rows(s, "DeviceInterfaces"))
            .Select(link => baseline.ProjectName(Required(link, "Ref").Split('/')[0])), StringComparer.Ordinal) { controller };
        var ranges = new List<HardwareIoRange>();
        foreach (var device in HardwareDeclarationExport.AllDevices(project).Where(d => owned.Contains(d.Name)))
        {
            foreach (var item in HardwareDeclarationExport.Tree(device.DeviceItems).Distinct())
            {
                token.ThrowIfCancellationRequested();
                foreach (var address in item.Addresses)
                {
                    var direction = address.IoType.ToString();
                    if ((direction is "Input" or "Output") && address.Length > 0)
                        ranges.Add(new HardwareIoRange(controller, direction, device.Name + "/" + item.Name,
                            address.StartAddress, address.Length));
                }
            }
        }
        return ranges.ToArray();
    }

    private static IoSystem ExistingSystem(Project project, HardwareDeclarationExtension extension)
    {
        var device = HardwareDeclarationExport.AllDevices(project).Single(d => d.Name == extension.Station);
        var cpu = HardwareDeclarationExport.Tree(device.DeviceItems).Distinct().SingleOrDefault(i =>
            i.Name == extension.ModuleName && i.TypeIdentifier == extension.ModuleType && i.PositionNumber == 1)
            ?? throw new InvalidDataException("Existing CPU does not match the exported module binding.");
        var network = HardwareDeclarationExport.Tree(cpu.DeviceItems).Distinct()
            .Where(item => item.Name == extension.InterfaceName)
            .Select(i => i.GetService<NetworkInterface>()).OfType<NetworkInterface>().SingleOrDefault()
            ?? throw new InvalidDataException("Existing controller interface does not match the exported binding.");
        var system = network.IoControllers.Single().IoSystem;
        if (system == null || system.Name != extension.SystemName || system.Subnet?.Name != extension.Subnet ||
            network.Nodes.Single().ConnectedSubnet?.Name != extension.Subnet)
            throw new InvalidDataException("Existing IO controller binding differs from the preview.");
        return system;
    }

    // Siemens ImportFromDocuments only accepts an empty project. Only plug new modules on a retained station. Leave its network untouched.
    private static void AddHardware(Project project, HardwareDeclarationDocument source,
        HardwareDeclarationExtension? extension, CancellationToken token)
    {
        var existing = extension == null ? null : ExistingSystem(project, extension);
        var ports = new Dictionary<string, NetworkInterface>(StringComparer.Ordinal);
        var modules = new List<(DeviceItem Item, YamlMappingNode Row)>();
        foreach (var station in Rows(source.Root, "Devices"))
        {
            token.ThrowIfCancellationRequested();
            var id = Required(station, "Name");
            if (id == extension?.Station) continue;
            var rows = Rows(station, "Modules").ToArray();
            var head = rows[0];
            var device = id == extension?.Remote
                ? HardwareDeclarationExport.AllDevices(project).Single(d => d.Name == extension.RemoteName)
                : project.Devices.CreateWithItem(HardwareDeclarationAddition.Type(head), Required(head, "Name"), id);
            var items = HardwareDeclarationExport.Tree(device.DeviceItems).Distinct().ToArray();
            var primary = items.Single(i => i.TypeIdentifier == HardwareDeclarationAddition.Type(head));
            if (primary.PositionNumber.ToString() != Required(head, "Slot"))
                throw new InvalidDataException("New head module slot differs from the declaration.");
            foreach (var port in Rows(head, "Interfaces"))
            {
                var network = items.Select(i => i.GetService<NetworkInterface>()).OfType<NetworkInterface>()
                    .Single(n => n.Nodes.Count == 1 && (n.IoControllers.Count > 0 || n.IoConnectors.Count > 0));
                ports.Add(id + "/" + Required(head, "Name") + "/" + Required(port, "Name"), network);
            }
            if (rows.Length == 1) continue;
            var rack = device.DeviceItems.Single(i => i.PositionNumber == 0 &&
                i.TypeIdentifier == "OrderNumber:6ES7 590-1***0-0AA0");
            foreach (var row in rows.Skip(1))
            {
                token.ThrowIfCancellationRequested();
                var item = rack.PlugNew(HardwareDeclarationAddition.Type(row), Required(row, "Name"), int.Parse(Required(row, "Slot")));
                modules.Add((item, row));
            }
        }
        if (extension?.Member == null)
        {
            foreach (var row in Rows(source.Root, "SimaticSubnets"))
            {
                token.ThrowIfCancellationRequested();
                var subnet = existing == null ? project.Subnets.Create("System:Subnet.Ethernet", Required(row, "Name")) :
                    existing.Subnet ?? throw new InvalidDataException("Existing IO system lost its subnet.");
                foreach (var link in Rows(row, "Interfaces"))
                {
                    var reference = Required(link, "Ref");
                    if (reference == extension?.Reference) continue;
                    var node = ports[reference].Nodes.Single();
                    node.ConnectToSubnet(subnet);
                    var address = Rows(source.Objects[reference], "Addresses").Single();
                    node.SetAttribute("Address", Required(address, "Address").Split('/')[0]);
                }
            }
            foreach (var row in Rows(source.Root, "IoSystems"))
            {
                token.ThrowIfCancellationRequested();
                var system = existing ?? ports[Required(Rows(row, "ControllerInterfaces").Single(), "Ref")]
                    .IoControllers.Single().CreateIoSystem(Required(row, "Name"));
                foreach (var member in Rows(row, "DeviceInterfaces"))
                {
                    var connector = ports[Required(member, "Ref")].IoConnectors[0];
                    token.ThrowIfCancellationRequested();
                    connector.ConnectToIoSystem(system);
                    if (PnDeviceNumber(member) is int number) connector.SetAttribute("PnDeviceNumber", number);
                }
            }
        }
        // Release higher automatically assigned slots first before moving lower modules into their ranges.
        foreach (var (item, row) in modules.OrderByDescending(m => m.Item.PositionNumber))
        {
            token.ThrowIfCancellationRequested();
            foreach (var sub in Rows(row, "Submodules"))
            {
                if (!sub.Children.TryGetValue("IoConfiguration", out var config)) continue;
                var child = item.DeviceItems.Single(i => i.PositionNumber.ToString() == Required(sub, "Slot"));
                foreach (var direction in new[] { "Input", "Output" })
                    if (Field((YamlMappingNode)config, direction + "Address") is string start)
                    {
                        var address = child.Addresses.Single(a => a.IoType.ToString() == direction);
                        var requested = int.Parse(start);
                        if (address.StartAddress != requested) address.StartAddress = requested;
                    }
            }
        }
    }
}
#endif
