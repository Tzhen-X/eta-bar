import EtaBarCore
import EtaBarUI
import Foundation
import Testing

@Suite("CLI Discovery, Launch Flags & NDJSON Watch Streaming")
struct CliDiscoveryAndWatchTests {
    @Test("Parses CLI launch flags cleanly")
    func parsesLaunchFlags() {
        let config = LaunchConfiguration.parse(arguments: [
            "--demo-scenario", "notch",
            "--interval-ms", "1500",
            "--placement", "notch",
            "--compact",
            "--cli-path", "/usr/local/bin/eta-bar",
        ])

        #expect(config.demoMode == true)
        #expect(config.demoScenario == .notch)
        #expect(config.intervalMs == 1500)
        #expect(config.initialPlacement == .topNotch)
        #expect(config.startCompact == true)
        #expect(config.cliPath == "/usr/local/bin/eta-bar")
    }

    @Test("Resolves CLI by precedence: --cli-path > ETA_BAR_CLI > bundled > PATH (and dev fallback only when opted in)")
    func resolvesCliPrecedence() {
        let explicit = CliDiscovery.resolve(
            explicitPath: "/opt/tools/eta-bar",
            environment: ["ETA_BAR_CLI": "/env/eta-bar"],
            currentDirectory: "/workspace/eta-bar/macos",
            executableURL: nil,
            fileExists: { _ in true },
            isExecutable: { $0 == "/opt/tools/eta-bar" || $0 == "/opt/homebrew/bin/node" }
        )
        #expect(explicit == CliCommand(executablePath: "/opt/tools/eta-bar"))

        let fromEnv = CliDiscovery.resolve(
            explicitPath: nil,
            environment: ["ETA_BAR_CLI": "/workspace/eta-bar/core/src/cli.mjs"],
            currentDirectory: "/workspace/eta-bar/macos",
            executableURL: nil,
            fileExists: { _ in true },
            isExecutable: { $0 == "/opt/homebrew/bin/node" }
        )
        #expect(fromEnv == CliCommand(
            executablePath: "/opt/homebrew/bin/node",
            baseArguments: ["/workspace/eta-bar/core/src/cli.mjs"]
        ))

        // Production default (allowDevSourceFallback == false) must NOT climb currentDirectory or executable ancestors.
        let blockedByDefault = CliDiscovery.resolve(
            explicitPath: nil,
            environment: ["PATH": "/usr/bin:/bin"],
            currentDirectory: "/workspace/eta-bar/macos",
            executableURL: URL(fileURLWithPath: "/workspace/eta-bar/macos/.build/debug/EtaBarApp"),
            fileExists: { $0 == "/workspace/eta-bar/core/src/cli.mjs" },
            isExecutable: { $0 == "/usr/local/bin/node" }
        )
        #expect(blockedByDefault == nil)

        // PATH `eta-bar` still resolves when allowDevSourceFallback == false, even if cwd has planted core/src/cli.mjs.
        let fromPath = CliDiscovery.resolve(
            explicitPath: nil,
            environment: ["PATH": "/usr/local/bin:/usr/bin"],
            currentDirectory: "/workspace/eta-bar/macos",
            executableURL: nil,
            fileExists: { $0 == "/workspace/eta-bar/core/src/cli.mjs" },
            isExecutable: { $0 == "/usr/local/bin/eta-bar" }
        )
        #expect(fromPath == CliCommand(executablePath: "/usr/local/bin/eta-bar"))

        let fromSibling = CliDiscovery.resolve(
            explicitPath: nil,
            environment: ["PATH": "/usr/bin:/bin"],
            currentDirectory: "/workspace/eta-bar/macos",
            executableURL: nil,
            allowDevSourceFallback: true,
            fileExists: { $0 == "/workspace/eta-bar/core/src/cli.mjs" },
            isExecutable: { $0 == "/usr/local/bin/node" }
        )
        #expect(fromSibling == CliCommand(
            executablePath: "/usr/local/bin/node",
            baseArguments: ["/workspace/eta-bar/core/src/cli.mjs"]
        ))

        // Executable-adjacent `core/src/cli.mjs` takes precedence over unrelated cwd when dev fallback is enabled.
        let exeWinsOverCwd = CliDiscovery.resolve(
            explicitPath: nil,
            environment: ["PATH": "/usr/bin:/bin"],
            currentDirectory: "/other/project/macos",
            executableURL: URL(fileURLWithPath: "/workspace/eta-bar/macos/.build/debug/EtaBarApp"),
            allowDevSourceFallback: true,
            fileExists: { $0 == "/other/project/core/src/cli.mjs" || $0 == "/workspace/eta-bar/core/src/cli.mjs" },
            isExecutable: { $0 == "/usr/local/bin/node" }
        )
        #expect(exeWinsOverCwd == CliCommand(
            executablePath: "/usr/local/bin/node",
            baseArguments: ["/workspace/eta-bar/core/src/cli.mjs"]
        ))
    }

    @Test("NDJSONLineBuffer splits partial and multi-line chunks accurately")
    func ndjsonLineBufferHandlesFragmentedChunks() {
        var buffer = NDJSONLineBuffer()
        let part1 = Data("{\"schemaVersion\":1,\"gene".utf8)
        let part2 = Data("ratedAt\":\"2026-12-06T00:00:00Z\",\"tasks\":[]}\n{\"schemaVersion\":1}\n".utf8)

        #expect(buffer.append(part1).isEmpty)
        let lines = buffer.append(part2)
        #expect(lines.count == 2)
        #expect(String(data: lines[0], encoding: .utf8) == "{\"schemaVersion\":1,\"generatedAt\":\"2026-12-06T00:00:00Z\",\"tasks\":[]}")
        #expect(String(data: lines[1], encoding: .utf8) == "{\"schemaVersion\":1}")
    }

    @Test("SnapshotWatchClient streams live snapshots from sibling core/src/cli.mjs and terminates cleanly")
    func liveWatchAndSingleSnapshotAgainstCoreCli() async throws {
        // Resolve the real sibling `../core/src/cli.mjs` relative to package cwd (`macos/`).
        let cwd = FileManager.default.currentDirectoryPath
        guard let command = CliDiscovery.resolve(currentDirectory: cwd, allowDevSourceFallback: true) else {
            Issue.record("Expected sibling core/src/cli.mjs to be discoverable from \(cwd)")
            return
        }

        // Isolate ETA_BAR_HOME and T3_DATA_DIR to a temporary directory so tests never read live host state.
        let tempRoot = FileManager.default.temporaryDirectory
            .appendingPathComponent("eta-bar-swift-test-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: tempRoot, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: tempRoot) }

        var env = ProcessInfo.processInfo.environment
        env["ETA_BAR_HOME"] = tempRoot.path
        env["T3_DATA_DIR"] = tempRoot.appendingPathComponent("nonexistent-t3").path

        let client = SnapshotWatchClient(command: command, intervalMs: 250, environment: env)

        // 1. Verify single `snapshot --json` fallback path.
        let single = try await client.fetchSingleSnapshot()
        #expect(single.schemaVersion == 1)
        #expect(single.tasks.isEmpty)

        // 2. Verify live `watch` NDJSON stream delivers first snapshot and stops cleanly.
        var received: EtaSnapshot?
        for await snapshot in client.snapshots() {
            received = snapshot
            client.stop()
            break
        }
        #expect(received?.schemaVersion == 1)
    }

    @Test("SnapshotWatchClient drains heavy stderr without deadlock and captures trailing frame on watch exit")
    func handlesHeavyStderrAndTrailingWatchFrame() async throws {
        let tempRoot = FileManager.default.temporaryDirectory
            .appendingPathComponent("eta-bar-stderr-test-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: tempRoot, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: tempRoot) }

        let scriptURL = tempRoot.appendingPathComponent("mock-cli.mjs")
        let script = """
        import fs from "node:fs";
        const sub = process.argv[2];
        fs.writeSync(2, "E".repeat(180000));
        const frame = JSON.stringify({
          schemaVersion: 1,
          generatedAt: "2026-12-06T08:00:00.000Z",
          tasks: [{
            id: sub === "watch" ? "t-watch" : "t-snap",
            source: "mcp",
            title: "pipe-check",
            agent: "codex",
            status: "working",
            percent: 50,
            percentSource: "mcp",
            stage: null,
            eta: { label: "~1-3m", minMinutes: 1, maxMinutes: 3, confidence: "medium", scopeExpanded: false },
            stalled: false,
            stalledForMs: 0,
            elapsedMs: 10000,
            startedAt: "2026-12-06T07:59:50.000Z",
            updatedAt: "2026-12-06T08:00:00.000Z",
            needsAttention: false,
            seenByUser: null,
            subagents: [],
            planSteps: [],
            cwd: null,
            threadId: null
          }]
        });
        fs.writeSync(1, sub === "watch" ? frame : frame + "\\n");
        """
        try script.write(to: scriptURL, atomically: true, encoding: .utf8)

        let nodeBin = CliDiscovery.resolveNodeBinary()
        let cmd = CliCommand(executablePath: nodeBin, baseArguments: [scriptURL.path])
        let client = SnapshotWatchClient(command: cmd, intervalMs: 250)
        defer { client.stop() }

        let single = try await client.fetchSingleSnapshot()
        #expect(single.tasks.first?.id == "t-snap")

        var watchFrame: EtaSnapshot?
        for await snap in client.snapshots() {
            watchFrame = snap
            client.stop()
            break
        }
        #expect(watchFrame?.tasks.first?.id == "t-watch")
    }

    @Test("TaskFocusAction builds encoded T3 Code deep links and loopback web URLs from runtime metadata")
    @MainActor
    func t3DeepLinkAndWebUrlResolution() throws {
        let tempRoot = FileManager.default.temporaryDirectory
            .appendingPathComponent("eta-bar-t3-focus-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: tempRoot, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: tempRoot) }

        let customData = tempRoot.appendingPathComponent("custom-data", isDirectory: true)
        try FileManager.default.createDirectory(at: customData, withIntermediateDirectories: true)
        try "env-uuid-123\n".write(
            to: customData.appendingPathComponent("environment-id"),
            atomically: true,
            encoding: .utf8
        )
        try "{\"origin\":\"http://127.0.0.1:3773\"}\n".write(
            to: customData.appendingPathComponent("server-runtime.json"),
            atomically: true,
            encoding: .utf8
        )

        #expect(TaskFocusAction.resolveT3DataDirectory(
            environment: ["T3_DATA_DIR": customData.path],
            homeDirectory: tempRoot
        ) == customData)
        #expect(TaskFocusAction.resolveT3DataDirectory(
            environment: ["T3CODE_HOME": tempRoot.appendingPathComponent("t3home").path],
            homeDirectory: tempRoot
        ) == tempRoot.appendingPathComponent("t3home/userdata", isDirectory: true))

        let envId = try #require(TaskFocusAction.readT3EnvironmentId(dataDirectory: customData))
        let origin = try #require(TaskFocusAction.readT3LoopbackOrigin(dataDirectory: customData))
        #expect(envId == "env-uuid-123")
        #expect(origin.absoluteString == "http://127.0.0.1:3773")

        let deepLink = try #require(TaskFocusAction.buildT3ThreadDeepLink(
            threadId: "mcp:launch:abc123",
            environmentId: envId
        ))
        #expect(deepLink.absoluteString == "t3code://threads/env-uuid-123/mcp%3Alaunch%3Aabc123")

        let webURL = try #require(TaskFocusAction.buildT3WebThreadURL(
            threadId: "thread-uuid-99",
            environmentId: envId,
            origin: origin
        ))
        #expect(webURL.absoluteString == "http://127.0.0.1:3773/env-uuid-123/thread-uuid-99")

        // Non-loopback origin must be rejected.
        try "{\"origin\":\"https://example.com:3773\"}\n".write(
            to: customData.appendingPathComponent("server-runtime.json"),
            atomically: true,
            encoding: .utf8
        )
        #expect(TaskFocusAction.readT3LoopbackOrigin(dataDirectory: customData) == nil)
    }

    @Test("Resolves bundled app Resources/core/src/cli.mjs ahead of PATH and passes --stall-ms")
    func bundledCliDiscoveryAndStallFlagForwarding() async throws {
        let bundledCli = "/Applications/eta-bar.app/Contents/Resources/core/src/cli.mjs"
        let resolved = CliDiscovery.resolve(
            explicitPath: nil,
            environment: ["PATH": "/usr/local/bin:/usr/bin"],
            currentDirectory: "/tmp/unrelated",
            executableURL: URL(fileURLWithPath: "/Applications/eta-bar.app/Contents/MacOS/EtaBarApp"),
            resourceURL: URL(fileURLWithPath: "/Applications/eta-bar.app/Contents/Resources", isDirectory: true),
            fileExists: { $0 == bundledCli },
            isExecutable: { $0 == "/usr/local/bin/eta-bar" || $0 == "/opt/homebrew/bin/node" }
        )
        #expect(resolved == CliCommand(
            executablePath: "/opt/homebrew/bin/node",
            baseArguments: [bundledCli]
        ))

        let tempRoot = FileManager.default.temporaryDirectory
            .appendingPathComponent("eta-bar-stall-arg-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: tempRoot, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: tempRoot) }

        let mockScript = tempRoot.appendingPathComponent("capture-args.mjs")
        let script = """
        import fs from "node:fs";
        const idx = process.argv.indexOf("--stall-ms");
        const stallVal = idx >= 0 ? process.argv[idx + 1] : "missing";
        const payload = JSON.stringify({
          schemaVersion: 1,
          generatedAt: "2026-12-06T08:00:00.000Z",
          tasks: [{
            id: "stall-arg-check",
            source: "mcp",
            title: stallVal,
            agent: "codex",
            status: "working",
            percent: 25,
            percentSource: "mcp",
            stage: null,
            eta: { label: "~1-3m", minMinutes: 1, maxMinutes: 3, confidence: "medium", scopeExpanded: false },
            stalled: false,
            stalledForMs: 0,
            elapsedMs: 1000,
            startedAt: "2026-12-06T07:59:59.000Z",
            updatedAt: "2026-12-06T08:00:00.000Z",
            needsAttention: false,
            seenByUser: null,
            subagents: [],
            planSteps: [],
            cwd: null,
            threadId: null
          }]
        });
        fs.writeSync(1, payload + "\\n");
        """
        try script.write(to: mockScript, atomically: true, encoding: .utf8)

        let cmd = CliCommand(executablePath: CliDiscovery.resolveNodeBinary(), baseArguments: [mockScript.path])
        let client = SnapshotWatchClient(command: cmd, intervalMs: 250, stallThresholdMs: 300_000)
        defer { client.stop() }

        let single = try await client.fetchSingleSnapshot()
        #expect(single.tasks.first?.title == "300000")

        var watched: EtaSnapshot?
        for await frame in client.snapshots() {
            watched = frame
            client.stop()
            break
        }
        #expect(watched?.tasks.first?.title == "300000")
    }

    @Test("Login item finds user-local Node without shell PATH")
    func loginNode() {
        let binary = CliDiscovery.resolveNodeBinary(
            environment: ["PATH": "/usr/bin:/bin", "HOME": "/mock-home"],
            isExecutable: { $0 == "/mock-home/.local/bin/node" }
        )
        #expect(binary == "/mock-home/.local/bin/node")
    }

    @Test("Immediate snapshot failures allow repeated retries", .timeLimit(.minutes(1)))
    func fastExit() async throws {
        let client = SnapshotWatchClient(command: CliCommand(executablePath: "/usr/bin/false"))
        defer { client.stop() }
        for _ in 0..<20 {
            do {
                _ = try await client.fetchSingleSnapshot()
                Issue.record("Expected command failure")
            } catch SnapshotClientError.commandFailed { }
        }
    }

    @Test("IntegrationDiagnostics produces open-source clean MCP snippets and home abbreviations")
    func diagnosticsAndMcpSnippets() {
        #expect(IntegrationDiagnostics.abbreviateHome("/tmp/mock-home/Projects/eta-bar", homeDirectory: "/tmp/mock-home") == "~/Projects/eta-bar")

        let customBundledCmd = CliCommand(
            executablePath: "/opt/homebrew/bin/node",
            baseArguments: ["/opt/builds/dist/eta-bar.app/Contents/Resources/core/src/cli.mjs"]
        )
        let claude = IntegrationDiagnostics.snippet(for: .claudeCode, resolvedCommand: customBundledCmd)
        #expect(claude.code.contains("claude mcp add --transport stdio eta-bar -- /opt/homebrew/bin/node /opt/builds/dist/eta-bar.app/Contents/Resources/core/src/cli.mjs mcp"))

        let directBinary = CliCommand(executablePath: "/usr/local/bin/eta-bar")
        let jsonSnippet = IntegrationDiagnostics.snippet(for: .genericJson, resolvedCommand: directBinary)
        let parsedJson = (try? JSONSerialization.jsonObject(with: Data(jsonSnippet.code.utf8))) as? [String: Any]
        #expect(parsedJson?["command"] as? String == "/usr/local/bin/eta-bar")
        #expect(parsedJson?["args"] as? [String] == ["mcp"])

        let codexFallback = IntegrationDiagnostics.snippet(for: .codexCli, resolvedCommand: nil)
        #expect(codexFallback.code.contains("command = \"npx\""))
        #expect(codexFallback.code.contains("\"-y\", \"eta-bar-core\", \"mcp\""))

        let cursor = IntegrationDiagnostics.snippet(for: .cursor, resolvedCommand: nil)
        #expect(cursor.code.contains("\"mcpServers\""))
        #expect(cursor.code.contains("\"eta-bar\""))

        let zhClaude = IntegrationDiagnostics.snippet(for: .claudeCode, resolvedCommand: customBundledCmd, language: .simplifiedChinese)
        #expect(zhClaude.instruction.contains("终端"))
        #expect(zhClaude.code == claude.code)

        let zhJson = IntegrationDiagnostics.snippet(for: .genericJson, resolvedCommand: directBinary, language: .simplifiedChinese)
        #expect(zhJson.title.contains("通用"))
        #expect(zhJson.code == jsonSnippet.code)
    }
}
