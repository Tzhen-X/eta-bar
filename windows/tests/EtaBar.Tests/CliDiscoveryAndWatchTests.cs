using System.Text;
using EtaBar.Core;
using Xunit;

namespace EtaBar.Tests;

public sealed class CliDiscoveryAndWatchTests
{
    [Fact]
    public void ParsesAllLaunchConfigurationFlags()
    {
        var config = LaunchConfiguration.Parse(new[]
        {
            "--demo-scenario", "done-notice",
            "--snapshot-file", @"C:\data\snap.json",
            "--cli-path", @"C:\tools\eta-bar.exe",
            "--interval-ms", "1500",
            "--render-qa", @"C:\qa-out",
            "--compact"
        });

        Assert.True(config.DemoMode);
        Assert.Equal(DemoScenario.DoneNotice, config.DemoScenario);
        Assert.Equal(@"C:\data\snap.json", config.SnapshotFilePath);
        Assert.Equal(@"C:\tools\eta-bar.exe", config.CliPath);
        Assert.Equal(1500, config.IntervalMs);
        Assert.Equal(@"C:\qa-out", config.RenderQaOutputDirectory);
        Assert.True(config.StartCompact);
    }

    [Fact]
    public void ResolvesCliByStrictWindowsPrecedence()
    {
        var baseDir = Path.Combine(Path.GetTempPath(), "eta-bar-base");
        var cwdDir = Path.Combine(Path.GetTempPath(), "eta-bar-repo", "windows");
        var bundledCli = Path.Combine(baseDir, "core", "src", "cli.mjs");
        var pathDir = Path.Combine(Path.GetTempPath(), "bin");
        var pathExe = Path.Combine(pathDir, "eta-bar.exe");
        var nodeExe = Path.Combine(pathDir, "node.exe");
        var siblingCli = Path.Combine(Path.GetTempPath(), "eta-bar-repo", "core", "src", "cli.mjs");

        var envWithCliAndPath = new Dictionary<string, string?>
        {
            ["ETA_BAR_CLI"] = @"C:\custom\cli.mjs",
            ["PATH"] = pathDir
        };

        // 1. --cli-path wins over everything
        var fromExplicit = CliDiscovery.Resolve(
            explicitPath: @"C:\override\eta-bar.exe",
            environment: envWithCliAndPath,
            baseDirectory: baseDir,
            currentDirectory: cwdDir,
            fileExists: _ => true,
            isWindows: true);
        Assert.Equal(@"C:\override\eta-bar.exe", fromExplicit?.ExecutablePath);

        // 2. ETA_BAR_CLI wins over bundled, PATH, and sibling
        var fromEnv = CliDiscovery.Resolve(
            explicitPath: null,
            environment: envWithCliAndPath,
            baseDirectory: baseDir,
            currentDirectory: cwdDir,
            fileExists: p => p == nodeExe || p == bundledCli || p == pathExe || p == siblingCli,
            isWindows: true);
        Assert.Equal(nodeExe, fromEnv?.ExecutablePath);
        Assert.Equal(new[] { @"C:\custom\cli.mjs" }, fromEnv?.BaseArguments);

        // 3. Bundled core\src\cli.mjs under BaseDirectory wins over PATH and sibling
        var envPathOnly = new Dictionary<string, string?> { ["PATH"] = pathDir };
        var fromBundled = CliDiscovery.Resolve(
            explicitPath: null,
            environment: envPathOnly,
            baseDirectory: baseDir,
            currentDirectory: cwdDir,
            fileExists: p => p == nodeExe || p == bundledCli || p == pathExe || p == siblingCli,
            isWindows: true);
        Assert.Equal(nodeExe, fromBundled?.ExecutablePath);
        Assert.Equal(new[] { bundledCli }, fromBundled?.BaseArguments);

        // 4. eta-bar on PATH wins over sibling ..\core\src\cli.mjs
        var fromPath = CliDiscovery.Resolve(
            explicitPath: null,
            environment: envPathOnly,
            baseDirectory: baseDir,
            currentDirectory: cwdDir,
            fileExists: p => p == nodeExe || p == pathExe || p == siblingCli,
            isWindows: true);
        Assert.Equal(pathExe, fromPath?.ExecutablePath);

        // 5. Sibling ..\core\src\cli.mjs climbing ancestors is disabled by default in production
        var fromSiblingDefault = CliDiscovery.Resolve(
            explicitPath: null,
            environment: envPathOnly,
            baseDirectory: baseDir,
            currentDirectory: cwdDir,
            fileExists: p => p == nodeExe || string.Equals(p, siblingCli, StringComparison.OrdinalIgnoreCase),
            isWindows: true);
        Assert.Null(fromSiblingDefault);

        // 5b. Opt-in dev source fallback resolves sibling ..\core\src\cli.mjs
        var fromSiblingDev = CliDiscovery.Resolve(
            explicitPath: null,
            environment: envPathOnly,
            baseDirectory: baseDir,
            currentDirectory: cwdDir,
            fileExists: p => p == nodeExe || string.Equals(p, siblingCli, StringComparison.OrdinalIgnoreCase),
            isWindows: true,
            allowDevSourceFallback: true);
        Assert.Equal(nodeExe, fromSiblingDev?.ExecutablePath);
        Assert.Equal(new[] { siblingCli }, fromSiblingDev?.BaseArguments);
    }

    [Fact]
    public void IgnoresPlantedCurrentDirectoryAncestorsByDefault()
    {
        const string baseDir = @"C:\Apps\eta-bar";
        const string cwdDir = @"C:\MockProfiles\example-dev\untrusted-repo\subdir";
        const string plantedDirect = @"C:\MockProfiles\example-dev\untrusted-repo\subdir\core\src\cli.mjs";
        const string plantedAncestor = @"C:\MockProfiles\example-dev\untrusted-repo\core\src\cli.mjs";
        const string nodeExe = @"C:\Tools\node.exe";

        var env = new Dictionary<string, string?> { ["PATH"] = @"C:\Tools" };
        var resolved = CliDiscovery.Resolve(
            explicitPath: null,
            environment: env,
            baseDirectory: baseDir,
            currentDirectory: cwdDir,
            fileExists: p =>
                string.Equals(p, nodeExe, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p, plantedDirect, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p, plantedAncestor, StringComparison.OrdinalIgnoreCase),
            isWindows: true);

        Assert.Null(resolved);
    }

    [Fact]
    public void ReturnsNullWhenNodeIsMissingForScriptCandidates()
    {
        var emptyEnv = new Dictionary<string, string?>();
        Assert.Null(CliDiscovery.ResolveNodeBinary(emptyEnv, _ => false, isWindows: true));
        Assert.Null(CliDiscovery.ResolveNodeBinary(emptyEnv, _ => false, isWindows: false));

        const string baseDir = @"C:\Apps\eta-bar";
        const string bundledCli = @"C:\Apps\eta-bar\core\src\cli.mjs";

        // Bundled cli.mjs present, but node.exe absent -> returns null
        Assert.Null(CliDiscovery.Resolve(
            explicitPath: null,
            environment: emptyEnv,
            baseDirectory: baseDir,
            currentDirectory: baseDir,
            fileExists: p => string.Equals(p, bundledCli, StringComparison.OrdinalIgnoreCase),
            isWindows: true));

        // Explicit .mjs and ETA_BAR_CLI .js without node.exe -> returns null
        Assert.Null(CliDiscovery.Resolve(
            explicitPath: @"C:\Tools\custom-cli.mjs",
            environment: emptyEnv,
            baseDirectory: baseDir,
            currentDirectory: baseDir,
            fileExists: p => string.Equals(p, @"C:\Tools\custom-cli.mjs", StringComparison.OrdinalIgnoreCase),
            isWindows: true));

        Assert.Null(CliDiscovery.Resolve(
            explicitPath: null,
            environment: new Dictionary<string, string?> { ["ETA_BAR_CLI"] = @"C:\Tools\custom-cli.js" },
            baseDirectory: baseDir,
            currentDirectory: baseDir,
            fileExists: p => string.Equals(p, @"C:\Tools\custom-cli.js", StringComparison.OrdinalIgnoreCase),
            isWindows: true));
    }

    [Fact]
    public void ResolvesSystemRootCmdExeAndRejectsUnsafeBatchMetacharacters()
    {
        var env = new Dictionary<string, string?> { ["SystemRoot"] = @"C:\Windows" };
        var safeCmd = CliDiscovery.Resolve(
            explicitPath: @"C:\Tools\eta-bar.cmd",
            environment: env,
            baseDirectory: @"C:\Apps\eta-bar",
            currentDirectory: @"C:\Apps\eta-bar",
            fileExists: p => string.Equals(p, @"C:\Tools\eta-bar.cmd", StringComparison.OrdinalIgnoreCase),
            isWindows: true);

        Assert.NotNull(safeCmd);
        Assert.Equal(@"C:\Windows\System32\cmd.exe", safeCmd!.ExecutablePath);
        Assert.Equal(new[] { "/d", "/s", "/c", @"C:\Tools\eta-bar.cmd" }, safeCmd.BaseArguments);

        var unsafeBatchPaths = new[]
        {
            @"C:\Tools\R&D\eta-bar.cmd",
            @"C:\Tools\pipe|bad\eta-bar.bat",
            @"C:\Tools\q""uote\eta-bar.cmd",
            @"C:\Tools\redir>out\eta-bar.cmd",
            @"C:\Tools\redir<in\eta-bar.bat",
            @"C:\Tools\caret^esc\eta-bar.cmd",
            @"C:\Tools\%TEMP%\eta-bar.cmd",
            @"C:\Tools\bang!var\eta-bar.bat",
            "C:\\Tools\\line\nbreak\\eta-bar.cmd",
            "C:\\Tools\\cr\rbreak\\eta-bar.cmd",
            "C:\\Tools\\nul\0byte\\eta-bar.cmd"
        };

        foreach (var badPath in unsafeBatchPaths)
        {
            Assert.Null(CliDiscovery.Resolve(
                explicitPath: badPath,
                environment: env,
                baseDirectory: @"C:\Apps\eta-bar",
                currentDirectory: @"C:\Apps\eta-bar",
                fileExists: p => string.Equals(p, badPath, StringComparison.OrdinalIgnoreCase),
                isWindows: true));
        }

        // Non-rooted SystemRoot must be rejected
        Assert.Null(CliDiscovery.Resolve(
            explicitPath: @"C:\Tools\eta-bar.cmd",
            environment: new Dictionary<string, string?> { ["SystemRoot"] = @"relative\windows" },
            baseDirectory: @"C:\Apps\eta-bar",
            currentDirectory: @"C:\Apps\eta-bar",
            fileExists: _ => true,
            isWindows: true));
    }

    [Fact]
    public void NdjsonLineBufferSplitsFragmentedChunksAndCrlfCleanly()
    {
        var buffer = new NdjsonLineBuffer();
        var part1 = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"gene");
        var part2 = Encoding.UTF8.GetBytes("ratedAt\":\"2026-12-06T00:00:00Z\",\"tasks\":[]}\r\n{\"schemaVersion\":1}\n{\"trailing\":true}");

        Assert.Empty(buffer.Append(part1));
        var lines = buffer.Append(part2);
        Assert.Equal(2, lines.Count);
        Assert.Equal("{\"schemaVersion\":1,\"generatedAt\":\"2026-12-06T00:00:00Z\",\"tasks\":[]}", Encoding.UTF8.GetString(lines[0]));
        Assert.Equal("{\"schemaVersion\":1}", Encoding.UTF8.GetString(lines[1]));

        var trailing = buffer.FlushRemaining();
        Assert.NotNull(trailing);
        Assert.Equal("{\"trailing\":true}", Encoding.UTF8.GetString(trailing!));
    }

    [Fact]
    public void WatchClientIncludesStallThresholdFlagWhenConfigured()
    {
        var cmd = new CliCommand("node.exe", new[] { "cli.mjs" });
        using var defaultClient = new SnapshotWatchClient(cmd, intervalMs: 1000);
        Assert.Null(defaultClient.StallThresholdMs);
        Assert.Equal(new[] { "snapshot", "--json" }, defaultClient.BuildSnapshotArguments());
        Assert.Equal(new[] { "watch", "--interval-ms", "1000" }, defaultClient.BuildWatchArguments());

        using var customClient = new SnapshotWatchClient(cmd, intervalMs: 500, stallThresholdMs: 300_000);
        Assert.Equal(300_000, customClient.StallThresholdMs);
        Assert.Equal(new[] { "snapshot", "--json", "--stall-ms", "300000" }, customClient.BuildSnapshotArguments());
        Assert.Equal(new[] { "watch", "--interval-ms", "500", "--stall-ms", "300000" }, customClient.BuildWatchArguments());
    }

    [Fact]
    public async Task SnapshotWatchClientDrainsHeavyStderrAndCapturesTrailingWatchFrame()
    {
        var nodeBin = CliDiscovery.ResolveNodeBinary();
        if (string.IsNullOrWhiteSpace(nodeBin) || !File.Exists(nodeBin))
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"eta-bar-win-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var scriptPath = Path.Combine(tempDir, "mock-cli.mjs");
            const string script = """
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
            fs.writeSync(1, sub === "watch" ? frame : frame + "\n");
            """;
            await File.WriteAllTextAsync(scriptPath, script);

            using var client = new SnapshotWatchClient(new CliCommand(nodeBin, new[] { scriptPath }), intervalMs: 250);

            var single = await client.FetchSingleSnapshotAsync();
            Assert.Equal("t-snap", single.Tasks[0].Id);

            EtaSnapshot? watchFrame = null;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await foreach (var snap in client.WatchSnapshotsAsync(cts.Token))
            {
                watchFrame = snap;
                client.Stop();
                break;
            }
            Assert.Equal("t-watch", watchFrame?.Tasks[0].Id);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void BuildsQuotedCmdArgumentsStringAndRejectsUnsafeSubcommandTokens()
    {
        var cmd = new CliCommand(
            @"C:\Windows\System32\cmd.exe",
            new[] { "/d", "/s", "/c", @"C:\Program Files\eta bar\eta-bar.cmd" });

        Assert.True(cmd.IsCmdBatchWrapper);
        Assert.Equal(
            "/d /s /c \"\"C:\\Program Files\\eta bar\\eta-bar.cmd\" snapshot --json\"",
            cmd.BuildCmdArgumentsString("snapshot", "--json"));
        Assert.Equal(
            "/d /s /c \"\"C:\\Program Files\\eta bar\\eta-bar.cmd\" \"with space\" --stall-ms 300000\"",
            cmd.BuildCmdArgumentsString("with space", "--stall-ms", "300000"));

        foreach (var badArg in new[] { "a&calc", "a|calc", "a\"b", "%TEMP%", "a>b", "a<b", "a^b", "!PATH!", "a\nb" })
        {
            Assert.Throws<ArgumentException>(() => cmd.BuildCmdArgumentsString(badArg));
        }

        var directNode = new CliCommand("node.exe", new[] { "cli.mjs" });
        Assert.False(directNode.IsCmdBatchWrapper);
        Assert.Throws<InvalidOperationException>(() => directNode.BuildCmdArgumentsString("snapshot"));
    }

    [Fact]
    public void IgnoresRelativeAndUncPathSegmentsDuringCliAndNodeDiscovery()
    {
        var env = new Dictionary<string, string?>
        {
            ["PATH"] = @".;relative\tools;\\server\share\bin;C:\Tools"
        };

        var relativeNode = @".\node.exe";
        var nestedRelNode = @"relative\tools\node.exe";
        var uncNode = @"\\server\share\bin\node.exe";
        var absNode = @"C:\Tools\node.exe";

        Assert.Equal(
            absNode,
            CliDiscovery.ResolveNodeBinary(
                env,
                p => string.Equals(p, relativeNode, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(p, nestedRelNode, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(p, uncNode, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(p, absNode, StringComparison.OrdinalIgnoreCase),
                isWindows: true));

        var relativeCli = @".\eta-bar.exe";
        var uncCli = @"\\server\share\bin\eta-bar.exe";
        Assert.Null(CliDiscovery.Resolve(
            explicitPath: null,
            environment: new Dictionary<string, string?> { ["PATH"] = @".;relative\tools;\\server\share\bin" },
            baseDirectory: @"C:\Apps\eta-bar",
            currentDirectory: @"C:\MockProfiles\example-dev\proj",
            fileExists: p => string.Equals(p, relativeCli, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(p, uncCli, StringComparison.OrdinalIgnoreCase),
            isWindows: true));
    }

    [Fact]
    public async Task ExecutesBatchWrapperFromSpaceContainingDirectoryViaRealCmdExe()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var nodeBin = CliDiscovery.ResolveNodeBinary();
        if (string.IsNullOrWhiteSpace(nodeBin) || !File.Exists(nodeBin))
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"eta bar cmd test {Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var scriptPath = Path.Combine(tempDir, "mock-cli.mjs");
            const string script = """
            const args = process.argv.slice(2);
            const frame = JSON.stringify({
              schemaVersion: 1,
              generatedAt: "2026-12-06T08:00:00.000Z",
              tasks: [{
                id: "t-cmd-space",
                source: "mcp",
                title: "cmd-space-check",
                agent: "codex",
                status: "working",
                percent: 42,
                percentSource: "mcp",
                stage: args.join(" "),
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
            process.stdout.write(frame + "\n");
            """;
            await File.WriteAllTextAsync(scriptPath, script, Encoding.UTF8);

            var batchPath = Path.Combine(tempDir, "eta-bar.cmd");
            var batchContent = $"@echo off\r\n\"{nodeBin}\" \"%~dp0mock-cli.mjs\" %*\r\n";
            await File.WriteAllTextAsync(batchPath, batchContent, Encoding.ASCII);

            var cmd = CliDiscovery.Resolve(
                explicitPath: batchPath,
                environment: null,
                baseDirectory: tempDir,
                currentDirectory: tempDir,
                isWindows: true);
            Assert.NotNull(cmd);
            Assert.True(cmd!.IsCmdBatchWrapper);

            using var client = new SnapshotWatchClient(cmd, intervalMs: 250, stallThresholdMs: 300_000);
            var single = await client.FetchSingleSnapshotAsync();
            Assert.Equal("t-cmd-space", single.Tasks[0].Id);
            Assert.Equal("snapshot --json --stall-ms 300000", single.Tasks[0].Stage);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
