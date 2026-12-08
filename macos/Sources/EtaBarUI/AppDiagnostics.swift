import AppKit
import EtaBarCore
import Foundation

public enum McpClientTarget: String, CaseIterable, Identifiable, Sendable {
    case claudeCode
    case codexCli
    case cursor
    case genericJson

    public var id: String { rawValue }

    public var shortLabel: String {
        switch self {
        case .claudeCode: return "Claude Code"
        case .codexCli: return "Codex CLI"
        case .cursor: return "Cursor"
        case .genericJson: return "JSON"
        }
    }
}

public struct McpConfigSnippet: Equatable, Sendable {
    public let title: String
    public let instruction: String
    public let code: String
}

/// Read-only runtime diagnostics and open-source MCP configuration snippets for the Settings window.
/// Never stores or exposes personal usernames or home directory names.
public struct IntegrationDiagnostics: Equatable, Sendable {
    public let cliDetected: Bool
    public let cliCommandSummary: String
    public let nodePathSummary: String
    public let t3DataDirSummary: String
    public let t3SqliteDetected: Bool
    public let t3EnvironmentIdDetected: Bool
    public let t3DeepLinkRegistered: Bool

    public var t3SummaryText: String {
        t3SummaryText(in: .english)
    }

    public func t3SummaryText(in language: ResolvedLanguage) -> String {
        if t3SqliteDetected {
            switch (t3DeepLinkRegistered, language) {
            case (true, .english):
                return "Read-only statev2.sqlite connected · Deep link ready"
            case (true, .simplifiedChinese):
                return "已连接只读 statev2.sqlite · 深链接跳转就绪"
            case (false, .english):
                return "Read-only statev2.sqlite connected"
            case (false, .simplifiedChinese):
                return "已连接只读 statev2.sqlite"
            }
        }
        return language == .simplifiedChinese
            ? "未检测到 T3 Code（仍可单独接收 MCP 进度上报）"
            : "Not detected (MCP telemetry works standalone)"
    }

    public func cliCommandSummary(in language: ResolvedLanguage) -> String {
        guard language == .simplifiedChinese else { return cliCommandSummary }
        if cliCommandSummary == "Bundled core/src/cli.mjs" {
            return "应用内置 core/src/cli.mjs"
        }
        if !cliDetected {
            return "未找到核心 CLI（请安装 core CLI 或打包版 eta-bar.app）"
        }
        return cliCommandSummary
    }

    @MainActor
    public static func capture(
        cliPathOverride: String? = nil,
        bundle: Bundle = .main,
        fileManager: FileManager = .default
    ) -> IntegrationDiagnostics {
        let resolvedCli = CliDiscovery.resolve(
            explicitPath: cliPathOverride,
            executableURL: bundle.executableURL,
            resourceURL: bundle.resourceURL
        )
        let nodePath = CliDiscovery.resolveNodeBinary()

        let cliSummary: String
        if let resolvedCli {
            let cliTarget = resolvedCli.baseArguments.first ?? resolvedCli.executablePath
            if cliTarget.hasSuffix(".app/Contents/Resources/core/src/cli.mjs") {
                cliSummary = "Bundled core/src/cli.mjs"
            } else {
                cliSummary = abbreviateHome(cliTarget)
            }
        } else {
            cliSummary = "Not found (install core CLI or bundle eta-bar.app)"
        }

        let dataDir = TaskFocusAction.resolveT3DataDirectory()
        let sqlitePath = dataDir.appendingPathComponent("statev2.sqlite", isDirectory: false).path
        let envId = TaskFocusAction.readT3EnvironmentId(dataDirectory: dataDir)
        let deepLinkRegistered: Bool = {
            guard let probe = URL(string: "t3code://threads/env/thread") else { return false }
            return NSWorkspace.shared.urlForApplication(toOpen: probe) != nil
        }()

        return IntegrationDiagnostics(
            cliDetected: resolvedCli != nil,
            cliCommandSummary: cliSummary,
            nodePathSummary: abbreviateHome(nodePath),
            t3DataDirSummary: abbreviateHome(dataDir.path),
            t3SqliteDetected: fileManager.fileExists(atPath: sqlitePath),
            t3EnvironmentIdDetected: envId != nil,
            t3DeepLinkRegistered: deepLinkRegistered
        )
    }

    public static func snippet(
        for target: McpClientTarget,
        resolvedCommand: CliCommand? = nil,
        language: ResolvedLanguage = .english
    ) -> McpConfigSnippet {
        let (cmd, args) = mcpLaunchTuple(from: resolvedCommand)
        let isZh = language == .simplifiedChinese

        switch target {
        case .claudeCode:
            let joined = ([cmd] + args).map(shellQuoteIfNeeded).joined(separator: " ")
            return McpConfigSnippet(
                title: "Claude Code CLI",
                instruction: isZh
                    ? "在终端运行一次即可注册 stdio 进度上报 MCP 服务："
                    : "Run once in Terminal to register the stdio progress MCP server:",
                code: "claude mcp add --transport stdio eta-bar -- \(joined)"
            )

        case .codexCli:
            let argsToml = args.map { "\"\(escapeTomlBasicString($0))\"" }.joined(separator: ", ")
            return McpConfigSnippet(
                title: "Codex CLI (~/.codex/config.toml)",
                instruction: isZh ? "添加至 ~/.codex/config.toml：" : "Add to ~/.codex/config.toml:",
                code: """
                [mcp_servers.eta-bar]
                command = "\(escapeTomlBasicString(cmd))"
                args = [\(argsToml)]
                """
            )

        case .cursor:
            let payload: [String: Any] = [
                "mcpServers": [
                    "eta-bar": [
                        "command": cmd,
                        "args": args,
                    ]
                ]
            ]
            return McpConfigSnippet(
                title: "Cursor (~/.cursor/mcp.json)",
                instruction: isZh ? "添加至 ~/.cursor/mcp.json 的 mcpServers：" : "Add under mcpServers in ~/.cursor/mcp.json:",
                code: serializeJsonSnippet(payload)
            )

        case .genericJson:
            let payload: [String: Any] = [
                "command": cmd,
                "args": args,
            ]
            return McpConfigSnippet(
                title: isZh ? "通用 Stdio MCP JSON 配置" : "Generic Stdio MCP JSON",
                instruction: isZh
                    ? "复制粘贴到任意支持 stdio MCP 的智能体客户端配置："
                    : "Paste into any MCP-compatible agent client configuration:",
                code: serializeJsonSnippet(payload)
            )
        }
    }

    private static func mcpLaunchTuple(from resolved: CliCommand?) -> (String, [String]) {
        if let resolved {
            return (resolved.executablePath, resolved.baseArguments + ["mcp"])
        }
        return ("npx", ["-y", "eta-bar-core", "mcp"])
    }

    public static func abbreviateHome(
        _ path: String,
        homeDirectory: String = NSHomeDirectory()
    ) -> String {
        guard !homeDirectory.isEmpty else { return path }
        let normalizedHome = homeDirectory.hasSuffix("/") ? String(homeDirectory.dropLast()) : homeDirectory
        if path == normalizedHome {
            return "~"
        }
        if path.hasPrefix(normalizedHome + "/") {
            return "~" + path.dropFirst(normalizedHome.count)
        }
        return path
    }

    private static let posixShellMetacharacters = CharacterSet(charactersIn: "$`\"'\\;&|<>()*?[]{}#~!=")

    public static func shellQuoteIfNeeded(_ token: String) -> String {
        if token.isEmpty {
            return "''"
        }
        let needsQuoting = token.unicodeScalars.contains { scalar in
            scalar.value < 0x20
                || scalar.value == 0x7F
                || CharacterSet.whitespacesAndNewlines.contains(scalar)
                || posixShellMetacharacters.contains(scalar)
        }
        guard needsQuoting else {
            return token
        }
        let escaped = token.replacingOccurrences(of: "'", with: "'\\''")
        return "'\(escaped)'"
    }

    public static func escapeTomlBasicString(_ value: String) -> String {
        var result = ""
        result.reserveCapacity(value.count)
        for scalar in value.unicodeScalars {
            switch scalar.value {
            case 0x5C: // Backslash
                result += "\\\\"
            case 0x22: // Double quote
                result += "\\\""
            case 0x08: // Backspace
                result += "\\b"
            case 0x09: // Horizontal tab
                result += "\\t"
            case 0x0A: // Line feed
                result += "\\n"
            case 0x0C: // Form feed
                result += "\\f"
            case 0x0D: // Carriage return
                result += "\\r"
            case 0x00..<0x20, 0x7F:
                result += String(format: "\\u%04X", scalar.value)
            default:
                result.unicodeScalars.append(scalar)
            }
        }
        return result
    }

    private static func serializeJsonSnippet(_ object: [String: Any]) -> String {
        guard JSONSerialization.isValidJSONObject(object),
              let data = try? JSONSerialization.data(
                  withJSONObject: object,
                  options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
              ),
              let json = String(data: data, encoding: .utf8) else {
            return "{}"
        }
        return json
    }
}
