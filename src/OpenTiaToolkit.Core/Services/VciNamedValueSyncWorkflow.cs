using OpenTiaToolkit.Core.Models;
using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Units;
using Siemens.Engineering.VersionControl;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using static OpenTiaToolkit.Core.Services.VciService;
using static OpenTiaToolkit.Core.Services.VciObjectPackage;

namespace OpenTiaToolkit.Core.Services;

internal sealed class VciNamedValueSyncWorkflow
{
    private const string NamedValueSyncDescription = "OpenTiaToolkit Named Value Type VCI synchronization";
    private const int MaximumNamedValueDocumentSize = 1024 * 1024;

    private readonly EngineeringSessionContext _sessionContext;
    private readonly Action<string, bool>? _requireFileAccess;
    private readonly Func<string, VciObjectTarget, (VciObjectCapabilities Capabilities, Workspace? Workspace, IEngineeringObject? Object, MappedObject? Mapping)> _resolve;

    internal VciNamedValueSyncWorkflow(EngineeringSessionContext sessionContext,
        Func<string, VciObjectTarget, (VciObjectCapabilities Capabilities, Workspace? Workspace, IEngineeringObject? Object, MappedObject? Mapping)> resolve,
        Action<string, bool>? requireFileAccess)
    {
        _sessionContext = sessionContext;
        _resolve = resolve;
        _requireFileAccess = requireFileAccess;
    }

    internal Task<VciNamedValueSyncResult> SyncAsync(string workspaceName, VciObjectTarget target, bool dryRun, string? previewSha256) =>
        Task.Run(() =>
        {
            if (ValidateTarget(target) != "named-value-type")
                throw new InvalidOperationException("This VCI sync command supports Named Value Type documents.");
            if (dryRun)
                return SynchronizeNamedValue(workspaceName, target, null, null);
            if (string.IsNullOrWhiteSpace(previewSha256))
                throw new ArgumentException("Apply requires preview-sha256 from a reviewed dry run.", nameof(previewSha256));
            var portal = _sessionContext.Portal ?? throw new InvalidOperationException("No Portal session is connected.");
            using var access = portal.ExclusiveAccess(NamedValueSyncDescription);
            return SynchronizeNamedValue(workspaceName, target, previewSha256, access);
        });

    private VciNamedValueSyncResult SynchronizeNamedValue(string workspaceName, VciObjectTarget target, string? previewSha256, ExclusiveAccess? access)
    {
        var (capabilities, workspace, engineeringObject, mapping) = _resolve(workspaceName, target);
        if (workspace == null || !(engineeringObject is PlcDocument document) || mapping == null || capabilities.Mapping == null)
            throw new InvalidOperationException(capabilities.UnavailableReason ?? "The exact Named Value Type requires an existing, unambiguous mapping.");
        if (!SameName(mapping.FileFormat, "Document"))
            throw new InvalidOperationException("The Named Value Type mapping must use the Document format.");
        var project = _sessionContext.Project ?? throw new InvalidOperationException("No project is currently open.");
        var fileName = mapping.FileNameWithoutExtension;
        var path = RequireNamedValueFile(workspace, mapping, fileName);
        _requireFileAccess?.Invoke(path, false);
        using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var workspaceBytes = ReadNamedValueBytes(input);
        var baselineName = Path.GetFileNameWithoutExtension(document.Name);
        var baseline = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-nvt-" + Guid.NewGuid().ToString("N")));
        var retainBaseline = false;
        try
        {
            var baselineBytes = ExportNamedValueBytes(document, baseline, baselineName);
            var changes = VciNamedValueDocument.Compare(DecodeNamedValue(baselineBytes), DecodeNamedValue(workspaceBytes));
            var status = mapping.GetStatus().CompareState.ToString();
            capabilities.Mapping.Status = status;
            if (changes.Count != 0 && !SameName(status, "Unequal"))
                throw new InvalidOperationException($"Siemens must report Unequal before sync. The current comparison state is '{status}'.");
            var result = new VciNamedValueSyncResult
            {
                Target = target,
                Mapping = capabilities.Mapping,
                WorkspaceFile = path,
                Changes = changes,
                ProjectSha256 = PlcWorkflowPrimitives.Hash(baselineBytes),
                WorkspaceSha256 = PlcWorkflowPrimitives.Hash(workspaceBytes)
            };
            result.PreviewSha256 = PlcWorkflowPrimitives.Hash(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Project = project.Path.ToString(),
                Portal = _sessionContext.Portal?.GetCurrentProcess().Id,
                capabilities.PortalRelease,
                Target = target,
                Workspace = workspace.Name,
                Path = path,
                mapping.FileFormat,
                Status = status,
                result.ProjectSha256,
                result.WorkspaceSha256
            }));
            if (access != null && !PlcWorkflowPrimitives.FixedEquals(previewSha256, result.PreviewSha256))
                throw new InvalidOperationException("The VCI preview is stale. Run a fresh dry run and review the current changes.");
            if (changes.Count == 0)
            {
                result.Verified = true;
                return result;
            }
            if (access == null)
                return result;
            ApplyNamedValue(access, project, target, mapping, document, baseline, baselineName, workspaceBytes, result);
            return result;
        }
        catch (NamedValueRecoveryException)
        {
            retainBaseline = true;
            throw;
        }
        finally
        {
            if (!retainBaseline)
                PlcWorkflowPrimitives.Cleanup(baseline.FullName);
        }
    }

    private static void ApplyNamedValue(ExclusiveAccess access, ProjectBase project, VciObjectTarget target,
        MappedObject mapping, PlcDocument document, DirectoryInfo baseline, string baselineName,
        byte[] workspaceBytes, VciNamedValueSyncResult result)
    {
        PlcUnit ResolveUnit()
        {
            var plc = RequireOne(ProjectSoftware(project).OfType<PlcSoftware>()
                .Where(item => SameName(item.Name, target.PlcName)), "PLC software", target.PlcName!);
            return RequireOne(Units(plc).Where(item => SameName(item.Name, target.UnitName)), "software unit", target.UnitName!);
        }
        ICompilable ResolveCompiler() => ResolveUnit().GetService<ICompilable>()
            ?? throw new InvalidOperationException("The software unit compiler is unavailable.");
        var compiler = ResolveCompiler();
        var originalCompile = compiler.Compile();
        if (originalCompile.ErrorCount != 0 || originalCompile.State.ToString() != "Success" && originalCompile.State.ToString() != "Warning")
            throw new InvalidOperationException($"The software unit must compile before sync. Siemens reported {originalCompile.State} with {originalCompile.ErrorCount} error(s).");

        var exactName = document.Name;
        var readback = Directory.CreateDirectory(Path.Combine(baseline.FullName, "verified"));
        PlcDocument ResolveCurrent() => RequireOne(ResolveNamedValueDocuments(ResolveUnit(), target.DocumentPath!).Where(item => SameName(item.Name, exactName)),
            "Named Value Type document", exactName);
        byte[] ReadBack() => ExportNamedValueBytes(ResolveCurrent(), readback, baselineName);

        using (var tx = access.Transaction(project, NamedValueSyncDescription))
        {
            mapping.Synchronize(SynchronizationMode.WorkspaceToProject);
            if (!SameName(mapping.GetStatus().CompareState.ToString(), "Equal") ||
                VciNamedValueDocument.Compare(DecodeNamedValue(ReadBack()), DecodeNamedValue(workspaceBytes)).Count != 0)
                throw new InvalidOperationException("The imported document did not match the reviewed workspace values. Siemens rolled back the transaction.");
            tx.CommitOnDispose();
        }

        try
        {
            var after = ResolveCompiler().Compile();
            if (after.ErrorCount != 0 || after.State.ToString() != "Success" && after.State.ToString() != "Warning")
                throw new InvalidOperationException($"Software unit compilation reported {after.State} with {after.ErrorCount} error(s).");
            result.CompileWarnings = after.WarningCount;
        }
        catch (Exception compileError)
        {
            try
            {
                using (var rollback = access.Transaction(project, NamedValueSyncDescription + " rollback"))
                {
                    // Direct document import replaces the object and deletes its original VCI mapping.
                    var folder = Directory.CreateDirectory(Path.Combine(baseline.FullName, "recovery"));
                    var vci = project.GetService<VersionControlInterface>();
                    var recovery = vci.WorkspaceGroup.Workspaces.Create("OttNvtRecovery_" + Guid.NewGuid().ToString("N"), folder);
                    var temporary = recovery.ExportObject(ResolveCurrent(), new DirectoryInfo(Path.DirectorySeparatorChar.ToString()), exactName, "Document");
                    File.Copy(Path.Combine(baseline.FullName, baselineName + ".nvt"), Path.Combine(folder.FullName, exactName), overwrite: true);
                    temporary.Synchronize(SynchronizationMode.WorkspaceToProject);
                    if (!PlcWorkflowPrimitives.FixedEquals(result.ProjectSha256, PlcWorkflowPrimitives.Hash(ReadBack())))
                        throw new InvalidOperationException("The restored document did not match its original fingerprint.");
                    recovery.Delete();
                    var workspace = vci.WorkspaceGroup.Workspaces.Find(result.Mapping.WorkspaceName)
                        ?? throw new InvalidOperationException("The original workspace could not be found after recovery.");
                    _ = workspace.MappedObjects.Single(candidate => SameName(candidate.FileFormat, result.Mapping.FileFormat)
                        && SameName(candidate.FileNameWithoutExtension, result.Mapping.FileNameWithoutExtension)
                        && SameName(candidate.DirectoryPath.ToString(), result.Mapping.DirectoryPath)
                        && SameName(TiaReflectionHelper.GetName(candidate.EngineeringObject), exactName));
                    rollback.CommitOnDispose();
                }
                var restoredCompile = ResolveCompiler().Compile();
                if (restoredCompile.ErrorCount != 0 || restoredCompile.State.ToString() != "Success" && restoredCompile.State.ToString() != "Warning")
                    throw new InvalidOperationException($"The restored software unit reported {restoredCompile.State} with {restoredCompile.ErrorCount} error(s).");
            }
            catch (Exception rollbackError)
            {
                throw new NamedValueRecoveryException($"Compilation failed after sync and recovery could not be verified. The original document is in '{baseline.FullName}'. {rollbackError.Message}",
                    new AggregateException(compileError, rollbackError));
            }
            // A stale comparison must never undo verified restoration of the original program.
            throw new InvalidOperationException($"Compilation failed after sync. The original document was restored and hash-verified. Refresh the original mapping comparison in Portal. {compileError.Message}", compileError);
        }

        result.Applied = true;
        result.Verified = true;
        result.Mapping.Status = "Equal";
    }

    private static string RequireNamedValueFile(Workspace workspace, MappedObject mapping, string fileName)
    {
        ValidatePackageSegment(fileName);
        if (!fileName.EndsWith(".nvt", StringComparison.OrdinalIgnoreCase))
            fileName += ".nvt";
        var root = new DirectoryInfo(workspace.RootPath.ToString());
        var directory = new DirectoryInfo(mapping.DirectoryPath.ToString());
        var prefix = root.FullName.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!SameName(directory.FullName.TrimEnd(Path.DirectorySeparatorChar), root.FullName.TrimEnd(Path.DirectorySeparatorChar))
            && !directory.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The mapped file must be inside the selected workspace.");
        for (var current = directory; current != null; current = current.Parent)
            RejectReparsePoint(current);
        var file = new FileInfo(Path.Combine(directory.FullName, fileName));
        RejectReparsePoint(file);
        return file.FullName;
    }

    private static byte[] ExportNamedValueBytes(PlcDocument document, DirectoryInfo directory, string name)
    {
        var path = Path.Combine(directory.FullName, name + ".nvt");
        if (File.Exists(path)) File.Delete(path);
        document.ExportAsDocuments(directory, name);
        using var input = File.OpenRead(path);
        return ReadNamedValueBytes(input);
    }

    private static byte[] ReadNamedValueBytes(FileStream file)
    {
        if (file.Length == 0 || file.Length > MaximumNamedValueDocumentSize)
            throw new InvalidOperationException("The .nvt document must be non-empty and no larger than 1 MiB.");
        var buffer = new byte[(int)file.Length];
        using var reader = new BinaryReader(file, Encoding.UTF8, leaveOpen: true);
        var length = reader.Read(buffer, 0, buffer.Length);
        if (length != buffer.Length || file.ReadByte() != -1)
            throw new IOException("The .nvt document changed while it was read.");
        return buffer;
    }

    private static string DecodeNamedValue(byte[] bytes) => new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');

    private sealed class NamedValueRecoveryException : InvalidOperationException
    {
        internal NamedValueRecoveryException(string message, Exception innerException) : base(message, innerException) { }
    }
}
