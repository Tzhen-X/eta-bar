import Foundation

/// Urgency-first ordering, host read-sync filtering, and attention counts
/// adhering strictly to `docs/ARCHITECTURE.md` and `docs/DESIGN.md`.
public enum TaskOrdering {
    /// Default auto-expiry window for standalone MCP-only terminal notices (`seenByUser == nil`).
    public static let defaultStandaloneNoticeSeconds: TimeInterval = 5.0

    /// Compute urgency tier matching `core/src/snapshot.mjs` and `docs/DESIGN.md` §4.2–4.3:
    /// 0: `waiting_user`
    /// 1: `stalled`
    /// 2: unviewed `failed` / `interrupted`
    /// 3: active `working`
    /// 4: `waiting_background`
    /// 5: host-unread `done` (`seenByUser == false`)
    /// 6: standalone recent `done` notice (`seenByUser == nil && needsAttention`)
    /// 7: everything else
    public static func urgencyRank(for task: TaskSnapshot) -> Int {
        if task.status == .waitingUser {
            return 0
        }
        if task.stalled {
            return 1
        }
        if task.status.isFailureOrInterrupted && isUnviewedTerminal(task) {
            return 2
        }
        if task.status == .working {
            return 3
        }
        if task.status == .waitingBackground {
            return 4
        }
        if task.status == .done && task.seenByUser == false {
            return 5
        }
        if task.status == .done && task.seenByUser == nil && task.needsAttention {
            return 6
        }
        return 7
    }

    /// True if a terminal task is still unviewed by the user.
    /// Host-synced tasks (`seenByUser == true`) immediately return false with zero double-dismiss.
    public static func isUnviewedTerminal(_ task: TaskSnapshot) -> Bool {
        guard task.status.isTerminal else { return false }
        if task.seenByUser == true {
            return false
        }
        if task.seenByUser == false {
            return true
        }
        return task.needsAttention
    }

    /// Filter and sort tasks for presentation.
    /// - Parameters:
    ///   - tasks: Raw tasks from `EtaSnapshot`.
    ///   - now: Reference timestamp for standalone notice expiry.
    ///   - standaloneFirstSeenTerminal: Optional map of when each standalone terminal task was first observed live.
    ///   - standaloneNoticeWindow: Expiry window for standalone MCP-only terminal notices (`nil` disables time cutoff, useful for static fixtures).
    public static func visibleTasks(
        from tasks: [TaskSnapshot],
        now: Date = Date(),
        standaloneFirstSeenTerminal: [String: Date] = [:],
        standaloneNoticeWindow: TimeInterval? = defaultStandaloneNoticeSeconds
    ) -> [TaskSnapshot] {
        let filtered = tasks.filter { task in
            guard task.status.isTerminal else {
                return true
            }
            // Host confirmed user already visited or settled the thread: drop immediately.
            if task.seenByUser == true {
                return false
            }
            // Host confirmed unread terminal state: stay visible until host flips seenByUser to true.
            if task.seenByUser == false {
                return true
            }
            // Standalone MCP-only terminal task: show only as a quiet 5s notice.
            guard task.needsAttention else {
                return false
            }
            guard let window = standaloneNoticeWindow else {
                return true
            }
            if let observedAt = standaloneFirstSeenTerminal[task.id] {
                return now.timeIntervalSince(observedAt) <= window
            }
            if let updated = task.updatedDate {
                return max(0, now.timeIntervalSince(updated)) <= window
            }
            return true
        }

        return filtered.sorted(by: compareUrgency)
    }

    /// Strict comparator matching `core/src/snapshot.mjs` urgency ordering.
    public static func compareUrgency(_ lhs: TaskSnapshot, _ rhs: TaskSnapshot) -> Bool {
        let lhsRank = urgencyRank(for: lhs)
        let rhsRank = urgencyRank(for: rhs)
        if lhsRank != rhsRank {
            return lhsRank < rhsRank
        }

        // Among active `working` tasks, prefer `scopeExpanded`, then soonest ETA band.
        if lhsRank == 3 {
            if lhs.eta.scopeExpanded != rhs.eta.scopeExpanded {
                return lhs.eta.scopeExpanded
            }
            switch (lhs.eta.minMinutes, rhs.eta.minMinutes) {
            case let (lMin?, rMin?) where lMin != rMin:
                return lMin < rMin
            case (.some, .none):
                return true
            case (.none, .some):
                return false
            default:
                break
            }
        }

        let lhsUpdated = lhs.updatedDate?.timeIntervalSince1970 ?? 0
        let rhsUpdated = rhs.updatedDate?.timeIntervalSince1970 ?? 0
        if lhsUpdated != rhsUpdated {
            return lhsUpdated > rhsUpdated
        }

        return lhs.id < rhs.id
    }

    /// Select the single highest-urgency representative task for Compact Pill and Top Notch bar.
    /// Never blindly selects a routine working task when `waiting_user`, `stalled`, or unviewed `failed` exists.
    public static func compactRepresentative(from visibleTasks: [TaskSnapshot]) -> TaskSnapshot? {
        visibleTasks.sorted(by: compareUrgency).first
    }

    /// Count sessions contributing to the macOS top-right red attention badge (`#FF453A`).
    /// - Includes: `waiting_user`, `stalled`, host-unread `done`/`failed`/`interrupted` (`seenByUser == false`),
    ///   and active standalone `failed`/`interrupted` notices.
    /// - Excludes: `seenByUser == true` and standalone MCP `done` notices (`seenByUser == nil`), which auto-expire quietly without leaving a sticky red badge.
    public static func attentionCount(from visibleTasks: [TaskSnapshot]) -> Int {
        visibleTasks.reduce(into: 0) { count, task in
            if contributesToAttentionBadge(task) {
                count += 1
            }
        }
    }

    public static func contributesToAttentionBadge(_ task: TaskSnapshot) -> Bool {
        if task.status == .waitingUser || task.stalled {
            return true
        }
        if task.status.isTerminal {
            if task.seenByUser == true {
                return false
            }
            if task.seenByUser == false {
                return true
            }
            // Standalone MCP-only: failed/interrupted alerts attention briefly; done stays quiet without a sticky badge.
            return task.status.isFailureOrInterrupted && task.needsAttention
        }
        return false
    }

    /// Default maximum number of subagent rows shown per task before folding into a toggleable summary row.
    public static let defaultMaxVisibleSubagents = 4

    /// Urgency tier for subagent rows matching `core/src/eta-engine.mjs`:
    /// `waiting_user` (0) > `working` (1) > `waiting_background` (2) > `failed`/`interrupted` (3) > `done` (4).
    public static func subagentUrgencyRank(for subagent: SubagentSnapshot) -> Int {
        switch subagent.status {
        case .waitingUser:
            return 0
        case .working:
            return 1
        case .waitingBackground:
            return 2
        case .failed, .interrupted:
            return 3
        case .done:
            return 4
        }
    }

    /// Build a bounded, urgency-ordered display plan for a task's subagent list.
    /// Keeps the top `maxVisible` highest-urgency subagents visible by default and aggregates the rest into
    /// status buckets so large multi-agent runs never bury active subagents or blow out HUD height.
    public static func subagentDisplayPlan(
        for subagents: [SubagentSnapshot],
        isExpandedAll: Bool = false,
        maxVisible: Int = defaultMaxVisibleSubagents
    ) -> SubagentDisplayPlan {
        let limit = max(1, maxVisible)
        let ordered = subagents
            .enumerated()
            .sorted { lhs, rhs in
                let lhsRank = subagentUrgencyRank(for: lhs.element)
                let rhsRank = subagentUrgencyRank(for: rhs.element)
                if lhsRank != rhsRank {
                    return lhsRank < rhsRank
                }
                return lhs.offset < rhs.offset
            }
            .map(\.element)

        let canToggle = ordered.count > limit
        if isExpandedAll || !canToggle {
            return SubagentDisplayPlan(
                visible: ordered,
                totalCount: ordered.count,
                hiddenCount: 0,
                hiddenWaitingCount: 0,
                hiddenActiveCount: 0,
                hiddenFailedCount: 0,
                hiddenDoneCount: 0,
                canToggle: canToggle,
                isExpandedAll: isExpandedAll && canToggle
            )
        }

        let visible = Array(ordered.prefix(limit))
        let hidden = ordered.dropFirst(limit)
        var waiting = 0
        var active = 0
        var failed = 0
        var done = 0
        for item in hidden {
            switch item.status {
            case .waitingUser:
                waiting += 1
            case .working, .waitingBackground:
                active += 1
            case .failed, .interrupted:
                failed += 1
            case .done:
                done += 1
            }
        }

        return SubagentDisplayPlan(
            visible: visible,
            totalCount: ordered.count,
            hiddenCount: hidden.count,
            hiddenWaitingCount: waiting,
            hiddenActiveCount: active,
            hiddenFailedCount: failed,
            hiddenDoneCount: done,
            canToggle: true,
            isExpandedAll: false
        )
    }
}

/// Folded or expanded subagent presentation slice for a single task row.
public struct SubagentDisplayPlan: Sendable, Equatable {
    public let visible: [SubagentSnapshot]
    public let totalCount: Int
    public let hiddenCount: Int
    public let hiddenWaitingCount: Int
    public let hiddenActiveCount: Int
    public let hiddenFailedCount: Int
    public let hiddenDoneCount: Int
    public let canToggle: Bool
    public let isExpandedAll: Bool

    public init(
        visible: [SubagentSnapshot],
        totalCount: Int,
        hiddenCount: Int,
        hiddenWaitingCount: Int,
        hiddenActiveCount: Int,
        hiddenFailedCount: Int,
        hiddenDoneCount: Int,
        canToggle: Bool,
        isExpandedAll: Bool
    ) {
        self.visible = visible
        self.totalCount = totalCount
        self.hiddenCount = hiddenCount
        self.hiddenWaitingCount = hiddenWaitingCount
        self.hiddenActiveCount = hiddenActiveCount
        self.hiddenFailedCount = hiddenFailedCount
        self.hiddenDoneCount = hiddenDoneCount
        self.canToggle = canToggle
        self.isExpandedAll = isExpandedAll
    }
}

/// Tracks the highest observed percent per active task so `eta.scopeExpanded` can render an honest peak tick.
public struct PeakProgressTracker: Sendable, Equatable {
    private var peaksByTaskId: [String: Int] = [:]

    public init(initialPeaks: [String: Int] = [:]) {
        self.peaksByTaskId = initialPeaks
    }

    public mutating func ingest(tasks: [TaskSnapshot]) {
        let activeIds = Set(tasks.filter { !$0.status.isTerminal }.map(\.id))
        peaksByTaskId = peaksByTaskId.filter { activeIds.contains($0.key) }

        for task in tasks where !task.status.isTerminal {
            guard let pct = task.clampedPercent else { continue }
            if let existing = peaksByTaskId[task.id] {
                if pct > existing {
                    peaksByTaskId[task.id] = pct
                }
            } else {
                peaksByTaskId[task.id] = pct
            }
        }
    }

    /// Returns the prior observed high-water mark (`0..100`) to draw for a `scopeExpanded` task,
    /// or `nil` if no higher prior peak has been observed yet.
    public func peakPercent(for task: TaskSnapshot) -> Int? {
        guard task.eta.scopeExpanded, !task.status.isTerminal else {
            return nil
        }
        let current = task.clampedPercent ?? 0
        guard let observed = peaksByTaskId[task.id], observed > current else {
            return nil
        }
        return min(100, observed)
    }
}
