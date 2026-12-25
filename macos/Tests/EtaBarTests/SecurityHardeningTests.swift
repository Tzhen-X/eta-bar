import EtaBarCore
import EtaBarUI
import Foundation
import Testing

@Suite("Pre-release Security & Hardening Regressions")
struct SecurityHardeningTests {
    // MARK: - H1: Safe local non-package directory validation before NSWorkspace.open

    @Test("H1: TaskFocusAction opens ordinary local directory once and rejects files, packages, symlinks-to-packages, ~user, and non-local volumes")
    @MainActor
    func taskFocusCwdValidationAndOpenerCount() throws {
        let fm = FileManager.default
        let tempRoot = fm.temporaryDirectory
            .appendingPathComponent("eta-bar-h1-\(UUID().uuidString)", isDirectory: true)
        try fm.createDirectory(at: tempRoot, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: tempRoot) }

        let homeDir = tempRoot.appendingPathComponent("mock-home", isDirectory: true)
        let homeSubdir = homeDir.appendingPathComponent("workspace", isDirectory: true)
        try fm.createDirectory(at: homeSubdir, withIntermediateDirectories: true)

        let ordinaryDir = tempRoot.appendingPathComponent("ordinary-dir", isDirectory: true)
        try fm.createDirectory(at: ordinaryDir, withIntermediateDirectories: true)

        let plainFile = tempRoot.appendingPathComponent("script.command", isDirectory: false)
        try "#!/bin/sh\nexit 0\n".write(to: plainFile, atomically: true, encoding: .utf8)

        let appBundle = tempRoot.appendingPathComponent("FakeApp.app", isDirectory: true)
        try fm.createDirectory(at: appBundle.appendingPathComponent("Contents", isDirectory: true), withIntermediateDirectories: true)

        let symlinkToBundle = tempRoot.appendingPathComponent("link-to-app", isDirectory: false)
        try fm.createSymbolicLink(at: symlinkToBundle, withDestinationURL: appBundle)

        let symlinkToDir = tempRoot.appendingPathComponent("link-to-dir", isDirectory: false)
        try fm.createSymbolicLink(at: symlinkToDir, withDestinationURL: ordinaryDir)

        func runOpen(
            cwd: String?,
            probe: (URL) -> DirectoryProbeResult? = TaskFocusAction.defaultDirectoryProbe
        ) -> (opened: Bool, openCount: Int, openedURLs: [URL]) {
            var openedURLs: [URL] = []
            let task = TaskSnapshot(
                id: "h1-check",
                source: .mcp,
                title: "cwd-check",
                agent: "unknown-agent",
                status: .working,
                cwd: cwd
            )
            let result = TaskFocusAction.open(
                task: task,
                homeDirectory: homeDir,
                directoryProbe: probe,
                openURL: { url in
                    openedURLs.append(url)
                    return true
                },
                canOpenURL: { _ in false },
                activateApp: { _ in false },
                launchApp: { _ in false }
            )
            return (result, openedURLs.count, openedURLs)
        }

        // Ordinary local directory invokes opener exactly once.
        let ordinaryResult = runOpen(cwd: ordinaryDir.path)
        #expect(ordinaryResult.opened == true)
        #expect(ordinaryResult.openCount == 1)
        #expect(ordinaryResult.openedURLs.first?.path == ordinaryDir.resolvingSymlinksInPath().path)

        // Current-user ~/... expands against current home and invokes opener once.
        let tildeCurrentResult = runOpen(cwd: "~/workspace")
        #expect(tildeCurrentResult.opened == true)
        #expect(tildeCurrentResult.openCount == 1)
        #expect(tildeCurrentResult.openedURLs.first?.path == homeSubdir.resolvingSymlinksInPath().path)

        // Symlink to an ordinary local directory resolves cleanly and invokes opener once.
        let symlinkDirResult = runOpen(cwd: symlinkToDir.path)
        #expect(symlinkDirResult.opened == true)
        #expect(symlinkDirResult.openCount == 1)
        #expect(symlinkDirResult.openedURLs.first?.path == ordinaryDir.resolvingSymlinksInPath().path)

        // Disallowed targets must invoke opener zero times.
        let rejectedCases: [String?] = [
            nil,
            "",
            "relative/path",
            "./ordinary-dir",
            "~otheruser/workspace",
            plainFile.path,
            appBundle.path,
            symlinkToBundle.path,
            tempRoot.appendingPathComponent("does-not-exist").path,
        ]
        for candidate in rejectedCases {
            let res = runOpen(cwd: candidate)
            #expect(res.opened == false)
            #expect(res.openCount == 0)
        }

        // Mocked non-local / network volume directory must invoke opener zero times.
        let nonLocalResult = runOpen(
            cwd: ordinaryDir.path,
            probe: { _ in DirectoryProbeResult(isDirectory: true, isPackage: false, volumeIsLocal: false) }
        )
        #expect(nonLocalResult.opened == false)
        #expect(nonLocalResult.openCount == 0)
    }

    // MARK: - M15: Structural loopback URL & path-segment validation

    @Test("M15: Rejects userinfo, query, fragment, extra path, and dot segments while accepting IPv4, localhost, and [::1]")
    @MainActor
    func loopbackOriginAndThreadUrlStructuralValidation() throws {
        let fm = FileManager.default
        let tempRoot = fm.temporaryDirectory
            .appendingPathComponent("eta-bar-m15-\(UUID().uuidString)", isDirectory: true)
        try fm.createDirectory(at: tempRoot, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: tempRoot) }

        let runtimeFile = tempRoot.appendingPathComponent("server-runtime.json")

        let validOrigins: [(input: String, expectedOrigin: String, expectedWeb: String)] = [
            ("http://127.0.0.1:3773", "http://127.0.0.1:3773", "http://127.0.0.1:3773/env-1/th%3A1"),
            ("https://localhost:8443/", "https://localhost:8443", "https://localhost:8443/env-1/th%3A1"),
            ("http://[::1]:3773", "http://[::1]:3773", "http://[::1]:3773/env-1/th%3A1"),
            ("https://[::1]/", "https://[::1]", "https://[::1]/env-1/th%3A1"),
        ]

        for entry in validOrigins {
            let jsonData = try JSONSerialization.data(withJSONObject: ["origin": entry.input])
            try jsonData.write(to: runtimeFile)

            let origin = try #require(TaskFocusAction.readT3LoopbackOrigin(dataDirectory: tempRoot))
            #expect(origin.absoluteString == entry.expectedOrigin)

            let webURL = try #require(TaskFocusAction.buildT3WebThreadURL(
                threadId: "th:1",
                environmentId: "env-1",
                origin: origin
            ))
            #expect(webURL.absoluteString == entry.expectedWeb)
        }

        let invalidOrigins = [
            "http://127.0.0.1@evil.tld",
            "http://user:pass@127.0.0.1:3773",
            "http://@localhost:3773",
            "http://127.0.0.1:3773?next=https://evil.tld",
            "http://127.0.0.1:3773?",
            "http://127.0.0.1:3773#frag",
            "http://127.0.0.1:3773#",
            "http://127.0.0.1:3773/extra",
            "http://127.0.0.1:3773/a/b",
            "http://127.0.0.1:3773//",
            "ftp://127.0.0.1:3773",
            "file:///tmp",
            "https://example.com:3773",
            "http://127.0.0.2:3773",
        ]

        for badOrigin in invalidOrigins {
            let jsonData = try JSONSerialization.data(withJSONObject: ["origin": badOrigin])
            try jsonData.write(to: runtimeFile)
            #expect(TaskFocusAction.readT3LoopbackOrigin(dataDirectory: tempRoot) == nil)

            if let rawURL = URL(string: badOrigin) {
                #expect(TaskFocusAction.buildT3WebThreadURL(
                    threadId: "thread-1",
                    environmentId: "env-1",
                    origin: rawURL
                ) == nil)
            }
        }

        let validOrigin = try #require(URL(string: "http://127.0.0.1:3773"))
        for badSegment in ["", "   ", ".", ".."] {
            #expect(TaskFocusAction.buildT3WebThreadURL(threadId: badSegment, environmentId: "env-1", origin: validOrigin) == nil)
            #expect(TaskFocusAction.buildT3WebThreadURL(threadId: "thread-1", environmentId: badSegment, origin: validOrigin) == nil)
            #expect(TaskFocusAction.buildT3ThreadDeepLink(threadId: badSegment, environmentId: "env-1") == nil)
            #expect(TaskFocusAction.buildT3ThreadDeepLink(threadId: "thread-1", environmentId: badSegment) == nil)
        }

        // Disallow non-t3code deep-link schemes.
        #expect(TaskFocusAction.buildT3ThreadDeepLink(threadId: "thread-1", environmentId: "env-1", scheme: "javascript") == nil)
    }

    // MARK: - H2: Production CLI discovery rejects cwd/ancestor tree planting

    @Test("H2: Planted core/src/cli.mjs in currentDirectory or ancestors is ignored by default")
    func cliDiscoveryRejectsPlantedWorkspaceTreeByDefault() throws {
        let fm = FileManager.default
        let tempRoot = fm.temporaryDirectory
            .appendingPathComponent("eta-bar-h2-\(UUID().uuidString)", isDirectory: true)
        try fm.createDirectory(at: tempRoot, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: tempRoot) }

        let projectRoot = tempRoot.appendingPathComponent("untrusted-project", isDirectory: true)
        let subCwd = projectRoot.appendingPathComponent("subdir/nested", isDirectory: true)
        let plantedCli = projectRoot.appendingPathComponent("core/src/cli.mjs", isDirectory: false)
        try fm.createDirectory(at: subCwd, withIntermediateDirectories: true)
        try fm.createDirectory(at: plantedCli.deletingLastPathComponent(), withIntermediateDirectories: true)
        try "console.log('planted');\n".write(to: plantedCli, atomically: true, encoding: .utf8)

        // Direct cwd or ancestor climb must return nil when allowDevSourceFallback is omitted (false).
        let resolvedDefault = CliDiscovery.resolve(
            explicitPath: nil,
            environment: ["PATH": "/usr/bin:/bin"],
            currentDirectory: subCwd.path,
            executableURL: subCwd.appendingPathComponent("EtaBarApp"),
            resourceURL: tempRoot.appendingPathComponent("NoSuchResources", isDirectory: true),
            isExecutable: { $0 == "/opt/homebrew/bin/node" || $0 == "/usr/local/bin/node" }
        )
        #expect(resolvedDefault == nil)

        // Bundled Resources/core/src/cli.mjs still resolves cleanly when present.
        let bundleRoot = tempRoot.appendingPathComponent("eta-bar.app/Contents", isDirectory: true)
        let bundledResources = bundleRoot.appendingPathComponent("Resources", isDirectory: true)
        let bundledCli = bundledResources.appendingPathComponent("core/src/cli.mjs", isDirectory: false)
        try fm.createDirectory(at: bundledCli.deletingLastPathComponent(), withIntermediateDirectories: true)
        try "console.log('bundled');\n".write(to: bundledCli, atomically: true, encoding: .utf8)

        let resolvedBundled = CliDiscovery.resolve(
            explicitPath: nil,
            environment: ["PATH": "/usr/bin:/bin"],
            currentDirectory: subCwd.path,
            executableURL: bundleRoot.appendingPathComponent("MacOS/EtaBarApp"),
            resourceURL: bundledResources,
            isExecutable: { $0 == "/opt/homebrew/bin/node" }
        )
        #expect(resolvedBundled == CliCommand(
            executablePath: "/opt/homebrew/bin/node",
            baseArguments: [bundledCli.standardizedFileURL.path]
        ))

        // Explicit --cli-path and PATH continue to resolve cleanly.
        let explicitCmd = CliDiscovery.resolve(
            explicitPath: "/opt/custom/bin/eta-bar",
            environment: ["PATH": "/usr/bin:/bin"],
            currentDirectory: subCwd.path,
            isExecutable: { $0 == "/opt/custom/bin/eta-bar" }
        )
        #expect(explicitCmd == CliCommand(executablePath: "/opt/custom/bin/eta-bar"))

        let pathBinDir = tempRoot.appendingPathComponent("bin", isDirectory: true)
        let pathEtaBar = pathBinDir.appendingPathComponent("eta-bar")
        try fm.createDirectory(at: pathBinDir, withIntermediateDirectories: true)
        try "#!/bin/sh\nexit 0\n".write(to: pathEtaBar, atomically: true, encoding: .utf8)
        try fm.setAttributes([.posixPermissions: 0o755], ofItemAtPath: pathEtaBar.path)

        let resolvedPath = CliDiscovery.resolve(
            explicitPath: nil,
            environment: ["PATH": pathBinDir.path],
            currentDirectory: subCwd.path,
            executableURL: nil,
            resourceURL: nil
        )
        #expect(resolvedPath == CliCommand(executablePath: pathEtaBar.path))
    }

    @Test("Remote tasks route all preferences with explicit environmentId and never fall through to local apps or cwd")
    @MainActor
    func remoteTaskFocusIsolation() throws {
        let fm = FileManager.default
        let fakeHome = fm.temporaryDirectory.appendingPathComponent("eta-bar-remote-focus-\(UUID().uuidString)", isDirectory: true)
        let t3Dir = fakeHome.appendingPathComponent(".t3/userdata", isDirectory: true)
        let localDir = fakeHome.appendingPathComponent("local-work", isDirectory: true)
        try fm.createDirectory(at: t3Dir, withIntermediateDirectories: true)
        try fm.createDirectory(at: localDir, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: fakeHome) }

        // Deliberately omit local `environment-id`, but provide loopback server runtime.
        try "{\"origin\":\"http://127.0.0.1:3773\"}".write(
            to: t3Dir.appendingPathComponent("server-runtime.json"),
            atomically: true,
            encoding: .utf8
        )

        let remoteTask = TaskSnapshot(
            id: "ext:remote-box:t3-1",
            source: .t3,
            title: "remote-task",
            agent: "codex",
            status: .working,
            cwd: localDir.path,
            threadId: "thread-remote-1",
            environmentId: "remote-env-1",
            environmentLabel: "remote-box",
            isRemote: true
        )

        // 1. Desktop / Auto uses remote environmentId even without local environment-id file.
        var openedURLs: [URL] = []
        var activatedApps: [[String]] = []
        let okDesktop = TaskFocusAction.open(
            task: remoteTask,
            preference: .desktopApp,
            homeDirectory: fakeHome,
            directoryProbe: { _ in DirectoryProbeResult(isDirectory: true, isPackage: false, volumeIsLocal: true) },
            openURL: { url in openedURLs.append(url); return true },
            canOpenURL: { _ in true },
            activateApp: { names in activatedApps.append(names); return true },
            launchApp: { _ in return true }
        )
        #expect(okDesktop == true)
        #expect(openedURLs.last?.absoluteString == "t3code://threads/remote-env-1/thread-remote-1")
        #expect(activatedApps.isEmpty)

        // 2. LocalWeb routes to loopback web URL with the remote environmentId.
        openedURLs.removeAll()
        let okWeb = TaskFocusAction.open(
            task: remoteTask,
            preference: .localWeb,
            homeDirectory: fakeHome,
            directoryProbe: { _ in DirectoryProbeResult(isDirectory: true, isPackage: false, volumeIsLocal: true) },
            openURL: { url in openedURLs.append(url); return true },
            canOpenURL: { _ in true },
            activateApp: { names in activatedApps.append(names); return true },
            launchApp: { _ in return true }
        )
        #expect(okWeb == true)
        #expect(openedURLs.last?.absoluteString == "http://127.0.0.1:3773/remote-env-1/thread-remote-1")
        #expect(activatedApps.isEmpty)

        // 3. When remote jump fails, never activate local apps or open local cwd.
        openedURLs.removeAll()
        let failedRemote = TaskFocusAction.open(
            task: remoteTask,
            preference: .desktopApp,
            homeDirectory: fakeHome,
            directoryProbe: { _ in DirectoryProbeResult(isDirectory: true, isPackage: false, volumeIsLocal: true) },
            openURL: { url in openedURLs.append(url); return false },
            canOpenURL: { _ in false },
            activateApp: { names in activatedApps.append(names); return true },
            launchApp: { _ in return true }
        )
        #expect(failedRemote == false)
        #expect(openedURLs.isEmpty)
        #expect(activatedApps.isEmpty)

        // 4. Remote task missing environmentId returns false even when local environment-id exists.
        try "local-env-99".write(
            to: t3Dir.appendingPathComponent("environment-id"),
            atomically: true,
            encoding: .utf8
        )
        let missingEnvRemote = TaskSnapshot(
            id: "ext:remote-box:t3-2",
            source: .t3,
            title: "remote-no-env",
            agent: "codex",
            status: .working,
            cwd: localDir.path,
            threadId: "thread-remote-2",
            environmentId: nil,
            environmentLabel: "remote-box",
            isRemote: true
        )
        let blocked = TaskFocusAction.open(
            task: missingEnvRemote,
            preference: .auto,
            homeDirectory: fakeHome,
            directoryProbe: { _ in DirectoryProbeResult(isDirectory: true, isPackage: false, volumeIsLocal: true) },
            openURL: { url in openedURLs.append(url); return true },
            canOpenURL: { _ in true },
            activateApp: { names in activatedApps.append(names); return true },
            launchApp: { _ in return true }
        )
        #expect(blocked == false)
        #expect(openedURLs.isEmpty)
        #expect(activatedApps.isEmpty)
    }

    // MARK: - M13 & M14: Shell POSIX single-quoting, JSONSerialization, and TOML escaping

    @Test("M13 & M14: Shell quoting, JSON snippets, and TOML basic strings round-trip special characters safely")
    func shellJsonAndTomlRoundTrips() throws {
        let trickyTokens = [
            "",
            "plain/path-1.0_test",
            "space here",
            "single'quote",
            "double\"quote",
            "back\\slash",
            "$(id)",
            "`uname -a`",
            "a;b&c|d<e>f(g)h*i?j[k]l{m}n#o~p!q=r",
            "line1\nline2\r\t\u{0008}\u{000C}\u{001B}\u{007F}",
            "/tmp/目录/eta-bar 🚀",
        ]

        // 1. POSIX shell round-trip via /bin/sh for every tricky token.
        for token in trickyTokens {
            let quoted = IntegrationDiagnostics.shellQuoteIfNeeded(token)
            if token.isEmpty {
                #expect(quoted == "''")
            }

            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/bin/sh")
            process.arguments = ["-c", "printf '%s' \(quoted)"]
            let outPipe = Pipe()
            process.standardOutput = outPipe
            try process.run()
            let outputData = outPipe.fileHandleForReading.readDataToEndOfFile()
            process.waitUntilExit()
            #expect(process.terminationStatus == 0)
            #expect(String(data: outputData, encoding: .utf8) == token)
        }

        // 2. JSON snippets (Cursor & Generic JSON) round-trip via JSONSerialization.
        let evilCommand = "/tmp/dir \"$(id)\"`echo`/a\\b\n\t\u{0008}\u{000C}\r\u{001B}\u{007F}/节点"
        let evilArgs = trickyTokens
        let cmd = CliCommand(executablePath: evilCommand, baseArguments: evilArgs)

        let genericSnippet = IntegrationDiagnostics.snippet(for: .genericJson, resolvedCommand: cmd)
        let genericObj = try #require(
            try JSONSerialization.jsonObject(with: Data(genericSnippet.code.utf8)) as? [String: Any]
        )
        #expect(genericObj["command"] as? String == evilCommand)
        #expect(genericObj["args"] as? [String] == evilArgs + ["mcp"])

        let cursorSnippet = IntegrationDiagnostics.snippet(for: .cursor, resolvedCommand: cmd)
        let cursorRoot = try #require(
            try JSONSerialization.jsonObject(with: Data(cursorSnippet.code.utf8)) as? [String: Any]
        )
        let mcpServers = try #require(cursorRoot["mcpServers"] as? [String: Any])
        let etaServer = try #require(mcpServers["eta-bar"] as? [String: Any])
        #expect(etaServer["command"] as? String == evilCommand)
        #expect(etaServer["args"] as? [String] == evilArgs + ["mcp"])

        // 3. Codex CLI TOML basic-string escaping compliance & round-trip.
        let codexSnippet = IntegrationDiagnostics.snippet(for: .codexCli, resolvedCommand: cmd)
        let lines = codexSnippet.code.split(separator: "\n", omittingEmptySubsequences: false).map(String.init)
        #expect(lines.count == 3)
        #expect(lines[0] == "[mcp_servers.eta-bar]")
        #expect(lines[1].hasPrefix("command = \"") && lines[1].hasSuffix("\""))
        #expect(lines[2].hasPrefix("args = [") && lines[2].hasSuffix("]"))

        let commandLiteral = String(lines[1].dropFirst("command = ".count))
        let parsedCommand = try decodeTomlBasicStringLiteral(commandLiteral)
        #expect(parsedCommand == evilCommand)

        let argsInner = String(lines[2].dropFirst("args = [".count).dropLast(1))
        let parsedArgs = try decodeTomlBasicStringArray(argsInner)
        #expect(parsedArgs == evilArgs + ["mcp"])
    }

    private func decodeTomlBasicStringLiteral(_ literal: String) throws -> String {
        var idx = literal.startIndex
        let parsed = try parseTomlBasicString(literal, index: &idx)
        #expect(idx == literal.endIndex)
        return parsed
    }

    private func decodeTomlBasicStringArray(_ inner: String) throws -> [String] {
        var result: [String] = []
        var idx = inner.startIndex
        while idx < inner.endIndex {
            while idx < inner.endIndex && (inner[idx] == " " || inner[idx] == "\t") {
                idx = inner.index(after: idx)
            }
            if idx == inner.endIndex { break }
            result.append(try parseTomlBasicString(inner, index: &idx))
            while idx < inner.endIndex && (inner[idx] == " " || inner[idx] == "\t") {
                idx = inner.index(after: idx)
            }
            if idx < inner.endIndex {
                #expect(inner[idx] == ",")
                idx = inner.index(after: idx)
            }
        }
        return result
    }

    private func parseTomlBasicString(_ text: String, index idx: inout String.Index) throws -> String {
        struct TomlParseError: Error {}
        guard idx < text.endIndex, text[idx] == "\"" else { throw TomlParseError() }
        idx = text.index(after: idx)
        var out = ""
        while idx < text.endIndex {
            let ch = text[idx]
            idx = text.index(after: idx)
            if ch == "\"" {
                return out
            }
            if ch == "\\" {
                guard idx < text.endIndex else { throw TomlParseError() }
                let esc = text[idx]
                idx = text.index(after: idx)
                switch esc {
                case "\\": out.append("\\")
                case "\"": out.append("\"")
                case "b": out.append("\u{0008}")
                case "t": out.append("\t")
                case "n": out.append("\n")
                case "f": out.append("\u{000C}")
                case "r": out.append("\r")
                case "u":
                    guard let end = text.index(idx, offsetBy: 4, limitedBy: text.endIndex),
                          let code = UInt32(text[idx..<end], radix: 16),
                          let scalar = UnicodeScalar(code) else {
                        throw TomlParseError()
                    }
                    out.unicodeScalars.append(scalar)
                    idx = end
                default:
                    throw TomlParseError()
                }
            } else {
                // TOML 1.0 forbids raw control characters (< 0x20 except tab, and 0x7F) inside basic strings.
                for scalar in ch.unicodeScalars {
                    if (scalar.value < 0x20 && scalar.value != 0x09) || scalar.value == 0x7F {
                        throw TomlParseError()
                    }
                }
                out.append(ch)
            }
        }
        throw TomlParseError()
    }
}
