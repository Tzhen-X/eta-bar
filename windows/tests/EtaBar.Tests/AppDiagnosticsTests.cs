using System.Text.Json;
using EtaBar.App;
using EtaBar.Core;
using Xunit;

namespace EtaBar.Tests;

public sealed class AppDiagnosticsTests
{
    [Fact]
    public void AbbreviatesHomeDirectoryWithoutExposingUsernames()
    {
        const string fakeHome = @"C:\MockProfiles\example-dev";
        Assert.Equal("~", IntegrationDiagnostics.AbbreviateHome(fakeHome, fakeHome));
        Assert.Equal(@"~\.t3\userdata", IntegrationDiagnostics.AbbreviateHome(@"C:\MockProfiles\example-dev\.t3\userdata", fakeHome));
        Assert.Equal(@"~\.t3\userdata", IntegrationDiagnostics.AbbreviateHome(@"c:\mockprofiles\example-dev\.t3\userdata", fakeHome));
        Assert.Equal(@"D:\Tools\node.exe", IntegrationDiagnostics.AbbreviateHome(@"D:\Tools\node.exe", fakeHome));
    }

    [Fact]
    public void GeneratesResolvedAndFallbackMcpSnippetsInEnglishAndChinese()
    {
        var resolved = new CliCommand(
            @"C:\Program Files\nodejs\node.exe",
            new[] { @"C:\Apps\eta-bar\core\src\cli.mjs" });

        var claude = IntegrationDiagnostics.Snippet(McpClientTarget.ClaudeCode, resolved, ResolvedLanguage.English);
        Assert.Equal("Claude Code CLI (PowerShell)", claude.Title);
        Assert.Contains("'C:\\Program Files\\nodejs\\node.exe'", claude.Code);
        Assert.Contains("mcp", claude.Code);

        var codex = IntegrationDiagnostics.Snippet(McpClientTarget.CodexCli, resolved, ResolvedLanguage.SimplifiedChinese);
        Assert.Contains("添加至", codex.Instruction);
        Assert.Contains("[mcp_servers.eta-bar]", codex.Code);
        Assert.Contains("command = \"C:\\\\Program Files\\\\nodejs\\\\node.exe\"", codex.Code);
        Assert.Contains("\"mcp\"", codex.Code);

        var cursor = IntegrationDiagnostics.Snippet(McpClientTarget.Cursor, resolved, ResolvedLanguage.English);
        Assert.Contains("\"mcpServers\"", cursor.Code);
        Assert.Contains("\"C:\\\\Apps\\\\eta-bar\\\\core\\\\src\\\\cli.mjs\", \"mcp\"", cursor.Code);

        var fallbackJson = IntegrationDiagnostics.Snippet(McpClientTarget.GenericJson, null, ResolvedLanguage.SimplifiedChinese);
        Assert.Equal("通用 Stdio MCP JSON 配置", fallbackJson.Title);
        Assert.Contains("\"command\": \"npx\"", fallbackJson.Code);
        Assert.Contains("\"-y\", \"eta-bar-core\", \"mcp\"", fallbackJson.Code);
    }

    [Fact]
    public void CapturesBundledCliAndT3DiagnosticsCleanly()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"eta-bar-diag-{Guid.NewGuid():N}");
        var baseDir = Path.Combine(tempRoot, "app");
        var binDir = Path.Combine(tempRoot, "bin");
        var fakeHome = Path.Combine(tempRoot, "home");
        var bundledCli = Path.Combine(baseDir, "core", "src", "cli.mjs");
        var nodeName = OperatingSystem.IsWindows() ? "node.exe" : "node";
        var mockNode = Path.Combine(binDir, nodeName);
        var t3Data = Path.Combine(fakeHome, ".t3", "userdata");
        var sqliteFile = Path.Combine(t3Data, "statev2.sqlite");

        Directory.CreateDirectory(Path.GetDirectoryName(bundledCli)!);
        Directory.CreateDirectory(binDir);
        Directory.CreateDirectory(t3Data);

        try
        {
            File.WriteAllText(bundledCli, "// stub");
            File.WriteAllText(mockNode, "// stub node");
            File.WriteAllText(sqliteFile, "sqlite");
            File.WriteAllText(Path.Combine(t3Data, "environment-id"), "env-diag-1");

            var diag = IntegrationDiagnostics.Capture(
                environment: new Dictionary<string, string?> { ["PATH"] = binDir },
                baseDirectory: baseDir,
                currentDirectory: tempRoot,
                userProfileDirectory: fakeHome,
                hasProtocolHandler: scheme => scheme == "t3code");

            Assert.True(diag.CliDetected);
            Assert.True(diag.IsBundledCli);
            Assert.Equal("Bundled core/src/cli.mjs", diag.GetCliCommandSummary(ResolvedLanguage.English));
            Assert.Equal("应用内置 core/src/cli.mjs", diag.GetCliCommandSummary(ResolvedLanguage.SimplifiedChinese));
            Assert.True(diag.T3SqliteDetected);
            Assert.True(diag.T3EnvironmentIdDetected);
            Assert.True(diag.T3DeepLinkRegistered);
            Assert.StartsWith("~", diag.T3DataDirSummary);
            Assert.Contains("Deep link ready", diag.GetT3SummaryText(ResolvedLanguage.English));
            Assert.Contains("深链接跳转就绪", diag.GetT3SummaryText(ResolvedLanguage.SimplifiedChinese));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ReportsNonExistentExplicitCliAsNotDetected()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"eta-bar-missing-cli-{Guid.NewGuid():N}");
        var fakeHome = Path.Combine(tempRoot, "home");

        var diagExplicit = IntegrationDiagnostics.Capture(
            cliPathOverride: @"C:\Missing\eta-bar.exe",
            environment: new Dictionary<string, string?>(),
            baseDirectory: tempRoot,
            currentDirectory: tempRoot,
            userProfileDirectory: fakeHome,
            fileExists: _ => false,
            hasProtocolHandler: _ => false,
            isWindows: true);

        Assert.False(diagExplicit.CliDetected);
        Assert.Null(diagExplicit.ResolvedCommand);
        Assert.Equal(L10n.DiagCliNotFound(ResolvedLanguage.English), diagExplicit.GetCliCommandSummary(ResolvedLanguage.English));
        Assert.Equal(L10n.DiagCliNotFound(ResolvedLanguage.SimplifiedChinese), diagExplicit.GetCliCommandSummary(ResolvedLanguage.SimplifiedChinese));

        var diagEnv = IntegrationDiagnostics.Capture(
            cliPathOverride: null,
            environment: new Dictionary<string, string?> { ["ETA_BAR_CLI"] = @"C:\Missing\cli.mjs" },
            baseDirectory: tempRoot,
            currentDirectory: tempRoot,
            userProfileDirectory: fakeHome,
            fileExists: _ => false,
            hasProtocolHandler: _ => false,
            isWindows: true);

        Assert.False(diagEnv.CliDetected);
        Assert.Null(diagEnv.ResolvedCommand);
        Assert.Equal(L10n.DiagCliNotFound(ResolvedLanguage.English), diagEnv.GetCliCommandSummary(ResolvedLanguage.English));
    }

    [Fact]
    public void ExtractsCmdScriptPathForBatchCliSummary()
    {
        const string fakeHome = @"C:\MockProfiles\example-dev";
        const string cmdPath = @"C:\MockProfiles\example-dev\bin\eta-bar.cmd";

        var diag = IntegrationDiagnostics.Capture(
            cliPathOverride: cmdPath,
            environment: new Dictionary<string, string?>(),
            baseDirectory: @"C:\Apps\eta-bar",
            currentDirectory: @"C:\Apps\eta-bar",
            userProfileDirectory: fakeHome,
            fileExists: p => string.Equals(p, cmdPath, StringComparison.OrdinalIgnoreCase),
            hasProtocolHandler: _ => false,
            isWindows: true);

        Assert.True(diag.CliDetected);
        Assert.NotNull(diag.ResolvedCommand);
        Assert.Equal(@"~\bin\eta-bar.cmd", diag.GetCliCommandSummary(ResolvedLanguage.English));
        Assert.NotEqual("/d", diag.GetCliCommandSummary(ResolvedLanguage.English));
    }

    [Fact]
    public void RequiresEnvironmentIdBeforeReportingT3DeepLinkReady()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"eta-bar-t3-env-{Guid.NewGuid():N}");
        var fakeHome = Path.Combine(tempRoot, "home");
        var t3Data = Path.Combine(fakeHome, ".t3", "userdata");
        var sqliteFile = Path.Combine(t3Data, "statev2.sqlite");

        Directory.CreateDirectory(t3Data);
        try
        {
            File.WriteAllText(sqliteFile, "sqlite");

            var diag = IntegrationDiagnostics.Capture(
                environment: new Dictionary<string, string?>(),
                baseDirectory: tempRoot,
                currentDirectory: tempRoot,
                userProfileDirectory: fakeHome,
                hasProtocolHandler: scheme => scheme == "t3code");

            Assert.True(diag.T3SqliteDetected);
            Assert.True(diag.T3DeepLinkRegistered);
            Assert.False(diag.T3EnvironmentIdDetected);
            Assert.Equal(L10n.DiagT3Connected(ResolvedLanguage.English), diag.GetT3SummaryText(ResolvedLanguage.English));
            Assert.Equal(L10n.DiagT3Connected(ResolvedLanguage.SimplifiedChinese), diag.GetT3SummaryText(ResolvedLanguage.SimplifiedChinese));
            Assert.DoesNotContain("Deep link ready", diag.GetT3SummaryText(ResolvedLanguage.English));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void WrapsBareCliOverrideResolvedToBatchScriptOnPath()
    {
        const string batchPath = @"C:\Tools\eta-bar.cmd";
        var diag = IntegrationDiagnostics.Capture(
            cliPathOverride: "eta-bar",
            environment: new Dictionary<string, string?> { ["PATH"] = @"C:\Tools" },
            baseDirectory: @"C:\Apps\eta-bar",
            currentDirectory: @"C:\Apps\eta-bar",
            userProfileDirectory: @"C:\MockProfiles\example-dev",
            fileExists: p => string.Equals(p, batchPath, StringComparison.OrdinalIgnoreCase),
            hasProtocolHandler: _ => false,
            isWindows: true);

        Assert.True(diag.CliDetected);
        Assert.NotNull(diag.ResolvedCommand);
        Assert.Equal(new[] { "/d", "/s", "/c", batchPath }, diag.ResolvedCommand!.BaseArguments);
        Assert.Equal(batchPath, diag.GetCliCommandSummary(ResolvedLanguage.English));
    }

    [Fact]
    public void QuotesShellMetacharactersInClaudeCodeSnippet()
    {
        var withAmpersand = new CliCommand(@"C:\Apps\R&D\eta-bar.exe");
        var claudeWithAmpersand = IntegrationDiagnostics.Snippet(
            McpClientTarget.ClaudeCode,
            withAmpersand,
            ResolvedLanguage.English);

        Assert.Equal("Claude Code CLI (PowerShell)", claudeWithAmpersand.Title);
        Assert.Contains("'C:\\Apps\\R&D\\eta-bar.exe' mcp", claudeWithAmpersand.Code);

        var withDollar = new CliCommand(@"C:\Apps\$build\eta-bar.exe");
        var claudeWithDollar = IntegrationDiagnostics.Snippet(
            McpClientTarget.ClaudeCode,
            withDollar,
            ResolvedLanguage.English);

        Assert.Contains("'C:\\Apps\\$build\\eta-bar.exe' mcp", claudeWithDollar.Code);
        Assert.DoesNotContain("\"C:\\Apps\\$build\\eta-bar.exe\"", claudeWithDollar.Code);

        var withQuotesSpacesAndEmpty = new CliCommand(
            @"C:\MockProfiles\example-dev\it's `tool\node.exe",
            new[] { @"C:\Program Files\eta bar\cli.mjs", "" });
        var claudeComplex = IntegrationDiagnostics.Snippet(
            McpClientTarget.ClaudeCode,
            withQuotesSpacesAndEmpty,
            ResolvedLanguage.English);

        Assert.Contains("'C:\\MockProfiles\\example-dev\\it''s `tool\\node.exe'", claudeComplex.Code);
        Assert.Contains("'C:\\Program Files\\eta bar\\cli.mjs'", claudeComplex.Code);
        Assert.Contains("'' mcp", claudeComplex.Code);

        var withNewline = new CliCommand("C:\\Tools\\node.exe", new[] { "line1\ncalc.exe" });
        var claudeNewline = IntegrationDiagnostics.Snippet(
            McpClientTarget.ClaudeCode,
            withNewline,
            ResolvedLanguage.English);

        Assert.DoesNotContain("claude mcp add", claudeNewline.Code);
        Assert.DoesNotContain("\n", claudeNewline.Code);

        var ordinary = new CliCommand(
            @"C:\Tools\node.exe",
            new[] { @"C:\Apps\eta-bar\core\src\cli.mjs" });
        var claudeOrdinary = IntegrationDiagnostics.Snippet(
            McpClientTarget.ClaudeCode,
            ordinary,
            ResolvedLanguage.English);

        Assert.Contains("-- C:\\Tools\\node.exe C:\\Apps\\eta-bar\\core\\src\\cli.mjs mcp", claudeOrdinary.Code);
    }

    [Fact]
    public void ReportsNotFoundNodeSummaryWhenNodeIsMissing()
    {
        const string baseDir = @"C:\Apps\eta-bar";
        const string bundledCli = @"C:\Apps\eta-bar\core\src\cli.mjs";

        var diag = IntegrationDiagnostics.Capture(
            environment: new Dictionary<string, string?>(),
            baseDirectory: baseDir,
            currentDirectory: baseDir,
            userProfileDirectory: @"C:\MockProfiles\example-dev",
            fileExists: p => string.Equals(p, bundledCli, StringComparison.OrdinalIgnoreCase),
            hasProtocolHandler: _ => false,
            isWindows: true);

        Assert.False(diag.NodeDetected);
        Assert.Equal("Not found", diag.NodePathSummary);
        Assert.Equal("Not found", diag.GetNodePathSummary(ResolvedLanguage.English));
        Assert.Equal("未找到 Node.js", diag.GetNodePathSummary(ResolvedLanguage.SimplifiedChinese));
        Assert.False(diag.CliDetected);
        Assert.Null(diag.ResolvedCommand);
    }

    [Fact]
    public void SerializesJsonAndEscapesTomlControlCharactersCleanly()
    {
        const string weirdCmd = "C:\\MockProfiles\\example-dev\\R&D\"bin\\node.exe";
        const string weirdArg = "a\bb\tc\nd\fe\rf\"g\\h\x01\x7F";
        var cmd = new CliCommand(weirdCmd, new[] { weirdArg });

        var cursor = IntegrationDiagnostics.Snippet(McpClientTarget.Cursor, cmd, ResolvedLanguage.English);
        using (var cursorDoc = JsonDocument.Parse(cursor.Code))
        {
            var server = cursorDoc.RootElement.GetProperty("mcpServers").GetProperty("eta-bar");
            Assert.Equal(weirdCmd, server.GetProperty("command").GetString());
            var args = server.GetProperty("args").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.Equal(new[] { weirdArg, "mcp" }, args);
        }

        var generic = IntegrationDiagnostics.Snippet(McpClientTarget.GenericJson, cmd, ResolvedLanguage.English);
        using (var genericDoc = JsonDocument.Parse(generic.Code))
        {
            Assert.Equal(weirdCmd, genericDoc.RootElement.GetProperty("command").GetString());
            var args = genericDoc.RootElement.GetProperty("args").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.Equal(new[] { weirdArg, "mcp" }, args);
        }

        var codex = IntegrationDiagnostics.Snippet(McpClientTarget.CodexCli, cmd, ResolvedLanguage.English);
        Assert.Contains("command = \"C:\\\\MockProfiles\\\\example-dev\\\\R&D\\\"bin\\\\node.exe\"", codex.Code);
        Assert.Contains("\"a\\bb\\tc\\nd\\fe\\rf\\\"g\\\\h\\u0001\\u007F\"", codex.Code);
    }
}
