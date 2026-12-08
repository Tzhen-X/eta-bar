import AppKit
import EtaBarCore
import Observation
import SwiftUI

/// Owns and presents the standard titled Settings window cleanly on demand
/// without turning the background HUD into an intrusive foreground window.
@MainActor
public final class SettingsWindowController: NSObject, NSWindowDelegate {
    private let store: HudStore
    private let loginItem: LoginItemManager
    private let cliPathOverride: String?
    private var window: NSWindow?
    private var diagnosticsSnapshot: IntegrationDiagnostics
    private var resolvedCliCommand: CliCommand?

    public var isVisible: Bool {
        window?.isVisible ?? false
    }

    public init(
        store: HudStore,
        cliPathOverride: String? = nil,
        loginItem: LoginItemManager? = nil
    ) {
        self.store = store
        self.cliPathOverride = cliPathOverride
        self.loginItem = loginItem ?? LoginItemManager()
        self.resolvedCliCommand = CliDiscovery.resolve(
            explicitPath: cliPathOverride,
            executableURL: Bundle.main.executableURL,
            resourceURL: Bundle.main.resourceURL
        )
        self.diagnosticsSnapshot = IntegrationDiagnostics.capture(cliPathOverride: cliPathOverride)
        super.init()
    }

    public func show() {
        refreshDiagnostics()
        loginItem.refresh()

        let window = ensureWindow()
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
    }

    public func close() {
        window?.close()
    }

    private func refreshDiagnostics() {
        resolvedCliCommand = CliDiscovery.resolve(
            explicitPath: cliPathOverride,
            executableURL: Bundle.main.executableURL,
            resourceURL: Bundle.main.resourceURL
        )
        diagnosticsSnapshot = IntegrationDiagnostics.capture(cliPathOverride: cliPathOverride)
    }

    public func updateWindowTitle() {
        window?.title = UiStrings.settingsWindowTitle(store.resolvedLanguage)
    }

    private func ensureWindow() -> NSWindow {
        if let existing = window {
            existing.title = UiStrings.settingsWindowTitle(store.resolvedLanguage)
            updateRootView(on: existing)
            return existing
        }

        let created = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 596, height: 600),
            styleMask: [.titled, .closable, .miniaturizable],
            backing: .buffered,
            defer: false
        )
        created.title = UiStrings.settingsWindowTitle(store.resolvedLanguage)
        created.isReleasedWhenClosed = false
        created.appearance = NSAppearance(named: .darkAqua)
        created.backgroundColor = NSColor(srgbRed: 11.0 / 255.0, green: 13.0 / 255.0, blue: 17.0 / 255.0, alpha: 1.0)
        created.delegate = self
        created.center()
        updateRootView(on: created)

        self.window = created
        return created
    }

    private func updateRootView(on targetWindow: NSWindow) {
        let rootView = SettingsView(
            store: store,
            loginItem: loginItem,
            diagnostics: diagnosticsSnapshot,
            resolvedCommand: resolvedCliCommand,
            onRefreshDiagnostics: { [weak self] in
                guard let self, let currentWindow = self.window else { return }
                self.refreshDiagnostics()
                self.loginItem.refresh()
                self.updateRootView(on: currentWindow)
            }
        )
        if let hosting = targetWindow.contentView as? NSHostingView<SettingsView> {
            hosting.rootView = rootView
        } else {
            targetWindow.contentView = NSHostingView(rootView: rootView)
        }
    }
}
