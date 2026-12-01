#if OPENTIA_NATIVE_V211
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using OpenTiaToolkit.Core.Commands;
using Siemens.Engineering;
using Siemens.Engineering.Hmi.Globalization;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.HmiStructureTypes;
using Siemens.Engineering.HmiUnified.HmiTags;
using Siemens.Engineering.HmiUnified.ParameterSetTypes;
using Siemens.Engineering.HmiUnified.Scripts;
using Siemens.Engineering.HmiUnified.UI.ScreenGroup;
using Siemens.Engineering.HmiUnified.UI.Screens;

namespace OpenTiaToolkit.Core.Services;

internal sealed partial class HmiMasterCopies
{
    private object InspectAsset(IEngineeringObject asset, HmiSoftware? software, ISet<string>? observedBindings = null)
    {
        switch (asset)
        {
            case HmiScreen screen:
                return InspectScreen(screen, software!, observedBindings);
            case HmiScreenGroup group:
                return new { group.Name, Screens = InspectAll(group.Screens, software, observedBindings), Groups = InspectAll(group.Groups, software, observedBindings) };
            case HmiTag tag:
                return DescribeTag(tag, includeConfiguration: true);
            case HmiTagTable table:
                return new { table.Name, Tags = InspectAll(table.Tags, software) };
            case HmiTagTableGroup group:
                return new { group.Name, Tables = InspectAll(group.TagTables, software), Groups = InspectAll(group.Groups, software) };
            case HmiParameterSetType recipeType:
                var names = TypeTagReferences(recipeType);
                return new { Type = HmiParameterSets.Snapshot(recipeType), Bindings = InspectTagReferences(names, software!, observedBindings) };
            case HmiParameterSetTypeGroup group:
                return new { group.Name, Types = InspectAll(group.HmiParameterSetTypes, software, observedBindings), Groups = InspectAll(group.Groups, software, observedBindings) };
            case HmiScriptModule module:
                return new
                {
                    module.Name,
                    Files = InspectExport(stage => module.Export(stage, "module")),
                    Functions = InspectAll(module.Elements, software)
                };
            case MultiLingualGraphic graphic:
                return new
                {
                    graphic.Name,
                    Files = InspectExport(stage => graphic.Export(new FileInfo(Path.Combine(stage.FullName, "graphic.xml")), ExportOptions.None))
                };
            default:
                return new { Name = TiaReflectionHelper.GetName(asset), Attributes = ReadAttributes(asset), Children = ReadChildren(asset) };
        }
    }

    private object[] InspectAll<T>(IEnumerable<T> assets, HmiSoftware? software, ISet<string>? observedBindings = null) where T : IEngineeringObject =>
        assets.OrderBy(asset => TiaReflectionHelper.GetName(asset), StringComparer.Ordinal).Select(asset => InspectAsset(asset, software, observedBindings)).ToArray();

    private object InspectScreen(HmiScreen screen, HmiSoftware software, ISet<string>? observedBindings) =>
        InInspectionDirectory(stage =>
        {
            var package = HmiScreenWinCcMlExchange.ReadNativeExport(screen, stage, "screen");
            return new
            {
                screen.Name,
                package.Fingerprint,
                Bindings = InspectTagReferences(package.TagReferences.Where(tag => !tag.StartsWith("@", StringComparison.Ordinal)), software, observedBindings)
            };
        });

    private static object InspectExport(Action<DirectoryInfo> export) => InInspectionDirectory(stage =>
    {
        export(stage);
        var files = stage.EnumerateFiles("*", SearchOption.AllDirectories)
            .OrderBy(file => file.FullName, StringComparer.Ordinal).ToArray();
        if (files.Length == 0) throw new InvalidOperationException("The selected object produced no files on native export.");
        return files.Select(file => new
        {
            Path = file.FullName.Substring(stage.FullName.Length + 1),
            Sha256 = ExportHash(file)
        }).ToArray();
    });

    private static string ExportHash(FileInfo file)
    {
        if (!string.Equals(file.Extension, ".xml", StringComparison.OrdinalIgnoreCase))
            return PlcWorkflowPrimitives.HashFile(file.FullName);
        var document = XDocument.Load(file.FullName, LoadOptions.PreserveWhitespace);
        document.Root?.Elements().Where(element => element.Name.LocalName == "DocumentInfo").Remove();
        return PlcWorkflowPrimitives.Hash(Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting)));
    }

    private static T InInspectionDirectory<T>(Func<DirectoryInfo, T> read)
    {
        var stage = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-hmi-copy-" + Guid.NewGuid().ToString("N")));
        try { return read(stage); }
        finally
        {
            try { stage.Delete(recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private object[] InspectTagReferences(IEnumerable<string?> paths, HmiSoftware software, ISet<string>? observedBindings)
    {
        var bindings = new List<object>();
        foreach (var path in paths.Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.Ordinal).OrderBy(path => path, StringComparer.Ordinal))
        {
            if (path == null || !_hmi.TryGetTag(software, path, out var tag, out var normalized) || tag == null)
                throw new InvalidOperationException($"Required HMI tag '{path}' could not be resolved on '{software.Name}'.");
            observedBindings?.Add(normalized);
            bindings.Add(new { Path = normalized, Tag = DescribeTag(tag) });
        }
        return bindings.ToArray();
    }

    private TagAssertion[] ReadTagAssertions(CommandArgs args, HmiSoftware software)
    {
        var argument = args.GetObject("expected-tag-bindings");
        if (argument == null) return Array.Empty<TagAssertion>();
        using var document = JsonDocument.Parse(argument as string ?? CommandArtifactSupport.SerializeJson(argument).GetRawText());
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("expected-tag-bindings must be an array of path, connection and address objects.");
        var assertions = new Dictionary<string, TagAssertion>(StringComparer.Ordinal);
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Count() != 3 ||
                !item.TryGetProperty("path", out var pathValue) || pathValue.ValueKind != JsonValueKind.String ||
                !item.TryGetProperty("connection", out var connection) || connection.ValueKind != JsonValueKind.String ||
                !item.TryGetProperty("address", out var address) || address.ValueKind != JsonValueKind.String)
                throw new ArgumentException("Supply each expected tag with exactly path, connection and address strings as reported by Siemens.");
            string path = pathValue.GetString()!;
            if (!_hmi.TryGetTag(software, path, out var tag, out var normalized) || tag == null)
                throw new ArgumentException($"Destination tag '{path}' was not found on '{software.Name}'.");
            if ((tag.Connection ?? "") != connection.GetString() || (tag.Address ?? "") != address.GetString())
                throw new ArgumentException($"Destination tag '{path}' reports connection '{tag.Connection}' and address '{tag.Address}', which differ from the reviewed binding.");
            if (assertions.ContainsKey(normalized)) throw new ArgumentException($"Duplicate expected tag binding '{normalized}'.");
            assertions.Add(normalized, new TagAssertion(normalized, tag.Connection ?? "", tag.Address ?? ""));
        }
        return assertions.Values.OrderBy(assertion => assertion.Path, StringComparer.Ordinal).ToArray();
    }

    private static TagAssertion[] NoTagAssertions(CommandArgs args) =>
        args.Has("expected-tag-bindings") ? throw new ArgumentException("Tag assertions require a Unified HMI device target.") : Array.Empty<TagAssertion>();

    private static object DescribeTag(HmiTag tag, bool includeConfiguration = false) => new
    {
        tag.Name,
        tag.Address,
        tag.Connection,
        DataType = tag.DataType?.ToString(),
        HmiDataType = tag.HmiDataType?.ToString(),
        Attributes = includeConfiguration ? ReadAttributes(tag) : null,
        Members = includeConfiguration ? tag.Members.Select(member => DescribeTag(member, includeConfiguration: true)).ToArray() : null
    };

    private static IEnumerable<string?> TypeTagReferences(HmiParameterSetType type) =>
        new[] { type.DefaultTag, type.EditTag, type.JobID, type.ParameterSetField, type.ParameterSetID, type.ParameterSetValue }
            .Concat(MemberTagReferences(type.Members));

    private static IEnumerable<string?> MemberTagReferences(HmiTypeMemberComposition members)
    {
        foreach (var member in members)
        {
            switch (member)
            {
                case HmiElementaryParameterSetElement element:
                    yield return element.DefaultTag;
                    yield return element.EditTag;
                    yield return element.MinValueTag;
                    yield return element.MaxValueTag;
                    break;
                case HmiArrayParameterSetElement array:
                    yield return array.DefaultTag;
                    yield return array.EditTag;
                    foreach (var child in MemberTagReferences(array.Members)) yield return child;
                    break;
                case HmiStructureParameterSetElement structure:
                    foreach (var child in MemberTagReferences(structure.Members)) yield return child;
                    break;
            }
        }
    }

    private static object[] ReadAttributes(IEngineeringObject asset) =>
        asset.GetAttributes(AttributeAccessOptions.ReadOnly | AttributeAccessOptions.ReadWrite)
            .OrderBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => new { Name = item.Key, Value = AttributeValue(item.Value) }).Cast<object>().ToArray();

    private static object? AttributeValue(object? value) => value switch
    {
        null => null,
        string text => text,
        MultilingualText text => text.Items.Select(item => new { Language = item.Language.ToString(), item.Text }).ToArray(),
        IEngineeringObject engineeringObject => new { Name = TiaReflectionHelper.GetName(engineeringObject), Kind = engineeringObject.GetType().Name },
        IEnumerable items => items.Cast<object?>().Select(AttributeValue).ToArray(),
        IFormattable scalar => scalar.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };

    private static object[] ReadChildren(IEngineeringObject asset) =>
        asset.GetCompositionInfos().OrderBy(info => info.Name, StringComparer.Ordinal).Select(info => new
        {
            info.Name,
            Items = (asset.GetComposition(info.Name) as IEnumerable)?.OfType<IEngineeringObject>().Select(child => new
            {
                Name = TiaReflectionHelper.GetName(child),
                Attributes = ReadAttributes(child)
            }).ToArray()
        }).Cast<object>().ToArray();

    private sealed class TagAssertion(string path, string connection, string address)
    {
        public string Path { get; } = path;
        public string Connection { get; } = connection;
        public string Address { get; } = address;
    }
}
#endif
