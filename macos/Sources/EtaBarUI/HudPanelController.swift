import AppKit
import CoreGraphics
import EtaBarCore
import Observation
import QuartzCore
import SwiftUI

/// Borderless, strictly non-activating `NSPanel` that never steals keyboard focus from the user's editor or terminal.
public final class NonActivatingHudPanel: NSPanel {
    public override var canBecomeKey: Bool { false }
    public override var canBecomeMain: Bool { false }

    var onCancelSnapAnimation: (() -> Bool)?
    var onUserDragDidBegin: (() -> Void)?
    var onUserDragDidEnd: (() -> Void)?
    var onFlushDeferredSync: (() -> Void)?

    public init(contentRect: NSRect) {
        super.init(
            contentRect: contentRect,
            styleMask: [.borderless, .nonactivatingPanel],
            backing: .buffered,
            defer: false
        )
        isFloatingPanel = true
        level = .floating
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        isMovableByWindowBackground = false
        backgroundColor = .clear
        isOpaque = false
        hasShadow = false
        hidesOnDeactivate = false
        animationBehavior = .none
    }

    public override func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect {
        // Keep transparent shadow headroom unconstrained by menu bar / screen edges;
        // PlacementMath enforces the 12pt margin against the visible card bounds.
        frameRect
    }

    @discardableResult
    func cancelSnapAnimationIfNeeded() -> Bool {
        onCancelSnapAnimation?() ?? false
    }

    func beginUserDrag() {
        onUserDragDidBegin?()
    }

    func endUserDrag() {
        onUserDragDidEnd?()
    }

    func flushDeferredSyncIfNeeded() {
        onFlushDeferredSync?()
    }
}

/// Manages the floating `NSPanel` lifecycle, per-display UUID position persistence,
/// magnetic snapping, smart Compact↔Expanded anchoring, display-disconnect clamping,
/// and Top Notch / Screen-Edge Dock placement.
@MainActor
public final class HudPanelController: NSObject, NSWindowDelegate {
    private let store: HudStore
    private let defaults: UserDefaults
    private var panel: NonActivatingHudPanel?
    private var hostingView: FirstMouseHostingView<AnyView>?
    private var observationTask: Task<Void, Never>?
    private var screenObserver: NSObjectProtocol?
    private var isProgrammaticFrameChange = false
    private var isUserDragging = false
    private var isSnapAnimating = false
    private var snapAnimationGeneration: UInt64 = 0
    private var needsSyncAfterDrag = false
    private var lastAppliedPlacement: PlacementMode?

    private static let anchorDefaultsKey = "etaBar.displayAnchors.v1"
    private static let lastFloatingDisplayDefaultsKey = "etaBar.lastFloatingDisplayUUID.v1"

    public init(store: HudStore, userDefaults: UserDefaults = .standard) {
        self.store = store
        self.defaults = userDefaults
        super.init()
        setupPanel()
        observeScreenChanges()
        observeStoreChanges()
        syncPanelWithStore(animated: false)
    }

    public func tearDown() {
        observationTask?.cancel()
        observationTask = nil
        if let screenObserver {
            NotificationCenter.default.removeObserver(screenObserver)
            self.screenObserver = nil
        }
        panel?.orderOut(nil)
        panel = nil
    }

    public func resetFloatingPosition() {
        cancelSnapAnimationIfNeeded()
        isUserDragging = false
        needsSyncAfterDrag = false

        let targetScreen = panel?.screen ?? NSScreen.main ?? NSScreen.screens.first
        if let targetScreen, let uuid = displayUUID(for: targetScreen) {
            var anchors = loadAnchors()
            anchors.removeValue(forKey: uuid)
            if let encoded = try? JSONEncoder().encode(anchors) {
                defaults.set(encoded, forKey: Self.anchorDefaultsKey)
            }
            saveLastFloatingDisplayUUID(uuid)
        }

        store.placementMode = .floating
        store.isManuallyHidden = false

        guard let panel else { return }
        let visibleFrame = targetScreen?.visibleFrame ?? CGRect(x: 0, y: 0, width: 1440, height: 900)
        let origin = PlacementMath.defaultParkedOrigin(
            windowSize: panel.frame.size,
            in: visibleFrame,
            contentInsets: DesignTokens.floatingWindowContentInsets
        )
        isProgrammaticFrameChange = true
        panel.setFrameOrigin(origin)
        isProgrammaticFrameChange = false
        syncPanelWithStore(animated: false)
    }

    private func setupPanel() {
        let initialRect = NSRect(x: 0, y: 0, width: 356, height: 240)
        let panel = NonActivatingHudPanel(contentRect: initialRect)
        panel.delegate = self
        panel.onCancelSnapAnimation = { [weak self] in
            self?.cancelSnapAnimationIfNeeded() ?? false
        }
        panel.onUserDragDidBegin = { [weak self] in
            self?.handleUserDragDidBegin()
        }
        panel.onUserDragDidEnd = { [weak self] in
            self?.handleUserDragDidEnd()
        }
        panel.onFlushDeferredSync = { [weak self] in
            self?.flushDeferredSyncIfNeeded()
        }

        let hosting = FirstMouseHostingView(rootView: makeRootView())
        hosting.wantsLayer = true
        hosting.layer?.backgroundColor = NSColor.clear.cgColor
        panel.contentView = hosting

        self.panel = panel
        self.hostingView = hosting
    }

    private func makeRootView() -> AnyView {
        switch store.placementMode {
        case .floating:
            return AnyView(FloatingHudRootView(store: store, useSystemBackdrop: true))
        case .topNotch:
            let screen = targetScreenForNotch()
            let metrics = notchMetrics(for: screen)
            return AnyView(
                NotchHudRootView(
                    store: store,
                    notchGapWidth: metrics.gapWidth,
                    notchHeight: metrics.height,
                    useSystemBackdrop: true
                )
            )
        }
    }

    private func observeScreenChanges() {
        screenObserver = NotificationCenter.default.addObserver(
            forName: NSApplication.didChangeScreenParametersNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            Task { @MainActor [weak self] in
                self?.handleScreenParametersChanged()
            }
        }
    }

    private func observeStoreChanges() {
        observationTask?.cancel()
        observationTask = Task { @MainActor [weak self] in
            while let self, !Task.isCancelled {
                let changeStream = AsyncStream<Void> { continuation in
                    withObservationTracking {
                        _ = self.store.snapshot
                        _ = self.store.demoPreviewSnapshot
                        _ = self.store.isDemoPreviewActive
                        _ = self.store.referenceNow
                        _ = self.store.presentationMode
                        _ = self.store.placementMode
                        _ = self.store.idleBehavior
                        _ = self.store.isPinnedOnTop
                        _ = self.store.joinAllSpaces
                        _ = self.store.isManuallyHidden
                        _ = self.store.isNotchPopoverExpanded
                        _ = self.store.transientAlertTaskId
                        _ = self.store.isTransientDropOnly
                        _ = self.store.collapsedSubagentTaskIds
                        _ = self.store.expandedAllSubagentTaskIds
                        _ = self.store.appLanguage
                    } onChange: {
                        continuation.yield()
                        continuation.finish()
                    }
                }
                for await _ in changeStream {
                    self.syncPanelWithStore(animated: true)
                }
            }
        }
    }

    public func syncPanelWithStore(animated: Bool) {
        guard let panel, let hostingView else { return }
        if isUserDragging || isSnapAnimating {
            needsSyncAfterDrag = true
            return
        }

        // Apply window level & Spaces behavior immediately.
        panel.level = store.placementMode == .topNotch
            ? .statusBar
            : (store.isPinnedOnTop ? .floating : .normal)

        var behavior: NSWindow.CollectionBehavior = [.fullScreenAuxiliary]
        if store.joinAllSpaces {
            behavior.insert(.canJoinAllSpaces)
        }
        panel.collectionBehavior = behavior
        panel.isMovableByWindowBackground = false

        let placementChanged = lastAppliedPlacement != store.placementMode
        if placementChanged {
            hostingView.rootView = makeRootView()
            lastAppliedPlacement = store.placementMode
        }

        // Handle idle auto-hide / manual visibility.
        let shouldShow: Bool = {
            if store.isManuallyHidden { return false }
            if store.placementMode == .topNotch {
                return !store.isIdle || store.idleBehavior == .restingPill
            }
            return store.shouldShowFloatingWindow
        }()

        if !shouldShow {
            if panel.isVisible {
                panel.orderOut(nil)
            }
            return
        }

        // Compute ideal content size from SwiftUI layout.
        hostingView.layoutSubtreeIfNeeded()
        let fittingSize = hostingView.fittingSize
        let targetSize = CGSize(
            width: max(120, min(700, ceil(fittingSize.width))),
            height: max(48, min(700, ceil(fittingSize.height)))
        )

        let wasVisible = panel.isVisible
        let newFrame: CGRect

        switch store.placementMode {
        case .topNotch:
            let screen = targetScreenForNotch()
            newFrame = PlacementMath.notchWindowFrame(windowSize: targetSize, screenFrame: screen.frame)

        case .floating:
            let restoreDisplay = !wasVisible || placementChanged
            let screen = targetFloatingScreen(
                preferringSavedDisplay: restoreDisplay,
                currentPanelScreen: panel.screen
            )
            let visibleFrame = screen?.visibleFrame ?? CGRect(x: 0, y: 0, width: 1440, height: 900)

            if restoreDisplay {
                let origin = restoredOrDefaultOrigin(for: targetSize, on: screen, visibleFrame: visibleFrame)
                newFrame = CGRect(origin: origin, size: targetSize)
                if let screen, let uuid = displayUUID(for: screen) {
                    saveLastFloatingDisplayUUID(uuid)
                }
            } else {
                newFrame = PlacementMath.anchoredFrame(
                    from: panel.frame,
                    to: targetSize,
                    in: visibleFrame,
                    contentInsets: DesignTokens.floatingWindowContentInsets
                )
            }
        }

        let frameChanged = !wasVisible
            || placementChanged
            || abs(newFrame.origin.x - panel.frame.origin.x) > 0.5
            || abs(newFrame.origin.y - panel.frame.origin.y) > 0.5
            || abs(newFrame.width - panel.frame.width) > 0.5
            || abs(newFrame.height - panel.frame.height) > 0.5

        if frameChanged {
            isProgrammaticFrameChange = true
            panel.setFrame(newFrame, display: true, animate: animated && wasVisible && !placementChanged)
            isProgrammaticFrameChange = false
        }

        if !wasVisible {
            panel.orderFrontRegardless()
        }
    }

    private func handleScreenParametersChanged() {
        guard let panel else { return }
        if store.placementMode == .topNotch {
            hostingView?.rootView = makeRootView()
            syncPanelWithStore(animated: false)
            return
        }

        let targetScreen = targetFloatingScreen(
            preferringSavedDisplay: true,
            currentPanelScreen: panel.screen
        )
        let visibleFrame = targetScreen?.visibleFrame ?? CGRect(x: 0, y: 0, width: 1440, height: 900)
        let origin = restoredOrDefaultOrigin(for: panel.frame.size, on: targetScreen, visibleFrame: visibleFrame)

        isProgrammaticFrameChange = true
        panel.setFrameOrigin(origin)
        isProgrammaticFrameChange = false
    }

    // MARK: - NSWindowDelegate & Interactive Dragging

    public func windowDidMove(_ notification: Notification) {
        guard !isProgrammaticFrameChange,
              !isUserDragging,
              !isSnapAnimating,
              store.placementMode == .floating,
              let panel,
              let screen = panel.screen ?? NSScreen.main else {
            return
        }

        if let uuid = displayUUID(for: screen) {
            let anchor = PlacementMath.normalizeAnchor(
                origin: panel.frame.origin,
                windowSize: panel.frame.size,
                in: screen.visibleFrame,
                contentInsets: DesignTokens.floatingWindowContentInsets
            )
            saveAnchor(anchor, forDisplayUUID: uuid)
            saveLastFloatingDisplayUUID(uuid)
        }
    }

    @discardableResult
    private func cancelSnapAnimationIfNeeded() -> Bool {
        guard isSnapAnimating else { return false }
        snapAnimationGeneration &+= 1
        isSnapAnimating = false
        if let panel {
            isProgrammaticFrameChange = true
            panel.setFrame(panel.frame, display: false, animate: false)
            isProgrammaticFrameChange = false
        }
        return true
    }

    private func handleUserDragDidBegin() {
        cancelSnapAnimationIfNeeded()
        isUserDragging = true
    }

    private func handleUserDragDidEnd() {
        isUserDragging = false
        guard let panel, store.placementMode == .floating else {
            flushDeferredSyncIfNeeded()
            return
        }

        guard let screen = screenContainingVisibleCard(of: panel) else {
            flushDeferredSyncIfNeeded()
            return
        }

        let snapped = PlacementMath.snappedOrigin(
            panel.frame.origin,
            windowSize: panel.frame.size,
            in: screen.visibleFrame,
            contentInsets: DesignTokens.floatingWindowContentInsets
        )

        if let uuid = displayUUID(for: screen) {
            let anchor = PlacementMath.normalizeAnchor(
                origin: snapped,
                windowSize: panel.frame.size,
                in: screen.visibleFrame,
                contentInsets: DesignTokens.floatingWindowContentInsets
            )
            saveAnchor(anchor, forDisplayUUID: uuid)
            saveLastFloatingDisplayUUID(uuid)
        }

        let needsSnap = abs(snapped.x - panel.frame.origin.x) > 0.5 || abs(snapped.y - panel.frame.origin.y) > 0.5
        guard needsSnap else {
            flushDeferredSyncIfNeeded()
            return
        }

        let targetFrame = CGRect(origin: snapped, size: panel.frame.size)
        if NSWorkspace.shared.accessibilityDisplayShouldReduceMotion {
            isProgrammaticFrameChange = true
            panel.setFrame(targetFrame, display: true, animate: false)
            isProgrammaticFrameChange = false
            flushDeferredSyncIfNeeded()
            return
        }

        snapAnimationGeneration &+= 1
        let generation = snapAnimationGeneration
        isSnapAnimating = true
        isProgrammaticFrameChange = true

        NSAnimationContext.runAnimationGroup({ context in
            context.duration = 0.14
            context.timingFunction = CAMediaTimingFunction(name: .easeOut)
            panel.animator().setFrame(targetFrame, display: true)
        }, completionHandler: { [weak self] in
            Task { @MainActor [weak self] in
                guard let self,
                      self.snapAnimationGeneration == generation,
                      self.isSnapAnimating else {
                    return
                }
                self.isSnapAnimating = false
                self.isProgrammaticFrameChange = false
                self.flushDeferredSyncIfNeeded()
            }
        })
    }

    private func flushDeferredSyncIfNeeded() {
        guard needsSyncAfterDrag else { return }
        needsSyncAfterDrag = false
        syncPanelWithStore(animated: false)
    }

    private func screenContainingVisibleCard(of panel: NSPanel) -> NSScreen? {
        let insets = DesignTokens.floatingWindowContentInsets
        let frame = panel.frame
        let cardRect = CGRect(
            x: frame.minX + insets.leading,
            y: frame.minY + insets.bottom,
            width: max(1, frame.width - insets.leading - insets.trailing),
            height: max(1, frame.height - insets.top - insets.bottom)
        )
        let cardCenter = CGPoint(x: cardRect.midX, y: cardRect.midY)
        if let containing = NSScreen.screens.first(where: { $0.frame.contains(cardCenter) }) {
            return containing
        }
        return panel.screen ?? NSScreen.main ?? NSScreen.screens.first
    }

    // MARK: - Per-Display UUID Persistence

    private func targetFloatingScreen(preferringSavedDisplay: Bool, currentPanelScreen: NSScreen?) -> NSScreen? {
        let screens = NSScreen.screens
        guard !screens.isEmpty else {
            return currentPanelScreen ?? NSScreen.main
        }
        if !preferringSavedDisplay, let currentPanelScreen {
            return currentPanelScreen
        }
        var byUUID: [String: NSScreen] = [:]
        var availableIDs: [String] = []
        for screen in screens {
            if let uuid = displayUUID(for: screen) {
                byUUID[uuid] = screen
                availableIDs.append(uuid)
            }
        }
        let preferred = loadLastFloatingDisplayUUID()
        let fallback = currentPanelScreen.flatMap { displayUUID(for: $0) }
            ?? NSScreen.main.flatMap { displayUUID(for: $0) }
        if let selectedUUID = PlacementMath.selectFloatingDisplayId(
            preferredDisplayId: preferred,
            availableDisplayIds: availableIDs,
            fallbackDisplayId: fallback
        ), let screen = byUUID[selectedUUID] {
            return screen
        }
        return currentPanelScreen ?? NSScreen.main ?? screens.first
    }

    private func saveLastFloatingDisplayUUID(_ uuid: String) {
        defaults.set(uuid, forKey: Self.lastFloatingDisplayDefaultsKey)
    }

    private func loadLastFloatingDisplayUUID() -> String? {
        defaults.string(forKey: Self.lastFloatingDisplayDefaultsKey)
    }

    private func restoredOrDefaultOrigin(
        for windowSize: CGSize,
        on screen: NSScreen?,
        visibleFrame: CGRect
    ) -> CGPoint {
        if let screen, let uuid = displayUUID(for: screen), let saved = loadAnchors()[uuid] {
            return PlacementMath.resolveAnchor(
                saved,
                windowSize: windowSize,
                in: visibleFrame,
                contentInsets: DesignTokens.floatingWindowContentInsets
            )
        }
        return PlacementMath.defaultParkedOrigin(
            windowSize: windowSize,
            in: visibleFrame,
            contentInsets: DesignTokens.floatingWindowContentInsets
        )
    }

    private func loadAnchors() -> [String: NormalizedWindowAnchor] {
        guard let data = defaults.data(forKey: Self.anchorDefaultsKey),
              let decoded = try? JSONDecoder().decode([String: NormalizedWindowAnchor].self, from: data) else {
            return [:]
        }
        return decoded
    }

    private func saveAnchor(_ anchor: NormalizedWindowAnchor, forDisplayUUID uuid: String) {
        var map = loadAnchors()
        map[uuid] = anchor
        if let encoded = try? JSONEncoder().encode(map) {
            defaults.set(encoded, forKey: Self.anchorDefaultsKey)
        }
    }

    private func displayUUID(for screen: NSScreen) -> String? {
        guard let number = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber else {
            return nil
        }
        let displayID = CGDirectDisplayID(number.uint32Value)
        guard let cfUUID = CGDisplayCreateUUIDFromDisplayID(displayID)?.takeRetainedValue() else {
            return "display-\(displayID)"
        }
        return CFUUIDCreateString(nil, cfUUID) as String
    }

    private func targetScreenForNotch() -> NSScreen {
        if let notched = NSScreen.screens.first(where: { $0.safeAreaInsets.top > 0 }) {
            return notched
        }
        return NSScreen.main ?? NSScreen.screens.first ?? NSScreen()
    }

    private func notchMetrics(for screen: NSScreen) -> (gapWidth: CGFloat, height: CGFloat) {
        let topInset = screen.safeAreaInsets.top
        if topInset > 0,
           let leftArea = screen.auxiliaryTopLeftArea,
           let rightArea = screen.auxiliaryTopRightArea {
            let hardwareNotchWidth = max(120, screen.frame.width - leftArea.width - rightArea.width)
            return (gapWidth: min(220, hardwareNotchWidth + 12), height: max(32, topInset))
        }
        // Non-notch display: sleek centered compact bezel gap.
        return (gapWidth: 44, height: 34)
    }
}

/// Custom `NSHostingView` that accepts first-mouse clicks even while another app is active
/// and never lets background drags hijack interactive SwiftUI task buttons.
@MainActor
private final class FirstMouseHostingView<Content: View>: NSHostingView<Content> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool {
        true
    }

    override var mouseDownCanMoveWindow: Bool {
        false
    }
}

/// Explicit drag surface for the expanded card's top 22pt grab bar.
struct WindowDragHandleOverlay: NSViewRepresentable {
    var onDoubleClick: (() -> Void)?

    func makeNSView(context: Context) -> DragHandleNSView {
        let view = DragHandleNSView()
        view.onDoubleClick = onDoubleClick
        return view
    }

    func updateNSView(_ nsView: DragHandleNSView, context: Context) {
        nsView.onDoubleClick = onDoubleClick
    }

    final class DragHandleNSView: NSView {
        var onDoubleClick: (() -> Void)?

        override func acceptsFirstMouse(for event: NSEvent?) -> Bool {
            true
        }

        override var mouseDownCanMoveWindow: Bool {
            false
        }

        override func mouseDown(with event: NSEvent) {
            guard let window else { return }
            if event.clickCount >= 2 {
                let hudPanel = window as? NonActivatingHudPanel
                let didCancelSnap = hudPanel?.cancelSnapAnimationIfNeeded() ?? false
                onDoubleClick?()
                if didCancelSnap {
                    hudPanel?.flushDeferredSyncIfNeeded()
                }
                return
            }
            trackFloatingWindowDrag(in: window, initialEvent: event, dragThreshold: 0)
        }

        override func menu(for event: NSEvent) -> NSMenu? {
            ancestorMenu(from: self, for: event) ?? super.menu(for: event)
        }

        override func resetCursorRects() {
            addCursorRect(bounds, cursor: .openHand)
        }
    }
}

/// Combined first-click button + drag surface for the Compact Pill and Quiet Resting Pill:
/// moving > 3pt initiates 1:1 window dragging; clean click triggers `onClick`.
struct DraggableClickOverlay: NSViewRepresentable {
    var onClick: () -> Void

    func makeNSView(context: Context) -> DraggableClickNSView {
        let view = DraggableClickNSView()
        view.onClick = onClick
        return view
    }

    func updateNSView(_ nsView: DraggableClickNSView, context: Context) {
        nsView.onClick = onClick
    }

    final class DraggableClickNSView: NSView {
        var onClick: (() -> Void)?

        override func acceptsFirstMouse(for event: NSEvent?) -> Bool {
            true
        }

        override var mouseDownCanMoveWindow: Bool {
            false
        }

        override func mouseDown(with event: NSEvent) {
            guard let window else { return }
            trackFloatingWindowDrag(
                in: window,
                initialEvent: event,
                dragThreshold: 3.0,
                onClickWithoutDrag: onClick
            )
        }

        override func menu(for event: NSEvent) -> NSMenu? {
            ancestorMenu(from: self, for: event) ?? super.menu(for: event)
        }
    }
}

/// Manual Cocoa `.eventTracking` drag loop providing smooth 1:1 pointer tracking across edges
/// and screens while deferring magnetic snapping cleanly to mouse-up.
@MainActor
private func trackFloatingWindowDrag(
    in window: NSWindow,
    initialEvent: NSEvent,
    dragThreshold: CGFloat,
    onClickWithoutDrag: (() -> Void)? = nil
) {
    let hudPanel = window as? NonActivatingHudPanel
    let didCancelSnap = hudPanel?.cancelSnapAnimationIfNeeded() ?? false

    let startMouse = (initialEvent.window ?? window).convertPoint(toScreen: initialEvent.locationInWindow)
    let startOrigin = window.frame.origin
    var didStartDrag = false

    defer {
        if didStartDrag {
            NSCursor.pop()
            hudPanel?.endUserDrag()
        } else if didCancelSnap {
            if onClickWithoutDrag == nil {
                hudPanel?.endUserDrag()
            } else {
                hudPanel?.flushDeferredSyncIfNeeded()
            }
        }
    }

    while let next = NSApp.nextEvent(
        matching: [.leftMouseDragged, .leftMouseUp],
        until: .distantFuture,
        inMode: .eventTracking,
        dequeue: true
    ) {
        switch next.type {
        case .leftMouseUp:
            if !didStartDrag {
                onClickWithoutDrag?()
            }
            return
        case .leftMouseDragged:
            let current = NSEvent.mouseLocation
            let dx = current.x - startMouse.x
            let dy = current.y - startMouse.y
            if !didStartDrag {
                guard hypot(dx, dy) > dragThreshold else { continue }
                didStartDrag = true
                hudPanel?.beginUserDrag()
                NSCursor.closedHand.push()
            }
            window.setFrameOrigin(CGPoint(x: startOrigin.x + dx, y: startOrigin.y + dy))
        default:
            break
        }
    }
}

@MainActor
private func ancestorMenu(from view: NSView, for event: NSEvent) -> NSMenu? {
    var cursor = view.superview
    while let current = cursor {
        if let menu = current.menu(for: event) {
            return menu
        }
        cursor = current.superview
    }
    return nil
}
