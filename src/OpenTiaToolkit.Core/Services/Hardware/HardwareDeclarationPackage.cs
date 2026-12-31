using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using OpenTiaToolkit.Core.Commands;

namespace OpenTiaToolkit.Core.Services;

internal static class HardwareDeclarationPackage
{
    internal const string BaseName = "Hardware";
    internal const string Yaml = BaseName + ".yml";
    internal const string Lock = BaseName + ".tia.lock.json";
    internal const string Manifest = BaseName + ".opentia.json";
    internal const string Log = "log_export_" + BaseName + ".hwd.log";

    internal static HardwareDeclarationDocument ReadExport(DirectoryInfo stage, CancellationToken token = default)
    {
        var entries = stage.GetFileSystemInfos();
        if (entries.Length != 3 || new[] { Yaml, Lock, Log }.Except(entries.Select(e => e.Name)).Any())
            throw new InvalidDataException("Expected exactly the Siemens YAML, lock file and export log.");
        foreach (var entry in entries)
        {
            VciObjectPackage.RejectReparsePoint(entry);
            if (entry is not FileInfo file)
                throw new InvalidDataException($"Expected a regular hardware declaration file '{entry.Name}'.");
            if (file.Name == Log) WaitForLog(file, token);
        }

        return new HardwareDeclarationDocument(Read(stage, Yaml), Read(stage, Lock));
    }

    private static byte[] Read(DirectoryInfo stage, string name) =>
        TextExchangeFiles.Read(new FileInfo(Path.Combine(stage.FullName, name)));

    internal static void WriteManifest(DirectoryInfo stage, string nativeState, string[] inventory, HardwareDeclarationDocument document,
        string[]? startdriveDevices = null, string[]? knownFailsafeDevices = null)
    {
        var exported = document.DeviceNames;
        var data = CommandArtifactSupport.SerializeJson(new
        {
            schemaVersion = 1,
            yamlSha256 = document.YamlHash,
            lockSha256 = document.LockHash,
            nativeState,
            inventory,
            startdriveDevices,
            knownFailsafeDevices,
            exportedDevices = exported,
            skippedDevices = Skipped(inventory, exported)
        });
        using var file = new FileStream(Path.Combine(stage.FullName, Manifest), FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(file, data);
    }

    // A directory listing can still report zero bytes when Siemens returns. Check the
    // open handle and wait briefly for a pending writer without reading an unfinished log.
    internal static void WaitForLog(FileInfo file, CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length > 0) return;
                if (attempt == 60) throw new InvalidDataException("The Siemens hardware declaration log is empty.");
            }
            catch (IOException ex) when (attempt < 60 && (ex.HResult & 0xffff) == 32)
            {
                // ERROR_SHARING_VIOLATION while the exporter still holds its write handle.
            }
            token.WaitHandle.WaitOne(50);
        }
    }

    internal static string[] Skipped(string[] inventory, string[] exported)
    {
        var remaining = inventory.ToList();
        foreach (var name in exported)
            if (!remaining.Remove(name))
                throw new InvalidDataException("The exported devices do not match the selected project's inventory.");
        return remaining.ToArray();
    }
}
