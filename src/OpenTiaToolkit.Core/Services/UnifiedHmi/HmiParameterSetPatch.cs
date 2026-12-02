using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using OpenTiaToolkit.Core.Commands;

namespace OpenTiaToolkit.Core.Services;

internal sealed class HmiParameterSetPatch
{
    public bool CreateType { get; private set; }
    public string? TagType { get; private set; }
    public string? DefaultTag { get; private set; }
    public string? EditTag { get; private set; }
    public IReadOnlyList<HmiParameterSetFieldEdit> Fields { get; private set; } = Array.Empty<HmiParameterSetFieldEdit>();
    public IReadOnlyList<HmiParameterSetPresetEdit> Presets { get; private set; } = Array.Empty<HmiParameterSetPresetEdit>();

    public static HmiParameterSetPatch Parse(object? value)
    {
        using var document = value is string json
            ? JsonDocument.Parse(json)
            : JsonDocument.Parse(CommandArtifactSupport.SerializeJson(value ?? throw new ArgumentException("Supply patch.")).GetRawText());
        var root = Properties(document.RootElement, "patch", "schemaVersion", "mode", "tagType", "defaultTag", "editTag", "fields", "presets");
        if (!root.TryGetValue("schemaVersion", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out int number) || number != 1)
            throw new ArgumentException("patch.schemaVersion must be 1.");
        var mode = Text(root, "mode") ?? throw new ArgumentException("patch.mode must be create or update.");
        if (mode != "create" && mode != "update")
            throw new ArgumentException("patch.mode must be create or update.");

        var patch = new HmiParameterSetPatch
        {
            CreateType = mode == "create",
            TagType = Text(root, "tagType"),
            DefaultTag = Text(root, "defaultTag"),
            EditTag = Text(root, "editTag"),
            Fields = ReadArray(root, "fields", Field),
            Presets = ReadArray(root, "presets", Preset)
        };
        EnsureUnique(patch.Fields.Select(field => field.Name), "field");
        EnsureUnique(patch.Presets.Select(preset => preset.Name), "preset");
        if (patch.TagType != null && !patch.CreateType)
            throw new ArgumentException("Specify tagType only when creating a parameter set type.");
        if (patch.Fields.Count == 0 && patch.Presets.Count == 0 && patch.TagType == null && patch.DefaultTag == null && patch.EditTag == null)
            throw new ArgumentException("Specify a field, preset, tagType or type-level tag.");
        return patch;
    }

    private static HmiParameterSetFieldEdit Field(JsonElement element)
    {
        var data = Properties(element, "field", "name", "defaultTag", "editTag", "initialValue", "minValue", "maxValue", "unit");
        var name = RequiredName(data);
        if (data.Count == 1) throw new ArgumentException($"Field '{name}' does not specify changes.");
        return new HmiParameterSetFieldEdit(name, Text(data, "defaultTag"), Text(data, "editTag"), Text(data, "initialValue"),
            Text(data, "minValue"), Text(data, "maxValue"), Text(data, "unit"));
    }

    private static HmiParameterSetPresetEdit Preset(JsonElement element)
    {
        var data = Properties(element, "preset", "name", "mode", "values");
        var name = RequiredName(data);
        var mode = Text(data, "mode");
        if (mode != "create" && mode != "update")
            throw new ArgumentException($"Preset '{name}' requires mode=create or mode=update.");
        if (!data.TryGetValue("values", out var values) || values.ValueKind != JsonValueKind.Object)
            throw new ArgumentException($"Preset '{name}' requires a values object.");

        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(value.Name) || value.Value.ValueKind != JsonValueKind.String ||
                entries.ContainsKey(value.Name))
                throw new ArgumentException($"Preset '{name}' requires unique field names and string values.");
            entries.Add(value.Name, value.Value.GetString()!);
        }
        if (entries.Count == 0) throw new ArgumentException($"Preset '{name}' has no values.");
        return new HmiParameterSetPresetEdit(name, mode == "create", entries);
    }

    private static Dictionary<string, JsonElement> Properties(JsonElement element, string label, params string[] allowed)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new ArgumentException($"{label} must be a JSON object.");
        var properties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name, StringComparer.Ordinal) || properties.ContainsKey(property.Name))
                throw new ArgumentException($"Unexpected or duplicate property '{property.Name}' in {label}.");
            properties.Add(property.Name, property.Value);
        }
        return properties;
    }

    private static T[] ReadArray<T>(Dictionary<string, JsonElement> properties, string name, Func<JsonElement, T> read)
    {
        if (!properties.TryGetValue(name, out var value)) return Array.Empty<T>();
        if (value.ValueKind != JsonValueKind.Array) throw new ArgumentException($"{name} must be an array.");
        return value.EnumerateArray().Select(read).ToArray();
    }

    private static string? Text(Dictionary<string, JsonElement> properties, string name)
    {
        if (!properties.TryGetValue(name, out var value)) return null;
        if (value.ValueKind != JsonValueKind.String) throw new ArgumentException($"{name} must be a string.");
        return value.GetString();
    }

    private static string RequiredName(Dictionary<string, JsonElement> properties)
    {
        var name = Text(properties, "name");
        return string.IsNullOrWhiteSpace(name) || name!.Trim() != name
            ? throw new ArgumentException("Supply an exact nonempty name.")
            : name;
    }

    private static void EnsureUnique(IEnumerable<string> names, string kind)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
            if (!seen.Add(name)) throw new ArgumentException($"Duplicate {kind} name '{name}'.");
    }
}

internal sealed class HmiParameterSetFieldEdit(string name, string? defaultTag, string? editTag,
    string? initialValue, string? minValue, string? maxValue, string? unit)
{
    public string Name { get; } = name;
    public string? DefaultTag { get; } = defaultTag;
    public string? EditTag { get; } = editTag;
    public string? InitialValue { get; } = initialValue;
    public string? MinValue { get; } = minValue;
    public string? MaxValue { get; } = maxValue;
    public string? Unit { get; } = unit;
}

internal sealed class HmiParameterSetPresetEdit(string name, bool create, IReadOnlyDictionary<string, string> values)
{
    public string Name { get; } = name;
    public bool Create { get; } = create;
    public IReadOnlyDictionary<string, string> Values { get; } = values;
}
