import EtaBarCore
import SwiftUI

/// Root view for Floating Window mode: switches cleanly between Expanded Ceramic Card (`320pt`),
/// Compact Floating Pill (`268×40pt` with red attention badge & transient 5s alert drop),
/// and optional Quiet Resting Pill (`108×28pt`).
public struct FloatingHudRootView: View {
    @Bindable public var store: HudStore
    public let useSystemBackdrop: Bool

    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    public init(store: HudStore, useSystemBackdrop: Bool = true) {
        self.store = store
        self.useSystemBackdrop = useSystemBackdrop
    }

    public var body: some View {
        Group {
            if store.isTransientDropOnly, let transient = store.transientWaitingBannerTask {
                TransientAlertDropView(task: transient, useSystemBackdrop: useSystemBackdrop, language: store.resolvedLanguage) {
                    store.openTask(transient)
                }
            } else if store.isIdle {
                if let transient = store.transientWaitingBannerTask {
                    TransientAlertDropView(task: transient, useSystemBackdrop: useSystemBackdrop, language: store.resolvedLanguage) {
                        store.openTask(transient)
                    }
                } else {
                    RestingIdlePillView(
                        useSystemBackdrop: useSystemBackdrop,
                        language: store.resolvedLanguage,
                        onExpand: { store.expandFromCompact() }
                    )
                }
            } else if store.presentationMode == .compact {
                VStack(alignment: .trailing, spacing: 8) {
                    if let transient = store.transientWaitingBannerTask {
                        TransientAlertDropView(task: transient, useSystemBackdrop: useSystemBackdrop, language: store.resolvedLanguage) {
                            store.openTask(transient)
                        }
                    }

                    if let representative = store.compactRepresentative {
                        CompactFloatingPillView(
                            task: representative,
                            additionalCount: store.additionalTaskCount,
                            attentionCount: store.attentionCount,
                            referenceNow: store.referenceNow,
                            snapshotGeneratedAt: store.displayedSnapshot.generatedDate,
                            useSystemBackdrop: useSystemBackdrop,
                            language: store.resolvedLanguage,
                            onExpand: { store.expandFromCompact() }
                        )
                    }
                }
            } else {
                ExpandedFloatingHudView(
                    store: store,
                    useSystemBackdrop: useSystemBackdrop
                )
            }
        }
        .padding(DesignTokens.floatingOuterInsets)
        .animation(
            reduceMotion
                ? .easeInOut(duration: 0.15)
                : .spring(response: 0.26, dampingFraction: 0.86),
            value: store.presentationMode
        )
        .onHover { hovering in
            store.isHovered = hovering
        }
        .contextMenu {
            HudContextMenuItems(store: store)
        }
    }
}

/// Expanded `320pt` Obsidian Ceramic Floating HUD (`docs/DESIGN.md` §4.1–§4.2, `concept-a-floating-hud.png`).
public struct ExpandedFloatingHudView: View {
    @Bindable public var store: HudStore
    public let useSystemBackdrop: Bool

    @State private var isHeaderHovered = false
    @State private var isCollapseHovered = false

    public init(store: HudStore, useSystemBackdrop: Bool = true) {
        self.store = store
        self.useSystemBackdrop = useSystemBackdrop
    }

    private static let maxBodyHeight: CGFloat = DesignTokens.expandedMaxHeight - 38

    public var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            // Minimal top grab bar (`height: 22pt`): AppKit drag handle + centered 32x3.5pt capsule + `—` collapse toggle.
            ZStack {
                if useSystemBackdrop {
                    WindowDragHandleOverlay(onDoubleClick: {
                        store.collapseToCompact()
                    })
                }

                Capsule(style: .continuous)
                    .fill(isHeaderHovered ? DesignTokens.grabCapsuleHover : DesignTokens.grabCapsule)
                    .frame(width: 32, height: 3.5)
                    .allowsHitTesting(false)

                HStack {
                    Spacer()
                    Button {
                        store.collapseToCompact()
                    } label: {
                        // Crisp horizontal collapse dash (`—`) matching `concept-a-floating-hud.png`.
                        Capsule(style: .continuous)
                            .fill(isCollapseHovered ? DesignTokens.inkPrimary : DesignTokens.inkSecondary)
                            .frame(width: 10, height: 1.5)
                            .frame(width: 22, height: 18)
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .help(UiStrings.collapseTooltip(store.resolvedLanguage))
                    .accessibilityLabel(UiStrings.collapseTooltip(store.resolvedLanguage))
                    .onHover { hovering in
                        isCollapseHovered = hovering
                    }
                }
            }
            .frame(height: 22)
            .padding(.horizontal, 10)
            .padding(.top, 2)
            .contentShape(Rectangle())
            .onHover { hovering in
                isHeaderHovered = hovering
            }

            // Pinned waiting_user banners stay outside the scrolling task body so newly arriving approvals
            // are never hidden above a scrolled viewport (`docs/DESIGN.md` §4.4), while the combined
            // header + body still caps cleanly at `DesignTokens.expandedMaxHeight`.
            PinnedTopBodyLayout(maxHeight: Self.maxBodyHeight) {
                pinnedWaitingHeader
                scrollableNonWaitingBody
            }
            .padding(.horizontal, 12)
            .padding(.top, 2)
            .padding(.bottom, 12)
        }
        .frame(width: DesignTokens.expandedWidth)
        .background(
            ceramicCardBackground(cornerRadius: DesignTokens.expandedCornerRadius, useSystemBackdrop: useSystemBackdrop)
        )
        .overlay(
            RoundedRectangle(cornerRadius: DesignTokens.expandedCornerRadius, style: .continuous)
                .strokeBorder(DesignTokens.borderSpecular, lineWidth: 1)
        )
        .shadow(color: Color.black.opacity(0.36), radius: 12, x: 0, y: 7)
    }

    private var pinnedWaitingHeader: some View {
        Group {
            if !store.waitingUserTasks.isEmpty {
                let hasNonWaiting = !store.nonWaitingTasks.isEmpty
                let waitingCap = hasNonWaiting ? min(Self.maxBodyHeight * 0.45, 180) : Self.maxBodyHeight
                VStack(alignment: .leading, spacing: 0) {
                    CappedScrollContainer(maxHeight: waitingCap) {
                        VStack(alignment: .leading, spacing: 8) {
                            ForEach(store.waitingUserTasks) { waitingTask in
                                WaitingBannerView(task: waitingTask, language: store.resolvedLanguage) {
                                    store.openTask(waitingTask)
                                }
                            }
                        }
                    }

                    if hasNonWaiting {
                        hudDivider
                    }
                }
            }
        }
    }

    private var scrollableNonWaitingBody: some View {
        Group {
            if !store.nonWaitingTasks.isEmpty {
                CappedScrollContainer(maxHeight: Self.maxBodyHeight) {
                    nonWaitingTaskStackContent
                }
            }
        }
    }

    private var nonWaitingTaskStackContent: some View {
        VStack(alignment: .leading, spacing: 0) {
            // Remaining urgency-ordered tasks (`stalled` -> unviewed `failed` -> `working` -> `waiting_background` -> unviewed `done`).
            let remainingTasks = store.nonWaitingTasks
            ForEach(Array(remainingTasks.enumerated()), id: \.element.id) { index, task in
                if index > 0 {
                    if remainingTasks[index - 1].status.isTerminal && task.status.isTerminal {
                        Spacer(minLength: 0)
                            .frame(height: 6)
                    } else {
                        hudDivider
                    }
                }

                TaskRowView(
                    task: task,
                    peakPercent: store.peakPercent(for: task),
                    referenceNow: store.referenceNow,
                    snapshotGeneratedAt: store.displayedSnapshot.generatedDate,
                    notchStyle: false,
                    language: store.resolvedLanguage,
                    isShowingAllSubagents: store.isShowingAllSubagents(for: task.id),
                    onToggleShowAllSubagents: {
                        store.toggleShowAllSubagents(for: task.id)
                    },
                    onOpen: { store.openTask(task) }
                )
            }
        }
    }

    private var hudDivider: some View {
        Rectangle()
            .fill(DesignTokens.dividerHairline)
            .frame(height: 1)
            .padding(.vertical, 10)
    }
}

/// Compact Floating Pill (`268×40pt`) surfacing strictly the single highest-urgency task
/// with a crisp macOS system-red top-right attention badge (`#FF453A`) (`docs/DESIGN.md` §4.3).
public struct CompactFloatingPillView: View {
    public let task: TaskSnapshot
    public let additionalCount: Int
    public let attentionCount: Int
    public let referenceNow: Date
    public let snapshotGeneratedAt: Date?
    public let useSystemBackdrop: Bool
    public let language: ResolvedLanguage
    public let onExpand: () -> Void

    @State private var isHovered = false

    public init(
        task: TaskSnapshot,
        additionalCount: Int,
        attentionCount: Int,
        referenceNow: Date = Date(),
        snapshotGeneratedAt: Date? = nil,
        useSystemBackdrop: Bool = true,
        language: ResolvedLanguage = .english,
        onExpand: @escaping () -> Void = {}
    ) {
        self.task = task
        self.additionalCount = additionalCount
        self.attentionCount = attentionCount
        self.referenceNow = referenceNow
        self.snapshotGeneratedAt = snapshotGeneratedAt
        self.useSystemBackdrop = useSystemBackdrop
        self.language = language
        self.onExpand = onExpand
    }

    private var dotColor: Color {
        if task.status == .waitingUser || task.stalled {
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

    private var barFillColor: Color {
        switch task.status {
        case .waitingUser:
            return DesignTokens.accentAttention
        case .done:
            return DesignTokens.accentDone
        case .failed, .interrupted:
            return DesignTokens.accentFailed
        case .working, .waitingBackground:
            return DesignTokens.accentProgress
        }
    }

    private var readoutColor: Color {
        if task.status == .waitingUser || task.stalled {
            return DesignTokens.accentAttention
        }
        if task.status == .done {
            return DesignTokens.accentDone
        }
        if task.status.isFailureOrInterrupted {
            return DesignTokens.accentFailed
        }
        return DesignTokens.inkPrimary
    }

    public var body: some View {
        pillBody
            .overlay {
                if useSystemBackdrop {
                    DraggableClickOverlay(onClick: onExpand)
                }
            }
            .onHover { hovering in
                isHovered = hovering
            }
            .help(UiStrings.expandTooltip(language))
            .accessibilityAddTraits(.isButton)
            .accessibilityAction { onExpand() }
            .accessibilityLabel(
                language == .simplifiedChinese
                    ? "\(task.title)，\(task.compactReadout(relativeTo: referenceNow, snapshotGeneratedAt: snapshotGeneratedAt, language: language))，\(attentionCount) 项待关注"
                    : "\(task.title), \(task.compactReadout(relativeTo: referenceNow, snapshotGeneratedAt: snapshotGeneratedAt, language: language)), \(attentionCount) attention items"
            )
    }

    private var pillBody: some View {
        HStack(spacing: 9) {
            StatusDotView(color: dotColor, size: 7, glowRadius: 4)

            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 5) {
                    Text(task.title)
                        .font(DesignTokens.compactTitleFont)
                        .foregroundStyle(DesignTokens.inkPrimary)
                        .lineLimit(1)
                        .truncationMode(.tail)

                    if let envLabel = task.trimmedEnvironmentLabel {
                        EnvironmentTagView(label: envLabel, compact: true)
                    }
                }

                CeramicProgressBar(
                    percent: task.status == .waitingUser ? (task.clampedPercent ?? 100) : task.clampedPercent,
                    stalled: task.stalled,
                    peakPercent: nil,
                    height: 3,
                    fillColor: barFillColor,
                    trackColor: DesignTokens.trackBaseCompact,
                    showPeakTick: false
                )
            }
            .frame(maxWidth: .infinity, alignment: .leading)

            HStack(spacing: 6) {
                let readout = task.compactReadout(relativeTo: referenceNow, snapshotGeneratedAt: snapshotGeneratedAt, language: language)
                Text(readout)
                    .font(DesignTokens.compactEtaFont)
                    .foregroundStyle(readoutColor)
                    .fixedSize()

                if additionalCount > 0 {
                    Text("+\(additionalCount)")
                        .font(DesignTokens.extraCountFont)
                        .foregroundStyle(DesignTokens.inkSecondary)
                        .padding(.horizontal, 5)
                        .padding(.vertical, 2)
                        .background(
                            RoundedRectangle(cornerRadius: 5, style: .continuous)
                                .fill(Color.white.opacity(0.10))
                        )
                        .fixedSize()
                }
            }
        }
        .padding(.horizontal, 12)
        .frame(width: DesignTokens.compactWidth, height: DesignTokens.compactHeight)
        .background(
            ceramicCardBackground(cornerRadius: DesignTokens.compactCornerRadius, useSystemBackdrop: useSystemBackdrop)
        )
        .overlay(
            RoundedRectangle(cornerRadius: DesignTokens.compactCornerRadius, style: .continuous)
                .strokeBorder(
                    isHovered ? Color.white.opacity(0.20) : DesignTokens.borderSpecular,
                    lineWidth: 1
                )
        )
        .shadow(color: Color.black.opacity(0.34), radius: 10, x: 0, y: 6)
        .overlay(alignment: .topTrailing) {
            if attentionCount > 0 {
                AttentionBadgeView(count: attentionCount, language: language)
                    .offset(x: 6, y: -6)
            }
        }
    }
}

/// Optional Quiet Resting Pill (`108×28pt`, `0.48` idle opacity brightening to `1.0` on hover).
public struct RestingIdlePillView: View {
    public let useSystemBackdrop: Bool
    public let language: ResolvedLanguage
    public let onExpand: () -> Void

    @State private var isHovered = false

    public init(useSystemBackdrop: Bool = true, language: ResolvedLanguage = .english, onExpand: @escaping () -> Void = {}) {
        self.useSystemBackdrop = useSystemBackdrop
        self.language = language
        self.onExpand = onExpand
    }

    public var body: some View {
        HStack(spacing: 5) {
            Circle()
                .fill(DesignTokens.inkSecondary.opacity(0.55))
                .frame(width: 5, height: 5)
            Text(UiStrings.restingIdleLabel(language))
                .font(.system(size: 11, weight: .medium))
                .foregroundStyle(DesignTokens.inkSecondary)
                .lineLimit(1)
        }
        .frame(width: DesignTokens.restingWidth, height: DesignTokens.restingHeight)
        .background(
            ceramicCardBackground(cornerRadius: 10, useSystemBackdrop: useSystemBackdrop)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .strokeBorder(DesignTokens.borderSpecularIdle, lineWidth: 1)
        )
        .opacity(isHovered ? 1.0 : 0.48)
        .shadow(color: Color.black.opacity(0.24), radius: 8, x: 0, y: 4)
        .overlay {
            if useSystemBackdrop {
                DraggableClickOverlay(onClick: onExpand)
            }
        }
        .onHover { hovering in
            withAnimation(.easeInOut(duration: 0.16)) {
                isHovered = hovering
            }
        }
        .accessibilityAddTraits(.isButton)
        .accessibilityAction { onExpand() }
        .accessibilityLabel(language == .simplifiedChinese ? "eta-bar 空闲，点击展开" : "eta-bar Idle, click to expand")
    }
}

/// Non-modal 5.0s floating alert banner shown when a `waiting_user` task arrives while collapsed or hidden.
public struct TransientAlertDropView: View {
    public let task: TaskSnapshot
    public let useSystemBackdrop: Bool
    public let language: ResolvedLanguage
    public let onOpen: () -> Void

    public init(
        task: TaskSnapshot,
        useSystemBackdrop: Bool = true,
        language: ResolvedLanguage = .english,
        onOpen: @escaping () -> Void
    ) {
        self.task = task
        self.useSystemBackdrop = useSystemBackdrop
        self.language = language
        self.onOpen = onOpen
    }

    public var body: some View {
        WaitingBannerView(task: task, language: language, onOpen: onOpen)
            .frame(width: DesignTokens.expandedWidth - 24)
            .shadow(color: Color.black.opacity(0.36), radius: 12, x: 0, y: 7)
    }
}

/// Shared context menu items for right-clicking the Floating HUD or Compact Pill.
public struct HudContextMenuItems: View {
    @Bindable public var store: HudStore

    public init(store: HudStore) {
        self.store = store
    }

    public var body: some View {
        let lang = store.resolvedLanguage
        let isZh = lang == .simplifiedChinese

        if let rep = store.compactRepresentative {
            Button(isZh ? "打开“\(rep.title)”" : "Open \"\(rep.title)\"") {
                store.openTask(rep)
            }

            Divider()
        }

        Button(
            store.presentationMode == .expanded
                ? (isZh ? "收起为紧凑胶囊" : "Collapse to Compact Pill")
                : (isZh ? "展开浮窗卡片" : "Expand Floating HUD")
        ) {
            store.togglePresentationMode()
        }

        Divider()

        Button {
            store.isPinnedOnTop.toggle()
        } label: {
            Text((store.isPinnedOnTop ? "✓ " : "") + (isZh ? "置顶显示" : "Pin on Top"))
        }

        Button {
            store.joinAllSpaces.toggle()
        } label: {
            Text((store.joinAllSpaces ? "✓ " : "") + (isZh ? "跨桌面空间显示" : "Join All Spaces"))
        }

        Menu(isZh ? "空闲时行为" : "Idle Behavior") {
            ForEach(IdleBehavior.allCases, id: \.self) { mode in
                Button {
                    store.idleBehavior = mode
                } label: {
                    Text(store.idleBehavior == mode ? "✓ \(mode.displayName(in: lang))" : mode.displayName(in: lang))
                }
            }
        }

        Menu(isZh ? "呈现位置" : "Placement") {
            ForEach(PlacementMode.allCases, id: \.self) { mode in
                Button {
                    store.placementMode = mode
                } label: {
                    Text(store.placementMode == mode ? "✓ \(mode.displayName(in: lang))" : mode.displayName(in: lang))
                }
            }
        }

        Divider()

        Button(isZh ? "重置窗口位置" : "Reset Window Position") {
            store.resetWindowPosition()
        }

        Button(isZh ? "设置…" : "Settings…") {
            store.openSettings()
        }

        Divider()

        Button(isZh ? "退出 eta-bar" : "Quit eta-bar") {
            store.requestQuit()
        }
    }
}

@MainActor
@ViewBuilder
func ceramicCardBackground(cornerRadius: CGFloat, useSystemBackdrop: Bool) -> some View {
    ZStack {
        if useSystemBackdrop {
            VisualBackdropView(cornerRadius: cornerRadius)
        }
        RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
            .fill(DesignTokens.surfaceHud)
    }
}

/// Constrains vertical proposals (including unconstrained `nil` proposals from `NSHostingView.fittingSize`)
/// so `ViewThatFits` shrinks tightly for short content and switches to a bounded `ScrollView` when tall.
struct CappedScrollContainer<Content: View>: View {
    let maxHeight: CGFloat
    @ViewBuilder let content: () -> Content

    var body: some View {
        CappedHeightProposalLayout(maxHeight: maxHeight) {
            ViewThatFits(in: .vertical) {
                content()
                    .fixedSize(horizontal: false, vertical: true)

                ScrollView(.vertical, showsIndicators: false) {
                    content()
                }
                .frame(maxHeight: maxHeight)
            }
        }
    }
}

private struct CappedHeightProposalLayout: Layout {
    let maxHeight: CGFloat

    func sizeThatFits(
        proposal: ProposedViewSize,
        subviews: Subviews,
        cache: inout ()
    ) -> CGSize {
        guard let child = subviews.first else { return .zero }
        let cappedHeight: CGFloat
        if let proposedHeight = proposal.height, proposedHeight.isFinite {
            cappedHeight = max(0, min(proposedHeight, maxHeight))
        } else {
            cappedHeight = maxHeight
        }
        let childSize = child.sizeThatFits(ProposedViewSize(width: proposal.width, height: cappedHeight))
        return CGSize(
            width: childSize.width,
            height: min(childSize.height, cappedHeight)
        )
    }

    func placeSubviews(
        in bounds: CGRect,
        proposal: ProposedViewSize,
        subviews: Subviews,
        cache: inout ()
    ) {
        guard let child = subviews.first else { return }
        child.place(
            at: bounds.origin,
            anchor: .topLeading,
            proposal: ProposedViewSize(width: bounds.width, height: bounds.height)
        )
    }
}

/// Allocates a bounded vertical budget between a pinned top section (e.g., `waiting_user` banners)
/// and a scrollable body below it, keeping combined height <= `maxHeight` while shrinking tightly when short.
private struct PinnedTopBodyLayout: Layout {
    let maxHeight: CGFloat

    func sizeThatFits(
        proposal: ProposedViewSize,
        subviews: Subviews,
        cache: inout ()
    ) -> CGSize {
        let totalBudget: CGFloat
        if let proposedHeight = proposal.height, proposedHeight.isFinite {
            totalBudget = max(0, min(proposedHeight, maxHeight))
        } else {
            totalBudget = maxHeight
        }

        var usedHeight: CGFloat = 0
        var maxWidth: CGFloat = 0

        for subview in subviews {
            let remaining = max(0, totalBudget - usedHeight)
            let size = subview.sizeThatFits(ProposedViewSize(width: proposal.width, height: remaining))
            maxWidth = max(maxWidth, size.width)
            usedHeight = min(totalBudget, usedHeight + size.height)
        }

        return CGSize(width: maxWidth, height: usedHeight)
    }

    func placeSubviews(
        in bounds: CGRect,
        proposal: ProposedViewSize,
        subviews: Subviews,
        cache: inout ()
    ) {
        var currentY = bounds.minY
        let maxY = bounds.maxY

        for subview in subviews {
            let remaining = max(0, maxY - currentY)
            let size = subview.sizeThatFits(ProposedViewSize(width: bounds.width, height: remaining))
            let placedHeight = min(remaining, size.height)
            subview.place(
                at: CGPoint(x: bounds.minX, y: currentY),
                anchor: .topLeading,
                proposal: ProposedViewSize(width: bounds.width, height: placedHeight)
            )
            currentY += placedHeight
        }
    }
}
