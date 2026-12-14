using EtaBar.Core;
using Xunit;
using TaskStatus = EtaBar.Core.TaskStatus;

namespace EtaBar.Tests;

public sealed class TaskOrderingTests
{
    [Fact]
    public void CompactUrgencyPrecedenceStrictlyOrdersHighestUrgencyFirst()
    {
        var now = DemoFixtures.ReferenceNowDate;

        var doneTask = new TaskSnapshot
        {
            Id = "done-unread",
            Title = "lint-api",
            Status = TaskStatus.Done,
            Percent = 100,
            UpdatedAt = DemoFixtures.ReferenceNowIso,
            NeedsAttention = true,
            SeenByUser = false
        };
        var workingTask = new TaskSnapshot
        {
            Id = "working-normal",
            Title = "auth-refactor",
            Status = TaskStatus.Working,
            Percent = 55,
            Eta = new EtaEstimate { Label = "~3-6m", MinMinutes = 3, MaxMinutes = 6 },
            UpdatedAt = DemoFixtures.ReferenceNowIso
        };
        var failedTask = new TaskSnapshot
        {
            Id = "failed-unread",
            Title = "migrate-schema",
            Status = TaskStatus.Failed,
            UpdatedAt = DemoFixtures.ReferenceNowIso,
            NeedsAttention = true,
            SeenByUser = false
        };
        var stalledTask = new TaskSnapshot
        {
            Id = "stalled-e2e",
            Title = "run-e2e-suite",
            Status = TaskStatus.Working,
            Percent = 60,
            Stalled = true,
            StalledForMs = 240_000,
            UpdatedAt = DemoFixtures.ReferenceNowIso,
            NeedsAttention = true
        };
        var waitingTask = new TaskSnapshot
        {
            Id = "waiting-approval",
            Title = "fix-sqlite-lock",
            Status = TaskStatus.WaitingUser,
            Stage = "Needs shell approval",
            UpdatedAt = DemoFixtures.ReferenceNowIso,
            NeedsAttention = true
        };

        var all = TaskOrdering.VisibleTasks(new[] { doneTask, workingTask, failedTask, stalledTask, waitingTask }, now);
        Assert.Equal("waiting-approval", TaskOrdering.CompactRepresentative(all)?.Id);
        Assert.Equal(4, TaskOrdering.AttentionCount(all));

        var noWaiting = TaskOrdering.VisibleTasks(new[] { doneTask, workingTask, failedTask, stalledTask }, now);
        Assert.Equal("stalled-e2e", TaskOrdering.CompactRepresentative(noWaiting)?.Id);
        Assert.Equal(3, TaskOrdering.AttentionCount(noWaiting));

        var noStalled = TaskOrdering.VisibleTasks(new[] { doneTask, workingTask, failedTask }, now);
        Assert.Equal("failed-unread", TaskOrdering.CompactRepresentative(noStalled)?.Id);

        var workingAndDone = TaskOrdering.VisibleTasks(new[] { doneTask, workingTask }, now);
        Assert.Equal("working-normal", TaskOrdering.CompactRepresentative(workingAndDone)?.Id);

        var onlyDone = TaskOrdering.VisibleTasks(new[] { doneTask }, now);
        Assert.Equal("done-unread", TaskOrdering.CompactRepresentative(onlyDone)?.Id);
        Assert.Equal(1, TaskOrdering.AttentionCount(onlyDone));
    }

    [Fact]
    public void HostReadSyncDropsSeenTerminalTasksImmediately()
    {
        var now = DemoFixtures.ReferenceNowDate;
        var unreadDone = new TaskSnapshot
        {
            Id = "t3-thread-1",
            Source = TaskSource.T3,
            Title = "lint-api",
            Status = TaskStatus.Done,
            Percent = 100,
            UpdatedAt = DemoFixtures.ReferenceNowIso,
            NeedsAttention = true,
            SeenByUser = false,
            ThreadId = "thread-1"
        };

        var beforeView = TaskOrdering.VisibleTasks(new[] { unreadDone }, now);
        Assert.Single(beforeView);
        Assert.Equal(1, TaskOrdering.AttentionCount(beforeView));

        var viewedDone = unreadDone with { NeedsAttention = false, SeenByUser = true };
        var afterView = TaskOrdering.VisibleTasks(new[] { viewedDone }, now);
        Assert.Empty(afterView);
        Assert.Equal(0, TaskOrdering.AttentionCount(afterView));
    }

    [Fact]
    public void StandaloneMcpDoneNoticeAutoExpiresAfter5SecondsWithoutStickyBadge()
    {
        var t0 = DemoFixtures.ReferenceNowDate;
        var mcpDone = new TaskSnapshot
        {
            Id = "mcp-standalone",
            Source = TaskSource.Mcp,
            Title = "format-code",
            Status = TaskStatus.Done,
            Percent = 100,
            UpdatedAt = SnapshotDateParser.FormatIso8601(t0),
            NeedsAttention = true,
            SeenByUser = null
        };
        var firstSeen = new Dictionary<string, DateTimeOffset> { ["mcp-standalone"] = t0 };

        var visibleAt2s = TaskOrdering.VisibleTasks(new[] { mcpDone }, t0.AddSeconds(2), firstSeen);
        Assert.Single(visibleAt2s);
        Assert.Equal(0, TaskOrdering.AttentionCount(visibleAt2s));

        var visibleAt6s = TaskOrdering.VisibleTasks(new[] { mcpDone }, t0.AddSeconds(6), firstSeen);
        Assert.Empty(visibleAt6s);
    }

    [Fact]
    public void PeakProgressTrackerRetainsObservedPeakAndNeverFabricatesColdStartPeak()
    {
        var tracker = new PeakProgressTracker();
        var beforeExpansion = new TaskSnapshot
        {
            Id = "build-cache",
            Title = "build-cache",
            Status = TaskStatus.Working,
            Percent = 72,
            Eta = new EtaEstimate { Label = "~1-3m", MinMinutes = 1, MaxMinutes = 3, ScopeExpanded = false }
        };
        tracker.Ingest(new[] { beforeExpansion });
        Assert.Null(tracker.PeakPercent(beforeExpansion));

        var afterExpansion = beforeExpansion with
        {
            Percent = 45,
            Eta = new EtaEstimate { Label = "~6-10m", MinMinutes = 6, MaxMinutes = 10, ScopeExpanded = true }
        };
        tracker.Ingest(new[] { afterExpansion });
        Assert.Equal(72, tracker.PeakPercent(afterExpansion));

        var coldStartExpanded = new TaskSnapshot
        {
            Id = "cold-start-task",
            Title = "cold-start-task",
            Status = TaskStatus.Working,
            Percent = 31,
            Eta = new EtaEstimate { Label = "~4-8m", MinMinutes = 4, MaxMinutes = 8, ScopeExpanded = true }
        };
        tracker.Ingest(new[] { coldStartExpanded });
        Assert.Null(tracker.PeakPercent(coldStartExpanded));
    }

    [Fact]
    public void TerminalNoticesFixtureIncludesFailedActiveAndTwoBackToBackDoneItems()
    {
        var notices = DemoFixtures.TerminalNotices();
        var ordered = TaskOrdering.VisibleTasks(notices.Tasks, DemoFixtures.ReferenceNowDate, disableStandaloneExpiry: true);

        Assert.Equal(4, ordered.Count);
        Assert.Equal("migrate-schema", ordered[0].Title);
        Assert.Equal("auth-refactor", ordered[1].Title);
        Assert.Equal("lint-api", ordered[2].Title);
        Assert.Equal("build-docs", ordered[3].Title);
        Assert.True(ordered[2].Status == TaskStatus.Done && ordered[3].Status == TaskStatus.Done);
    }

    [Fact]
    public void SubagentDisplayPlanPrioritizesUrgentSubagentsCapsToFourAndFormatsBilingualBuckets()
    {
        var subagents = new List<SubagentSnapshot>();
        for (var i = 0; i < 91; i++)
        {
            subagents.Add(new SubagentSnapshot
            {
                Id = $"done-{i}",
                Title = $"done-{i}",
                Agent = "antigravity",
                Status = TaskStatus.Done,
                Percent = 100
            });
        }
        for (var i = 0; i < 3; i++)
        {
            subagents.Add(new SubagentSnapshot
            {
                Id = $"fail-{i}",
                Title = $"fail-{i}",
                Agent = "antigravity",
                Status = TaskStatus.Failed
            });
        }
        for (var i = 0; i < 5; i++)
        {
            subagents.Add(new SubagentSnapshot
            {
                Id = $"work-{i}",
                Title = $"work-{i}",
                Agent = "antigravity",
                Status = TaskStatus.Working,
                Percent = 40
            });
        }
        subagents.Add(new SubagentSnapshot
        {
            Id = "wait-0",
            Title = "wait-0",
            Agent = "codex",
            Status = TaskStatus.WaitingUser
        });

        var folded = TaskOrdering.BuildSubagentDisplayPlan(subagents, isExpandedAll: false);
        Assert.Equal(new[] { "wait-0", "work-0", "work-1", "work-2" }, folded.Visible.Select(s => s.Id).ToArray());
        Assert.Equal(100, folded.TotalCount);
        Assert.Equal(96, folded.HiddenCount);
        Assert.Equal(0, folded.HiddenWaitingCount);
        Assert.Equal(2, folded.HiddenActiveCount);
        Assert.Equal(3, folded.HiddenFailedCount);
        Assert.Equal(91, folded.HiddenDoneCount);
        Assert.True(folded.CanToggle);
        Assert.False(folded.IsExpandedAll);

        Assert.Equal(
            "还有 96 个子任务（2 运行中 · 3 失败 · 91 已完成）",
            L10n.HiddenSubagentsSummary(folded, ResolvedLanguage.SimplifiedChinese));
        Assert.Equal(
            "+96 more subagents (2 active, 3 failed, 91 done)",
            L10n.HiddenSubagentsSummary(folded, ResolvedLanguage.English));
        Assert.Equal("收起子任务", L10n.CollapseSubagentsLabel(ResolvedLanguage.SimplifiedChinese));
        Assert.Equal("Collapse subagents", L10n.CollapseSubagentsLabel(ResolvedLanguage.English));

        var expanded = TaskOrdering.BuildSubagentDisplayPlan(subagents, isExpandedAll: true);
        Assert.Equal(100, expanded.Visible.Count);
        Assert.Equal("wait-0", expanded.Visible[0].Id);
        Assert.Equal(0, expanded.HiddenCount);
        Assert.True(expanded.CanToggle);
        Assert.True(expanded.IsExpandedAll);

        var small = TaskOrdering.BuildSubagentDisplayPlan(subagents.TakeLast(4).ToList(), isExpandedAll: false);
        Assert.Equal(4, small.Visible.Count);
        Assert.Equal(0, small.HiddenCount);
        Assert.False(small.CanToggle);
        Assert.False(small.IsExpandedAll);

        var oneHidden = TaskOrdering.BuildSubagentDisplayPlan(subagents.Take(5).ToList(), isExpandedAll: false);
        Assert.Equal("+1 more subagent (1 done)", L10n.HiddenSubagentsSummary(oneHidden, ResolvedLanguage.English));
    }
}
