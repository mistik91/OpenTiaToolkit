using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YamlDotNet.RepresentationModel;
using static OpenTiaToolkit.Core.Services.HardwareDeclarationDocument;

namespace OpenTiaToolkit.Core.Services;

// A source declaration describes one existing controller and new IO members or modules appended to one existing member.
internal sealed class HardwareDeclarationExtension(string reference, HardwareIoRange[] ranges, string? memberReference = null)
{
    internal string? Member { get; } = memberReference;
    internal string? Remote { get; } = memberReference?.Split('/')[0];
    internal string? RemoteName { get; private set; }
    internal string Reference { get; } = reference;
    internal string Station { get; } = reference.Split('/')[0];
    internal HardwareIoRange[] Ranges { get; } = ranges;
    internal string ExistingIoHash { get; } = HardwareIoRange.SnapshotHash(ranges);
    internal string ModuleKey { get; private set; } = "";
    internal string ModuleName { get; private set; } = "";
    internal string InterfaceName { get; private set; } = "";
    internal string ModuleType { get; private set; } = "";
    internal string Subnet { get; private set; } = "";
    internal string SystemName { get; private set; } = "";
    private string? _firstSubnetLink;
    private readonly HashSet<string> _members = new(StringComparer.Ordinal);

    // The exported interface leaf can repeat under another station. All bindings use the full Ref.
    internal bool IsNewInterface(string path) => _members.Contains(path);

    internal string? Validate(HardwareDeclarationDocument baseline, HardwareDeclarationDocument source)
    {
        var subnet = Rows(source.Root, "SimaticSubnets").Single();
        var system = Rows(source.Root, "IoSystems").Single();
        _members.Clear();
        foreach (var member in Rows(system, "DeviceInterfaces")) _members.Add(Required(member, "Ref"));
        Subnet = Required(subnet, "Name");
        SystemName = Required(system, "Name");
        if (Required(Rows(system, "ControllerInterfaces").Single(), "Ref") != Reference ||
            source.DeviceIds.First() != Station || !baseline.Objects.ContainsKey(Reference))
            return "The first station and controller interface must match existing-controller exactly.";
        // Exported identifiers can differ from both CPU and interface names in TIA.
        ModuleKey = Reference.Substring(0, Reference.LastIndexOf('/'));
        ModuleName = baseline.Names.TryGetValue(ModuleKey, out var cpuName) ? cpuName : ModuleKey.Split('/').Last();
        InterfaceName = baseline.Names.TryGetValue(Reference, out var port) ? port : Reference.Split('/').Last();
        ModuleType = HardwareDeclarationAddition.Type(source.Objects[ModuleKey]);
        var networks = Rows(baseline.Root, "SimaticSubnets").Where(n => Required(n, "Name") == Subnet).ToArray();
        var systems = Rows(baseline.Root, "IoSystems").ToArray();
        if (networks.Length != 1 || systems.Length != 1 || Required(systems[0], "Name") != SystemName ||
            !Rows(networks[0], "Interfaces").Any(row => Required(row, "Ref") == Reference) ||
            new[] { Station, Subnet, SystemName }.Any(id => baseline.Names.TryGetValue(id, out var name) && name != id))
            return "Require a matching subnet and one existing IO system with unchanged project names.";
        try
        {
            HardwareDeclarationInput.CompareNode(source.Objects[Station], baseline.Objects[Station], "Controller");
            HardwareDeclarationInput.CompareNode(Without(subnet, "Interfaces"), networks[0], "Subnet");
            HardwareDeclarationInput.CompareNode(Without(system, "DeviceInterfaces"), systems[0], "IO system");
            var controller = Rows(subnet, "Interfaces").Single(row => Required(row, "Ref") == Reference);
            HardwareDeclarationInput.CompareNode(controller,
                Rows(networks[0], "Interfaces").Single(row => Required(row, "Ref") == Reference), "Controller link");
        }
        catch (InvalidDataException) { return "Existing controller, subnet or IO system fields differ from the declaration."; }
        if (Member != null)
        {
            if (source.DeviceIds.Length != 2 || source.DeviceIds[1] != Remote || !_members.SetEquals(new[] { Member }) ||
                !baseline.Objects.ContainsKey(Member))
                return "Require exactly the selected existing-station interface on one existing ET 200MP station.";
            _firstSubnetLink = Required(Rows(subnet, "Interfaces").First(), "Ref");
            RemoteName = baseline.ProjectName(Remote!);
            var old = baseline.Objects[Remote!];
            var requested = source.Objects[Remote!];
            var modules = Rows(requested, "Modules").ToArray();
            var installed = Rows(old, "Modules").ToArray();
            if (installed.Length == 0 || modules.Length < 2 || installed.Any(m => !int.TryParse(Field(m, "Slot"), out _)))
                return "Require a known rack layout and at least one new module.";
            var last = installed.Max(m => int.Parse(Required(m, "Slot")));
            foreach (var module in modules.Skip(1))
                if (Required(module, "Slot") != (++last).ToString() || last > 31)
                    return "Append modules in consecutive free slots after the last installed module, through slot 31.";
            try
            {
                HardwareDeclarationInput.CompareNode(Without(requested, "Modules"), old, "Station");
                HardwareDeclarationInput.CompareNode(modules[0], installed[0], "Head");
                foreach (var pair in new[] { (subnet, networks[0], "Interfaces"), (system, systems[0], "DeviceInterfaces") })
                {
                    var existing = Rows(pair.Item2, pair.Item3).Where(r => Required(r, "Ref") == Member).ToArray();
                    var link = Rows(pair.Item1, pair.Item3).Single(r => Required(r, "Ref") == Member);
                    if (existing.Length != 1 || pair.Item3 == "DeviceInterfaces" && PnDeviceNumber(link) == null)
                        return "Require matching existing station membership and explicit device number.";
                    HardwareDeclarationInput.CompareNode(link, existing[0], "Station link");
                }
            }
            catch (InvalidDataException) { return "Existing station, head or network settings differ."; }
        }
        var numbers = new HashSet<int>();
        foreach (var member in Rows(systems[0], "DeviceInterfaces").Concat(Rows(system, "DeviceInterfaces").Where(_ => Member == null)))
            if (PnDeviceNumber(member) is not int number || number == 0 || !numbers.Add(number))
                return "Require explicit, unique PROFINET device numbers across existing and new stations.";
        return null;
    }

    private static YamlMappingNode Without(YamlMappingNode row, string field)
    {
        var copy = new YamlMappingNode();
        foreach (var pair in row.Children)
            if (pair.Key.ToString() != field) copy.Add(pair.Key, pair.Value);
        return copy;
    }

    // Only the requested new links may differ. Return a view for normal requested-field verification.
    internal YamlMappingNode? Project(string section, string id, YamlMappingNode before, YamlMappingNode actual)
    {
        if (section == "Devices" && id == Station)
        {
            if (!before.Equals(actual)) throw new InvalidDataException("Existing PLC configuration changed.");
            return actual;
        }
        if (section == "Devices" && id == Remote)
        {
            var installed = Rows(before, "Modules").ToArray();
            var modules = Rows(actual, "Modules").ToArray();
            if (!Without(before, "Modules").Equals(Without(actual, "Modules")) ||
                !installed.SequenceEqual(modules.Take(installed.Length)))
                throw new InvalidDataException("Existing station or installed modules changed.");
            var station = Without(actual, "Modules");
            station.Add("Modules", new YamlSequenceNode(modules.Take(1).Concat(modules.Skip(installed.Length))));
            return station;
        }
        var field = section == "SimaticSubnets" && id == Subnet ? "Interfaces" :
            section == "IoSystems" && id == SystemName ? "DeviceInterfaces" : null;
        if (field == null) return null;
        var retained = Without(actual, field);
        var projected = Without(actual, field);
        var oldLinks = new YamlSequenceNode();
        var selected = new YamlSequenceNode();
        foreach (var link in Rows(actual, field))
        {
            var key = Required(link, "Ref");
            if (Member != null || !_members.Contains(key)) oldLinks.Add(link);
            // Keep the original order in retained for exact comparison. Match the two
            // requested links by Ref even if the user's YAML lists the station first.
            if (field == "Interfaces" && key == _firstSubnetLink) selected.Children.Insert(0, link);
            else if (_members.Contains(key) || key == Reference) selected.Add(link);
        }
        if (oldLinks.Children.Count != 0 || before.Children.ContainsKey(field)) retained.Add(field, oldLinks);
        if (!before.Equals(retained))
        {
            var unexpected = Rows(retained, field).Select(row => Required(row, "Ref"))
                .Except(Rows(before, field).Select(row => Required(row, "Ref"))).FirstOrDefault();
            if (unexpected != null)
                throw new InvalidDataException($"Unexpected exported {field} reference '{unexpected}'.");
            HardwareDeclarationInput.CompareNode(before, retained, section);
            throw new InvalidDataException($"Existing {section} configuration changed.");
        }
        projected.Add(field, selected);
        return projected;
    }
}
