using OpenTiaToolkit.Core.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using YamlDotNet.RepresentationModel;

namespace OpenTiaToolkit.Core.Services;

internal static class VciObjectPackage
{
    internal static string RequireEmptyPackageDirectory(string workspaceRoot, string relativeDirectory, Action<string, bool>? requireFileAccess = null)
    {
        var directory = ResolvePackageDirectory(workspaceRoot, relativeDirectory, allowRoot: false);
        requireFileAccess?.Invoke(directory.FullName, true);
        if (directory.Exists && directory.EnumerateFileSystemInfos().Any())
            throw new IOException($"The VCI package directory must be empty: {directory.FullName}");
        return directory.FullName;
    }

    internal static DirectoryInfo ResolvePackageDirectory(string workspaceRoot, string relativeDirectory, bool allowRoot)
    {
        var root = new DirectoryInfo(workspaceRoot);
        if (!root.Exists)
            throw new DirectoryNotFoundException($"VCI workspace root was not found: {root.FullName}");
        for (var ancestor = root; ancestor != null; ancestor = ancestor.Parent)
            RejectReparsePoint(ancestor);
        if (allowRoot && relativeDirectory == ".")
            return root;
        var directory = root;
        foreach (var segment in relativeDirectory.Split('/', '\\'))
        {
            ValidatePackageSegment(segment);
            if (directory == root && string.Equals(segment, ".vci", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The VCI workspace metadata directory cannot contain a package.");
            directory = new DirectoryInfo(Path.Combine(directory.FullName, segment));
            if (directory.Exists || File.Exists(directory.FullName))
                RejectReparsePoint(directory);
        }
        return directory;
    }

    internal static void ValidatePackageSegment(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value != value.Trim() || value.EndsWith(".", StringComparison.Ordinal) ||
            value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || value.Contains("/") || value.Contains("\\"))
            throw new ArgumentException($"Invalid VCI package path component: '{value}'.");
    }

    internal static void RejectReparsePoint(FileSystemInfo entry)
    {
        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"VCI package path contains a reparse point: {entry.FullName}");
    }

    internal static IReadOnlyList<VciPackageFile> ReadPackageFiles(string packageDirectory)
    {
        var root = new DirectoryInfo(packageDirectory);
        return PackageManifest(root, EnumeratePackageFiles(root));
    }

    internal static IReadOnlyList<VciPackageFile> ReadExportPackage(string directory, string stem, string kind)
    {
        ValidatePackageSegment(stem);
        if (kind == "unified-screen" || kind == "unified-library-udt")
            ReadConnectPackage(directory, stem, kind == "unified-library-udt");

        var suffix = kind == "named-value-type" ? ".nvt" : VciPackageSnapshot.DefinitionSuffix(kind);
        var name = kind == "named-value-type" && stem.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? stem : stem + suffix;
        var files = ReadPackageFiles(directory);
        if (!files.Any(file => file.Bytes > 0 && string.Equals(file.RelativePath, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"The export must contain a nonempty '{name}' in the package directory.");
        return files;
    }

    internal static IReadOnlyList<VciPackageFile> ReadConnectPackage(string packageDirectory, string fileName, bool isLibraryUdt,
        Action<string, bool>? requireFileAccess = null)
    {
        ValidatePackageSegment(fileName);
        requireFileAccess?.Invoke(packageDirectory, false);
        var directory = new DirectoryInfo(packageDirectory);
        var suffix = isLibraryUdt ? ".def." : ".screen.";
        var prefix = fileName + suffix;
        var files = directory.EnumerateFiles().Where(file => file.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var file in files)
            requireFileAccess?.Invoke(file.FullName, false);
        FileInfo RequireFile(string name) => files.FirstOrDefault(file => string.Equals(file.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException($"Required VCI package file '{name}' was not found in '{directory.FullName}'.");

        var entryPoint = RequireFile(prefix + "hmi.yml");
        if (entryPoint.Length == 0)
            throw new InvalidOperationException($"The VCI package definition '{entryPoint.Name}' must be nonempty.");
        if (isLibraryUdt)
        {
            foreach (var suffixName in new[] { "hmi.libinfo", "hmi.libint" })
                if (RequireFile(prefix + suffixName).Length == 0)
                    throw new InvalidOperationException($"The VCI package companion '{prefix + suffixName}' must be nonempty.");
        }
        else
        {
            RejectReparsePoint(entryPoint);
            using var source = entryPoint.OpenText();
            var yaml = new YamlStream();
            yaml.Load(source);
            foreach (var companion in yaml.Documents.SelectMany(document => RequiredScreenCompanions(document, fileName)))
                RequireFile(companion);
        }
        return PackageManifest(directory, files);
    }

    internal static IEnumerable<string> RequiredScreenCompanions(YamlDocument document, string stem)
    {
        var nodes = document.AllNodes.ToArray();
        foreach (var pair in nodes.OfType<YamlMappingNode>().SelectMany(mapping => mapping.Children))
        {
            if (pair.Key is YamlScalarNode { Value: "ScriptFile" })
                yield return (pair.Value as YamlScalarNode)?.Value
                    ?? throw new InvalidOperationException("A Unified screen ScriptFile reference must be a file name.");
        }
        foreach (var library in new[] { "TextLibrary", "FontLibrary" })
            if (nodes.OfType<YamlScalarNode>().Any(scalar => scalar.Value?.StartsWith(library + ".", StringComparison.Ordinal) == true))
                yield return $"{stem}.screen.{library}.hmi.yml";
    }

    private static IReadOnlyList<VciPackageFile> PackageManifest(DirectoryInfo root, IEnumerable<FileInfo> files)
    {
        var prefixLength = root.FullName.TrimEnd(Path.DirectorySeparatorChar).Length + 1;
        return files.Select(file =>
        {
            RejectReparsePoint(file);
            using var stream = file.OpenRead();
            using var hash = SHA256.Create();
            return new VciPackageFile
            {
                RelativePath = file.FullName.Substring(prefixLength).Replace('\\', '/'),
                Bytes = stream.Length,
                Sha256 = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant()
            };
        }).OrderBy(file => file.RelativePath, StringComparer.Ordinal).ToArray();
    }

    private static IEnumerable<FileInfo> EnumeratePackageFiles(DirectoryInfo directory)
    {
        RejectReparsePoint(directory);
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            RejectReparsePoint(entry);
            if (entry is FileInfo file)
                yield return file;
            else if (entry is DirectoryInfo nested)
                foreach (var child in EnumeratePackageFiles(nested))
                    yield return child;
        }
    }
}
