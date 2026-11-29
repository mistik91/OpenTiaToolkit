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
    internal static string RequireEmptyPackageDirectory(string workspaceRoot, string relativeDirectory)
    {
        var directory = ResolvePackageDirectory(workspaceRoot, relativeDirectory, allowRoot: false);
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

    internal static IReadOnlyList<VciPackageFile> ReadConnectPackage(string packageDirectory, string fileName, bool isLibraryUdt)
    {
        ValidatePackageSegment(fileName);
        var directory = new DirectoryInfo(packageDirectory);
        var suffix = isLibraryUdt ? ".def." : ".screen.";
        var prefix = fileName + suffix;
        var files = directory.EnumerateFiles().Where(file => file.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray();
        FileInfo RequireFile(string name) => files.FirstOrDefault(file => string.Equals(file.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException($"Required VCI package file '{name}' was not found in '{directory.FullName}'.");

        var entryPoint = RequireFile(prefix + "hmi.yml");
        if (isLibraryUdt)
        {
            RequireFile(prefix + "hmi.libinfo");
            RequireFile(prefix + "hmi.libint");
        }
        else
        {
            RejectReparsePoint(entryPoint);
            using var source = entryPoint.OpenText();
            var yaml = new YamlStream();
            yaml.Load(source);
            foreach (var script in yaml.Documents.SelectMany(RequiredScripts))
                RequireFile(script);
        }
        return PackageManifest(directory, files);
    }

    internal static IEnumerable<string> RequiredScripts(YamlDocument document) => document.AllNodes
        .OfType<YamlMappingNode>().SelectMany(mapping => mapping.Children)
        .Where(pair => pair.Key is YamlScalarNode { Value: "ScriptFile" })
        .Select(pair => (pair.Value as YamlScalarNode)?.Value
            ?? throw new InvalidOperationException("A Unified screen ScriptFile reference must be a file name."));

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
