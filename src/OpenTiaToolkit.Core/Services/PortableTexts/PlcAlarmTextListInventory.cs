using OpenTiaToolkit.Core.Models;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Alarm.TextLists;
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenTiaToolkit.Core.Services;

internal static class PlcAlarmTextListInventory
{
    internal static IReadOnlyList<PlcSurfaceItem> ListSurfaces(object? software)
    {
        if (software is not PlcSoftware plc) return Array.Empty<PlcSurfaceItem>();
        const string root = "PLC Alarms & Text Lists";
        return Surfaces(plc.PlcAlarmTextlistGroup, root).Concat(VciService.Units(plc)
            .SelectMany(unit => Surfaces(unit.PlcAlarmTextlistGroup, $"Software Units/{unit.Name}/{root}"))).ToArray();
    }

    internal static AlarmListIdentity[] Read(PlcAlarmTextlistGroup group) => Sort(Enumerate(group));

    internal static AlarmListIdentity[] Sort(IEnumerable<AlarmListIdentity> items) =>
        items.OrderBy(item => item.Name, StringComparer.Ordinal).ThenBy(item => item.Id).ThenBy(item => item.System).ToArray();

    private static IEnumerable<AlarmListIdentity> Enumerate(PlcAlarmTextlistGroup group) =>
        group.PlcAlarmUserTextlists.Select(list => new AlarmListIdentity(list.Name, list.ID, list.ListRange.ToString(), false))
            .Concat(group.PlcAlarmSystemTextlists.Select(list => new AlarmListIdentity(list.Name, list.ID, list.ListRange.ToString(), true)));

    private static IEnumerable<PlcSurfaceItem> Surfaces(PlcAlarmTextlistGroup group, string path) =>
        Enumerate(group).Select(list => new PlcSurfaceItem(list.Name, list.System ? "SystemAlarmTextList" : "UserAlarmTextList",
            $"{path}/{list.Name}", $"ID {list.Id}, {list.Range}"));
}

internal readonly struct AlarmListIdentity(string name, int id, string range, bool system)
{
    public string Name { get; } = name;
    public int Id { get; } = id;
    public string Range { get; } = range;
    public bool System { get; } = system;
}
