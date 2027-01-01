using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using YamlDotNet.RepresentationModel;
using static OpenTiaToolkit.Core.Services.HardwareDeclarationDocument;

namespace OpenTiaToolkit.Core.Services;

internal static class HardwareDeclarationAddition
{
    private static readonly string[] Sections = { "Devices", "SimaticSubnets", "IoSystems" };

    private static IEnumerable<string> Names(HardwareDeclarationDocument doc, string section) =>
        Rows(doc.Root, section).Select(row => Required(row, "Name"));

    internal static bool Covers(HardwareDeclarationDocument doc, IEnumerable<string> devices, IEnumerable<string> subnets)
    {
        bool Same(IEnumerable<string> a, IEnumerable<string> b) =>
            a.OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(b.OrderBy(n => n, StringComparer.Ordinal));
        return Same(doc.DeviceNames, devices) && Same(Names(doc, "SimaticSubnets").Select(id =>
            doc.Names.TryGetValue(id, out var name) ? name : id), subnets);
    }

    internal static string Type(YamlMappingNode module)
    {
        var type = (YamlMappingNode)module.Children["TypeIdentifier"];
        return "OrderNumber:" + Field(type, "OrderNumber") + "/" + Field(type, "Version");
    }

    // Default address lengths in bits measured on the V21.1 MP fixture. Check again on live readback.
    private static readonly Dictionary<string, (int Input, int Output)> ModuleBits = new(StringComparer.Ordinal)
    {
        ["OrderNumber:6ES7 521-1BL00-0AB0/V1.0"] = (32, 0),
        ["OrderNumber:6ES7 522-1BL00-0AB0/V1.0"] = (0, 32),
        ["OrderNumber:6ES7 531-7KF00-0AB0/V1.0"] = (128, 0),
        ["OrderNumber:6ES7 532-5HD00-0AB0/V1.0"] = (0, 64),
        ["OrderNumber:6ES7 523-1BL00-0AA0/V1.0"] = (16, 16)
    };

    internal static int LengthBits(string identifier, string direction) =>
        ModuleBits.TryGetValue(identifier, out var bits) ? direction == "Input" ? bits.Input : bits.Output : 0;

    private static string? CheckIo(HardwareDeclarationDocument source, HardwareDeclarationExtension? extension)
    {
        var ranges = extension?.Ranges.ToList() ?? new List<HardwareIoRange>();
        foreach (var station in Rows(source.Root, "Devices"))
        {
            var modules = Rows(station, "Modules").ToArray();
            if (Required(modules[0], "Slot") != "1")
                return "The CPU and ET 200MP head must occupy slot 1.";
            foreach (var module in modules)
            {
                if (module.Children.ContainsKey("IoConfiguration"))
                    return "Additive IO addresses must be declared on the module's first submodule.";
                var type = Type(module);
                if (ModuleBits.ContainsKey(type) &&
                    (!int.TryParse(Required(module, "Slot"), NumberStyles.None, CultureInfo.InvariantCulture, out var slot) || slot < 2))
                    return "ET 200MP IO modules require slots starting at 2.";
                if (extension?.Member != null && ModuleBits.ContainsKey(type) && Rows(module, "Submodules").Count() != 1)
                    return "Each appended IO module requires exactly one submodule in slot 1.";
                if (extension != null && ModuleBits.ContainsKey(type) &&
                    !Rows(module, "Submodules").Any(s => s.Children.ContainsKey("IoConfiguration")))
                    return "Explicit IO addresses are required when extending an existing IO system.";
                foreach (var sub in Rows(module, "Submodules"))
                {
                    if (!sub.Children.TryGetValue("IoConfiguration", out var config)) continue;
                    if (Required(sub, "Slot") != "1")
                        return "Additive IO addresses must be declared on submodule slot 1.";
                    foreach (var direction in new[] { "Input", "Output" })
                    {
                        var value = Field((YamlMappingNode)config, direction + "Address");
                        var bits = LengthBits(type, direction);
                        if (extension != null && value == null && bits != 0)
                            return "Supply all IO directions on the new module.";
                        if (value == null) continue;
                        if (bits == 0 || !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var start))
                            return "Unsupported IO direction or address for the selected module.";
                        if (extension?.Member != null && value != start.ToString(CultureInfo.InvariantCulture))
                            return "Use canonical decimal IO addresses without leading zeros.";
                        var key = Required(station, "Name") + "/" + Required(module, "Name");
                        // The additive profile has exactly one new IO controller across all new stations.
                        ranges.Add(new HardwareIoRange(extension?.Station ?? "the new controller", direction, key, start, bits));
                    }
                }
            }
        }
        try { HardwareIoRange.CheckOverlaps(ranges); }
        catch (InvalidDataException ex) { return ex.Message; }
        return null;
    }

    private static bool Supported(HardwareDeclarationDocument source)
    {
        var subnets = Rows(source.Root, "SimaticSubnets").ToArray();
        var systems = Rows(source.Root, "IoSystems").ToArray();
        if (source.Names.Count != 0 || subnets.Length != 1 || systems.Length != 1 ||
            subnets[0].Children.ContainsKey("S7SubnetId") || Field(subnets[0], "Type") != "Ethernet" ||
            Field(systems[0], "Type") != "Ethernet") return false;
        var controllers = new HashSet<string>();
        var members = new HashSet<string>();
        foreach (var station in Rows(source.Root, "Devices"))
        {
            var modules = Rows(station, "Modules").ToArray();
            var head = modules[0];
            if (Type(head) is not ("OrderNumber:6ES7 511-1AK02-0AB0/V2.9" or "OrderNumber:6ES7 155-5AA01-0AB0/V4.1"))
                return false;
            if (modules.Length > 1 && Type(head) != "OrderNumber:6ES7 155-5AA01-0AB0/V4.1") return false;
            if (modules.Skip(1).Any(m => !ModuleBits.ContainsKey(Type(m)))) return false;
            var ports = Rows(head, "Interfaces").ToArray();
            if (ports.Length != 1 || modules.Skip(1).Any(m => Rows(m, "Interfaces").Any())) return false;
            foreach (var port in ports)
            {
                var reference = Required(station, "Name") + "/" + Required(head, "Name") + "/" + Required(port, "Name");
                if (Type(head) == "OrderNumber:6ES7 511-1AK02-0AB0/V2.9") controllers.Add(reference);
                else members.Add(reference);
                var addresses = Rows(port, "Addresses").ToArray();
                if (Field(port, "Label") != "X1" || addresses.Length != 1 ||
                    !Required(addresses[0], "Address").EndsWith("/24", StringComparison.Ordinal)) return false;
            }
        }
        IEnumerable<string> Links(YamlMappingNode row, string key) => Rows(row, key).Select(link => Required(link, "Ref"));
        return controllers.Count == 1 && members.Count > 0 &&
            controllers.SetEquals(Links(systems[0], "ControllerInterfaces")) &&
            members.SetEquals(Links(systems[0], "DeviceInterfaces")) &&
            controllers.Union(members).OrderBy(s => s, StringComparer.Ordinal)
                .SequenceEqual(Links(subnets[0], "Interfaces").OrderBy(s => s, StringComparer.Ordinal));
    }

    internal static IEnumerable<string> Check(HardwareDeclarationDocument baseline, string[] devices, string[] subnets,
        HardwareDeclarationDocument source, HardwareDeclarationExtension? extension = null)
    {
        if (!Supported(source))
            yield return "Use the CPU 1511-1 PN and ET 200MP layout with one Ethernet subnet, X1 /24 addresses, no fixed S7SubnetId and no lock mappings.";
        else if (extension?.Validate(baseline, source) is string mismatch)
            yield return mismatch;
        else if (CheckIo(source, extension) is string issue)
            yield return issue;
        if (baseline.Safety.BlocksImport || !Covers(baseline, devices, subnets))
            yield return "The current declaration cannot verify the entire existing hardware inventory.";
        IEnumerable<string> Identities(HardwareDeclarationDocument doc) =>
            Sections.SelectMany(section => Names(doc, section)).SelectMany(id =>
                doc.Names.TryGetValue(id, out var name) ? new[] { id, name } : new[] { id });
        var newNames = extension == null ? Identities(source) : source.DeviceIds.Where(id => id != extension.Station && id != extension.Remote);
        if (Identities(baseline).Intersect(newNames, StringComparer.OrdinalIgnoreCase).Any())
            yield return "Existing device, subnet or IO system name conflicts with the addition.";
        var newStations = new HashSet<string>(source.DeviceIds.Where(id => id != extension?.Station), StringComparer.Ordinal);
        var appended = extension?.Remote is string remote && source.Objects.TryGetValue(remote, out var station)
            ? Rows(station, "Modules").Skip(1).Select(m => Required(m, "Name")).ToArray() : null;
        var ids = source.Objects.Keys.Where(key => extension?.IsNewInterface(key) != true).Select(key => key.Split('/'))
            .Where(parts => appended != null ? parts.Length > 1 && parts[0] == extension?.Remote && appended.Contains(parts[1]) :
                extension == null || newStations.Contains(parts[0])).Select(parts => parts.Last()).ToArray();
        if (ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() != ids.Length ||
            ids.Intersect(baseline.Objects.Keys.Select(key => key.Split('/').Last()).Concat(baseline.Names.Values), StringComparer.OrdinalIgnoreCase).Any())
            yield return "Declaration identifiers must be unique across the existing and new hardware.";
        IEnumerable<string> Addresses(HardwareDeclarationDocument doc, string? skip = null) =>
            Rows(doc.Root, "Devices").Where(device => Required(device, "Name") != skip).SelectMany(device => Rows(device, "Modules"))
                .SelectMany(module => Rows(module, "Interfaces")).SelectMany(port => Rows(port, "Addresses"))
                .Select(row => Required(row, "Address").Split('/')[0]);
        var addresses = Addresses(source).ToArray();
        if (addresses.Any(ip => !IsHost(ip)) || addresses.Select(ip => ip.Substring(0, ip.LastIndexOf('.'))).Distinct().Count() != 1)
            yield return "Use canonical IPv4 host addresses on the same /24 network.";
        if (addresses.Distinct().Count() != addresses.Length)
            yield return "The addition contains duplicate IP addresses.";
        if (extension?.Member == null && Addresses(baseline).Intersect(Addresses(source, extension?.Station), StringComparer.OrdinalIgnoreCase).Any())
            yield return "An IP address is already used by the target.";
    }

    private static bool IsHost(string ip)
    {
        var parts = ip.Split('.');
        return parts.Length == 4 && parts.All(part => byte.TryParse(part, NumberStyles.None,
            CultureInfo.InvariantCulture, out var value) && value.ToString(CultureInfo.InvariantCulture) == part) &&
            parts[3] is not ("0" or "255") && parts[0] is not ("0" or "127") && int.Parse(parts[0]) < 224;
    }

    // Partition a fresh native export by stable YAML identifiers. Existing rows must match exactly.
    internal static YamlMappingNode Extract(HardwareDeclarationDocument baseline, HardwareDeclarationDocument actual,
        HardwareDeclarationExtension? extension = null)
    {
        if (actual.Root.Children.Keys.Any(key => !Sections.Contains(key.ToString())) ||
            baseline.Names.Any(pair => !actual.Names.TryGetValue(pair.Key, out var name) || name != pair.Value))
            throw new InvalidDataException("Existing name mappings or declaration sections changed.");
        var added = new YamlMappingNode();
        foreach (var section in Sections)
        {
            var remaining = Rows(baseline.Root, section).ToDictionary(row => Required(row, "Name"));
            var rows = new YamlSequenceNode();
            foreach (var row in Rows(actual.Root, section))
            {
                var id = Required(row, "Name");
                if (!remaining.TryGetValue(id, out var before)) rows.Add(row);
                else
                {
                    if (extension != null && extension.Project(section, id, before, row) is YamlMappingNode projected)
                    {
                        // A retained station can precede its PLC in the target export.
                        // The append declaration always describes the PLC first.
                        if (extension.Member != null && section == "Devices" && id == extension.Station)
                            rows.Children.Insert(0, projected);
                        else rows.Add(projected);
                    }
                    else if (!before.Equals(row)) throw new InvalidDataException("Existing hardware changed during addition.");
                    remaining.Remove(id);
                }
            }
            if (remaining.Count != 0) throw new InvalidDataException("Existing hardware is missing after addition.");
            if (rows.Children.Count > 0) added.Add(section, rows);
        }
        return added;
    }
}
