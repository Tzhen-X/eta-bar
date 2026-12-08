import AppKit
import EtaBarCore
import Foundation
import Observation
import ServiceManagement

/// Manages macOS Launch at Login via `SMAppService.mainApp` (macOS 14+),
/// degrading cleanly when running as an unbundled SwiftPM executable.
@MainActor
@Observable
public final class LoginItemManager {
    public enum StatusKind: Equatable, Sendable {
        case enabled
        case requiresApproval
        case disabled
        case unavailable
    }

    public enum LoginItemError: Equatable, Sendable {
        case requiresBundledApp
        case operationFailed(enabling: Bool, code: Int)

        public func description(in language: ResolvedLanguage) -> String {
            switch (self, language) {
            case (.requiresBundledApp, .english):
                return "Launch at Login requires running from eta-bar.app."
            case (.requiresBundledApp, .simplifiedChinese):
                return "开机自动启动需从打包后的 eta-bar.app 运行。"
            case (.operationFailed(let enabling, let code), .english):
                return enabling
                    ? "Could not enable Launch at Login (error \(code)). Check System Settings → Login Items."
                    : "Could not disable Launch at Login (error \(code)). Check System Settings → Login Items."
            case (.operationFailed(let enabling, let code), .simplifiedChinese):
                return enabling
                    ? "无法开启开机自动启动（错误码 \(code)），请在「系统设置 → 登录项」中检查。"
                    : "无法关闭开机自动启动（错误码 \(code)），请在「系统设置 → 登录项」中检查。"
            }
        }
    }

    public private(set) var status: StatusKind = .disabled
    public private(set) var statusDescription: String = ""
    public private(set) var lastError: LoginItemError?
    public let isBundledApp: Bool

    public var lastErrorMessage: String? {
        errorDescription(in: .english)
    }

    public init(bundle: Bundle = .main) {
        self.isBundledApp = bundle.bundleURL.pathExtension.lowercased() == "app"
            && bundle.bundleIdentifier != nil
        refresh()
    }

    public func errorDescription(in language: ResolvedLanguage) -> String? {
        lastError?.description(in: language)
    }

    public func refresh() {
        guard isBundledApp else {
            status = .unavailable
            statusDescription = "Package as eta-bar.app in /Applications to enable Launch at Login."
            return
        }

        switch SMAppService.mainApp.status {
        case .enabled:
            status = .enabled
            statusDescription = "Launches automatically when you log in."
        case .requiresApproval:
            status = .requiresApproval
            statusDescription = "Needs approval in System Settings → Login Items."
        case .notRegistered, .notFound:
            status = .disabled
            statusDescription = "Manual launch only."
        @unknown default:
            status = .disabled
            statusDescription = "Unavailable."
        }
    }

    public func statusDescription(in language: ResolvedLanguage) -> String {
        if let err = errorDescription(in: language) {
            return err
        }
        switch (status, language) {
        case (.unavailable, .english):
            return "Package as eta-bar.app in /Applications to enable Launch at Login."
        case (.unavailable, .simplifiedChinese):
            return "将 eta-bar.app 放入 /Applications 后即可开启开机自动启动。"
        case (.enabled, .english):
            return "Launches automatically when you log in."
        case (.enabled, .simplifiedChinese):
            return "已在系统登录项中启用，开机登录时自动启动。"
        case (.requiresApproval, .english):
            return "Needs approval in System Settings → Login Items."
        case (.requiresApproval, .simplifiedChinese):
            return "需在「系统设置 → 登录项」中允许启用。"
        case (.disabled, .english):
            return "Manual launch only."
        case (.disabled, .simplifiedChinese):
            return "目前仅支持手动打开。"
        }
    }

    public func setEnabled(_ enabled: Bool) {
        lastError = nil
        guard isBundledApp else {
            lastError = .requiresBundledApp
            refresh()
            return
        }

        do {
            if enabled {
                try SMAppService.mainApp.register()
            } else {
                try SMAppService.mainApp.unregister()
            }
        } catch {
            lastError = .operationFailed(enabling: enabled, code: (error as NSError).code)
        }
        refresh()
    }

    public func openSystemLoginSettings() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.LoginItems-Settings.extension") {
            NSWorkspace.shared.open(url)
        }
    }
}
