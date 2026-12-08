using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using EtaBar.Core;

namespace EtaBar.App;

public sealed class AppSettingsData
{
    [JsonPropertyName("presentationMode")]
    public string PresentationMode { get; set; } = "expanded";

    [JsonPropertyName("idleBehavior")]
    public string IdleBehavior { get; set; } = "auto_hide";

    [JsonPropertyName("pinOnTop")]
    public bool PinOnTop { get; set; } = true;

    [JsonPropertyName("showInTaskbar")]
    public bool ShowInTaskbar { get; set; } = false;

    [JsonPropertyName("appLanguage")]
    public string AppLanguage { get; set; } = "system";

    [JsonPropertyName("stallThresholdMinutes")]
    public int StallThresholdMinutes { get; set; } = 3;

    [JsonPropertyName("standaloneNoticeSeconds")]
    public double StandaloneNoticeSeconds { get; set; } = 5.0;

    [JsonPropertyName("openTargetPreference")]
    public string OpenTargetPreference { get; set; } = "auto";

    [JsonPropertyName("lastFloatingDisplayId")]
    public string? LastFloatingDisplayId { get; set; }

    [JsonPropertyName("displayAnchors")]
    public Dictionary<string, NormalizedWindowAnchor> DisplayAnchors { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Persists presentation preferences and per-monitor normalized anchors cleanly under
/// <c>%LOCALAPPDATA%\eta-bar\settings.json</c>.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string? _settingsPath;
    private readonly AppSettingsData _data;

    public SettingsStore(string? settingsPath = null, bool inMemoryOnly = false)
    {
        _settingsPath = inMemoryOnly ? null : (settingsPath ?? DefaultSettingsPath());
        _data = LoadFromDisk(_settingsPath);
    }

    public static string DefaultSettingsPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "eta-bar", "settings.json");
    }

    public HudPresentationMode GetPresentationMode()
    {
        return string.Equals(_data.PresentationMode, "compact", StringComparison.OrdinalIgnoreCase)
            ? HudPresentationMode.Compact
            : HudPresentationMode.Expanded;
    }

    public void SetPresentationMode(HudPresentationMode mode)
    {
        _data.PresentationMode = mode == HudPresentationMode.Compact ? "compact" : "expanded";
        SaveToDisk();
    }

    public IdleBehavior GetIdleBehavior()
    {
        return string.Equals(_data.IdleBehavior, "resting_pill", StringComparison.OrdinalIgnoreCase)
            ? IdleBehavior.RestingPill
            : IdleBehavior.AutoHide;
    }

    public void SetIdleBehavior(IdleBehavior behavior)
    {
        _data.IdleBehavior = behavior == IdleBehavior.RestingPill ? "resting_pill" : "auto_hide";
        SaveToDisk();
    }

    public bool GetPinOnTop() => _data.PinOnTop;

    public void SetPinOnTop(bool pinOnTop)
    {
        _data.PinOnTop = pinOnTop;
        SaveToDisk();
    }

    public bool GetShowInTaskbar() => _data.ShowInTaskbar;

    public void SetShowInTaskbar(bool showInTaskbar)
    {
        _data.ShowInTaskbar = showInTaskbar;
        SaveToDisk();
    }

    public AppLanguage GetAppLanguage() => AppLanguageExtensions.Parse(_data.AppLanguage);

    public void SetAppLanguage(AppLanguage language)
    {
        _data.AppLanguage = language.ToWireString();
        SaveToDisk();
    }

    public int GetStallThresholdMinutes() => Math.Clamp(_data.StallThresholdMinutes, 1, 60);

    public void SetStallThresholdMinutes(int minutes)
    {
        _data.StallThresholdMinutes = Math.Clamp(minutes, 1, 60);
        SaveToDisk();
    }

    public double GetStandaloneNoticeSeconds()
    {
        var raw = _data.StandaloneNoticeSeconds;
        return double.IsFinite(raw) ? Math.Clamp(raw, 2.0, 15.0) : 5.0;
    }

    public void SetStandaloneNoticeSeconds(double seconds)
    {
        var clamped = double.IsFinite(seconds) ? Math.Clamp(seconds, 2.0, 15.0) : 5.0;
        _data.StandaloneNoticeSeconds = clamped;
        SaveToDisk();
    }

    public OpenTargetPreference GetOpenTargetPreference() =>
        OpenTargetPreferenceExtensions.Parse(_data.OpenTargetPreference);

    public void SetOpenTargetPreference(OpenTargetPreference preference)
    {
        _data.OpenTargetPreference = preference.ToWireString();
        SaveToDisk();
    }

    public string? GetLastFloatingDisplayId() => _data.LastFloatingDisplayId;

    public void SetLastFloatingDisplayId(string? displayId)
    {
        _data.LastFloatingDisplayId = displayId;
        SaveToDisk();
    }

    public NormalizedWindowAnchor? GetAnchor(string displayId)
    {
        if (string.IsNullOrWhiteSpace(displayId))
        {
            return null;
        }
        return _data.DisplayAnchors.TryGetValue(displayId, out var anchor) ? anchor : null;
    }

    public void SaveAnchor(string displayId, NormalizedWindowAnchor anchor)
    {
        if (string.IsNullOrWhiteSpace(displayId))
        {
            return;
        }
        _data.DisplayAnchors[displayId] = anchor;
        _data.LastFloatingDisplayId = displayId;
        SaveToDisk();
    }

    public void RemoveAnchor(string displayId)
    {
        if (string.IsNullOrWhiteSpace(displayId))
        {
            return;
        }
        if (_data.DisplayAnchors.Remove(displayId))
        {
            SaveToDisk();
        }
    }

    private static AppSettingsData LoadFromDisk(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return new AppSettingsData();
        }
        try
        {
            var json = File.ReadAllText(path);
            var parsed = JsonSerializer.Deserialize<AppSettingsData>(json, JsonOptions);
            if (parsed is not null)
            {
                parsed.DisplayAnchors ??= new Dictionary<string, NormalizedWindowAnchor>(StringComparer.OrdinalIgnoreCase);
                return parsed;
            }
        }
        catch
        {
            // Corrupted settings file falls back cleanly to defaults.
        }
        return new AppSettingsData();
    }

    private void SaveToDisk()
    {
        if (string.IsNullOrWhiteSpace(_settingsPath))
        {
            return;
        }
        try
        {
            var dir = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            var tempPath = $"{_settingsPath}.{Guid.NewGuid():N}.tmp";
            var json = JsonSerializer.Serialize(_data, JsonOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _settingsPath, overwrite: true);
        }
        catch
        {
            // Non-fatal if settings directory is temporarily unwritable.
        }
    }
}
