using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenTiaToolkit.Core.Services;

// Siemens returns starts in bytes and lengths in bits. Count a partial final byte once.
internal sealed class HardwareIoRange(string controller, string direction, string module, int start, int lengthBits)
{
    internal string Controller { get; } = controller;
    private string Direction { get; } = direction;
    private string Module { get; } = module;
    private int Start { get; } = start;
    internal long End { get; } = start >= 0 && lengthBits > 0
        ? (long)start + (lengthBits - 1) / 8
        : throw new InvalidDataException($"Invalid IO range at {module}.");

    private int LengthBits { get; } = lengthBits;

    internal static string SnapshotHash(IEnumerable<HardwareIoRange> ranges) =>
        TextExchangeFiles.Hash(ranges.OrderBy(r => r.Controller, System.StringComparer.Ordinal)
            .ThenBy(r => r.Module, System.StringComparer.Ordinal).ThenBy(r => r.Direction, System.StringComparer.Ordinal)
            .ThenBy(r => r.Start).ThenBy(r => r.LengthBits)
            .Select(r => new { r.Controller, r.Module, r.Direction, r.Start, r.LengthBits }).ToArray());

    internal static void CheckOverlaps(IEnumerable<HardwareIoRange> ranges)
    {
        foreach (var group in ranges.GroupBy(r => (r.Controller, r.Direction)))
        {
            HardwareIoRange? previous = null;
            foreach (var current in group.OrderBy(r => r.Start))
            {
                if (previous != null && current.Start <= previous.End)
                    throw new InvalidDataException($"Overlapping {current.Direction} IO on {current.Controller}: " +
                        $"{previous.Module} [{previous.Start}, {previous.End}] and {current.Module} [{current.Start}, {current.End}].");
                previous = current;
            }
        }
    }
}
