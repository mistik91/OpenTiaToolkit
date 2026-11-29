using OpenTiaToolkit.Core.Models;
using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.UI.Screens;
using Siemens.Engineering.HmiUnified.HmiTags;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Types;
using Siemens.Engineering.SW.Units;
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
    public Task<VciNamedValueSyncResult> SyncNamedValueAsync(string workspaceName, VciObjectTarget target, bool dryRun, string? previewSha256) =>
        new VciNamedValueSyncWorkflow(_sessionContext, (name, selected) =>
        {
            var capability = InspectObject(name, selected, out var workspace, out var engineeringObject, out var mapping);
            return (capability, workspace, engineeringObject, mapping);
        }).SyncAsync(workspaceName, target, dryRun, previewSha256);

    public Task<VciObjectCapabilities> GetObjectCapabilitiesAsync(string workspaceName, VciObjectTarget target) =>
        Task.Run(() => InspectObject(workspaceName, target, out _, out _, out _));

    public Task<VciObjectExport> ExportObjectAsync(string workspaceName, VciObjectTarget target, string relativeDirectory, string? fileName, string fileFormat) =>
        Task.Run(() =>
        {
            var capabilities = InspectObject(workspaceName, target, out var workspace, out var engineeringObject, out _);
            if (!capabilities.CanExport || workspace == null || engineeringObject == null)
                throw new InvalidOperationException(capabilities.UnavailableReason);

            var format = capabilities.FileFormats.FirstOrDefault(candidate => string.Equals(candidate, fileFormat, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"VCI format '{fileFormat}' is unavailable for this object. Available formats: {string.Join(", ", capabilities.FileFormats)}.");
            var baseName = fileName ?? TiaReflectionHelper.GetName(engineeringObject) ?? string.Empty;
            if (engineeringObject is PlcDocument && !baseName.EndsWith(".nvt", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The Named Value Type export file name must end in .nvt.");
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
                    Mapping = ToMappingInfo(workspace, mapping, engineeringObject),
                    PackageDirectory = packageDirectory,
                    Files = files
                };
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"VCI export did not complete. Inspect the target mapping and package directory '{packageDirectory}' before retrying. {ex.Message}", ex);
            }
        });

    private VciObjectCapabilities InspectObject(string workspaceName, VciObjectTarget target, out Workspace? workspace, out IEngineeringObject? engineeringObject, out MappedObject? existingMapping)
    {
        var kind = ValidateTarget(target);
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
        existingMapping = null;
        if (release == null || release.Major != 21 || release.Minor < 1)
        {
            result.UnavailableReason = "VCI object export requires TIA Portal V21.1 or a later V21-line release.";
            return result;
        }

        workspace = RequireWorkspace(workspaceName);
        result.WorkspaceName = workspace.Name;
        var project = _portalService.Project ?? throw new InvalidOperationException("No project is currently open.");
        var software = ProjectSoftware(project);
        engineeringObject = ResolveObject(target, kind, software);
        result.FileFormats = workspace.GetSupportedFileFormats(engineeringObject).ToList();
        if (result.FileFormats.Count == 0)
        {
            result.UnavailableReason = "Siemens reports no VCI formats for the target in this workspace.";
            return result;
        }

        if (kind == "plc-user-alarm-text-list")
        {
            // Find and EngineeringObject cannot identify an s7tl target. Find can also
            // fail for unrelated mappings in the same workspace.
            result.MappingIdentityUnavailable = workspace.MappedObjects.Any(mapping => IsAlarmMapping(mapping.FileFormat));
            result.CanExport = workspace.MappedObjects.Count == 0;
            if (!result.CanExport)
                result.UnavailableReason = result.MappingIdentityUnavailable
                    ? "The workspace already contains an alarm mapping whose target identity Siemens does not expose."
                    : "Export a PLC user alarm text list into an empty dedicated VCI workspace. An alarm mapping can prevent Siemens from looking up other mappings in that workspace.";
            return result;
        }

        var objectName = TiaReflectionHelper.GetName(engineeringObject);
        var type = engineeringObject.GetType();
        var candidates = workspace.MappedObjects
            .Where(mapping => !IsAlarmMapping(mapping.FileFormat))
            .Where(mapping => mapping.EngineeringObject is IEngineeringObject mapped &&
                mapped.GetType() == type && SameName(TiaReflectionHelper.GetName(mapped), objectName))
            .Take(2).ToArray();
        if (candidates.Length == 0)
        {
            result.CanExport = true;
            return result;
        }

        // Siemens may return an object with a different proxy identity and no usable owner.
        var matchingTargets = NamesForKind(software, kind)
            .Where(name => SameName(name, objectName)).Take(2).Count();
        if (candidates.Length == 1 && matchingTargets == 1)
        {
            existingMapping = candidates[0];
            result.Mapping = ToMappingInfo(workspace, existingMapping);
            result.UnavailableReason = "The target already has a mapping in this workspace.";
        }
        else
        {
            result.MappingIdentityUnavailable = true;
            result.UnavailableReason = $"An existing VCI mapping uses the object name '{objectName}', which cannot be identified unambiguously through Openness. Review the workspace mapping in TIA Portal before retrying.";
        }
        return result;
    }

    internal static string ValidateTarget(VciObjectTarget target)
    {
        var kind = target.ObjectKind.ToLowerInvariant();
        var hmi = kind == "unified-screen" || kind == "unified-tag-table";
        if (hmi)
        {
            if (target.PlcName != null || target.UnitName != null || target.DocumentPath != null || target.TextListName != null)
                throw new ArgumentException("Unified targets take HMI arguments only.");
            Required(target.HmiName, "hmi-name");
            if (kind == "unified-screen" && target.TablePath == null)
                Required(target.ScreenPath, "screen-path");
            else if (kind == "unified-tag-table" && target.ScreenPath == null)
                Required(target.TablePath, "table-path");
            else
                throw new ArgumentException("Provide only the path for the specified Unified object kind.");
        }
        else if (kind == "named-value-type" || kind == "plc-user-alarm-text-list")
        {
            if (target.HmiName != null || target.ScreenPath != null || target.TablePath != null)
                throw new ArgumentException("PLC targets take PLC arguments only.");
            Required(target.PlcName, "plc-name");
            if (kind == "named-value-type")
            {
                Required(target.UnitName, "unit-name");
                var path = Required(target.DocumentPath, "document-path");
                if (!HmiTagTablePath.IsValid(path) || !path.EndsWith(".nvt", StringComparison.OrdinalIgnoreCase) || target.TextListName != null)
                    throw new ArgumentException("Specify a slash-delimited .nvt document-path for the Named Value Type.");
            }
            else
            {
                Required(target.TextListName, "text-list-name");
                if (target.DocumentPath != null)
                    throw new ArgumentException("Alarm text lists take text-list-name.");
            }
        }
        else
        {
            throw new ArgumentException("object-kind must be unified-screen, unified-tag-table, named-value-type, or plc-user-alarm-text-list.");
        }
        return kind;
    }

    private static IEngineeringObject ResolveObject(VciObjectTarget target, string kind, IReadOnlyList<Software> software)
    {
        if (kind == "unified-screen" || kind == "unified-tag-table")
        {
            var hmi = RequireOne(software.OfType<HmiSoftware>().Where(item => SameName(item.Name, target.HmiName)), "Unified HMI software", target.HmiName!);
            if (kind == "unified-tag-table")
            {
                var tables = HmiTagTablePath.Resolve(hmi, target.TablePath!, out var name);
                return tables.Find(name) ?? throw new InvalidOperationException($"HMI tag table '{target.TablePath}' was not found.");
            }
            var path = V21HmiScreenInventory.NormalizeScreenPath(target.ScreenPath).Split('/');
            var screen = path.Length == 1
                ? hmi.Screens.Find(path[0])
                : V21HmiScreenInventory.FindGroup(hmi, path.Take(path.Length - 1))?.Screens.Find(path[path.Length - 1]);
            return screen ?? throw new InvalidOperationException($"Screen path '{target.ScreenPath}' was not found in Unified HMI '{target.HmiName}'.");
        }

        var plc = RequireOne(software.OfType<PlcSoftware>().Where(item => SameName(item.Name, target.PlcName)), "PLC software", target.PlcName!);
        var unit = target.UnitName == null ? null : RequireOne(
            Units(plc).Where(item => SameName(item.Name, target.UnitName)), "software unit", target.UnitName);
        if (kind == "plc-user-alarm-text-list")
        {
            var alarms = unit == null ? plc.PlcAlarmTextlistGroup : unit.PlcAlarmTextlistGroup;
            return RequireOne(alarms.PlcAlarmUserTextlists.Where(list => SameName(list.Name, target.TextListName)), "PLC user alarm text list", target.TextListName!);
        }

        var documents = ResolveNamedValueDocuments(unit!, target.DocumentPath!);
        var documentName = target.DocumentPath!.Split('/').Last();
        return RequireOne(documents.Where(document => SameName(document.Name, documentName)), "Named Value Type document", target.DocumentPath!);
    }

    internal static PlcDocumentComposition ResolveNamedValueDocuments(PlcUnit unit, string path)
    {
        var documentPath = path.Split('/');
        PlcTypeGroup typeGroup = unit.TypeGroup;
        foreach (var segment in documentPath.Take(documentPath.Length - 1))
            typeGroup = RequireOne(typeGroup.Groups.Where(group => SameName(group.Name, segment)), "PLC type group", segment);
        return typeGroup.Documents;
    }

    internal static Software[] ProjectSoftware(ProjectBase project) => ProjectDeviceEnumerator.EnumerateDevices(project)
        .SelectMany(device => EnumerateSoftware(device.DeviceItems)).Distinct().ToArray();

    private static IEnumerable<string> NamesForKind(IEnumerable<Software> software, string kind)
    {
        if (kind == "unified-screen")
            return software.OfType<HmiSoftware>().SelectMany(V21HmiScreenInventory.ListScreenPaths)
                .Select(path => path.Substring(path.LastIndexOf('/') + 1));
        if (kind == "unified-tag-table")
            return software.OfType<HmiSoftware>().SelectMany(hmi =>
                hmi.TagTables.Concat(hmi.TagTableGroups.SelectMany(TagTables))).Select(table => table.Name);
        return software.OfType<PlcSoftware>().SelectMany(plc =>
            Documents(plc.TypeGroup).Concat(Units(plc).SelectMany(unit => Documents(unit.TypeGroup))))
            .Select(document => document.Name);
    }

    internal static IEnumerable<PlcUnit> Units(PlcSoftware plc) =>
        plc.GetService<PlcUnitProvider>()?.UnitGroup.Units.AsEnumerable() ?? Enumerable.Empty<PlcUnit>();

    private static IEnumerable<PlcDocument> Documents(PlcTypeGroup group) =>
        group.Documents.Concat(group.Groups.SelectMany(Documents));

    private static IEnumerable<HmiTagTable> TagTables(HmiTagTableGroup group) =>
        group.TagTables.Concat(group.Groups.SelectMany(TagTables));

    private static IEnumerable<Software> EnumerateSoftware(IEnumerable<DeviceItem> items)
    {
        foreach (var item in items)
        {
            var software = item.GetService<SoftwareContainer>()?.Software;
            if (software is HmiSoftware || software is PlcSoftware)
                yield return software;
            foreach (var nested in EnumerateSoftware(item.DeviceItems))
                yield return nested;
        }
    }

    internal static T RequireOne<T>(IEnumerable<T> candidates, string kind, string target)
    {
        var matches = candidates.Take(2).ToArray();
        if (matches.Length == 1)
            return matches[0];
        throw new InvalidOperationException(matches.Length == 0
            ? $"The {kind} '{target}' was not found."
            : $"The {kind} '{target}' is ambiguous.");
    }

    private static string Required(string? value, string parameterName) =>
        string.IsNullOrWhiteSpace(value) ? throw new ArgumentException($"Missing required parameter: {parameterName}") : value!;

    internal static bool SameName(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static bool IsAlarmMapping(string? format) => SameName(format, "s7tl");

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
