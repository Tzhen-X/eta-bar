using System.Collections;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EtaBar.Core;

[JsonConverter(typeof(OpenTargetPreferenceJsonConverter))]
public enum OpenTargetPreference
{
    Auto,
    DesktopApp,
    LocalWeb
}

public static class OpenTargetPreferenceExtensions
{
    public static string ToWireString(this OpenTargetPreference preference) => preference switch
    {
        OpenTargetPreference.DesktopApp => "desktop_app",
        OpenTargetPreference.LocalWeb => "local_web",
        _ => "auto"
    };

    public static OpenTargetPreference Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return OpenTargetPreference.Auto;
        }

        return raw.Trim().ToLowerInvariant() switch
        {
            "desktop_app" or "desktopapp" or "desktop" => OpenTargetPreference.DesktopApp,
            "local_web" or "localweb" or "web" => OpenTargetPreference.LocalWeb,
            _ => OpenTargetPreference.Auto
        };
    }
}

internal sealed class OpenTargetPreferenceJsonConverter : JsonConverter<OpenTargetPreference>
{
    public override OpenTargetPreference Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return OpenTargetPreferenceExtensions.Parse(reader.GetString());
    }

    public override void Write(Utf8JsonWriter writer, OpenTargetPreference value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToWireString());
    }
}

/// <summary>
/// How to invoke the <c>eta-bar</c> CLI executable (directly, via <c>cmd.exe /d /s /c</c> for <c>.cmd/.bat</c>, or via <c>node &lt;cli.mjs&gt;</c>).
/// </summary>
public sealed record CliCommand(string ExecutablePath, IReadOnlyList<string> BaseArguments)
{
    public CliCommand(string executablePath)
        : this(executablePath, Array.Empty<string>())
    {
    }

    public bool IsCmdBatchWrapper =>
        BaseArguments.Count == 4 &&
        string.Equals(BaseArguments[0], "/d", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(BaseArguments[1], "/s", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(BaseArguments[2], "/c", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<string> BuildArguments(params string[] subcommand)
    {
        if (BaseArguments.Count == 0)
        {
            return subcommand;
        }
        var combined = new List<string>(BaseArguments.Count + subcommand.Length);
        combined.AddRange(BaseArguments);
        combined.AddRange(subcommand);
        return combined;
    }

    public string BuildCmdArgumentsString(params string[] subcommand)
    {
        if (!IsCmdBatchWrapper)
        {
            throw new InvalidOperationException("BuildCmdArgumentsString requires a cmd.exe batch wrapper command.");
        }

        var batchPath = BaseArguments[3];
        if (string.IsNullOrWhiteSpace(batchPath) || CliDiscovery.ContainsUnsafeCmdMetacharacter(batchPath))
        {
            throw new ArgumentException("Batch target contains unsafe cmd.exe metacharacters.", nameof(BaseArguments));
        }

        var tokens = new List<string>(1 + subcommand.Length)
        {
            $"\"{batchPath}\""
        };

        foreach (var arg in subcommand)
        {
            if (arg is null || CliDiscovery.ContainsUnsafeCmdMetacharacter(arg))
            {
                throw new ArgumentException("Subcommand argument contains unsafe cmd.exe metacharacters.", nameof(subcommand));
            }
            tokens.Add(arg.Length == 0 || arg.Any(char.IsWhiteSpace) ? $"\"{arg}\"" : arg);
        }

        return $"/d /s /c \"{string.Join(" ", tokens)}\"";
    }
}

public enum DemoScenario
{
    Default,
    CompactAlert,
    DoneNotice,
    FailedNotice,
    Idle
}

public sealed record LaunchConfiguration
{
    public string? CliPath { get; init; }
    public bool DemoMode { get; init; }
    public DemoScenario DemoScenario { get; init; } = DemoScenario.Default;
    public string? SnapshotFilePath { get; init; }
    public int IntervalMs { get; init; } = 1000;
    public bool StartCompact { get; init; }
    public string? RenderQaOutputDirectory { get; init; }

    public static LaunchConfiguration Parse(IReadOnlyList<string> args)
    {
        string? cliPath = null;
        var demoMode = false;
        var demoScenario = DemoScenario.Default;
        string? snapshotFilePath = null;
        var intervalMs = 1000;
        var startCompact = false;
        string? renderQaDir = null;

        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--demo":
                    demoMode = true;
                    break;
                case "--demo-scenario":
                    if (i + 1 < args.Count)
                    {
                        i++;
                        demoMode = true;
                        demoScenario = ParseDemoScenario(args[i]);
                    }
                    break;
                case "--snapshot-file":
                    if (i + 1 < args.Count)
                    {
                        i++;
                        snapshotFilePath = args[i];
                    }
                    break;
                case "--cli-path":
                    if (i + 1 < args.Count)
                    {
                        i++;
                        cliPath = args[i];
                    }
                    break;
                case "--interval-ms":
                    if (i + 1 < args.Count)
                    {
                        i++;
                        if (int.TryParse(args[i], out var parsed) && parsed >= 250)
                        {
                            intervalMs = parsed;
                        }
                    }
                    break;
                case "--compact":
                    startCompact = true;
                    break;
                case "--render-qa":
                    if (i + 1 < args.Count)
                    {
                        i++;
                        renderQaDir = args[i];
                    }
                    break;
            }
        }

        return new LaunchConfiguration
        {
            CliPath = cliPath,
            DemoMode = demoMode,
            DemoScenario = demoScenario,
            SnapshotFilePath = snapshotFilePath,
            IntervalMs = Math.Max(250, intervalMs),
            StartCompact = startCompact,
            RenderQaOutputDirectory = renderQaDir
        };
    }

    public static DemoScenario ParseDemoScenario(string? raw)
    {
        return raw?.Trim().ToLowerInvariant() switch
        {
            "compact-alert" => DemoScenario.CompactAlert,
            "done-notice" => DemoScenario.DoneNotice,
            "failed-notice" => DemoScenario.FailedNotice,
            "idle" => DemoScenario.Idle,
            _ => DemoScenario.Default
        };
    }
}

/// <summary>
/// Resolves the <c>eta-bar</c> CLI cleanly with zero hardcoded personal paths.
/// Precedence:
/// 1. Explicit <c>--cli-path</c> argument
/// 2. <c>ETA_BAR_CLI</c> environment variable
/// 3. Bundled <c>core\src\cli.mjs</c> relative to <c>AppContext.BaseDirectory</c>
/// 4. <c>eta-bar</c> executable on <c>PATH</c> (<c>.exe</c>, <c>.cmd</c>, <c>.bat</c>)
/// 5. (Opt-in dev fallback only) Sibling <c>..\core\src\cli.mjs</c> climbing ancestors from <c>BaseDirectory</c> / <c>CurrentDirectory</c>
/// </summary>
public static class CliDiscovery
{
    private static readonly char[] UnsafeCmdMetacharacters =
    {
        '"', '&', '|', '<', '>', '^', '%', '!', '\r', '\n', '\0'
    };

    internal static bool ContainsUnsafeCmdMetacharacter(string value)
    {
        return value.IndexOfAny(UnsafeCmdMetacharacters) >= 0;
    }

    public static CliCommand? Resolve(
        string? explicitPath = null,
        IReadOnlyDictionary<string, string?>? environment = null,
        string? baseDirectory = null,
        string? currentDirectory = null,
        Func<string, bool>? fileExists = null,
        bool? isWindows = null,
        bool allowDevSourceFallback = false)
    {
        var env = environment ?? ReadCurrentEnvironment();
        var exists = fileExists ?? File.Exists;
        var win = isWindows ?? OperatingSystem.IsWindows();
        var effectiveBaseDir = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : baseDirectory;
        var effectiveCwd = string.IsNullOrWhiteSpace(currentDirectory)
            ? Directory.GetCurrentDirectory()
            : currentDirectory;

        var nodePath = ResolveNodeBinary(env, exists, win);

        // 1. Explicit --cli-path
        if (NonEmptyTrimmed(explicitPath) is string explicitValue)
        {
            return WrapCandidatePath(explicitValue, nodePath, env, win);
        }

        // 2. ETA_BAR_CLI environment variable
        if (TryGetEnv(env, "ETA_BAR_CLI") is string envCli)
        {
            return WrapCandidatePath(envCli, nodePath, env, win);
        }

        // 3. Bundled core\src\cli.mjs directly under AppContext.BaseDirectory
        if (!string.IsNullOrWhiteSpace(effectiveBaseDir))
        {
            var bundled = Path.Combine(effectiveBaseDir, "core", "src", "cli.mjs");
            if (exists(bundled))
            {
                return WrapCandidatePath(bundled, nodePath, env, win);
            }
        }

        // 4. `eta-bar` on PATH
        var pathCandidates = win
            ? new[] { "eta-bar.exe", "eta-bar.cmd", "eta-bar.bat", "eta-bar" }
            : new[] { "eta-bar" };

        foreach (var dir in PathSearchDirectories(env, win))
        {
            foreach (var name in pathCandidates)
            {
                var candidate = Path.Combine(dir, name);
                if (exists(candidate) && WrapCandidatePath(candidate, nodePath, env, win) is CliCommand wrapped)
                {
                    return wrapped;
                }
            }
        }

        if (!allowDevSourceFallback)
        {
            return null;
        }

        // 5. Dev-only fallback: sibling core/src/cli.mjs climbing ancestors from BaseDirectory first, then CurrentDirectory
        var roots = new List<string>();
        if (!string.IsNullOrWhiteSpace(effectiveBaseDir))
        {
            roots.Add(effectiveBaseDir);
        }
        if (!string.IsNullOrWhiteSpace(effectiveCwd))
        {
            roots.Add(effectiveCwd);
        }

        foreach (var root in roots)
        {
            var cursor = Path.GetFullPath(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            for (var depth = 0; depth < 8; depth++)
            {
                var directCandidate = Path.Combine(cursor, "core", "src", "cli.mjs");
                if (exists(directCandidate))
                {
                    return WrapCandidatePath(directCandidate, nodePath, env, win);
                }

                var parent = Directory.GetParent(cursor)?.FullName;
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, cursor, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                var siblingCandidate = Path.Combine(parent, "core", "src", "cli.mjs");
                if (exists(siblingCandidate))
                {
                    return WrapCandidatePath(siblingCandidate, nodePath, env, win);
                }

                cursor = parent;
            }
        }

        return null;
    }

    public static string? ResolveNodeBinary(
        IReadOnlyDictionary<string, string?>? environment = null,
        Func<string, bool>? fileExists = null,
        bool? isWindows = null)
    {
        var env = environment ?? ReadCurrentEnvironment();
        var exists = fileExists ?? File.Exists;
        var win = isWindows ?? OperatingSystem.IsWindows();
        var exeName = win ? "node.exe" : "node";

        foreach (var dir in PathSearchDirectories(env, win))
        {
            var candidate = Path.Combine(dir, exeName);
            if (exists(candidate))
            {
                return candidate;
            }
        }

        if (win)
        {
            var standardDirs = new List<string>();
            if (TryGetEnv(env, "ProgramFiles") is string pf)
            {
                standardDirs.Add(Path.Combine(pf, "nodejs", "node.exe"));
            }
            if (TryGetEnv(env, "ProgramFiles(x86)") is string pf86)
            {
                standardDirs.Add(Path.Combine(pf86, "nodejs", "node.exe"));
            }
            if (TryGetEnv(env, "LOCALAPPDATA") is string localAppData)
            {
                standardDirs.Add(Path.Combine(localAppData, "Programs", "nodejs", "node.exe"));
            }
            foreach (var candidate in standardDirs)
            {
                if (exists(candidate))
                {
                    return candidate;
                }
            }
            return null;
        }

        foreach (var fallback in new[] { "/opt/homebrew/bin/node", "/usr/local/bin/node", "/usr/bin/node" })
        {
            if (exists(fallback))
            {
                return fallback;
            }
        }
        return null;
    }

    private static CliCommand? WrapCandidatePath(
        string rawPath,
        string? nodePath,
        IReadOnlyDictionary<string, string?> env,
        bool isWindows)
    {
        var trimmed = rawPath.Trim();
        if (trimmed.Length == 0 || trimmed.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
        {
            return null;
        }

        if (trimmed.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(nodePath))
            {
                return null;
            }
            return new CliCommand(nodePath, new[] { trimmed });
        }

        if (isWindows &&
            (trimmed.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
             trimmed.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)))
        {
            if (ContainsUnsafeCmdMetacharacter(trimmed))
            {
                return null;
            }

            var cmdExe = ResolveCmdBinary(env);
            if (cmdExe is null)
            {
                return null;
            }

            return new CliCommand(cmdExe, new[] { "/d", "/s", "/c", trimmed });
        }

        return new CliCommand(trimmed);
    }

    private static string? ResolveCmdBinary(IReadOnlyDictionary<string, string?> env)
    {
        if (TryGetEnv(env, "SystemRoot") is string envSysRoot)
        {
            if (!IsValidLocalRootedPath(envSysRoot))
            {
                return null;
            }
            var envCandidate = Path.Combine(envSysRoot, "System32", "cmd.exe");
            return IsValidLocalRootedPath(envCandidate) ? envCandidate : null;
        }

        var systemDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
        if (!string.IsNullOrWhiteSpace(systemDir) && IsValidLocalRootedPath(systemDir))
        {
            var sysCandidate = Path.Combine(systemDir, "cmd.exe");
            if (IsValidLocalRootedPath(sysCandidate))
            {
                return sysCandidate;
            }
        }

        if (NonEmptyTrimmed(Environment.GetEnvironmentVariable("SystemRoot")) is string hostSysRoot &&
            IsValidLocalRootedPath(hostSysRoot))
        {
            var hostCandidate = Path.Combine(hostSysRoot, "System32", "cmd.exe");
            return IsValidLocalRootedPath(hostCandidate) ? hostCandidate : null;
        }

        return null;
    }

    private static bool IsValidLocalRootedPath(string path)
    {
        return !path.StartsWith(@"\\", StringComparison.Ordinal) &&
               !path.StartsWith("//", StringComparison.Ordinal) &&
               Path.IsPathFullyQualified(path);
    }

    private static bool IsSafeAbsoluteSearchDirectory(string segment, bool isWindows)
    {
        if (string.IsNullOrWhiteSpace(segment) ||
            segment.StartsWith(@"\\", StringComparison.Ordinal) ||
            segment.StartsWith("//", StringComparison.Ordinal) ||
            segment.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
        {
            return false;
        }

        if (isWindows)
        {
            var drive = segment[0];
            var isAsciiLetter = (drive >= 'A' && drive <= 'Z') || (drive >= 'a' && drive <= 'z');
            return segment.Length >= 3 &&
                   isAsciiLetter &&
                   segment[1] == ':' &&
                   (segment[2] == '\\' || segment[2] == '/');
        }

        return segment.StartsWith('/');
    }

    private static IEnumerable<string> PathSearchDirectories(
        IReadOnlyDictionary<string, string?> env,
        bool isWindows)
    {
        var rawPath = TryGetEnv(env, "PATH") ?? string.Empty;
        var sep = isWindows ? ';' : ':';
        foreach (var segment in rawPath.Split(sep, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IsSafeAbsoluteSearchDirectory(segment, isWindows))
            {
                yield return segment;
            }
        }
    }

    private static IReadOnlyDictionary<string, string?> ReadCurrentEnvironment()
    {
        var dict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key)
            {
                dict[key] = entry.Value as string;
            }
        }
        return dict;
    }

    private static string? TryGetEnv(IReadOnlyDictionary<string, string?> env, string key)
    {
        if (env.TryGetValue(key, out var exact))
        {
            return NonEmptyTrimmed(exact);
        }
        foreach (var pair in env)
        {
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return NonEmptyTrimmed(pair.Value);
            }
        }
        return null;
    }

    private static string? NonEmptyTrimmed(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
