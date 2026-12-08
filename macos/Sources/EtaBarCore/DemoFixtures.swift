import Foundation

/// Deterministic open-source-safe `schemaVersion: 1` fixtures for `--demo` mode,
/// SwiftUI previews, unit tests, and visual QA captures.
public enum DemoFixtures {
    public static let referenceNowISO = "2026-12-06T10:42:00.000Z"
    public static let referenceNowDate = SnapshotDateParser.parseISO8601(referenceNowISO) ?? Date()

    /// Primary showcase matching `docs/concepts/concept-a-floating-hud.png`:
    /// `waiting_user` + `working` with 2 subagents + `scopeExpanded` + `stalled`.
    public static func primaryShowcase() -> EtaSnapshot {
        EtaSnapshot(
            schemaVersion: 1,
            generatedAt: referenceNowISO,
            tasks: [
                TaskSnapshot(
                    id: "task-waiting-sqlite",
                    source: .t3,
                    title: "fix-sqlite-lock",
                    agent: "codex",
                    status: .waitingUser,
                    percent: 60,
                    percentSource: .mcp,
                    stage: "Needs shell approval",
                    eta: EtaEstimate(label: "waiting", confidence: .indeterminate, scopeExpanded: false),
                    stalled: false,
                    stalledForMs: 0,
                    elapsedMs: 185_000,
                    startedAt: "2026-12-06T10:38:55.000Z",
                    updatedAt: "2026-12-06T10:41:50.000Z",
                    needsAttention: true,
                    seenByUser: nil,
                    subagents: [],
                    planSteps: [],
                    cwd: nil,
                    threadId: "thread-sqlite-lock"
                ),
                TaskSnapshot(
                    id: "task-auth-refactor",
                    source: .merged,
                    title: "auth-refactor",
                    agent: "antigravity",
                    status: .working,
                    percent: 55,
                    percentSource: .mcp,
                    stage: "Running unit tests",
                    eta: EtaEstimate(
                        label: "~3-6m",
                        minMinutes: 3,
                        maxMinutes: 6,
                        confidence: .medium,
                        scopeExpanded: false
                    ),
                    stalled: false,
                    stalledForMs: 0,
                    elapsedMs: 240_000,
                    startedAt: "2026-12-06T10:38:00.000Z",
                    updatedAt: "2026-12-06T10:41:56.000Z",
                    needsAttention: false,
                    seenByUser: nil,
                    subagents: [
                        SubagentSnapshot(
                            id: "sub-test-runner",
                            title: "test-runner",
                            agent: "subagent",
                            status: .working,
                            percent: 70,
                            etaLabel: "~1-3m",
                            startedAt: "2026-12-06T10:39:10.000Z",
                            updatedAt: "2026-12-06T10:41:54.000Z"
                        ),
                        SubagentSnapshot(
                            id: "sub-type-check",
                            title: "type-check",
                            agent: "subagent",
                            status: .working,
                            percent: 40,
                            etaLabel: "~3-6m",
                            startedAt: "2026-12-06T10:39:40.000Z",
                            updatedAt: "2026-12-06T10:41:52.000Z"
                        ),
                    ],
                    planSteps: [],
                    cwd: nil,
                    threadId: "thread-auth-refactor"
                ),
                TaskSnapshot(
                    id: "task-build-cache",
                    source: .mcp,
                    title: "build-cache",
                    agent: "antigravity",
                    status: .working,
                    percent: 45,
                    percentSource: .mcp,
                    stage: "Rebuilding lockfile graph",
                    eta: EtaEstimate(
                        label: "~6-10m",
                        minMinutes: 6,
                        maxMinutes: 10,
                        confidence: .medium,
                        scopeExpanded: true
                    ),
                    stalled: false,
                    stalledForMs: 0,
                    elapsedMs: 310_000,
                    startedAt: "2026-12-06T10:36:50.000Z",
                    updatedAt: "2026-12-06T10:41:48.000Z",
                    needsAttention: false,
                    seenByUser: nil,
                    subagents: [],
                    planSteps: [],
                    cwd: nil,
                    threadId: "thread-build-cache"
                ),
                TaskSnapshot(
                    id: "task-run-e2e",
                    source: .mcp,
                    title: "run-e2e-suite",
                    agent: "codex",
                    status: .working,
                    percent: 62,
                    percentSource: .mcp,
                    stage: "Waiting for browser worker",
                    eta: EtaEstimate(
                        label: "stalled",
                        minMinutes: nil,
                        maxMinutes: nil,
                        confidence: .stalled,
                        scopeExpanded: false
                    ),
                    stalled: true,
                    stalledForMs: 245_000,
                    elapsedMs: 490_000,
                    startedAt: "2026-12-06T10:33:50.000Z",
                    updatedAt: "2026-12-06T10:37:55.000Z",
                    needsAttention: true,
                    seenByUser: nil,
                    subagents: [],
                    planSteps: [],
                    cwd: nil,
                    threadId: "thread-e2e-suite"
                ),
            ]
        )
    }

    /// Working-only showcase (ideal for checking calm compact pill without red alert badge).
    public static func workingOnly() -> EtaSnapshot {
        let base = primaryShowcase()
        let workingTasks = base.tasks.filter { $0.status == .working && !$0.stalled }
        return EtaSnapshot(
            schemaVersion: 1,
            generatedAt: base.generatedAt,
            tasks: workingTasks + [
                TaskSnapshot(
                    id: "task-docs-sync",
                    source: .mcp,
                    title: "docs-sync",
                    agent: "antigravity",
                    status: .waitingBackground,
                    percent: 80,
                    percentSource: .mcp,
                    stage: "Waiting on subagents",
                    eta: EtaEstimate(label: "waiting", confidence: .indeterminate, scopeExpanded: false),
                    stalled: false,
                    stalledForMs: 0,
                    elapsedMs: 95_000,
                    startedAt: "2026-12-06T10:40:25.000Z",
                    updatedAt: "2026-12-06T10:41:55.000Z",
                    needsAttention: false,
                    seenByUser: nil
                ),
            ]
        )
    }

    /// Terminal notices showcase: unviewed host-synced `done` + unviewed `failed` + active task.
    public static func terminalNotices() -> EtaSnapshot {
        EtaSnapshot(
            schemaVersion: 1,
            generatedAt: referenceNowISO,
            tasks: [
                TaskSnapshot(
                    id: "task-migrate-failed",
                    source: .t3,
                    title: "migrate-schema",
                    agent: "codex",
                    status: .failed,
                    percent: 78,
                    percentSource: .mcp,
                    stage: "Migration checksum mismatch",
                    eta: EtaEstimate(label: "done", confidence: .indeterminate),
                    stalled: false,
                    stalledForMs: 0,
                    elapsedMs: 140_000,
                    startedAt: "2026-12-06T10:39:32.000Z",
                    updatedAt: "2026-12-06T10:41:52.000Z",
                    needsAttention: true,
                    seenByUser: false,
                    threadId: "thread-migrate-schema"
                ),
                TaskSnapshot(
                    id: "task-auth-active",
                    source: .merged,
                    title: "auth-refactor",
                    agent: "antigravity",
                    status: .working,
                    percent: 55,
                    percentSource: .mcp,
                    stage: "Running unit tests",
                    eta: EtaEstimate(label: "~3-6m", minMinutes: 3, maxMinutes: 6, confidence: .medium),
                    stalled: false,
                    stalledForMs: 0,
                    elapsedMs: 210_000,
                    startedAt: "2026-12-06T10:38:30.000Z",
                    updatedAt: "2026-12-06T10:41:57.000Z",
                    needsAttention: false,
                    seenByUser: nil,
                    threadId: "thread-auth-refactor"
                ),
                TaskSnapshot(
                    id: "task-lint-done",
                    source: .t3,
                    title: "lint-api",
                    agent: "antigravity",
                    status: .done,
                    percent: 100,
                    percentSource: .mcp,
                    stage: "Completed",
                    eta: EtaEstimate(label: "done", confidence: .indeterminate),
                    stalled: false,
                    stalledForMs: 0,
                    elapsedMs: 68_000,
                    startedAt: "2026-12-06T10:40:40.000Z",
                    updatedAt: "2026-12-06T10:41:48.000Z",
                    needsAttention: true,
                    seenByUser: false,
                    threadId: "thread-lint-api"
                ),
                TaskSnapshot(
                    id: "task-docs-done",
                    source: .mcp,
                    title: "build-docs",
                    agent: "codex",
                    status: .done,
                    percent: 100,
                    percentSource: .mcp,
                    stage: "Completed",
                    eta: EtaEstimate(label: "done", confidence: .indeterminate),
                    stalled: false,
                    stalledForMs: 0,
                    elapsedMs: 42_000,
                    startedAt: "2026-12-06T10:40:53.000Z",
                    updatedAt: "2026-12-06T10:41:35.000Z",
                    needsAttention: true,
                    seenByUser: false,
                    threadId: "thread-build-docs"
                ),
            ]
        )
    }

    public static func snapshot(for scenario: DemoScenario) -> EtaSnapshot {
        switch scenario {
        case .default, .compactAlert, .notch:
            return primaryShowcase()
        case .doneNotice:
            return terminalNotices()
        case .failedNotice:
            let notices = terminalNotices()
            return EtaSnapshot(
                schemaVersion: 1,
                generatedAt: notices.generatedAt,
                tasks: notices.tasks.filter { $0.status != .done }
            )
        case .idle:
            return EtaSnapshot(schemaVersion: 1, generatedAt: referenceNowISO, tasks: [])
        }
    }

    /// Re-timestamps `primaryShowcase()` relative to `now` so interactive Settings Demo Preview
    /// displays crisp `Stalled 4m` durations regardless of current wall clock time.
    public static func livePreview(now: Date = Date()) -> EtaSnapshot {
        let base = primaryShowcase()
        let delta = now.timeIntervalSince(referenceNowDate)
        let shiftedTasks = base.tasks.map { task -> TaskSnapshot in
            let newStarted = shiftISO(task.startedAt, by: delta) ?? task.startedAt
            let newUpdated = shiftISO(task.updatedAt, by: delta) ?? task.updatedAt
            let newSubagents = task.subagents.map { sub in
                SubagentSnapshot(
                    id: sub.id,
                    title: sub.title,
                    agent: sub.agent,
                    status: sub.status,
                    percent: sub.percent,
                    etaLabel: sub.etaLabel,
                    startedAt: shiftISO(sub.startedAt, by: delta),
                    updatedAt: shiftISO(sub.updatedAt, by: delta)
                )
            }
            return TaskSnapshot(
                id: task.id,
                source: task.source,
                title: task.title,
                agent: task.agent,
                status: task.status,
                percent: task.percent,
                percentSource: task.percentSource,
                stage: task.stage,
                eta: task.eta,
                stalled: task.stalled,
                stalledForMs: task.stalledForMs,
                elapsedMs: task.elapsedMs,
                startedAt: newStarted,
                updatedAt: newUpdated,
                needsAttention: task.needsAttention,
                seenByUser: task.seenByUser,
                subagents: newSubagents,
                planSteps: task.planSteps,
                cwd: task.cwd,
                threadId: task.threadId
            )
        }
        return EtaSnapshot(
            schemaVersion: base.schemaVersion,
            generatedAt: formatISO8601(now),
            tasks: shiftedTasks
        )
    }

    private static func shiftISO(_ raw: String?, by delta: TimeInterval) -> String? {
        guard let raw, let parsed = SnapshotDateParser.parseISO8601(raw) else { return raw }
        return formatISO8601(parsed.addingTimeInterval(delta))
    }

    private static func formatISO8601(_ date: Date) -> String {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return formatter.string(from: date)
    }
}
