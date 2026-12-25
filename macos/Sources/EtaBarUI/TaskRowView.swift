import EtaBarCore
import SwiftUI

/// Single task block rendered inside the Expanded Floating HUD and Top Notch popover tray.
/// Matches `docs/DESIGN.md` §4.2, §4.5 and `docs/concepts/concept-a-floating-hud.png`.
public struct TaskRowView: View {
    public let task: TaskSnapshot
    public let peakPercent: Int?
    public let referenceNow: Date
    public let snapshotGeneratedAt: Date?
    public let notchStyle: Bool
    public let language: ResolvedLanguage
    public let isSubagentsExpanded: Bool
    public let onToggleSubagents: (() -> Void)?
    public let isShowingAllSubagents: Bool
    public let onToggleShowAllSubagents: (() -> Void)?
    public let onOpen: () -> Void

    @State private var isHovered = false

    public init(
        task: TaskSnapshot,
        peakPercent: Int? = nil,
        referenceNow: Date = Date(),
        snapshotGeneratedAt: Date? = nil,
        notchStyle: Bool = false,
        language: ResolvedLanguage = .english,
        isSubagentsExpanded: Bool = true,
        onToggleSubagents: (() -> Void)? = nil,
        isShowingAllSubagents: Bool = false,
        onToggleShowAllSubagents: (() -> Void)? = nil,
        onOpen: @escaping () -> Void = {}
    ) {
        self.task = task
        self.peakPercent = peakPercent
        self.referenceNow = referenceNow
        self.snapshotGeneratedAt = snapshotGeneratedAt
        self.notchStyle = notchStyle
        self.language = language
        self.isSubagentsExpanded = isSubagentsExpanded
        self.onToggleSubagents = onToggleSubagents
        self.isShowingAllSubagents = isShowingAllSubagents
        self.onToggleShowAllSubagents = onToggleShowAllSubagents
        self.onOpen = onOpen
    }

    private var statusDotColor: Color {
        if task.stalled || task.status == .waitingUser {
            return DesignTokens.accentAttention
        }
        switch task.status {
        case .working, .waitingBackground:
            return DesignTokens.accentProgress
        case .done:
            return DesignTokens.accentDone
        case .failed, .interrupted:
            return DesignTokens.accentFailed
        case .waitingUser:
            return DesignTokens.accentAttention
        }
    }

    public var body: some View {
        if task.status.isTerminal {
            TerminalNoticeView(task: task, referenceNow: referenceNow, language: language, onOpen: onOpen)
        } else if notchStyle {
            notchRowBody
        } else {
            floatingRowBody
        }
    }

    private var subagentPlan: SubagentDisplayPlan {
        TaskOrdering.subagentDisplayPlan(
            for: task.subagents,
            isExpandedAll: isShowingAllSubagents
        )
    }

    // MARK: - Floating Ceramic HUD Row (`concept-a-floating-hud.png`)

    private var floatingRowBody: some View {
        let plan = subagentPlan
        return VStack(alignment: .leading, spacing: 6) {
            Button(action: onOpen) {
                VStack(alignment: .leading, spacing: 6) {
                    // Line 1: 7pt status dot + title on left; bold tabular ETA (or Stalled Xm) on right.
                    HStack(alignment: .firstTextBaseline, spacing: 7) {
                        StatusDotView(color: statusDotColor, size: 7, glowRadius: 4)
                            .alignmentGuide(.firstTextBaseline) { d in d[VerticalAlignment.center] + 3.5 }

                        Text(task.title)
                            .font(DesignTokens.taskTitleFont)
                            .foregroundStyle(DesignTokens.inkPrimary)
                            .lineLimit(1)
                            .truncationMode(.tail)

                        if let envLabel = task.trimmedEnvironmentLabel {
                            EnvironmentTagView(label: envLabel)
                        }

                        Spacer(minLength: 8)

                        if task.stalled {
                            Text(task.stalledReadout(relativeTo: referenceNow, snapshotGeneratedAt: snapshotGeneratedAt, language: language))
                                .font(DesignTokens.compactEtaFont)
                                .foregroundStyle(DesignTokens.accentAttention)
                                .fixedSize()
                        } else if !task.eta.scopeExpanded {
                            Text(headerEtaLabel)
                                .font(DesignTokens.etaHeroFont)
                                .foregroundStyle(DesignTokens.inkPrimary)
                                .fixedSize()
                        }
                    }

                    // Line 2 (indented 14pt to align cleanly with title): stage / scope-expanded caption + percent%.
                    if !task.stalled {
                        HStack(alignment: .firstTextBaseline, spacing: 8) {
                            Text(subtitleText)
                                .font(task.eta.scopeExpanded ? DesignTokens.anomalyCaptionFont : DesignTokens.stageSubtitleFont)
                                .foregroundStyle(DesignTokens.inkSecondary)
                                .lineLimit(1)
                                .truncationMode(.tail)

                            Spacer(minLength: 6)

                            if let pct = task.clampedPercent {
                                Text("\(pct)%")
                                    .font(DesignTokens.percentCaptionFont)
                                    .foregroundStyle(DesignTokens.inkSecondary)
                                    .fixedSize()
                            }
                        }
                        .padding(.leading, DesignTokens.taskContentIndent)
                    }

                    // Line 3 (indented 14pt): 5pt progress bar (or 6pt static diagonal stalled hatch).
                    CeramicProgressBar(
                        percent: task.clampedPercent,
                        stalled: task.stalled,
                        peakPercent: peakPercent,
                        height: task.stalled ? 6 : 5,
                        fillColor: DesignTokens.accentProgress,
                        trackColor: DesignTokens.trackBase,
                        showPeakTick: task.eta.scopeExpanded
                    )
                    .padding(.leading, DesignTokens.taskContentIndent)
                    .padding(.top, task.stalled ? 2 : 1)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)

            // Optional subagent branches indented cleanly under the progress bar (folded beyond 4 rows).
            if !plan.visible.isEmpty {
                VStack(alignment: .leading, spacing: 7) {
                    ForEach(plan.visible) { subagent in
                        Button(action: onOpen) {
                            SubagentRowView(subagent: subagent, compactInline: false, language: language)
                                .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                    }

                    if plan.canToggle {
                        SubagentFoldToggleRow(
                            plan: plan,
                            language: language,
                            action: { onToggleShowAllSubagents?() }
                        )
                    }
                }
                .padding(.leading, DesignTokens.taskContentIndent + 2)
                .padding(.top, 5)
            }
        }
        .padding(.horizontal, 6)
        .padding(.vertical, 4)
        .background(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(Color.white.opacity(isHovered ? 0.05 : 0))
        )
        .onHover { hovering in
            isHovered = hovering
        }
        .accessibilityElement(children: .contain)
        .accessibilityLabel(accessibilitySummary)
    }

    // MARK: - Top Notch Popover Tray Row (`concept-a-notch-ceramic.png`)

    private var notchRowBody: some View {
        let plan = subagentPlan
        return HStack(alignment: .top, spacing: 10) {
            if !task.subagents.isEmpty {
                Button {
                    onToggleSubagents?()
                } label: {
                    Image(systemName: isSubagentsExpanded ? "chevron.down" : "chevron.right")
                        .font(.system(size: 10, weight: .semibold))
                        .foregroundStyle(DesignTokens.inkSecondary)
                        .frame(width: 14, height: 18)
                }
                .buttonStyle(.plain)
            } else {
                StatusDotView(color: statusDotColor, size: 7, glowRadius: 4)
                    .padding(.top, 5)
                    .frame(width: 14)
            }

            VStack(alignment: .leading, spacing: 6) {
                Button(action: onOpen) {
                    VStack(alignment: .leading, spacing: 6) {
                        HStack(alignment: .firstTextBaseline, spacing: 8) {
                            Text(task.title)
                                .font(DesignTokens.taskTitleFont)
                                .foregroundStyle(DesignTokens.inkPrimary)
                                .lineLimit(1)
                                .truncationMode(.tail)

                            if let envLabel = task.trimmedEnvironmentLabel {
                                EnvironmentTagView(label: envLabel)
                            }

                            Spacer(minLength: 8)

                            if task.stalled {
                                Text(task.stalledReadout(relativeTo: referenceNow, snapshotGeneratedAt: snapshotGeneratedAt, language: language))
                                    .font(DesignTokens.compactEtaFont)
                                    .foregroundStyle(DesignTokens.accentAttention)
                                    .fixedSize()
                            } else if task.eta.scopeExpanded {
                                Text(subtitleText)
                                    .font(DesignTokens.anomalyCaptionFont)
                                    .foregroundStyle(DesignTokens.inkSecondary)
                                    .lineLimit(1)
                                    .fixedSize()
                            } else {
                                Text(headerEtaLabel)
                                    .font(DesignTokens.etaHeroFont)
                                    .foregroundStyle(DesignTokens.inkPrimary)
                                    .fixedSize()
                            }
                        }

                        if !task.stalled, !task.eta.scopeExpanded, let stage = nonEmptyStage {
                            Text(stage)
                                .font(DesignTokens.stageSubtitleFont)
                                .foregroundStyle(DesignTokens.inkSecondary)
                                .lineLimit(1)
                                .truncationMode(.tail)
                        }

                        HStack(spacing: 10) {
                            CeramicProgressBar(
                                percent: task.clampedPercent,
                                stalled: task.stalled,
                                peakPercent: peakPercent,
                                height: task.stalled ? 6 : 5,
                                fillColor: DesignTokens.accentProgress,
                                trackColor: DesignTokens.trackBase,
                                showPeakTick: task.eta.scopeExpanded
                            )

                            if !task.stalled, let pct = task.clampedPercent {
                                Text("\(pct)%")
                                    .font(DesignTokens.percentCaptionFont)
                                    .foregroundStyle(DesignTokens.inkSecondary)
                                    .fixedSize()
                                    .frame(minWidth: 32, alignment: .trailing)
                            }
                        }
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)

                if !plan.visible.isEmpty, isSubagentsExpanded {
                    VStack(alignment: .leading, spacing: 5) {
                        HStack(alignment: .top, spacing: 8) {
                            // Clean continuous vertical tree rail matching `concept-a-notch-ceramic.png`.
                            NotchSubagentTreeRail(rowCount: plan.visible.count)
                            VStack(alignment: .leading, spacing: 7) {
                                ForEach(plan.visible) { subagent in
                                    Button(action: onOpen) {
                                        SubagentRowView(subagent: subagent, compactInline: true, language: language)
                                            .contentShape(Rectangle())
                                    }
                                    .buttonStyle(.plain)
                                }
                            }
                        }

                        if plan.canToggle {
                            SubagentFoldToggleRow(
                                plan: plan,
                                language: language,
                                action: { onToggleShowAllSubagents?() }
                            )
                            .padding(.leading, 20)
                        }
                    }
                    .padding(.top, 3)
                }
            }
        }
        .accessibilityElement(children: .contain)
        .accessibilityLabel(accessibilitySummary)
    }

    private var nonEmptyStage: String? {
        guard let stage = task.stage?.trimmingCharacters(in: .whitespacesAndNewlines), !stage.isEmpty else {
            return nil
        }
        return stage
    }

    private var headerEtaLabel: String {
        if task.status == .waitingBackground {
            return language == .simplifiedChinese ? "等待中" : "waiting"
        }
        return task.localizedEtaLabel(in: language)
    }

    private var subtitleText: String {
        if task.eta.scopeExpanded {
            return UiStrings.scopeExpandedCaption(etaLabel: task.localizedEtaLabel(in: language), language)
        }
        if let stage = nonEmptyStage {
            return stage
        }
        if task.status == .waitingBackground {
            return UiStrings.waitingFallback(language)
        }
        return UiStrings.workingFallback(language)
    }

    private var accessibilitySummary: String {
        if task.stalled {
            return "\(task.title), \(task.stalledReadout(relativeTo: referenceNow, snapshotGeneratedAt: snapshotGeneratedAt, language: language))"
        }
        let pctPart = task.clampedPercent.map { "\($0)%" } ?? ""
        return "\(task.title), \(subtitleText), \(headerEtaLabel), \(pctPart)"
    }
}

/// Crisp continuous L-branch tree rail for Notch popover subagents (`concept-a-notch-ceramic.png`).
private struct NotchSubagentTreeRail: View {
    let rowCount: Int

    var body: some View {
        Canvas { context, size in
            guard rowCount > 0 else { return }
            let rowPitch: CGFloat = 22
            let firstY: CGFloat = 7.5
            let x: CGFloat = 3
            let elbowRadius: CGFloat = 3
            let lastY = firstY + CGFloat(rowCount - 1) * rowPitch

            var path = Path()
            path.move(to: CGPoint(x: x, y: 0))
            path.addLine(to: CGPoint(x: x, y: max(firstY, lastY - elbowRadius)))
            path.addQuadCurve(
                to: CGPoint(x: x + elbowRadius, y: lastY),
                control: CGPoint(x: x, y: lastY)
            )
            path.addLine(to: CGPoint(x: size.width, y: lastY))

            if rowCount > 1 {
                for index in 0..<(rowCount - 1) {
                    let y = firstY + CGFloat(index) * rowPitch
                    path.move(to: CGPoint(x: x, y: y))
                    path.addLine(to: CGPoint(x: size.width, y: y))
                }
            }

            context.stroke(
                path,
                with: .color(DesignTokens.branchGuide),
                style: StrokeStyle(lineWidth: 1, lineCap: .round, lineJoin: .round)
            )
        }
        .frame(width: 12, height: CGFloat(max(1, rowCount)) * 22 - 4)
        .accessibilityHidden(true)
    }
}

/// Subtle Obsidian Ceramic inline toggle row for folded subagent lists (> 4 rows).
private struct SubagentFoldToggleRow: View {
    let plan: SubagentDisplayPlan
    let language: ResolvedLanguage
    let action: () -> Void

    @State private var isHovered = false

    private var labelText: String {
        plan.isExpandedAll
            ? CoreStrings.collapseSubagentsLabel(in: language)
            : CoreStrings.hiddenSubagentsSummary(plan, in: language)
    }

    var body: some View {
        Button(action: action) {
            HStack(spacing: 5) {
                Image(systemName: plan.isExpandedAll ? "chevron.down" : "chevron.right")
                    .font(.system(size: 8.5, weight: .semibold))
                    .foregroundStyle(isHovered ? DesignTokens.inkSubtleLight : DesignTokens.inkSecondary)
                    .frame(width: 9)

                Text(labelText)
                    .font(.system(size: 11, weight: .medium).monospacedDigit())
                    .foregroundStyle(isHovered ? DesignTokens.inkSubtleLight : DesignTokens.inkSecondary)
                    .lineLimit(1)
                    .truncationMode(.tail)

                Spacer(minLength: 0)
            }
            .padding(.horizontal, 4)
            .padding(.vertical, 2)
            .background(
                RoundedRectangle(cornerRadius: 5, style: .continuous)
                    .fill(Color.white.opacity(isHovered ? 0.06 : 0))
            )
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hovering in
            isHovered = hovering
        }
        .accessibilityLabel(labelText)
    }
}
