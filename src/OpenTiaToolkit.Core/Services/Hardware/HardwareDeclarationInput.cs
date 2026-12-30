using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using YamlDotNet.RepresentationModel;
using static OpenTiaToolkit.Core.Services.HardwareDeclarationDocument;

namespace OpenTiaToolkit.Core.Services;

// Access is serialized by the engineering session gate.
internal sealed class HardwareReview
{
    internal string Session { get; private set; } = Guid.NewGuid().ToString("N");
    private string? _latest;
    internal void Remember(string hash) => _latest = hash;
    internal void Rotate() { _latest = null; Session = Guid.NewGuid().ToString("N"); }
    internal string? Take()
    {
        var value = _latest;
        _latest = null;
        return value;
    }

    internal static bool Matches(string? previous, string current, string supplied) =>
        previous != null && previous == current && PlcWorkflowPrimitives.FixedEquals(current, supplied);
}

internal sealed class HardwareDeclarationInput(string path, byte[] yaml, byte[]? companion,
    HardwareDeclarationDocument document, IReadOnlyDictionary<string, string> ioControllers)
{
    internal string Path { get; } = path;
    internal HardwareDeclarationDocument Document { get; } = document;

    internal string IoController(string station) => ioControllers.TryGetValue(station, out var controller)
        ? controller : throw new InvalidDataException($"Unresolved IO ownership at '{station}'.");

    internal string ProjectName(string id) =>
        Document.Names.TryGetValue(id, out var name) ? name : id.Substring(id.LastIndexOf('/') + 1);

    internal void Stage(DirectoryInfo directory)
    {
        Write(HardwareDeclarationPackage.Yaml, yaml);
        if (companion != null) Write(HardwareDeclarationPackage.Lock, companion);
        void Write(string name, byte[] bytes)
        {
            using var stream = new FileStream(System.IO.Path.Combine(directory.FullName, name), FileMode.CreateNew, FileAccess.Write);
            stream.Write(bytes, 0, bytes.Length);
        }
    }

    internal string[] Check(JsonElement source)
    {
        var issues = new HashSet<string>();
        if (source.GetProperty("diagnostics").GetArrayLength() != 0)
            issues.Add("Resolve declaration diagnostics before applying. GSDML and unresolved IO assignments or device numbers are unsupported.");
        if (Document.Safety || !SupportedSettings(Document.Root))
            issues.Add("Unsupported safety, protection or external source settings.");
        if (companion != null && !SupportedLock(companion))
            issues.Add("Only version 1 name-only Siemens lock mappings are supported.");
        foreach (var device in Rows(Document.Root, "Devices"))
        {
            var id = Required(device, "Name");
            if (Document.Names.TryGetValue(id, out var original) && id != original)
                issues.Add("The native importer may not preserve the mapped device name.");
            foreach (var module in Rows(device, "Modules"))
            {
                var type = (YamlMappingNode)module.Children["TypeIdentifier"];
                if (string.IsNullOrWhiteSpace(Field(type, "OrderNumber")) || string.IsNullOrWhiteSpace(Field(type, "Version")))
                    issues.Add("Apply requires an order number and firmware version on every module.");
                if (Rows(module, "Submodules").Any(sub => Rows(sub, "Interfaces").Any() || Rows(sub, "Submodules").Any()))
                    issues.Add("Direct verification supports one submodule level and interfaces on modules only.");
                if (Rows(module, "Interfaces").Count() > 1)
                    issues.Add("Only one network interface per module is supported for direct verification.");
            }
        }
        foreach (var system in Rows(Document.Root, "IoSystems"))
            if (Rows(system, "ControllerInterfaces").Count() != 1)
                issues.Add("Each IO system needs exactly one controller interface.");
        return issues.ToArray();
    }

    // Do not forward unvalidated extra JSON to the native lock deserializer.
    private static bool SupportedLock(byte[] bytes)
    {
        using var json = Json(bytes);
        var root = json.RootElement;
        return root.EnumerateObject().All(p => p.Name is "Version" or "SchemaFilePath" or "TiaImExEntries") &&
            (!root.TryGetProperty("SchemaFilePath", out var schema) || schema.GetString() == "") &&
            root.GetProperty("TiaImExEntries").EnumerateArray().All(e =>
                e.EnumerateObject().Count() == 2 && e.GetProperty("Parameters").EnumerateObject().Count() == 1);
    }

    // Only the default protection fields observed in the qualified V21.1 PLC export.
    private static bool SupportedSettings(YamlNode node)
    {
        if (node is YamlSequenceNode rows) return rows.Children.All(SupportedSettings);
        if (node is not YamlMappingNode map) return true;
        foreach (var pair in map.Children)
        {
            var key = pair.Key.ToString();
            var value = (pair.Value as YamlScalarNode)?.Value;
            bool allowed = key switch
            {
                "AccessProtection" => pair.Value is YamlMappingNode access && access.Children.Count == 1 &&
                    access.Children.TryGetValue("AccessLevel", out var level) && level is YamlScalarNode { Value: "NoAccess" },
                "MasterSecretConfiguration" => value == "WithoutPassword",
                "ProtectionIntervalForSummarizeOfSecurityEvents" => value == "20",
                "ProtectionLevel" => value == "4",
                "ProtectionSummarizeSecurityEventsOnHighLoad" => value == "True",
                "ProtectionUnitForSummarizeOfSecurityEvents" => value == "2",
                "DisplayProtection" => value == "False",
                _ => !new[] { "protect", "secret", "password", "safety", "failsafe", "file", "path", "include", "gsd" }
                    .Any(part => key.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0)
            };
            if (!allowed || !SupportedSettings(pair.Value)) return false;
        }
        return true;
    }

    internal void Compare(HardwareDeclarationDocument actual)
    {
        if (!Document.DeviceNames.SequenceEqual(actual.DeviceNames) || !SupportedSettings(actual.Root))
            throw new InvalidDataException("Device names or protection settings differ on re-export.");
        foreach (var mapping in Document.Names)
            if (!actual.Names.TryGetValue(mapping.Key, out var name) || name != mapping.Value)
                throw new InvalidDataException($"Name mapping changed at {mapping.Key}.");
        CompareNode(Document.Root, actual.Root, "Hardware");
    }

    // Omitted defaults may materialize. Every supplied field and sequence entry must survive.
    private static void CompareNode(YamlNode requested, YamlNode actual, string location)
    {
        if (requested is YamlMappingNode map && actual is YamlMappingNode output)
        {
            foreach (var entry in map.Children)
            {
                var child = location + "/" + entry.Key;
                if (!output.Children.TryGetValue(entry.Key, out var value))
                    throw new InvalidDataException($"Missing field on re-export at {child}.");
                CompareNode(entry.Value, value, child);
            }
            return;
        }
        if (requested is YamlSequenceNode rows && actual is YamlSequenceNode items && rows.Children.Count == items.Children.Count)
        {
            for (int i = 0; i < rows.Children.Count; i++)
                CompareNode(rows.Children[i], items.Children[i], $"{location}[{i}]");
            return;
        }
        if (requested is YamlScalarNode a && actual is YamlScalarNode b && a.Value == b.Value) return;
        throw new InvalidDataException($"Readback differs at {location}.");
    }
}
