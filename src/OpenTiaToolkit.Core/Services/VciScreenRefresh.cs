using OpenTiaToolkit.Core.Models;
using Siemens.Engineering.VersionControl;
using System;
using System.Collections.Generic;
using System.IO;

namespace OpenTiaToolkit.Core.Services;

internal static class VciScreenRefresh
{
    private const string Kind = "unified-screen";

    internal static void Apply(MappedObject mapping, DirectoryInfo directory, string stem, DirectoryInfo evidence,
        VciPackageSnapshot project, VciPackageSnapshot workspace, List<FileStream> lockedFiles, VciPackageSyncResult result,
        Action<string, bool>? requireFileAccess)
    {
        foreach (var input in lockedFiles)
            requireFileAccess?.Invoke(input.Name, true);
        var backup = evidence.CreateSubdirectory("workspace-before");
        foreach (var input in lockedFiles)
        {
            using var original = File.Create(Path.Combine(backup.FullName, Path.GetFileName(input.Name)));
            input.Position = 0;
            input.CopyTo(original);
        }
        foreach (var input in lockedFiles)
            input.Dispose();
        lockedFiles.Clear();

        if (Read(directory, stem).Fingerprint != workspace.Fingerprint)
            throw new InvalidOperationException("The workspace package changed before refresh. Run and review a new dry run.");
        foreach (var name in workspace.FileNames)
            requireFileAccess?.Invoke(Path.Combine(directory.FullName, name), true);

        try
        {
            mapping.Synchronize(SynchronizationMode.ProjectToWorkspace);
            var status = mapping.GetStatus().CompareState.ToString();
            if (!VciService.SameName(status, "Equal") || Read(directory, stem).Fingerprint != project.Fingerprint)
                throw new InvalidOperationException("The refreshed package did not match the independently exported screen.");
            result.Mapping.Status = status;
            result.Applied = true;
            result.Verified = true;
        }
        catch (Exception refresh)
        {
            try
            {
                Restore(directory, backup, stem, workspace);
            }
            catch (Exception recovery)
            {
                throw new RecoveryException($"Screen refresh failed and recovery could not be verified. The original package is in '{backup.FullName}'.",
                    new AggregateException(refresh, recovery));
            }
            throw new InvalidOperationException($"Screen refresh failed. The original workspace files were restored and hash-verified. Refresh the mapping comparison in Portal. {refresh.Message}", refresh);
        }
    }

    internal static void Restore(DirectoryInfo directory, DirectoryInfo backup, string stem, VciPackageSnapshot original)
    {
        CheckDirectory(directory);
        foreach (var file in backup.EnumerateFiles())
        {
            var destination = new FileInfo(Path.Combine(directory.FullName, file.Name));
            if (destination.Exists)
                VciObjectPackage.RejectReparsePoint(destination);
            file.CopyTo(destination.FullName, overwrite: true);
        }
        if (Read(directory, stem).Fingerprint != original.Fingerprint)
            throw new InvalidOperationException("Workspace package contents differ from the original package manifest.");
    }

    private static VciPackageSnapshot Read(DirectoryInfo directory, string stem)
    {
        CheckDirectory(directory);
        return VciPackageSnapshot.Read(directory, stem, Kind);
    }

    private static void CheckDirectory(DirectoryInfo directory)
    {
        for (var ancestor = directory; ancestor != null; ancestor = ancestor.Parent)
            VciObjectPackage.RejectReparsePoint(ancestor);
    }

    internal sealed class RecoveryException : InvalidOperationException
    {
        internal RecoveryException(string message, Exception innerException) : base(message, innerException) { }
    }
}
