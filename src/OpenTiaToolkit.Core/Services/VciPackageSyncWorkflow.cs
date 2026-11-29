using OpenTiaToolkit.Core.Models;
using Siemens.Engineering;
using Siemens.Engineering.Library;
using Siemens.Engineering.Library.Types;
using Siemens.Engineering.VersionControl;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using static OpenTiaToolkit.Core.Services.VciObjectPackage;
using static OpenTiaToolkit.Core.Services.VciService;

namespace OpenTiaToolkit.Core.Services;

internal sealed class VciPackageSyncWorkflow
{
    private const string Alarm = "plc-user-alarm-text-list";
    private const string Udt = "unified-library-udt";
    private const string Description = "OpenTiaToolkit verified VCI package sync";
    private readonly EngineeringSessionContext _context;
    private readonly VciAlarmMappingBindings _alarmBindings;
    private readonly Action<string, bool>? _requireFileAccess;
    private readonly Func<string, VciObjectTarget, (VciObjectCapabilities, Workspace?, IEngineeringObject?, MappedObject?)> _resolve;

    internal VciPackageSyncWorkflow(EngineeringSessionContext context,
        Func<string, VciObjectTarget, (VciObjectCapabilities, Workspace?, IEngineeringObject?, MappedObject?)> resolve,
        VciAlarmMappingBindings alarmBindings, Action<string, bool>? requireFileAccess)
    {
        _context = context;
        _resolve = resolve;
        _alarmBindings = alarmBindings;
        _requireFileAccess = requireFileAccess;
    }

    internal Task<VciPackageSyncResult> SyncAsync(string workspaceName, VciObjectTarget target, string? mappingPath, bool dryRun, string? preview,
        VciSyncDirection direction) =>
        Task.Run(() =>
        {
            var kind = ValidateTarget(target);
            if (direction == VciSyncDirection.ProjectToWorkspace && kind != "unified-screen")
                throw new ArgumentException("Project-to-workspace refresh supports existing Unified screen packages.");
            if (kind != "unified-screen" && kind != "unified-tag-table" && kind != Alarm && kind != Udt)
                throw new ArgumentException("This target does not support VCI package sync.");
            if ((kind == Alarm) != (mappingPath != null))
                throw new ArgumentException("Provide mapping-path for an existing PLC user alarm text list only.");
            if (!dryRun && string.IsNullOrWhiteSpace(preview))
                throw new ArgumentException("Apply requires preview-sha256 from a reviewed dry run.");
            if (!SupportsVciObjects(TiaPortalAssemblyResolver.GetPortalRelease()))
                throw new InvalidOperationException(ObjectPortalRequirement);
            var portal = _context.Portal ?? throw new InvalidOperationException("No Portal session is connected.");
            var project = _context.Project ?? throw new InvalidOperationException("No project is currently open.");
            using var access = portal.ExclusiveAccess(Description);
            return Sync(access, portal, project, workspaceName, target, kind, mappingPath, dryRun, preview, direction);
        });

    private VciPackageSyncResult Sync(ExclusiveAccess access, TiaPortal portal, ProjectBase project, string workspaceName, VciObjectTarget target,
        string kind, string? mappingPath, bool dryRun, string? preview, VciSyncDirection direction)
    {
        var (capabilities, workspace, engineeringObject, mapping) = _resolve(workspaceName, target);
        if (workspace == null || engineeringObject == null)
            throw new InvalidOperationException(capabilities.UnavailableReason ?? "The exact project object could not be resolved.");
        var info = capabilities.Mapping;
        if (kind == Alarm)
        {
            mapping = _alarmBindings.Require(_context, workspace.Name, FindAlarmMapping(workspace, mappingPath!), target);
            info = new VciMappingInfo
            {
                WorkspaceName = workspace.Name,
                ObjectName = target.TextListName!,
                ObjectType = "PlcAlarmUserTextlist",
                DirectoryPath = mapping.DirectoryPath.FullName,
                FileNameWithoutExtension = mapping.FileNameWithoutExtension,
                FileFormat = mapping.FileFormat
            };
        }
        var format = kind == Alarm ? "s7tl" : "SimaticSD";
        if (mapping == null || info == null || !SameName(mapping.FileFormat, format))
            throw new InvalidOperationException("Select an existing, unambiguous VCI mapping in the supported format.");
        var directory = RequireMappingDirectory(workspace, mapping);
        var stem = mapping.FileNameWithoutExtension;
        var vci = project.GetService<VersionControlInterface>() ?? throw new InvalidOperationException("VCI is unavailable in the open project.");
        var copies = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-vci-" + Guid.NewGuid().ToString("N")));
        var inputs = new List<FileStream>();
        var retain = false;
        try
        {
            var library = engineeringObject as LibraryType;
            var versions = library == null ? null : CaptureVersions(library);
            if (versions?.Any(version => version.State == "InWork") == true)
                throw new InvalidOperationException("Resolve the existing InWork library version in Portal before synchronizing another draft.");
            var source = VciPackageSnapshot.Read(directory, stem, kind, inputs, _requireFileAccess);
            var baselineDirectory = copies.CreateSubdirectory("before");
            var baseline = CaptureReadOnly(access, project, vci, engineeringObject, baselineDirectory, stem, kind, format);
            if (kind == Alarm)
                VciPackageSnapshot.CheckAlarmEdits(baseline.Alarm!, source.Alarm!);
            var status = mapping.GetStatus().CompareState.ToString();
            info.Status = status;
            var refresh = direction == VciSyncDirection.ProjectToWorkspace;
            if (refresh && !new HashSet<string>(source.FileNames, StringComparer.OrdinalIgnoreCase).SetEquals(baseline.FileNames))
                throw new InvalidOperationException("The project and workspace must have the same screen package file names for refresh.");
            var changes = baseline.Compare(source, compareBytes: refresh);
            if (kind == Udt && changes.Any(change => !SameName(change.RelativePath, stem + VciPackageSnapshot.DefinitionSuffix(kind))))
                throw new InvalidOperationException("Edit the library UDT definition only. Keep the version metadata and integrity companion unchanged.");
            var result = new VciPackageSyncResult { Target = target, Mapping = info, Changes = changes };
            result.PreviewSha256 = PlcWorkflowPrimitives.Hash(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Project = project.Path.ToString(),
                Portal = portal.GetCurrentProcess().Id,
                capabilities.PortalRelease,
                Target = target,
                Workspace = workspace.Name,
                Directory = directory.FullName,
                Stem = stem,
                Format = format,
                Status = status,
                Direction = direction,
                Baseline = baseline.Fingerprint,
                Source = source.Fingerprint,
                Versions = versions
            }));
            if (!dryRun && !PlcWorkflowPrimitives.FixedEquals(preview, result.PreviewSha256))
                throw new InvalidOperationException("The VCI preview is stale. Run and review a fresh dry run.");
            if (changes.Count == 0)
            {
                result.Verified = true;
                return result;
            }
            if (!SameName(status, "Unequal"))
                throw new InvalidOperationException($"Siemens must report Unequal for a changed package. The current state is {status}.");
            if (dryRun)
                return result;

            if (refresh)
            {
                VciScreenRefresh.Apply(mapping, directory, stem, copies, baseline, source, inputs, result, _requireFileAccess);
                return result;
            }

            IEngineeringObject Current() => _resolve(workspaceName, target).Item3
                ?? throw new InvalidOperationException("The exact project object could not be read back.");
            try
            {
                using (var transaction = access.Transaction(project, Description))
                {
                    mapping.Synchronize(SynchronizationMode.WorkspaceToProject);
                    var observed = mapping.GetStatus().CompareState.ToString();
                    if (kind == Udt)
                        result.DraftVersion = VerifyDraft((LibraryType)Current(), versions!, copies, stem, source, baseline);
                    else if (!SameName(observed, "Equal") ||
                        Capture(vci, Current(), copies.CreateSubdirectory("verified"), stem, kind, format).Compare(source).Count != 0)
                        throw new InvalidOperationException("Independent package readback did not match the reviewed workspace package.");
                    if (source.Fingerprint != VciPackageSnapshot.Read(directory, stem, kind).Fingerprint)
                        throw new InvalidOperationException("Workspace package changed while the import was in progress.");
                    result.Mapping.Status = observed;
                    transaction.CommitOnDispose();
                }
            }
            catch (Exception apply)
            {
                string restoredStatus;
                try
                {
                    var restored = CaptureReadOnly(access, project, vci, Current(), copies.CreateSubdirectory("restored"), stem, kind, format);
                    var original = kind == Alarm
                        ? _alarmBindings.Require(_context, workspace.Name, FindAlarmMapping(workspace, mappingPath!), target)
                        : _resolve(workspaceName, target).Item4;
                    if (restored.Compare(baseline).Count != 0 ||
                        versions != null && !SameVersions(versions, CaptureVersions((LibraryType)Current())) ||
                        original == null || !SameName(original.FileFormat, format) || !SameName(original.FileNameWithoutExtension, stem) ||
                        !SameName(original.DirectoryPath.FullName.TrimEnd('\\'), directory.FullName.TrimEnd('\\')) ||
                        source.Fingerprint != VciPackageSnapshot.Read(directory, stem, kind).Fingerprint)
                        throw new InvalidOperationException("Fresh evidence differs from the baseline project, mapping, or workspace input.");
                    restoredStatus = original.GetStatus().CompareState.ToString();
                }
                catch (Exception recovery)
                {
                    retain = true;
                    throw new InvalidOperationException($"VCI import failed and recovery could not be verified. Review the baseline in '{baselineDirectory.FullName}'.",
                        new AggregateException(apply, recovery));
                }
                var compareMessage = SameName(restoredStatus, status) ? string.Empty
                    : $" Siemens reports {restoredStatus} after rollback, previously {status}. Refresh the comparison in Portal before retrying.";
                throw new InvalidOperationException($"VCI import failed. An independent export verified the restored project content and the input package was preserved.{compareMessage} {apply.Message}", apply);
            }
            result.Applied = true;
            result.Verified = true;
            return result;
        }
        catch (VciScreenRefresh.RecoveryException)
        {
            retain = true;
            throw;
        }
        finally
        {
            foreach (var input in inputs)
                input.Dispose();
            if (!retain)
                PlcWorkflowPrimitives.Cleanup(copies.FullName);
        }
    }

    private static MappedObject FindAlarmMapping(Workspace workspace, string relativePath)
    {
        var segments = relativePath.Split('/', '\\');
        var fileName = segments.Last();
        ValidatePackageSegment(fileName);
        if (!fileName.EndsWith(".s7tl", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("mapping-path must identify an existing .s7tl file relative to the workspace.");
        var parent = segments.Length == 1 ? "." : string.Join("/", segments.Take(segments.Length - 1));
        var directory = ResolvePackageDirectory(workspace.RootPath.FullName, parent, allowRoot: true);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        return RequireOne(workspace.MappedObjects.Where(mapping => SameName(mapping.FileFormat, "s7tl") &&
            SameName(mapping.FileNameWithoutExtension, stem) && SameName(mapping.DirectoryPath.FullName, directory.FullName)),
            "VCI alarm mapping", relativePath);
    }

    private static DirectoryInfo RequireMappingDirectory(Workspace workspace, MappedObject mapping)
    {
        var root = workspace.RootPath.FullName.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var actual = mapping.DirectoryPath.FullName.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!actual.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The mapping directory must be inside the selected workspace.");
        var relative = actual.Length == root.Length ? "." : actual.Substring(root.Length).TrimEnd(Path.DirectorySeparatorChar);
        return ResolvePackageDirectory(root, relative, allowRoot: true);
    }

    private static VciPackageSnapshot CaptureReadOnly(ExclusiveAccess access, ProjectBase project, VersionControlInterface vci,
        IEngineeringObject target, DirectoryInfo directory, string stem, string kind, string format)
    {
        var workspaces = vci.WorkspaceGroup.Workspaces;
        var count = workspaces.Count;
        var modified = project.IsModified;
        VciPackageSnapshot view;
        using (access.Transaction(project, "VCI independent package snapshot"))
            view = Capture(vci, target, directory, stem, kind, format, deleteWorkspace: false);
        var currentCount = workspaces.Count;
        var currentModified = project.IsModified;
        if (currentCount != count || currentModified != modified)
            throw new InvalidOperationException($"The transient VCI export left unexpected project state. Workspace count {count} to {currentCount}, modified {modified} to {currentModified}.");
        return view;
    }

    private static VciPackageSnapshot Capture(VersionControlInterface vci, IEngineeringObject target, DirectoryInfo directory,
        string stem, string kind, string format, bool deleteWorkspace = true)
    {
        var scratch = vci.WorkspaceGroup.Workspaces.Create("OttEvidence_" + Guid.NewGuid().ToString("N"), directory);
        try
        {
            var exported = scratch.ExportObject(target, new DirectoryInfo(Path.DirectorySeparatorChar.ToString()), stem, format)
                ?? throw new InvalidOperationException("Siemens did not return an independent export mapping.");
            if (!SameName(exported.GetStatus().CompareState.ToString(), "Equal"))
                throw new InvalidOperationException("Siemens reported an incomplete independent export.");
            return VciPackageSnapshot.Read(directory, stem, kind);
        }
        finally
        {
            if (deleteWorkspace)
                scratch.Delete();
        }
    }

    private static LibraryVersionIdentity[] CaptureVersions(LibraryType library) => library.Versions
        .Select(version => new LibraryVersionIdentity(version.Guid, version.VersionNumber.ToString(), version.State.ToString(), version.IsDefault))
        .OrderBy(version => version.Guid).ToArray();

    private static bool SameVersions(LibraryVersionIdentity[] expected, LibraryVersionIdentity[] actual) =>
        expected.Select(version => version.Key).SequenceEqual(actual.Select(version => version.Key));

    private static string VerifyDraft(LibraryType library, LibraryVersionIdentity[] before, DirectoryInfo root,
        string stem, VciPackageSnapshot source, VciPackageSnapshot baseline)
    {
        var current = CaptureVersions(library);
        var draft = RequireOne(library.Versions.Where(version => version.State.ToString() == "InWork"), "new InWork library revision", stem);
        if (before.Any(version => version.Guid == draft.Guid) || !SameVersions(before, current.Where(version => version.Guid != draft.Guid).ToArray()))
            throw new InvalidOperationException("The UDT import did not preserve the committed library revision identities.");
        var committed = library.Versions.Single(version => version.IsDefault);
        string ReadVersion(LibraryTypeVersion version, string folder)
        {
            var directory = root.CreateSubdirectory(folder);
            version.ExportAsDocuments(directory, stem, "SimaticSD", LibraryExportOptions.None);
            return VciPackageSnapshot.ReadDefinitionHash(directory.EnumerateFiles("*.def.hmi.yml").Single());
        }
        if (ReadVersion(committed, "committed") != baseline.DefinitionHash(stem, Udt) ||
            ReadVersion(draft, "draft") != source.DefinitionHash(stem, Udt))
            throw new InvalidOperationException("Independent readback did not verify the edited draft and the original committed definition.");
        return draft.VersionNumber.ToString();
    }

    private sealed class LibraryVersionIdentity
    {
        internal LibraryVersionIdentity(Guid guid, string number, string state, bool isDefault)
        { Guid = guid; Number = number; State = state; IsDefault = isDefault; }
        public Guid Guid { get; }
        public string Number { get; }
        public string State { get; }
        public bool IsDefault { get; }
        internal string Key => $"{Guid}/{Number}/{State}/{IsDefault}";
    }
}
