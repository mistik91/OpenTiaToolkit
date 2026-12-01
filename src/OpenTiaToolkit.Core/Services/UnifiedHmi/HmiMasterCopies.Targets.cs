#if OPENTIA_NATIVE_V211
using System;
using System.Collections.Generic;
using System.Linq;
using Siemens.Engineering;
using Siemens.Engineering.Hmi.Globalization;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.Library.MasterCopies;

namespace OpenTiaToolkit.Core.Services;

internal sealed partial class HmiMasterCopies
{
    private static AssetSlot ResolveAssetSlot(ProjectBase project, HmiSoftware? software, string kind, string[] parent)
    {
        if (kind == "project-graphic")
        {
            RequireRoot(parent, kind);
            var graphics = project.GetService<GraphicsProvider>()?.Graphics
                ?? throw new InvalidOperationException("The selected project does not provide Unified project graphics.");
            return Slot(graphics, graphics.Find, graphics.CreateFrom);
        }

        if (software == null) throw new ArgumentException("Supply hmi-name for the selected Unified object kind.");
        switch (kind)
        {
            case "screen":
            case "screen-group":
                var screens = software.Screens;
                var screenGroups = software.ScreenGroups;
                foreach (var segment in parent)
                {
                    var group = Exact(screenGroups.Find(segment), segment, "screen group");
                    screens = group.Screens;
                    screenGroups = group.Groups;
                }
                return kind == "screen" ? Slot(screens, screens.Find, screens.CreateFrom) : Slot(screenGroups, screenGroups.Find, screenGroups.CreateFrom);
            case "tag":
            case "tag-table":
            case "tag-table-group":
                if (kind == "tag" && parent.Length == 0)
                    throw new ArgumentException("The parent path for a tag must end in the exact tag table name.");
                var tables = software.TagTables;
                var tableGroups = software.TagTableGroups;
                var groupDepth = kind == "tag" ? parent.Length - 1 : parent.Length;
                foreach (var segment in parent.Take(groupDepth))
                {
                    var group = Exact(tableGroups.Find(segment), segment, "tag table group");
                    tables = group.TagTables;
                    tableGroups = group.Groups;
                }
                if (kind == "tag-table-group") return Slot(tableGroups, tableGroups.Find, tableGroups.CreateFrom);
                if (kind == "tag-table") return Slot(tables, tables.Find, tables.CreateFrom);
                var tags = Exact(tables.Find(parent[parent.Length - 1]), parent[parent.Length - 1], "tag table").Tags;
                return Slot(tags, tags.Find, tags.CreateFrom);
            case "parameter-set-type":
            case "parameter-set-type-group":
                var types = software.HmiParameterSetTypes;
                var typeGroups = software.HmiParameterSetTypeGroups;
                foreach (var segment in parent)
                {
                    var group = Exact(typeGroups.Find(segment), segment, "parameter set type group");
                    types = group.HmiParameterSetTypes;
                    typeGroups = group.Groups;
                }
                return kind == "parameter-set-type" ? Slot(types, types.Find, types.CreateFrom) : Slot(typeGroups, typeGroups.Find, typeGroups.CreateFrom);
            case "script-function":
                if (parent.Length != 1) throw new ArgumentException("A script function requires its exact parent module name.");
                var functions = Exact(software.Scripts.Find(parent[0]), parent[0], "script module").Elements;
                return Slot(functions, functions.Find, functions.CreateFrom);
        }

        RequireRoot(parent, kind);
        return kind switch
        {
            "script-module" => Slot(software.Scripts, software.Scripts.Find, software.Scripts.CreateFrom),
            "scheduled-task" => Slot(software.SchedulerTask, software.SchedulerTask.Find, software.SchedulerTask.CreateFrom),
            "text-list" => Slot(software.HmiTextLists, software.HmiTextLists.Find, software.HmiTextLists.CreateFrom),
            "graphic-list" => Slot(software.HmiGraphicLists, software.HmiGraphicLists.Find, software.HmiGraphicLists.CreateFrom),
            "system-text-list" => Slot(software.HmiSystemTextLists, software.HmiSystemTextLists.Find, software.HmiSystemTextLists.CreateFrom),
            _ => throw new ArgumentException($"Unsupported Unified master-copy object kind '{kind}'.")
        };
    }

    private static void RequireRoot(string[] parent, string kind)
    {
        if (parent.Length > 0) throw new ArgumentException($"'{kind}' uses its native root collection. Omit the parent path.");
    }

    private static T Exact<T>(T? value, string name, string kind) where T : class, IEngineeringObject =>
        value != null && string.Equals(TiaReflectionHelper.GetName(value), name, StringComparison.Ordinal)
            ? value
            : throw new ArgumentException($"Exact {kind} '{name}' was not found.");

    private static AssetSlot Slot<T>(IEnumerable<T> items, Func<string, T?> find, Func<MasterCopy, MasterCopyMode, T> create)
        where T : class, IEngineeringObject =>
        new(typeof(T), () => items.Cast<IEngineeringObject>(), name => find(name), master => create(master, MasterCopyMode.ThrowIfExists));

    private sealed class AssetSlot(Type contentType, Func<IEnumerable<IEngineeringObject>> read, Func<string, IEngineeringObject?> find,
        Func<MasterCopy, IEngineeringObject> create)
    {
        public Type ContentType { get; } = contentType;
        public IEnumerable<IEngineeringObject> Read() => read();
        public IEngineeringObject? Find(string name) => find(name);
        public IEngineeringObject Create(MasterCopy master) => create(master);
    }
}
#endif
