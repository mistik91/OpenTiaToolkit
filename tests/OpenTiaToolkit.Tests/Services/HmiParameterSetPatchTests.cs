using System;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTiaToolkit.Core.Services;

namespace OpenTiaToolkit.Tests.Services;

[TestClass]
public sealed class HmiParameterSetPatchTests
{
    [TestMethod]
    public void Parse_PreservesInitialAndPresetValuesIndependently()
    {
        using var document = JsonDocument.Parse("""
            {
              "schemaVersion": 1,
              "mode": "create",
              "fields": [{ "name": "FillAmount", "defaultTag": "RecipeFillAmount", "initialValue": "6" }],
              "presets": [
                { "name": "BatchA", "mode": "create", "values": { "FillAmount": "22" } },
                { "name": "BatchB", "mode": "create", "values": { "FillAmount": "44" } }
              ]
            }
            """);

        var patch = HmiParameterSetPatch.Parse(document.RootElement);

        Assert.IsTrue(patch.CreateType);
        Assert.AreEqual("6", patch.Fields[0].InitialValue);
        Assert.AreEqual("22", patch.Presets[0].Values["FillAmount"]);
        Assert.AreEqual("44", patch.Presets[1].Values["FillAmount"]);
    }

    [DataTestMethod]
    [DataRow("""{"schemaVersion":2,"mode":"create","tagType":"Example"}""")]
    [DataRow("""{"schemaVersion":1,"schemaVersion":1,"mode":"create","tagType":"Example"}""")]
    [DataRow("""{"schemaVersion":1,"mode":"update","tagType":"Example"}""")]
    [DataRow("""{"schemaVersion":1,"mode":"update","fields":[{"name":"Level","typo":"Tag"}]}""")]
    [DataRow("""{"schemaVersion":1,"mode":"update","fields":[{"name":"Level","unit":"mm"},{"name":"level","unit":"in"}]}""")]
    [DataRow("""{"schemaVersion":1,"mode":"update","presets":[{"name":"Batch","mode":"update","values":{"Level":3}}]}""")]
    [DataRow("""{"schemaVersion":1,"mode":"update","presets":[{"name":"Batch","mode":"update","values":{"Level":"3","level":"4"}}]}""")]
    public void Parse_RejectsAmbiguousOrUnsupportedInputs(string json)
    {
        Assert.ThrowsException<ArgumentException>(() => HmiParameterSetPatch.Parse(json));
    }

    [DataTestMethod]
    [DataRow("String", "7", "0007", false)]
    [DataRow("WString", "0007", "0007", true)]
    [DataRow("Int", "7", "0007", true)]
    [DataRow("Bool", "True", "1", true)]
    [DataRow("LReal", "1E-50", "1e-50", true)]
    [DataRow("LReal", "0", "1e-50", false)]
    [DataRow("LReal", "0.0", "1e-1000", false)]
    public void ValueMatches_UsesTheDeclaredDataType(string dataType, string observed, string requested, bool expected)
    {
        Assert.AreEqual(expected, HmiParameterSets.ValueMatches(observed, requested, dataType));
    }
}
