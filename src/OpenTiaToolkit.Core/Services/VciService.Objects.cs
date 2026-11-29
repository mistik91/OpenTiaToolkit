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
using Siemens.Engineering.Library.Types;
using Siemens.Engineering.VersionControl;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static OpenTiaToolkit.Core.Services.VciObjectPackage;

namespace OpenTiaToolkit.Core.Services;

public sealed partial class VciService
{
    private const string UnifiedLibraryUdt = "unified-library-udt";
    internal const string ObjectPortalRequirement = "VCI object capabilities require TIA Portal V21.1 or a later V21-line release.";

    public Task<VciNamedValueSyncResult> SyncNamedValueAsync(string workspaceName, VciObjectTarget target, bool dryRun, string? previewSha256) =>
        new VciNamedValueSyncWorkflow(_sessionContext, ResolveSynchronizationTarget).SyncAsync(workspaceName, target, dryRun, previewSha256);

    public Task<VciPackageSyncResult> SyncPackageAsync(string workspaceName, VciObjectTarget target, string? mappingPath, bool dryRun, string? previewSha256) =>
        new VciPackageSyncWorkflow(_sessionContext, ResolveSynchronizationTarget).SyncAsync(workspaceName, target, mappingPath, dryRun, previewSha256);

    private (VciObjectCapabilities, Workspace?, IEngineeringObject?, MappedObject?) ResolveSynchronizationTarget(string name, VciObjectTarget target)
    {
        var capabilities = InspectObject(name, target, out var workspace, out var engineeringObject, out var mapping);
        return (capabilities, workspace, engineeringObject, mapping);
    }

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
                var files = target.LibraryTypePath == null ? ReadPackageFiles(packageDirectory)
                    : ReadConnectPackage(packageDirectory, baseName, isLibraryUdt: true);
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

    public Task<VciObjectExport> ConnectObjectAsync(string workspaceName, VciObjectTarget target, string relativeDirectory, string fileName, string fileFormat) =>
        Task.Run(() =>
        {
            var kind = ValidateTarget(target);
            if (!SupportsObjectConnect(kind) || !SameName(fileFormat, "SimaticSD"))
                throw new ArgumentException("Existing package connection supports SimaticSD Unified screens and project-library HMI UDTs.");
            if (!SupportsVciObjects(TiaPortalAssemblyResolver.GetPortalRelease()))
                throw new InvalidOperationException(ObjectPortalRequirement);

            var portal = _sessionContext.Portal ?? throw new InvalidOperationException("No TIA Portal is currently connected.");
            using var access = portal.ExclusiveAccess("Connect an existing VCI package");
            var capabilities = InspectObject(workspaceName, target, out var workspace, out var engineeringObject, out _);
            if (!capabilities.CanConnect || workspace == null || engineeringObject == null)
                throw new InvalidOperationException(capabilities.UnavailableReason ?? "Siemens does not support SimaticSD for this target.");

            var workspaceRoot = workspace.RootPath.ToString();
            var directory = ResolvePackageDirectory(workspaceRoot, relativeDirectory, allowRoot: true);
            var files = ReadConnectPackage(directory.FullName, fileName, kind == UnifiedLibraryUdt);
            if (workspace.MappedObjects.Any(existing => SameName(existing.DirectoryPath?.FullName, directory.FullName) &&
                SameName(existing.FileNameWithoutExtension, fileName)))
                throw new InvalidOperationException("The package path is already used by a mapping in this workspace.");

            var format = capabilities.FileFormats.First(candidate => SameName(candidate, "SimaticSD"));
            var mapping = workspace.ConnectObject(engineeringObject, WorkspaceDirectory(workspaceRoot, relativeDirectory), fileName, format)
                ?? throw new InvalidOperationException("Siemens did not return a mapping for the package. Inspect the workspace before retrying.");
            try
            {
                var state = mapping.GetStatus().CompareState.ToString();
                if (!IsEqual(state))
                    throw new InvalidOperationException($"Siemens reported {state}. The package must be complete and match the project before connecting.");
                var info = ToMappingInfo(workspace, mapping, engineeringObject);
                info.Status = state;
                return new VciObjectExport { Target = target, Mapping = info, PackageDirectory = directory.FullName, Files = files };
            }
            catch (Exception ex)
            {
                try
                {
                    mapping.Delete();
                }
                catch (Exception cleanup)
                {
                    throw new InvalidOperationException("Connection verification failed and the new mapping could not be removed. Inspect the workspace before retrying.",
                        new AggregateException(ex, cleanup));
                }
                throw;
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
        if (!SupportsVciObjects(release))
        {
            result.UnavailableReason = ObjectPortalRequirement;
            return result;
        }

        workspace = RequireWorkspace(workspaceName);
        result.WorkspaceName = workspace.Name;
        var project = _portalService.Project ?? throw new InvalidOperationException("No project is currently open.");
        var software = kind == UnifiedLibraryUdt ? Array.Empty<Software>() : ProjectSoftware(project);
        engineeringObject = kind == UnifiedLibraryUdt
            ? ResolveLibraryUdt(project.ProjectLibrary.TypeFolder, target.LibraryTypePath!)
            : ResolveObject(target, kind, software);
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
            result.CanConnect = SupportsObjectConnect(kind) && result.FileFormats.Any(format => SameName(format, "SimaticSD"));
            return result;
        }

        // Siemens may return an object with a different proxy identity and no usable owner.
        var names = kind == UnifiedLibraryUdt
            ? LibraryUdts(project.ProjectLibrary.TypeFolder).Select(typeObject => typeObject.Name)
            : NamesForKind(software, kind);
        var matchingTargets = names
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
        if (kind != UnifiedLibraryUdt && target.LibraryTypePath != null)
            throw new ArgumentException("library-type-path is only valid for unified-library-udt.");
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
        else if (kind == UnifiedLibraryUdt)
        {
            if (target.HmiName != null || target.ScreenPath != null || target.TablePath != null ||
                target.PlcName != null || target.UnitName != null || target.DocumentPath != null || target.TextListName != null)
                throw new ArgumentException("Unified HMI library UDTs take only library-type-path.");
            var path = Required(target.LibraryTypePath, "library-type-path");
            if (!HmiTagTablePath.IsValid(path) || path.Contains("\\") || path.Split('/').Any(segment => segment == "." || segment == ".."))
                throw new ArgumentException("Specify a slash-delimited library-type-path relative to the project library Types folder.");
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
            throw new ArgumentException("object-kind must be unified-screen, unified-tag-table, unified-library-udt, named-value-type, or plc-user-alarm-text-list.");
        }
        return kind;
    }

    private static LibraryType ResolveLibraryUdt(LibraryTypeFolder folder, string path)
    {
        var segments = path.Split('/');
        foreach (var segment in segments.Take(segments.Length - 1))
            folder = RequireOne(folder.Folders.Where(child => SameName(child.Name, segment)), "project library type folder", segment);
        return RequireOne(folder.Types.Where(type => IsLibraryUdt(type) && SameName(type.Name, segments.Last())), "Unified HMI library UDT", path);
    }

    private static IEnumerable<LibraryType> LibraryUdts(LibraryTypeFolder folder) =>
        folder.Types.Where(IsLibraryUdt).Concat(folder.Folders.SelectMany(LibraryUdts));

    // The concrete type belongs to the optional WinCC assembly.
    private static bool IsLibraryUdt(LibraryType type) =>
        type.GetType().FullName == "Siemens.Engineering.Hmi.Tag.HmiUdtLibraryType";

    private static bool SupportsObjectConnect(string kind) => kind == "unified-screen" || kind == UnifiedLibraryUdt;

    internal static bool SupportsVciObjects(Version? release) => release != null && release.Major == 21 && release.Minor >= 1;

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
}
