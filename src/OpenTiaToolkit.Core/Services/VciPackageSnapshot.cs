using OpenTiaToolkit.Core.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using YamlDotNet.RepresentationModel;
using static OpenTiaToolkit.Core.Services.VciObjectPackage;

namespace OpenTiaToolkit.Core.Services;

internal sealed class VciPackageSnapshot
{
    private const long MaximumPackageBytes = 32 * 1024 * 1024;
    private readonly Dictionary<string, (string Bytes, string Content)> _files = new(StringComparer.OrdinalIgnoreCase);
    internal string Fingerprint => Digest(_files.Keys.OrderBy(name => name, StringComparer.Ordinal)
        .Select(name => new { Name = name, Sha256 = _files[name].Bytes }));
    internal YamlMappingNode? Alarm { get; private set; }

    internal static VciPackageSnapshot Read(DirectoryInfo directory, string stem, string kind, ICollection<FileStream>? heldFiles = null)
    {
        ValidatePackageSegment(stem);
        var required = stem + DefinitionSuffix(kind);
        var result = new VciPackageSnapshot();
        var companions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (kind == "unified-library-udt")
        {
            companions.Add(stem + ".def.hmi.libinfo");
            companions.Add(stem + ".def.hmi.libint");
        }
        long bytes = 0;
        foreach (var file in directory.EnumerateFiles().Where(file => IsPackageFile(file.Name, stem, kind)))
        {
            RejectReparsePoint(file);
            var input = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                bytes += input.Length;
                if (bytes > MaximumPackageBytes)
                    throw new IOException("The VCI sync package exceeds 32 MiB.");
                using var buffer = new MemoryStream();
                input.CopyTo(buffer);
                var data = buffer.ToArray();
                var hash = PlcWorkflowPrimitives.Hash(data);
                var content = hash;
                if (file.Name.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) || kind == "plc-user-alarm-text-list")
                {
                    var yaml = Parse(data);
                    content = CanonicalHash(yaml);
                    if (kind == "plc-user-alarm-text-list")
                        result.Alarm = yaml as YamlMappingNode ?? throw new InvalidOperationException("The alarm package must contain a YAML mapping.");
                    if (kind == "unified-screen" && string.Equals(file.Name, required, StringComparison.OrdinalIgnoreCase))
                        companions.UnionWith(RequiredScripts(new YamlDocument(yaml)));
                }
                result._files.Add(file.Name, (hash, content));
                heldFiles?.Add(input);
            }
            finally
            {
                if (heldFiles == null || !heldFiles.Contains(input))
                    input.Dispose();
            }
        }
        if (!result._files.ContainsKey(required))
            throw new FileNotFoundException($"Required VCI input '{required}' was not found in '{directory.FullName}'.");
        foreach (var companion in companions)
            if (!result._files.ContainsKey(companion))
                throw new FileNotFoundException($"Required VCI companion '{companion}' was not found in '{directory.FullName}'.");
        return result;
    }

    internal string DefinitionHash(string stem, string kind) => _files[stem + DefinitionSuffix(kind)].Content;

    internal IReadOnlyList<VciPackageFileChange> Compare(VciPackageSnapshot source) =>
        _files.Keys.Union(source._files.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.Ordinal)
            .Where(name => FileHash(name).Content != source.FileHash(name).Content)
            .Select(name => new VciPackageFileChange
            {
                RelativePath = name, ProjectSha256 = FileHash(name).Bytes, WorkspaceSha256 = source.FileHash(name).Bytes
            }).ToArray();

    private (string? Bytes, string? Content) FileHash(string name) => _files.TryGetValue(name, out var file) ? file : (null, null);

    internal static string DefinitionSuffix(string kind) => kind switch
    {
        "unified-screen" => ".screen.hmi.yml",
        "unified-library-udt" => ".def.hmi.yml",
        "plc-user-alarm-text-list" => ".s7tl",
        _ => ".hmi.yml"
    };

    internal static string ReadDefinitionHash(FileInfo definition)
    {
        RejectReparsePoint(definition);
        if (definition.Length > MaximumPackageBytes)
            throw new IOException("The VCI definition exceeds 32 MiB.");
        return CanonicalHash(Parse(File.ReadAllBytes(definition.FullName)));
    }

    internal static void CheckAlarmEdits(YamlMappingNode baseline, YamlMappingNode next)
    {
        if (!baseline.Children.TryGetValue(new YamlScalarNode("entries"), out var original) || original is not YamlSequenceNode rows ||
            !next.Children.TryGetValue(new YamlScalarNode("entries"), out var edited) || edited is not YamlSequenceNode after ||
            rows.Children.Count != after.Children.Count)
            throw new InvalidOperationException("Alarm sync requires the existing list with the same entry ranges.");
        var translations = new YamlScalarNode("entry");
        for (var index = 0; index < rows.Children.Count; index++)
        {
            if (rows.Children[index] is not YamlMappingNode row || after.Children[index] is not YamlMappingNode changed ||
                !row.Children.TryGetValue(translations, out var oldText) || oldText is not YamlMappingNode oldLanguages ||
                !changed.Children.TryGetValue(translations, out var newText) || newText is not YamlMappingNode newLanguages ||
                oldLanguages.Children.Count != newLanguages.Children.Count ||
                !oldLanguages.Children.Keys.All(key => newLanguages.Children.TryGetValue(key, out var value) && value is YamlScalarNode))
                throw new InvalidOperationException("Alarm sync permits edits to text in existing entry languages.");
            changed.Children[translations] = oldLanguages;
        }
        if (CanonicalHash(baseline) != CanonicalHash(next))
            throw new InvalidOperationException("Alarm sync requires the same list identity, metadata and entry ranges as the exact project list.");
    }

    private static bool IsPackageFile(string name, string stem, string kind) => kind switch
    {
        "unified-screen" => name.StartsWith(stem + ".screen.", StringComparison.OrdinalIgnoreCase),
        "unified-library-udt" => name.StartsWith(stem + ".def.", StringComparison.OrdinalIgnoreCase),
        _ => string.Equals(name, stem + DefinitionSuffix(kind), StringComparison.OrdinalIgnoreCase)
    };

    private static YamlNode Parse(byte[] bytes)
    {
        var parser = new YamlStream();
        using var input = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
        parser.Load(input);
        return parser.Documents.Single().RootNode;
    }

    private static string Digest(object value) => PlcWorkflowPrimitives.Hash(JsonSerializer.SerializeToUtf8Bytes(value));

    private static string CanonicalHash(YamlNode root)
    {
        using var hash = SHA256.Create();
        using var stream = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        var remaining = 3_000_000;
        void WriteNode(YamlNode node, int depth)
        {
            if (depth > 64 || --remaining < 0)
                throw new InvalidOperationException("VCI package YAML exceeds the supported structural limits.");
            writer.Write(node.Tag.ToString());
            switch (node)
            {
                case YamlScalarNode scalar:
                    writer.Write((byte)0);
                    writer.Write(scalar.Value != null);
                    if (scalar.Value != null)
                        writer.Write(scalar.Value);
                    break;
                case YamlSequenceNode sequence:
                    writer.Write((byte)1);
                    writer.Write(sequence.Children.Count);
                    foreach (var child in sequence.Children)
                        WriteNode(child, depth + 1);
                    break;
                case YamlMappingNode mapping:
                    writer.Write((byte)2);
                    writer.Write(mapping.Children.Count);
                    var fields = mapping.Children.Select(pair => (Key: pair.Key as YamlScalarNode
                        ?? throw new InvalidOperationException("VCI YAML field names must be scalars."), pair.Value));
                    foreach (var field in fields.OrderBy(pair => pair.Key.Value, StringComparer.Ordinal).ThenBy(pair => pair.Key.Tag.ToString(), StringComparer.Ordinal))
                    {
                        WriteNode(field.Key, depth + 1);
                        WriteNode(field.Value, depth + 1);
                    }
                    break;
                default:
                    throw new InvalidOperationException("Unsupported YAML node in the VCI package.");
            }
        }
        WriteNode(root, 0);
        writer.Flush();
        stream.FlushFinalBlock();
        return BitConverter.ToString(hash.Hash).Replace("-", string.Empty).ToLowerInvariant();
    }
}
