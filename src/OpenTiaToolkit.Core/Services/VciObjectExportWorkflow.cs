using OpenTiaToolkit.Core.Models;
using Siemens.Engineering;
using Siemens.Engineering.VersionControl;
using System;
using static OpenTiaToolkit.Core.Services.VciObjectPackage;
using static OpenTiaToolkit.Core.Services.VciService;

namespace OpenTiaToolkit.Core.Services;

internal static class VciObjectExportWorkflow
{
    internal static (VciObjectExport Result, MappedObject Mapping) Export(Workspace workspace, IEngineeringObject target,
        VciObjectTarget selector, string relativeDirectory, string baseName, string format, Action<string, bool>? requireFileAccess)
    {
        ValidatePackageSegment(baseName);
        var root = workspace.RootPath.FullName;
        var packageDirectory = RequireEmptyPackageDirectory(root, relativeDirectory, requireFileAccess);
        var relative = WorkspaceDirectory(root, relativeDirectory);
        MappedObject? mapping = null;
        try
        {
            mapping = workspace.ExportObject(target, relative, baseName, format)
                ?? throw new InvalidOperationException("Siemens did not return a mapping.");
            var status = mapping.GetStatus().CompareState.ToString();
            if (!SameName(status, "Equal"))
                throw new InvalidOperationException($"Siemens reported {status}; the export must report Equal.");
            var files = ReadExportPackage(packageDirectory, mapping.FileNameWithoutExtension, ValidateTarget(selector));
            var info = ToMappingInfo(workspace, mapping, target);
            info.Status = status;
            return (new VciObjectExport { Target = selector, Mapping = info, PackageDirectory = packageDirectory, Files = files }, mapping);
        }
        catch (Exception export)
        {
            try { mapping?.Delete(); }
            catch (Exception cleanup)
            {
                throw new InvalidOperationException($"VCI export verification failed and mapping removal could not be verified. Inspect the workspace and '{packageDirectory}' before retrying.",
                    new AggregateException(export, cleanup));
            }
            throw new InvalidOperationException($"VCI export did not complete. Inspect the workspace and package directory '{packageDirectory}' before retrying. {export.Message}", export);
        }
    }
}
