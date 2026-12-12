using OpenTiaToolkit.Core.Models;
using System;
using System.Collections.Generic;

namespace OpenTiaToolkit.Core.Services;

/// <summary>One explicit point-in-time capture per HMI selection. Never retain Siemens objects.</summary>
internal sealed class HmiTagSnapshotStore
{
    internal sealed class Snapshot(HmiTagBrowseOptions options, string root)
    {
        internal readonly DateTimeOffset StartedUtc = DateTimeOffset.UtcNow;
        internal readonly string Root = root;
        internal readonly int MaxDepth = options.MaxDepth ?? int.MaxValue;
        internal readonly bool Details = options.IncludeDetails;
        internal readonly bool DisplayNames = options.IncludeDetails && options.IncludeDisplayNames;
        internal readonly bool Logging = options.IncludeLoggingCounts;
        internal readonly List<Row> Rows = new();
    }

    internal readonly struct Row(int depth, string path, HmiTagFields fields, int members, int logging)
    {
        internal readonly int Depth = depth;
        internal readonly string Path = path;
        internal readonly HmiTagFields Fields = fields;
        internal readonly int Members = members;
        internal readonly int Logging = logging;
    }

    private Snapshot? _current;

    internal Snapshot Begin(HmiTagBrowseOptions options, string root)
    {
        if (options.MaxScanned is not > 0)
            throw new HmiTagSnapshotException("Snapshot capture requires a positive max-scanned.");
        // A failed refresh must not expose either the previous snapshot or a partial replacement.
        _current = null;
        return new Snapshot(options, root);
    }

    internal void Publish(Snapshot complete) => _current = complete;

    internal Snapshot Require(HmiTagBrowseOptions options, string root)
    {
        var snapshot = _current ?? throw new HmiTagSnapshotException(
            "No tag snapshot for this HMI selection. Use snapshot-mode=capture with max-scanned first.");
        if (!string.Equals(root, snapshot.Root, StringComparison.Ordinal) ||
            (options.MaxDepth ?? int.MaxValue) > snapshot.MaxDepth ||
            (options.IncludeDetails && !snapshot.Details) ||
            (options.IncludeDetails && options.IncludeDisplayNames && !snapshot.DisplayNames) ||
            (options.IncludeLoggingCounts && !snapshot.Logging))
            throw new HmiTagSnapshotException(
                "The snapshot does not cover this request. Use the same root-path and captured depth and fields or less, or capture again.");
        return snapshot;
    }
}
