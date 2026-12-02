using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace OpenTiaToolkit.Core.Services;

internal sealed class LibraryTextWorkbook
{
    private static readonly XNamespace SheetNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace OfficeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly Regex CellAddress = new(@"\A([A-Z]{1,3})([1-9][0-9]{0,6})\z", RegexOptions.CultureInvariant);
    private static readonly Regex Substitution = new(@"<ref\b[^<>]*>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    private const string UserSheet = "User Texts";
    private const string SystemSheet = "System Texts";
    private readonly Dictionary<string, WorkbookSheet> _sheets;
    private readonly SortedDictionary<string, string> _properties;

    private LibraryTextWorkbook(Dictionary<string, WorkbookSheet> sheets, SortedDictionary<string, string> properties)
    {
        _sheets = sheets;
        _properties = properties;
        Fingerprint = TextExchangeFiles.Hash(new
        {
            Properties = properties,
            Sheets = sheets.OrderBy(sheet => sheet.Key, StringComparer.Ordinal).Select(sheet => new
            {
                sheet.Key,
                sheet.Value.Headers,
                Rows = sheet.Value.Rows.OrderBy(row => row.Key, StringComparer.Ordinal).Select(row => row.Value.Cells)
            })
        });
    }

    internal string Fingerprint { get; }
    internal int UserRowCount => _sheets[UserSheet].Rows.Count;

    internal static LibraryTextWorkbook Read(byte[] bytes, string sourceCulture, IReadOnlyList<string> targets)
    {
        using var buffer = new MemoryStream(bytes, writable: false);
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);
        var parts = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        const long maxExpandedBytes = 128L * 1024 * 1024;
        long total = 0;
        foreach (var part in zip.Entries)
        {
            if (part.FullName.Contains("\\") || part.FullName.Split('/').Any(piece => piece.Length == 0 || piece == "." || piece == "..")
                || parts.ContainsKey(part.FullName) || part.FullName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)
                || part.FullName.StartsWith("xl/externalLinks/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The workbook contains unsupported or duplicate package parts.");
            total += part.Length;
            if (parts.Count >= 128 || part.Length > TextExchangeFiles.MaximumInputBytes || total > maxExpandedBytes)
                throw new InvalidDataException("The workbook exceeds the supported spreadsheet limits.");
            parts.Add(part.FullName, part);
        }

        foreach (var part in parts.Values.Where(part => part.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)))
        {
            if (Load(part).Descendants(PackageRelationships + "Relationship")
                .Any(element => string.Equals((string?)element.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("External workbook relationships are unsupported.");
        }

        var workbook = LoadPart(parts, "xl/workbook.xml");
        var relationships = LoadPart(parts, "xl/_rels/workbook.xml.rels")
            .Descendants(PackageRelationships + "Relationship").ToDictionary(rel => Attribute(rel, "Id"), StringComparer.Ordinal);
        var shared = parts.TryGetValue("xl/sharedStrings.xml", out var strings)
            ? Load(strings).Root!.Elements(SheetNamespace + "si").Select(RunText).ToArray() : Array.Empty<string>();
        var headers = new[] { "Category", "ViewPath", "Internal ID", "Substitutions", sourceCulture + "*" };
        var sheets = new Dictionary<string, WorkbookSheet>(StringComparer.Ordinal);
        var usedParts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in workbook.Descendants(SheetNamespace + "sheet"))
        {
            string name = Attribute(sheet, "name");
            if (name is not (UserSheet or SystemSheet) || sheets.ContainsKey(name))
                throw new InvalidDataException("Supply a Siemens library workbook with the User Texts and System Texts sheets.");
            if (!relationships.TryGetValue(Attribute(sheet, OfficeRelationships + "id"), out var relationship) ||
                Attribute(relationship, "Type") != OfficeRelationships.NamespaceName + "/worksheet")
                throw new InvalidDataException("A library worksheet relationship is invalid.");
            string part = Attribute(relationship, "Target");
            part = part.StartsWith("/", StringComparison.Ordinal) ? part.Substring(1) : "xl/" + part;
            if (!part.StartsWith("xl/worksheets/", StringComparison.Ordinal) || !usedParts.Add(part))
                throw new InvalidDataException("The workbook must contain distinct native library worksheets.");
            sheets.Add(name, ReadSheet(LoadPart(parts, part), shared, headers, targets));
        }
        if (sheets.Count != 2 || parts.Keys.Count(part => part.StartsWith("xl/worksheets/", StringComparison.OrdinalIgnoreCase)
            && part.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) != 2)
            throw new InvalidDataException("The workbook must contain exactly the two native library worksheets.");

        var properties = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in LoadPart(parts, "docProps/custom.xml").Root!.Elements())
            properties.Add(Attribute(property, "name"), property.Elements().Single().Name + "=" + property.Value);
        if (!properties.ContainsKey("TIA_Version"))
            throw new InvalidDataException("The workbook is missing the Siemens TIA_Version property.");
        return new LibraryTextWorkbook(sheets, properties);
    }

    internal LibraryTextChange[] ReviewTranslations(LibraryTextWorkbook edited)
    {
        if (!_properties.SequenceEqual(edited._properties))
            throw new InvalidDataException("The translated workbook changed the Siemens workbook metadata.");

        var changes = new List<LibraryTextChange>();
        foreach (var (name, sheet) in _sheets.Select(pair => (pair.Key, pair.Value)))
        {
            var next = edited._sheets[name];
            if (!sheet.Headers.SequenceEqual(next.Headers) || sheet.Rows.Count != next.Rows.Count)
                throw new InvalidDataException($"Workbook sheet '{name}' changed its columns or row inventory.");
            foreach (var original in sheet.Rows.OrderBy(row => row.Key, StringComparer.Ordinal))
            {
                if (!next.Rows.TryGetValue(original.Key, out var updated))
                    throw new InvalidDataException($"Workbook sheet '{name}' changed an internal row identity.");
                for (int column = 0; column < sheet.Headers.Length; column++)
                {
                    string before = original.Value.Cells[column];
                    string after = updated.Cells[column];
                    if (before == after) continue;
                    bool editable = name == UserSheet && column >= 5 && !sheet.Headers[column].StartsWith("ref=", StringComparison.Ordinal);
                    if (!editable)
                        throw new InvalidDataException($"Workbook sheet '{name}' changed identity, source text, substitution metadata or system text.");
                    if (string.IsNullOrWhiteSpace(after))
                        throw new InvalidDataException($"Clearing the '{sheet.Headers[column]}' translation of '{updated.Cells[1]}' is unsupported.");
                    VerifySubstitutions(original.Value.Cells, sheet.Headers, before, after);
                    changes.Add(new LibraryTextChange(updated.Cells[0], updated.Cells[1], sheet.Headers[column],
                        updated.Cells[4], before, after));
                }
            }
        }
        return changes.ToArray();
    }

    private static WorkbookSheet ReadSheet(XDocument document, string[] shared, string[] expectedHeaders, IReadOnlyList<string> targets)
    {
        var data = document.Root?.Element(SheetNamespace + "sheetData") ?? throw new InvalidDataException("A library worksheet is missing sheet data.");
        var rows = data.Elements(SheetNamespace + "row").Where(row => row.Elements(SheetNamespace + "c").Any()).ToArray();
        if (rows.Length == 0 || rows.Length > 100_000 || Attribute(rows[0], "r") != "1")
            throw new InvalidDataException("A library worksheet must contain its native header and at most 100,000 rows.");
        var headerCells = ReadRow(rows[0], shared);
        int firstReference = expectedHeaders.Length + targets.Count;
        if (headerCells.Count < firstReference || headerCells.Count > 256)
            throw new InvalidDataException("The library workbook columns do not match the selected translation cultures.");
        var headers = Enumerable.Range(0, headerCells.Count).Select(index => Value(headerCells, index)).ToArray();
        var observedTargets = headers.Skip(expectedHeaders.Length).Take(targets.Count);
        if (!headers.Take(expectedHeaders.Length).SequenceEqual(expectedHeaders) ||
            !observedTargets.OrderBy(culture => culture, StringComparer.Ordinal).SequenceEqual(targets.OrderBy(culture => culture, StringComparer.Ordinal)) ||
            !headers.Skip(firstReference).Select((header, index) => header == $"ref=\"{index}\"").All(matches => matches))
            throw new InvalidDataException("The library workbook headers or cultures do not match the exported workbook.");

        var identities = new Dictionary<string, WorkbookRow>(StringComparer.Ordinal);
        var seenRows = new HashSet<string>(StringComparer.Ordinal) { "1" };
        foreach (var row in rows.Skip(1))
        {
            if (!seenRows.Add(Attribute(row, "r")))
                throw new InvalidDataException("A workbook worksheet repeats a row number.");
            var cells = ReadRow(row, shared);
            if (cells.Values.All(string.IsNullOrEmpty)) continue;
            if (cells.Keys.Any(index => index >= headers.Length))
                throw new InvalidDataException("A library workbook row contains an unexpected column.");
            var values = Enumerable.Range(0, headers.Length).Select(index => Value(cells, index)).ToArray();
            if (values.Take(3).Any(string.IsNullOrWhiteSpace) || identities.ContainsKey(values[2]))
                throw new InvalidDataException("A library workbook row is missing native identity fields or repeats an internal ID.");
            identities.Add(values[2], new WorkbookRow(values));
        }
        return new WorkbookSheet(headers, identities);
    }

    private static Dictionary<int, string> ReadRow(XElement row, string[] shared)
    {
        var cells = new Dictionary<int, string>();
        var rowNumber = Attribute(row, "r");
        foreach (var cell in row.Elements(SheetNamespace + "c"))
        {
            var address = CellAddress.Match(Attribute(cell, "r"));
            if (!address.Success || address.Groups[2].Value != rowNumber || cell.Element(SheetNamespace + "f") != null)
                throw new InvalidDataException("Library worksheets require valid cell addresses and literal text cells.");
            int column = address.Groups[1].Value.Aggregate(0, (index, letter) => index * 26 + letter - 'A' + 1) - 1;
            var raw = cell.Element(SheetNamespace + "v")?.Value;
            var kind = (string?)cell.Attribute("t");
            string value = kind switch
            {
                "s" when int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int index) && index < shared.Length => shared[index],
                "inlineStr" when cell.Element(SheetNamespace + "is") is { } inline => RunText(inline),
                "str" => raw ?? "",
                null or "n" when string.IsNullOrEmpty(raw) => "",
                _ => throw new InvalidDataException("Use literal text cells in the library workbook.")
            };
            if (cells.ContainsKey(column)) throw new InvalidDataException("A library worksheet repeats a cell address.");
            cells.Add(column, value);
        }
        return cells;
    }

    private static void VerifySubstitutions(string[] cells, string[] headers, string before, string after)
    {
        var expected = Substitution.Matches(before).Cast<Match>().Select(match => match.Value).OrderBy(value => value, StringComparer.Ordinal).ToArray();
        var observed = Substitution.Matches(after).Cast<Match>().Select(match => match.Value).OrderBy(value => value, StringComparer.Ordinal);
        bool hasReferences = cells[3].Length != 0 || headers.Select((header, index) => (header, index))
            .Any(item => item.header.StartsWith("ref=", StringComparison.Ordinal) && cells[item.index].Length != 0);
        if (!expected.SequenceEqual(observed) || (hasReferences && expected.Length == 0))
            throw new InvalidDataException($"The translated text of '{cells[1]}' has changed or unsupported substitution placeholders.");
    }

    private static string RunText(XElement element) => string.Concat(element.Elements().Select(child =>
        child.Name == SheetNamespace + "t" ? child.Value :
        child.Name == SheetNamespace + "r" ? child.Element(SheetNamespace + "t")?.Value : null));

    private static string Value(Dictionary<int, string> cells, int index) => cells.TryGetValue(index, out var value) ? value : "";

    private static string Attribute(XElement element, XName name) =>
        (string?)element.Attribute(name) ?? throw new InvalidDataException($"A workbook element is missing '{name.LocalName}'.");

    private static XDocument LoadPart(Dictionary<string, ZipArchiveEntry> parts, string name) =>
        parts.TryGetValue(name, out var part) ? Load(part) : throw new InvalidDataException($"The workbook is missing '{name}'.");

    private static XDocument Load(ZipArchiveEntry part)
    {
        using var stream = part.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = TextExchangeFiles.MaximumInputBytes
        });
        return XDocument.Load(reader);
    }

    private sealed class WorkbookSheet(string[] headers, Dictionary<string, WorkbookRow> rows)
    {
        public string[] Headers { get; } = headers;
        public Dictionary<string, WorkbookRow> Rows { get; } = rows;
    }

    private sealed class WorkbookRow(string[] cells)
    {
        public string[] Cells { get; } = cells;
    }
}

internal sealed class LibraryTextChange(string category, string path, string culture, string source, string before, string after)
{
    public string Category { get; } = category;
    public string Path { get; } = path;
    public string Culture { get; } = culture;
    public string Source { get; } = source;
    public string Before { get; } = before;
    public string After { get; } = after;
}
