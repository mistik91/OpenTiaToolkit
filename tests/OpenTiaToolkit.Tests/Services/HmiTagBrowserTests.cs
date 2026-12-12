using Moq;
using OpenTiaToolkit.Core.Models;
using OpenTiaToolkit.Core.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace OpenTiaToolkit.Tests.Services;

[TestClass]
public class HmiTagBrowserTests
{
    [TestMethod]
    public void List_StopsBeforeFetchingAnotherRootAndSortsOnlyTheSelectedRows()
    {
        var disposed = false;
        IEnumerable<Tag> Roots()
        {
            try
            {
                for (var index = 10; index > 0; index--) yield return new Tag($"Pump{index:D2}");
                throw new AssertFailedException("Advanced past the requested limit.");
            }
            finally { disposed = true; }
        }

        var browser = new Browser(Roots());
        var result = browser.List(new HmiTagBrowseOptions
        {
            MaxResults = 10,
            MaxDepth = 0,
            IncludeDetails = false,
            IncludeLoggingCounts = false
        }, "");

        Assert.IsTrue(disposed);
        Assert.AreEqual(10, result.Count);
        Assert.AreEqual("Pump01", result[0].Name);
        Assert.AreEqual("Pump10", result[9].Name);
        Assert.AreEqual(10, browser.Reads);
        Assert.AreEqual(0, browser.DetailReads);
        Assert.AreEqual(0, browser.MemberReads.Count);
        Assert.AreEqual(0, browser.LoggingReads.Count);
    }

    [TestMethod]
    public void List_StopsAcrossAncestorsAndReadsCountsOnceOnlyWhenNeeded()
    {
        var children = new Mock<ICollection<Tag>>(MockBehavior.Strict);
        children.SetupGet(items => items.Count).Returns(2);
        children.Setup(items => items.GetEnumerator()).Returns(() => FirstChild().GetEnumerator());
        IEnumerable<Tag> FirstChild()
        {
            yield return new Tag("PV") { Children = new[] { new Tag("Skipped") } };
            throw new AssertFailedException("Advanced to the next child.");
        }
        var browser = new Browser(new[] { new Tag("Motor") { Children = children.Object }, new Tag("Other") });
        var result = browser.List(new HmiTagBrowseOptions { Filter = "  pv ", MaxResults = 1 }, "");

        var row = result.Single();
        Assert.AreEqual("Motor.PV", row.Path);
        Assert.AreEqual(1, row.MemberCount);
        Assert.IsTrue(row.HasMembers);
        Assert.AreEqual(3, row.LoggingTagCount);
        Assert.AreEqual(2, browser.Reads);
        CollectionAssert.AreEqual(new[] { "Motor", "PV" }, browser.MemberReads);
        CollectionAssert.AreEqual(new[] { "PV" }, browser.LoggingReads);
        children.VerifyGet(items => items.Count, Times.Once);
        children.Verify(items => items.GetEnumerator(), Times.Once);
    }

    [TestMethod]
    [DataRow("pressure")]
    [DataRow("real")]
    [DataRow("float")]
    [DataRow("instruments")]
    public void List_FilterMatchesEachDetailAtTheDepthLimit(string filter)
    {
        var browser = new Browser(new[] { new Tag("Signal") { Detailed = true, Children = new[] { new Tag("Child") } } });
        var row = browser.List(new HmiTagBrowseOptions
        {
            Filter = filter,
            MaxDepth = 0,
            IncludeLoggingCounts = false
        }, "").Single();
        Assert.AreEqual("Pressure", row.DisplayName);
        Assert.AreEqual("Real", row.DataType);
        Assert.AreEqual("Float", row.HmiDataType);
        Assert.AreEqual("Instruments", row.TagTableName);
        Assert.AreEqual(1, row.MemberCount);
        Assert.IsTrue(row.HasMembers);
        Assert.AreEqual(1, browser.Reads);
        Assert.AreEqual(0, browser.LoggingReads.Count);
    }

    [TestMethod]
    public void List_ScopedLookupPreservesPathAndUsesDepthRelativeToRoot()
    {
        var browser = new Browser(NoRoots());
        Assert.AreEqual(0, browser.List(new HmiTagBrowseOptions(), "Missing").Count);
        browser.Root = new Tag("Pump") { Children = new[] { new Tag("Run"), new Tag("Auto") } };
        var options = new HmiTagBrowseOptions { MaxDepth = 1, IncludeDetails = false, Filter = "pump" };
        var result = browser.List(options, "Group.pump");

        Assert.AreEqual("Group.pump", browser.LastLookup);
        CollectionAssert.AreEqual(new[] { "Group.pump", "Group.pump.Auto", "Group.pump.Run" },
            result.Select(row => row.Path).ToArray());
        Assert.AreEqual("Pump", result[0].Name);
        Assert.IsTrue(result.All(row => !row.HasMembers && row.MemberCount == 0 && row.LoggingTagCount == 3));
        CollectionAssert.AreEqual(new[] { "Pump" }, browser.MemberReads);
        Assert.AreEqual(0, browser.DetailReads);

        static IEnumerable<Tag> NoRoots()
        {
            yield return new Tag("Wrong");
            throw new AssertFailedException("Scoped lookup scanned the root collection.");
        }
    }

    [TestMethod]
    public void List_UnmatchedLeafSkipsMemberAndLoggingReadsAndDoesNotReusePreviousResults()
    {
        var browser = new Browser(new[] { new Tag("Motor") { Detailed = true } });
        var options = new HmiTagBrowseOptions { MaxDepth = 0, Filter = "Pressure", IncludeDetails = false };
        Assert.AreEqual(0, browser.List(options, "").Count);
        options.IncludeDetails = true;
        options.Filter = "Missing";
        Assert.AreEqual(0, browser.List(options, "").Count);
        Assert.AreEqual(0, browser.MemberReads.Count);
        Assert.AreEqual(0, browser.LoggingReads.Count);
        options.Filter = "Pressure";
        Assert.AreEqual(1, browser.List(options, "").Count);
        Assert.AreEqual(3, browser.Reads);
    }

    [TestMethod]
    public void ScanLimit_CountsUnmatchedParentsAndChildrenBeforeReadingAnotherTag()
    {
        var browser = new Browser(new[]
        {
            new Tag("Pump") { Children = new[] { new Tag("Run"), new Tag("Auto") } },
            new Tag("Valve")
        });
        var options = new HmiTagBrowseOptions { Filter = "Run", MaxScanned = 3, MaxResults = 10 };
        var failure = Assert.ThrowsException<HmiTagScanLimitException>(() => browser.List(options, ""));

        Assert.AreEqual(3, failure.Scanned);
        Assert.AreEqual(1, failure.Matched);
        Assert.AreEqual(3, browser.Reads);
        CollectionAssert.AreEqual(new[] { "Run" }, browser.LoggingReads);
    }

    [TestMethod]
    public void ScanLimit_AllowsExactCompletionAndStopsWhenTheLastPermittedTagFillsTheResultLimit()
    {
        var browser = new Browser(new[] { new Tag("First"), new Tag("Target"), new Tag("Last") });
        var options = new HmiTagBrowseOptions { Filter = "Target", MaxScanned = 2, MaxResults = 1 };
        Assert.AreEqual("Target", browser.List(options, "").Single().Path);
        Assert.AreEqual(2, browser.Reads);

        options.Filter = "Missing";
        options.MaxScanned = 3;
        Assert.AreEqual(0, browser.List(options, "").Count);
        Assert.AreEqual(5, browser.Reads);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void List_ScalarsSkipMemberAccessWhileUnknownAndStructuredTagsStillTraverse(bool details)
    {
        var scalar = new Tag("State") { Scalar = true, Detailed = true };
        var nested = new Tag("Channel") { Children = new[] { scalar } };
        var browser = new Browser(new[] { new Tag("Pump") { Children = new[] { nested } } });
        var result = browser.List(new HmiTagBrowseOptions
        {
            IncludeDetails = details,
            IncludeLoggingCounts = true,
            Filter = details ? "Pressure" : "State"
        }, "");

        var row = result.Single();
        Assert.AreEqual("Pump.Channel.State", row.Path);
        Assert.AreEqual(details ? "Real" : null, row.DataType);
        Assert.IsFalse(row.HasMembers);
        Assert.AreEqual(0, row.MemberCount);
        Assert.AreEqual(3, row.LoggingTagCount);
        CollectionAssert.AreEqual(new[] { "Pump", "Channel" }, browser.MemberReads);
        CollectionAssert.AreEqual(new[] { "State" }, browser.LoggingReads);
    }

    [TestMethod]
    public void Capture_RecordsAllTagsInNativeOrderAndReuseNeverReadsTheSource()
    {
        var source = new Browser(new[]
        {
            new Tag("Z") { Children = new[] { new Tag("Sensor") { Detailed = true } } },
            new Tag("B"), new Tag("A")
        });
        var store = new HmiTagSnapshotStore();
        var capture = new HmiTagBrowseOptions
        {
            SnapshotMode = HmiTagSnapshotMode.Capture,
            MaxScanned = 4,
            MaxDepth = 2,
            MaxResults = 1,
            Filter = "Z"
        };
        var first = source.List(capture, "", store).Single();
        Assert.AreEqual("Z", first.Path);
        Assert.AreEqual(4, source.Reads);
        Assert.AreEqual(4, source.LoggingReads.Count);
        Assert.IsNotNull(capture.SnapshotStartedUtc);
        first.Path = "mutated by caller";

        var query = new HmiTagBrowseOptions
        {
            SnapshotMode = HmiTagSnapshotMode.Reuse,
            MaxDepth = 2,
            MaxResults = 3
        };
        var offline = new Browser(Forbidden());
        var replay = offline.List(query, "", store);
        CollectionAssert.AreEqual(new[] { "B", "Z", "Z.Sensor" }, replay.Select(r => r.Path).ToArray());
        Assert.AreEqual(capture.SnapshotStartedUtc, query.SnapshotStartedUtc);
        Assert.AreEqual(1, replay[1].MemberCount);
        Assert.AreEqual(3, replay[2].LoggingTagCount);
        query.Filter = "  pressure ";
        Assert.AreEqual("Z.Sensor", offline.List(query, "", store).Single().Path);
        query.IncludeDetails = false;
        Assert.AreEqual(0, offline.List(query, "", store).Count);
        query.Filter = null;
        query.IncludeLoggingCounts = false;
        query.MaxDepth = 0;
        query.MaxScanned = 3;
        var top = offline.List(query, "", store);
        CollectionAssert.AreEqual(new[] { "A", "B", "Z" }, top.Select(r => r.Path).ToArray());
        Assert.IsTrue(top.All(r => r.MemberCount == 0 && !r.HasMembers && r.DataType == null && r.LoggingTagCount == 0));
        Assert.AreEqual(0, offline.Reads);

        static IEnumerable<Tag> Forbidden()
        {
            yield return new Tag("Unexpected");
            throw new AssertFailedException("Snapshot replay accessed live roots.");
        }
    }

    [TestMethod]
    public void Reuse_RejectsMissingCoverageAndInvalidatedHmiWithoutLiveFallback()
    {
        var session = new EngineeringSessionContext();
        var browser = new Browser(Array.Empty<Tag>()) { Root = new Tag("Motor") };
        var options = new HmiTagBrowseOptions
        {
            MaxScanned = 1,
            MaxDepth = 0,
            IncludeDetails = false,
            IncludeLoggingCounts = false,
            SnapshotMode = HmiTagSnapshotMode.Capture
        };
        browser.List(options, "Group.Motor", session.TagSnapshots);
        browser.LastLookup = null;
        options.SnapshotMode = HmiTagSnapshotMode.Reuse;
        void Reject(string path = "Group.Motor") =>
            Assert.ThrowsException<HmiTagSnapshotException>(() => browser.List(options, path, session.TagSnapshots));
        Reject("");
        Reject("Other");
        options.MaxDepth = 1;
        Reject();
        options.MaxDepth = 0;
        options.IncludeDetails = true;
        Reject();
        options.IncludeDetails = false;
        options.IncludeLoggingCounts = true;
        Reject();
        options.IncludeLoggingCounts = false;
        Assert.AreEqual("Group.Motor", browser.List(options, "Group.Motor", session.TagSnapshots).Single().Path);
        session.ClearHmiSelection();
        Reject();
        Assert.IsNull(browser.LastLookup);
        Assert.AreEqual(1, browser.Reads);
    }

    [TestMethod]
    public void Capture_RequiresBudgetAndDiscardedRefreshLeavesNoSnapshot()
    {
        var store = new HmiTagSnapshotStore();
        var source = new Browser(new[] { new Tag("Z"), new Tag("B"), new Tag("A") });
        var options = new HmiTagBrowseOptions { SnapshotMode = HmiTagSnapshotMode.Capture, MaxResults = 1 };
        Assert.ThrowsException<HmiTagSnapshotException>(() => source.List(options, "", store));
        Assert.AreEqual(0, source.Reads);
        options.MaxScanned = 3;
        source.List(options, "", store);
        options.SnapshotMode = HmiTagSnapshotMode.Reuse;
        options.MaxScanned = 1;
        Assert.AreEqual("Z", source.List(options, "", store).Single().Name);
        options.Filter = "A";
        var replayLimit = Assert.ThrowsException<HmiTagScanLimitException>(() => source.List(options, "", store));
        Assert.AreEqual(0, replayLimit.Matched);
        Assert.AreEqual(1, replayLimit.Scanned);
        options.Filter = null;
        options.MaxScanned = 2;
        options.SnapshotMode = HmiTagSnapshotMode.Capture;
        var captureLimit = Assert.ThrowsException<HmiTagScanLimitException>(() => source.List(options, "", store));
        Assert.AreEqual(2, captureLimit.Matched);
        Assert.AreEqual(2, captureLimit.Scanned);
        options.SnapshotMode = HmiTagSnapshotMode.Reuse;
        Assert.ThrowsException<HmiTagSnapshotException>(() => source.List(options, "", store));
        Assert.AreEqual(5, source.Reads);
        Assert.IsNull(options.SnapshotStartedUtc);
        options.SnapshotMode = HmiTagSnapshotMode.Live;
        Assert.AreEqual("Z", source.List(options, "", store).Single().Name);
        Assert.AreEqual(6, source.Reads);
    }

    [TestMethod]
    public void ScanProgress_CountsNonmatchesAndCancelsBeforePublishingSnapshot()
    {
        var source = new Browser(new[] { new Tag("Pump"), new Tag("Valve"), new Tag("Valve2") });
        var store = new HmiTagSnapshotStore();
        using var cancel = new CancellationTokenSource();
        var options = new HmiTagBrowseOptions
        {
            Filter = "Valve",
            SnapshotMode = HmiTagSnapshotMode.Capture,
            MaxScanned = 3,
            MaxResults = 1,
            CancellationToken = cancel.Token,
            ReportProgress = (scanned, matched) =>
            {
                if (scanned < 3) return;
                Assert.AreEqual(2, matched);
                cancel.Cancel();
            }
        };
        Assert.ThrowsException<OperationCanceledException>(() => source.List(options, "", store));
        Assert.IsNull(options.SnapshotStartedUtc);
        Assert.ThrowsException<HmiTagSnapshotException>(() => source.List(
            new HmiTagBrowseOptions { SnapshotMode = HmiTagSnapshotMode.Reuse }, "", store));
    }

    [TestMethod]
    public void Cancellation_StopsBeforeAdvancingToTheNextNativeTag()
    {
        using var cancel = new CancellationTokenSource();
        var source = new Browser(Tags()) { OnRead = cancel.Cancel };
        var options = new HmiTagBrowseOptions { MaxDepth = 0, CancellationToken = cancel.Token };
        Assert.ThrowsException<OperationCanceledException>(() => source.List(options, ""));
        Assert.AreEqual(1, source.Reads);
        IEnumerable<Tag> Tags()
        {
            yield return new Tag("First");
            throw new AssertFailedException("Advanced after cancellation.");
        }
    }

    [TestMethod]
    public void DisplayNames_SubsetSkipsLabelMatchesButKeepsOtherMetadata()
    {
        var source = new Browser(new[] { new Tag("Sensor") { Detailed = true } });
        var store = new HmiTagSnapshotStore();
        var options = new HmiTagBrowseOptions
        {
            SnapshotMode = HmiTagSnapshotMode.Capture,
            MaxScanned = 1,
            IncludeDisplayNames = false,
            Filter = "Pressure"
        };
        Assert.AreEqual(0, source.List(options, "", store).Count);
        options.SnapshotMode = HmiTagSnapshotMode.Reuse;
        options.Filter = "Instruments";
        var row = source.List(options, "", store).Single();
        Assert.IsNull(row.DisplayName);
        Assert.AreEqual("Real", row.DataType);
        Assert.AreEqual("Float", row.HmiDataType);
        options.IncludeDisplayNames = true;
        Assert.ThrowsException<HmiTagSnapshotException>(() => source.List(options, "", store));
        options.SnapshotMode = HmiTagSnapshotMode.Capture;
        Assert.AreEqual("Pressure", source.List(options, "", store).Single().DisplayName);
        options.SnapshotMode = HmiTagSnapshotMode.Reuse;
        options.IncludeDisplayNames = false;
        Assert.IsNull(source.List(options, "", store).Single().DisplayName);
        options.Filter = "Pressure";
        Assert.AreEqual(0, source.List(options, "", store).Count);
    }

    public sealed class Tag(string name)
    {
        public string Name { get; } = name;
        public bool Detailed { get; set; }
        public bool Scalar { get; set; }
        public ICollection<Tag> Children { get; set; } = Array.Empty<Tag>();
    }

    private sealed class Browser(IEnumerable<Tag> roots) : IHmiTagSource<Tag>
    {
        internal int Reads;
        internal Action? OnRead;
        internal int DetailReads;
        internal readonly List<string> MemberReads = new();
        internal readonly List<string> LoggingReads = new();
        internal Tag? Root;
        internal string? LastLookup;

        public IEnumerable<Tag> Roots => roots;
        public Tag? Find(string normalizedPath)
        {
            LastLookup = normalizedPath;
            return Root;
        }

        public HmiTagFields ReadFields(Tag tag, bool includeDetails, bool includeDisplayNames, bool canDescend)
        {
            Reads++;
            OnRead?.Invoke();
            if (includeDetails) DetailReads++;
            return includeDetails && tag.Detailed
                ? new HmiTagFields(tag.Name, includeDisplayNames ? "Pressure" : null, "Real", "Float", "Instruments", tag.Scalar)
                : new HmiTagFields(tag.Name, isScalar: tag.Scalar);
        }

        public ICollection<Tag> Members(Tag tag)
        {
            MemberReads.Add(tag.Name);
            return tag.Children;
        }

        public int LoggingCount(Tag tag)
        {
            LoggingReads.Add(tag.Name);
            return 3;
        }
    }
}
