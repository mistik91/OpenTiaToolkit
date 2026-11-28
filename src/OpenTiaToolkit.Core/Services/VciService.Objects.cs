using OpenTiaToolkit.Core.Models;
using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.UI.Screens;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.VersionControl;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Services;

public sealed partial class VciService
{
    public Task<VciObjectCapabilities> GetObjectCapabilitiesAsync(string workspaceName, VciObjectTarget target) =>
        Task.Run(() => InspectObject(workspaceName, target, out _, out _));

    public Task<VciObjectExport> ExportObjectAsync(string workspaceName, VciObjectTarget target, string relativeDirectory, string? fileName, string fileFormat) =>
        Task.Run(() =>
        {
            var capabilities = InspectObject(workspaceName, target, out var workspace, out var engineeringObject);
            if (!capabilities.CanExport || workspace == null || engineeringObject == null)
                throw new InvalidOperationException(capabilities.UnavailableReason);

            var format = capabilities.FileFormats.FirstOrDefault(candidate => string.Equals(candidate, fileFormat, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"VCI format '{fileFormat}' is unavailable for this object. Available formats: {string.Join(", ", capabilities.FileFormats)}.");
            var baseName = fileName ?? TiaReflectionHelper.GetName(engineeringObject) ?? string.Empty;
            ValidatePackageSegment(baseName);
            var workspaceRoot = workspace.RootPath.ToString();
            var packageDirectory = RequireEmptyPackageDirectory(workspaceRoot, relativeDirectory);
            var relative = WorkspaceDirectory(workspaceRoot, relativeDirectory);
            try
            {
                var mapping = workspace.ExportObject(engineeringObject, relative, baseName, format)
                    ?? throw new InvalidOperationException("Siemens did not return a mapping for the exported object.");
                var files = ReadPackageFiles(packageDirectory);
                if (files.Count == 0)
                    throw new InvalidOperationException("Siemens produced an empty export package.");
                return new VciObjectExport
                {
                    Target = capabilities.Target,
                    Mapping = ToMappingInfo(workspace, mapping),
                    PackageDirectory = packageDirectory,
                    Files = files
                };
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"VCI export did not complete. Inspect the target mapping and package directory '{packageDirectory}' before retrying. {ex.Message}", ex);
            }
        });

    private VciObjectCapabilities InspectObject(string workspaceName, VciObjectTarget target, out Workspace? workspace, out HmiScreen? engineeringObject)
    {
        if (!string.Equals(target.ObjectKind, "unified-screen", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("object-kind must be unified-screen.");

        var release = TiaPortalAssemblyResolver.GetPortalRelease();
        var result = new VciObjectCapabilities
        {
            Target = target,
            WorkspaceName = workspaceName,
            PortalRelease = release?.ToString(2),
            OpennessAssemblyVersion = typeof(TiaPortal).Assembly.GetName().Version?.ToString()
        };
        workspace = null;
        engineeringObject = null;
        if (release == null || release.Major != 21 || release.Minor < 1)
        {
            result.UnavailableReason = "Unified screen VCI export requires TIA Portal V21.1 or a later V21-line release.";
            return result;
        }

        workspace = RequireWorkspace(workspaceName);
        result.WorkspaceName = workspace.Name;
        var project = _portalService.Project ?? throw new InvalidOperationException("No project is currently open.");
        var hmis = ProjectDeviceEnumerator.EnumerateDevices(project)
            .SelectMany(device => EnumerateHmiSoftware(device.DeviceItems)).Distinct().ToArray();
        engineeringObject = RequireUnifiedScreen(target, hmis);
        result.FileFormats = workspace.GetSupportedFileFormats(engineeringObject).ToList();
        if (result.FileFormats.Count == 0)
        {
            result.UnavailableReason = "Siemens reports no VCI formats for the target in this workspace.";
            return result;
        }
        var screenName = engineeringObject.Name;
        // V21.1 does not expose the parent or identifier of a mapped screen through Openness.
        // The s7tl alarm mapping has an opaque engineering object in both V21.1 API profiles.
        var candidates = workspace.MappedObjects
            .Where(mapping => !string.Equals(mapping.FileFormat, "s7tl", StringComparison.OrdinalIgnoreCase))
            .Where(mapping => mapping.EngineeringObject is HmiScreen screen &&
                string.Equals(screen.Name, screenName, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        if (candidates.Length == 0)
        {
            result.CanExport = true;
            return result;
        }

        var screensWithThatName = hmis.SelectMany(V21HmiScreenInventory.ListScreenPaths)
            .Where(path => string.Equals(path.Substring(path.LastIndexOf('/') + 1), screenName, StringComparison.OrdinalIgnoreCase))
            .Take(2).Count();
        if (candidates.Length == 1 && screensWithThatName == 1)
        {
            result.Mapping = ToMappingInfo(workspace, candidates[0]);
            result.UnavailableReason = "The target already has a mapping in this workspace.";
        }
        else
        {
            result.UnavailableReason = $"An existing VCI mapping uses the screen name '{screenName}', which cannot be identified unambiguously through Openness. Review the workspace mapping in TIA Portal before retrying.";
        }
        return result;
    }

    private static HmiScreen RequireUnifiedScreen(VciObjectTarget target, IReadOnlyList<HmiSoftware> hmis)
    {
        var matched = hmis
            .Where(software => string.Equals(software.Name, target.HmiName, StringComparison.OrdinalIgnoreCase))
            .Take(2)
            .ToArray();
        if (matched.Length != 1)
            throw new InvalidOperationException(matched.Length == 0
                ? $"Unified HMI software '{target.HmiName}' was not found."
                : $"Unified HMI software name '{target.HmiName}' is ambiguous.");
        var path = V21HmiScreenInventory.NormalizeScreenPath(target.ScreenPath).Split('/');
        var screen = path.Length == 1
            ? matched[0].Screens.Find(path[0])
            : V21HmiScreenInventory.FindGroup(matched[0], path.Take(path.Length - 1))?.Screens.Find(path[path.Length - 1]);
        return screen ?? throw new InvalidOperationException($"Screen path '{target.ScreenPath}' was not found in Unified HMI '{target.HmiName}'.");
    }

    private static IEnumerable<HmiSoftware> EnumerateHmiSoftware(IEnumerable<DeviceItem> items)
    {
        foreach (var item in items)
        {
            if (item.GetService<SoftwareContainer>()?.Software is HmiSoftware software)
                yield return software;
            foreach (var nested in EnumerateHmiSoftware(item.DeviceItems))
                yield return nested;
        }
    }

    internal static string RequireEmptyPackageDirectory(string workspaceRoot, string relativeDirectory)
    {
        var root = new DirectoryInfo(workspaceRoot);
        if (!root.Exists)
            throw new DirectoryNotFoundException($"VCI workspace root was not found: {root.FullName}");
        for (var ancestor = root; ancestor != null; ancestor = ancestor.Parent)
            RejectReparsePoint(ancestor);
        var directory = root;
        foreach (var segment in relativeDirectory.Split('/', '\\'))
        {
            ValidatePackageSegment(segment);
            if (directory == root && string.Equals(segment, ".vci", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The VCI workspace metadata directory cannot contain an export package.");
            directory = new DirectoryInfo(Path.Combine(directory.FullName, segment));
            if (directory.Exists || File.Exists(directory.FullName))
                RejectReparsePoint(directory);
        }
        if (directory.Exists && directory.EnumerateFileSystemInfos().Any())
            throw new IOException($"The VCI package directory must be empty: {directory.FullName}");
        return directory.FullName;
    }

    private static void ValidatePackageSegment(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value != value.Trim() || value.EndsWith(".", StringComparison.Ordinal) ||
            value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || value.Contains("/") || value.Contains("\\"))
            throw new ArgumentException($"Invalid VCI package path component: '{value}'.");
    }

    private static void RejectReparsePoint(FileSystemInfo entry)
    {
        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"VCI package path contains a reparse point: {entry.FullName}");
    }

    private static IReadOnlyList<VciPackageFile> ReadPackageFiles(string packageDirectory)
    {
        var root = new DirectoryInfo(packageDirectory);
        var prefixLength = root.FullName.Length + 1;
        return EnumeratePackageFiles(root).Select(file =>
        {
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
