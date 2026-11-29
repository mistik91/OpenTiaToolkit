using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTiaToolkit.Core.Services;
using System;
using System.IO;

namespace OpenTiaToolkit.Tests.Services;

[TestClass]
public class VciPackageSnapshotTests
{
    [DataTestMethod]
    [DataRow("null", "\"null\"", 1)]
    [DataRow("true", "'true'", 1)]
    [DataRow("0x40", "\"0x40\"", 1)]
    [DataRow("1.0e+2", "\"1.0e+2\"", 1)]
    [DataRow("Operator", "\"Operator\"", 0)]
    [DataRow("!!str null", "!!str \"null\"", 0)]
    public void ScreenPackage_PreservesImplicitScalarType(string left, string right, int changeCount)
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-vci-test-" + Guid.NewGuid().ToString("N")));
        try
        {
            var file = Path.Combine(root.FullName, "Main.screen.hmi.yml");
            File.WriteAllText(file, $"Value: {left}");
            var before = VciPackageSnapshot.Read(root, "Main", "unified-screen");
            File.WriteAllText(file, $"Value: {right}");
            Assert.AreEqual(changeCount, before.Compare(VciPackageSnapshot.Read(root, "Main", "unified-screen")).Count);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [DataTestMethod]
    [DataRow("unified-tag-table", "Main.hmi.yml")]
    [DataRow("named-value-type", "Main.nvt")]
    [DataRow("plc-user-alarm-text-list", "Main.s7tl")]
    public void ExportPackage_RequiresCorrectNonemptyPrimaryFile(string kind, string primary)
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-vci-test-" + Guid.NewGuid().ToString("N")));
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "Unrelated.yml"), "Text: existing");
            Assert.ThrowsException<InvalidOperationException>(() => VciObjectPackage.ReadExportPackage(root.FullName, "Main", kind));
            File.WriteAllText(Path.Combine(root.FullName, primary), "Name: Main");
            Assert.AreEqual(2, VciObjectPackage.ReadExportPackage(root.FullName, "Main", kind).Count);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void ScreenExport_RequiresReferencedTextFontAndScriptFiles()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-vci-test-" + Guid.NewGuid().ToString("N")));
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "Main.screen.hmi.yml"),
                "Text: TextLibrary.Text_1\nFont: FontLibrary.Font_1\nScriptFile: Main.screen.Event.hmi.js");
            foreach (var companion in new[] { "Main.screen.Event.hmi.js", "Main.screen.TextLibrary.hmi.yml", "Main.screen.FontLibrary.hmi.yml" })
            {
                Assert.ThrowsException<FileNotFoundException>(() => VciObjectPackage.ReadExportPackage(root.FullName, "Main", "unified-screen"));
                File.WriteAllText(Path.Combine(root.FullName, companion), "present");
            }
            Assert.AreEqual(4, VciObjectPackage.ReadExportPackage(root.FullName, "Main", "unified-screen").Count);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void SyncPackage_DeniedResolvedFileIsNotOpened()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-vci-test-" + Guid.NewGuid().ToString("N")));
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "Main.screen.hmi.yml"), "malformed: [");
            var denied = new UnauthorizedAccessException("Resolved input denied.");
            var error = Assert.ThrowsException<UnauthorizedAccessException>(() =>
                VciPackageSnapshot.Read(root, "Main", "unified-screen", requireFileAccess: (path, _) =>
                {
                    if (File.Exists(path)) throw denied;
                }));
            Assert.AreSame(denied, error);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void ScreenPackage_FingerprintsSourceBytesAndComparesSemanticYaml()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-vci-test-" + Guid.NewGuid().ToString("N")));
        try
        {
            var file = Path.Combine(root.FullName, "Main.screen.hmi.yml");
            File.WriteAllText(file, "Screens:\n  Main:\n    Width: 1920\n    Height: 1080\n");
            var original = VciPackageSnapshot.Read(root, "Main", "unified-screen");
            File.WriteAllText(file, "#Version: 2.0\r\nScreens:\r\n  Main:\r\n    Height: 1080\r\n    Width: 1920\r\n");
            var reordered = VciPackageSnapshot.Read(root, "Main", "unified-screen");
            Assert.AreNotEqual(original.Fingerprint, reordered.Fingerprint);
            Assert.AreEqual(0, original.Compare(reordered).Count);
            Assert.AreEqual(1, original.Compare(reordered, compareBytes: true).Count);
            File.WriteAllText(file, File.ReadAllText(file).Replace("1920", "1921"));
            Assert.AreEqual("Main.screen.hmi.yml", original.Compare(VciPackageSnapshot.Read(root, "Main", "unified-screen"))[0].RelativePath);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [DataTestMethod]
    [DataRow("run();\r\n\r\nfinish();\r\n", "run();\r\n\r\n\r\nfinish();\r\n", 0)]
    [DataRow("run();\r\nfinish();\r\n", "run();\r\n\r\nfinish();\r\n", 0)]
    [DataRow("run(); // reviewed\r\nfinish();\r\n", "run();\r\n\r\nfinish();\r\n", 1)]
    [DataRow("run();\r\nfinish();\r\n", "run();\r\n\r\nstop();\r\n", 1)]
    [DataRow("return\r\nvalue;", "return value;", 1)]
    [DataRow("let text = `a\r\nb`;", "let text = `a\r\n\r\nb`;", 1)]
    [DataRow("let text = 'a\\\r\nb';", "let text = 'a\\\r\n\r\nb';", 1)]
    public void ScreenPackage_ComparesScriptEmptyLinesWhileKeepingExactByteEvidence(string before, string after, int changeCount)
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-vci-test-" + Guid.NewGuid().ToString("N")));
        try
        {
            const string scriptName = "Main.screen.Event.hmi.js";
            File.WriteAllText(Path.Combine(root.FullName, "Main.screen.hmi.yml"), "ScriptFile: " + scriptName);
            var script = Path.Combine(root.FullName, scriptName);
            File.WriteAllText(script, before);
            var original = VciPackageSnapshot.Read(root, "Main", "unified-screen");
            File.WriteAllText(script, after);
            var updated = VciPackageSnapshot.Read(root, "Main", "unified-screen");
            Assert.AreEqual(changeCount, original.Compare(updated).Count);
            Assert.AreNotEqual(original.Fingerprint, updated.Fingerprint);
            Assert.AreEqual(scriptName, original.Compare(updated, compareBytes: true)[0].RelativePath);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void ScreenRefreshRecovery_RestoresExactBytesAndKeepsUnrelatedFiles()
    {
        var scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-vci-test-" + Guid.NewGuid().ToString("N")));
        try
        {
            var folder = scratch.CreateSubdirectory("workspace");
            var backup = scratch.CreateSubdirectory("backup");
            const string yaml = "Main.screen.hmi.yml";
            const string script = "Main.screen.OnClick.hmi.js";
            File.WriteAllText(Path.Combine(folder.FullName, yaml), "Screens:\n  Main:\n    ScriptFile: " + script);
            File.WriteAllText(Path.Combine(folder.FullName, script), "export function OnClick() {}");
            File.WriteAllText(Path.Combine(folder.FullName, "Other.screen.hmi.yml"), "keep");
            var before = VciPackageSnapshot.Read(folder, "Main", "unified-screen");
            foreach (var name in before.FileNames)
                File.Copy(Path.Combine(folder.FullName, name), Path.Combine(backup.FullName, name));
            File.WriteAllText(Path.Combine(folder.FullName, yaml), "Screens: {}");
            File.Delete(Path.Combine(folder.FullName, script));

            VciScreenRefresh.Restore(folder, backup, "Main", before);

            Assert.AreEqual(before.Fingerprint, VciPackageSnapshot.Read(folder, "Main", "unified-screen").Fingerprint);
            Assert.AreEqual("keep", File.ReadAllText(Path.Combine(folder.FullName, "Other.screen.hmi.yml")));
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    [DataTestMethod]
    [DataRow("id: 512", "id: 513")]
    [DataRow("from: 1", "from: 2")]
    [DataRow("en-US: Old", "it-IT: New")]
    public void AlarmPackage_AllowsExistingTranslationsAndRejectsChangedIdentityOrStructure(string before, string after)
    {
        const string content = "name: USER_1\nid: 512\nlist_range: Bit\nentries:\n  - from: 1\n    to: 1\n    entry:\n      en-US: Old\n";
        const string kind = "plc-user-alarm-text-list";
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-vci-test-" + Guid.NewGuid().ToString("N")));
        try
        {
            var file = Path.Combine(root.FullName, "USER_1.s7tl");
            File.WriteAllText(file, content);
            var baseline = VciPackageSnapshot.Read(root, "USER_1", kind);
            File.WriteAllText(file, content.Replace("en-US: Old", "en-US: New"));
            VciPackageSnapshot.CheckAlarmEdits(baseline.Alarm!, VciPackageSnapshot.Read(root, "USER_1", kind).Alarm!);
            File.WriteAllText(file, content.Replace(before, after));
            Assert.ThrowsException<InvalidOperationException>(() =>
                VciPackageSnapshot.CheckAlarmEdits(baseline.Alarm!, VciPackageSnapshot.Read(root, "USER_1", kind).Alarm!));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
