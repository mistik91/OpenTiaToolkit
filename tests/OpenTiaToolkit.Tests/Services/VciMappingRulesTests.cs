using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTiaToolkit.Core.Models;
using OpenTiaToolkit.Core.Services;
using System;
using System.IO;
using System.Linq;

namespace OpenTiaToolkit.Tests.Services;

[TestClass]
public class VciMappingRulesTests
{
    [TestMethod]
    public void NamedValueSync_ReportsOnlyChangedDecimalMembers()
    {
        const string baseline = "NAMESPACE Test.Types\nTYPE\n{ PUBLISHED := 'FALSE' } Mode : INT (Idle := 0, Active := 1) := Idle;\nEND_TYPE\nEND_NAMESPACE";
        var changes = VciNamedValueDocument.Compare(baseline, baseline.Replace("Active := 1", "Active := -2"));
        Assert.AreEqual(1, changes.Count);
        Assert.AreEqual("Active", changes[0].Member);
        Assert.AreEqual("1", changes[0].Before);
        Assert.AreEqual("-2", changes[0].After);
        Assert.ThrowsException<InvalidOperationException>(() => VciNamedValueDocument.Compare(
            baseline.Replace("'FALSE'", "'TRUE'"), baseline.Replace("'FALSE'", "'TRUE'")));
    }

    [DataTestMethod]
    [DataRow("Active := 32768")]
    [DataRow("Other := 2")]
    [DataRow("Active := 1, Other := 2")]
    [DataRow("Active := 16#02")]
    public void NamedValueSync_RejectsUnqualifiedChanges(string member)
    {
        const string baseline = "TYPE Mode : INT (Idle := 0, Active := 1) := Idle; END_TYPE";
        Assert.ThrowsException<InvalidOperationException>(() =>
            VciNamedValueDocument.Compare(baseline, baseline.Replace("Active := 1", member)));
        Assert.ThrowsException<InvalidOperationException>(() =>
            VciNamedValueDocument.Compare(baseline, baseline.Replace(":= Idle;", ":= Active;")));
    }

    [TestMethod]
    public void ObjectTargets_RequireTheExactSelectorForTheirKind()
    {
        Assert.AreEqual("unified-tag-table", VciService.ValidateTarget(new VciObjectTarget
        {
            ObjectKind = "unified-tag-table",
            HmiName = "HMI_1",
            TablePath = "Area/Tags"
        }));
        var document = new VciObjectTarget
        {
            ObjectKind = "named-value-type",
            PlcName = "PLC_1",
            UnitName = "Unit",
            DocumentPath = "Types/Mode.nvt"
        };
        Assert.AreEqual("named-value-type", VciService.ValidateTarget(document));
        document.DocumentPath = "Types/Mode";
        Assert.ThrowsException<ArgumentException>(() => VciService.ValidateTarget(document));
        var alarm = new VciObjectTarget
        {
            ObjectKind = "plc-user-alarm-text-list",
            PlcName = "PLC_1",
            TextListName = "Messages"
        };
        Assert.AreEqual("plc-user-alarm-text-list", VciService.ValidateTarget(alarm));
        alarm.HmiName = "HMI_1";
        Assert.ThrowsException<ArgumentException>(() => VciService.ValidateTarget(alarm));
        var library = new VciObjectTarget { ObjectKind = "unified-library-udt", LibraryTypePath = "Drives/Motor" };
        Assert.AreEqual("unified-library-udt", VciService.ValidateTarget(library));
        library.HmiName = "HMI_1";
        Assert.ThrowsException<ArgumentException>(() => VciService.ValidateTarget(library));
        library.HmiName = null;
        library.LibraryTypePath = "../Motor";
        Assert.ThrowsException<ArgumentException>(() => VciService.ValidateTarget(library));
    }

    [DataTestMethod]
    [DataRow("GlobalDB", "DB")]
    [DataRow("globaldb", "DB")]
    [DataRow("DB", "DB")]
    [DataRow("InstanceDB", "InstanceDB")]
    public void BlockTypeFilter_PreservesDbAliases(string input, string expected)
    {
        Assert.AreEqual(expected, VciService.NormalizeBlockTypeFilter(input));
    }

    [TestMethod]
    public void MappingDirectory_PassesRelativeSpellingToSiemensAndCreatesDirectoryUnderWorkspace()
    {
        string root = Path.Combine(Path.GetTempPath(), "ott-vci-rules-" + Guid.NewGuid().ToString("N"));
        string child = Path.Combine("PLC_1", "Program blocks");
        try
        {
            Assert.AreEqual(Path.DirectorySeparatorChar.ToString(), VciService.WorkspaceDirectory(root, ".").ToString());
            Assert.AreEqual(Path.DirectorySeparatorChar + child, VciService.WorkspaceDirectory(root, child).ToString());
            Assert.IsTrue(Directory.Exists(Path.Combine(root, child)));
            Assert.ThrowsException<ArgumentException>(() => VciService.WorkspaceDirectory(root, Path.Combine(root, child)));
            Assert.ThrowsException<ArgumentException>(() => VciService.WorkspaceDirectory(root, @"..\outside"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void ObjectExportPackage_RequiresAnEmptyDedicatedDirectoryWithoutCreatingIt()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-vci-package-" + Guid.NewGuid().ToString("N")));
        try
        {
            var relative = "Hmi/Screen";
            var target = Path.Combine(root.FullName, "Hmi", "Screen");
            Assert.AreEqual(target, VciObjectPackage.RequireEmptyPackageDirectory(root.FullName, relative));
            Assert.IsFalse(Directory.Exists(target));
            Assert.ThrowsException<ArgumentException>(() => VciObjectPackage.RequireEmptyPackageDirectory(root.FullName, "."));
            Assert.ThrowsException<ArgumentException>(() => VciObjectPackage.RequireEmptyPackageDirectory(root.FullName, "../outside"));
            Assert.ThrowsException<ArgumentException>(() => VciObjectPackage.RequireEmptyPackageDirectory(root.FullName, target));
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "existing.hmi.js"), "keep");
            Assert.ThrowsException<IOException>(() => VciObjectPackage.RequireEmptyPackageDirectory(root.FullName, relative));
            Assert.AreEqual("keep", File.ReadAllText(Path.Combine(target, "existing.hmi.js")));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void LibraryPackage_RequiresItsCompanionsAndExcludesOtherPackages()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-vci-library-" + Guid.NewGuid().ToString("N")));
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "Motor.def.hmi.yml"), "definition");
            File.WriteAllText(Path.Combine(root.FullName, "Motor.def.hmi.libinfo"), "info");
            File.WriteAllText(Path.Combine(root.FullName, "Other.def.hmi.libint"), "different object");
            Assert.ThrowsException<FileNotFoundException>(() => VciObjectPackage.ReadConnectPackage(root.FullName, "Motor", isLibraryUdt: true));
            File.WriteAllText(Path.Combine(root.FullName, "Motor.def.hmi.libint"), "library interface");

            var files = VciObjectPackage.ReadConnectPackage(root.FullName, "Motor", isLibraryUdt: true);
            CollectionAssert.AreEqual(new[] { "Motor.def.hmi.libinfo", "Motor.def.hmi.libint", "Motor.def.hmi.yml" },
                files.Select(file => file.RelativePath).ToArray());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void ScreenPackage_RequiresEachScriptReferencedInTheScreen()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-vci-screen-" + Guid.NewGuid().ToString("N")));
        try
        {
            const string module = "Main.screen.VirtualEventModule.hmi.js";
            File.WriteAllText(Path.Combine(root.FullName, "Main.screen.hmi.yml"),
                "Screens:\n  Main:\n    ScriptModules:\n      VirtualEventModule:\n        ScriptFile: " + module);
            Assert.ThrowsException<FileNotFoundException>(() => VciObjectPackage.ReadConnectPackage(root.FullName, "Main", isLibraryUdt: false));
            File.WriteAllText(Path.Combine(root.FullName, module), "export function Event() {}");
            Assert.AreEqual(2, VciObjectPackage.ReadConnectPackage(root.FullName, "Main", isLibraryUdt: false).Count);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void SimaticSdComparison_DistinguishesMismatchFromMissingReadBack()
    {
        Assert.AreEqual(true, VciSimaticSdEvidence.Matches("same", "same"));
        Assert.AreEqual(false, VciSimaticSdEvidence.Matches("source", "different"));
        Assert.IsNull(VciSimaticSdEvidence.Matches("source", null));
    }

    [DataTestMethod]
    [DataRow("Equal", false, true, "Unequal", false)]
    [DataRow("Equal", null, true, "Unknown", false)]
    [DataRow("Equal", true, true, "Equal", true)]
    [DataRow("Equal", null, false, "Equal", true)]
    [DataRow("Unequal", true, true, "Unequal", false)]
    public void SyncOutcome_RequiresNativeEqualityAndApplicableDocumentEvidence(
        string siemensState, bool? verified, bool checkDocuments, string expectedState, bool success)
    {
        var item = new VciSyncItemResult { Status = siemensState, Success = true, Message = "Synchronized." };
        VciService.RecordSyncOutcome(item, siemensState, verified, checkDocuments);

        Assert.AreEqual(siemensState, item.SiemensStatus);
        Assert.AreEqual(expectedState, item.Status);
        Assert.AreEqual(success, item.Success);
    }
}
