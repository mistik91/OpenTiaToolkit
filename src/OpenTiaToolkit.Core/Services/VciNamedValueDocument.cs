using OpenTiaToolkit.Core.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace OpenTiaToolkit.Core.Services;

internal static class VciNamedValueDocument
{
    private const string Identifier = @"[A-Za-z_][A-Za-z0-9_]*";
    private const string Member = Identifier + @"\s*:=\s*[+-]?\d+";
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);
    private static readonly Regex Document = new Regex(
        @"\A\s*(?:NAMESPACE\s+(?<namespace>" + Identifier + @"(?:\." + Identifier + @")*)\s+)?TYPE\s+" +
        @"(?:\{\s*PUBLISHED\s*:=\s*'(?<published>TRUE|FALSE)'\s*\}\s*)?(?<type>" + Identifier + @")\s*:\s*" +
        @"(?<base>SINT|INT|DINT|LINT|USINT|UINT|UDINT|ULINT)\s*\(\s*(?<members>" + Member +
        @"(?:\s*,\s*" + Member + @")*)\s*\)\s*(?::=\s*(?<default>" + Identifier +
        @")\s*)?;\s*END_TYPE\b\s*(?<end>END_NAMESPACE\b)?\s*\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);
    private static readonly Regex MemberPattern = new Regex(@"(" + Identifier + @")\s*:=\s*([+-]?\d+)",
        RegexOptions.CultureInvariant, MatchTimeout);

    internal static IReadOnlyList<VciNamedValueChange> Compare(string project, string workspace)
    {
        var before = Parse(project);
        var after = Parse(workspace);
        if (before.Identity != after.Identity || !before.Members.Select(m => m.Name).SequenceEqual(after.Members.Select(m => m.Name)))
            throw new InvalidOperationException("Named Value Type sync supports changing decimal values of existing members. Preserve the namespace, type, base type, attributes, member names and order, and default.");
        return before.Members.Zip(after.Members, (left, right) => new VciNamedValueChange
        {
            Member = left.Name,
            Before = left.Value.ToString(CultureInfo.InvariantCulture),
            After = right.Value.ToString(CultureInfo.InvariantCulture)
        }).Where(change => change.Before != change.After).ToArray();
    }

    private static (string Identity, (string Name, decimal Value)[] Members) Parse(string text)
    {
        var doc = Document.Match(text);
        if (!doc.Success || doc.Groups["namespace"].Success != doc.Groups["end"].Success)
            throw new InvalidOperationException("The file must contain one Named Value Type with decimal integer members.");
        if (string.Equals(doc.Groups["published"].Value, "TRUE", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Published Named Value Types can affect other units. This workflow verifies the selected software unit and requires an unpublished type.");
        var type = doc.Groups["base"].Value.ToUpperInvariant();
        (decimal Min, decimal Max) bounds = type switch
        {
            "SINT" => (sbyte.MinValue, sbyte.MaxValue),
            "INT" => (short.MinValue, short.MaxValue),
            "DINT" => (int.MinValue, int.MaxValue),
            "LINT" => (long.MinValue, long.MaxValue),
            "USINT" => (byte.MinValue, byte.MaxValue),
            "UINT" => (ushort.MinValue, ushort.MaxValue),
            "UDINT" => (uint.MinValue, uint.MaxValue),
            "ULINT" => (ulong.MinValue, ulong.MaxValue),
            _ => throw new InvalidOperationException($"Unsupported integer base type '{type}'.")
        };
        var members = MemberPattern.Matches(doc.Groups["members"].Value).Cast<Match>().Select(member =>
        {
            var name = member.Groups[1].Value;
            if (!decimal.TryParse(member.Groups[2].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
                || value < bounds.Min || value > bounds.Max)
                throw new InvalidOperationException($"Member '{name}' has a decimal value outside the range of {type}.");
            return (Name: name, Value: value);
        }).ToArray();
        var names = new HashSet<string>(members.Select(member => member.Name), StringComparer.OrdinalIgnoreCase);
        var defaultName = doc.Groups["default"].Value;
        if (names.Count != members.Length || (defaultName.Length != 0 && !names.Contains(defaultName)))
            throw new InvalidOperationException("Named Value Type member names must be unique and the default must name a member.");
        return (string.Join("|", doc.Groups["namespace"].Value, doc.Groups["type"].Value, type,
            doc.Groups["published"].Value.ToUpperInvariant(), defaultName), members);
    }
}
