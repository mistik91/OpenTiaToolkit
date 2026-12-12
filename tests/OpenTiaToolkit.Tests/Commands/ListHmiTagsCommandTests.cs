using OpenTiaToolkit.Core.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using OpenTiaToolkit.Core.Abstractions;
using OpenTiaToolkit.Core.Commands;
using OpenTiaToolkit.Core.Commands.Hmi;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Tests.Commands
{
    [TestClass]
    public class ListHmiTagsCommandTests
    {
        [TestMethod]
        public async Task Execute_PassesRootPathToScopedTagEnumeration()
        {
            var hmiService = new Mock<IHmiService>();
            hmiService.SetupGet(service => service.IsHmiOpen).Returns(true);
            hmiService.SetupGet(service => service.CurrentHmiName).Returns("HMI_1");
            HmiTagBrowseOptions? capturedOptions = null;
            hmiService
                .Setup(service => service.GetTagsAsync(It.IsAny<HmiTagBrowseOptions>()))
                .Callback<HmiTagBrowseOptions>(options => capturedOptions = options)
                .ReturnsAsync(new List<HmiTagInfo>
                {
                    new HmiTagInfo { Path = "Analog_FT235_GEN.PV" }
                });

            var command = new ListHmiTagsCommand(hmiService.Object);
            var result = await command.ExecuteAsync(
                new CommandArgs(new Dictionary<string, object?>
                {
                    ["hmi-name"] = "HMI_1",
                    ["filter"] = "PV",
                    ["root-path"] = "Analog_FT235_GEN"
                }),
                NullLogger.Instance);

            Assert.IsTrue(result.Success, result.Error);
            hmiService.Verify(service => service.GetTagsAsync(It.IsAny<HmiTagBrowseOptions>()), Times.Once);
            Assert.IsNotNull(capturedOptions);
            Assert.AreEqual("PV", capturedOptions!.Filter);
            Assert.AreEqual("Analog_FT235_GEN", capturedOptions.RootPath);
            Assert.AreEqual(200, capturedOptions.MaxResults);
            Assert.IsNull(capturedOptions.MaxScanned);
            Assert.AreEqual(HmiTagSnapshotMode.Live, capturedOptions.SnapshotMode);
            Assert.AreEqual(4, capturedOptions.MaxDepth);
            Assert.IsTrue(capturedOptions.IncludeDetails);
            Assert.IsTrue(capturedOptions.IncludeDisplayNames);
            Assert.IsFalse(capturedOptions.IncludeLoggingCounts);
        }

        [TestMethod]
        public async Task Execute_BlocksUnscopedScanUnlessExplicitlyAllowed()
        {
            var hmiService = new Mock<IHmiService>();
            hmiService.SetupGet(service => service.IsHmiOpen).Returns(true);
            hmiService.SetupGet(service => service.CurrentHmiName).Returns("HMI_1");

            var command = new ListHmiTagsCommand(hmiService.Object);
            var result = await command.ExecuteAsync(
                new CommandArgs(new Dictionary<string, object?>
                {
                    ["hmi-name"] = "HMI_1",
                    ["filter"] = "PV"
                }),
                NullLogger.Instance);

            Assert.IsFalse(result.Success);
            StringAssert.Contains(result.Error, "allow-full-scan=true");
            StringAssert.Contains(result.Error, "filter narrows returned matches but does not scope tree traversal");
            hmiService.Verify(service => service.GetTagsAsync(It.IsAny<HmiTagBrowseOptions>()), Times.Never);
        }

        [TestMethod]
        [DataRow(" . / \\  . ", 10, 1, "allow-full-scan=true")]
        [DataRow("//", 10, 1, "allow-full-scan=true")]
        [DataRow("Motor", 0, 1, "max-results")]
        [DataRow("Motor", 10, -1, "max-depth")]
        public async Task Execute_RejectsInvalidScopeOrLimitsBeforeAccessingHmi(string root, int limit, int depth, string error)
        {
            var service = new Mock<IHmiService>(MockBehavior.Strict);
            var result = await new ListHmiTagsCommand(service.Object).ExecuteAsync(
                new CommandArgs(new Dictionary<string, object?>
                {
                    ["hmi-name"] = "HMI_1",
                    ["root-path"] = root,
                    ["max-results"] = limit,
                    ["max-depth"] = depth
                }), NullLogger.Instance);

            Assert.IsFalse(result.Success);
            StringAssert.Contains(result.Error, error);
            service.VerifyNoOtherCalls();
        }

        [TestMethod]
        [DataRow(0)]
        [DataRow(-1)]
        public async Task Execute_InvalidMaxScannedDoesNotOpenHmi(int limit)
        {
            var service = new Mock<IHmiService>(MockBehavior.Strict);
            var result = await new ListHmiTagsCommand(service.Object).ExecuteAsync(
                new CommandArgs(new Dictionary<string, object?>
                {
                    ["hmi-name"] = "HMI_1",
                    ["allow-full-scan"] = true,
                    ["max-scanned"] = limit
                }), NullLogger.Instance);
            Assert.IsFalse(result.Success);
            StringAssert.Contains(result.Error, "max-scanned");
            service.VerifyNoOtherCalls();
        }

        [TestMethod]
        [DataRow("capture", "max-scanned")]
        [DataRow("invalid", "snapshot-mode")]
        [DataRow("1", "snapshot-mode")]
        public async Task Execute_InvalidSnapshotRequestFailsBeforeOpeningHmi(string mode, string expected)
        {
            var service = new Mock<IHmiService>(MockBehavior.Strict);
            var result = await new ListHmiTagsCommand(service.Object).ExecuteAsync(
                new CommandArgs(new Dictionary<string, object?>
                {
                    ["hmi-name"] = "HMI_1",
                    ["root-path"] = "Pump",
                    ["snapshot-mode"] = mode
                }), NullLogger.Instance);
            Assert.IsFalse(result.Success);
            StringAssert.Contains(result.Error, expected);
            service.VerifyNoOtherCalls();
        }

        [TestMethod]
        public async Task Execute_ReuseNeverSwitchesToAnotherHmi()
        {
            var service = new Mock<IHmiService>(MockBehavior.Strict);
            service.SetupGet(s => s.IsHmiOpen).Returns(true);
            service.SetupGet(s => s.CurrentHmiName).Returns("Other");
            var result = await new ListHmiTagsCommand(service.Object).ExecuteAsync(
                new CommandArgs(new Dictionary<string, object?>
                {
                    ["hmi-name"] = "HMI_1",
                    ["root-path"] = "Pump",
                    ["snapshot-mode"] = "reuse"
                }), NullLogger.Instance);
            Assert.IsFalse(result.Success);
            StringAssert.Contains(result.Error, "same open HMI");
            service.Verify(s => s.OpenUnifiedHmiAsync(It.IsAny<string>()), Times.Never);
            service.Verify(s => s.GetTagsAsync(It.IsAny<HmiTagBrowseOptions>()), Times.Never);
        }

        [TestMethod]
        [DataRow("capture", HmiTagSnapshotMode.Capture)]
        [DataRow("Reuse", HmiTagSnapshotMode.Reuse)]
        public async Task Execute_SnapshotModesReportTheCaptureTime(string mode, HmiTagSnapshotMode expected)
        {
            var service = new Mock<IHmiService>(MockBehavior.Strict);
            service.SetupGet(s => s.IsHmiOpen).Returns(true);
            service.SetupGet(s => s.CurrentHmiName).Returns("HMI_1");
            var time = DateTimeOffset.UtcNow;
            service.Setup(s => s.GetTagsAsync(It.Is<HmiTagBrowseOptions>(o => o.SnapshotMode == expected && o.MaxScanned == 2500)))
                .Callback<HmiTagBrowseOptions>(o => o.SnapshotStartedUtc = time)
                .ReturnsAsync(Array.Empty<HmiTagInfo>());
            var result = await new ListHmiTagsCommand(service.Object).ExecuteAsync(
                new CommandArgs(new Dictionary<string, object?>
                {
                    ["hmi-name"] = "HMI_1",
                    ["allow-full-scan"] = true,
                    ["snapshot-mode"] = mode,
                    ["max-scanned"] = 2500
                }), NullLogger.Instance);
            Assert.IsTrue(result.Success, result.Error);
            StringAssert.Contains(result.Message, time.ToString("O"));
        }

        [TestMethod]
        public async Task Execute_CancellationDuringReadPreservesExistingCsv()
        {
            using var cancel = new CancellationTokenSource();
            var service = new Mock<IHmiService>(MockBehavior.Strict);
            service.SetupGet(s => s.IsHmiOpen).Returns(true);
            service.SetupGet(s => s.CurrentHmiName).Returns("HMI_1");
            service.Setup(s => s.GetTagsAsync(It.Is<HmiTagBrowseOptions>(o =>
                    !o.IncludeDisplayNames && o.IncludeDetails && o.CancellationToken == cancel.Token)))
                .Callback(() => cancel.Cancel())
                .ReturnsAsync(new[] { new HmiTagInfo { Name = "Signal" } });
            var path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, "previous export");
                var args = new CommandArgs(new Dictionary<string, object?>
                {
                    ["hmi-name"] = "HMI_1",
                    ["root-path"] = "Signal",
                    ["include-display-names"] = false,
                    ["output-path"] = path
                });
                await Assert.ThrowsExceptionAsync<OperationCanceledException>(() =>
                    new ListHmiTagsCommand(service.Object).ExecuteAsync(args, NullLogger.Instance, new CommandExecutionContext(cancel.Token)));
                Assert.AreEqual("previous export", File.ReadAllText(path));
            }
            finally { File.Delete(path); }
        }

        [TestMethod]
        public async Task Execute_IncompleteSearchReportsCountsAndPreservesExistingCsv()
        {
            var service = new Mock<IHmiService>();
            service.SetupGet(s => s.IsHmiOpen).Returns(true);
            service.SetupGet(s => s.CurrentHmiName).Returns("HMI_1");
            service.Setup(s => s.GetTagsAsync(It.Is<HmiTagBrowseOptions>(o => o.MaxScanned == 2500)))
                .ThrowsAsync(new HmiTagScanLimitException(2500, 7));
            var outputPath = Path.GetTempFileName();
            try
            {
                File.WriteAllText(outputPath, "previous export");
                var result = await new ListHmiTagsCommand(service.Object).ExecuteAsync(
                    new CommandArgs(new Dictionary<string, object?>
                    {
                        ["hmi-name"] = "HMI_1",
                        ["allow-full-scan"] = true,
                        ["filter"] = "Pump",
                        ["max-scanned"] = 2500,
                        ["output-path"] = outputPath
                    }), NullLogger.Instance);

                Assert.IsFalse(result.Success);
                StringAssert.Contains(result.Error, "max-scanned=2500");
                var data = System.Text.Json.JsonSerializer.SerializeToElement(result.Data);
                Assert.IsTrue(data.GetProperty("scanIncomplete").GetBoolean());
                Assert.AreEqual(2500, data.GetProperty("scanned").GetInt32());
                Assert.AreEqual(7, data.GetProperty("matched").GetInt32());
                Assert.AreEqual("previous export", File.ReadAllText(outputPath));
            }
            finally { File.Delete(outputPath); }
        }

        [TestMethod]
        public async Task Execute_AllowsBoundedFullScanWhenExplicitlyRequested()
        {
            var hmiService = new Mock<IHmiService>();
            hmiService.SetupGet(service => service.IsHmiOpen).Returns(true);
            hmiService.SetupGet(service => service.CurrentHmiName).Returns("HMI_1");

            HmiTagBrowseOptions? capturedOptions = null;
            hmiService
                .Setup(service => service.GetTagsAsync(It.IsAny<HmiTagBrowseOptions>()))
                .Callback<HmiTagBrowseOptions>(options => capturedOptions = options)
                .ReturnsAsync(new List<HmiTagInfo>());

            var command = new ListHmiTagsCommand(hmiService.Object);
            var result = await command.ExecuteAsync(
                new CommandArgs(new Dictionary<string, object?>
                {
                    ["hmi-name"] = "HMI_1",
                    ["allow-full-scan"] = true,
                    ["max-results"] = 25,
                    ["max-depth"] = 2,
                    ["include-details"] = false,
                    ["include-logging-counts"] = true
                }),
                NullLogger.Instance);

            Assert.IsTrue(result.Success, result.Error);
            Assert.IsNotNull(capturedOptions);
            Assert.IsNull(capturedOptions!.RootPath);
            Assert.AreEqual(25, capturedOptions.MaxResults);
            Assert.AreEqual(2, capturedOptions.MaxDepth);
            Assert.IsFalse(capturedOptions.IncludeDetails);
            Assert.IsTrue(capturedOptions.IncludeLoggingCounts);
        }

        [TestMethod]
        public async Task Execute_WritesCsvWhenOutputPathIsProvided()
        {
            var outputPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "tags.csv");
            try
            {
                var hmiService = new Mock<IHmiService>();
                hmiService.SetupGet(service => service.IsHmiOpen).Returns(true);
                hmiService.SetupGet(service => service.CurrentHmiName).Returns("HMI_1");
                hmiService
                    .Setup(service => service.GetTagsAsync(It.IsAny<HmiTagBrowseOptions>()))
                    .ReturnsAsync(new List<HmiTagInfo>
                    {
                        new HmiTagInfo
                        {
                            Path = "Analog_FT235_GEN.PV",
                            Name = "PV",
                            DisplayName = "Process Value",
                            DataType = "Real",
                            HmiDataType = "Float",
                            TagTableName = "CIP_Analog",
                            HasMembers = false,
                            MemberCount = 0,
                            LoggingTagCount = 1
                        }
                    });

                var command = new ListHmiTagsCommand(hmiService.Object);
                var result = await command.ExecuteAsync(
                    new CommandArgs(new Dictionary<string, object?>
                    {
                        ["hmi-name"] = "HMI_1",
                        ["root-path"] = "Analog_FT235_GEN",
                        ["output-path"] = outputPath
                    }),
                    NullLogger.Instance);

                Assert.IsTrue(result.Success, result.Error);
                var artifact = result.Data as CommandArtifactResult;
                Assert.IsNotNull(artifact);
                Assert.AreEqual(outputPath, artifact!.OutputPath);
                Assert.AreEqual("csv", artifact.Format);
                Assert.AreEqual(1, artifact.ItemCount);
                Assert.IsTrue(File.Exists(outputPath));
                var csv = File.ReadAllText(outputPath);
                StringAssert.Contains(csv, "Path,Name,DisplayName,DataType,HmiDataType,TagTableName,HasMembers,MemberCount,LoggingTagCount");
                StringAssert.Contains(csv, "Analog_FT235_GEN.PV");
            }
            finally
            {
                if (Directory.Exists(Path.GetDirectoryName(outputPath)))
                {
                    Directory.Delete(Path.GetDirectoryName(outputPath)!, recursive: true);
                }
            }
        }

        [TestMethod]
        public async Task Execute_AutoWritesCsvWhenInlineResultExceedsThreshold()
        {
            var hmiService = new Mock<IHmiService>();
            hmiService.SetupGet(service => service.IsHmiOpen).Returns(true);
            hmiService.SetupGet(service => service.CurrentHmiName).Returns("HMI_1");
            hmiService
                .Setup(service => service.GetTagsAsync(It.IsAny<HmiTagBrowseOptions>()))
                .ReturnsAsync(Enumerable.Range(0, 300)
                    .Select(index => new HmiTagInfo
                    {
                        Path = $"Analog_{index:D3}_GEN.PV",
                        Name = $"PV_{index:D3}",
                        DisplayName = new string('x', 80),
                        DataType = "Real",
                        HmiDataType = "Float",
                        TagTableName = "CIP_Analog"
                    })
                    .ToList());

            var command = new ListHmiTagsCommand(hmiService.Object);
            var result = await command.ExecuteAsync(
                new CommandArgs(new Dictionary<string, object?>
                {
                    ["hmi-name"] = "HMI_1",
                    ["root-path"] = "Analog"
                }),
                NullLogger.Instance);

            Assert.IsTrue(result.Success, result.Error);
            var artifact = result.Data as CommandArtifactResult;
            Assert.IsNotNull(artifact);
            Assert.AreEqual("csv", artifact!.Format);
            Assert.IsTrue(artifact.InlineOutputSuppressed);
            Assert.IsTrue(File.Exists(artifact.OutputPath));
            File.Delete(artifact.OutputPath);
        }
    }
}
