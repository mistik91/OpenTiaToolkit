using OpenTiaToolkit.Core.Models;
using Microsoft.Extensions.Logging;
using OpenTiaToolkit.Core.Abstractions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Commands.Hmi
{
    /// <summary>
    /// Command to list Unified HMI tags.
    /// </summary>
    public class ListHmiTagsCommand : IContextualCommand
    {
        private readonly IHmiService _hmiService;

        public ListHmiTagsCommand(IHmiService hmiService)
        {
            _hmiService = hmiService;
        }

        public string Name => "list-hmi-tags";

        public string Description => "Lists tags in a Unified HMI";

        public CommandSchema Schema => new CommandSchema(
            Description,
            new[]
            {
                new CommandParameter("hmi-name", CommandParameterType.String, "The Unified HMI name", required: true),
                new CommandParameter("filter", CommandParameterType.String, "Optional text filter within the selected scope; it does not authorize a full-tree scan", required: false),
                new CommandParameter("root-path", CommandParameterType.String, "Optional tag path to enumerate only that subtree", required: false),
                new CommandParameter("allow-full-scan", CommandParameterType.Boolean, "Allow scanning the full HMI tag tree when root-path is omitted", required: false, defaultValue: false),
                new CommandParameter("max-results", CommandParameterType.Integer, "Maximum number of tags to return during enumeration", required: false, defaultValue: 200),
                new CommandParameter("max-scanned", CommandParameterType.Integer, "Optional positive limit on tags inspected, including nonmatches. An incomplete scan fails without writing partial results.", required: false),
                new CommandParameter("snapshot-mode", CommandParameterType.String, "live reads current tags. capture reads the entire scope up to max-scanned, even after max-results, and stores one snapshot. reuse searches it in this HMI session. Recapture after edits.", required: false, defaultValue: "live"),
                new CommandParameter("max-depth", CommandParameterType.Integer, "Maximum member depth to traverse from the selected root", required: false, defaultValue: 4),
                new CommandParameter("include-details", CommandParameterType.Boolean, "Read detailed tag metadata such as display name and data type", required: false, defaultValue: true),
                new CommandParameter("include-display-names", CommandParameterType.Boolean, "Read and search multilingual display names when details are enabled. Disable to keep type and table metadata without reading labels.", required: false, defaultValue: true),
                new CommandParameter("include-logging-counts", CommandParameterType.Boolean, "Read logging tag counts for returned tags", required: false, defaultValue: false),
                new CommandParameter("output-path", CommandParameterType.Path, "Optional CSV file or folder path for large tag lists", required: false)
            });

        public Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger)
        {
            return ExecuteAsync(args, logger, CommandExecutionContext.None);
        }

        public async Task<CommandResult> ExecuteAsync(CommandArgs args, ILogger logger, CommandExecutionContext context)
        {
            context.StartCommand(Name, "Listing Unified HMI tags.");
            var hmiName = args.GetString("hmi-name");
            if (string.IsNullOrWhiteSpace(hmiName))
            {
                return CommandResult.CreateFailure("Missing required parameter: hmi-name");
            }

            var rootPath = args.Has("root-path") ? args.GetString("root-path") : null;
            var trimmedRootPath = rootPath?.Trim();
            // A path made entirely of separators normalizes to the full tree.
            var hasRootPath = trimmedRootPath?.Any(c => c != '.' && c != '/' && c != '\\' && !char.IsWhiteSpace(c)) == true;
            if (!hasRootPath && !args.GetBool("allow-full-scan", false))
            {
                return CommandResult.CreateFailure(
                    "Refusing to scan the complete Unified HMI tag tree without allow-full-scan=true. A filter narrows returned matches but does not scope tree traversal. Provide a concrete root-path for a known tag/subtree, or opt into a bounded full scan with max-results and max-depth.",
                    new
                    {
                        safetyBlocked = true,
                        blockedReason = "full-hmi-tag-scan",
                        recommendedNextAction = "retry-with-root-path-or-allow-full-scan"
                    });
            }

            var maxResults = args.GetInt("max-results", 200);
            if (maxResults < 1)
            {
                return CommandResult.CreateFailure("Parameter max-results must be greater than zero.");
            }

            int? maxScanned = args.Has("max-scanned") ? args.GetInt("max-scanned") : null;
            if (maxScanned is < 1)
            {
                return CommandResult.CreateFailure("Parameter max-scanned must be greater than zero.");
            }

            var snapshotMode = args.GetString("snapshot-mode", "live").Trim().ToLowerInvariant() switch
            {
                "live" => HmiTagSnapshotMode.Live,
                "capture" => HmiTagSnapshotMode.Capture,
                "reuse" => HmiTagSnapshotMode.Reuse,
                _ => (HmiTagSnapshotMode?)null
            };
            if (snapshotMode == null)
                return CommandResult.CreateFailure("Parameter snapshot-mode must be live, capture or reuse.");
            if (snapshotMode == HmiTagSnapshotMode.Capture && !maxScanned.HasValue)
                return CommandResult.CreateFailure("Snapshot capture requires a positive max-scanned.");

            var maxDepth = args.GetInt("max-depth", 4);
            if (maxDepth < 0)
            {
                return CommandResult.CreateFailure("Parameter max-depth cannot be negative.");
            }

            void ReportScan(int scanned, int matched)
            {
                context.Progress?.Report(new CommandProgressUpdate(
                    $"Scanned {scanned} Unified HMI tags, matched {matched}.", stage: "list-tags",
                    scanned: scanned, matched: matched));
                context.ThrowIfCancellationRequested();
            }

            ReportScan(0, 0);
            if (!_hmiService.IsHmiOpen || !string.Equals(_hmiService.CurrentHmiName, hmiName, StringComparison.OrdinalIgnoreCase))
            {
                if (snapshotMode == HmiTagSnapshotMode.Reuse)
                    return CommandResult.CreateFailure("Snapshot reuse requires the same open HMI. Capture a snapshot in the intended session first.");
                context.Checkpoint($"Opening Unified HMI: {hmiName}.", 20, "open-hmi");
                var opened = await _hmiService.OpenUnifiedHmiAsync(hmiName);
                if (!opened)
                {
                    return CommandResult.CreateFailure($"Failed to open Unified HMI: {hmiName}");
                }
            }

            var options = new HmiTagBrowseOptions
            {
                Filter = args.Has("filter") ? args.GetString("filter") : null,
                RootPath = hasRootPath ? trimmedRootPath : null,
                MaxResults = maxResults,
                MaxScanned = maxScanned,
                SnapshotMode = snapshotMode.Value,
                CancellationToken = context.CancellationToken,
                ReportProgress = context.Progress == null ? null : ReportScan,
                MaxDepth = maxDepth,
                IncludeDetails = args.GetBool("include-details", true),
                IncludeDisplayNames = args.GetBool("include-display-names", true),
                IncludeLoggingCounts = args.GetBool("include-logging-counts", false)
            };

            context.Checkpoint("Reading Unified HMI tags.", 55, "list-tags");
            IReadOnlyList<HmiTagInfo> tags;
            try
            {
                tags = await _hmiService.GetTagsAsync(options);
            }
            catch (HmiTagScanLimitException limit)
            {
                return CommandResult.CreateFailure(limit.Message, new
                {
                    scanIncomplete = true,
                    scanned = limit.Scanned,
                    matched = limit.Matched
                });
            }
            catch (HmiTagSnapshotException unavailable)
            {
                return CommandResult.CreateFailure(unavailable.Message);
            }

            context.ThrowIfCancellationRequested();
            var limitNote = tags.Count >= options.MaxResults.GetValueOrDefault(int.MaxValue)
                ? $" (limited to {options.MaxResults})"
                : string.Empty;
            var message = $"Found {tags.Count} Unified HMI tag(s){limitNote}";
            if (options.SnapshotStartedUtc is { } started)
                message += snapshotMode == HmiTagSnapshotMode.Capture
                    ? $". Snapshot captured starting at {started:O}"
                    : $". Reused snapshot captured starting at {started:O}. Recapture to include later edits";

            if (args.Has("output-path") || CommandArtifactSupport.ExceedsInlineThreshold(tags, message))
            {
                context.Checkpoint("Writing Unified HMI tags CSV artifact.", 85, "write-artifact");
                var outputPath = CommandArtifactSupport.ResolveOutputPath(args.Has("output-path")
                    ? args.GetString("output-path")
                    : CommandArtifactSupport.CreateDefaultArtifactPath(Name, ".csv"),
                    "unified_hmi_tags.csv");
                var bytesWritten = WriteTagsCsv(tags, outputPath);
                var artifact = CommandArtifactSupport.CreateCsvArtifact(
                    outputPath,
                    "unified-hmi-tags",
                    bytesWritten,
                    tags.Count,
                    args.Has("output-path"),
                    CsvColumns,
                    new
                    {
                        hmiName,
                        options.Filter,
                        options.RootPath,
                        options.MaxResults,
                        options.MaxDepth,
                        options.IncludeDetails,
                        options.IncludeLoggingCounts,
                        limited = tags.Count >= options.MaxResults.GetValueOrDefault(int.MaxValue)
                    });

                context.CompleteCommand(Name, $"{message}. CSV written to: {outputPath}");
                return CommandResult.CreateSuccess(artifact, $"{message}. CSV written to: {outputPath}");
            }

            context.CompleteCommand(Name, message);
            return CommandResult.CreateSuccess(tags, message);
        }

        private static readonly IReadOnlyList<string> CsvColumns = new[]
        {
            "Path",
            "Name",
            "DisplayName",
            "DataType",
            "HmiDataType",
            "TagTableName",
            "HasMembers",
            "MemberCount",
            "LoggingTagCount"
        };

        private static long WriteTagsCsv(IEnumerable<HmiTagInfo> tags, string outputPath)
        {
            CommandArtifactSupport.EnsureParentDirectory(outputPath);

            using (var writer = new StreamWriter(outputPath, append: false, encoding: new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                writer.WriteLine(string.Join(",", CsvColumns));
                foreach (var tag in tags)
                {
                    CommandArtifactSupport.WriteCsvRow(writer, new[]
                    {
                        tag.Path,
                        tag.Name,
                        tag.DisplayName,
                        tag.DataType,
                        tag.HmiDataType,
                        tag.TagTableName,
                        tag.HasMembers.ToString(),
                        tag.MemberCount.ToString(),
                        tag.LoggingTagCount.ToString()
                    });
                }
            }

            return new FileInfo(outputPath).Length;
        }
    }
}
