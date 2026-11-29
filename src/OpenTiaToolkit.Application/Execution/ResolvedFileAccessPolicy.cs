using OpenTiaToolkit.Contracts.Commands;
using System;
using System.IO;
using System.Linq;

namespace OpenTiaToolkit.Application.Execution;

public sealed class ResolvedFileAccessPolicy
{
    private readonly CommandFilePolicy _policy;

    public ResolvedFileAccessPolicy(CommandFilePolicy policy) =>
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));

    public void Require(string path, bool output)
    {
        var error = Validate(path, output);
        if (error != null)
            throw new FilePolicyDeniedException(error);
    }

    public string? Validate(string path, bool output)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            if (!_policy.AllowedRoots.Any(root => IsUnderRoot(fullPath, root)))
                return $"MCP file policy rejected '{fullPath}'. Allowed roots: {string.Join("; ", _policy.AllowedRoots)}";

            // Check existing ancestors as well as the leaf. Future output directories can
            // be authorized before the worker or Siemens creates them.
            for (var component = fullPath; component != null; component = Path.GetDirectoryName(component))
            {
                FileAttributes attributes;
                try { attributes = File.GetAttributes(component); }
                catch (FileNotFoundException) { continue; }
                catch (DirectoryNotFoundException) { continue; }
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    return $"MCP file policy rejected '{fullPath}' because '{component}' is a reparse point.";
            }

            if (File.Exists(fullPath))
            {
                if (output && !_policy.AllowOverwrite)
                    return $"MCP file policy rejected overwrite of existing file '{fullPath}'. Set OPEN_TIA_MCP_ALLOW_FILE_OVERWRITE=true only when overwrite is intended.";
                long length = new FileInfo(fullPath).Length;
                if (_policy.MaxInputFileBytes > 0 && length > _policy.MaxInputFileBytes)
                    return $"MCP file policy rejected '{fullPath}' because it is {length} bytes; the configured maximum is {_policy.MaxInputFileBytes} bytes.";
            }
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
        {
            return $"MCP file policy rejected '{path}': {ex.Message}";
        }
    }

    private static bool IsUnderRoot(string path, string root)
    {
        var normalized = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var candidate = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(candidate, normalized, StringComparison.OrdinalIgnoreCase) ||
               candidate.StartsWith(normalized + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class FilePolicyDeniedException : InvalidOperationException
{
    public FilePolicyDeniedException(string message) : base(message) { }
}
