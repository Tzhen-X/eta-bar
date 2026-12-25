import EtaBarCore
import SwiftUI

/// Elevated amber-rimmed `waiting_user` banner (`docs/DESIGN.md` §4.4, §6).
/// Pinned at top of Expanded Floating HUD, detached below Notch popover tray,
/// or surfaced as a 5.0s non-modal alert banner when collapsed/hidden.
public struct WaitingBannerView: View {
    public let task: TaskSnapshot
    public let singleLineLayout: Bool
    public let language: ResolvedLanguage
    public let onOpen: () -> Void

    @State private var isOpenHovered = false

    public init(
        task: TaskSnapshot,
        singleLineLayout: Bool = false,
        language: ResolvedLanguage = .english,
        onOpen: @escaping () -> Void
    ) {
        self.task = task
        self.singleLineLayout = singleLineLayout
        self.language = language
        self.onOpen = onOpen
    }

    public var body: some View {
        HStack(alignment: .center, spacing: 10) {
            StatusDotView(color: DesignTokens.accentAttention, size: 8, glowRadius: 5)

            if singleLineLayout {
                HStack(spacing: 8) {
                    Text(task.title)
                        .font(DesignTokens.taskTitleFont)
                        .foregroundStyle(DesignTokens.inkPrimary)
                        .lineLimit(1)
                        .truncationMode(.tail)

                    if let envLabel = task.trimmedEnvironmentLabel {
                        EnvironmentTagView(label: envLabel, compact: true)
                    }

                    Text(task.waitingReason(in: language))
                        .font(DesignTokens.stageSubtitleFont)
                        .foregroundStyle(DesignTokens.inkSecondary)
                        .lineLimit(1)
                        .truncationMode(.tail)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            } else {
                VStack(alignment: .leading, spacing: 2) {
                    HStack(spacing: 5) {
                        Text(task.title)
                            .font(DesignTokens.taskTitleFont)
                            .foregroundStyle(DesignTokens.inkPrimary)
                            .lineLimit(1)
                            .truncationMode(.tail)

                        if let envLabel = task.trimmedEnvironmentLabel {
                            EnvironmentTagView(label: envLabel, compact: true)
                        }
                    }

                    Text(task.waitingReason(in: language))
                        .font(DesignTokens.stageSubtitleFont)
                        .foregroundStyle(DesignTokens.inkSecondary)
                        .lineLimit(1)
                        .truncationMode(.tail)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }

            Button(action: onOpen) {
                Text(UiStrings.openAction(language))
                    .font(DesignTokens.actionButtonFont)
                    .foregroundStyle(DesignTokens.inkPrimary)
                    .padding(.horizontal, 12)
                    .padding(.vertical, 5)
                    .background(
                        Capsule(style: .continuous)
                            .fill(Color.white.opacity(isOpenHovered ? 0.20 : 0.12))
                    )
                    .overlay(
                        Capsule(style: .continuous)
                            .strokeBorder(Color.white.opacity(isOpenHovered ? 0.28 : 0.18), lineWidth: 1)
                    )
            }
            .buttonStyle(.plain)
            .fixedSize()
            .onHover { hovering in
                isOpenHovered = hovering
            }
        }
        .padding(.horizontal, 11)
        .padding(.vertical, 9)
        .background(
            ZStack {
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .fill(DesignTokens.surfaceBannerWell)
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .fill(
                        LinearGradient(
                            colors: [
                                DesignTokens.accentAttention.opacity(0.11),
                                DesignTokens.accentAttention.opacity(0.05),
                                DesignTokens.accentAttention.opacity(0.02),
                            ],
                            startPoint: .topLeading,
                            endPoint: .bottomTrailing
                        )
                    )
            }
        )
        .overlay(
            RoundedRectangle(cornerRadius: 12, style: .continuous)
                .strokeBorder(DesignTokens.accentAttention.opacity(0.72), lineWidth: 1)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 11, style: .continuous)
                .strokeBorder(DesignTokens.accentAttention.opacity(0.16), lineWidth: 1)
                .padding(1)
        )
        .accessibilityElement(children: .combine)
        .accessibilityLabel("\(task.title), \(task.waitingReason(in: language))")
    }
}
