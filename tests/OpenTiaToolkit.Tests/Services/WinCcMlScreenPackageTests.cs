using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTiaToolkit.Core.Services;
using System;
using System.IO;
using System.Linq;
using YamlDotNet.Core;

namespace OpenTiaToolkit.Tests.Services;

[TestClass]
public sealed class WinCcMlScreenPackageTests
{
    private const string Definition = """
        #Version: 2.0
        #DirectExport
        Screens:
          Main:
            ObjectType: HmiScreen
            Width: 641
            Tag: TestTag
            ScriptFile: DifferentStem.screen.Event.hmi.js
        """;

    [TestMethod]
    public void Read_UsesYamlScreenNameAndStagesTheReviewedCompanionBytes()
    {
        WithPackage(root =>
        {
            var definition = Path.Combine(root.FullName, "DifferentStem.screen.hmi.yml");
            var script = Path.Combine(root.FullName, "DifferentStem.screen.Event.hmi.js");
            File.WriteAllText(definition, Definition);
            File.WriteAllText(script, "// reviewed");
            File.WriteAllText(Path.Combine(root.FullName, "Unrelated.screen.hmi.yml"), "Other");
            var inspected = WinCcMlScreenPackage.Read(definition, captureBytes: true);

            Assert.AreEqual("Main", inspected.ScreenName);
            Assert.AreEqual("DifferentStem", inspected.Stem);
            CollectionAssert.AreEqual(new[] { "TestTag" }, inspected.TagReferences.ToArray());
            Assert.AreEqual(2, inspected.Files.Count);

            File.WriteAllText(script, "// newer");
            Assert.AreNotEqual(inspected.Fingerprint, WinCcMlScreenPackage.Read(definition).Fingerprint);
            var stage = root.CreateSubdirectory("reviewed");
            inspected.Stage(stage);

            Assert.AreEqual("// reviewed", File.ReadAllText(Path.Combine(stage.FullName, Path.GetFileName(script))));
            Assert.AreEqual(inspected.Fingerprint,
                WinCcMlScreenPackage.Read(Path.Combine(stage.FullName, Path.GetFileName(definition))).Fingerprint);
        });
    }

    [TestMethod]
    public void Read_RejectsMissingOrDeniedCompanions()
    {
        WithPackage(root =>
        {
            var definition = Path.Combine(root.FullName, "DifferentStem.screen.hmi.yml");
            var script = Path.Combine(root.FullName, "DifferentStem.screen.Event.hmi.js");
            File.WriteAllText(definition, Definition);
            Assert.ThrowsException<FileNotFoundException>(() => WinCcMlScreenPackage.Read(definition));

            File.WriteAllText(script, "// companion");
            Assert.ThrowsException<UnauthorizedAccessException>(() => WinCcMlScreenPackage.Read(definition,
                (path, _) =>
                {
                    if (path == script)
                        throw new UnauthorizedAccessException("Denied companion");
                }));
        });
    }

    [TestMethod]
    public void Read_RejectsMultipleScreensBeforeStaging()
    {
        WithPackage(root =>
        {
            var definition = Path.Combine(root.FullName, "Transfer.screen.hmi.yml");
            File.WriteAllText(definition, """
                Screens:
                  Main:
                    ObjectType: HmiScreen
                  Other:
                    ObjectType: HmiScreen
                """);
            Assert.ThrowsException<InvalidDataException>(() => WinCcMlScreenPackage.Read(definition));
        });
    }

    [TestMethod]
    public void Read_RejectsBrokenYaml()
    {
        WithPackage(root =>
        {
            var definition = Path.Combine(root.FullName, "Transfer.screen.hmi.yml");
            File.WriteAllText(definition, "Screens: [\n");
            try
            {
                WinCcMlScreenPackage.Read(definition);
            }
            catch (YamlException)
            {
                return;
            }
            Assert.Fail("Expected malformed YAML to be rejected.");
        });
    }

    private static void WithPackage(Action<DirectoryInfo> action)
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ott-screen-test-" + Guid.NewGuid().ToString("N")));
        try
        {
            action(root);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
