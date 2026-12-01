using OpenTiaToolkit.Core.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YamlDotNet.RepresentationModel;

namespace OpenTiaToolkit.Core.Services;

internal sealed class WinCcMlScreenPackage
{
    internal const string Suffix = ".screen.hmi.yml";
    private const string Kind = "unified-screen";

    private readonly VciPackageSnapshot _snapshot;
    private readonly Dictionary<string, byte[]>? _contents;

    private WinCcMlScreenPackage(string stem, VciPackageSnapshot snapshot, Dictionary<string, byte[]>? contents)
    {
        Stem = stem;
        _snapshot = snapshot;
        _contents = contents;

        var definition = snapshot.ScreenDefinition
            ?? throw new InvalidDataException("A WinCCML screen package must contain a screen definition.");
        if (!definition.Children.TryGetValue(new YamlScalarNode("Screens"), out var node) ||
            node is not YamlMappingNode screens || screens.Children.Count != 1)
            throw new InvalidDataException("A standalone WinCCML package must contain exactly one screen.");

        var screen = screens.Children.Single();
        if (screen.Key is not YamlScalarNode { Value: string name } || string.IsNullOrWhiteSpace(name) ||
            screen.Value is not YamlMappingNode properties ||
            !properties.Children.TryGetValue(new YamlScalarNode("ObjectType"), out var type) ||
            type is not YamlScalarNode { Value: "HmiScreen" })
            throw new InvalidDataException("The WinCCML package requires a named HmiScreen definition.");

        ScreenName = name;
        TagReferences = new YamlDocument(properties).AllNodes.OfType<YamlMappingNode>()
            .SelectMany(mapping => mapping.Children)
            .Where(pair => pair.Key is YamlScalarNode { Value: "Tag" })
            .Select(pair => (pair.Value as YamlScalarNode)?.Value)
            .Where(tag => !string.IsNullOrWhiteSpace(tag)).Select(tag => tag!)
            .Distinct(StringComparer.Ordinal).OrderBy(tag => tag, StringComparer.Ordinal).ToArray();
    }

    internal string Stem { get; }
    internal string ScreenName { get; }
    internal IReadOnlyList<string> TagReferences { get; }
    internal IReadOnlyList<VciPackageFile> Files => _snapshot.Manifest;
    internal string Fingerprint => _snapshot.Fingerprint;

    internal static WinCcMlScreenPackage Read(string filePath, Action<string, bool>? requireFileAccess = null, bool captureBytes = false)
    {
        var file = new FileInfo(filePath);
        if (!file.Name.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Select the primary WinCCML file ending in '{Suffix}'.");
        requireFileAccess?.Invoke(file.FullName, false);

        var directory = file.Directory ?? throw new ArgumentException("The WinCCML file must have a parent directory.");
        for (var ancestor = directory; ancestor != null; ancestor = ancestor.Parent)
            VciObjectPackage.RejectReparsePoint(ancestor);

        string stem = file.Name.Substring(0, file.Name.Length - Suffix.Length);
        Dictionary<string, byte[]>? contents = captureBytes ? new(StringComparer.OrdinalIgnoreCase) : null;
        var snapshot = VciPackageSnapshot.Read(directory, stem, Kind, requireFileAccess: requireFileAccess,
            captureFile: contents == null ? null : contents.Add);
        return new WinCcMlScreenPackage(stem, snapshot, contents);
    }

    internal void Stage(DirectoryInfo directory)
    {
        if (_contents == null)
            throw new InvalidOperationException("The reviewed WinCCML bytes were not captured.");
        foreach (var file in _contents)
        {
            using var output = new FileStream(Path.Combine(directory.FullName, file.Key), FileMode.CreateNew);
            output.Write(file.Value, 0, file.Value.Length);
        }
    }

    internal IReadOnlyList<VciPackageFileChange> Compare(WinCcMlScreenPackage other) => _snapshot.Compare(other._snapshot);
}
