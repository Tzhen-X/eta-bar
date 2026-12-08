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
}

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
