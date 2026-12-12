using OpenTiaToolkit.Core.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace OpenTiaToolkit.Core.Services;

internal interface IHmiTagSource<TTag> where TTag : class
{
    IEnumerable<TTag> Roots { get; }
    TTag? Find(string normalizedPath);
    HmiTagFields ReadFields(TTag tag, bool includeDetails, bool includeDisplayNames, bool canDescend);
    ICollection<TTag> Members(TTag tag);
    int LoggingCount(TTag tag);
}

internal readonly struct HmiTagFields(string name, string? displayName = null, string? dataType = null,
    string? hmiDataType = null, string? tagTableName = null, bool isScalar = false)
{
    public readonly string Name = name;
    public readonly string? DisplayName = displayName;
    public readonly string? DataType = dataType;
    public readonly string? HmiDataType = hmiDataType;
    public readonly string? TagTableName = tagTableName;
    public readonly bool IsScalar = isScalar;
}

/// <summary>Depth-first tag discovery. Limit in native traversal order, then sort the selected rows.</summary>
internal static class HmiTagBrowser
{
    internal static IReadOnlyList<HmiTagInfo> List<TTag>(this IHmiTagSource<TTag> source,
        HmiTagBrowseOptions options, string normalizedRootPath, HmiTagSnapshotStore? snapshots = null) where TTag : class
    {
        var filter = string.IsNullOrWhiteSpace(options.Filter) ? null : options.Filter!.Trim();
        var maxResults = options.MaxResults is > 0 ? options.MaxResults.Value : int.MaxValue;
        var maxDepth = options.MaxDepth is >= 0 ? options.MaxDepth.Value : int.MaxValue;
        var results = new List<HmiTagInfo>();
        var scanned = 0;
        var matched = 0;
        var clock = options.ReportProgress == null ? null : Stopwatch.StartNew();
        var lastReported = 0;

        options.CancellationToken.ThrowIfCancellationRequested();
        options.SnapshotStartedUtc = null;
        if (options.SnapshotMode != HmiTagSnapshotMode.Live && snapshots == null)
            throw new HmiTagSnapshotException("Tag snapshots require an active HMI session.");
        var capture = options.SnapshotMode == HmiTagSnapshotMode.Capture
            ? snapshots!.Begin(options, normalizedRootPath)
            : null;

        if (options.SnapshotMode == HmiTagSnapshotMode.Reuse)
        {
            var snapshot = snapshots!.Require(options, normalizedRootPath);
            foreach (var row in snapshot.Rows)
            {
                if (row.Depth > maxDepth) continue;
                Inspect();
                if (Matches(row.Path, row.Fields, row.Depth))
                    Add(row.Path, row.Fields, row.Members, row.Logging);
                if (results.Count == maxResults) break;
            }
            options.SnapshotStartedUtc = snapshot.StartedUtc;
        }
        else if (normalizedRootPath.Length == 0)
            VisitAll(source.Roots, string.Empty, 0);
        else if (source.Find(normalizedRootPath) is { } root)
            Visit(root, string.Empty, 0, normalizedRootPath);

        // Check with the host before publishing a snapshot or returning rows to the CSV writer.
        Checkpoint(final: true);
        var sorted = results.Count < 2 ? results : results.OrderBy(row => row.Path, StringComparer.OrdinalIgnoreCase).ToList();
        options.CancellationToken.ThrowIfCancellationRequested();
        if (capture != null)
        {
            snapshots!.Publish(capture);
            options.SnapshotStartedUtc = capture.StartedUtc;
        }

        return sorted;

        void Checkpoint(bool final = false)
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            if (clock == null || lastReported == scanned || (!final && clock.ElapsedMilliseconds < 500)) return;
            options.ReportProgress!(scanned, matched);
            options.CancellationToken.ThrowIfCancellationRequested();
            lastReported = scanned;
            clock.Restart();
        }

        bool Contains(string? value) => value?.IndexOf(filter!, StringComparison.OrdinalIgnoreCase) >= 0;

        bool Matches(string path, HmiTagFields fields, int depth) =>
            filter == null || Contains(path) || (depth == 0 && normalizedRootPath.Length != 0 && Contains(fields.Name)) ||
            (options.IncludeDetails && ((options.IncludeDisplayNames && Contains(fields.DisplayName)) || Contains(fields.DataType) ||
                Contains(fields.HmiDataType) || Contains(fields.TagTableName)));

        void Inspect()
        {
            Checkpoint();
            // Finishing the tree exactly at the limit is a complete search.
            if (scanned == options.MaxScanned)
                throw new HmiTagScanLimitException(scanned, matched);
            scanned++;
        }

        void Add(string path, HmiTagFields fields, int members, int logging)
        {
            matched++;
            if (results.Count == maxResults) return;
            results.Add(new HmiTagInfo
            {
                Path = path,
                Name = fields.Name,
                DisplayName = options.IncludeDetails && options.IncludeDisplayNames ? fields.DisplayName : null,
                DataType = options.IncludeDetails ? fields.DataType : null,
                HmiDataType = options.IncludeDetails ? fields.HmiDataType : null,
                TagTableName = options.IncludeDetails ? fields.TagTableName : null,
                HasMembers = options.IncludeDetails && members > 0,
                MemberCount = options.IncludeDetails ? members : 0,
                LoggingTagCount = options.IncludeLoggingCounts ? logging : 0
            });
        }

        void VisitAll(IEnumerable<TTag> tags, string prefix, int depth)
        {
            foreach (var tag in tags)
            {
                Visit(tag, prefix, depth);
                options.CancellationToken.ThrowIfCancellationRequested();
                // Stop before MoveNext can fetch another native tag, including when a child filled the limit.
                if (capture == null && results.Count == maxResults) break;
            }
        }

        void Visit(TTag tag, string prefix, int depth, string? rootPath = null)
        {
            Inspect();
            var canDescend = depth < maxDepth;
            var fields = source.ReadFields(tag, options.IncludeDetails, options.IncludeDisplayNames, canDescend);
            var path = rootPath ?? (string.IsNullOrWhiteSpace(prefix) ? fields.Name : prefix + "." + fields.Name);
            var matches = Matches(path, fields, depth);

            // Only explicit capture visits the whole bounded scope after filling the result limit.
            var descend = canDescend && (capture != null || !matches || results.Count + 1 < maxResults);
            var selected = capture != null || matches;
            var needMembers = !fields.IsScalar && (descend || (selected && options.IncludeDetails));
            var members = needMembers ? source.Members(tag) : null;
            var count = members?.Count ?? 0;
            var logging = selected && options.IncludeLoggingCounts ? source.LoggingCount(tag) : 0;
            capture?.Rows.Add(new HmiTagSnapshotStore.Row(depth, path, fields, count, logging));
            if (matches) Add(path, fields, count, logging);

            if (descend && count > 0)
                VisitAll(members!, path, depth + 1);
        }
    }
}
