using System.IO;
using System.Text;
using System.Text.Json;
using EtaBar.Core;

namespace EtaBar.App;

public enum McpClientTarget
{
    ClaudeCode,
    CodexCli,
    Cursor,
    GenericJson
}

public static class McpClientTargetExtensions
{
    public static IReadOnlyList<McpClientTarget> All { get; } = new[]
    {
        McpClientTarget.ClaudeCode,
        McpClientTarget.CodexCli,
        McpClientTarget.Cursor,
        McpClientTarget.GenericJson
    };

    public static string ShortLabel(this McpClientTarget target) => target switch
    {
        McpClientTarget.ClaudeCode => "Claude Code",
        McpClientTarget.CodexCli => "Codex CLI",
        McpClientTarget.Cursor => "Cursor",
        McpClientTarget.GenericJson => "JSON",
        _ => "JSON"
    };
}

public sealed record McpConfigSnippet(string Title, string Instruction, string Code);

/// <summary>
/// Read-only runtime diagnostics and open-source MCP configuration snippets for the Settings window.
/// Abbreviates user home directories to <c>~</c> so personal usernames/paths never leak into UI or tests.
/// </summary>
public sealed record IntegrationDiagnostics
{
    public bool CliDetected { get; init; }
    public string CliCommandSummary { get; init; } = string.Empty;
    public CliCommand? ResolvedCommand { get; init; }
    public bool IsBundledCli { get; init; }
    public bool NodeDetected { get; init; }
    public string NodePathSummary { get; init; } = string.Empty;
    public string T3DataDirSummary { get; init; } = string.Empty;
    public bool T3SqliteDetected { get; init; }
    public bool T3EnvironmentIdDetected { get; init; }
    public bool T3DeepLinkRegistered { get; init; }

    public string T3SummaryText => GetT3SummaryText(ResolvedLanguage.English);

    public string GetNodePathSummary(ResolvedLanguage language = ResolvedLanguage.English)
    {
        if (!NodeDetected &&
            (string.IsNullOrWhiteSpace(NodePathSummary) ||
             string.Equals(NodePathSummary, L10n.DiagNodeNotFound(ResolvedLanguage.English), StringComparison.Ordinal)))
        {
            return L10n.DiagNodeNotFound(language);
        }
        return NodePathSummary;
    }

    public string GetT3SummaryText(ResolvedLanguage language = ResolvedLanguage.English)
    {
        if (T3SqliteDetected)
        {
            return (T3DeepLinkRegistered && T3EnvironmentIdDetected)
                ? L10n.DiagT3ConnectedWithLink(language)
                : L10n.DiagT3Connected(language);
        }
        return L10n.DiagT3NotDetected(language);
    }

    public string GetCliCommandSummary(ResolvedLanguage language = ResolvedLanguage.English)
    {
        if (IsBundledCli)
        {
            return L10n.DiagCliBundled(language);
        }
        if (!CliDetected)
        {
            return L10n.DiagCliNotFound(language);
        }
        return CliCommandSummary;
    }

    public static IntegrationDiagnostics Capture(
        string? cliPathOverride = null,
        IReadOnlyDictionary<string, string?>? environment = null,
        string? baseDirectory = null,
        string? currentDirectory = null,
        string? userProfileDirectory = null,
        Func<string, bool>? fileExists = null,
        Func<string, bool>? hasProtocolHandler = null,
        bool? isWindows = null)
    {
        var exists = fileExists ?? File.Exists;
        var effectiveHome = string.IsNullOrWhiteSpace(userProfileDirectory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : userProfileDirectory;
        var effectiveBaseDir = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : baseDirectory;

        var effectiveIsWindows = isWindows ?? OperatingSystem.IsWindows();
        var resolvedCli = CliDiscovery.Resolve(
            explicitPath: cliPathOverride,
            environment: environment,
            baseDirectory: effectiveBaseDir,
            currentDirectory: currentDirectory,
            fileExists: exists,
            isWindows: effectiveIsWindows);

        var nodePath = CliDiscovery.ResolveNodeBinary(
            environment: environment,
            fileExists: exists,
            isWindows: effectiveIsWindows);

        var cliDetected = false;
        var isBundled = false;
        CliCommand? verifiedCommand = null;
        string cliSummary;
        if (resolvedCli is not null)
        {
            var cliTarget = ExtractCliTargetPath(resolvedCli);
            var existingTarget = TryResolveExistingCliTarget(cliTarget, environment, exists, effectiveIsWindows);

            if (existingTarget is not null)
            {
                cliDetected = true;
                verifiedCommand = string.Equals(existingTarget, cliTarget, StringComparison.OrdinalIgnoreCase)
                    ? resolvedCli
                    : CliDiscovery.Resolve(
                        explicitPath: existingTarget,
                        environment: environment,
                        baseDirectory: effectiveBaseDir,
                        currentDirectory: currentDirectory,
                        fileExists: exists,
                        isWindows: effectiveIsWindows);

                var expectedBundled = string.IsNullOrWhiteSpace(effectiveBaseDir)
                    ? null
                    : Path.Combine(effectiveBaseDir, "core", "src", "cli.mjs");

                if (!string.IsNullOrWhiteSpace(expectedBundled) &&
                    string.Equals(NormalizeSeparators(existingTarget), NormalizeSeparators(expectedBundled), StringComparison.OrdinalIgnoreCase))
                {
                    isBundled = true;
                    cliSummary = L10n.DiagCliBundled(ResolvedLanguage.English);
                }
                else
                {
                    cliSummary = AbbreviateHome(existingTarget, effectiveHome);
                }
            }
            else
            {
                cliSummary = L10n.DiagCliNotFound(ResolvedLanguage.English);
            }
        }
        else
        {
            cliSummary = L10n.DiagCliNotFound(ResolvedLanguage.English);
        }

        var dataDir = TaskFocusAction.ResolveT3DataDirectory(environment, effectiveHome);
        var sqlitePath = Path.Combine(dataDir, "statev2.sqlite");
        var envId = TaskFocusAction.ReadT3EnvironmentId(dataDir);
        var deepLinkRegistered = hasProtocolHandler?.Invoke("t3code")
            ?? TaskFocusAction.HasRegisteredProtocolHandler("t3code");

        return new IntegrationDiagnostics
        {
            CliDetected = cliDetected,
            CliCommandSummary = cliSummary,
            ResolvedCommand = verifiedCommand,
            IsBundledCli = isBundled,
            NodeDetected = nodePath is not null,
            NodePathSummary = nodePath is null
                ? L10n.DiagNodeNotFound(ResolvedLanguage.English)
                : AbbreviateHome(nodePath, effectiveHome),
            T3DataDirSummary = AbbreviateHome(dataDir, effectiveHome),
            T3SqliteDetected = exists(sqlitePath),
            T3EnvironmentIdDetected = envId is not null,
            T3DeepLinkRegistered = deepLinkRegistered
        };
    }

    public static McpConfigSnippet Snippet(
        McpClientTarget target,
        CliCommand? resolvedCommand = null,
        ResolvedLanguage language = ResolvedLanguage.English)
    {
        var (cmd, args) = McpLaunchTuple(resolvedCommand);
        var isZh = language == ResolvedLanguage.SimplifiedChinese;

        switch (target)
        {
            case McpClientTarget.ClaudeCode:
            {
                var tokens = new List<string>(1 + args.Count) { cmd };
                tokens.AddRange(args);
                string code;
                if (tokens.Any(ContainsControlCharacter))
                {
                    code = isZh
                        ? "# 错误：命令或参数包含不支持的换行或控制字符，无法生成单行 PowerShell 命令。"
                        : "# Error: Command or argument contains unsupported control or newline characters.";
                }
                else
                {
                    var joined = string.Join(" ", tokens.Select(ShellQuoteIfNeeded));
                    code = $"claude mcp add --transport stdio eta-bar -- {joined}";
                }
                return new McpConfigSnippet(
                    Title: "Claude Code CLI (PowerShell)",
                    Instruction: isZh
                        ? "在 PowerShell 中运行一次即可注册 stdio 进度上报 MCP 服务："
                        : "Run once in PowerShell to register the stdio progress MCP server:",
                    Code: code);
            }

            case McpClientTarget.CodexCli:
            {
                var argsToml = string.Join(", ", args.Select(a => $"\"{EscapeTomlBasicString(a)}\""));
                var code = new StringBuilder()
                    .AppendLine("[mcp_servers.eta-bar]")
                    .AppendLine($"command = \"{EscapeTomlBasicString(cmd)}\"")
                    .Append($"args = [{argsToml}]")
                    .ToString();
                return new McpConfigSnippet(
                    Title: "Codex CLI (~/.codex/config.toml)",
                    Instruction: isZh ? "添加至 ~/.codex/config.toml：" : "Add to ~/.codex/config.toml:",
                    Code: code);
            }

            case McpClientTarget.Cursor:
            {
                var cmdJson = JsonSerializer.Serialize(cmd);
                var argsJson = string.Join(", ", args.Select(a => JsonSerializer.Serialize(a)));
                var code = new StringBuilder()
                    .AppendLine("{")
                    .AppendLine("  \"mcpServers\": {")
                    .AppendLine("    \"eta-bar\": {")
                    .AppendLine($"      \"command\": {cmdJson},")
                    .AppendLine($"      \"args\": [{argsJson}]")
                    .AppendLine("    }")
                    .AppendLine("  }")
                    .Append("}")
                    .ToString();
                return new McpConfigSnippet(
                    Title: "Cursor (~/.cursor/mcp.json)",
                    Instruction: isZh ? "添加至 ~/.cursor/mcp.json 的 mcpServers：" : "Add under mcpServers in ~/.cursor/mcp.json:",
                    Code: code);
            }

            case McpClientTarget.GenericJson:
            default:
            {
                var cmdJson = JsonSerializer.Serialize(cmd);
                var argsJson = string.Join(", ", args.Select(a => JsonSerializer.Serialize(a)));
                var code = new StringBuilder()
                    .AppendLine("{")
                    .AppendLine($"  \"command\": {cmdJson},")
                    .AppendLine($"  \"args\": [{argsJson}]")
                    .Append("}")
                    .ToString();
                return new McpConfigSnippet(
                    Title: isZh ? "通用 Stdio MCP JSON 配置" : "Generic Stdio MCP JSON",
                    Instruction: isZh
                        ? "复制粘贴到任意支持 stdio MCP 的智能体客户端配置："
                        : "Paste into any MCP-compatible agent client configuration:",
                    Code: code);
            }
        }
    }

    private static (string Command, IReadOnlyList<string> Args) McpLaunchTuple(CliCommand? resolved)
    {
        if (resolved is not null)
        {
            var args = new List<string>(resolved.BaseArguments.Count + 1);
            args.AddRange(resolved.BaseArguments);
            args.Add("mcp");
            return (resolved.ExecutablePath, args);
        }
        return ("npx", new[] { "-y", "eta-bar-core", "mcp" });
    }

    public static string AbbreviateHome(string path, string? homeDirectory = null)
    {
        if (string.IsNullOrEmpty(path))
        {
            return path;
        }

        var home = string.IsNullOrWhiteSpace(homeDirectory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : homeDirectory;
        if (string.IsNullOrWhiteSpace(home))
        {
            return path;
        }

        var normalizedHome = home.TrimEnd('/', '\\');
        if (normalizedHome.Length == 0)
        {
            return path;
        }

        var comparison = OperatingSystem.IsWindows() || path.Contains('\\') || normalizedHome.Contains('\\')
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (string.Equals(path.TrimEnd('/', '\\'), normalizedHome, comparison))
        {
            return "~";
        }

        if (path.Length > normalizedHome.Length &&
            path.StartsWith(normalizedHome, comparison) &&
            (path[normalizedHome.Length] == '/' || path[normalizedHome.Length] == '\\'))
        {
            return "~" + path[normalizedHome.Length..];
        }

        return path;
    }

    private static string ExtractCliTargetPath(CliCommand command)
    {
        if (command.BaseArguments.Count >= 2 &&
            string.Equals(command.BaseArguments[^2], "/c", StringComparison.OrdinalIgnoreCase))
        {
            return command.BaseArguments[^1];
        }
        if (command.BaseArguments.Count > 0)
        {
            return command.BaseArguments[0];
        }
        return command.ExecutablePath;
    }

    private static string? TryResolveExistingCliTarget(
        string target,
        IReadOnlyDictionary<string, string?>? environment,
        Func<string, bool> exists,
        bool isWindows)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return null;
        }
        if (exists(target))
        {
            return target;
        }
        if (target.Contains('\\') || target.Contains('/') || Path.IsPathRooted(target))
        {
            return null;
        }

        var rawPath = TryGetEnvironmentValue(environment, "PATH") ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var sep = isWindows ? ';' : ':';
        var extensions = isWindows && string.IsNullOrEmpty(Path.GetExtension(target))
            ? new[] { ".exe", ".cmd", ".bat", string.Empty }
            : new[] { string.Empty };

        foreach (var dir in rawPath.Split(sep, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }
            foreach (var ext in extensions)
            {
                var candidate = Path.Combine(dir, target + ext);
                if (exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static string? TryGetEnvironmentValue(IReadOnlyDictionary<string, string?>? env, string name)
    {
        if (env is null)
        {
            return null;
        }
        if (env.TryGetValue(name, out var direct))
        {
            return direct;
        }
        foreach (var pair in env)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value;
            }
        }
        return null;
    }

    private static string NormalizeSeparators(string path) => path.Replace('/', '\\').TrimEnd('\\');

    private static bool ContainsControlCharacter(string value)
    {
        foreach (var ch in value)
        {
            if (ch < 0x20 || ch == 0x7F)
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsSafeUnquotedPowerShellChar(char ch)
    {
        return (ch >= 'A' && ch <= 'Z') ||
               (ch >= 'a' && ch <= 'z') ||
               (ch >= '0' && ch <= '9') ||
               ch is '-' or '_' or '.' or '/' or '\\' or ':';
    }

    private static string ShellQuoteIfNeeded(string token)
    {
        if (token.Length == 0)
        {
            return "''";
        }
        if (ContainsControlCharacter(token))
        {
            throw new ArgumentException("PowerShell literal token cannot contain control characters.", nameof(token));
        }
        if (token.All(IsSafeUnquotedPowerShellChar))
        {
            return token;
        }
        return $"'{token.Replace("'", "''", StringComparison.Ordinal)}'";
    }

    private static string EscapeTomlBasicString(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\b':
                    sb.Append("\\b");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\f':
                    sb.Append("\\f");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                default:
                    if (ch < 0x20 || ch == 0x7F)
                    {
                        sb.Append($"\\u{(int)ch:X4}");
                    }
                    else
                    {
                        sb.Append(ch);
                    }
                    break;
            }
        }
        return sb.ToString();
    }
}
