using System.Collections;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;

namespace EtaBar.Core;

/// <summary>
/// Best-effort host/workspace focus action when the user clicks <c>Open</c> or a task row.
/// Resolves T3 Code thread deep links and loopback web URLs from local runtime metadata only —
/// zero hardcoded personal paths.
/// </summary>
public static class TaskFocusAction
{
    public static bool Open(
        TaskSnapshot task,
        Func<Uri, bool>? openUrl = null,
        Func<string[], bool>? activateProcess = null,
        Func<string, bool>? openDirectory = null,
        Func<string, bool>? hasCustomUriSchemeHandler = null,
        OpenTargetPreference preference = OpenTargetPreference.Auto,
        string? t3DataDirectory = null,
        Func<string, bool>? directoryExists = null,
        Func<string, bool>? fileExists = null,
        Func<string, bool>? isNetworkDrive = null,
        Func<string, bool>? isReparsePoint = null)
    {
        var urlOpener = openUrl ?? DefaultOpenUri;
        var processActivator = activateProcess ?? DefaultActivateRunningProcess;
        var dirOpener = openDirectory ?? DefaultOpenDirectory;
        var schemeCheck = hasCustomUriSchemeHandler ?? HasRegisteredProtocolHandler;
        var dirExistsProbe = directoryExists ?? Directory.Exists;
        var fileExistsProbe = fileExists ?? File.Exists;
        var networkDriveProbe = isNetworkDrive ?? DefaultIsNetworkDrive;
        var reparsePointProbe = isReparsePoint ?? DefaultIsReparsePoint;

        // 1. If the task carries a T3 threadId (or came from T3), prefer jumping straight to that thread.
        var dataDir = string.IsNullOrWhiteSpace(t3DataDirectory)
            ? ResolveT3DataDirectory()
            : t3DataDirectory;
        var localEnvId = ReadT3EnvironmentId(dataDir);
        var explicitEnvId = string.IsNullOrWhiteSpace(task.EnvironmentId)
            ? null
            : task.EnvironmentId.Trim();
        var isRemoteTask = task.IsRemote ||
            (explicitEnvId is not null && !string.Equals(explicitEnvId, localEnvId, StringComparison.Ordinal));

        var rawThreadId = task.ThreadId?.Trim();
        if (!string.IsNullOrEmpty(rawThreadId))
        {
            var targetEnvId = isRemoteTask ? explicitEnvId : (explicitEnvId ?? localEnvId);
            if (targetEnvId is string envId)
            {
                switch (preference)
                {
                    case OpenTargetPreference.Auto:
                        if (BuildT3ThreadDeepLink(rawThreadId, envId) is Uri autoDeepLink &&
                            schemeCheck(autoDeepLink.Scheme) &&
                            urlOpener(autoDeepLink))
                        {
                            return true;
                        }
                        if (ReadT3LoopbackOrigin(dataDir) is Uri autoOrigin &&
                            BuildT3WebThreadUrl(rawThreadId, envId, autoOrigin) is Uri autoWebUrl &&
                            urlOpener(autoWebUrl))
                        {
                            return true;
                        }
                        break;

                    case OpenTargetPreference.DesktopApp:
                        if (BuildT3ThreadDeepLink(rawThreadId, envId) is Uri desktopDeepLink &&
                            schemeCheck(desktopDeepLink.Scheme) &&
                            urlOpener(desktopDeepLink))
                        {
                            return true;
                        }
                        break;

                    case OpenTargetPreference.LocalWeb:
                        if (ReadT3LoopbackOrigin(dataDir) is Uri webOrigin &&
                            BuildT3WebThreadUrl(rawThreadId, envId, webOrigin) is Uri webUrl &&
                            urlOpener(webUrl))
                        {
                            return true;
                        }
                        if (BuildT3ThreadDeepLink(rawThreadId, envId) is Uri fallbackDeepLink &&
                            schemeCheck(fallbackDeepLink.Scheme) &&
                            urlOpener(fallbackDeepLink))
                        {
                            return true;
                        }
                        break;
                }
            }

            if (isRemoteTask)
            {
                return false;
            }

            if (preference != OpenTargetPreference.LocalWeb &&
                processActivator(new[] { "t3 code", "t3-code", "t3code" }))
            {
                return true;
            }
        }
        else if (isRemoteTask)
        {
            return false;
        }
        else if (task.Source is TaskSource.T3 or TaskSource.Merged)
        {
            if (preference == OpenTargetPreference.LocalWeb)
            {
                if (ReadT3LoopbackOrigin(dataDir) is Uri origin && urlOpener(origin))
                {
                    return true;
                }
            }
            if (processActivator(new[] { "t3 code", "t3-code", "t3code" }))
            {
                return true;
            }
        }

        // 2. Match known host apps by agent identifier if running.
        var agentLower = task.Agent.ToLowerInvariant();
        if (agentLower.Contains("cursor") && processActivator(new[] { "cursor" }))
        {
            return true;
        }
        if (agentLower.Contains("antigravity") && processActivator(new[] { "antigravity", "t3 code" }))
        {
            return true;
        }
        if (agentLower.Contains("codex") && processActivator(new[] { "codex", "t3 code", "windowsterminal", "wezterm", "pwsh" }))
        {
            return true;
        }
        if (agentLower.Contains("claude") && processActivator(new[] { "claude", "t3 code", "windowsterminal", "wezterm", "pwsh" }))
        {
            return true;
        }

        // 3. Open working directory cleanly only when validated as a local, non-reparse directory.
        if (TryResolveSafeLocalDirectory(
                task.Cwd,
                out var safeDirectory,
                dirExistsProbe,
                fileExistsProbe,
                networkDriveProbe,
                reparsePointProbe))
        {
            if (dirOpener(safeDirectory))
            {
                return true;
            }
        }

        // 4. Final fallback: activate a running T3 Code or primary editor/terminal.
        return processActivator(new[]
        {
            "t3 code", "t3code", "cursor", "code", "zed", "windowsterminal", "wezterm"
        });
    }

    public static string ResolveT3DataDirectory(
        IReadOnlyDictionary<string, string?>? environment = null,
        string? userProfileDirectory = null)
    {
        var env = environment ?? ReadCurrentEnvironment();
        var home = string.IsNullOrWhiteSpace(userProfileDirectory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : userProfileDirectory;

        if (TryGetEnv(env, "T3_DATA_DIR") is string dataDir)
        {
            return ExpandTilde(dataDir, home);
        }

        if (TryGetEnv(env, "T3CODE_HOME") is string t3Home)
        {
            return Path.Combine(ExpandTilde(t3Home, home), "userdata");
        }

        return Path.Combine(home, ".t3", "userdata");
    }

    public static string? ReadT3EnvironmentId(string dataDirectory)
    {
        try
        {
            var envFile = Path.Combine(dataDirectory, "environment-id");
            if (!File.Exists(envFile))
            {
                return null;
            }

            var trimmed = File.ReadAllText(envFile, Encoding.UTF8).Trim();
            if (string.IsNullOrEmpty(trimmed) ||
                trimmed is "." or ".." ||
                trimmed.Contains('/') ||
                trimmed.Contains('\\') ||
                trimmed.IndexOfAny(new[] { '\r', '\n', '\t', ' ', '\0' }) >= 0)
            {
                return null;
            }
            return trimmed;
        }
        catch
        {
            return null;
        }
    }

    public static Uri? ReadT3LoopbackOrigin(string dataDirectory)
    {
        try
        {
            var runtimeFile = Path.Combine(dataDirectory, "server-runtime.json");
            if (!File.Exists(runtimeFile))
            {
                return null;
            }

            using var stream = File.OpenRead(runtimeFile);
            using var doc = JsonDocument.Parse(stream);
            if (!doc.RootElement.TryGetProperty("origin", out var originProp) ||
                originProp.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var originString = originProp.GetString();
            if (!Uri.TryCreate(originString, UriKind.Absolute, out var uri))
            {
                return null;
            }

            return IsLoopbackHttpUri(uri) ? uri : null;
        }
        catch
        {
            return null;
        }
    }

    public static string PercentEncodePathSegment(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var bytes = Encoding.UTF8.GetBytes(value);
        var sb = new StringBuilder(bytes.Length);
        foreach (var b in bytes)
        {
            var isUnreserved =
                (b >= (byte)'A' && b <= (byte)'Z') ||
                (b >= (byte)'a' && b <= (byte)'z') ||
                (b >= (byte)'0' && b <= (byte)'9') ||
                b is (byte)'-' or (byte)'.' or (byte)'_' or (byte)'~';

            if (isUnreserved)
            {
                sb.Append((char)b);
            }
            else
            {
                sb.Append('%');
                sb.Append(b.ToString("X2"));
            }
        }
        return sb.ToString();
    }

    public static Uri? BuildT3ThreadDeepLink(
        string threadId,
        string environmentId,
        string scheme = "t3code")
    {
        if (!TryNormalizePathSegment(threadId, out var normalizedThread) ||
            !TryNormalizePathSegment(environmentId, out var normalizedEnv))
        {
            return null;
        }

        if (!string.Equals(scheme?.Trim(), "t3code", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var encodedEnv = PercentEncodePathSegment(normalizedEnv);
        var encodedThread = PercentEncodePathSegment(normalizedThread);
        var builder = new UriBuilder
        {
            Scheme = "t3code",
            Host = "threads",
            Path = $"{encodedEnv}/{encodedThread}"
        };

        var uri = builder.Uri;
        if (!uri.IsAbsoluteUri ||
            !string.Equals(uri.Scheme, "t3code", StringComparison.Ordinal) ||
            !string.Equals(uri.Host, "threads", StringComparison.Ordinal) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            uri.Segments.Length != 3)
        {
            return null;
        }

        return uri;
    }

    public static Uri? BuildT3WebThreadUrl(
        string threadId,
        string environmentId,
        Uri origin)
    {
        if (!TryNormalizePathSegment(threadId, out var normalizedThread) ||
            !TryNormalizePathSegment(environmentId, out var normalizedEnv) ||
            origin is null ||
            !IsLoopbackHttpUri(origin))
        {
            return null;
        }

        var encodedEnv = PercentEncodePathSegment(normalizedEnv);
        var encodedThread = PercentEncodePathSegment(normalizedThread);
        var builder = new UriBuilder
        {
            Scheme = origin.Scheme,
            Host = origin.Host,
            Port = origin.IsDefaultPort ? -1 : origin.Port,
            Path = $"{encodedEnv}/{encodedThread}"
        };

        var uri = builder.Uri;
        if (!uri.IsAbsoluteUri ||
            !string.Equals(uri.Scheme, origin.Scheme, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.DnsSafeHost, origin.DnsSafeHost, StringComparison.OrdinalIgnoreCase) ||
            uri.Port != origin.Port ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            uri.Segments.Length != 3)
        {
            return null;
        }

        return uri;
    }

    public static bool IsLoopbackHttpUri(Uri? uri)
    {
        if (uri is null || !uri.IsAbsoluteUri)
        {
            return false;
        }

        var scheme = uri.Scheme.ToLowerInvariant();
        if (scheme is not ("http" or "https"))
        {
            return false;
        }

        var host = uri.DnsSafeHost.ToLowerInvariant();
        if (host is not ("127.0.0.1" or "localhost" or "::1"))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) ||
            uri.GetComponents(UriComponents.UserInfo | UriComponents.HostAndPort, UriFormat.UriEscaped).Contains('@') ||
            uri.OriginalString.Contains('@'))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            uri.OriginalString.Contains('?') ||
            uri.OriginalString.Contains('#'))
        {
            return false;
        }

        var raw = uri.OriginalString.Trim();
        var schemeSep = raw.IndexOf("://", StringComparison.Ordinal);
        if (schemeSep < 0)
        {
            return false;
        }

        var authorityStart = schemeSep + 3;
        var pathSlash = raw.IndexOf('/', authorityStart);
        if (pathSlash >= 0 && pathSlash != raw.Length - 1)
        {
            return false;
        }

        var path = uri.AbsolutePath;
        return string.IsNullOrEmpty(path) || path == "/";
    }

    public static bool TryResolveSafeLocalDirectory(
        string? rawCwd,
        out string resolvedPath,
        Func<string, bool>? directoryExists = null,
        Func<string, bool>? fileExists = null,
        Func<string, bool>? isNetworkDrive = null,
        Func<string, bool>? isReparsePoint = null)
    {
        resolvedPath = string.Empty;

        // 1. Pure string syntax validation BEFORE touching any filesystem or network APIs.
        if (string.IsNullOrWhiteSpace(rawCwd))
        {
            return false;
        }

        var trimmed = rawCwd.Trim();
        if (trimmed.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0)
        {
            return false;
        }

        if (IsUncOrDevicePath(trimmed) || !Path.IsPathFullyQualified(trimmed))
        {
            return false;
        }

        string normalized;
        try
        {
            normalized = Path.GetFullPath(trimmed);
        }
        catch
        {
            return false;
        }

        if (IsUncOrDevicePath(normalized) || !Path.IsPathFullyQualified(normalized))
        {
            return false;
        }

        // 2. Filesystem & volume probes (only invoked for syntactically valid local absolute paths).
        var networkProbe = isNetworkDrive ?? DefaultIsNetworkDrive;
        var fileProbe = fileExists ?? File.Exists;
        var dirProbe = directoryExists ?? Directory.Exists;
        var reparseProbe = isReparsePoint ?? DefaultIsReparsePoint;

        // Check volume and top-down reparse points BEFORE probing whether the target file or directory exists.
        if (networkProbe(normalized) || reparseProbe(normalized) || fileProbe(normalized) || !dirProbe(normalized))
        {
            return false;
        }

        resolvedPath = normalized;
        return true;
    }

    private static bool IsUncOrDevicePath(string path)
    {
        return path.StartsWith(@"\\", StringComparison.Ordinal) ||
               path.StartsWith("//", StringComparison.Ordinal);
    }

    private static bool TryNormalizePathSegment(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length == 0 ||
            trimmed is "." or ".." ||
            trimmed.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0)
        {
            return false;
        }

        normalized = trimmed;
        return true;
    }

    private static bool DefaultIsNetworkDrive(string fullPath)
    {
        try
        {
            var root = Path.GetPathRoot(fullPath);
            if (string.IsNullOrWhiteSpace(root) || IsUncOrDevicePath(root))
            {
                return true;
            }

            var driveInfo = new DriveInfo(root);
            return driveInfo.DriveType == DriveType.Network;
        }
        catch
        {
            return true;
        }
    }

    private static bool DefaultIsReparsePoint(string fullPath)
    {
        try
        {
            var root = Path.GetPathRoot(fullPath);
            if (string.IsNullOrWhiteSpace(root) || IsUncOrDevicePath(root))
            {
                return true;
            }

            var remainder = fullPath.Length > root.Length ? fullPath[root.Length..] : string.Empty;
            var segments = remainder.Split(
                new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                StringSplitOptions.RemoveEmptyEntries);

            if (segments.Length == 0)
            {
                var rootAttrs = File.GetAttributes(root);
                return (rootAttrs & FileAttributes.ReparsePoint) != 0;
            }

            var cursor = root;
            for (var i = 0; i < segments.Length; i++)
            {
                cursor = Path.Combine(cursor, segments[i]);
                var attrs = File.GetAttributes(cursor);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    return true;
                }
                if (i < segments.Length - 1 && (attrs & FileAttributes.Directory) == 0)
                {
                    return true;
                }
            }

            return false;
        }
        catch
        {
            return true;
        }
    }

    private static bool DefaultOpenUri(Uri uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool DefaultOpenDirectory(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool DefaultActivateRunningProcess(string[] keywords)
    {
        try
        {
            var processes = Process.GetProcesses();
            foreach (var keyword in keywords)
            {
                var match = processes.FirstOrDefault(p =>
                {
                    try
                    {
                        return p.MainWindowHandle != IntPtr.Zero &&
                               (p.ProcessName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                                p.MainWindowTitle.Contains(keyword, StringComparison.OrdinalIgnoreCase));
                    }
                    catch
                    {
                        return false;
                    }
                });

                if (match is not null)
                {
                    return OperatingSystem.IsWindows()
                        ? Win32FocusHelper.BringWindowToFront(match.MainWindowHandle)
                        : false;
                }
            }
        }
        catch
        {
            // Best-effort focus.
        }
        return false;
    }

    public static bool HasRegisteredProtocolHandler(string scheme)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        return Win32FocusHelper.HasRegisteredUrlProtocol(scheme);
    }

    private static string ExpandTilde(string path, string home)
    {
        if (path == "~")
        {
            return home;
        }
        if (path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
        {
            return Path.Combine(home, path[2..]);
        }
        return path;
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
        if (env.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val))
        {
            return val.Trim();
        }
        foreach (var pair in env)
        {
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(pair.Value))
            {
                return pair.Value.Trim();
            }
        }
        return null;
    }

    [SupportedOSPlatform("windows")]
    private static class Win32FocusHelper
    {
        private const int SwRestore = 9;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        public static bool BringWindowToFront(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
            {
                return false;
            }
            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, SwRestore);
            }
            return SetForegroundWindow(hwnd);
        }

        public static bool HasRegisteredUrlProtocol(string scheme)
        {
            if (string.IsNullOrWhiteSpace(scheme))
            {
                return false;
            }
            try
            {
                using var userKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey($@"Software\Classes\{scheme}");
                if (userKey?.GetValue("URL Protocol") is not null)
                {
                    return true;
                }
                using var classesKey = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(scheme);
                return classesKey?.GetValue("URL Protocol") is not null;
            }
            catch
            {
                return false;
            }
        }
    }
}
