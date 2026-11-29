using OpenTiaToolkit.Contracts.Commands;
using OpenTiaToolkit.Application.Execution;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OpenTiaToolkit.MCP.Server
{
    public sealed class McpFileAccessPolicy
    {
        private static readonly HashSet<string> OutputParameterNames =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "output-path",
                "export-path",
                "patch-path",
                "backup-path",
                "working-path",
                "destination-path"
            };

        private readonly ResolvedFileAccessPolicy _policy;
        internal CommandFilePolicy Settings { get; }

        public McpFileAccessPolicy(McpRuntimeOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));

            Settings = new CommandFilePolicy
            {
                AllowedRoots = (options.AllowedFileRoots.Count == 0
                    ? GetDefaultAllowedRoots()
                    : options.AllowedFileRoots)
                    .Where(path => !string.IsNullOrWhiteSpace(path))
                    .Select(Path.GetFullPath)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                MaxInputFileBytes = options.MaxInputFileBytes,
                AllowOverwrite = options.AllowFileOverwrite
            };
            _policy = new ResolvedFileAccessPolicy(Settings);
        }

        public string? Validate(
            CommandDescriptor command,
            IReadOnlyDictionary<string, JsonElement>? arguments)
        {
            if (arguments == null)
            {
                return null;
            }

            foreach (var parameter in command.Parameters.Where(parameter => parameter.Kind == CommandParameterKind.Path))
            {
                if (!arguments.TryGetValue(parameter.Name, out var rawPath) ||
                    rawPath.ValueKind == JsonValueKind.Null ||
                    rawPath.ValueKind == JsonValueKind.Undefined)
                {
                    continue;
                }

                if (rawPath.ValueKind != JsonValueKind.String)
                {
                    return $"MCP file policy rejected {parameter.Name}: expected a string path.";
                }

                var path = rawPath.GetString();
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                var error = _policy.Validate(path!, OutputParameterNames.Contains(parameter.Name));
                if (error != null)
                    return error;
            }

            return null;
        }

        private static IReadOnlyList<string> GetDefaultAllowedRoots()
        {
            return new[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    Path.Combine(Path.GetTempPath(), "OpenTiaToolkit")
                }
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .ToList();
        }

    }
}
