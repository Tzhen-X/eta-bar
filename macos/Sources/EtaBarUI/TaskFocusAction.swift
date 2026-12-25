import AppKit
import EtaBarCore
import Foundation

/// Result of probing a filesystem candidate before opening it as a local working directory.
public struct DirectoryProbeResult: Sendable, Equatable {
    public let isDirectory: Bool
    public let isPackage: Bool
    public let volumeIsLocal: Bool

    public init(isDirectory: Bool, isPackage: Bool, volumeIsLocal: Bool) {
        self.isDirectory = isDirectory
        self.isPackage = isPackage
        self.volumeIsLocal = volumeIsLocal
    }
}

/// Best-effort host/workspace focus action when the user clicks `Open` or a task row.
/// Uses dynamic `NSWorkspace` lookups and local T3 thread deep links only — zero hardcoded personal paths.
@MainActor
public enum TaskFocusAction {
    private static let allowedLoopbackHosts: Set<String> = ["127.0.0.1", "localhost", "::1"]
    private static let allowedLoopbackComponentHosts: Set<String> = ["127.0.0.1", "localhost", "[::1]"]

    @discardableResult
    public static func open(
        task: TaskSnapshot,
        preference: OpenTargetPreference = .auto,
        homeDirectory: URL = FileManager.default.homeDirectoryForCurrentUser,
        directoryProbe: (URL) -> DirectoryProbeResult? = { defaultDirectoryProbe(for: $0) },
        openURL: (URL) -> Bool = { NSWorkspace.shared.open($0) },
        canOpenURL: (URL) -> Bool = { NSWorkspace.shared.urlForApplication(toOpen: $0) != nil },
        activateApp: (([String]) -> Bool)? = nil,
        launchApp: (([String]) -> Bool)? = nil
    ) -> Bool {
        let activateApp = activateApp ?? { activateRunningApp(matchingAnyOf: $0) }
        let launchApp = launchApp ?? { launchApplication(namedCandidates: $0) }
        // 1. If the task carries a T3 threadId (or came from T3), prefer jumping straight to that thread.
        let dataDir = resolveT3DataDirectory(homeDirectory: homeDirectory)
        let localEnvId = readT3EnvironmentId(dataDirectory: dataDir)
        let explicitEnvId: String? = {
            guard let raw = task.environmentId?.trimmingCharacters(in: .whitespacesAndNewlines),
                  !raw.isEmpty else {
                return nil
            }
            return raw
        }()
        let isRemoteTask = task.isRemote
            || (explicitEnvId != nil && explicitEnvId != localEnvId)

        if let rawThreadId = task.threadId?.trimmingCharacters(in: .whitespacesAndNewlines),
           !rawThreadId.isEmpty {
            let targetEnvId: String? = isRemoteTask ? explicitEnvId : (explicitEnvId ?? localEnvId)
            if let envId = targetEnvId {
                switch preference {
                case .auto:
                    if let deepLink = buildT3ThreadDeepLink(threadId: rawThreadId, environmentId: envId),
                       canOpenURL(deepLink),
                       openURL(deepLink) {
                        return true
                    }
                    if let origin = readT3LoopbackOrigin(dataDirectory: dataDir),
                       let webURL = buildT3WebThreadURL(threadId: rawThreadId, environmentId: envId, origin: origin),
                       openURL(webURL) {
                        return true
                    }
                case .desktopApp:
                    if let deepLink = buildT3ThreadDeepLink(threadId: rawThreadId, environmentId: envId),
                       canOpenURL(deepLink),
                       openURL(deepLink) {
                        return true
                    }
                case .localWeb:
                    if let origin = readT3LoopbackOrigin(dataDirectory: dataDir),
                       let webURL = buildT3WebThreadURL(threadId: rawThreadId, environmentId: envId, origin: origin),
                       openURL(webURL) {
                        return true
                    }
                    if let deepLink = buildT3ThreadDeepLink(threadId: rawThreadId, environmentId: envId),
                       canOpenURL(deepLink),
                       openURL(deepLink) {
                        return true
                    }
                }
            }

            // Remote tasks must never fall through to activating unrelated local apps or opening local directories.
            if isRemoteTask {
                return false
            }

            if preference != .localWeb {
                if activateApp(["t3 code", "t3-code", "t3code"]) {
                    return true
                }
                if launchApp(["T3 Code (Beta)", "T3 Code"]) {
                    return true
                }
            }
        } else if isRemoteTask {
            return false
        } else if task.source == .t3 || task.source == .merged {
            if preference != .localWeb {
                if activateApp(["t3 code", "t3-code", "t3code"]) {
                    return true
                }
                if launchApp(["T3 Code (Beta)", "T3 Code"]) {
                    return true
                }
            } else if let origin = readT3LoopbackOrigin(dataDirectory: dataDir),
                      openURL(origin) {
                return true
            }
        }

        // 2. Match known host apps by agent identifier if running.
        let agentLower = task.agent.lowercased()
        if agentLower.contains("cursor"), activateApp(["cursor"]) {
            return true
        }
        if agentLower.contains("antigravity"), activateApp(["antigravity", "t3 code"]) {
            return true
        }
        if agentLower.contains("codex"), activateApp(["codex", "t3 code", "ghostty", "iterm", "terminal"]) {
            return true
        }
        if agentLower.contains("claude"), activateApp(["claude", "t3 code", "ghostty", "iterm", "terminal"]) {
            return true
        }

        // 3. If a valid local non-package working directory exists on disk, open it cleanly.
        if let cwd = task.cwd,
           openValidatedDirectory(
               cwd,
               homeDirectory: homeDirectory,
               directoryProbe: directoryProbe,
               openURL: openURL
           ) {
            return true
        }

        // 4. Fallback: activate a running T3 Code or primary editor/terminal if available.
        return activateApp(["t3 code", "cursor", "visual studio code", "zed", "xcode", "ghostty", "iterm", "terminal"])
    }

    nonisolated public static func defaultDirectoryProbe(for url: URL) -> DirectoryProbeResult? {
        guard let values = try? url.resourceValues(forKeys: [
            .isDirectoryKey,
            .isPackageKey,
            .volumeIsLocalKey,
        ]),
        let isDirectory = values.isDirectory,
        let isPackage = values.isPackage,
        let volumeIsLocal = values.volumeIsLocal else {
            return nil
        }
        return DirectoryProbeResult(
            isDirectory: isDirectory,
            isPackage: isPackage,
            volumeIsLocal: volumeIsLocal
        )
    }

    /// Validates that `rawPath` is an absolute or current-user `~/...` path whose resolved target
    /// is an existing local, non-package directory.
    public static func validatedLocalDirectoryURL(
        for rawPath: String,
        homeDirectory: URL = FileManager.default.homeDirectoryForCurrentUser,
        directoryProbe: (URL) -> DirectoryProbeResult? = { defaultDirectoryProbe(for: $0) }
    ) -> URL? {
        guard !rawPath.isEmpty, !rawPath.contains("\0") else {
            return nil
        }

        let candidateURL: URL
        if rawPath.hasPrefix("/") {
            candidateURL = URL(fileURLWithPath: rawPath)
        } else if rawPath == "~" {
            candidateURL = homeDirectory
        } else if rawPath.hasPrefix("~/") {
            let relative = String(rawPath.dropFirst(2))
            candidateURL = homeDirectory.appendingPathComponent(relative)
        } else {
            // Reject relative paths and `~otheruser/...` tilde forms.
            return nil
        }

        let resolvedURL = candidateURL.resolvingSymlinksInPath()
        guard resolvedURL.isFileURL,
              let probe = directoryProbe(resolvedURL),
              probe.isDirectory,
              !probe.isPackage,
              probe.volumeIsLocal else {
            return nil
        }

        return URL(fileURLWithPath: resolvedURL.path, isDirectory: true)
    }

    @discardableResult
    public static func openValidatedDirectory(
        _ rawPath: String,
        homeDirectory: URL = FileManager.default.homeDirectoryForCurrentUser,
        directoryProbe: (URL) -> DirectoryProbeResult? = { defaultDirectoryProbe(for: $0) },
        openURL: (URL) -> Bool = { NSWorkspace.shared.open($0) }
    ) -> Bool {
        guard let directoryURL = validatedLocalDirectoryURL(
            for: rawPath,
            homeDirectory: homeDirectory,
            directoryProbe: directoryProbe
        ) else {
            return false
        }
        return openURL(directoryURL)
    }

    public static func resolveT3DataDirectory(
        environment: [String: String] = ProcessInfo.processInfo.environment,
        homeDirectory: URL = FileManager.default.homeDirectoryForCurrentUser
    ) -> URL {
        if let dataDir = environment["T3_DATA_DIR"]?.trimmingCharacters(in: .whitespacesAndNewlines),
           !dataDir.isEmpty {
            return URL(fileURLWithPath: (dataDir as NSString).expandingTildeInPath, isDirectory: true)
        }
        if let t3Home = environment["T3CODE_HOME"]?.trimmingCharacters(in: .whitespacesAndNewlines),
           !t3Home.isEmpty {
            return URL(fileURLWithPath: (t3Home as NSString).expandingTildeInPath, isDirectory: true)
                .appendingPathComponent("userdata", isDirectory: true)
        }
        return homeDirectory.appendingPathComponent(".t3/userdata", isDirectory: true)
    }

    public static func readT3EnvironmentId(dataDirectory: URL) -> String? {
        let envFile = dataDirectory.appendingPathComponent("environment-id", isDirectory: false)
        guard let raw = try? String(contentsOf: envFile, encoding: .utf8) else {
            return nil
        }
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard let validated = validatedPathSegment(trimmed),
              !validated.contains("/"),
              validated.rangeOfCharacter(from: .whitespacesAndNewlines) == nil else {
            return nil
        }
        return validated
    }

    public static func readT3LoopbackOrigin(dataDirectory: URL) -> URL? {
        let runtimeFile = dataDirectory.appendingPathComponent("server-runtime.json", isDirectory: false)
        guard let data = try? Data(contentsOf: runtimeFile),
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let originString = json["origin"] as? String,
              let components = URLComponents(string: originString) else {
            return nil
        }
        return validatedLoopbackOriginURL(from: components)
    }

    public static func percentEncodePathSegment(_ value: String) -> String {
        let unreserved = CharacterSet(
            charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~"
        )
        return value.addingPercentEncoding(withAllowedCharacters: unreserved) ?? value
    }

    public static func buildT3ThreadDeepLink(
        threadId: String,
        environmentId: String,
        scheme: String = "t3code"
    ) -> URL? {
        let normalizedScheme = scheme.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        guard normalizedScheme == "t3code",
              let validThread = validatedPathSegment(threadId),
              let validEnv = validatedPathSegment(environmentId) else {
            return nil
        }
        var components = URLComponents()
        components.scheme = normalizedScheme
        components.host = "threads"
        components.percentEncodedPath = "/\(percentEncodePathSegment(validEnv))/\(percentEncodePathSegment(validThread))"
        return components.url
    }

    public static func buildT3WebThreadURL(
        threadId: String,
        environmentId: String,
        origin: URL
    ) -> URL? {
        guard let validThread = validatedPathSegment(threadId),
              let validEnv = validatedPathSegment(environmentId),
              let rawComponents = URLComponents(url: origin, resolvingAgainstBaseURL: false),
              var originComponents = validatedLoopbackComponents(from: rawComponents) else {
            return nil
        }
        originComponents.percentEncodedPath = "/\(percentEncodePathSegment(validEnv))/\(percentEncodePathSegment(validThread))"
        return originComponents.url
    }

    private static func validatedPathSegment(_ raw: String) -> String? {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty,
              trimmed != ".",
              trimmed != ".." else {
            return nil
        }
        return trimmed
    }

    private static func validatedLoopbackComponents(from components: URLComponents) -> URLComponents? {
        guard let scheme = components.scheme?.lowercased(),
              (scheme == "http" || scheme == "https"),
              components.user == nil,
              components.password == nil,
              components.percentEncodedUser == nil,
              components.percentEncodedPassword == nil,
              components.query == nil,
              components.percentEncodedQuery == nil,
              components.fragment == nil,
              components.percentEncodedFragment == nil,
              (components.path.isEmpty || components.path == "/"),
              (components.percentEncodedPath.isEmpty || components.percentEncodedPath == "/"),
              let host = components.host?.lowercased(),
              allowedLoopbackComponentHosts.contains(host) else {
            return nil
        }
        var normalized = URLComponents()
        normalized.scheme = scheme
        normalized.host = host
        normalized.port = components.port
        return normalized
    }

    private static func validatedLoopbackOriginURL(from components: URLComponents) -> URL? {
        guard let normalized = validatedLoopbackComponents(from: components),
              let url = normalized.url,
              let finalHost = url.host?.lowercased(),
              allowedLoopbackHosts.contains(finalHost) else {
            return nil
        }
        return url
    }

    private static func activateRunningApp(matchingAnyOf keywords: [String]) -> Bool {
        let running = NSWorkspace.shared.runningApplications
        for keyword in keywords {
            if let app = running.first(where: { candidate in
                guard candidate.activationPolicy == .regular else { return false }
                let name = candidate.localizedName?.lowercased() ?? ""
                let bundle = candidate.bundleIdentifier?.lowercased() ?? ""
                return name.contains(keyword) || bundle.contains(keyword)
            }) {
                return app.activate(options: [.activateAllWindows])
            }
        }
        return false
    }

    private static func launchApplication(namedCandidates names: [String]) -> Bool {
        let appDirs = [
            URL(fileURLWithPath: "/Applications", isDirectory: true),
            FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Applications", isDirectory: true),
        ]
        for dir in appDirs {
            for name in names {
                let candidate = dir.appendingPathComponent("\(name).app", isDirectory: true)
                if FileManager.default.fileExists(atPath: candidate.path) {
                    NSWorkspace.shared.openApplication(
                        at: candidate,
                        configuration: NSWorkspace.OpenConfiguration()
                    ) { _, _ in }
                    return true
                }
            }
        }
        return false
    }
}
