import Foundation

/// How to invoke the `eta-bar` CLI executable (either directly or via `node <cli.mjs>`).
public struct CliCommand: Sendable, Equatable {
    public let executablePath: String
    public let baseArguments: [String]

    public init(executablePath: String, baseArguments: [String] = []) {
        self.executablePath = executablePath
        self.baseArguments = baseArguments
    }

    public func arguments(subcommand: [String]) -> [String] {
        baseArguments + subcommand
    }
}

public enum OpenTargetPreference: String, Codable, Sendable, CaseIterable {
    case auto
    case desktopApp = "desktop_app"
    case localWeb = "local_web"

    public var displayName: String {
        displayName(in: .english)
    }

    public func displayName(in language: ResolvedLanguage) -> String {
        switch (self, language) {
        case (.auto, .english): return "Auto (T3 App → Local Web)"
        case (.auto, .simplifiedChinese): return "自动 (T3 桌面端 → 本地网页)"
        case (.desktopApp, .english): return "T3 Code Desktop App"
        case (.desktopApp, .simplifiedChinese): return "T3 Code 桌面端"
        case (.localWeb, .english): return "T3 Code Local Web"
        case (.localWeb, .simplifiedChinese): return "T3 Code 本地网页"
        }
    }
}

public enum DemoScenario: String, Sendable, CaseIterable {
    case `default`
    case compactAlert = "compact-alert"
    case doneNotice = "done-notice"
    case failedNotice = "failed-notice"
    case idle
    case notch
}

public struct LaunchConfiguration: Sendable, Equatable {
    public var cliPath: String?
    public var demoMode: Bool
    public var demoScenario: DemoScenario
    public var snapshotFilePath: String?
    public var intervalMs: Int
    public var initialPlacement: PlacementMode?
    public var startCompact: Bool
    public var renderQAOutputDirectory: String?

    public init(
        cliPath: String? = nil,
        demoMode: Bool = false,
        demoScenario: DemoScenario = .default,
        snapshotFilePath: String? = nil,
        intervalMs: Int = 1000,
        initialPlacement: PlacementMode? = nil,
        startCompact: Bool = false,
        renderQAOutputDirectory: String? = nil
    ) {
        self.cliPath = cliPath
        self.demoMode = demoMode
        self.demoScenario = demoScenario
        self.snapshotFilePath = snapshotFilePath
        self.intervalMs = max(250, intervalMs)
        self.initialPlacement = initialPlacement
        self.startCompact = startCompact
        self.renderQAOutputDirectory = renderQAOutputDirectory
    }

    public static func parse(arguments: [String]) -> LaunchConfiguration {
        var config = LaunchConfiguration()
        var index = 0
        while index < arguments.count {
            let arg = arguments[index]
            switch arg {
            case "--demo":
                config.demoMode = true
            case "--demo-scenario":
                if index + 1 < arguments.count {
                    index += 1
                    config.demoMode = true
                    config.demoScenario = DemoScenario(rawValue: arguments[index]) ?? .default
                }
            case "--snapshot-file":
                if index + 1 < arguments.count {
                    index += 1
                    config.snapshotFilePath = arguments[index]
                }
            case "--cli-path":
                if index + 1 < arguments.count {
                    index += 1
                    config.cliPath = arguments[index]
                }
            case "--interval-ms":
                if index + 1 < arguments.count {
                    index += 1
                    if let parsed = Int(arguments[index]), parsed >= 250 {
                        config.intervalMs = parsed
                    }
                }
            case "--placement":
                if index + 1 < arguments.count {
                    index += 1
                    config.initialPlacement = PlacementMode(rawValue: arguments[index])
                }
            case "--compact":
                config.startCompact = true
            case "--render-qa":
                if index + 1 < arguments.count {
                    index += 1
                    config.renderQAOutputDirectory = arguments[index]
                }
            default:
                break
            }
            index += 1
        }
        return config
    }
}

/// Resolves the `eta-bar` CLI cleanly without any hardcoded personal home directory paths.
/// Precedence:
/// 1. Explicit `--cli-path` argument
/// 2. `ETA_BAR_CLI` environment variable
/// 3. Bundled `core/src/cli.mjs` inside `eta-bar.app/Contents/Resources/core/src/cli.mjs`
/// 4. `eta-bar` executable in `PATH`
/// 5. Optional dev-only sibling `../core/src/cli.mjs` climb when `allowDevSourceFallback == true`
public enum CliDiscovery {
    public static func resolve(
        explicitPath: String? = nil,
        environment: [String: String] = ProcessInfo.processInfo.environment,
        currentDirectory: String = FileManager.default.currentDirectoryPath,
        executableURL: URL? = Bundle.main.executableURL,
        resourceURL: URL? = Bundle.main.resourceURL,
        allowDevSourceFallback: Bool = false,
        fileExists: (String) -> Bool = { FileManager.default.fileExists(atPath: $0) },
        isExecutable: (String) -> Bool = { FileManager.default.isExecutableFile(atPath: $0) }
    ) -> CliCommand? {
        let nodePath = resolveNodeBinary(
            environment: environment,
            isExecutable: isExecutable
        )

        // 1. Explicit --cli-path
        if let explicitPath = nonEmptyTrimmed(explicitPath) {
            return wrapCandidatePath(explicitPath, nodePath: nodePath, isExecutable: isExecutable)
        }

        // 2. ETA_BAR_CLI environment variable
        if let envCli = nonEmptyTrimmed(environment["ETA_BAR_CLI"]) {
            return wrapCandidatePath(envCli, nodePath: nodePath, isExecutable: isExecutable)
        }

        // 3. Bundled core/src/cli.mjs inside macOS .app Resources
        var bundledCandidates: [String] = []
        if let resourceURL {
            bundledCandidates.append(
                resourceURL
                    .appendingPathComponent("core/src/cli.mjs", isDirectory: false)
                    .standardizedFileURL.path
            )
        }
        if let executableURL {
            bundledCandidates.append(
                executableURL
                    .deletingLastPathComponent()
                    .deletingLastPathComponent()
                    .appendingPathComponent("Resources/core/src/cli.mjs", isDirectory: false)
                    .standardizedFileURL.path
            )
        }
        for path in bundledCandidates where fileExists(path) {
            return wrapCandidatePath(path, nodePath: nodePath, isExecutable: isExecutable)
        }

        // 4. `eta-bar` binary on PATH
        for dir in pathSearchDirectories(environment: environment) {
            let candidate = URL(fileURLWithPath: dir).appendingPathComponent("eta-bar").path
            if isExecutable(candidate) {
                return CliCommand(executablePath: candidate)
            }
        }

        // 5. Dev-only sibling `core/src/cli.mjs` climb (disabled by default in production).
        guard allowDevSourceFallback else {
            return nil
        }

        var roots: [URL] = []
        if let executableURL {
            roots.append(executableURL.deletingLastPathComponent())
        }
        roots.append(URL(fileURLWithPath: currentDirectory, isDirectory: true))

        for root in roots {
            var cursor = root.standardizedFileURL
            for _ in 0..<6 {
                let candidates = [
                    cursor.appendingPathComponent("core/src/cli.mjs").path,
                    cursor.appendingPathComponent("../core/src/cli.mjs").standardizedFileURL.path,
                ]
                for path in candidates where fileExists(path) {
                    return wrapCandidatePath(path, nodePath: nodePath, isExecutable: isExecutable)
                }
                let parent = cursor.deletingLastPathComponent()
                if parent.path == cursor.path { break }
                cursor = parent
            }
        }

        return nil
    }

    public static func resolveNodeBinary(
        environment: [String: String] = ProcessInfo.processInfo.environment,
        isExecutable: (String) -> Bool = { FileManager.default.isExecutableFile(atPath: $0) }
    ) -> String {
        for dir in pathSearchDirectories(environment: environment) {
            let candidate = URL(fileURLWithPath: dir).appendingPathComponent("node").path
            if isExecutable(candidate) {
                return candidate
            }
        }
        let standardPaths = [
            "/opt/homebrew/bin/node",
            "/usr/local/bin/node",
            "/usr/bin/node",
        ]
        for path in standardPaths where isExecutable(path) {
            return path
        }
        // Login items can start without the user's shell PATH.
        let home = environment["HOME"] ?? FileManager.default.homeDirectoryForCurrentUser.path
        let localNode = URL(fileURLWithPath: home).appendingPathComponent(".local/bin/node").path
        if isExecutable(localNode) { return localNode }
        return "/usr/bin/env"
    }

    private static func wrapCandidatePath(
        _ rawPath: String,
        nodePath: String,
        isExecutable: (String) -> Bool
    ) -> CliCommand {
        let expanded = (rawPath as NSString).expandingTildeInPath
        if expanded.hasSuffix(".mjs") || expanded.hasSuffix(".js") {
            if nodePath == "/usr/bin/env" {
                return CliCommand(executablePath: "/usr/bin/env", baseArguments: ["node", expanded])
            }
            return CliCommand(executablePath: nodePath, baseArguments: [expanded])
        }
        if isExecutable(expanded) {
            return CliCommand(executablePath: expanded)
        }
        if nodePath == "/usr/bin/env" {
            return CliCommand(executablePath: "/usr/bin/env", baseArguments: ["node", expanded])
        }
        return CliCommand(executablePath: nodePath, baseArguments: [expanded])
    }

    private static func pathSearchDirectories(environment: [String: String]) -> [String] {
        var dirs = (environment["PATH"] ?? "")
            .split(separator: ":")
            .map(String.init)
            .filter { !$0.isEmpty }
        // GUI-launched macOS apps often inherit a minimal PATH without Homebrew.
        for fallback in ["/opt/homebrew/bin", "/usr/local/bin"] where !dirs.contains(fallback) {
            dirs.append(fallback)
        }
        return dirs
    }

    private static func nonEmptyTrimmed(_ value: String?) -> String? {
        guard let value else { return nil }
        let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? nil : trimmed
    }
}
