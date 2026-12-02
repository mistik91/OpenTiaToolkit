using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace OpenTiaToolkit.Core.Services;

internal sealed class PlcAlarmTextDocument
{
    private static readonly Regex Substitution = new(@"@[0-9][^@\r\n]*%[^@\r\n]+@", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private readonly YamlMappingNode _source;

    private PlcAlarmTextDocument(YamlMappingNode source, string name, int id, string range,
        SortedDictionary<string, string> comments, PlcAlarmTextEntry[] entries)
    {
        _source = source;
        Name = name;
        Id = id;
        Range = range;
        Comments = comments;
        Entries = entries;
        Cultures = Comments.Keys.Concat(Entries.SelectMany(entry => entry.Text.Keys))
            .Distinct(StringComparer.Ordinal).OrderBy(culture => culture, StringComparer.Ordinal).ToArray();
        Fingerprint = TextExchangeFiles.Hash(new { Name, Id, Range, Comments, Entries });
    }

    public string Name { get; }
    public int Id { get; }
    public string Range { get; }
    public IReadOnlyDictionary<string, string> Comments { get; }
    public IReadOnlyList<PlcAlarmTextEntry> Entries { get; }
    public IReadOnlyList<string> Cultures { get; }
    internal string Fingerprint { get; }

    internal static PlcAlarmTextDocument Parse(byte[] bytes)
    {
        var text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        using var input = new StringReader(text);
        var parser = new Parser(input);
        int depth = 0;
        int remaining = 500_000;
        while (parser.MoveNext())
        {
            if (--remaining < 0 || parser.Current is AnchorAlias ||
                (parser.Current is NodeEvent node && (!node.Anchor.IsEmpty || !node.Tag.IsEmpty)))
                throw new InvalidDataException("The alarm text file contains unsupported YAML aliases, tags or excessive data.");
            if (parser.Current is MappingStart or SequenceStart) depth++;
            if (parser.Current is MappingEnd or SequenceEnd) depth--;
            if (depth > 8) throw new InvalidDataException("The alarm text file is nested too deeply.");
        }

        using var documentReader = new StringReader(text);
        var yaml = new YamlStream();
        yaml.Load(documentReader);
        if (yaml.Documents.Count != 1)
            throw new InvalidDataException("Supply one Siemens alarm text list document.");
        var root = Map(yaml.Documents[0].RootNode, "alarm list", "name", "id", "list_range", "comment", "entries");
        string name = Required(root, "name");
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.IndexOfAny(new[] { '/', '\\' }) >= 0)
            throw new InvalidDataException("The alarm document must declare an exact list name.");
        if (!int.TryParse(Required(root, "id"), NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id < 1)
            throw new InvalidDataException("The alarm document must declare a positive list ID.");
        var range = Required(root, "list_range");
        if (range is not ("Decimal" or "Binary" or "Bit"))
            throw new InvalidDataException($"Unsupported alarm list range '{range}'.");
        if (root["entries"] is not YamlSequenceNode rows)
            throw new InvalidDataException("The alarm document must declare an entry sequence.");
        var entries = rows.Children.Select(row =>
        {
            var fields = Map(row, "alarm entry", "from", "to", "entry");
            return new PlcAlarmTextEntry(Required(fields, "from"), Required(fields, "to"), ReadText(fields["entry"]));
        }).ToArray();
        if (entries.Select(entry => (entry.From, entry.To)).Distinct().Count() != entries.Length)
            throw new InvalidDataException("The alarm document repeats an entry range.");
        return new PlcAlarmTextDocument((YamlMappingNode)yaml.Documents[0].RootNode, name, id, range,
            root.TryGetValue("comment", out var comment) ? ReadText(comment) : new SortedDictionary<string, string>(StringComparer.Ordinal), entries);
    }

    internal IReadOnlyList<PlcAlarmTextChange> ReviewTranslations(PlcAlarmTextDocument edited)
    {
        VciPackageSnapshot.CheckAlarmEdits(_source, edited._source);
        var changes = Entries.Zip(edited.Entries, (before, after) => before.Text.Keys
            .Where(culture => before.Text[culture] != after.Text[culture])
            .Select(culture => new PlcAlarmTextChange(before.From, before.To, culture, before.Text[culture], after.Text[culture])))
            .SelectMany(changes => changes).ToArray();
        foreach (var change in changes)
        {
            if (!Placeholders(change.Before).SequenceEqual(Placeholders(change.After)))
                throw new InvalidDataException($"The '{change.Culture}' translation for range {change.From} through {change.To} changed Siemens substitution tokens.");
        }
        return changes;
    }

    private static IEnumerable<string> Placeholders(string value) =>
        Substitution.Matches(value).Cast<Match>().Select(match => match.Value).OrderBy(token => token, StringComparer.Ordinal);

    private static Dictionary<string, YamlNode> Map(YamlNode node, string label, params string[] allowed)
    {
        if (node is not YamlMappingNode mapping)
            throw new InvalidDataException($"Expected a {label} mapping.");
        var fields = new Dictionary<string, YamlNode>(StringComparer.Ordinal);
        foreach (var field in mapping.Children)
        {
            var key = Scalar(field.Key);
            if (!allowed.Contains(key, StringComparer.Ordinal) || fields.ContainsKey(key))
                throw new InvalidDataException($"Unexpected or duplicate {label} field '{key}'.");
            fields.Add(key, field.Value);
        }

        return fields;
    }

    private static string Required(Dictionary<string, YamlNode> fields, string key) =>
        fields.TryGetValue(key, out var value) && Scalar(value).Length > 0
            ? Scalar(value) : throw new InvalidDataException($"The alarm document is missing '{key}'.");

    private static string Scalar(YamlNode node) => node is YamlScalarNode scalar && scalar.Value != null
        ? scalar.Value : throw new InvalidDataException("Expected a text or numeric alarm document value.");

    private static SortedDictionary<string, string> ReadText(YamlNode node)
    {
        if (node is not YamlMappingNode mapping)
            throw new InvalidDataException("Expected alarm text keyed by culture.");
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in mapping.Children)
        {
            string culture = Scalar(item.Key);
            var canonical = CultureInfo.GetCultureInfo(culture).Name;
            if (canonical.Length == 0 || canonical != culture || result.ContainsKey(culture))
                throw new InvalidDataException($"Invalid or duplicate alarm culture '{culture}'.");
            result.Add(culture, Scalar(item.Value));
        }
        return result;
    }
}

internal sealed class PlcAlarmTextEntry(string from, string to, IReadOnlyDictionary<string, string> text)
{
    public string From { get; } = from;
    public string To { get; } = to;
    public IReadOnlyDictionary<string, string> Text { get; } = text;
}

internal sealed class PlcAlarmTextChange(string from, string to, string culture, string before, string after)
{
    public string From { get; } = from;
    public string To { get; } = to;
    public string Culture { get; } = culture;
    public string Before { get; } = before;
    public string After { get; } = after;
}
