using OpenTiaToolkit.Core.Models;
using OpenTiaToolkit.Core.Services.Hardware.Patching;
using Siemens.Engineering.HW;
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenTiaToolkit.Core.Services.Hardware;

// A layout is a complete, explicitly reviewed module inventory for a NEW device.
// Never infer removal from an absent YAML entry or address an existing station by name.
internal static class GsdLayout
{
    internal static string? Validate(HardwarePatchOperation op)
    {
        var parts = op.TypeIdentifier?.Split('/');
        if (parts == null || parts.Length != 3 || !parts[0].StartsWith("GSD:GSDML-", StringComparison.OrdinalIgnoreCase)
            || !parts[0].EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || parts[1] != "DAP" || !Id(parts[2])
            || !Id(parts[0].Substring(4)) || parts[0].Substring(4).Contains(":"))
            return "Expected GSD:GSDML-<profile>.XML/DAP/<id>.";
        if (op.Target != null || op.TargetRef != null || op.GsdSlots == null || op.GsdSlots.Length == 0)
            return "Supply gsdSlots for a new station without a target.";
        var positions = new HashSet<int>();
        var ranges = new List<(string Direction, int First, int Last, int Slot)>();
        foreach (var row in op.GsdSlots)
        {
            if (row?.Slot is not (>= 1 and <= 65535) || !positions.Add(row.Slot.Value))
                return "Each GSD slot must be unique and between 1 and 65535.";
            if (row.Action is not ("keep" or "remove" or "replace" or "plug") ||
                (row.Action == "plug" ? row.ExpectedModule != null : !Id(row.ExpectedModule)))
                return $"Invalid action or expectedModule at slot {row.Slot}.";
            if (row.Action == "remove")
            {
                if (row.Module != null || row.Submodule != null || row.IoType != null || row.LengthBits != null || row.StartAddress != null)
                    return $"Removal at slot {row.Slot} cannot specify a final module or IO.";
                continue;
            }
            if (!Id(row.Module) || !Id(row.Submodule) || (row.Action == "keep") != (row.ExpectedModule == row.Module)
                || row.IoType is not ("Input" or "Output") || row.LengthBits is not (>= 1 and <= 524288)
                || row.StartAddress is not (>= 0 and <= 65535))
                return $"Invalid module, submodule or IO specification at slot {row.Slot}.";
            var start = row.StartAddress.Value;
            var end = start + (row.LengthBits.Value - 1) / 8;
            if (end > 65535) return $"Out-of-range IO at slot {row.Slot}.";
            ranges.Add((row.IoType, start, end, row.Slot.Value));
        }
        foreach (var direction in ranges.GroupBy(r => r.Direction))
        {
            int last = -1;
            foreach (var range in direction.OrderBy(r => r.First))
            {
                if (range.First <= last) return $"Overlapping {range.Direction} IO at slot {range.Slot}.";
                last = range.Last;
            }
        }
        return ranges.Count == 0 ? "Specify at least one IO module." : null;
    }

    private static bool Id(string? id) => !string.IsNullOrWhiteSpace(id) && id!.Trim() == id
        && !id.Any(c => c == '/' || c == '\\' || char.IsControl(c));

    internal static HardwareOperationResult Create(int index, HardwarePatchOperation op, HardwarePatchExecutionContext context)
    {
        var slots = op.GsdSlots!;
        var dap = op.TypeIdentifier!;
        var prefix = dap.Substring(0, dap.IndexOf('/') + 1);
        var device = context.Engineering.RequireProject().Devices.CreateWithItem(dap, op.ItemName!, op.DeviceName!);
        if (device.Name != op.DeviceName) throw new InvalidOperationException("GSD station name changed.");
        DeviceItem[] Items() => Descendants(device.DeviceItems).Distinct().ToArray();
        DeviceItem Rack() => Items().Single(i => i.TypeIdentifier.StartsWith(prefix + "R/", StringComparison.Ordinal));
        var modules = Inventory(false);
        foreach (var slot in slots.Where(s => s.Action is "remove" or "replace"))
            modules[slot.Slot!.Value].Delete();
        foreach (var slot in slots.Where(s => s.Action is "plug" or "replace"))
        {
            var rack = Rack();
            var id = prefix + "M/" + slot.Module;
            var name = "Module_" + slot.Slot;
            if (!rack.CanPlugNew(id, name, slot.Slot!.Value))
                throw new InvalidOperationException($"Cannot plug requested GSD module at slot {slot.Slot}.");
            rack.PlugNew(id, name, slot.Slot.Value);
        }
        var final = slots.Where(s => s.Action != "remove").ToArray();
        modules = Inventory(true);
        foreach (var slot in final) AddressOf(slot).StartAddress = slot.StartAddress!.Value;
        modules = Inventory(true);
        foreach (var slot in final)
            if (AddressOf(slot).StartAddress != slot.StartAddress)
                throw new InvalidOperationException($"GSD address readback failed at slot {slot.Slot}.");
        var target = new HardwareObjectRef { DeviceName = device.Name, ExpectedTypeIdentifier = device.TypeIdentifier };
        return context.Success(index, op, target, "Verified GSD module layout and IO only.", context.Topology.ToDeviceTree(device));

        Dictionary<int, DeviceItem> Inventory(bool after)
        {
            var items = Items();
            var heads = items.Where(i => i.TypeIdentifier == dap).ToArray();
            if (heads.Length != 1 || heads[0].Name != op.ItemName || heads[0].PositionNumber != 0)
                throw new InvalidOperationException("Unexpected GSD access point.");
            var found = items.Where(i => i.TypeIdentifier.IndexOf("/M/", StringComparison.Ordinal) >= 0)
                .ToDictionary(i => i.PositionNumber);
            var expected = slots.Where(s => after ? s.Module != null : s.ExpectedModule != null).ToArray();
            if (found.Count != expected.Length) throw new InvalidOperationException("Unexpected GSD module count.");
            if (after && items.SelectMany(i => i.Addresses).Count(a => a.IoType.ToString() is "Input" or "Output") != expected.Length)
                throw new InvalidOperationException("GSD layout must have exactly one process IO address per requested module.");
            foreach (var row in expected)
                if (!found.TryGetValue(row.Slot!.Value, out var item) ||
                    item.TypeIdentifier != prefix + "M/" + (after ? row.Module : row.ExpectedModule))
                    throw new InvalidOperationException($"GSD module mismatch at slot {row.Slot}.");
            return found;
        }

        Address AddressOf(GsdLayoutSlot row)
        {
            var children = modules[row.Slot!.Value].DeviceItems;
            if (children.Count != 1 || children.Single().Addresses.Count != 1)
                throw new InvalidOperationException($"Expected one submodule with one address at GSD slot {row.Slot}.");
            var child = children.Single();
            var address = child.Addresses.Single();
            if (child.TypeIdentifier != prefix + "SM/" + row.Submodule || child.PositionNumber != 0
                || address.IoType.ToString() != row.IoType || address.Length != row.LengthBits)
                throw new InvalidOperationException($"GSD submodule or IO mismatch at slot {row.Slot}.");
            return address;
        }
    }

    private static IEnumerable<DeviceItem> Descendants(IEnumerable<DeviceItem> items) =>
        items.SelectMany(item => new[] { item }.Concat(Descendants(item.DeviceItems)));
}
