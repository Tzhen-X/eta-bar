import AppKit
import EtaBarCore
import Observation

/// Subtle monochrome macOS menu bar companion (`NSStatusItem`) so the user can always summon,
/// collapse/expand, switch Floating HUD vs Top Notch mode, change idle behavior, or quit —
/// even when the floating HUD is auto-hidden during idle (`docs/DESIGN.md` §8).
@MainActor
public final class StatusBarController: NSObject, NSMenuDelegate {
    private let store: HudStore
    private let statusItem: NSStatusItem
    private let menu = NSMenu()
    private var observationTask: Task<Void, Never>?

    public init(store: HudStore) {
        self.store = store
        self.statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        super.init()
        configureStatusItem()
        observeAttentionState()
    }

    public func tearDown() {
        observationTask?.cancel()
        observationTask = nil
        NSStatusBar.system.removeStatusItem(statusItem)
    }

    private func configureStatusItem() {
        menu.delegate = self
        statusItem.menu = menu
        updateButtonAppearance()
    }

    private func observeAttentionState() {
        observationTask?.cancel()
        observationTask = Task { @MainActor [weak self] in
            while let self, !Task.isCancelled {
                let changes = AsyncStream<Void> { continuation in
                    withObservationTracking {
                        _ = self.store.snapshot
                        _ = self.store.demoPreviewSnapshot
                        _ = self.store.isDemoPreviewActive
                        _ = self.store.referenceNow
                        _ = self.store.isManuallyHidden
                        _ = self.store.presentationMode
                        _ = self.store.placementMode
                        _ = self.store.appLanguage
                    } onChange: {
                        continuation.yield()
                        continuation.finish()
                    }
                }
                for await _ in changes {
                    self.updateButtonAppearance()
                }
            }
        }
    }

    private func updateButtonAppearance() {
        guard let button = statusItem.button else { return }
        let attention = store.attentionCount
        let symbolName = attention > 0 ? "circle.inset.filled" : "capsule.lefthalf.filled"
        if let image = NSImage(systemSymbolName: symbolName, accessibilityDescription: "eta-bar") {
            let config = NSImage.SymbolConfiguration(pointSize: 13, weight: .medium)
            let styled = image.withSymbolConfiguration(config) ?? image
            styled.isTemplate = true
            button.image = styled
        }

        if attention > 0 {
            button.title = " \(attention)"
            button.imagePosition = .imageLeading
        } else {
            button.title = ""
            button.imagePosition = .imageOnly
        }
    }

    // MARK: - NSMenuDelegate

    public func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()

        let lang = store.resolvedLanguage
        let isZh = lang == .simplifiedChinese

        // Status header (quiet, non-interactive summary)
        let activeCount = store.visibleTasks.count
        let summaryTitle = UiStrings.menuBarSummary(active: activeCount, attention: store.attentionCount, lang)
        let summaryItem = NSMenuItem(title: summaryTitle, action: nil, keyEquivalent: "")
        summaryItem.isEnabled = false
        menu.addItem(summaryItem)
        menu.addItem(.separator())

        // Show / Hide
        let showHideTitle = store.isManuallyHidden
            ? (isZh ? "显示浮窗" : "Show HUD")
            : (isZh ? "隐藏浮窗" : "Hide HUD")
        let showHide = NSMenuItem(title: showHideTitle, action: #selector(toggleVisibility), keyEquivalent: "")
        showHide.target = self
        menu.addItem(showHide)

        // Compact / Expanded (Floating mode)
        if store.placementMode == .floating {
            let toggleTitle = store.presentationMode == .expanded
                ? (isZh ? "收起为紧凑胶囊" : "Collapse to Compact Pill")
                : (isZh ? "展开浮窗卡片" : "Expand HUD Card")
            let togglePresentation = NSMenuItem(title: toggleTitle, action: #selector(togglePresentationMode), keyEquivalent: "")
            togglePresentation.target = self
            menu.addItem(togglePresentation)
        } else {
            let toggleTitle = store.isNotchPopoverExpanded
                ? (isZh ? "收起刘海托盘" : "Collapse Notch Tray")
                : (isZh ? "展开刘海托盘" : "Expand Notch Tray")
            let toggleNotch = NSMenuItem(title: toggleTitle, action: #selector(toggleNotchTray), keyEquivalent: "")
            toggleNotch.target = self
            menu.addItem(toggleNotch)
        }

        menu.addItem(.separator())

        // Placement submenu
        let placementItem = NSMenuItem(title: isZh ? "呈现位置" : "Placement", action: nil, keyEquivalent: "")
        let placementMenu = NSMenu()
        for mode in PlacementMode.allCases {
            let item = NSMenuItem(title: mode.displayName(in: lang), action: #selector(selectPlacement(_:)), keyEquivalent: "")
            item.target = self
            item.representedObject = mode.rawValue
            item.state = (store.placementMode == mode) ? .on : .off
            placementMenu.addItem(item)
        }
        placementItem.submenu = placementMenu
        menu.addItem(placementItem)

        // Idle Behavior submenu
        let idleItem = NSMenuItem(title: isZh ? "空闲时行为" : "Idle Behavior", action: nil, keyEquivalent: "")
        let idleMenu = NSMenu()
        for mode in IdleBehavior.allCases {
            let item = NSMenuItem(title: mode.displayName(in: lang), action: #selector(selectIdleBehavior(_:)), keyEquivalent: "")
            item.target = self
            item.representedObject = mode.rawValue
            item.state = (store.idleBehavior == mode) ? .on : .off
            idleMenu.addItem(item)
        }
        idleItem.submenu = idleMenu
        menu.addItem(idleItem)

        // Pin on Top
        let pinItem = NSMenuItem(title: isZh ? "置顶显示" : "Pin on Top", action: #selector(togglePinnedOnTop), keyEquivalent: "")
        pinItem.target = self
        pinItem.state = store.isPinnedOnTop ? .on : .off
        menu.addItem(pinItem)

        // Join All Spaces
        let spacesItem = NSMenuItem(title: isZh ? "跨桌面空间显示" : "Join All Spaces", action: #selector(toggleJoinAllSpaces), keyEquivalent: "")
        spacesItem.target = self
        spacesItem.state = store.joinAllSpaces ? .on : .off
        menu.addItem(spacesItem)

        // Show in Dock
        let dockItem = NSMenuItem(title: isZh ? "在程序坞中显示" : "Show in Dock", action: #selector(toggleShowInDock), keyEquivalent: "")
        dockItem.target = self
        dockItem.state = store.showInDock ? .on : .off
        menu.addItem(dockItem)

        menu.addItem(.separator())

        let resetPosItem = NSMenuItem(title: isZh ? "重置窗口位置" : "Reset Window Position", action: #selector(resetWindowPosition), keyEquivalent: "")
        resetPosItem.target = self
        menu.addItem(resetPosItem)

        let settingsItem = NSMenuItem(title: isZh ? "设置…" : "Settings…", action: #selector(openSettings), keyEquivalent: ",")
        settingsItem.target = self
        menu.addItem(settingsItem)

        menu.addItem(.separator())

        let quitItem = NSMenuItem(title: isZh ? "退出 eta-bar" : "Quit eta-bar", action: #selector(quitApp), keyEquivalent: "q")
        quitItem.target = self
        menu.addItem(quitItem)
    }

    @objc private func toggleVisibility() {
        store.toggleManualVisibility()
    }

    @objc private func togglePresentationMode() {
        store.isManuallyHidden = false
        store.togglePresentationMode()
    }

    @objc private func toggleNotchTray() {
        store.isManuallyHidden = false
        store.isNotchPopoverExpanded.toggle()
    }

    @objc private func selectPlacement(_ sender: NSMenuItem) {
        guard let raw = sender.representedObject as? String,
              let mode = PlacementMode(rawValue: raw) else {
            return
        }
        store.placementMode = mode
        store.isManuallyHidden = false
    }

    @objc private func selectIdleBehavior(_ sender: NSMenuItem) {
        guard let raw = sender.representedObject as? String,
              let mode = IdleBehavior(rawValue: raw) else {
            return
        }
        store.idleBehavior = mode
    }

    @objc private func togglePinnedOnTop() {
        store.isPinnedOnTop.toggle()
    }

    @objc private func toggleJoinAllSpaces() {
        store.joinAllSpaces.toggle()
    }

    @objc private func toggleShowInDock() {
        store.showInDock.toggle()
    }

    @objc private func resetWindowPosition() {
        store.resetWindowPosition()
    }

    @objc private func openSettings() {
        store.openSettings()
    }

    @objc private func quitApp() {
        store.requestQuit()
    }
}
