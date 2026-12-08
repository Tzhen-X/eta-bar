import Foundation

public enum ResolvedLanguage: String, Codable, Sendable, Equatable {
    case english = "en"
    case simplifiedChinese = "zh-Hans"
}

public enum AppLanguage: String, Codable, Sendable, CaseIterable, Identifiable {
    case system = "system"
    case english = "en"
    case simplifiedChinese = "zh-Hans"

    public var id: String { rawValue }

    public func resolve(preferredLanguages: [String] = Locale.preferredLanguages) -> ResolvedLanguage {
        switch self {
        case .english:
            return .english
        case .simplifiedChinese:
            return .simplifiedChinese
        case .system:
            let primary = preferredLanguages.first?.lowercased() ?? ""
            return primary.hasPrefix("zh") ? .simplifiedChinese : .english
        }
    }

    public func segmentLabel(in resolved: ResolvedLanguage) -> String {
        switch self {
        case .system:
            return resolved == .simplifiedChinese ? "跟随系统" : "Follow System"
        case .english:
            return "English"
        case .simplifiedChinese:
            return "简体中文"
        }
    }
}

public enum CoreStrings {
    public static func etaLabel(_ raw: String, in language: ResolvedLanguage) -> String {
        guard language == .simplifiedChinese else { return raw }
        switch raw {
        case "estimating": return "估算中"
        case "waiting": return "等待中"
        case "done": return "已完成"
        case "stalled": return "停滞"
        default: return raw
        }
    }

    public static func stalledReadout(minutes: Int, in language: ResolvedLanguage) -> String {
        let prefix = language == .simplifiedChinese ? "停滞" : "Stalled"
        if minutes < 1 {
            return "\(prefix) <1m"
        }
        if minutes < 60 {
            return "\(prefix) \(minutes)m"
        }
        let hours = minutes / 60
        let rem = minutes % 60
        return rem == 0 ? "\(prefix) \(hours)h" : "\(prefix) \(hours)h\(rem)m"
    }

    public static func relativeAge(seconds: Int, hasUpdated: Bool, in language: ResolvedLanguage) -> String {
        if !hasUpdated || seconds < 5 {
            return language == .simplifiedChinese ? "刚刚" : "just now"
        }
        if seconds < 60 {
            return language == .simplifiedChinese ? "\(seconds)秒前" : "\(seconds)s ago"
        }
        let minutes = seconds / 60
        if minutes < 60 {
            return language == .simplifiedChinese ? "\(minutes)分钟前" : "\(minutes)m ago"
        }
        let hours = minutes / 60
        return language == .simplifiedChinese ? "\(hours)小时前" : "\(hours)h ago"
    }
}
