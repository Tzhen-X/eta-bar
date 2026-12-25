import Foundation

/// Top-level `schemaVersion: 1` snapshot emitted by `eta-bar snapshot --json` and `eta-bar watch`.
public struct EtaSnapshot: Codable, Sendable, Equatable {
    public let schemaVersion: Int
    public let generatedAt: String
    public let tasks: [TaskSnapshot]

    public init(schemaVersion: Int = 1, generatedAt: String, tasks: [TaskSnapshot]) {
        self.schemaVersion = schemaVersion
        self.generatedAt = generatedAt
        self.tasks = tasks
    }

    public static func empty(generatedAt: Date = Date()) -> EtaSnapshot {
        EtaSnapshot(
            schemaVersion: 1,
            generatedAt: SnapshotDateParser.formatISO8601(generatedAt),
            tasks: []
        )
    }

    public var generatedDate: Date? {
        SnapshotDateParser.parseISO8601(generatedAt)
    }
}

public enum TaskSource: String, Codable, Sendable, Equatable {
    case mcp
    case t3
    case merged
    case unknown

    public init(from decoder: Decoder) throws {
        let container = try decoder.singleValueContainer()
        let raw = try container.decode(String.self)
        self = TaskSource(rawValue: raw) ?? .unknown
    }
}

public enum TaskStatus: String, Codable, Sendable, Equatable {
    case working
    case waitingUser = "waiting_user"
    case waitingBackground = "waiting_background"
    case done
    case failed
    case interrupted

    public var isTerminal: Bool {
        switch self {
        case .done, .failed, .interrupted:
            return true
        case .working, .waitingUser, .waitingBackground:
            return false
        }
    }

    public var isFailureOrInterrupted: Bool {
        self == .failed || self == .interrupted
    }
}

public enum PercentSource: String, Codable, Sendable, Equatable {
    case mcp
    case plan
    case none

    public init(from decoder: Decoder) throws {
        let container = try decoder.singleValueContainer()
        let raw = try container.decode(String.self)
        self = PercentSource(rawValue: raw) ?? .none
    }
}

public enum EtaConfidence: String, Codable, Sendable, Equatable {
    case low
    case medium
    case stalled
    case indeterminate

    public init(from decoder: Decoder) throws {
        let container = try decoder.singleValueContainer()
        let raw = try container.decode(String.self)
        self = EtaConfidence(rawValue: raw) ?? .indeterminate
    }
}

public struct EtaEstimate: Codable, Sendable, Equatable {
    public let label: String
    public let minMinutes: Double?
    public let maxMinutes: Double?
    public let confidence: EtaConfidence
    public let scopeExpanded: Bool

    public init(
        label: String,
        minMinutes: Double? = nil,
        maxMinutes: Double? = nil,
        confidence: EtaConfidence = .indeterminate,
        scopeExpanded: Bool = false
    ) {
        self.label = label
        self.minMinutes = minMinutes
        self.maxMinutes = maxMinutes
        self.confidence = confidence
        self.scopeExpanded = scopeExpanded
    }
}

public struct SubagentSnapshot: Codable, Sendable, Equatable, Identifiable {
    public let id: String
    public let title: String
    public let agent: String
    public let status: TaskStatus
    public let percent: Double?
    public let etaLabel: String?
    public let startedAt: String?
    public let updatedAt: String?

    public init(
        id: String,
        title: String,
        agent: String,
        status: TaskStatus,
        percent: Double? = nil,
        etaLabel: String? = nil,
        startedAt: String? = nil,
        updatedAt: String? = nil
    ) {
        self.id = id
        self.title = title
        self.agent = agent
        self.status = status
        self.percent = percent
        self.etaLabel = etaLabel
        self.startedAt = startedAt
        self.updatedAt = updatedAt
    }

    public var clampedPercent: Int? {
        guard let percent, percent.isFinite else { return nil }
        return min(100, max(0, Int(percent.rounded())))
    }

    public var rightReadout: String {
        rightReadout(in: .english)
    }

    public func rightReadout(in language: ResolvedLanguage) -> String {
        if let pct = clampedPercent {
            return "\(pct)%"
        }
        if let etaLabel, !etaLabel.isEmpty {
            return CoreStrings.etaLabel(etaLabel, in: language)
        }
        switch (status, language) {
        case (.done, _): return "100%"
        case (.failed, .english): return "failed"
        case (.failed, .simplifiedChinese): return "失败"
        case (.interrupted, .english): return "stopped"
        case (.interrupted, .simplifiedChinese): return "已中止"
        case (.waitingUser, .english), (.waitingBackground, .english): return "waiting"
        case (.waitingUser, .simplifiedChinese), (.waitingBackground, .simplifiedChinese): return "等待中"
        case (.working, .english): return "estimating"
        case (.working, .simplifiedChinese): return "估算中"
        }
    }
}

public struct PlanStepSnapshot: Codable, Sendable, Equatable, Identifiable {
    public let id: String
    public let text: String
    public let status: String
    public let durationMs: Double?

    public init(id: String, text: String, status: String, durationMs: Double? = nil) {
        self.id = id
        self.text = text
        self.status = status
        self.durationMs = durationMs
    }
}

public struct TaskSnapshot: Codable, Sendable, Equatable, Identifiable {
    public let id: String
    public let source: TaskSource
    public let title: String
    public let agent: String
    public let status: TaskStatus
    public let percent: Double?
    public let percentSource: PercentSource
    public let stage: String?
    public let eta: EtaEstimate
    public let stalled: Bool
    public let stalledForMs: Double
    public let elapsedMs: Double
    public let startedAt: String
    public let updatedAt: String
    public let needsAttention: Bool
    public let seenByUser: Bool?
    public let subagents: [SubagentSnapshot]
    public let planSteps: [PlanStepSnapshot]
    public let cwd: String?
    public let threadId: String?
    public let environmentId: String?
    public let environmentLabel: String?
    public let isRemote: Bool

    public init(
        id: String,
        source: TaskSource = .mcp,
        title: String,
        agent: String = "mcp",
        status: TaskStatus = .working,
        percent: Double? = nil,
        percentSource: PercentSource = .none,
        stage: String? = nil,
        eta: EtaEstimate = EtaEstimate(label: "estimating"),
        stalled: Bool = false,
        stalledForMs: Double = 0,
        elapsedMs: Double = 0,
        startedAt: String = "2026-12-06T08:00:00.000Z",
        updatedAt: String = "2026-12-06T08:00:00.000Z",
        needsAttention: Bool = false,
        seenByUser: Bool? = nil,
        subagents: [SubagentSnapshot] = [],
        planSteps: [PlanStepSnapshot] = [],
        cwd: String? = nil,
        threadId: String? = nil,
        environmentId: String? = nil,
        environmentLabel: String? = nil,
        isRemote: Bool = false
    ) {
        self.id = id
        self.source = source
        self.title = title
        self.agent = agent
        self.status = status
        self.percent = percent
        self.percentSource = percentSource
        self.stage = stage
        self.eta = eta
        self.stalled = stalled
        self.stalledForMs = stalledForMs
        self.elapsedMs = elapsedMs
        self.startedAt = startedAt
        self.updatedAt = updatedAt
        self.needsAttention = needsAttention
        self.seenByUser = seenByUser
        self.subagents = subagents
        self.planSteps = planSteps
        self.cwd = cwd
        self.threadId = threadId
        self.environmentId = environmentId
        self.environmentLabel = environmentLabel
        self.isRemote = isRemote
    }

    private enum CodingKeys: String, CodingKey {
        case id, source, title, agent, status, percent, percentSource, stage, eta
        case stalled, stalledForMs, elapsedMs, startedAt, updatedAt
        case needsAttention, seenByUser, subagents, planSteps, cwd, threadId
        case environmentId, environmentLabel, isRemote
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.id = try c.decode(String.self, forKey: .id)
        self.source = try c.decode(TaskSource.self, forKey: .source)
        self.title = try c.decode(String.self, forKey: .title)
        self.agent = try c.decode(String.self, forKey: .agent)
        self.status = try c.decode(TaskStatus.self, forKey: .status)
        self.percent = try c.decodeIfPresent(Double.self, forKey: .percent)
        self.percentSource = try c.decode(PercentSource.self, forKey: .percentSource)
        self.stage = try c.decodeIfPresent(String.self, forKey: .stage)
        self.eta = try c.decode(EtaEstimate.self, forKey: .eta)
        self.stalled = try c.decode(Bool.self, forKey: .stalled)
        self.stalledForMs = try c.decode(Double.self, forKey: .stalledForMs)
        self.elapsedMs = try c.decode(Double.self, forKey: .elapsedMs)
        self.startedAt = try c.decode(String.self, forKey: .startedAt)
        self.updatedAt = try c.decode(String.self, forKey: .updatedAt)
        self.needsAttention = try c.decode(Bool.self, forKey: .needsAttention)
        self.seenByUser = try c.decodeIfPresent(Bool.self, forKey: .seenByUser)
        self.subagents = try c.decodeIfPresent([SubagentSnapshot].self, forKey: .subagents) ?? []
        self.planSteps = try c.decodeIfPresent([PlanStepSnapshot].self, forKey: .planSteps) ?? []
        self.cwd = try c.decodeIfPresent(String.self, forKey: .cwd)
        self.threadId = try c.decodeIfPresent(String.self, forKey: .threadId)
        self.environmentId = try c.decodeIfPresent(String.self, forKey: .environmentId)
        self.environmentLabel = try c.decodeIfPresent(String.self, forKey: .environmentLabel)
        self.isRemote = try c.decodeIfPresent(Bool.self, forKey: .isRemote) ?? false
    }

    public var trimmedEnvironmentLabel: String? {
        guard let raw = environmentLabel?.trimmingCharacters(in: .whitespacesAndNewlines),
              !raw.isEmpty else {
            return nil
        }
        return raw
    }

    public var clampedPercent: Int? {
        guard let percent, percent.isFinite else { return nil }
        return min(100, max(0, Int(percent.rounded())))
    }

    public var updatedDate: Date? {
        SnapshotDateParser.parseISO8601(updatedAt)
    }

    public func effectiveStalledForMs(
        relativeTo now: Date? = nil,
        snapshotGeneratedAt: Date? = nil
    ) -> Double {
        let base = max(0, stalledForMs)
        guard stalled, let now, let snapshotGeneratedAt else {
            return base
        }
        return base + max(0, now.timeIntervalSince(snapshotGeneratedAt) * 1000.0)
    }

    /// Formats stall duration as `"Stalled <1m"`, `"Stalled 4m"`, `"Stalled 1h"`, or `"Stalled 2h15m"`
    /// (or Simplified Chinese equivalents when `language == .simplifiedChinese`).
    public var stalledReadout: String {
        stalledReadout(relativeTo: nil, snapshotGeneratedAt: nil, language: .english)
    }

    public func stalledReadout(
        relativeTo now: Date?,
        snapshotGeneratedAt: Date?,
        language: ResolvedLanguage = .english
    ) -> String {
        let effectiveMs = effectiveStalledForMs(relativeTo: now, snapshotGeneratedAt: snapshotGeneratedAt)
        let minutes = Int(floor(effectiveMs / 60_000.0))
        return CoreStrings.stalledReadout(minutes: minutes, in: language)
    }

    /// Primary right-hand readout for Compact Pill and Notch Wing.
    public var compactReadout: String {
        compactReadout(relativeTo: nil, snapshotGeneratedAt: nil, language: .english)
    }

    public func compactReadout(
        relativeTo now: Date?,
        snapshotGeneratedAt: Date?,
        language: ResolvedLanguage = .english
    ) -> String {
        if status == .waitingUser {
            return language == .simplifiedChinese ? "待确认" : "Approval"
        }
        if stalled {
            return stalledReadout(relativeTo: now, snapshotGeneratedAt: snapshotGeneratedAt, language: language)
        }
        switch status {
        case .failed:
            return language == .simplifiedChinese ? "失败" : "Failed"
        case .interrupted:
            return language == .simplifiedChinese ? "已中止" : "Stopped"
        case .done:
            return language == .simplifiedChinese ? "已完成" : "Done"
        case .waitingBackground:
            return language == .simplifiedChinese ? "等待中" : "Waiting"
        case .working:
            return CoreStrings.etaLabel(eta.label, in: language)
        case .waitingUser:
            return language == .simplifiedChinese ? "待确认" : "Approval"
        }
    }

    /// Short waiting reason for `waiting_user` banners.
    public var waitingReason: String {
        waitingReason(in: .english)
    }

    public func waitingReason(in language: ResolvedLanguage) -> String {
        if let stage, !stage.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            return stage
        }
        return language == .simplifiedChinese ? "需要确认" : "Needs approval"
    }

    /// Relative completion age string (e.g. `"12s ago"`, `"2m ago"`, or `"12秒前"`) for quiet terminal notices.
    public func relativeAgeLabel(relativeTo now: Date, language: ResolvedLanguage = .english) -> String {
        guard let updated = updatedDate else {
            return CoreStrings.relativeAge(seconds: 0, hasUpdated: false, in: language)
        }
        let seconds = max(0, Int(floor(now.timeIntervalSince(updated))))
        return CoreStrings.relativeAge(seconds: seconds, hasUpdated: true, in: language)
    }

    public func localizedEtaLabel(in language: ResolvedLanguage) -> String {
        CoreStrings.etaLabel(eta.label, in: language)
    }
}

public enum SnapshotDateParser {
    public static func parseISO8601(_ value: String) -> Date? {
        let withFraction = ISO8601DateFormatter()
        withFraction.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let parsed = withFraction.date(from: value) {
            return parsed
        }
        let standard = ISO8601DateFormatter()
        standard.formatOptions = [.withInternetDateTime]
        return standard.date(from: value)
    }

    public static func formatISO8601(_ date: Date) -> String {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return formatter.string(from: date)
    }
}
