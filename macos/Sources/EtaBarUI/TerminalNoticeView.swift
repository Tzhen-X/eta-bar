import EtaBarCore
import SwiftUI

/// Quiet single-line emerald (`#34D399 @ 42%`) or coral-rose (`#FB7185 @ 55%`) notice
/// for newly completed (`done`) or failed/interrupted (`failed` / `interrupted`) tasks (`docs/DESIGN.md` §4.4).
public struct TerminalNoticeView: View {
    public let task: TaskSnapshot
    public let referenceNow: Date
    public let language: ResolvedLanguage
    public let onOpen: () -> Void

    @State private var isHovered = false

    public init(
        task: TaskSnapshot,
        referenceNow: Date,
        language: ResolvedLanguage = .english,
        onOpen: @escaping () -> Void
    ) {
        self.task = task
        self.referenceNow = referenceNow
        self.language = language
        self.onOpen = onOpen
    }

    private var accentColor: Color {
        task.status == .done ? DesignTokens.accentDone : DesignTokens.accentFailed
    }

    private var borderOpacity: Double {
        task.status == .done ? 0.42 : 0.55
    }

    private var statusPrefix: String {
        UiStrings.donePrefix(task.status, language)
    }

    public var body: some View {
        Button(action: onOpen) {
            HStack(spacing: 8) {
                StatusDotView(color: accentColor, size: 6.5, glowRadius: 3)

                Text(statusPrefix)
                    .font(DesignTokens.anomalyCaptionFont)
                    .foregroundStyle(accentColor)
                    .fixedSize()

                Text("·")
                    .font(DesignTokens.stageSubtitleFont)
                    .foregroundStyle(DesignTokens.inkSecondary.opacity(0.6))

                Text(task.title)
                    .font(DesignTokens.compactTitleFont)
                    .foregroundStyle(DesignTokens.inkPrimary)
                    .lineLimit(1)
                    .truncationMode(.tail)

                if let envLabel = task.trimmedEnvironmentLabel {
                    EnvironmentTagView(label: envLabel, compact: true)
                }

                Spacer(minLength: 4)

                Text(task.relativeAgeLabel(relativeTo: referenceNow, language: language))
                    .font(DesignTokens.percentCaptionFont)
                    .foregroundStyle(DesignTokens.inkSecondary)
                    .fixedSize()
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 7)
            .background(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .fill(accentColor.opacity(isHovered ? 0.11 : 0.06))
            )
            .overlay(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .strokeBorder(accentColor.opacity(borderOpacity), lineWidth: 1)
            )
        }
        .buttonStyle(.plain)
        .onHover { hovering in
            isHovered = hovering
        }
        .accessibilityLabel("\(statusPrefix), \(task.title), \(task.relativeAgeLabel(relativeTo: referenceNow, language: language))")
    }
}

/// Restrained Obsidian Ceramic device badge for remote/external tasks (`environmentLabel`).
public struct EnvironmentTagView: View {
    public let label: String
    public let compact: Bool

    public init(label: String, compact: Bool = false) {
        self.label = label
        self.compact = compact
    }

    public var body: some View {
        Text(label)
            .font(.system(size: compact ? 9.5 : 10, weight: .medium))
            .foregroundStyle(DesignTokens.inkSecondary)
            .lineLimit(1)
            .truncationMode(.middle)
            .padding(.horizontal, compact ? 4.5 : 5.5)
            .padding(.vertical, compact ? 1 : 1.5)
            .background(
                RoundedRectangle(cornerRadius: 4.5, style: .continuous)
                    .fill(Color.white.opacity(0.08))
            )
            .overlay(
                RoundedRectangle(cornerRadius: 4.5, style: .continuous)
                    .strokeBorder(Color.white.opacity(0.11), lineWidth: 0.5)
            )
            .frame(maxWidth: compact ? 76 : 96)
            .fixedSize(horizontal: false, vertical: true)
    }
}
