using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EtaBar.Core;

[JsonConverter(typeof(AppLanguageJsonConverter))]
public enum AppLanguage
{
    System,
    English,
    SimplifiedChinese
}

public enum ResolvedLanguage
{
    English,
    SimplifiedChinese
}

public static class AppLanguageExtensions
{
    public static string ToWireString(this AppLanguage language) => language switch
    {
        AppLanguage.English => "en",
        AppLanguage.SimplifiedChinese => "zh-Hans",
        _ => "system"
    };

    public static AppLanguage Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return AppLanguage.System;
        }

        var normalized = raw.Trim().ToLowerInvariant();
        return normalized switch
        {
            "en" or "english" => AppLanguage.English,
            "zh-hans" or "zh_hans" or "zh-cn" or "zh_cn" or "zh" or "simplifiedchinese" => AppLanguage.SimplifiedChinese,
            _ => AppLanguage.System
        };
    }
}

internal sealed class AppLanguageJsonConverter : JsonConverter<AppLanguage>
{
    public override AppLanguage Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return AppLanguageExtensions.Parse(reader.GetString());
    }

    public override void Write(Utf8JsonWriter writer, AppLanguage value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToWireString());
    }
}

public static class AppLanguageResolver
{
    public static ResolvedLanguage Resolve(AppLanguage language, string? cultureName = null)
    {
        switch (language)
        {
            case AppLanguage.English:
                return ResolvedLanguage.English;
            case AppLanguage.SimplifiedChinese:
                return ResolvedLanguage.SimplifiedChinese;
            case AppLanguage.System:
            default:
                var effectiveCulture = cultureName is null
                    ? CultureInfo.CurrentUICulture.Name
                    : cultureName.Trim();
                return effectiveCulture.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
                    ? ResolvedLanguage.SimplifiedChinese
                    : ResolvedLanguage.English;
        }
    }
}

/// <summary>
/// Pure bilingual localization table (English + Simplified Chinese) covering every
/// HUD, Tray, Context Menu, Diagnostics, Startup, and Settings string.
/// </summary>
public static class L10n
{
    public static bool IsZh(ResolvedLanguage lang) => lang == ResolvedLanguage.SimplifiedChinese;

    // MARK: - Language Selector (Always Native Script for English & 简体中文)

    public static string LanguageSegmentLabel(AppLanguage language, ResolvedLanguage resolved) => language switch
    {
        AppLanguage.System => IsZh(resolved) ? "跟随系统" : "Follow System",
        AppLanguage.English => "English",
        AppLanguage.SimplifiedChinese => "简体中文",
        _ => IsZh(resolved) ? "跟随系统" : "Follow System"
    };

    // MARK: - Core Snapshot & Task Strings

    public static string EtaLabel(string rawLabel, ResolvedLanguage lang)
    {
        if (!IsZh(lang))
        {
            return rawLabel;
        }
        return rawLabel switch
        {
            "estimating" => "估算中",
            "waiting" => "等待中",
            "done" => "已完成",
            "stalled" => "停滞",
            _ => rawLabel
        };
    }

    public static string StalledReadout(int minutes, ResolvedLanguage lang)
    {
        var prefix = IsZh(lang) ? "停滞" : "Stalled";
        if (minutes < 1)
        {
            return $"{prefix} <1m";
        }
        if (minutes < 60)
        {
            return $"{prefix} {minutes}m";
        }
        var hours = minutes / 60;
        var rem = minutes % 60;
        return rem == 0 ? $"{prefix} {hours}h" : $"{prefix} {hours}h{rem}m";
    }

    public static string CompactReadout(
        TaskStatus status,
        string etaLabel,
        bool stalled,
        int stalledMinutes,
        ResolvedLanguage lang)
    {
        if (status == TaskStatus.WaitingUser)
        {
            return IsZh(lang) ? "待确认" : "Approval";
        }
        if (stalled)
        {
            return StalledReadout(stalledMinutes, lang);
        }
        return status switch
        {
            TaskStatus.Failed => IsZh(lang) ? "失败" : "Failed",
            TaskStatus.Interrupted => IsZh(lang) ? "已中止" : "Stopped",
            TaskStatus.Done => IsZh(lang) ? "已完成" : "Done",
            TaskStatus.WaitingBackground => IsZh(lang) ? "等待中" : "Waiting",
            TaskStatus.WaitingUser => IsZh(lang) ? "待确认" : "Approval",
            _ => EtaLabel(etaLabel, lang)
        };
    }

    public static string SubagentFallbackReadout(TaskStatus status, ResolvedLanguage lang) => status switch
    {
        TaskStatus.Done => "100%",
        TaskStatus.Failed => IsZh(lang) ? "失败" : "failed",
        TaskStatus.Interrupted => IsZh(lang) ? "已中止" : "stopped",
        TaskStatus.WaitingUser => IsZh(lang) ? "待确认" : "waiting",
        TaskStatus.WaitingBackground => IsZh(lang) ? "等待中" : "waiting",
        _ => IsZh(lang) ? "估算中" : "estimating"
    };

    public static string HiddenSubagentsSummary(SubagentDisplayPlan plan, ResolvedLanguage lang)
    {
        var parts = new List<string>(4);
        if (IsZh(lang))
        {
            if (plan.HiddenWaitingCount > 0) parts.Add($"{plan.HiddenWaitingCount} 待确认");
            if (plan.HiddenActiveCount > 0) parts.Add($"{plan.HiddenActiveCount} 运行中");
            if (plan.HiddenFailedCount > 0) parts.Add($"{plan.HiddenFailedCount} 失败");
            if (plan.HiddenDoneCount > 0) parts.Add($"{plan.HiddenDoneCount} 已完成");
            return parts.Count == 0
                ? $"还有 {plan.HiddenCount} 个子任务"
                : $"还有 {plan.HiddenCount} 个子任务（{string.Join(" · ", parts)}）";
        }

        if (plan.HiddenWaitingCount > 0) parts.Add($"{plan.HiddenWaitingCount} waiting");
        if (plan.HiddenActiveCount > 0) parts.Add($"{plan.HiddenActiveCount} active");
        if (plan.HiddenFailedCount > 0) parts.Add($"{plan.HiddenFailedCount} failed");
        if (plan.HiddenDoneCount > 0) parts.Add($"{plan.HiddenDoneCount} done");
        var noun = plan.HiddenCount == 1 ? "subagent" : "subagents";
        return parts.Count == 0
            ? $"+{plan.HiddenCount} more {noun}"
            : $"+{plan.HiddenCount} more {noun} ({string.Join(", ", parts)})";
    }

    public static string CollapseSubagentsLabel(ResolvedLanguage lang) =>
        IsZh(lang) ? "收起子任务" : "Collapse subagents";

    public static string RelativeAge(int seconds, bool hasUpdated, ResolvedLanguage lang)
    {
        if (!hasUpdated || seconds < 5)
        {
            return IsZh(lang) ? "刚刚" : "just now";
        }
        if (seconds < 60)
        {
            return IsZh(lang) ? $"{seconds}秒前" : $"{seconds}s ago";
        }
        var minutes = seconds / 60;
        if (minutes < 60)
        {
            return IsZh(lang) ? $"{minutes}分钟前" : $"{minutes}m ago";
        }
        var hours = minutes / 60;
        return IsZh(lang) ? $"{hours}小时前" : $"{hours}h ago";
    }

    public static string WaitingFallback(ResolvedLanguage lang) =>
        IsZh(lang) ? "需要确认" : "Needs approval";

    public static string WaitingBackgroundSubtitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "等待子代理完成" : "Waiting on subagents";

    public static string WorkingSubtitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "运行中" : "Working";

    public static string ScopeExpandedCaption(string etaLabel, ResolvedLanguage lang) =>
        IsZh(lang)
            ? $"范围扩大 · {EtaLabel(etaLabel, lang)}"
            : $"Scope expanded · {etaLabel}";

    public static string OpenAction(ResolvedLanguage lang) =>
        IsZh(lang) ? "打开" : "Open";

    public static string DonePrefix(TaskStatus status, ResolvedLanguage lang) => (status, lang) switch
    {
        (TaskStatus.Done, ResolvedLanguage.English) => "Done",
        (TaskStatus.Done, ResolvedLanguage.SimplifiedChinese) => "已完成",
        (TaskStatus.Failed, ResolvedLanguage.English) => "Failed",
        (TaskStatus.Failed, ResolvedLanguage.SimplifiedChinese) => "失败",
        (TaskStatus.Interrupted, ResolvedLanguage.English) => "Interrupted",
        (TaskStatus.Interrupted, ResolvedLanguage.SimplifiedChinese) => "已中止",
        (_, ResolvedLanguage.SimplifiedChinese) => "已完成",
        _ => "Done"
    };

    // MARK: - HUD & Tray & Context Menu

    public static string RestingIdleLabel(ResolvedLanguage lang) =>
        IsZh(lang) ? "eta-bar · 空闲" : "eta-bar · Idle";

    public static string CollapseTooltip(ResolvedLanguage lang) =>
        IsZh(lang) ? "收起为紧凑胶囊" : "Collapse to compact pill";

    public static string TraySummary(int activeCount, int attentionCount, ResolvedLanguage lang)
    {
        if (IsZh(lang))
        {
            if (activeCount == 0)
            {
                return "eta-bar · 空闲";
            }
            var suffix = attentionCount > 0 ? $"（{attentionCount} 项待关注）" : string.Empty;
            return $"eta-bar · {activeCount} 个任务{suffix}";
        }

        if (activeCount == 0)
        {
            return "eta-bar · Idle";
        }
        var enSuffix = attentionCount > 0 ? $" ({attentionCount} attention)" : string.Empty;
        return $"eta-bar · {activeCount} active{enSuffix}";
    }

    public static string MenuOpenTask(string title, ResolvedLanguage lang) =>
        IsZh(lang) ? $"打开「{title}」" : $"Open \"{title}\"";

    public static string MenuShowHud(ResolvedLanguage lang) =>
        IsZh(lang) ? "显示浮窗" : "Show HUD";

    public static string MenuHideHud(ResolvedLanguage lang) =>
        IsZh(lang) ? "隐藏浮窗" : "Hide HUD";

    public static string MenuCollapseToCompact(ResolvedLanguage lang) =>
        IsZh(lang) ? "收起为紧凑胶囊" : "Collapse to Compact Pill";

    public static string MenuExpandFloatingHud(ResolvedLanguage lang) =>
        IsZh(lang) ? "展开悬浮窗" : "Expand Floating HUD";

    public static string MenuIdleBehavior(ResolvedLanguage lang) =>
        IsZh(lang) ? "空闲时行为" : "Idle Behavior";

    public static string MenuAutoHideWhenIdle(ResolvedLanguage lang) =>
        IsZh(lang) ? "空闲时自动隐藏" : "Auto-Hide When Idle";

    public static string MenuQuietRestingPill(ResolvedLanguage lang) =>
        IsZh(lang) ? "安静胶囊" : "Quiet Resting Pill";

    public static string MenuPinOnTop(ResolvedLanguage lang) =>
        IsZh(lang) ? "置顶显示" : "Pin on Top";

    public static string MenuShowInTaskbar(ResolvedLanguage lang) =>
        IsZh(lang) ? "在任务栏显示" : "Show in Taskbar";

    public static string MenuPreviewDemo(ResolvedLanguage lang) =>
        IsZh(lang) ? "预览演示态" : "Preview Demo";

    public static string MenuResetPosition(ResolvedLanguage lang) =>
        IsZh(lang) ? "重置位置" : "Reset Position";

    public static string MenuSettings(ResolvedLanguage lang) =>
        IsZh(lang) ? "设置…" : "Settings…";

    public static string MenuQuit(ResolvedLanguage lang) =>
        IsZh(lang) ? "退出 eta-bar" : "Quit eta-bar";

    // MARK: - Settings Window

    public static string SettingsWindowTitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "eta-bar 设置" : "eta-bar Settings";

    public static string SettingsHeaderSubtitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "任务进度悬浮窗 · 粗略剩余时间伴侣" : "Progress HUD & coarse ETA companion";

    public static string SettingsTabGeneral(ResolvedLanguage lang) =>
        IsZh(lang) ? "通用" : "General";

    public static string SettingsTabAppearance(ResolvedLanguage lang) =>
        IsZh(lang) ? "外观" : "Appearance";

    public static string SettingsTabIntegrations(ResolvedLanguage lang) =>
        IsZh(lang) ? "集成" : "Integrations";

    // General Tab
    public static string SettingsGroupStartupManagement(ResolvedLanguage lang) =>
        IsZh(lang) ? "启动与管理" : "Startup & Management";

    public static string LaunchAtSignInTitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "登录时自启动" : "Launch at Sign-in";

    public static string ShowInTaskbarTitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "在任务栏显示" : "Show in Taskbar";

    public static string ShowInTaskbarSubtitle(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "在 Windows 任务栏与窗口切换器中显示 eta-bar，方便快速管理或退出。"
            : "Display eta-bar in the Windows Taskbar and Alt+Tab switcher for quick window & quit management.";

    public static string LanguageTitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "界面语言" : "Language";

    public static string LanguageSubtitle(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "即时切换悬浮窗、托盘菜单与设置界面的显示语言。"
            : "Switch display language across HUD, system tray, and Settings immediately.";

    public static string SettingsGroupTimingNavigation(ResolvedLanguage lang) =>
        IsZh(lang) ? "计时与跳转" : "Timing & Navigation";

    public static string StallThresholdTitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "停滞告警阈值" : "Stall Alert Threshold";

    public static string StallThresholdSubtitle(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "进行中的任务若进度停滞超过此时长，将标记为停滞状态。"
            : "Mark an active task as stalled if progress stays frozen past this limit.";

    public static string MinutesUnit(int minutes, ResolvedLanguage lang) =>
        IsZh(lang) ? $"{minutes} 分钟" : $"{minutes} min";

    public static string StandaloneNoticeTitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "独立完成提示时长" : "Standalone Done Notice";

    public static string StandaloneNoticeSubtitle(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "仅通过 MCP 上报的完成态胶囊自动消失前的停留时间。"
            : "How long standalone MCP completion pills linger before auto-clearing.";

    public static string SecondsUnit(int seconds, ResolvedLanguage lang) =>
        IsZh(lang) ? $"{seconds} 秒" : $"{seconds} sec";

    public static string ClickTaskOpensTitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "点击任务打开方式" : "Click Task Opens";

    public static string ClickTaskOpensSubtitle(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "点击任务行或通知「打开」按钮时优先跳转的目标应用。"
            : "Preferred target when clicking a task row or notification Open button.";

    public static string OpenTargetDisplayName(OpenTargetPreference preference, ResolvedLanguage lang) =>
        (preference, lang) switch
        {
            (OpenTargetPreference.Auto, ResolvedLanguage.English) => "Auto (T3 App → Local Web)",
            (OpenTargetPreference.Auto, ResolvedLanguage.SimplifiedChinese) => "自动 (T3 桌面端 → 本地网页)",
            (OpenTargetPreference.DesktopApp, ResolvedLanguage.English) => "T3 Code Desktop App",
            (OpenTargetPreference.DesktopApp, ResolvedLanguage.SimplifiedChinese) => "T3 Code 桌面端",
            (OpenTargetPreference.LocalWeb, ResolvedLanguage.English) => "T3 Code Local Web",
            (OpenTargetPreference.LocalWeb, ResolvedLanguage.SimplifiedChinese) => "T3 Code 本地网页",
            _ => "Auto (T3 App → Local Web)"
        };

    // Appearance Tab
    public static string SettingsGroupHudLayout(ResolvedLanguage lang) =>
        IsZh(lang) ? "浮窗布局" : "HUD Layout";

    public static string FloatingStyleTitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "浮窗样式" : "Floating Style";

    public static string FloatingStyleSubtitle(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "完整多任务陶瓷卡片，或仅显示最急任务的紧凑单行胶囊。"
            : "Full multi-task ceramic stack or compact single-line urgency pill.";

    public static string PresentationModeDisplayName(HudPresentationMode mode, ResolvedLanguage lang) =>
        (mode, lang) switch
        {
            (HudPresentationMode.Expanded, ResolvedLanguage.English) => "Expanded Card",
            (HudPresentationMode.Expanded, ResolvedLanguage.SimplifiedChinese) => "展开卡片",
            (HudPresentationMode.Compact, ResolvedLanguage.English) => "Compact Pill",
            (HudPresentationMode.Compact, ResolvedLanguage.SimplifiedChinese) => "紧凑胶囊",
            _ => "Expanded Card"
        };

    public static string WhenIdleTitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "空闲时行为" : "When Idle";

    public static string WhenIdleSubtitle(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "无运行任务时自动隐藏，或保持为低存在感的半透明小胶囊。"
            : "Hide cleanly when nothing is running, or rest as a tiny translucent pill.";

    public static string IdleBehaviorDisplayName(IdleBehavior behavior, ResolvedLanguage lang) =>
        (behavior, lang) switch
        {
            (IdleBehavior.AutoHide, ResolvedLanguage.English) => "Auto-Hide",
            (IdleBehavior.AutoHide, ResolvedLanguage.SimplifiedChinese) => "自动隐藏",
            (IdleBehavior.RestingPill, ResolvedLanguage.English) => "Quiet Resting Pill",
            (IdleBehavior.RestingPill, ResolvedLanguage.SimplifiedChinese) => "安静胶囊",
            _ => "Auto-Hide"
        };

    public static string SettingsGroupWindowPreview(ResolvedLanguage lang) =>
        IsZh(lang) ? "窗口行为与预览" : "Window Behavior & Preview";

    public static string PinAboveWindowsTitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "窗口置顶" : "Pin Above Windows";

    public static string PinAboveWindowsSubtitle(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "让悬浮窗温和地保持在普通编辑器上方，且不抢占键盘焦点。"
            : "Keep Floating HUD gently above regular editors without stealing keyboard focus.";

    public static string PositionPreviewTitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "位置与演示预览" : "Position & Preview";

    public static string PositionPreviewSubtitle(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "重置靠边停靠坐标，或使用示例任务预览全部 HUD 状态。"
            : "Reset parked edge coordinates or inspect every HUD state with sample tasks.";

    public static string ResetPositionButton(ResolvedLanguage lang) =>
        IsZh(lang) ? "重置位置" : "Reset Position";

    public static string DemoPreviewButton(ResolvedLanguage lang) =>
        IsZh(lang) ? "演示预览" : "Demo Preview";

    // Integrations Tab
    public static string SettingsGroupLiveSources(ResolvedLanguage lang) =>
        IsZh(lang) ? "实时数据源（只读）" : "Live Sources (Read-Only)";

    public static string CoreEngineCliTitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "核心引擎 CLI" : "Core Engine CLI";

    public static string T3CodeProjectionTitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "T3 Code 状态投影" : "T3 Code Projection";

    public static string SnapshotFeedTitle(ResolvedLanguage lang) =>
        IsZh(lang) ? "快照数据流" : "Snapshot Feed";

    public static string ActiveFeedSummary(int activeCount, int attentionCount, ResolvedLanguage lang) =>
        IsZh(lang)
            ? $"{activeCount} 个进行中任务 · {attentionCount} 项待关注"
            : $"{activeCount} active tasks · {attentionCount} needing attention";

    public static string RefreshButton(ResolvedLanguage lang) =>
        IsZh(lang) ? "刷新" : "Refresh";

    public static string SettingsGroupConnectMcp(ResolvedLanguage lang) =>
        IsZh(lang) ? "接入任意 MCP 智能体" : "Connect Any MCP Agent";

    public static string CopyButton(ResolvedLanguage lang) =>
        IsZh(lang) ? "复制" : "Copy";

    public static string CopiedButton(ResolvedLanguage lang) =>
        IsZh(lang) ? "✓ 已复制" : "✓ Copied";

    // MARK: - Startup & Diagnostics

    public static string StartupEnabled(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "已启用（随当前 Windows 用户登录自启动）。"
            : "Enabled (launches automatically when you sign in to Windows).";

    public static string StartupDisabled(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "未启用（仅手动启动）。"
            : "Disabled (manual launch only).";

    public static string StartupUnavailable(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "当前运行环境无法读写 Windows 启动项。"
            : "Unavailable in the current runtime environment.";

    public static string DiagCliBundled(ResolvedLanguage lang) =>
        IsZh(lang) ? "应用内置 core/src/cli.mjs" : "Bundled core/src/cli.mjs";

    public static string DiagCliNotFound(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "未找到核心 CLI（请安装 core CLI 或将其加入 PATH）"
            : "Not found (install core CLI or place eta-bar on PATH)";

    public static string DiagNodeNotFound(ResolvedLanguage lang) =>
        IsZh(lang) ? "未找到 Node.js" : "Not found";

    public static string DiagT3ConnectedWithLink(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "已连接只读 statev2.sqlite · 深链接跳转就绪"
            : "Read-only statev2.sqlite connected · Deep link ready";

    public static string DiagT3Connected(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "已连接只读 statev2.sqlite"
            : "Read-only statev2.sqlite connected";

    public static string DiagT3NotDetected(ResolvedLanguage lang) =>
        IsZh(lang)
            ? "未检测到 T3 Code（仍可单独接收 MCP 进度上报）"
            : "Not detected (MCP telemetry works standalone)";
}
