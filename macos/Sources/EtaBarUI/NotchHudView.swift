import EtaBarCore
import SwiftUI

/// Optional Secondary Mode — Top Notch / Screen-Edge Dock (`docs/DESIGN.md` §4.7, `concept-a-notch-ceramic.png`).
/// Shares the exact same color tokens, typography, and task rows as the Floating HUD.
public struct NotchHudRootView: View {
    @Bindable public var store: HudStore
    public let notchGapWidth: CGFloat
    public let notchHeight: CGFloat
    public let useSystemBackdrop: Bool

    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    public init(
        store: HudStore,
        notchGapWidth: CGFloat = 112,
        notchHeight: CGFloat = 34,
        useSystemBackdrop: Bool = true
    ) {
        self.store = store
        self.notchGapWidth = notchGapWidth
        self.notchHeight = max(32, notchHeight)
        self.useSystemBackdrop = useSystemBackdrop
    }

    public var body: some View {
        VStack(alignment: .center, spacing: 10) {
            NotchWingBarView(
                representative: store.compactRepresentative,
                attentionCount: store.attentionCount,
                referenceNow: store.referenceNow,
                snapshotGeneratedAt: store.displayedSnapshot.generatedDate,
                notchGapWidth: notchGapWidth,
                barHeight: notchHeight,
                language: store.resolvedLanguage,
                onTogglePopover: {
                    store.isNotchPopoverExpanded.toggle()
                }
            )

            if store.isNotchPopoverExpanded && !store.isIdle {
                NotchPopoverStackView(
                    store: store,
                    useSystemBackdrop: useSystemBackdrop
                )
                .transition(.opacity.combined(with: .move(edge: .top)))
            }
        }
        .padding(.bottom, 36)
        .padding(.horizontal, 32)
        .animation(
            reduceMotion
                ? .easeInOut(duration: 0.15)
                : .spring(response: 0.26, dampingFraction: 0.86),
            value: store.isNotchPopoverExpanded
        )
        .contextMenu {
            HudContextMenuItems(store: store)
        }
    }
}

/// Pure `#000000` top bezel wing bar fusing cleanly with the MacBook hardware camera notch
/// (or top screen edge on non-notch displays).
public struct NotchWingBarView: View {
    public let representative: TaskSnapshot?
    public let attentionCount: Int
    public let referenceNow: Date
    public let snapshotGeneratedAt: Date?
    public let notchGapWidth: CGFloat
    public let barHeight: CGFloat
    public let language: ResolvedLanguage
    public let onTogglePopover: () -> Void

    public init(
        representative: TaskSnapshot?,
        attentionCount: Int,
        referenceNow: Date = Date(),
        snapshotGeneratedAt: Date? = nil,
        notchGapWidth: CGFloat = 112,
        barHeight: CGFloat = 34,
        language: ResolvedLanguage = .english,
        onTogglePopover: @escaping () -> Void = {}
    ) {
        self.representative = representative
        self.attentionCount = attentionCount
        self.referenceNow = referenceNow
        self.snapshotGeneratedAt = snapshotGeneratedAt
        self.notchGapWidth = notchGapWidth
        self.barHeight = max(32, barHeight)
        self.language = language
        self.onTogglePopover = onTogglePopover
    }

    private var wingFillColor: Color {
        guard let rep = representative else { return DesignTokens.accentProgress }
        if rep.status == .waitingUser || rep.stalled {
            return DesignTokens.accentAttention
        }
        if rep.status == .done {
            return DesignTokens.accentDone
        }
        if rep.status.isFailureOrInterrupted {
            return DesignTokens.accentFailed
        }
        return DesignTokens.accentProgress
    }

    public var body: some View {
        Button(action: onTogglePopover) {
            HStack(spacing: 0) {
                // Left wing: highest-urgency task title + bottom 2.5pt progress hairline.
                VStack(alignment: .leading, spacing: 4) {
                    HStack(spacing: 6) {
                        if let rep = representative, (rep.status == .waitingUser || rep.stalled) {
                            StatusDotView(color: DesignTokens.accentAttention, size: 6.5, glowRadius: 3)
                        }
                        Text(representative?.title ?? "eta-bar")
                            .font(DesignTokens.compactTitleFont)
                            .foregroundStyle(representative == nil ? DesignTokens.inkSecondary : DesignTokens.inkPrimary)
                            .lineLimit(1)
                            .truncationMode(.tail)

                        if let envLabel = representative?.trimmedEnvironmentLabel {
                            EnvironmentTagView(label: envLabel, compact: true)
                        }
                    }

                    if let rep = representative {
                        CeramicProgressBar(
                            percent: rep.status == .waitingUser ? (rep.clampedPercent ?? 100) : rep.clampedPercent,
                            stalled: rep.stalled,
                            peakPercent: nil,
                            height: 2.5,
                            fillColor: wingFillColor,
                            trackColor: DesignTokens.trackBaseCompact,
                            showPeakTick: false
                        )
                    }
                }
                .padding(.leading, 18)
                .padding(.trailing, 10)
                .frame(width: 144, alignment: .leading)

                // Center camera-notch spacer.
                Spacer()
                    .frame(width: notchGapWidth)

                // Right wing: bold tabular ETA readout + crisp red attention indicator when needed.
                HStack(spacing: 7) {
                    Spacer(minLength: 0)
                    Text(
                        representative?.compactReadout(
                            relativeTo: referenceNow,
                            snapshotGeneratedAt: snapshotGeneratedAt,
                            language: language
                        ) ?? UiStrings.notchIdleRight(language)
                    )
                        .font(DesignTokens.compactEtaFont)
                        .foregroundStyle(
                            representative == nil
                                ? DesignTokens.inkSecondary
                                : (representative?.status == .waitingUser || representative?.stalled == true
                                    ? DesignTokens.accentAttention
                                    : DesignTokens.inkPrimary)
                        )
                        .fixedSize()

                    if attentionCount > 0 {
                        AttentionBadgeView(count: attentionCount, cutoutColor: DesignTokens.surfaceBezel, language: language)
                    }
                }
                .padding(.leading, 10)
                .padding(.trailing, 18)
                .frame(width: 144, alignment: .trailing)
            }
            .frame(height: barHeight)
            .background(
                NotchBezelShape(bottomCornerRadius: 14)
                    .fill(DesignTokens.surfaceBezel)
            )
            .overlay(
                NotchBezelOutlineShape(bottomCornerRadius: 14)
                    .stroke(DesignTokens.borderSpecular, lineWidth: 0.75)
            )
            .shadow(color: Color.black.opacity(0.42), radius: 10, x: 0, y: 4)
        }
        .buttonStyle(.plain)
        .accessibilityLabel(accessibilitySummary)
    }

    private var accessibilitySummary: String {
        if let rep = representative {
            let readout = rep.compactReadout(
                relativeTo: referenceNow,
                snapshotGeneratedAt: snapshotGeneratedAt,
                language: language
            )
            return language == .simplifiedChinese
                ? "eta-bar 顶部刘海停靠栏，\(rep.title)，\(readout)，\(attentionCount) 项待关注"
                : "eta-bar top notch dock, \(rep.title), \(readout), \(attentionCount) attention items"
        }
        return language == .simplifiedChinese
            ? "eta-bar 顶部刘海停靠栏，空闲"
            : "eta-bar top notch dock, idle"
    }
}

/// Click-to-expand `344pt` obsidian ceramic popover tray + detached amber `waiting_user` banner
/// matching `docs/concepts/concept-a-notch-ceramic.png`.
public struct NotchPopoverStackView: View {
    @Bindable public var store: HudStore
    public let useSystemBackdrop: Bool

    public init(store: HudStore, useSystemBackdrop: Bool = true) {
        self.store = store
        self.useSystemBackdrop = useSystemBackdrop
    }

    public var body: some View {
        VStack(alignment: .center, spacing: 10) {
            if !store.nonWaitingTasks.isEmpty {
                let remainingTasks = store.nonWaitingTasks
                CappedScrollContainer(maxHeight: DesignTokens.expandedMaxHeight - 28) {
                    VStack(alignment: .leading, spacing: 0) {
                        ForEach(Array(remainingTasks.enumerated()), id: \.element.id) { index, task in
                            if index > 0 {
                                if remainingTasks[index - 1].status.isTerminal && task.status.isTerminal {
                                    Spacer(minLength: 0)
                                        .frame(height: 8)
                                } else {
                                    Rectangle()
                                        .fill(DesignTokens.dividerHairline)
                                        .frame(height: 1)
                                        .padding(.vertical, 12)
                                }
                            }

                            TaskRowView(
                                task: task,
                                peakPercent: store.peakPercent(for: task),
                                referenceNow: store.referenceNow,
                                snapshotGeneratedAt: store.displayedSnapshot.generatedDate,
                                notchStyle: true,
                                language: store.resolvedLanguage,
                                isSubagentsExpanded: store.isSubagentSectionExpanded(for: task.id),
                                onToggleSubagents: {
                                    store.toggleSubagentSection(for: task.id)
                                },
                                isShowingAllSubagents: store.isShowingAllSubagents(for: task.id),
                                onToggleShowAllSubagents: {
                                    store.toggleShowAllSubagents(for: task.id)
                                },
                                onOpen: { store.openTask(task) }
                            )
                        }
                    }
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 14)
                .frame(width: DesignTokens.notchPopoverWidth)
                .background(
                    ceramicCardBackground(cornerRadius: DesignTokens.expandedCornerRadius, useSystemBackdrop: useSystemBackdrop)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: DesignTokens.expandedCornerRadius, style: .continuous)
                        .strokeBorder(DesignTokens.borderSpecular, lineWidth: 1)
                )
                .shadow(color: Color.black.opacity(0.38), radius: 12, x: 0, y: 7)
            }

            // Detached glowing amber banner(s) matching `concept-a-notch-ceramic.png`.
            ForEach(store.waitingUserTasks) { waitingTask in
                WaitingBannerView(task: waitingTask, singleLineLayout: true, language: store.resolvedLanguage) {
                    store.openTask(waitingTask)
                }
                .frame(width: DesignTokens.notchPopoverWidth)
                .shadow(color: Color.black.opacity(0.38), radius: 12, x: 0, y: 7)
            }
        }
    }
}

/// Top-flush notch bezel silhouette with smooth concave-free rounded bottom corners.
public struct NotchBezelShape: Shape {
    public let bottomCornerRadius: CGFloat

    public init(bottomCornerRadius: CGFloat = 14) {
        self.bottomCornerRadius = bottomCornerRadius
    }

    public func path(in rect: CGRect) -> Path {
        let r = min(bottomCornerRadius, rect.height, rect.width / 2)
        var path = Path()
        path.move(to: CGPoint(x: rect.minX, y: rect.minY))
        path.addLine(to: CGPoint(x: rect.maxX, y: rect.minY))
        path.addLine(to: CGPoint(x: rect.maxX, y: rect.maxY - r))
        path.addQuadCurve(
            to: CGPoint(x: rect.maxX - r, y: rect.maxY),
            control: CGPoint(x: rect.maxX, y: rect.maxY)
        )
        path.addLine(to: CGPoint(x: rect.minX + r, y: rect.maxY))
        path.addQuadCurve(
            to: CGPoint(x: rect.minX, y: rect.maxY - r),
            control: CGPoint(x: rect.minX, y: rect.maxY)
        )
        path.closeSubpath()
        return path
    }
}

/// Open-top outline matching `NotchBezelShape` so the bezel fuses into the top screen edge without a top seam.
public struct NotchBezelOutlineShape: Shape {
    public let bottomCornerRadius: CGFloat

    public init(bottomCornerRadius: CGFloat = 14) {
        self.bottomCornerRadius = bottomCornerRadius
    }

    public func path(in rect: CGRect) -> Path {
        let r = min(bottomCornerRadius, rect.height, rect.width / 2)
        var path = Path()
        path.move(to: CGPoint(x: rect.minX, y: rect.minY))
        path.addLine(to: CGPoint(x: rect.minX, y: rect.maxY - r))
        path.addQuadCurve(
            to: CGPoint(x: rect.minX + r, y: rect.maxY),
            control: CGPoint(x: rect.minX, y: rect.maxY)
        )
        path.addLine(to: CGPoint(x: rect.maxX - r, y: rect.maxY))
        path.addQuadCurve(
            to: CGPoint(x: rect.maxX, y: rect.maxY - r),
            control: CGPoint(x: rect.maxX, y: rect.maxY)
        )
        path.addLine(to: CGPoint(x: rect.maxX, y: rect.minY))
        return path
    }
}
