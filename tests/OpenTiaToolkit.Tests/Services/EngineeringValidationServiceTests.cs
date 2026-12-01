using System;
using System.IO;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTiaToolkit.Core.Services;
using static OpenTiaToolkit.Core.Services.EngineeringValidationService;

namespace OpenTiaToolkit.Tests.Services;

[TestClass]
public sealed class EngineeringValidationServiceTests
{
    [DataTestMethod]
    [DataRow("Success", 0, true, "clean")]
    [DataRow("FailedWithAutoRepairable", 1, true, "issues-found")]
    [DataRow("FailedWithManualRepairable", 2, true, "issues-found")]
    [DataRow("Success", 0, false, "incomplete")]
    [DataRow("Success", 1, true, "incomplete")]
    [DataRow("FailedWithAutoRepairable", 0, true, "incomplete")]
    [DataRow("Unknown", 0, true, "incomplete")]
    public void ProjectVerdict_PreservesFindingsAndRejectsUnexpectedResults(
        string state, int issueCount, bool validationOnly, string expected)
    {
        Assert.AreEqual(expected, EngineeringValidationService.ProjectVerdict(state, issueCount, validationOnly));
    }

    [DataTestMethod]
    [DataRow(0, 0, 0, 0, "empty")]
    [DataRow(3, 3, 0, 0, "clean")]
    [DataRow(3, 3, 1, 0, "warnings")]
    [DataRow(3, 3, 1, 1, "issues-found")]
    [DataRow(3, 2, 0, 0, "incomplete")]
    [DataRow(3, 2, 1, 1, "incomplete")]
    public void TagVerdict_RequiresCompleteCoverage(int selectedTags, int checkedTags, int warnings, int errors, string expected)
    {
        Assert.AreEqual(expected, EngineeringValidationService.TagVerdict(selectedTags, checkedTags, warnings, errors));
    }

    [TestMethod]
    public void TagReport_UsesTheSameJsonFieldsInlineAndInTheReportFile()
    {
        var output = Path.Combine(Path.GetTempPath(), $"opentia-tag-validation-{Guid.NewGuid():N}.json");
        var summary = new
        {
            project = new ProjectValidationIdentity("Fixture", @"C:\Fixture\Fixture.ap21_1", "21.1", "21.1.0.0"),
            verdict = "issues-found"
        };
        var findings = new[]
        {
            new TagValidationRow("Line1/Inputs", "Unassigned", "Bool", "",
                new TagValidationCheck("Success", null, true), new TagValidationCheck("Error", "Missing address", true))
        };
        try
        {
            var inline = CreateTagReport(summary, findings, "Validation completed", null, null);
            var result = CreateTagReport(summary, findings, "Validation completed", output, (path, write) =>
            {
                Assert.AreEqual(output, path);
                Assert.IsTrue(write);
            });
            using var file = JsonDocument.Parse(File.ReadAllText(output));
            Assert.AreEqual(output, result.GetProperty("artifact").GetProperty("outputPath").GetString());
            Assert.AreEqual("Fixture", inline.GetProperty("summary").GetProperty("project").GetProperty("name").GetString());
            Assert.AreEqual("Error", inline.GetProperty("findings")[0].GetProperty("logicalAddressCheck").GetProperty("state").GetString());
            Assert.AreEqual(JsonSerializer.Serialize(inline), JsonSerializer.Serialize(file.RootElement));
            Assert.AreEqual(JsonSerializer.Serialize(inline.GetProperty("summary")), JsonSerializer.Serialize(result.GetProperty("summary")));
        }
        finally
        {
            File.Delete(output);
        }
    }
}
