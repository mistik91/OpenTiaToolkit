using OpenTiaToolkit.Core.Commands;
using System;
using System.IO;
using System.Text.Json;

namespace OpenTiaToolkit.Core.Services;

internal static class TextExchangeFiles
{
    internal const int MaximumInputBytes = 32 * 1024 * 1024;

    internal static FileInfo Input(string path, string extension, Action<string, bool>? check)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException($"Supply a {extension} input file.");
        var file = new FileInfo(path);
        RequireExtension(file, extension);
        check?.Invoke(file.FullName, false);
        if (!file.Exists) throw new FileNotFoundException("The selected exchange file does not exist.", file.FullName);
        CheckAncestors(file.Directory);
        VciObjectPackage.RejectReparsePoint(file);
        return file;
    }

    internal static FileInfo NewFile(string path, string extension, Action<string, bool>? check)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException($"Supply a {extension} output file.");
        var file = new FileInfo(path);
        RequireExtension(file, extension);
        RequireNewPath(file.FullName, file.Directory, check);
        return file;
    }

    internal static DirectoryInfo NewDirectory(string path, Action<string, bool>? check)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Supply an output directory.");
        var directory = new DirectoryInfo(path);
        RequireNewPath(directory.FullName, directory.Parent, check);
        return directory;
    }

    internal static byte[] Read(FileInfo file)
    {
        using var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length == 0 || stream.Length > MaximumInputBytes)
            throw new InvalidDataException("The exchange file must be nonempty and at most 32 MiB.");
        using var bytes = new MemoryStream((int)stream.Length);
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    internal static string Hash(object data) =>
        PlcWorkflowPrimitives.Hash(JsonSerializer.SerializeToUtf8Bytes(data));

    internal static DirectoryInfo CreateStage(DirectoryInfo? parent = null, Action<string, bool>? check = null)
    {
        var path = Path.Combine(parent?.FullName ?? Path.GetTempPath(), ".ott-text-exchange-" + Guid.NewGuid().ToString("N"));
        check?.Invoke(path, true);
        return Directory.CreateDirectory(path);
    }

    internal static void Cleanup(DirectoryInfo stage)
    {
        try { stage.Delete(recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void RequireExtension(FileInfo file, string extension)
    {
        if (!string.Equals(file.Extension, extension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Use a {extension} file.");
    }

    private static void RequireNewPath(string path, DirectoryInfo? parent, Action<string, bool>? check)
    {
        check?.Invoke(path, true);
        if (parent?.Exists != true) throw new DirectoryNotFoundException("The parent directory must already exist.");
        CheckAncestors(parent);
        if (File.Exists(path) || Directory.Exists(path))
            throw new IOException($"Choose a new output path. '{path}' already exists.");
    }

    private static void CheckAncestors(DirectoryInfo? directory)
    {
        for (var ancestor = directory; ancestor != null; ancestor = ancestor.Parent)
            VciObjectPackage.RejectReparsePoint(ancestor);
    }
}
