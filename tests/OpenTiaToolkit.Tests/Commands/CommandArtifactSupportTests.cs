using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTiaToolkit.Core.Commands;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTiaToolkit.Tests.Commands
{
    [TestClass]
    public class CommandArtifactSupportTests
    {
        private static readonly JsonSerializerOptions ExpectedJson = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        [DataTestMethod]
        [DataRow(-1)]
        [DataRow(0)]
        [DataRow(1)]
        public void InlineThreshold_MatchesSerializedEnvelopeAtByteBoundary(int delta)
        {
            const string message = "PLC \"温度\"\n";
            var data = new[] { "é<&>", string.Empty };
            var envelope = new { success = true, message, error = (string?)null, data };
            int target = CommandArtifactSupport.InlineResultThresholdBytes + delta;
            data[1] = new string('x', target - Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(envelope, ExpectedJson)));

            Assert.AreEqual(target, CommandArtifactSupport.EstimateCommandResultBytes(data, message));
            Assert.AreEqual(delta > 0, CommandArtifactSupport.ExceedsInlineThreshold(data, message));
            Assert.AreEqual(delta > 0, CommandArtifactSupport.ExceedsInlineThreshold(data.ToList(), message));
            Assert.AreEqual(delta > 0, CommandArtifactSupport.ExceedsInlineThreshold((object)data, message));
        }

        [TestMethod]
        public void InlineThreshold_LargeListStopsReadingRowsButExactCountIncludesEveryRow()
        {
            var row = new CountedRow();
            var rows = Enumerable.Repeat(row, 10000).ToList();
            Assert.IsTrue(CommandArtifactSupport.ExceedsInlineThreshold(rows, "ok"));
            Assert.IsTrue(row.Reads > 0 && row.Reads < rows.Count, $"Read {row.Reads} of {rows.Count} rows.");

            row.Reads = 0;
            Assert.IsTrue(CommandArtifactSupport.EstimateCommandResultBytes(rows, "ok") > 1000000);
            Assert.AreEqual(rows.Count, row.Reads);
        }

        [TestMethod]
        public void InlineThreshold_PreservesRuntimeSerializationOfSpecialCollections()
        {
            // The serializer encodes a byte array as a single base64 string.
            Assert.IsFalse(CommandArtifactSupport.ExceedsInlineThreshold(new byte[10000], "ok"));
            IReadOnlyList<object> rows = new[] { new { Text = new string('x', 40000) } };
            Assert.IsTrue(CommandArtifactSupport.ExceedsInlineThreshold(rows, "ok"));
        }

        [TestMethod]
        public void InlineThreshold_DisposesEnumerableWhenResultIsLarge()
        {
            bool disposed = false;
            IEnumerable<string> Rows()
            {
                try
                {
                    for (int i = 0; i < 1000; i++) yield return new string('x', 100);
                }
                finally { disposed = true; }
            }

            Assert.IsTrue(CommandArtifactSupport.ExceedsInlineThreshold(Rows(), "ok"));
            Assert.IsTrue(disposed);
        }

        [TestMethod]
        public void SaveJsonArtifact_PreservesUtf8PreambleFormattingAndFileOnSerializationFailure()
        {
            var path = Path.GetTempFileName();
            try
            {
                var data = new { DisplayName = "温度 \"A\"\r\n", Unset = (string?)null, Rows = new[] { 1, 2 } };
                var expected = Encoding.UTF8.GetPreamble()
                    .Concat(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(data, ExpectedJson))).ToArray();
                Assert.AreEqual(expected.LongLength, CommandArtifactSupport.SaveJsonArtifact(data, path));
                CollectionAssert.AreEqual(expected, File.ReadAllBytes(path));

                var cyclic = new List<object>();
                cyclic.Add(cyclic);
                Assert.ThrowsException<JsonException>(() => CommandArtifactSupport.SaveJsonArtifact(cyclic, path));
                CollectionAssert.AreEqual(expected, File.ReadAllBytes(path));
            }
            finally { File.Delete(path); }
        }

        private sealed class CountedRow
        {
            public int Reads;
            public string Value
            {
                get
                {
                    Reads++;
                    return new string('x', 100);
                }
            }
        }

        [TestMethod]
        public void InlineResultExceededReason_UsesSharedThreshold()
        {
            Assert.AreEqual(
                "inline result exceeded 32768 bytes",
                CommandArtifactSupport.InlineResultExceededReason());
        }

        [TestMethod]
        public void ExplicitOutputPathReason_UsesSharedWording()
        {
            Assert.AreEqual(
                "output-path was provided",
                CommandArtifactSupport.ExplicitOutputPathReason());
        }

        [TestMethod]
        public void ResolveOutputPath_AppendsDefaultFileName_WhenPathHasNoExtension()
        {
            var outputPath = CommandArtifactSupport.ResolveOutputPath(
                Path.Combine(Path.GetTempPath(), "OpenTiaToolkitArtifactTest"),
                "result.csv");

            Assert.AreEqual(
                Path.Combine(Path.GetTempPath(), "OpenTiaToolkitArtifactTest", "result.csv"),
                outputPath);
        }

        [DataTestMethod]
        [DataRow("=HYPERLINK(\"https://example.invalid\")", "\"'=HYPERLINK(\"\"https://example.invalid\"\")\"")]
        [DataRow("+1+1", "'+1+1")]
        [DataRow("-2+3", "'-2+3")]
        [DataRow("@SUM(A1:A2)", "'@SUM(A1:A2)")]
        [DataRow("normal", "normal")]
        public void EscapeCsv_NeutralizesSpreadsheetFormulas(string value, string expected)
        {
            Assert.AreEqual(expected, CommandArtifactSupport.EscapeCsv(value));
        }
    }
}
