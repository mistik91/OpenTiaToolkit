using OpenTiaToolkit.Core.Models;
using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using Siemens.Engineering;
using Siemens.Engineering.VersionControl;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Services
{
    /// <summary>
    /// Implements project-level VCI workflows while resolving PLC objects from the selected PLC.
    /// </summary>
    public sealed partial class VciService : IVciService
    {
        private readonly IPortalService _portalService;
        private readonly IPlcService _plcService;
        private readonly EngineeringSessionContext _sessionContext;
        private readonly ILogger<VciService>? _logger;

        internal VciService(
            IPortalService portalService,
            IPlcService plcService,
            EngineeringSessionContext sessionContext,
            ILogger<VciService>? logger = null)
        {
            _portalService = portalService ?? throw new ArgumentNullException(nameof(portalService));
            _plcService = plcService ?? throw new ArgumentNullException(nameof(plcService));
            _sessionContext = sessionContext ?? throw new ArgumentNullException(nameof(sessionContext));
            _logger = logger;
        }

        public Task<IReadOnlyList<VciWorkspaceInfo>> ListWorkspacesAsync()
        {
            return Task.Run<IReadOnlyList<VciWorkspaceInfo>>(() =>
                GetVci().WorkspaceGroup.Workspaces.Select(ToWorkspaceInfo).ToList());
        }

        public Task<VciWorkspaceInfo?> GetWorkspaceAsync(string workspaceName)
        {
            return Task.Run(() =>
            {
                var workspace = FindWorkspace(workspaceName);
                return workspace == null ? null : ToWorkspaceInfo(workspace);
            });
        }

        public Task<VciWorkspaceInfo> CreateWorkspaceAsync(string workspaceName, string rootPath, string? workspaceLanguage = null)
        {
            return Task.Run(() =>
            {
                if (string.IsNullOrWhiteSpace(workspaceName)) throw new ArgumentException("Workspace name is required.", nameof(workspaceName));
                if (string.IsNullOrWhiteSpace(rootPath)) throw new ArgumentException("Workspace root path is required.", nameof(rootPath));
                if (FindWorkspace(workspaceName) != null) throw new InvalidOperationException($"VCI workspace already exists: {workspaceName}");

                Directory.CreateDirectory(rootPath);
                var composition = GetVci().WorkspaceGroup.Workspaces;
                var workspace = string.IsNullOrWhiteSpace(workspaceLanguage)
                    ? composition.Create(workspaceName, new DirectoryInfo(rootPath))
                    : composition.Create(workspaceName, new DirectoryInfo(rootPath), CultureInfo.GetCultureInfo(workspaceLanguage));
                return ToWorkspaceInfo(workspace);
            });
        }

        public Task<bool> DeleteWorkspaceAsync(string workspaceName)
        {
            return Task.Run(() =>
            {
                var workspace = FindWorkspace(workspaceName);
                if (workspace == null)
                {
                    return false;
                }

                workspace.Delete();
                return true;
            });
        }

        public Task<IReadOnlyList<VciMappingInfo>> ListMappingsAsync(string workspaceName)
        {
            return Task.Run<IReadOnlyList<VciMappingInfo>>(() =>
            {
                var workspace = RequireWorkspace(workspaceName);
                return workspace.MappedObjects.Select(mappedObject => ToMappingInfo(workspace, mappedObject)).ToList();
            });
        }

        public async Task<IReadOnlyList<string>> GetSupportedBlockFormatsAsync(
            string plcName,
            string blockName,
            string? blockType = null,
            string? groupPath = null)
        {
            await EnsurePlcAsync(plcName);
            return await Task.Run<IReadOnlyList<string>>(() =>
            {
                var target = RequireSingleBlock(blockName, blockType, groupPath);
                return GetVci().WorkspaceGroup.Workspaces
                    .SelectMany(workspace => workspace.GetSupportedFileFormats(target.EngineeringObject))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            });
        }

        public async Task<VciMappingInfo> ExportBlockAsync(
            string workspaceName,
            string plcName,
            string blockName,
            string relativeDirectory,
            string? fileName,
            string fileFormat,
            string? blockType = null,
            string? groupPath = null)
        {
            await EnsurePlcAsync(plcName);
            return await Task.Run(() =>
            {
                var workspace = RequireWorkspace(workspaceName);
                var target = RequireSingleBlock(blockName, blockType, groupPath);
                EnsureSupportedFormat(workspace, target.EngineeringObject, fileFormat);
                var mappedObject = workspace.ExportObject(
                    target.EngineeringObject,
                    WorkspaceDirectory(workspace, relativeDirectory),
                    string.IsNullOrWhiteSpace(fileName) ? target.Name : fileName,
                    fileFormat);
                return ToMappingInfo(workspace, mappedObject);
            });
        }

        public async Task<VciMappingInfo> ConnectBlockAsync(
            string workspaceName,
            string plcName,
            string blockName,
            string relativeDirectory,
            string fileName,
            string fileFormat,
            string? blockType = null,
            string? groupPath = null)
        {
            await EnsurePlcAsync(plcName);
            return await Task.Run(() =>
            {
                var workspace = RequireWorkspace(workspaceName);
                var target = RequireSingleBlock(blockName, blockType, groupPath);
                EnsureSupportedFormat(workspace, target.EngineeringObject, fileFormat);
                var mappedObject = workspace.ConnectObject(
                    target.EngineeringObject,
                    WorkspaceDirectory(workspace, relativeDirectory),
                    fileName,
                    fileFormat);
                return ToMappingInfo(workspace, mappedObject);
            });
        }

        public async Task<VciSyncItemResult> GetBlockStatusAsync(
            string workspaceName,
            string plcName,
            string blockName,
            string? blockType = null,
            string? groupPath = null)
        {
            await EnsurePlcAsync(plcName);
            return await Task.Run(() =>
            {
                var workspace = RequireWorkspace(workspaceName);
                var target = RequireSingleBlock(blockName, blockType, groupPath);
                var mappedObject = workspace.MappedObjects.Find(target.EngineeringObject);
                if (mappedObject == null)
                {
                    return Skipped(target, "Object is not mapped in this workspace.");
                }

                var status = mappedObject.GetStatus().CompareState.ToString();
                var item = Succeeded(target, status, "Status retrieved.");
                if (IsEqual(status) && VciSimaticSdEvidence.Applies(mappedObject))
                {
                    var expected = VciSimaticSdEvidence.ReadWorkspace(mappedObject);
                    var actual = VciSimaticSdEvidence.ReadProject(mappedObject);
                    item.Verified = VciSimaticSdEvidence.Matches(expected, actual);
                    if (item.Verified != true)
                    {
                        item.Message = "Siemens reported Equal, but a fresh SIMATIC SD comparison did not confirm equality.";
                        item.Status = UnverifiedStatus(item.Verified);
                    }
                }
                item.SiemensStatus = status;
                return item;
            });
        }

        public async Task<VciSyncItemResult> SynchronizeBlockAsync(
            string workspaceName,
            string plcName,
            string blockName,
            VciSyncDirection direction,
            bool createMapping = false,
            string relativeDirectory = "",
            string? fileName = null,
            string? fileFormat = null,
            string? blockType = null,
            string? groupPath = null)
        {
            await EnsurePlcAsync(plcName);
            return await Task.Run(() =>
            {
                var workspace = RequireWorkspace(workspaceName);
                return SynchronizeTarget(
                    workspace,
                    RequireSingleBlock(blockName, blockType, groupPath),
                    direction,
                    createMapping,
                    relativeDirectory,
                    fileName,
                    fileFormat);
            });
        }

        public async Task<VciBulkSyncResult> SynchronizeBlocksAsync(
            string workspaceName,
            string plcName,
            VciSyncDirection direction,
            string? filterRegex = null,
            string[]? blockTypes = null,
            bool createMappings = false,
            string relativeDirectory = "",
            string? fileFormat = null,
            bool includeSkipped = false)
        {
            await EnsurePlcAsync(plcName);
            return await Task.Run(() =>
            {
                Regex? filter = string.IsNullOrWhiteSpace(filterRegex)
                    ? null
                    : new Regex(filterRegex, RegexOptions.IgnoreCase);
                var typeSet = blockTypes == null || blockTypes.Length == 0
                    ? null
                    : new HashSet<string>(blockTypes.Select(NormalizeBlockTypeFilter), StringComparer.OrdinalIgnoreCase);
                var targets = EnumerateBlockTargets()
                    .Where(target => filter == null || filter.IsMatch(target.Name))
                    .Where(target => typeSet == null || typeSet.Contains(NormalizeBlockTypeFilter(target.Type)))
                    .ToList();

                return SynchronizeTargets(RequireWorkspace(workspaceName), targets, direction, createMappings, relativeDirectory, fileFormat, includeSkipped);
            });
        }

        public async Task<VciBulkSyncResult> SynchronizePlcAsync(
            string workspaceName,
            string plcName,
            VciSyncDirection direction,
            VciPlcScope scope,
            bool createMappings = false,
            string relativeDirectory = "",
            string? fileFormat = null,
            bool includeSkipped = false)
        {
            await EnsurePlcAsync(plcName);
            return await Task.Run(() =>
            {
                var targets = EnumerateBlockTargets().ToList();
                if (scope != VciPlcScope.Blocks)
                {
                    targets.AddRange(EnumerateContainerTargets(TiaReflectionHelper.GetTypeGroup(_sessionContext.PlcSoftware), "Types", "Types"));
                }

                if (scope == VciPlcScope.AllSupported)
                {
                    targets.AddRange(EnumerateContainerTargets(TiaReflectionHelper.GetTagTableGroup(_sessionContext.PlcSoftware), "TagTables", "Tag Tables"));
                    targets.AddRange(EnumerateContainerTargets(TiaReflectionHelper.GetProperty(_sessionContext.PlcSoftware, "TechnologicalObjectGroup"), "TechnologicalObjects", "Technology Objects"));
                }

                return SynchronizeTargets(RequireWorkspace(workspaceName), targets, direction, createMappings, relativeDirectory, fileFormat, includeSkipped);
            });
        }

        private async Task EnsurePlcAsync(string plcName)
        {
            if (_plcService.IsSoftwareOpen && string.Equals(_plcService.CurrentPlcName, plcName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!await _plcService.OpenPlcAsync(plcName))
            {
                throw new InvalidOperationException($"Could not open PLC software: {plcName}");
            }
        }

        private VersionControlInterface GetVci()
        {
            var project = _portalService.Project ?? throw new InvalidOperationException("No project is currently open.");
            return project.GetService<VersionControlInterface>()
                ?? throw new InvalidOperationException("Version Control Interface service is not available in the current project.");
        }

        private Workspace? FindWorkspace(string workspaceName)
        {
            return GetVci().WorkspaceGroup.Workspaces.Find(workspaceName);
        }

        private Workspace RequireWorkspace(string workspaceName)
        {
            return FindWorkspace(workspaceName)
                ?? throw new InvalidOperationException($"VCI workspace was not found: {workspaceName}");
        }

        private VciTarget RequireSingleBlock(string blockName, string? blockType, string? groupPath)
        {
            var matches = EnumerateBlockTargets()
                .Where(target => string.Equals(target.Name, blockName, StringComparison.OrdinalIgnoreCase))
                .Where(target => string.IsNullOrWhiteSpace(blockType) || string.Equals(
                    NormalizeBlockTypeFilter(target.Type), NormalizeBlockTypeFilter(blockType!), StringComparison.OrdinalIgnoreCase))
                .Where(target => string.IsNullOrWhiteSpace(groupPath) || string.Equals(target.GroupPath, NormalizePath(groupPath), StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (matches.Count == 0) throw new InvalidOperationException($"PLC block was not found: {blockName}");
            if (matches.Count > 1) throw new InvalidOperationException($"PLC block name is ambiguous; provide block-type and group-path: {blockName}");
            return matches[0];
        }

        private VciBulkSyncResult SynchronizeTargets(
            Workspace workspace,
            IReadOnlyList<VciTarget> targets,
            VciSyncDirection direction,
            bool createMappings,
            string relativeDirectory,
            string? fileFormat,
            bool includeSkipped)
        {
            var result = new VciBulkSyncResult { CandidateCount = targets.Count };
            foreach (var target in targets)
            {
                try
                {
                    var item = SynchronizeTarget(workspace, target, direction, createMappings, relativeDirectory, null, fileFormat);
                    if (item.MappingCreated) result.MappedCount++;
                    if (item.Skipped) result.SkippedCount++;
                    else if (item.Success) result.SynchronizedCount++;
                    else
                    {
                        result.FailedCount++;
                        result.Errors.Add($"{target.ObjectPath}: {item.Message}");
                    }
                    if (!item.Skipped || includeSkipped)
                    {
                        result.Items.Add(item);
                    }
                }
                catch (Exception ex)
                {
                    result.FailedCount++;
                    result.Errors.Add($"{target.ObjectPath}: {ex.Message}");
                    result.Items.Add(Failed(target, ex.Message));
                    _logger?.LogWarning(ex, "VCI synchronization failed for {ObjectPath}", target.ObjectPath);
                }
            }
            return result;
        }

        private VciSyncItemResult SynchronizeTarget(
            Workspace workspace,
            VciTarget target,
            VciSyncDirection direction,
            bool createMapping,
            string relativeDirectory,
            string? fileName,
            string? requestedFormat)
        {
            var mappedObject = workspace.MappedObjects.Find(target.EngineeringObject);
            var mappingCreated = false;
            if (mappedObject == null)
            {
                if (!createMapping)
                {
                    return Skipped(target, "Object is not mapped in this workspace.");
                }
                if (direction == VciSyncDirection.WorkspaceToProject)
                {
                    return Skipped(target, "Workspace-to-project synchronization requires an existing mapping created with connect-vci-block.");
                }

                var format = ChooseFormat(workspace, target.EngineeringObject, requestedFormat);
                if (format == null)
                {
                    return Skipped(target, "No VCI-supported file format is available for this object.");
                }

                mappedObject = workspace.ExportObject(target.EngineeringObject, WorkspaceDirectory(workspace, relativeDirectory), fileName ?? target.Name, format);
                mappingCreated = true;
            }

            var currentStatus = mappedObject.GetStatus().CompareState.ToString();
            bool checkDocuments = VciSimaticSdEvidence.Applies(mappedObject);
            bool inbound = direction == VciSyncDirection.WorkspaceToProject;
            string? expected = checkDocuments ? VciSimaticSdEvidence.ReadSide(mappedObject, workspaceSide: inbound) : null;
            if (checkDocuments && expected == null)
            {
                var unavailable = Failed(target, "Could not read the SIMATIC SD source to verify synchronization.");
                unavailable.Status = IsEqual(currentStatus) ? "Unknown" : currentStatus;
                unavailable.SiemensStatus = currentStatus;
                unavailable.MappingCreated = mappingCreated;
                return unavailable;
            }
            bool alreadyEqual = IsEqual(currentStatus) && (!checkDocuments ||
                VciSimaticSdEvidence.Matches(expected, VciSimaticSdEvidence.ReadSide(mappedObject, workspaceSide: !inbound)) == true);
            if (!alreadyEqual)
                mappedObject.Synchronize(ToSiemensDirection(direction));

            string status = alreadyEqual ? currentStatus : mappedObject.GetStatus().CompareState.ToString();
            bool? verified = checkDocuments
                ? alreadyEqual ? true : VciSimaticSdEvidence.Matches(expected, VciSimaticSdEvidence.ReadSide(mappedObject, workspaceSide: !inbound))
                : null;
            var item = Succeeded(target, status, alreadyEqual ? "Already synchronized." : "Synchronized.");
            item.MappingCreated = mappingCreated;
            RecordSyncOutcome(item, status, verified, checkDocuments);
            return item;
        }

        internal static void RecordSyncOutcome(VciSyncItemResult item, string status, bool? verified, bool checkDocuments)
        {
            item.SiemensStatus = status;
            item.Verified = verified;
            if (!IsEqual(status) || (checkDocuments && verified != true))
            {
                item.Success = false;
                if (!IsEqual(status))
                    item.Message = $"Synchronization did not reach Equal. Siemens reported {status}.";
                else
                {
                    item.Status = UnverifiedStatus(verified);
                    item.Message = "Siemens reported Equal, but the destination did not verify against the original SIMATIC SD source.";
                }
            }
        }

        private static bool IsEqual(string status) => string.Equals(status, "Equal", StringComparison.OrdinalIgnoreCase);
        private static string UnverifiedStatus(bool? verified) => verified == false ? "Unequal" : "Unknown";

        private static SynchronizationMode ToSiemensDirection(VciSyncDirection direction)
        {
            return direction == VciSyncDirection.ProjectToWorkspace
                ? SynchronizationMode.ProjectToWorkspace
                : SynchronizationMode.WorkspaceToProject;
        }

        private static VciWorkspaceInfo ToWorkspaceInfo(Workspace workspace)
        {
            var comment = workspace.Comment?.Items
                .Select(item => item.Text)
                .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
            return new VciWorkspaceInfo
            {
                Name = workspace.Name,
                RootPath = workspace.RootPath?.ToString() ?? string.Empty,
                Comment = comment,
                WorkspaceLanguage = workspace.WorkspaceLanguage?.ToString(),
                MappingCount = workspace.MappedObjects.Count
            };
        }

        internal static VciMappingInfo ToMappingInfo(Workspace workspace, MappedObject mappedObject, IEngineeringObject? knownTarget = null)
        {
            var format = mappedObject.FileFormat;
            // Siemens exposes alarm mapping metadata but may reject its EngineeringObject projection.
            var target = knownTarget;
            if (target == null && !IsAlarmMapping(format))
                target = mappedObject.EngineeringObject;
            return new VciMappingInfo
            {
                WorkspaceName = workspace.Name,
                ObjectName = TiaReflectionHelper.GetName(target) ?? string.Empty,
                ObjectType = target?.GetType().Name ?? (IsAlarmMapping(format) ? "PlcAlarmUserTextlist" : string.Empty),
                DirectoryPath = mappedObject.DirectoryPath?.ToString(),
                FileNameWithoutExtension = mappedObject.FileNameWithoutExtension,
                FileFormat = format,
                Status = mappedObject.Status?.CompareState.ToString()
            };
        }

        private static void EnsureSupportedFormat(Workspace workspace, IEngineeringObject engineeringObject, string fileFormat)
        {
            var formats = workspace.GetSupportedFileFormats(engineeringObject).ToList();
            if (!formats.Any(format => string.Equals(format, fileFormat, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"VCI file format '{fileFormat}' is not supported. Supported formats: {string.Join(", ", formats)}");
            }
        }

        private static string? ChooseFormat(Workspace workspace, IEngineeringObject engineeringObject, string? requestedFormat)
        {
            var formats = workspace.GetSupportedFileFormats(engineeringObject).ToList();
            if (!string.IsNullOrWhiteSpace(requestedFormat))
            {
                return formats.FirstOrDefault(format => string.Equals(format, requestedFormat, StringComparison.OrdinalIgnoreCase));
            }

            return formats.FirstOrDefault(format => format.IndexOf("sd", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? formats.FirstOrDefault();
        }

        private IEnumerable<VciTarget> EnumerateBlockTargets()
        {
            var group = TiaReflectionHelper.GetBlockGroup(_sessionContext.PlcSoftware);
            return EnumerateContainerTargets(group, "Blocks", "Blocks");
        }

        private static IEnumerable<VciTarget> EnumerateContainerTargets(object? group, string collectionPropertyName, string rootPath)
        {
            if (group == null) yield break;
            foreach (var item in TiaReflectionHelper.GetEnumerableProperty(group, collectionPropertyName) ?? Enumerable.Empty<object>())
            {
                if (item is IEngineeringObject engineeringObject)
                {
                    yield return new VciTarget(
                        engineeringObject,
                        TiaReflectionHelper.GetName(item) ?? item.GetType().Name,
                        InferType(item),
                        rootPath);
                }
            }

            foreach (var childGroup in TiaReflectionHelper.GetGroups(group) ?? Enumerable.Empty<object>())
            {
                var groupName = TiaReflectionHelper.GetName(childGroup) ?? "Group";
                foreach (var item in EnumerateContainerTargets(childGroup, collectionPropertyName, CombineRelativeDirectory(rootPath, groupName)))
                {
                    yield return item;
                }
            }
        }

        private static string InferType(object item)
        {
            return TiaReflectionHelper.GetProperty(item, "Type")?.ToString() ?? item.GetType().Name;
        }

        internal static string NormalizeBlockTypeFilter(string blockType) =>
            string.Equals(blockType, "GlobalDB", StringComparison.OrdinalIgnoreCase) ? "DB" : blockType;

        private static DirectoryInfo WorkspaceDirectory(Workspace workspace, string relativeDirectory) =>
            WorkspaceDirectory(workspace.RootPath.ToString(), relativeDirectory);

        internal static DirectoryInfo WorkspaceDirectory(string workspaceRoot, string relativeDirectory)
        {
            if (Path.IsPathRooted(relativeDirectory))
            {
                throw new ArgumentException("VCI mapping directory must be relative to the workspace root.", nameof(relativeDirectory));
            }

            var rootPath = Path.GetFullPath(workspaceRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var rootPrefix = rootPath + Path.DirectorySeparatorChar;
            var directoryPath = Path.GetFullPath(Path.Combine(rootPrefix, NormalizePath(relativeDirectory)));
            bool atRoot = string.Equals(directoryPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), rootPath, StringComparison.OrdinalIgnoreCase);
            if (!atRoot && !directoryPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("VCI mapping directory must remain within the workspace root.", nameof(relativeDirectory));
            }

            Directory.CreateDirectory(directoryPath);
            // Openness expects a leading separator relative to the workspace, without a drive.
            var workspaceRelativePath = atRoot ? string.Empty : directoryPath.Substring(rootPrefix.Length);
            return new DirectoryInfo(Path.DirectorySeparatorChar + workspaceRelativePath);
        }

        private static string NormalizePath(string? path)
        {
            return (path ?? string.Empty).Replace('\\', '/').Trim('/');
        }

        private static string CombineRelativeDirectory(string left, string right)
        {
            var first = NormalizePath(left);
            var second = NormalizePath(right);
            return string.IsNullOrEmpty(first) ? second : string.IsNullOrEmpty(second) ? first : $"{first}/{second}";
        }

        private static VciSyncItemResult Succeeded(VciTarget target, string? status, string message)
        {
            return new VciSyncItemResult
            {
                ObjectName = target.Name,
                ObjectType = target.Type,
                ObjectPath = target.ObjectPath,
                Success = true,
                Status = status,
                Message = message
            };
        }

        private static VciSyncItemResult Skipped(VciTarget target, string message)
        {
            return new VciSyncItemResult
            {
                ObjectName = target.Name,
                ObjectType = target.Type,
                ObjectPath = target.ObjectPath,
                Success = false,
                Skipped = true,
                Message = message
            };
        }

        private static VciSyncItemResult Failed(VciTarget target, string message)
        {
            return new VciSyncItemResult
            {
                ObjectName = target.Name,
                ObjectType = target.Type,
                ObjectPath = target.ObjectPath,
                Success = false,
                Message = message
            };
        }

        private sealed class VciTarget
        {
            public VciTarget(IEngineeringObject engineeringObject, string name, string type, string groupPath)
            {
                EngineeringObject = engineeringObject;
                Name = name;
                Type = type;
                GroupPath = NormalizePath(groupPath);
            }

            public IEngineeringObject EngineeringObject { get; }
            public string Name { get; }
            public string Type { get; }
            public string GroupPath { get; }
            public string ObjectPath => string.IsNullOrWhiteSpace(GroupPath) ? Name : $"{GroupPath}/{Name}";
        }
    }
}
