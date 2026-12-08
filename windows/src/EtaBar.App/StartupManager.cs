using System.IO;
using EtaBar.Core;
using Microsoft.Win32;

namespace EtaBar.App;

public enum StartupStatusKind
{
    Enabled,
    Disabled,
    Unavailable
}

public enum StartupErrorKind
{
    None,
    ReadFailed,
    EnableFailed,
    DisableFailed
}

/// <summary>
/// Manages per-user Windows sign-in launch via <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>
/// value <c>"eta-bar"</c> with zero UAC prompt and graceful error capture.
/// </summary>
public sealed class StartupManager
{
    public const string RunRegistrySubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string RunValueName = "eta-bar";

    private readonly Func<string?> _getProcessPath;
    private readonly Func<string?> _readRunValue;
    private readonly Action<string> _writeRunValue;
    private readonly Action _deleteRunValue;
    private readonly bool _isPlatformSupported;

    public StartupStatusKind Status { get; private set; } = StartupStatusKind.Disabled;
    public StartupErrorKind LastErrorKind { get; private set; } = StartupErrorKind.None;
    public int? LastErrorHResult { get; private set; }
    public string? LastErrorMessage { get; private set; }
    public bool IsSupported => _isPlatformSupported && !string.IsNullOrWhiteSpace(_getProcessPath());

    public StartupManager()
        : this(
            getProcessPath: () => Environment.ProcessPath,
            readRunValue: DefaultReadRunValue,
            writeRunValue: DefaultWriteRunValue,
            deleteRunValue: DefaultDeleteRunValue,
            isPlatformSupported: OperatingSystem.IsWindows())
    {
    }

    public StartupManager(
        Func<string?> getProcessPath,
        Func<string?> readRunValue,
        Action<string> writeRunValue,
        Action deleteRunValue,
        bool isPlatformSupported = true)
    {
        _getProcessPath = getProcessPath ?? throw new ArgumentNullException(nameof(getProcessPath));
        _readRunValue = readRunValue ?? throw new ArgumentNullException(nameof(readRunValue));
        _writeRunValue = writeRunValue ?? throw new ArgumentNullException(nameof(writeRunValue));
        _deleteRunValue = deleteRunValue ?? throw new ArgumentNullException(nameof(deleteRunValue));
        _isPlatformSupported = isPlatformSupported;

        Refresh();
    }

    /// <summary>
    /// Creates an inert in-memory instance for deterministic offscreen QA captures.
    /// </summary>
    public static StartupManager CreateStaticForQa(StartupStatusKind status = StartupStatusKind.Enabled)
    {
        return new StartupManager(
            getProcessPath: () => @"C:\Program Files\eta-bar\EtaBar.exe",
            readRunValue: () => status == StartupStatusKind.Enabled ? "\"C:\\Program Files\\eta-bar\\EtaBar.exe\"" : null,
            writeRunValue: _ => { },
            deleteRunValue: () => { },
            isPlatformSupported: true);
    }

    public string? GetErrorDescription(ResolvedLanguage language = ResolvedLanguage.English)
    {
        if (LastErrorKind == StartupErrorKind.None)
        {
            return null;
        }

        var codeText = LastErrorHResult is int hr ? $"0x{hr:X8}" : "unknown";
        return (LastErrorKind, language) switch
        {
            (StartupErrorKind.ReadFailed, ResolvedLanguage.SimplifiedChinese) =>
                $"无法读取开机启动项设置（错误码 {codeText}）。",
            (StartupErrorKind.ReadFailed, _) =>
                $"Could not read sign-in startup setting (error {codeText}).",
            (StartupErrorKind.EnableFailed, ResolvedLanguage.SimplifiedChinese) =>
                $"无法开启登录时自动启动（错误码 {codeText}），请检查安全或权限设置。",
            (StartupErrorKind.EnableFailed, _) =>
                $"Could not enable launch at sign-in (error {codeText}). Check Windows startup permissions.",
            (StartupErrorKind.DisableFailed, ResolvedLanguage.SimplifiedChinese) =>
                $"无法关闭登录时自动启动（错误码 {codeText}），请检查安全或权限设置。",
            (StartupErrorKind.DisableFailed, _) =>
                $"Could not disable launch at sign-in (error {codeText}). Check Windows startup permissions.",
            _ => null
        };
    }

    public string GetStatusDescription(ResolvedLanguage language = ResolvedLanguage.English)
    {
        return Status switch
        {
            StartupStatusKind.Enabled => L10n.StartupEnabled(language),
            StartupStatusKind.Disabled => L10n.StartupDisabled(language),
            _ => L10n.StartupUnavailable(language)
        };
    }

    public void Refresh()
    {
        if (!IsSupported)
        {
            Status = StartupStatusKind.Unavailable;
            return;
        }

        try
        {
            var raw = _readRunValue();
            if (LastErrorKind == StartupErrorKind.ReadFailed)
            {
                LastErrorKind = StartupErrorKind.None;
                LastErrorHResult = null;
                LastErrorMessage = null;
            }
            Status = string.IsNullOrWhiteSpace(raw)
                ? StartupStatusKind.Disabled
                : StartupStatusKind.Enabled;
        }
        catch (Exception ex)
        {
            LastErrorKind = StartupErrorKind.ReadFailed;
            LastErrorHResult = ex.HResult;
            LastErrorMessage = ex.Message;
            Status = StartupStatusKind.Unavailable;
        }
    }

    public void SetEnabled(bool enabled)
    {
        LastErrorKind = StartupErrorKind.None;
        LastErrorHResult = null;
        LastErrorMessage = null;
        if (!IsSupported)
        {
            Refresh();
            return;
        }

        try
        {
            if (enabled)
            {
                var processPath = _getProcessPath()?.Trim();
                if (string.IsNullOrWhiteSpace(processPath))
                {
                    Status = StartupStatusKind.Unavailable;
                    return;
                }
                _writeRunValue(FormatQuotedCommand(processPath));
            }
            else
            {
                _deleteRunValue();
            }
        }
        catch (Exception ex)
        {
            LastErrorKind = enabled ? StartupErrorKind.EnableFailed : StartupErrorKind.DisableFailed;
            LastErrorHResult = ex.HResult;
            LastErrorMessage = ex.Message;
        }

        Refresh();
    }

    public static string FormatQuotedCommand(string processPath)
    {
        var trimmed = processPath.Trim().Trim('"');
        return $"\"{trimmed}\"";
    }

    private static string? DefaultReadRunValue()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }
        using var key = Registry.CurrentUser.OpenSubKey(RunRegistrySubKey, writable: false);
        return key?.GetValue(RunValueName) as string;
    }

    private static void DefaultWriteRunValue(string commandValue)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows Registry is only available on Windows.");
        }
        using var key = Registry.CurrentUser.CreateSubKey(RunRegistrySubKey, writable: true)
            ?? throw new IOException($"Unable to open HKCU\\{RunRegistrySubKey}.");
        key.SetValue(RunValueName, commandValue, RegistryValueKind.String);
    }

    private static void DefaultDeleteRunValue()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows Registry is only available on Windows.");
        }
        using var key = Registry.CurrentUser.OpenSubKey(RunRegistrySubKey, writable: true);
        key?.DeleteValue(RunValueName, throwOnMissingValue: false);
    }
}
