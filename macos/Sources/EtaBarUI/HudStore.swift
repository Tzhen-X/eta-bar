import EtaBarCore
import Foundation
import Observation

/// Central observable state for the macOS HUD, binding `schemaVersion: 1` snapshots
/// to Floating HUD, Compact Pill, and optional Top Notch / Screen-Edge Dock views.
@MainActor
@Observable
public final class HudStore {
    public private(set) var snapshot: EtaSnapshot
    public private(set) var referenceNow: Date
    public private(set) var peakTracker: PeakProgressTracker

    public var presentationMode: HudPresentationMode {
        didSet {
            if !suppressPresentationPersistence {
                persistPreference(presentationMode.rawValue, forKey: Keys.presentationMode)
            }
        }
    }
    public var placementMode: PlacementMode {
        didSet { persistPreference(placementMode.rawValue, forKey: Keys.placementMode) }
    }
    public var idleBehavior: IdleBehavior {
        didSet { persistPreference(idleBehavior.rawValue, forKey: Keys.idleBehavior) }
    }
    public var isPinnedOnTop: Bool {
        didSet { persistPreference(isPinnedOnTop, forKey: Keys.pinnedOnTop) }
    }
    public var joinAllSpaces: Bool {
        didSet { persistPreference(joinAllSpaces, forKey: Keys.joinAllSpaces) }
    }
    public var showInDock: Bool {
        didSet {
            persistPreference(showInDock, forKey: Keys.showInDock)
            onDockVisibilityChanged?(showInDock)
        }
    }
    public var stallThresholdMinutes: Int {
        didSet {
            let clamped = min(60, max(1, stallThresholdMinutes))
            if clamped != stallThresholdMinutes {
                stallThresholdMinutes = clamped
                return
            }
            persistPreference(clamped, forKey: Keys.stallThresholdMinutes)
            if oldValue != clamped {
                onStallThresholdChanged?(clamped)
            }
        }
    }
    public var standaloneNoticeSeconds: Double {
        didSet {
            let clamped = min(15.0, max(2.0, standaloneNoticeSeconds))
            if abs(clamped - standaloneNoticeSeconds) > 0.001 {
                standaloneNoticeSeconds = clamped
                return
            }
            persistPreference(clamped, forKey: Keys.standaloneNoticeSeconds)
            if abs(oldValue - clamped) > 0.001 {
                scheduleStandaloneNoticeExpiryIfNeeded()
            }
        }
    }
    public var openTargetPreference: OpenTargetPreference {
        didSet { persistPreference(openTargetPreference.rawValue, forKey: Keys.openTargetPreference) }
    }
    public var appLanguage: AppLanguage {
        didSet {
            persistPreference(appLanguage.rawValue, forKey: Keys.appLanguage)
            if oldValue != appLanguage {
                onLanguageChanged?(resolvedLanguage)
            }
        }
    }

    public var resolvedLanguage: ResolvedLanguage {
        appLanguage.resolve()
    }

    /// Non-destructive sample overlay when user clicks "Demo Preview" in Settings.
    /// Keeps live `snapshot`, `peakTracker`, `standaloneFirstSeenTerminal`, and `knownWaitingTaskIds` intact.
    public private(set) var demoPreviewSnapshot: EtaSnapshot?

    public var isDemoPreviewActive: Bool = false {
        didSet {
            guard !isDemoLaunchMode else {
                if isDemoPreviewActive {
                    isDemoPreviewActive = false
                }
                return
            }
            guard oldValue != isDemoPreviewActive else { return }
            if isDemoPreviewActive {
                clearTransientAlert()
                demoPreviewSnapshot = DemoFixtures.livePreview(now: Date())
                isManuallyHidden = false
            } else {
                demoPreviewSnapshot = nil
            }
            onDemoPreviewChanged?(isDemoPreviewActive)
        }
    }

    public var displayedSnapshot: EtaSnapshot {
        demoPreviewSnapshot ?? snapshot
    }

    /// True while the Notch popover tray is expanded in Top Notch mode.
    public var isNotchPopoverExpanded: Bool = false
    /// Manual hide override from the menu bar icon (`Show / Hide`).
    public var isManuallyHidden: Bool = false
    /// True while the pointer hovers over the HUD (pauses 5s transient banner auto-collapse).
    public var isHovered: Bool = false {
        didSet {
            if !isHovered, transientAlertTaskId != nil {
                scheduleTransientAlertClear()
            }
        }
    }

    /// Active 5.0s non-modal drop-in banner task when collapsed/hidden and a `waiting_user` arrives.
    public private(set) var transientAlertTaskId: String?
    /// True when the transient 5.0s drop banner woke the HUD from idle `autoHide` (settles to compact after 5s).
    public private(set) var isTransientDropOnly: Bool = false

    /// Tracks collapsed subagent sections in Notch popover mode (default expanded).
    public var collapsedSubagentTaskIds: Set<String> = []
    /// Tracks tasks whose folded subagent list (> 4 rows) has been explicitly expanded to show all subagents.
    public var expandedAllSubagentTaskIds: Set<String> = []

    /// Disables standalone 5.0s time cutoff when rendering deterministic static previews/fixtures.
    public let useSnapshotTimestampForExpiry: Bool
    public let isDemoLaunchMode: Bool
    public let transientAlertDurationSeconds: TimeInterval

    private var standaloneFirstSeenTerminal: [String: Date] = [:]
    private var knownWaitingTaskIds: Set<String> = []
    private var transientAlertClearTask: Task<Void, Never>?
    private var standaloneExpiryTask: Task<Void, Never>?
    private var liveClockTask: Task<Void, Never>?
    private var suppressPresentationPersistence = false
    private var settledToCompactFromIdleDrop = false
    private let defaults: UserDefaults?

    /// Hook invoked when the user clicks `Open` on a task (overridable in tests).
    public var onOpenTask: (TaskSnapshot) -> Void = { _ in }

    /// Hook invoked when the user opens Settings from menu bar, Dock, or context menu.
    public var onOpenSettingsRequested: (() -> Void)?

    /// Hook invoked when the user requests resetting the floating window position.
    public var onResetPositionRequested: (() -> Void)?

    /// Hook invoked when `showInDock` changes dynamically.
    public var onDockVisibilityChanged: ((Bool) -> Void)?

    /// Hook invoked when `stallThresholdMinutes` changes so watch/snapshot feeds restart cleanly.
    public var onStallThresholdChanged: ((Int) -> Void)?

    /// Hook invoked when Settings Demo Preview toggles on or off.
    public var onDemoPreviewChanged: ((Bool) -> Void)?

    /// Hook invoked when the user switches the interface language.
    public var onLanguageChanged: ((ResolvedLanguage) -> Void)?

    /// Hook invoked when the user chooses `Quit` from the right-click or menu bar menu.
    public var onQuitRequested: () -> Void = {}

    private enum Keys {
        static let presentationMode = "etaBar.presentationMode"
        static let placementMode = "etaBar.placementMode"
        static let idleBehavior = "etaBar.idleBehavior"
        static let pinnedOnTop = "etaBar.pinnedOnTop"
        static let joinAllSpaces = "etaBar.joinAllSpaces"
        static let showInDock = "etaBar.showInDock"
        static let stallThresholdMinutes = "etaBar.stallThresholdMinutes"
        static let standaloneNoticeSeconds = "etaBar.standaloneNoticeSeconds"
        static let openTargetPreference = "etaBar.openTargetPreference"
        static let appLanguage = "etaBar.appLanguage"
    }

    public init(
        snapshot: EtaSnapshot = .empty(),
        presentationMode: HudPresentationMode? = nil,
        placementMode: PlacementMode? = nil,
        idleBehavior: IdleBehavior? = nil,
        isPinnedOnTop: Bool? = nil,
        joinAllSpaces: Bool? = nil,
        showInDock: Bool? = nil,
        stallThresholdMinutes: Int? = nil,
        standaloneNoticeSeconds: Double? = nil,
        openTargetPreference: OpenTargetPreference? = nil,
        appLanguage: AppLanguage? = nil,
        userDefaults: UserDefaults? = .standard,
        useSnapshotTimestampForExpiry: Bool = false,
        isDemoLaunchMode: Bool = false,
        transientAlertDurationSeconds: TimeInterval = 5.0,
        initialPeaks: [String: Int] = [:]
    ) {
        self.defaults = userDefaults
        self.useSnapshotTimestampForExpiry = useSnapshotTimestampForExpiry
        self.isDemoLaunchMode = isDemoLaunchMode
        self.transientAlertDurationSeconds = max(0.05, transientAlertDurationSeconds)
        self.snapshot = snapshot
        self.referenceNow = (useSnapshotTimestampForExpiry ? snapshot.generatedDate : nil) ?? Date()
        self.peakTracker = PeakProgressTracker(initialPeaks: initialPeaks)

        self.presentationMode = presentationMode
            ?? userDefaults?.string(forKey: Keys.presentationMode).flatMap(HudPresentationMode.init(rawValue:))
            ?? .expanded
        self.placementMode = placementMode
            ?? userDefaults?.string(forKey: Keys.placementMode).flatMap(PlacementMode.init(rawValue:))
            ?? .floating
        self.idleBehavior = idleBehavior
            ?? userDefaults?.string(forKey: Keys.idleBehavior).flatMap(IdleBehavior.init(rawValue:))
            ?? .autoHide
        self.isPinnedOnTop = isPinnedOnTop
            ?? (userDefaults?.object(forKey: Keys.pinnedOnTop) as? Bool)
            ?? true
        self.joinAllSpaces = joinAllSpaces
            ?? (userDefaults?.object(forKey: Keys.joinAllSpaces) as? Bool)
            ?? true
        self.showInDock = showInDock
            ?? (userDefaults?.object(forKey: Keys.showInDock) as? Bool)
            ?? true

        let storedStall = stallThresholdMinutes
            ?? (userDefaults?.object(forKey: Keys.stallThresholdMinutes) as? Int)
            ?? 3
        self.stallThresholdMinutes = min(60, max(1, storedStall))

        let storedNotice = standaloneNoticeSeconds
            ?? (userDefaults?.object(forKey: Keys.standaloneNoticeSeconds) as? Double)
            ?? TaskOrdering.defaultStandaloneNoticeSeconds
        self.standaloneNoticeSeconds = min(15.0, max(2.0, storedNotice))

        self.openTargetPreference = openTargetPreference
            ?? userDefaults?.string(forKey: Keys.openTargetPreference).flatMap(OpenTargetPreference.init(rawValue:))
            ?? .auto
        self.appLanguage = appLanguage
            ?? userDefaults?.string(forKey: Keys.appLanguage).flatMap(AppLanguage.init(rawValue:))
            ?? .system

        self.peakTracker.ingest(tasks: snapshot.tasks)
        self.knownWaitingTaskIds = Set(snapshot.tasks.filter { $0.status == .waitingUser }.map(\.id))

        self.onOpenTask = { [weak self] task in
            let pref = self?.openTargetPreference ?? .auto
            _ = TaskFocusAction.open(task: task, preference: pref)
        }
    }

    // MARK: - Derived Snapshot Projections

    public var visibleTasks: [TaskSnapshot] {
        if let demoPreviewSnapshot {
            return TaskOrdering.visibleTasks(
                from: demoPreviewSnapshot.tasks,
                now: demoPreviewSnapshot.generatedDate ?? referenceNow,
                standaloneFirstSeenTerminal: [:],
                standaloneNoticeWindow: nil
            )
        }
        return TaskOrdering.visibleTasks(
            from: snapshot.tasks,
            now: referenceNow,
            standaloneFirstSeenTerminal: standaloneFirstSeenTerminal,
            standaloneNoticeWindow: useSnapshotTimestampForExpiry ? nil : standaloneNoticeSeconds
        )
    }

    public var waitingUserTasks: [TaskSnapshot] {
        visibleTasks.filter { $0.status == .waitingUser }
    }

    public var nonWaitingTasks: [TaskSnapshot] {
        visibleTasks.filter { $0.status != .waitingUser }
    }

    public var compactRepresentative: TaskSnapshot? {
        TaskOrdering.compactRepresentative(from: visibleTasks)
    }

    public var attentionCount: Int {
        TaskOrdering.attentionCount(from: visibleTasks)
    }

    public var additionalTaskCount: Int {
        max(0, visibleTasks.count - 1)
    }

    public var isIdle: Bool {
        visibleTasks.isEmpty
    }

    /// Active 5.0s non-modal alert banner task when collapsed/hidden.
    public var transientWaitingBannerTask: TaskSnapshot? {
        guard demoPreviewSnapshot == nil, let id = transientAlertTaskId else { return nil }
        return waitingUserTasks.first(where: { $0.id == id })
    }

    /// True when the floating window should currently be ordered front on screen.
    public var shouldShowFloatingWindow: Bool {
        guard !isManuallyHidden else { return false }
        if !isIdle { return true }
        if transientWaitingBannerTask != nil { return true }
        return idleBehavior == .restingPill
    }

    public func peakPercent(for task: TaskSnapshot) -> Int? {
        if demoPreviewSnapshot != nil {
            return task.id == "task-build-cache" ? 68 : nil
        }
        return peakTracker.peakPercent(for: task)
    }

    public func isSubagentSectionExpanded(for taskId: String) -> Bool {
        !collapsedSubagentTaskIds.contains(taskId)
    }

    public func toggleSubagentSection(for taskId: String) {
        if collapsedSubagentTaskIds.contains(taskId) {
            collapsedSubagentTaskIds.remove(taskId)
        } else {
            collapsedSubagentTaskIds.insert(taskId)
        }
    }

    public func isShowingAllSubagents(for taskId: String) -> Bool {
        expandedAllSubagentTaskIds.contains(taskId)
    }

    public func toggleShowAllSubagents(for taskId: String) {
        if expandedAllSubagentTaskIds.contains(taskId) {
            expandedAllSubagentTaskIds.remove(taskId)
        } else {
            expandedAllSubagentTaskIds.insert(taskId)
        }
    }

    // MARK: - Actions

    public func stopTimers() {
        transientAlertClearTask?.cancel()
        transientAlertClearTask = nil
        standaloneExpiryTask?.cancel()
        standaloneExpiryTask = nil
        liveClockTask?.cancel()
        liveClockTask = nil
    }

    public func applySnapshot(_ newSnapshot: EtaSnapshot, now: Date? = nil) {
        let effectiveNow = now ?? (useSnapshotTimestampForExpiry ? newSnapshot.generatedDate : nil) ?? Date()
        let wasHiddenWhileIdle = !isManuallyHidden && isIdle && idleBehavior == .autoHide

        self.referenceNow = effectiveNow
        self.snapshot = newSnapshot
        self.peakTracker.ingest(tasks: newSnapshot.tasks)

        let presentTaskIds = Set(newSnapshot.tasks.map(\.id))
        if !expandedAllSubagentTaskIds.isEmpty {
            expandedAllSubagentTaskIds = expandedAllSubagentTaskIds.intersection(presentTaskIds)
        }
        if !collapsedSubagentTaskIds.isEmpty {
            collapsedSubagentTaskIds = collapsedSubagentTaskIds.intersection(presentTaskIds)
        }

        // Record first-seen timestamps for standalone MCP-only terminal tasks (`seenByUser == nil`)
        // so they auto-expire cleanly after 5.0s without leaving sticky badges.
        let currentStandaloneTerminalIds = Set(
            newSnapshot.tasks
                .filter { $0.status.isTerminal && $0.seenByUser == nil && $0.needsAttention }
                .map(\.id)
        )
        standaloneFirstSeenTerminal = standaloneFirstSeenTerminal.filter { currentStandaloneTerminalIds.contains($0.key) }
        for id in currentStandaloneTerminalIds where standaloneFirstSeenTerminal[id] == nil {
            standaloneFirstSeenTerminal[id] = effectiveNow
        }

        // Detect newly arriving `waiting_user` sessions while collapsed or idle-hidden.
        let newWaitingTasks = newSnapshot.tasks.filter { $0.status == .waitingUser }
        let newWaitingIds = Set(newWaitingTasks.map(\.id))
        let newlyArrived = newWaitingTasks.first { !knownWaitingTaskIds.contains($0.id) }
        knownWaitingTaskIds = newWaitingIds

        if let transientId = transientAlertTaskId, !newWaitingIds.contains(transientId) {
            clearTransientAlert()
        }

        if let newlyArrived,
           demoPreviewSnapshot == nil,
           placementMode == .floating,
           (presentationMode == .compact || wasHiddenWhileIdle) {
            transientAlertTaskId = newlyArrived.id
            isTransientDropOnly = wasHiddenWhileIdle
            settledToCompactFromIdleDrop = false
            scheduleTransientAlertClear()
        }

        if isIdle && settledToCompactFromIdleDrop {
            restorePreferredPresentationAfterIdleDrop()
        }

        scheduleStandaloneNoticeExpiryIfNeeded()
        scheduleLiveClockTickIfNeeded()
    }

    public func togglePresentationMode() {
        clearTransientAlert()
        settledToCompactFromIdleDrop = false
        presentationMode = (presentationMode == .expanded) ? .compact : .expanded
    }

    public func expandFromCompact() {
        clearTransientAlert()
        settledToCompactFromIdleDrop = false
        presentationMode = .expanded
    }

    public func collapseToCompact() {
        clearTransientAlert()
        settledToCompactFromIdleDrop = false
        presentationMode = .compact
    }

    public func toggleManualVisibility() {
        isManuallyHidden.toggle()
        if !isManuallyHidden && isIdle && idleBehavior == .autoHide {
            // If user explicitly summons while idle, show the quiet resting pill until hidden or new task arrives.
            idleBehavior = .restingPill
        }
    }

    public func openTask(_ task: TaskSnapshot) {
        onOpenTask(task)
    }

    public func openSettings() {
        onOpenSettingsRequested?()
    }

    public func resetWindowPosition() {
        onResetPositionRequested?()
    }

    public func requestQuit() {
        onQuitRequested()
    }

    public func clearTransientAlert() {
        transientAlertClearTask?.cancel()
        transientAlertClearTask = nil
        transientAlertTaskId = nil
        isTransientDropOnly = false
    }

    private func scheduleTransientAlertClear() {
        transientAlertClearTask?.cancel()
        guard transientAlertTaskId != nil else { return }
        let delayMs = Int64(ceil(transientAlertDurationSeconds * 1000))
        transientAlertClearTask = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(delayMs))
            guard !Task.isCancelled, let self else { return }
            if !self.isHovered {
                let settleToCompact = self.isTransientDropOnly
                self.transientAlertTaskId = nil
                self.isTransientDropOnly = false
                if settleToCompact && !self.isIdle {
                    self.settledToCompactFromIdleDrop = true
                    self.suppressPresentationPersistence = true
                    self.presentationMode = .compact
                    self.suppressPresentationPersistence = false
                }
            }
        }
    }

    private func restorePreferredPresentationAfterIdleDrop() {
        settledToCompactFromIdleDrop = false
        let preferred = defaults?.string(forKey: Keys.presentationMode).flatMap(HudPresentationMode.init(rawValue:)) ?? .expanded
        suppressPresentationPersistence = true
        presentationMode = preferred
        suppressPresentationPersistence = false
    }

    private func scheduleStandaloneNoticeExpiryIfNeeded() {
        standaloneExpiryTask?.cancel()
        standaloneExpiryTask = nil
        guard !useSnapshotTimestampForExpiry else { return }

        let now = Date()
        let window = standaloneNoticeSeconds
        let unexpired = standaloneFirstSeenTerminal.values.filter { firstSeen in
            now.timeIntervalSince(firstSeen) <= window
        }
        guard let earliestFirstSeen = unexpired.min() else { return }

        let fireDate = earliestFirstSeen.addingTimeInterval(window + 0.1)
        let delaySeconds = max(0.1, fireDate.timeIntervalSince(now))

        standaloneExpiryTask = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(Int64(ceil(delaySeconds * 1000))))
            guard !Task.isCancelled, let self else { return }
            self.referenceNow = Date()
            if self.isIdle && self.settledToCompactFromIdleDrop {
                self.restorePreferredPresentationAfterIdleDrop()
            }
            self.scheduleStandaloneNoticeExpiryIfNeeded()
            self.scheduleLiveClockTickIfNeeded()
        }
    }

    private func scheduleLiveClockTickIfNeeded() {
        liveClockTask?.cancel()
        liveClockTask = nil
        guard !useSnapshotTimestampForExpiry else { return }
        guard visibleTasks.contains(where: { $0.stalled || $0.status.isTerminal }) else {
            return
        }
        liveClockTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(15))
            guard !Task.isCancelled, let self else { return }
            self.referenceNow = Date()
            self.scheduleLiveClockTickIfNeeded()
        }
    }

    private func persistPreference(_ value: Any, forKey key: String) {
        defaults?.set(value, forKey: key)
    }
}
