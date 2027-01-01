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
    internal HardwareDeclarationExtension? Extension { get; set; }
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

    internal string[] Check(JsonElement source, string? retainedStation = null, bool standaloneReport = false)
    {
        var issues = new HashSet<string>();
        var diagnostics = source.GetProperty("diagnostics");
        if (standaloneReport)
            foreach (var diagnostic in diagnostics.EnumerateArray()) issues.Add(diagnostic.GetString()!);
        else if (diagnostics.GetArrayLength() != 0)
            issues.Add(diagnostics[0].GetString() + " Review source.diagnostics before applying.");
        var safetyPath = standaloneReport ? "inspectionSafety" : "source.safety";
        if (Document.Safety.HasFailsafe)
            issues.Add($"Failsafe settings or known F-modules are inspection-only. Review {safetyPath}.");
        if (Document.Safety.HasUnsupportedProtection)
            issues.Add($"Unverified protection settings are inspection-only. Review {safetyPath}.");
        if (HasExternalReference(Document.Root))
            issues.Add("External source settings are unsupported.");
        if (companion != null && !SupportedLock(companion))
            issues.Add("Only version 1 name-only Siemens lock mappings are supported.");
        foreach (var device in Rows(Document.Root, "Devices"))
        {
            var id = Required(device, "Name");
            // The selected existing station stays in place. It never passes through native import.
            if (id != retainedStation && Document.Names.TryGetValue(id, out var original) && id != original)
                issues.Add("The native importer may not preserve the mapped device name.");
            foreach (var module in Rows(device, "Modules"))
            {
                var type = (YamlMappingNode)module.Children["TypeIdentifier"];
                if (string.IsNullOrWhiteSpace(Field(type, "OrderNumber")) || string.IsNullOrWhiteSpace(Field(type, "Version")))
                    issues.Add("Apply requires an order number and firmware version on every module.");
                if (Rows(module, "Submodules").Any(sub => Rows(sub, "Interfaces").Any() || Rows(sub, "Submodules").Any()))
                    issues.Add("Direct verification supports one submodule level and interfaces on modules only.");
                var ports = Rows(module, "Interfaces").ToArray();
                if (ports.Length <= 1) continue;
                var key = id + "/" + Required(module, "Name");
                var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var port in ports)
                {
                    var label = Field(port, "Label");
                    if (string.IsNullOrWhiteSpace(label) || label != label!.Trim() || !labels.Add(label))
                        issues.Add($"Multiple interfaces at {key} require distinct nonempty labels.");
                    if (!names.Add(ProjectName(key + "/" + Required(port, "Name"))))
                        issues.Add($"Ambiguous interface names at {key}.");
                }
            }
        }
        CheckNetworkBindings(issues);
        return issues.ToArray();
    }

    private void CheckNetworkBindings(HashSet<string> issues)
    {
        // Readback uses project names, which may differ from the unique YAML IDs.
        var subnetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var systemNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var subnetByInterface = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var subnet in Rows(Document.Root, "SimaticSubnets"))
        {
            var subnetId = Required(subnet, "Name");
            if (!subnetNames.Add(ProjectName(subnetId)))
                issues.Add("Ambiguous mapped subnet names.");
            foreach (var link in Rows(subnet, "Interfaces"))
            {
                var reference = Required(link, "Ref");
                if (subnetByInterface.ContainsKey(reference))
                    issues.Add($"Multiple subnet assignments at {reference}.");
                subnetByInterface[reference] = subnetId;
            }
        }
        var assigned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var system in Rows(Document.Root, "IoSystems"))
        {
            var systemId = Required(system, "Name");
            if (!systemNames.Add(ProjectName(systemId)))
                issues.Add("Ambiguous mapped IO system names.");
            var controllers = Rows(system, "ControllerInterfaces").ToArray();
            if (controllers.Length != 1)
                issues.Add("Each IO system needs exactly one controller interface.");
            string? network = null;
            foreach (var link in controllers.Concat(Rows(system, "DeviceInterfaces")))
            {
                var reference = Required(link, "Ref");
                if (!assigned.Add(reference))
                    issues.Add($"Multiple IO system assignments at {reference}.");
                if (!subnetByInterface.TryGetValue(reference, out var subnet)) continue;
                if (network != null && subnet != network)
                    issues.Add($"Conflicting subnets in IO system {systemId}.");
                network = subnet;
            }
        }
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

    private static bool HasExternalReference(YamlNode node)
    {
        if (node is YamlSequenceNode rows) return rows.Children.Any(HasExternalReference);
        if (node is not YamlMappingNode map) return false;
        return map.Children.Any(pair => new[] { "file", "path", "include", "gsd" }
            .Any(part => pair.Key.ToString().IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0)
            || HasExternalReference(pair.Value));
    }

    internal void Compare(HardwareDeclarationDocument actual, HardwareDeclarationDocument? baseline = null)
    {
        if ((baseline == null && !Document.DeviceNames.SequenceEqual(actual.DeviceNames)) || actual.Safety.BlocksImport || HasExternalReference(actual.Root))
            throw new InvalidDataException("Unexpected device inventory, safety, protection or external settings on re-export.");
        foreach (var mapping in Document.Names)
            if (!actual.Names.TryGetValue(mapping.Key, out var name) || name != mapping.Value)
                throw new InvalidDataException($"Name mapping changed at {mapping.Key}.");
        var added = baseline == null ? actual.Root : HardwareDeclarationAddition.Extract(baseline, actual, Extension);
        if (baseline != null && added.Children.Keys.Any(key => !Document.Root.Children.ContainsKey(key)))
            throw new InvalidDataException("Unexpected network or IO system appeared during addition.");
        CompareNode(Document.Root, added, "Hardware");
    }

    // Omitted defaults may materialize. Every supplied field and sequence entry must survive.
    internal static void CompareNode(YamlNode requested, YamlNode actual, string location)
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
