using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTiaToolkit.Core.Services;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace OpenTiaToolkit.Tests.Services;

[TestClass]
public sealed class PortableTextExchangeTests
{
    private const string Alarm = """
        name: Example
        id: 730
        list_range: Decimal
        comment:
          en-US: Fixture
        entries:
          - from: 0
            to: 2
            entry:
              en-US: Start @1%6d@
              it-IT: Avvio @1%6d@
        """;

    [DataTestMethod]
    [DataRow("PLC software", "PortableCPU")]
    [DataRow("open global library", "PortableLibrary")]
    public void TargetResolution_RejectsAmbiguousNames(string kind, string target)
    {
        string[] candidates = { $"First/{target}", $"Second/{target}" };

        var exception = Assert.ThrowsException<InvalidOperationException>(
            () => VciService.RequireOne(candidates, kind, target));

        Assert.AreEqual($"The {kind} '{target}' is ambiguous.", exception.Message);
    }

    [TestMethod]
    public void AlarmReview_PreservesEditedReadbackFingerprint()
    {
        var baseline = AlarmDocument(Alarm);
        var translated = AlarmDocument(Alarm.Replace("Avvio", "Inizio"));
        var digest = translated.Fingerprint;

        var changes = baseline.ReviewTranslations(translated);

        Assert.AreEqual("it-IT", changes.Single().Culture);
        Assert.AreEqual("Inizio @1%6d@", changes.Single().After);
        Assert.AreEqual(digest, translated.Fingerprint);
        Assert.AreEqual("Inizio @1%6d@", translated.Entries.Single().Text["it-IT"]);
        Assert.AreNotEqual(baseline.Fingerprint, translated.Fingerprint);
    }

    [DataTestMethod]
    [DataRow("id: 730", "id: 731")]
    [DataRow("to: 2", "to: 3")]
    [DataRow("it-IT:", "de-DE:")]
    public void AlarmReview_RejectsStructuralChanges(string oldValue, string newValue)
    {
        var baseline = AlarmDocument(Alarm);
        var translated = AlarmDocument(Alarm.Replace(oldValue, newValue));

        Assert.ThrowsException<InvalidOperationException>(() => baseline.ReviewTranslations(translated));
    }

    [TestMethod]
    public void AlarmReview_RejectsChangingSubstitutions()
    {
        var baseline = AlarmDocument(Alarm);
        var translated = AlarmDocument(Alarm.Replace("Avvio @1%6d@", "Avvio @2%6d@"));

        Assert.ThrowsException<InvalidDataException>(() => baseline.ReviewTranslations(translated));
    }

    [DataTestMethod]
    [DataRow("name: Example", "name: &identity Example")]
    [DataRow("list_range: Decimal", "list_range: Other")]
    [DataRow("id: 730", "id: -1")]
    public void AlarmDocument_RejectsUnsupportedSchema(string oldValue, string newValue)
    {
        Assert.ThrowsException<InvalidDataException>(() => AlarmDocument(Alarm.Replace(oldValue, newValue)));
    }

    [TestMethod]
    public void LibraryReview_HandlesLiteralTextComparisons()
    {
        var baseline = NativeWorkbook("Da avviare");
        var edited = NativeWorkbook("007");
        var change = baseline.ReviewTranslations(edited).Single();

        Assert.AreEqual("Da avviare", change.Before);
        Assert.AreEqual("007", change.After);
        Assert.AreEqual("it-IT", change.Culture);
        Assert.AreEqual("Library\\Master copies\\Panel\\Text", change.Path);
        Assert.AreEqual("Start", change.Source);
    }

    [TestMethod]
    public void LibraryReview_RejectsNewRowIdentityAndSourceEdits()
    {
        var baseline = NativeWorkbook("Avvio");
        Assert.ThrowsException<InvalidDataException>(() => baseline.ReviewTranslations(NativeWorkbook("Avvio", id: "another-id")));
        Assert.ThrowsException<InvalidDataException>(() => baseline.ReviewTranslations(NativeWorkbook("Avvio", source: "New source")));
        Assert.ThrowsException<InvalidDataException>(() => baseline.ReviewTranslations(NativeWorkbook("")));
    }

    [TestMethod]
    public void LibraryReview_RejectsFormulasAndExternalRelationships()
    {
        Assert.ThrowsException<InvalidDataException>(() => NativeWorkbook("Avvio", formula: true));
        Assert.ThrowsException<InvalidDataException>(() => NativeWorkbook("Avvio", external: true));
    }

    private static PlcAlarmTextDocument AlarmDocument(string content) => PlcAlarmTextDocument.Parse(Encoding.UTF8.GetBytes(content));

    private static LibraryTextWorkbook NativeWorkbook(string translated, string id = "fixture-id", string source = "Start",
        bool formula = false, bool external = false)
    {
        XNamespace main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace package = "http://schemas.openxmlformats.org/package/2006/relationships";
        string[] fields = { "Category", "ViewPath", "Internal ID", "Substitutions", "en-US*", "it-IT", "ref=\"0\"" };
        XElement Row(int number, string[] values) => new(main + "row", new XAttribute("r", number),
            values.Select((value, index) => new XElement(main + "c", new XAttribute("r", $"{(char)('A' + index)}{number}"),
                new XAttribute("t", "inlineStr"), new XElement(main + "is", new XElement(main + "t", value)))));

        var translation = Row(2, new[] { "Screen text", "Library\\Master copies\\Panel\\Text", id, "", source, translated });
        if (formula) translation.Elements().Last().Add(new XElement(main + "f", "1+1"));
        var relations = new XElement(package + "Relationships",
            new[] { "1", "2" }.Select(number => new XElement(package + "Relationship", new XAttribute("Id", "sheet" + number),
                new XAttribute("Type", rel.NamespaceName + "/worksheet"), new XAttribute("Target", $"worksheets/sheet{number}.xml"))));
        if (external)
            relations.Add(new XElement(package + "Relationship", new XAttribute("Id", "outside"),
                new XAttribute("TargetMode", "External"), new XAttribute("Target", "https://example.invalid")));

        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, XElement contents)
            {
                using var output = zip.CreateEntry(name).Open();
                contents.Save(output);
            }
            Add("xl/workbook.xml", new XElement(main + "workbook", new XElement(main + "sheets",
                new XElement(main + "sheet", new XAttribute("name", "User Texts"), new XAttribute(rel + "id", "sheet1")),
                new XElement(main + "sheet", new XAttribute("name", "System Texts"), new XAttribute(rel + "id", "sheet2")))));
            Add("xl/_rels/workbook.xml.rels", relations);
            Add("xl/worksheets/sheet1.xml", new XElement(main + "worksheet", new XElement(main + "sheetData", Row(1, fields), translation)));
            Add("xl/worksheets/sheet2.xml", new XElement(main + "worksheet", new XElement(main + "sheetData", Row(1, fields))));
            Add("docProps/custom.xml", new XElement("properties", new XElement("property", new XAttribute("name", "TIA_Version"),
                new XElement("string", "1.3"))));
        }
        return LibraryTextWorkbook.Read(buffer.ToArray(), "en-US", new[] { "it-IT" });
    }
}
