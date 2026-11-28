using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTiaToolkit.Core.Services;
using System;
using System.IO;

namespace OpenTiaToolkit.Tests.Services
{
    [TestClass]
    public class PortalSessionPolicyTests
    {
        [DataTestMethod]
        [DataRow("session.als21")]
        [DataRow("SESSION.ALS99")]
        public void IsLocalSessionFile_IsCaseInsensitive(string path) => Assert.IsTrue(PortalSessionPolicy.IsLocalSessionFile(path));

        [TestMethod]
        public void ArchiveMode_EmptyDefaultsToCompressed() => Assert.AreEqual("Compressed", PortalSessionPolicy.ParseArchivationMode(string.Empty).ToString());

        [DataTestMethod]
        [DataRow("Legacy.ap19", true)]
        [DataRow("Legacy.ZAP20", true)]
        [DataRow("Legacy.ap15_1", true)]
        [DataRow("Project.ap21", false)]
        [DataRow("Project.zap21_1", false)]
        [DataRow("Project.ap22", false)]
        [DataRow("Project.als19", false)]
        [DataRow("Project.ap19.bak", false)]
        public void NeedsProjectUpgrade_DetectsOnlyLegacyProjectAndArchiveFormats(string path, bool expected) =>
            Assert.AreEqual(expected, PortalSessionPolicy.NeedsProjectUpgrade(path));

        [DataTestMethod]
        [DataRow(@"C:\Projects\Line1_V21\Line1_V21.ap21", true)]
        [DataRow(@"C:\Projects\Line1_V21_1\Line1_V21_1.ap21_1", true)]
        [DataRow(@"C:\Different\Line1_V21_1\Line1_V21_1.ap21_1", false)]
        [DataRow(@"C:\Projects\Different_V21_1\Different_V21_1.ap21_1", false)]
        public void IsUpgradedProjectPath_RequiresExpectedSibling(string path, bool expected) =>
            Assert.AreEqual(expected, PortalSessionPolicy.IsUpgradedProjectPath(@"C:\Projects\Line1\Line1.ap19", path));

        [TestMethod]
        public void ArchiveMode_ParsingIsCaseInsensitive() => Assert.AreEqual("Compressed", PortalSessionPolicy.ParseArchivationMode("compressed").ToString());

        [TestMethod]
        public void ArchivePath_IsNormalizedAndSplitIntoDirectoryAndName()
        {
            string path = Path.Combine(Path.GetTempPath(), "archives", "Line1.zap21");
            var result = PortalSessionPolicy.SplitArchivePath(path);
            Assert.AreEqual("Line1.zap21", result.Name);
            Assert.AreEqual(Path.GetFullPath(path), result.ExpectedPath);
        }

        [TestMethod]
        public void UmacUserType_PreservesProjectAndGlobalBehavior()
        {
            Assert.AreEqual("Global", PortalSessionPolicy.ParseUmacUserType("GLOBAL").ToString());
            Assert.AreEqual("Project", PortalSessionPolicy.ParseUmacUserType("project").ToString());
        }

        [TestMethod]
        public void DeviceIdentifier_DoesNotDuplicateExistingVersion()
        {
            Assert.AreEqual("Order/V1", PortalSessionPolicy.BuildDeviceTypeIdentifier("Order/V1", "V1"));
            Assert.AreEqual("Order/V1", PortalSessionPolicy.BuildDeviceTypeIdentifier("Order", "V1"));
        }

        [TestMethod]
        public void ExceptionProjection_PreservesInnerSiemensMessage()
        {
            var error = new InvalidOperationException("outer", new InvalidOperationException("inner"));
            Assert.AreEqual("inner", PortalSessionPolicy.FormatExceptionMessage(error));
        }
    }
}
