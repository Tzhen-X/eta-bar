import EtaBarCore
import EtaBarUI
import Foundation
import Testing

@Suite("Urgency Ordering, Host Read-Sync & Peak Tracking")
struct TaskOrderingAndAttentionTests {
    @Test("Compact Pill strictly picks highest-urgency task: waiting_user > stalled > unviewed failed > working > unviewed done")
    func compactUrgencyPrecedence() {
        let now = DemoFixtures.referenceNowDate
        let doneTask = TaskSnapshot(
            id: "done-unread",
            title: "lint-api",
            status: .done,
            percent: 100,
            updatedAt: DemoFixtures.referenceNowISO,
            needsAttention: true,
            seenByUser: false
        )
        let workingTask = TaskSnapshot(
            id: "working-normal",
            title: "auth-refactor",
            status: .working,
            percent: 55,
            eta: EtaEstimate(label: "~3-6m", minMinutes: 3, maxMinutes: 6),
            updatedAt: DemoFixtures.referenceNowISO
        )
        let failedTask = TaskSnapshot(
            id: "failed-unread",
            title: "migrate-schema",
            status: .failed,
            updatedAt: DemoFixtures.referenceNowISO,
            needsAttention: true,
            seenByUser: false
        )
        let stalledTask = TaskSnapshot(
            id: "stalled-e2e",
            title: "run-e2e-suite",
            status: .working,
            percent: 60,
            stalled: true,
            stalledForMs: 240_000,
            updatedAt: DemoFixtures.referenceNowISO,
            needsAttention: true
        )
        let waitingTask = TaskSnapshot(
            id: "waiting-approval",
            title: "fix-sqlite-lock",
            status: .waitingUser,
            stage: "Needs shell approval",
            updatedAt: DemoFixtures.referenceNowISO,
            needsAttention: true
        )

        // All five present -> waiting_user wins
        let all = TaskOrdering.visibleTasks(from: [doneTask, workingTask, failedTask, stalledTask, waitingTask], now: now)
        #expect(TaskOrdering.compactRepresentative(from: all)?.id == "waiting-approval")
        #expect(TaskOrdering.attentionCount(from: all) == 4)

        // Remove waiting_user -> stalled wins
        let noWaiting = TaskOrdering.visibleTasks(from: [doneTask, workingTask, failedTask, stalledTask], now: now)
        #expect(TaskOrdering.compactRepresentative(from: noWaiting)?.id == "stalled-e2e")
        #expect(TaskOrdering.attentionCount(from: noWaiting) == 3)

        // Remove stalled -> unviewed failed wins over working
        let noStalled = TaskOrdering.visibleTasks(from: [doneTask, workingTask, failedTask], now: now)
        #expect(TaskOrdering.compactRepresentative(from: noStalled)?.id == "failed-unread")

        // Remove failed -> working wins over unviewed done
        let workingAndDone = TaskOrdering.visibleTasks(from: [doneTask, workingTask], now: now)
        #expect(TaskOrdering.compactRepresentative(from: workingAndDone)?.id == "working-normal")

        // Only unviewed done -> surfaces unviewed done
        let onlyDone = TaskOrdering.visibleTasks(from: [doneTask], now: now)
        #expect(TaskOrdering.compactRepresentative(from: onlyDone)?.id == "done-unread")
        #expect(TaskOrdering.attentionCount(from: onlyDone) == 1)
    }

    @Test("Single-action host read sync auto-clears red badge and terminal row when seenByUser flips true")
    @MainActor
    func hostReadSyncAutoClearsWithZeroDismiss() {
        let unreadDone = TaskSnapshot(
            id: "t3-thread-1",
            source: .t3,
            title: "lint-api",
            status: .done,
            percent: 100,
            updatedAt: DemoFixtures.referenceNowISO,
            needsAttention: true,
            seenByUser: false,
            threadId: "thread-1"
        )
        let store = HudStore(
            snapshot: EtaSnapshot(generatedAt: DemoFixtures.referenceNowISO, tasks: [unreadDone]),
            userDefaults: nil
        )

        #expect(store.visibleTasks.count == 1)
        #expect(store.attentionCount == 1)
        #expect(store.isIdle == false)

        // Host updates lastVisitedAt >= completedAt -> core emits seenByUser: true.
        let viewedDone = TaskSnapshot(
            id: "t3-thread-1",
            source: .t3,
            title: "lint-api",
            status: .done,
            percent: 100,
            updatedAt: DemoFixtures.referenceNowISO,
            needsAttention: false,
            seenByUser: true,
            threadId: "thread-1"
        )
        store.applySnapshot(EtaSnapshot(generatedAt: DemoFixtures.referenceNowISO, tasks: [viewedDone]))

        #expect(store.visibleTasks.isEmpty)
        #expect(store.attentionCount == 0)
        #expect(store.isIdle == true)
    }

    @Test("Standalone MCP done notice auto-expires after 5s and never leaves a sticky red badge")
    func standaloneMcpDoneNoticeExpiresWithoutStickyBadge() {
        let t0 = DemoFixtures.referenceNowDate
        let mcpDone = TaskSnapshot(
            id: "mcp-standalone",
            source: .mcp,
            title: "format-code",
            status: .done,
            percent: 100,
            updatedAt: SnapshotDateParser.formatISO8601(t0),
            needsAttention: true,
            seenByUser: nil
        )

        // At t0 + 2s: quiet notice visible, red attention badge stays 0
        let visibleAt2s = TaskOrdering.visibleTasks(
            from: [mcpDone],
            now: t0.addingTimeInterval(2),
            standaloneFirstSeenTerminal: ["mcp-standalone": t0]
        )
        #expect(visibleAt2s.count == 1)
        #expect(TaskOrdering.attentionCount(from: visibleAt2s) == 0)

        // At t0 + 6s: auto-expired cleanly
        let visibleAt6s = TaskOrdering.visibleTasks(
            from: [mcpDone],
            now: t0.addingTimeInterval(6),
            standaloneFirstSeenTerminal: ["mcp-standalone": t0]
        )
        #expect(visibleAt6s.isEmpty)
    }

    @Test("PeakProgressTracker retains observed high-water mark when scope expands")
    func peakProgressTracking() {
        var tracker = PeakProgressTracker()
        let beforeExpansion = TaskSnapshot(
            id: "build-cache",
            title: "build-cache",
            status: .working,
            percent: 72,
            eta: EtaEstimate(label: "~1-3m", minMinutes: 1, maxMinutes: 3, scopeExpanded: false)
        )
        tracker.ingest(tasks: [beforeExpansion])
        #expect(tracker.peakPercent(for: beforeExpansion) == nil)

        let afterExpansion = TaskSnapshot(
            id: "build-cache",
            title: "build-cache",
            status: .working,
            percent: 45,
            eta: EtaEstimate(label: "~6-10m", minMinutes: 6, maxMinutes: 10, scopeExpanded: true)
        )
        tracker.ingest(tasks: [afterExpansion])
        #expect(tracker.peakPercent(for: afterExpansion) == 72)

        // Cold-start scopeExpanded without any prior higher observed peak must NOT fabricate a peak tick.
        let coldStartExpanded = TaskSnapshot(
            id: "cold-start-task",
            title: "cold-start-task",
            status: .working,
            percent: 31,
            eta: EtaEstimate(label: "~4-8m", minMinutes: 4, maxMinutes: 8, scopeExpanded: true)
        )
        tracker.ingest(tasks: [coldStartExpanded])
        #expect(tracker.peakPercent(for: coldStartExpanded) == nil)
    }

    @Test("Auto-hide idle HUD surfaces 5s transient drop banner on new waiting_user and settles to compact without mutating persisted default")
    @MainActor
    func autoHideWaitingUserTriggersTransientDropAndSettlesToCompact() async throws {
        let suiteName = "eta-bar-test-\(UUID().uuidString)"
        let defaults = try #require(UserDefaults(suiteName: suiteName))
        defaults.set(HudPresentationMode.expanded.rawValue, forKey: "etaBar.presentationMode")
        defer { defaults.removePersistentDomain(forName: suiteName) }

        let store = HudStore(
            snapshot: .empty(),
            presentationMode: .expanded,
            placementMode: .floating,
            idleBehavior: .autoHide,
            userDefaults: defaults,
            transientAlertDurationSeconds: 0.1
        )
        defer { store.stopTimers() }

        #expect(store.isIdle == true)
        #expect(store.shouldShowFloatingWindow == false)

        let waitingTask = TaskSnapshot(
            id: "wait-1",
            source: .t3,
            title: "fix-sqlite-lock",
            agent: "codex",
            status: .waitingUser,
            stage: "Needs shell approval",
            updatedAt: DemoFixtures.referenceNowISO,
            needsAttention: true,
            threadId: "thread-wait-1"
        )
        store.applySnapshot(EtaSnapshot(generatedAt: DemoFixtures.referenceNowISO, tasks: [waitingTask]))

        // Must enter 5s transient drop-banner mode instead of opening the full expanded card immediately.
        #expect(store.transientAlertTaskId == "wait-1")
        #expect(store.isTransientDropOnly == true)
        #expect(store.shouldShowFloatingWindow == true)
        #expect(store.transientWaitingBannerTask?.id == "wait-1")

        // After the transient alert interval, settles quietly into compact pill without overwriting persisted .expanded.
        try await Task.sleep(for: .milliseconds(250))
        #expect(store.transientAlertTaskId == nil)
        #expect(store.isTransientDropOnly == false)
        #expect(store.presentationMode == .compact)
        #expect(defaults.string(forKey: "etaBar.presentationMode") == HudPresentationMode.expanded.rawValue)
    }

    @Test("Initializing HudStore directly with demo snapshot preserves initialPeaks while cold start omits unrecorded peaks")
    @MainActor
    func directInitPreservesDemoInitialPeaks() throws {
        let showcase = DemoFixtures.primaryShowcase()
        let buildCache = try #require(showcase.tasks.first(where: { $0.id == "task-build-cache" }))

        let demoStore = HudStore(
            snapshot: showcase,
            userDefaults: nil,
            useSnapshotTimestampForExpiry: true,
            initialPeaks: ["task-build-cache": 68]
        )
        #expect(demoStore.peakPercent(for: buildCache) == 68)

        let liveColdStartStore = HudStore(
            snapshot: showcase,
            userDefaults: nil,
            useSnapshotTimestampForExpiry: true
        )
        #expect(liveColdStartStore.peakPercent(for: buildCache) == nil)
    }

    @Test("HudStore persists Dock visibility, clamped stall threshold, notice window, and open target preference")
    @MainActor
    func storeSettingsPersistenceAndHooks() throws {
        let suiteName = "eta-bar-settings-test-\(UUID().uuidString)"
        let defaults = try #require(UserDefaults(suiteName: suiteName))
        defer { defaults.removePersistentDomain(forName: suiteName) }

        var dockChanges: [Bool] = []
        var stallChanges: [Int] = []
        var demoChanges: [Bool] = []
        var langChanges: [ResolvedLanguage] = []

        let store = HudStore(snapshot: .empty(), userDefaults: defaults)
        defer { store.stopTimers() }

        store.onDockVisibilityChanged = { dockChanges.append($0) }
        store.onStallThresholdChanged = { stallChanges.append($0) }
        store.onDemoPreviewChanged = { demoChanges.append($0) }
        store.onLanguageChanged = { langChanges.append($0) }

        #expect(store.showInDock == true)
        #expect(store.stallThresholdMinutes == 3)
        #expect(store.standaloneNoticeSeconds == 5.0)
        #expect(store.openTargetPreference == .auto)
        #expect(store.appLanguage == .system)

        store.showInDock = false
        store.stallThresholdMinutes = 90 // clamps to 60
        store.standaloneNoticeSeconds = 20 // clamps to 15
        store.openTargetPreference = .localWeb
        store.appLanguage = .simplifiedChinese
        store.isDemoPreviewActive = true

        #expect(dockChanges == [false])
        #expect(stallChanges == [60])
        #expect(demoChanges == [true])
        #expect(langChanges == [.simplifiedChinese])
        #expect(store.resolvedLanguage == .simplifiedChinese)
        #expect(store.stallThresholdMinutes == 60)
        #expect(store.standaloneNoticeSeconds == 15.0)

        let reloaded = HudStore(snapshot: .empty(), userDefaults: defaults)
        defer { reloaded.stopTimers() }
        #expect(reloaded.showInDock == false)
        #expect(reloaded.stallThresholdMinutes == 60)
        #expect(reloaded.standaloneNoticeSeconds == 15.0)
        #expect(reloaded.openTargetPreference == .localWeb)
        #expect(reloaded.appLanguage == .simplifiedChinese)
        #expect(reloaded.isDemoPreviewActive == false)
    }

    @Test("Demo Preview overlays live snapshot cleanly without losing expiry timers, known waiting state, or --demo fixture")
    @MainActor
    func demoPreviewOverlayNonDestructive() {
        let t0 = DemoFixtures.referenceNowDate
        let store = HudStore(
            snapshot: .empty(),
            presentationMode: .compact,
            idleBehavior: .autoHide,
            standaloneNoticeSeconds: 5.0,
            userDefaults: nil
        )
        defer { store.stopTimers() }

        let liveWaiting = TaskSnapshot(
            id: "live-wait",
            source: .t3,
            title: "real-waiting-task",
            agent: "codex",
            status: .waitingUser,
            stage: "Approval required",
            updatedAt: SnapshotDateParser.formatISO8601(t0),
            needsAttention: true
        )
        let liveDone = TaskSnapshot(
            id: "live-done",
            source: .mcp,
            title: "real-done-task",
            status: .done,
            percent: 100,
            updatedAt: SnapshotDateParser.formatISO8601(t0),
            needsAttention: true,
            seenByUser: nil
        )

        // Live event arrives while compact -> raises transient waiting banner and standalone terminal notice.
        store.applySnapshot(
            EtaSnapshot(generatedAt: SnapshotDateParser.formatISO8601(t0), tasks: [liveWaiting, liveDone]),
            now: t0
        )
        #expect(store.visibleTasks.map(\.id) == ["live-wait", "live-done"])
        #expect(store.transientWaitingBannerTask?.id == "live-wait")

        // Toggle Demo Preview ON: clears transient alert state, displays DemoFixtures instead, and keeps banner suppressed
        // even if Preview is turned back OFF right away before any timer fires.
        store.isDemoPreviewActive = true
        #expect(store.demoPreviewSnapshot != nil)
        #expect(store.transientAlertTaskId == nil)
        #expect(store.transientWaitingBannerTask == nil)
        #expect(store.visibleTasks.contains(where: { $0.id == "task-build-cache" }))
        let buildCache = store.visibleTasks.first(where: { $0.id == "task-build-cache" })!
        #expect(store.peakPercent(for: buildCache) == 68)

        store.isDemoPreviewActive = false
        #expect(store.demoPreviewSnapshot == nil)
        #expect(store.transientAlertTaskId == nil)
        #expect(store.transientWaitingBannerTask == nil)

        // Toggle Demo Preview ON again, advance past 5s standalone notice expiry while Preview is active.
        store.isDemoPreviewActive = true
        let tLater = t0.addingTimeInterval(7)
        store.applySnapshot(
            EtaSnapshot(generatedAt: SnapshotDateParser.formatISO8601(tLater), tasks: [liveWaiting, liveDone]),
            now: tLater
        )
        // Waiting task didn't re-trigger transient banner because preview is active and waiting ID was already known.
        #expect(store.transientWaitingBannerTask == nil)

        // Toggle Demo Preview OFF: live state restores accurately with expired standalone notice already dropped!
        store.isDemoPreviewActive = false
        #expect(store.demoPreviewSnapshot == nil)
        #expect(store.visibleTasks.map(\.id) == ["live-wait"])
        #expect(store.transientAlertTaskId == nil)

        // Launch --demo mode keeps fixture intact and refuses preview toggle mutation.
        let demoLaunchStore = HudStore(
            snapshot: DemoFixtures.primaryShowcase(),
            userDefaults: nil,
            useSnapshotTimestampForExpiry: true,
            isDemoLaunchMode: true
        )
        defer { demoLaunchStore.stopTimers() }
        demoLaunchStore.isDemoPreviewActive = true
        #expect(demoLaunchStore.isDemoPreviewActive == false)
        #expect(demoLaunchStore.demoPreviewSnapshot == nil)
        #expect(demoLaunchStore.visibleTasks.count == 4)
    }

    @Test("LoginItemManager error descriptions re-render dynamically when language switches")
    @MainActor
    func loginItemErrorLocalizationSwitchesDynamically() {
        let manager = LoginItemManager(bundle: Bundle(url: URL(fileURLWithPath: "/tmp")) ?? .main)
        #expect(manager.isBundledApp == false)
        manager.setEnabled(true)
        #expect(manager.lastError == .requiresBundledApp)
        #expect(manager.statusDescription(in: .english) == "Launch at Login requires running from eta-bar.app.")
        #expect(manager.statusDescription(in: .simplifiedChinese) == "开机自动启动需从打包后的 eta-bar.app 运行。")

        let enableFailed = LoginItemManager.LoginItemError.operationFailed(enabling: true, code: 1)
        #expect(enableFailed.description(in: .english) == "Could not enable Launch at Login (error 1). Check System Settings → Login Items.")
        #expect(enableFailed.description(in: .simplifiedChinese) == "无法开启开机自动启动（错误码 1），请在「系统设置 → 登录项」中检查。")

        let disableFailed = LoginItemManager.LoginItemError.operationFailed(enabling: false, code: 2)
        #expect(disableFailed.description(in: .english) == "Could not disable Launch at Login (error 2). Check System Settings → Login Items.")
        #expect(disableFailed.description(in: .simplifiedChinese) == "无法关闭开机自动启动（错误码 2），请在「系统设置 → 登录项」中检查。")
    }
}
