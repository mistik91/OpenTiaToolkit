using OpenTiaToolkit.Core.Commands;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using YamlDotNet.RepresentationModel;
using static OpenTiaToolkit.Core.Services.HardwareDeclarationDocument;

namespace OpenTiaToolkit.Core.Services;

internal sealed class HardwareDeclarationComparison
{
    private const int Limit = 200;
    private readonly List<object> _changes = new();
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);
    private int _total;

    internal static CommandResult Run(CommandArgs args)
    {
        var before = new HardwareDeclarationInspection();
        var after = new HardwareDeclarationInspection();
        var left = before.ReadSource(args);
        if (!left.Success) return left;
        var right = after.ReadSource(args, pathKey: "comparison-path");
        if (!right.Success)
            return CommandResult.CreateValidationFailure("Comparison input: " + right.Message, right.Data!);

        var a = before.Input.Document;
        var b = after.Input.Document;
        var diff = new HardwareDeclarationComparison();
        diff.Visit(a.Root, b.Root, "Hardware", "root");
        int declarationChanges = diff._total;
        foreach (var id in Keys(a.Names.Keys, b.Names.Keys))
        {
            a.Names.TryGetValue(id, out var oldName);
            b.Names.TryGetValue(id, out var newName);
            if (oldName != newName)
                diff.Record("lockName", id, null, null, oldName, newName);
        }

        var source = (JsonElement)left.Data!;
        var candidate = (JsonElement)right.Data!;
        string? Manifest(JsonElement data) => data.TryGetProperty("manifestSha256", out var hash) ? hash.GetString() : null;
        var report = CommandArtifactSupport.SerializeJson(new
        {
            nativeValidationPerformed = false,
            declarationEqual = declarationChanges == 0,
            nameMappingsEqual = declarationChanges == diff._total,
            yamlBytesEqual = a.YamlHash == b.YamlHash,
            lockBytesEqual = a.LockHash == b.LockHash,
            manifestBytesEqual = Manifest(source) == Manifest(candidate),
            source = Summary(source),
            comparison = Summary(candidate),
            changeCount = diff._total,
            counts = diff._counts,
            changes = diff._changes,
            truncated = diff._total > Limit
        });
        return CommandResult.CreateSuccess(report,
            $"Compared offline. {diff._total} declaration or name mapping changes. Check coverage separately. Credential state and live hardware are unverified.");
    }

    private static object Summary(JsonElement data) => new
    {
        sourceSha256 = data.GetProperty("sourceSha256"),
        lockFile = data.GetProperty("lockFile"),
        inventory = data.GetProperty("inventory"),
        provenance = data.GetProperty("provenance"),
        safety = data.GetProperty("safety"),
        diagnostics = data.GetProperty("diagnostics")
    };

    private static IEnumerable<string> Keys(IEnumerable<string> a, IEnumerable<string> b) =>
        a.Union(b, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal);

    private void Record(string kind, string path, YamlNode? before, YamlNode? after,
        string? oldValue = null, string? newValue = null)
    {
        _total++;
        _counts.TryGetValue(kind, out int count);
        _counts[kind] = count + 1;
        if (_changes.Count < Limit)
            _changes.Add(new { kind, path, sourceLine = before?.Start.Line, comparisonLine = after?.Start.Line, oldValue, newValue });
    }

    // Only structural fields have visible labels. Opaque keys and values can contain protected data.
    private static string Label(string key) => key switch
    {
        "Devices" or "Modules" or "Submodules" or "Name" or "Slot" or "TypeIdentifier" or "OrderNumber" or
        "Version" or "Interfaces" or "Addresses" or "Address" or "Label" or "Type" or "Ref" or "IoConfiguration" or
        "InputAddress" or "OutputAddress" or "SimaticSubnets" or "IoSystems" or "DeviceInterfaces" or
        "ControllerInterfaces" or "Parameters" or "PnDeviceNumber" or "InterfaceOperatingMode" or "AccessProtection" or
        "InstallationDate" or "MasterSecretConfiguration" or "GsdId" or "GsdType" or "FileName" => key,
        _ => "field"
    };

    private void Visit(YamlNode? a, YamlNode? b, string path, string field, bool opaque = false)
    {
        bool show = !opaque && field is "Slot" or "OrderNumber" or "Version" or "InputAddress" or "OutputAddress"
            or "Address" or "Type" or "Label" or "GsdId" or "GsdType" or "FileName" or "Ref";
        if (a == null || b == null)
        {
            Record(a == null ? "added" : "removed", path, a, b,
                show ? (a as YamlScalarNode)?.Value : null, show ? (b as YamlScalarNode)?.Value : null);
            return;
        }
        if (a is YamlMappingNode left && b is YamlMappingNode right)
        {
            foreach (var key in Keys(left.Children.Keys.Select(k => ((YamlScalarNode)k).Value!),
                         right.Children.Keys.Select(k => ((YamlScalarNode)k).Value!)))
            {
                left.Children.TryGetValue(key, out var first);
                right.Children.TryGetValue(key, out var second);
                var label = Label(key);
                Visit(first, second, path + "/" + label, label, opaque || label is "field" or "Parameters" or "AccessProtection");
            }
            return;
        }
        if (a is YamlSequenceNode rows && b is YamlSequenceNode other)
        {
            string? identity = opaque ? null : field switch
            {
                "Devices" or "Modules" or "Submodules" or "SimaticSubnets" or "IoSystems" => "Name",
                "ControllerInterfaces" or "DeviceInterfaces" => "Ref",
                "Interfaces" => rows.Children.Concat(other.Children).All(x => x is YamlMappingNode m && m.Children.ContainsKey("Ref")) ? "Ref" : "Name",
                _ => null
            };
            if (identity != null && Index(rows, identity) is { } oldRows && Index(other, identity) is { } newRows)
            {
                if (!oldRows.Keys.Where(newRows.ContainsKey).SequenceEqual(newRows.Keys.Where(oldRows.ContainsKey)))
                    Record("orderChanged", path, a, b);
                foreach (var id in Keys(oldRows.Keys, newRows.Keys))
                {
                    oldRows.TryGetValue(id, out var first);
                    newRows.TryGetValue(id, out var second);
                    Visit(first, second, path + "/" + id, field);
                }
                return;
            }
            for (int i = 0; i < Math.Max(rows.Children.Count, other.Children.Count); i++)
                Visit(rows.Children.ElementAtOrDefault(i), other.Children.ElementAtOrDefault(i), $"{path}[{i}]", field, opaque);
            return;
        }
        if (a is YamlScalarNode oldScalar && b is YamlScalarNode newScalar)
        {
            if (oldScalar.Value == newScalar.Value) return;
            Record("changed", path, a, b, show ? oldScalar.Value : null, show ? newScalar.Value : null);
            return;
        }
        Record("changed", path, a, b);
    }

    private static Dictionary<string, YamlNode>? Index(YamlSequenceNode rows, string key)
    {
        var index = new Dictionary<string, YamlNode>(StringComparer.Ordinal);
        foreach (var node in rows.Children)
        {
            if (node is not YamlMappingNode row || !row.Children.TryGetValue(key, out var value) ||
                value is not YamlScalarNode { Value: string id } || index.ContainsKey(id)) return null;
            index.Add(id, node);
        }
        return index;
    }
}
