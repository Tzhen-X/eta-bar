import EtaBarCore
import Foundation

public enum SettingsTab: String, CaseIterable, Identifiable, Sendable {
    case general = "General"
    case appearance = "Appearance"
    case integrations = "Integrations"

    public var id: String { rawValue }

    public func title(in language: ResolvedLanguage) -> String {
        switch (self, language) {
        case (.general, .english): return "General"
        case (.general, .simplifiedChinese): return "通用"
        case (.appearance, .english): return "Appearance"
        case (.appearance, .simplifiedChinese): return "外观"
        case (.integrations, .english): return "Integrations"
        case (.integrations, .simplifiedChinese): return "集成"
        }
    }
}

enum UiStrings {
    static func isZh(_ lang: ResolvedLanguage) -> Bool {
        lang == .simplifiedChinese
    }

    static func settingsWindowTitle(_ lang: ResolvedLanguage) -> String {
        isZh(lang) ? "eta-bar 设置" : "eta-bar Settings"
    }

    static func headerSubtitle(_ lang: ResolvedLanguage) -> String {
        isZh(lang) ? "任务进度悬浮窗 · 粗略剩余时间伴侣" : "Progress HUD & coarse ETA companion"
    }

    static func minutesUnit(_ mins: Int, _ lang: ResolvedLanguage) -> String {
        isZh(lang) ? "\(mins) 分钟" : "\(mins) min"
    }

    static func secondsUnit(_ secs: Int, _ lang: ResolvedLanguage) -> String {
        isZh(lang) ? "\(secs) 秒" : "\(secs) sec"
    }

    static func activeFeedSummary(active: Int, attention: Int, _ lang: ResolvedLanguage) -> String {
        if isZh(lang) {
            return "\(active) 个进行中任务 · \(attention) 项待关注"
        }
        return "\(active) active tasks · \(attention) needing attention"
    }

    static func menuBarSummary(active: Int, attention: Int, _ lang: ResolvedLanguage) -> String {
        if isZh(lang) {
            if active == 0 { return "eta-bar · 空闲" }
            let suffix = attention > 0 ? "（\(attention) 项待关注）" : ""
            return "eta-bar · \(active) 个任务\(suffix)"
        }
        if active == 0 { return "eta-bar · Idle" }
        let suffix = attention > 0 ? " (\(attention) attention)" : ""
        return "eta-bar · \(active) active\(suffix)"
    }

    static func openAction(_ lang: ResolvedLanguage) -> String {
        isZh(lang) ? "打开" : "Open"
    }

    static func donePrefix(_ status: EtaBarCore.TaskStatus, _ lang: ResolvedLanguage) -> String {
        switch (status, lang) {
        case (.done, .english): return "Done"
        case (.done, .simplifiedChinese): return "已完成"
        case (.failed, .english): return "Failed"
        case (.failed, .simplifiedChinese): return "失败"
        case (.interrupted, .english): return "Interrupted"
        case (.interrupted, .simplifiedChinese): return "已中止"
        default: return lang == .simplifiedChinese ? "已完成" : "Done"
        }
    }

    static func waitingFallback(_ lang: ResolvedLanguage) -> String {
        isZh(lang) ? "等待子代理完成" : "Waiting on subagents"
    }

    static func workingFallback(_ lang: ResolvedLanguage) -> String {
        isZh(lang) ? "运行中" : "Working"
    }

    static func scopeExpandedCaption(etaLabel: String, _ lang: ResolvedLanguage) -> String {
        isZh(lang) ? "范围扩大 · \(etaLabel)" : "Scope expanded · \(etaLabel)"
    }

    static func restingIdleLabel(_ lang: ResolvedLanguage) -> String {
        isZh(lang) ? "eta-bar · 空闲" : "eta-bar · Idle"
    }

    static func notchIdleRight(_ lang: ResolvedLanguage) -> String {
        isZh(lang) ? "空闲" : "Idle"
    }

    static func collapseTooltip(_ lang: ResolvedLanguage) -> String {
        isZh(lang) ? "收起为紧凑胶囊" : "Collapse to compact pill"
    }

    static func expandTooltip(_ lang: ResolvedLanguage) -> String {
        isZh(lang) ? "点击展开 eta-bar" : "Click to expand eta-bar"
    }
}
