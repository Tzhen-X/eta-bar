import AppKit
import Darwin
import EtaBarCore
import EtaBarUI
import Foundation

@MainActor
final class EtaBarAppDelegate: NSObject, NSApplicationDelegate {
    private let config: LaunchConfiguration
    private var store: HudStore?
    private var panelController: HudPanelController?
    private var statusBarController: StatusBarController?
    private var settingsWindowController: SettingsWindowController?
    private var watchClient: SnapshotWatchClient?
    private var feedTask: Task<Void, Never>?
    private var signalSources: [DispatchSourceSignal] = []
    private var residentActivity: NSObjectProtocol?
    private var automaticTerminationDisabled = false
    private var suddenTerminationDisabled = false

    private static let automaticTerminationReason =
        "eta-bar monitors active coding tasks and menu bar status while floating HUD is idle-hidden"

    init(config: LaunchConfiguration) {
        self.config = config
        super.init()
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        let initialSnapshot = config.demoMode
            ? DemoFixtures.snapshot(for: config.demoScenario)
            : .empty()
        let initialPresentation: HudPresentationMode? = config.startCompact
            ? .compact
            : (config.demoMode && config.demoScenario == .compactAlert ? .compact : nil)
        let initialPlacement: PlacementMode? = config.initialPlacement
            ?? (config.demoMode && config.demoScenario == .notch ? .topNotch : nil)
        let initialIdle: IdleBehavior? = (config.demoMode && config.demoScenario == .idle)
            ? .restingPill
            : nil

        let store = HudStore(
            snapshot: initialSnapshot,
            presentationMode: initialPresentation,
            placementMode: initialPlacement,
            idleBehavior: initialIdle,
            userDefaults: config.demoMode ? nil : .standard,
            useSnapshotTimestampForExpiry: config.demoMode || config.snapshotFilePath != nil,
            isDemoLaunchMode: config.demoMode,
            initialPeaks: config.demoMode ? ["task-build-cache": 68] : [:]
        )
        if config.demoMode && config.demoScenario == .notch {
            store.isNotchPopoverExpanded = true
        }

        NSApp.setActivationPolicy(store.showInDock ? .regular : .accessory)
        NSApp.mainMenu = buildMainMenu(language: store.resolvedLanguage)
        if !config.demoMode {
            // NSSupportsAutomaticTermination=true in Info.plist activates AppKit's automatic
            // termination tracker so disabling it here explicitly keeps LSApplicationWouldBeTerminatedByTALKey=false.
            ProcessInfo.processInfo.disableAutomaticTermination(Self.automaticTerminationReason)
            automaticTerminationDisabled = true
            ProcessInfo.processInfo.disableSuddenTermination()
            suddenTerminationDisabled = true
            residentActivity = ProcessInfo.processInfo.beginActivity(
                options: [.automaticTerminationDisabled, .suddenTerminationDisabled],
                reason: Self.automaticTerminationReason
            )
        }

        let panelController = HudPanelController(store: store)
        let statusBarController = StatusBarController(store: store)
        let settingsController = SettingsWindowController(store: store, cliPathOverride: config.cliPath)

        store.onOpenSettingsRequested = { [weak self] in
            self?.settingsWindowController?.show()
        }
        store.onResetPositionRequested = { [weak self] in
            self?.panelController?.resetFloatingPosition()
        }
        store.onDockVisibilityChanged = { [weak self] visible in
            self?.applyDockVisibility(visible)
        }
        store.onStallThresholdChanged = { [weak self] _ in
            guard let self, let store = self.store else { return }
            self.restartSnapshotFeed(into: store)
        }
        store.onLanguageChanged = { [weak self] resolved in
            guard let self else { return }
            NSApp.mainMenu = self.buildMainMenu(language: resolved)
            self.settingsWindowController?.updateWindowTitle()
        }
        store.onQuitRequested = { [weak self] in
            self?.shutdownAndTerminate()
        }

        self.store = store
        self.panelController = panelController
        self.statusBarController = statusBarController
        self.settingsWindowController = settingsController

        installSignalHandlers()
        startSnapshotFeed(into: store)
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        store?.isManuallyHidden = false
        settingsWindowController?.show()
        return true
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        false
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        .terminateNow
    }

    func applicationWillTerminate(_ notification: Notification) {
        cleanup()
    }

    private func applyDockVisibility(_ visible: Bool) {
        let policy: NSApplication.ActivationPolicy = visible ? .regular : .accessory
        guard NSApp.activationPolicy() != policy else { return }
        NSApp.setActivationPolicy(policy)
        if settingsWindowController?.isVisible == true {
            NSApp.activate(ignoringOtherApps: true)
        }
    }

    private func restartSnapshotFeed(into store: HudStore) {
        stopSnapshotFeed()
        startSnapshotFeed(into: store)
    }

    private func stopSnapshotFeed() {
        feedTask?.cancel()
        feedTask = nil
        watchClient?.stop()
        watchClient = nil
    }

    private func startSnapshotFeed(into store: HudStore) {
        if config.demoMode {
            return
        }

        if let filePath = config.snapshotFilePath {
            startFileSnapshotFeed(path: filePath, into: store)
            return
        }

        guard let command = CliDiscovery.resolve(
            explicitPath: config.cliPath,
            executableURL: Bundle.main.executableURL,
            resourceURL: Bundle.main.resourceURL
        ) else {
            fputs("eta-bar: unable to locate `eta-bar` CLI or bundled/sibling `core/src/cli.mjs`.\n", stderr)
            return
        }

        let stallMs = max(60_000, store.stallThresholdMinutes * 60_000)
        let client = SnapshotWatchClient(
            command: command,
            intervalMs: config.intervalMs,
            stallThresholdMs: stallMs
        )
        self.watchClient = client

        feedTask = Task { @MainActor [weak store] in
            for await snapshot in client.snapshots() {
                guard let store, !Task.isCancelled else { break }
                store.applySnapshot(snapshot)
            }
        }
    }

    @objc private func openSettingsMenuAction(_ sender: Any?) {
        settingsWindowController?.show()
    }

    private func buildMainMenu(language: ResolvedLanguage) -> NSMenu {
        let isZh = language == .simplifiedChinese
        let mainMenu = NSMenu()

        // App menu
        let appMenuItem = NSMenuItem()
        let appMenu = NSMenu(title: "eta-bar")
        let settingsItem = NSMenuItem(
            title: isZh ? "设置…" : "Settings…",
            action: #selector(openSettingsMenuAction(_:)),
            keyEquivalent: ","
        )
        settingsItem.target = self
        appMenu.addItem(settingsItem)
        appMenu.addItem(.separator())
        appMenu.addItem(withTitle: isZh ? "隐藏 eta-bar" : "Hide eta-bar", action: #selector(NSApplication.hide(_:)), keyEquivalent: "h")
        appMenu.addItem(withTitle: isZh ? "退出 eta-bar" : "Quit eta-bar", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        appMenuItem.submenu = appMenu
        mainMenu.addItem(appMenuItem)

        // Edit menu (enables Cmd+C / Cmd+A inside Settings text selection)
        let editMenuItem = NSMenuItem()
        let editMenu = NSMenu(title: isZh ? "编辑" : "Edit")
        editMenu.addItem(withTitle: isZh ? "剪切" : "Cut", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        editMenu.addItem(withTitle: isZh ? "拷贝" : "Copy", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        editMenu.addItem(withTitle: isZh ? "粘贴" : "Paste", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        editMenu.addItem(withTitle: isZh ? "全选" : "Select All", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        editMenuItem.submenu = editMenu
        mainMenu.addItem(editMenuItem)

        // Window menu (enables Cmd+W / Cmd+M on Settings)
        let windowMenuItem = NSMenuItem()
        let windowMenu = NSMenu(title: isZh ? "窗口" : "Window")
        windowMenu.addItem(withTitle: isZh ? "最小化" : "Minimize", action: #selector(NSWindow.performMiniaturize(_:)), keyEquivalent: "m")
        windowMenu.addItem(withTitle: isZh ? "关闭" : "Close", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
        windowMenuItem.submenu = windowMenu
        mainMenu.addItem(windowMenuItem)

        return mainMenu
    }

    private func startFileSnapshotFeed(path: String, into store: HudStore) {
        let expanded = (path as NSString).expandingTildeInPath
        let intervalMs = config.intervalMs

        feedTask = Task { @MainActor [weak store] in
            var lastModified: Date?
            while !Task.isCancelled, let store {
                let url = URL(fileURLWithPath: expanded)
                let attrs = try? FileManager.default.attributesOfItem(atPath: expanded)
                let modified = attrs?[.modificationDate] as? Date

                if lastModified == nil || modified != lastModified {
                    if let data = try? Data(contentsOf: url),
                       let decoded = try? SnapshotWatchClient.decodeSnapshot(from: data) {
                        lastModified = modified ?? Date()
                        store.applySnapshot(decoded)
                    }
                }
                try? await Task.sleep(for: .milliseconds(intervalMs))
            }
        }
    }

    private func installSignalHandlers() {
        for sig in [SIGINT, SIGTERM] {
            signal(sig, SIG_IGN)
            let source = DispatchSource.makeSignalSource(signal: sig, queue: .main)
            source.setEventHandler { [weak self] in
                self?.shutdownAndTerminate()
            }
            source.resume()
            signalSources.append(source)
        }
    }

    private func shutdownAndTerminate() {
        cleanup()
        NSApp.terminate(nil)
    }

    private func cleanup() {
        stopSnapshotFeed()
        store?.stopTimers()
        settingsWindowController?.close()
        settingsWindowController = nil
        panelController?.tearDown()
        panelController = nil
        statusBarController?.tearDown()
        statusBarController = nil
        for source in signalSources {
            source.cancel()
        }
        signalSources.removeAll()
        if let residentActivity {
            ProcessInfo.processInfo.endActivity(residentActivity)
            self.residentActivity = nil
        }
        if automaticTerminationDisabled {
            ProcessInfo.processInfo.enableAutomaticTermination(Self.automaticTerminationReason)
            automaticTerminationDisabled = false
        }
        if suddenTerminationDisabled {
            ProcessInfo.processInfo.enableSuddenTermination()
            suddenTerminationDisabled = false
        }
    }
}

@main
enum EtaBarAppMain {
    @MainActor
    static func main() {
        let config = LaunchConfiguration.parse(arguments: Array(CommandLine.arguments.dropFirst()))

        // Headless visual QA renderer mode: rasterize real SwiftUI views to PNGs and exit cleanly.
        if let qaDir = config.renderQAOutputDirectory {
            _ = NSApplication.shared
            NSApp.setActivationPolicy(.prohibited)
            do {
                let paths = try QARenderer.renderAllStates(to: qaDir)
                for path in paths {
                    print(path)
                }
                exit(0)
            } catch {
                fputs("QA render failed: \(error.localizedDescription)\n", stderr)
                exit(1)
            }
        }

        let app = NSApplication.shared
        let delegate = EtaBarAppDelegate(config: config)
        app.delegate = delegate
        app.run()
    }
}
