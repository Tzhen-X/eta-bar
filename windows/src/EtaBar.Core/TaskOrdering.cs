namespace EtaBar.Core;

/// <summary>
/// Urgency-first ordering, host read-sync filtering, and attention counts
/// adhering strictly to <c>docs/ARCHITECTURE.md</c> and <c>docs/DESIGN.md</c>.
/// </summary>
public static class TaskOrdering
{
    public static readonly TimeSpan DefaultStandaloneNoticeWindow = TimeSpan.FromSeconds(5.0);

    /// <summary>
    /// Compute urgency tier matching <c>core/src/snapshot.mjs</c> and <c>docs/DESIGN.md</c> §4.2–4.3:
    /// 0: <c>waiting_user</c>
    /// 1: <c>stalled</c>
    /// 2: unviewed <c>failed</c> / <c>interrupted</c>
    /// 3: active <c>working</c>
    /// 4: <c>waiting_background</c>
    /// 5: host-unread <c>done</c> (<c>seenByUser == false</c>)
    /// 6: standalone recent <c>done</c> notice (<c>seenByUser == null &amp;&amp; needsAttention</c>)
    /// 7: everything else
    /// </summary>
    public static int UrgencyRank(TaskSnapshot task)
    {
        if (task.Status == TaskStatus.WaitingUser)
        {
            return 0;
        }
        if (task.Stalled)
        {
            return 1;
        }
        if (task.Status.IsFailureOrInterrupted() && IsUnviewedTerminal(task))
        {
            return 2;
        }
        if (task.Status == TaskStatus.Working)
        {
            return 3;
        }
        if (task.Status == TaskStatus.WaitingBackground)
        {
            return 4;
        }
        if (task.Status == TaskStatus.Done && task.SeenByUser == false)
        {
            return 5;
        }
        if (task.Status == TaskStatus.Done && task.SeenByUser is null && task.NeedsAttention)
        {
            return 6;
        }
        return 7;
    }

    /// <summary>
    /// True if a terminal task is still unviewed by the user.
    /// Host-synced tasks (<c>seenByUser == true</c>) immediately return false with zero double-dismiss.
    /// </summary>
    public static bool IsUnviewedTerminal(TaskSnapshot task)
    {
        if (!task.Status.IsTerminal())
        {
            return false;
        }
        if (task.SeenByUser == true)
        {
            return false;
        }
        if (task.SeenByUser == false)
        {
            return true;
        }
        return task.NeedsAttention;
    }

    public static IReadOnlyList<TaskSnapshot> VisibleTasks(
        IEnumerable<TaskSnapshot> tasks,
        DateTimeOffset? now = null,
        IReadOnlyDictionary<string, DateTimeOffset>? standaloneFirstSeenTerminal = null,
        TimeSpan? standaloneNoticeWindow = null,
        bool disableStandaloneExpiry = false)
    {
        var effectiveNow = now ?? DateTimeOffset.UtcNow;
        var effectiveWindow = disableStandaloneExpiry
            ? (TimeSpan?)null
            : (standaloneNoticeWindow ?? DefaultStandaloneNoticeWindow);

        var filtered = new List<TaskSnapshot>();
        foreach (var task in tasks)
        {
            if (!task.Status.IsTerminal())
            {
                filtered.Add(task);
                continue;
            }

            // Host confirmed user already visited or settled the thread: drop immediately.
            if (task.SeenByUser == true)
            {
                continue;
            }

            // Host confirmed unread terminal state: stay visible until host flips seenByUser to true.
            if (task.SeenByUser == false)
            {
                filtered.Add(task);
                continue;
            }

            // Standalone MCP-only terminal task: show only as a quiet 5s notice.
            if (!task.NeedsAttention)
            {
                continue;
            }

            if (effectiveWindow is not TimeSpan window)
            {
                filtered.Add(task);
                continue;
            }

            if (standaloneFirstSeenTerminal is not null &&
                standaloneFirstSeenTerminal.TryGetValue(task.Id, out var observedAt))
            {
                if ((effectiveNow - observedAt) <= window)
                {
                    filtered.Add(task);
                }
                continue;
            }

            if (task.UpdatedDate is DateTimeOffset updated)
            {
                var elapsed = effectiveNow - updated;
                if (elapsed <= TimeSpan.Zero || elapsed <= window)
                {
                    filtered.Add(task);
                }
                continue;
            }

            filtered.Add(task);
        }

        filtered.Sort(CompareUrgency);
        return filtered;
    }

    public static int CompareUrgency(TaskSnapshot lhs, TaskSnapshot rhs)
    {
        var lhsRank = UrgencyRank(lhs);
        var rhsRank = UrgencyRank(rhs);
        if (lhsRank != rhsRank)
        {
            return lhsRank.CompareTo(rhsRank);
        }

        // Among active `working` tasks, prefer `scopeExpanded`, then soonest ETA band.
        if (lhsRank == 3)
        {
            if (lhs.Eta.ScopeExpanded != rhs.Eta.ScopeExpanded)
            {
                return lhs.Eta.ScopeExpanded ? -1 : 1;
            }

            switch (lhs.Eta.MinMinutes, rhs.Eta.MinMinutes)
            {
                case (double lMin, double rMin) when Math.Abs(lMin - rMin) > double.Epsilon:
                    return lMin.CompareTo(rMin);
                case (not null, null):
                    return -1;
                case (null, not null):
                    return 1;
            }
        }

        var lhsUpdated = lhs.UpdatedDate?.ToUnixTimeMilliseconds() ?? 0;
        var rhsUpdated = rhs.UpdatedDate?.ToUnixTimeMilliseconds() ?? 0;
        if (lhsUpdated != rhsUpdated)
        {
            return rhsUpdated.CompareTo(lhsUpdated);
        }

        return string.CompareOrdinal(lhs.Id, rhs.Id);
    }

    /// <summary>
    /// Select the single highest-urgency representative task for Compact Pill.
    /// Never blindly selects a routine working task when <c>waiting_user</c>, <c>stalled</c>, or unviewed <c>failed</c> exists.
    /// </summary>
    public static TaskSnapshot? CompactRepresentative(IEnumerable<TaskSnapshot> visibleTasks)
    {
        var sorted = visibleTasks.ToList();
        if (sorted.Count == 0)
        {
            return null;
        }
        sorted.Sort(CompareUrgency);
        return sorted[0];
    }

    public static int AttentionCount(IEnumerable<TaskSnapshot> visibleTasks)
    {
        var count = 0;
        foreach (var task in visibleTasks)
        {
            if (ContributesToAttentionBadge(task))
            {
                count++;
            }
        }
        return count;
    }

    public static bool ContributesToAttentionBadge(TaskSnapshot task)
    {
        if (task.Status == TaskStatus.WaitingUser || task.Stalled)
        {
            return true;
        }
        if (task.Status.IsTerminal())
        {
            if (task.SeenByUser == true)
            {
                return false;
            }
            if (task.SeenByUser == false)
            {
                return true;
            }
            return task.Status.IsFailureOrInterrupted() && task.NeedsAttention;
        }
        return false;
    }

    /// <summary>
    /// Default maximum number of subagent rows shown per task before folding into a toggleable summary row.
    /// </summary>
    public const int DefaultMaxVisibleSubagents = 4;

    /// <summary>
    /// Urgency tier for subagent rows matching <c>core/src/eta-engine.mjs</c>:
    /// <c>waiting_user</c> (0) &gt; <c>working</c> (1) &gt; <c>waiting_background</c> (2) &gt; <c>failed</c>/<c>interrupted</c> (3) &gt; <c>done</c> (4).
    /// </summary>
    public static int SubagentUrgencyRank(SubagentSnapshot subagent) => subagent.Status switch
    {
        TaskStatus.WaitingUser => 0,
        TaskStatus.Working => 1,
        TaskStatus.WaitingBackground => 2,
        TaskStatus.Failed or TaskStatus.Interrupted => 3,
        TaskStatus.Done => 4,
        _ => 4
    };

    /// <summary>
    /// Build a bounded, urgency-ordered display plan for a task's subagent list.
    /// Keeps the top <paramref name="maxVisible"/> highest-urgency subagents visible by default and aggregates
    /// the rest into status buckets so large multi-agent runs never bury active subagents or overflow HUD height.
    /// </summary>
    public static SubagentDisplayPlan BuildSubagentDisplayPlan(
        IReadOnlyList<SubagentSnapshot> subagents,
        bool isExpandedAll = false,
        int maxVisible = DefaultMaxVisibleSubagents)
    {
        var limit = Math.Max(1, maxVisible);
        var ordered = subagents
            .Select((item, index) => (item, index))
            .OrderBy(pair => SubagentUrgencyRank(pair.item))
            .ThenBy(pair => pair.index)
            .Select(pair => pair.item)
            .ToList();

        var canToggle = ordered.Count > limit;
        if (isExpandedAll || !canToggle)
        {
            return new SubagentDisplayPlan(
                Visible: ordered,
                TotalCount: ordered.Count,
                HiddenCount: 0,
                HiddenWaitingCount: 0,
                HiddenActiveCount: 0,
                HiddenFailedCount: 0,
                HiddenDoneCount: 0,
                CanToggle: canToggle,
                IsExpandedAll: isExpandedAll && canToggle);
        }

        var visible = ordered.Take(limit).ToList();
        var waiting = 0;
        var active = 0;
        var failed = 0;
        var done = 0;
        for (var i = limit; i < ordered.Count; i++)
        {
            switch (ordered[i].Status)
            {
                case TaskStatus.WaitingUser:
                    waiting++;
                    break;
                case TaskStatus.Working:
                case TaskStatus.WaitingBackground:
                    active++;
                    break;
                case TaskStatus.Failed:
                case TaskStatus.Interrupted:
                    failed++;
                    break;
                case TaskStatus.Done:
                    done++;
                    break;
            }
        }

        return new SubagentDisplayPlan(
            Visible: visible,
            TotalCount: ordered.Count,
            HiddenCount: ordered.Count - limit,
            HiddenWaitingCount: waiting,
            HiddenActiveCount: active,
            HiddenFailedCount: failed,
            HiddenDoneCount: done,
            CanToggle: true,
            IsExpandedAll: false);
    }
}

/// <summary>
/// Folded or expanded subagent presentation slice for a single task row.
/// </summary>
public sealed record SubagentDisplayPlan(
    IReadOnlyList<SubagentSnapshot> Visible,
    int TotalCount,
    int HiddenCount,
    int HiddenWaitingCount,
    int HiddenActiveCount,
    int HiddenFailedCount,
    int HiddenDoneCount,
    bool CanToggle,
    bool IsExpandedAll);

/// <summary>
/// Tracks the highest observed percent per active task so <c>eta.scopeExpanded</c> can render an honest peak tick.
/// </summary>
public sealed class PeakProgressTracker
{
    private readonly Dictionary<string, int> _peaksByTaskId = new(StringComparer.Ordinal);

    public PeakProgressTracker(IDictionary<string, int>? initialPeaks = null)
    {
        if (initialPeaks is null)
        {
            return;
        }
        foreach (var (key, value) in initialPeaks)
        {
            _peaksByTaskId[key] = Math.Clamp(value, 0, 100);
        }
    }

    public void Ingest(IEnumerable<TaskSnapshot> tasks)
    {
        var activeTasks = tasks.Where(t => !t.Status.IsTerminal()).ToList();
        var activeIds = activeTasks.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var key in _peaksByTaskId.Keys.Where(k => !activeIds.Contains(k)).ToList())
        {
            _peaksByTaskId.Remove(key);
        }

        foreach (var task in activeTasks)
        {
            if (task.ClampedPercent is not int pct)
            {
                continue;
            }
            if (_peaksByTaskId.TryGetValue(task.Id, out var existing))
            {
                if (pct > existing)
                {
                    _peaksByTaskId[task.Id] = pct;
                }
            }
            else
            {
                _peaksByTaskId[task.Id] = pct;
            }
        }
    }

    /// <summary>
    /// Returns the prior observed high-water mark (<c>0..100</c>) to draw for a <c>scopeExpanded</c> task,
    /// or <c>null</c> if no higher prior peak has been observed yet.
    /// </summary>
    public int? PeakPercent(TaskSnapshot task)
    {
        if (!task.Eta.ScopeExpanded || task.Status.IsTerminal())
        {
            return null;
        }
        var current = task.ClampedPercent ?? 0;
        if (_peaksByTaskId.TryGetValue(task.Id, out var observed) && observed > current)
        {
            return Math.Min(100, observed);
        }
        return null;
    }
}
