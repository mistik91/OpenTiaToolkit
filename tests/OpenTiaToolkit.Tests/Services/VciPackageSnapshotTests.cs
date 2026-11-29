using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTiaToolkit.Core.Services;
using System;
using System.IO;

namespace OpenTiaToolkit.Tests.Services;

[TestClass]
public class VciPackageSnapshotTests
{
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
            File.WriteAllText(file, File.ReadAllText(file).Replace("1920", "1921"));
            Assert.AreEqual("Main.screen.hmi.yml", original.Compare(VciPackageSnapshot.Read(root, "Main", "unified-screen"))[0].RelativePath);
        }
        finally
        {
            root.Delete(recursive: true);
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
