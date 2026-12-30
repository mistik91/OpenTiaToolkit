using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace OpenTiaToolkit.Core.Services;

internal sealed class HardwareDeclarationDocument
{
    internal string YamlHash { get; }
    internal string? LockHash { get; }
    internal YamlMappingNode Root { get; }
    internal Dictionary<string, string> Names { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, YamlMappingNode> Objects { get; } = new(StringComparer.Ordinal);
    internal string[] DeviceIds { get; }
    internal string[] DeviceNames => DeviceIds.Select(id => Names.TryGetValue(id, out var name) ? name : id).ToArray();
    internal bool Safety { get; private set; }
    internal bool Protection { get; private set; }

    internal static string? Field(YamlMappingNode node, string key)
    {
        if (!node.Children.TryGetValue(key, out var child)) return null;
        if (child is not YamlScalarNode scalar) throw new InvalidDataException($"Expected a scalar for {key}.");
        return scalar.Value;
    }

    internal static IEnumerable<YamlMappingNode> Rows(YamlMappingNode parent, string key)
    {
        if (!parent.Children.TryGetValue(key, out var value)) yield break;
        if (value is not YamlSequenceNode rows) throw new InvalidDataException($"Expected a list for {key}.");
        foreach (var row in rows.Children)
            yield return row as YamlMappingNode ?? throw new InvalidDataException($"Invalid entry in {key}.");
    }

    internal static int? PnDeviceNumber(YamlMappingNode link)
    {
        if (!link.Children.TryGetValue("Parameters", out var value)) return null;
        if (value is not YamlMappingNode parameters)
            throw new InvalidDataException("Expected device interface parameters.");
        if (!parameters.Children.ContainsKey("PnDeviceNumber")) return null;
        if (!ushort.TryParse(Required(parameters, "PnDeviceNumber"), NumberStyles.None,
            CultureInfo.InvariantCulture, out var number))
            throw new InvalidDataException("Invalid PnDeviceNumber.");
        return number;
    }

    internal static string Required(YamlMappingNode node, string key)
    {
        var value = Field(node, key);
        if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException($"Missing or invalid {key}.");
        return value!;
    }

    internal HardwareDeclarationDocument(byte[] yaml, byte[]? companion)
    {
        YamlHash = PlcWorkflowPrimitives.Hash(yaml);
        LockHash = companion == null ? null : PlcWorkflowPrimitives.Hash(companion);
        var text = new UTF8Encoding(false, true).GetString(yaml).TrimStart('\uFEFF');
        using var reader = new StringReader(text);
        var parser = new Parser(reader);
        int depth = 0, remaining = 500_000;
        while (parser.MoveNext())
        {
            if (--remaining < 0 || parser.Current is AnchorAlias ||
                parser.Current is NodeEvent node && (!node.Anchor.IsEmpty || !node.Tag.IsEmpty))
                throw new InvalidDataException("Unsupported YAML anchor, alias, tag or excessive document size.");
            if (parser.Current is MappingStart or SequenceStart) depth++;
            if (parser.Current is MappingEnd or SequenceEnd) depth--;
            if (depth > 48) throw new InvalidDataException("Hardware declaration nested too deeply.");
        }

        var stream = new YamlStream();
        using var input = new StringReader(text);
        stream.Load(input);
        if (stream.Documents.Count != 1 || stream.Documents[0].RootNode is not YamlMappingNode root)
            throw new InvalidDataException("Expected one hardware declaration mapping.");
        Root = root;
        Index(root, "");
        DeviceIds = Rows(root, "Devices").Select(d => Required(d, "Name")).ToArray();
        if (DeviceIds.Length == 0) throw new InvalidDataException("No declared devices.");
        if (companion != null) ReadLock(companion);
        if (DeviceNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() != DeviceIds.Length)
            throw new InvalidDataException("Ambiguous mapped device names.");
    }

    private void Index(YamlNode node, string path)
    {
        if (node is YamlSequenceNode seq)
            foreach (var item in seq.Children) Index(item, path);
        if (node is not YamlMappingNode map) return;
        if (map.Children.ContainsKey("Name"))
        {
            var name = Required(map, "Name");
            if (name.Contains("/") || name.Contains("\\") || name == "." || name == ".." || name.Trim() != name)
                throw new InvalidDataException("Invalid declaration identifier.");
            // Bound the path copied into every descendant of a named object.
            if (name.Length + path.Length > 1024) throw new InvalidDataException("Declaration identifier path too long.");
            path = path.Length == 0 ? name : path + "/" + name;
            if (Objects.ContainsKey(path)) throw new InvalidDataException($"Duplicate identifier '{path}'.");
            Objects.Add(path, map);
        }
        foreach (var pair in map.Children)
        {
            if (pair.Key is not YamlScalarNode key || string.IsNullOrEmpty(key.Value) || key.Value == "<<")
                throw new InvalidDataException("Invalid YAML mapping key.");
            Safety |= key.Value!.StartsWith("Failsafe", StringComparison.OrdinalIgnoreCase);
            Protection |= key.Value.IndexOf("Protection", StringComparison.OrdinalIgnoreCase) >= 0 ||
                key.Value.IndexOf("Secret", StringComparison.OrdinalIgnoreCase) >= 0 ||
                key.Value.IndexOf("Password", StringComparison.OrdinalIgnoreCase) >= 0;
            Index(pair.Value, path);
        }
    }

    internal static JsonDocument Json(byte[] bytes)
    {
        var json = JsonDocument.Parse(new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'));
        try { Unique(json.RootElement); return json; }
        catch { json.Dispose(); throw; }

        static void Unique(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Array)
                foreach (var item in element.EnumerateArray()) Unique(item);
            if (element.ValueKind != JsonValueKind.Object) return;
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in element.EnumerateObject())
            {
                if (!keys.Add(prop.Name)) throw new InvalidDataException("Duplicate companion JSON property.");
                Unique(prop.Value);
            }
        }
    }

    private void ReadLock(byte[] bytes)
    {
        try
        {
            using var json = Json(bytes);
            var root = json.RootElement;
            if (root.GetProperty("Version").GetInt32() != 1 ||
                root.TryGetProperty("SchemaFilePath", out var schema) && !string.IsNullOrEmpty(schema.GetString()))
                throw new InvalidDataException("Unsupported lock version or external schema path.");
            foreach (var entry in root.GetProperty("TiaImExEntries").EnumerateArray())
            {
                var id = entry.GetProperty("Ref").GetString();
                var name = entry.GetProperty("Parameters").GetProperty("Name").GetString();
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || Names.ContainsKey(id!))
                    throw new InvalidDataException("Missing or duplicate lock mapping.");
                Names.Add(id!, name!);
            }
            if (Names.Count != Objects.Count || Objects.Keys.Any(id => !Names.ContainsKey(id)))
                throw new InvalidDataException("Stale lock file. References do not match the YAML inventory.");
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("Malformed Siemens lock file. Do not send it to Portal.");
        }
    }
}
