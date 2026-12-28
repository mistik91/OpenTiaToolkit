using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using YamlDotNet.RepresentationModel;

namespace OpenTiaToolkit.Core.Services;

internal static class HardwareDeclarationPackage
{
    internal const string BaseName = "Hardware";
    internal const string Yaml = BaseName + ".yml";
    internal const string Lock = BaseName + ".tia.lock.json";
    internal const string Log = "log_export_" + BaseName + ".hwd.log";

    internal static string[] ReadDeviceNames(DirectoryInfo stage, CancellationToken token = default)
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

        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(stage.FullName, Lock)));
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in json.RootElement.GetProperty("TiaImExEntries").EnumerateArray())
        {
            string? reference = entry.GetProperty("Ref").GetString();
            if (string.IsNullOrWhiteSpace(reference) || reference!.Contains("/")) continue;
            string? name = entry.GetProperty("Parameters").GetProperty("Name").GetString();
            if (string.IsNullOrWhiteSpace(name) || names.ContainsKey(reference))
                throw new InvalidDataException("Missing or ambiguous hardware declaration lock entry.");
            names.Add(reference, name!);
        }

        var stream = new YamlStream();
        using var reader = File.OpenText(Path.Combine(stage.FullName, Yaml));
        stream.Load(reader);
        if (stream.Documents.Count != 1 || stream.Documents[0].RootNode is not YamlMappingNode root ||
            !root.Children.TryGetValue("Devices", out var value) || value is not YamlSequenceNode devices ||
            devices.Children.Count == 0)
            throw new InvalidDataException("Siemens exported no usable hardware devices.");

        var exported = new List<string>();
        foreach (var device in devices.Children)
        {
            if (device is not YamlMappingNode mapping || !mapping.Children.TryGetValue("Name", out var id) ||
                id is not YamlScalarNode scalar || scalar.Value == null || !names.TryGetValue(scalar.Value, out var name))
                throw new InvalidDataException("A YAML device has no unique name in the Siemens lock file.");
            names.Remove(scalar.Value);
            exported.Add(name);
        }
        return exported.ToArray();
    }

    // A directory listing can still report zero bytes when Siemens returns. Check the
    // open handle and wait briefly for a pending writer without reading an unfinished log.
    private static void WaitForLog(FileInfo file, CancellationToken token)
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
