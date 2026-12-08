import EtaBarCore
import SwiftUI

/// Locked visual tokens for `Direction A · Obsidian Ceramic` (`docs/DESIGN.md` §2–§6).
public enum DesignTokens {
    // MARK: - Surface & Rim Tokens

    /// `#07080A` @ 96% — Primary floating ceramic window surface.
    public static let surfaceHud = Color(hex: 0x07080A).opacity(0.96)
    /// `#07080A` solid — Used for cutout rings (e.g., top-right attention badge border).
    public static let surfaceHudOpaque = Color(hex: 0x07080A)
    /// `#000000` — Compact bezel well and Top Notch wings.
    public static let surfaceBezel = Color(hex: 0x000000)
    /// `#060708` — Pinned waiting_user banner base well.
    public static let surfaceBannerWell = Color(hex: 0x060708)

    /// `#FFFFFF` @ 13% — Crisp 1pt outer specular rim on active floating HUD & compact pill.
    public static let borderSpecular = Color.white.opacity(0.13)
    /// `#FFFFFF` @ 10% — Quieter 1pt rim when idle.
    public static let borderSpecularIdle = Color.white.opacity(0.10)
    /// `#FFFFFF` @ 9% — 1pt horizontal separator between task blocks.
    public static let dividerHairline = Color.white.opacity(0.09)
    /// `#FFFFFF` @ 20% — Subagent `└` branch guide stroke.
    public static let branchGuide = Color.white.opacity(0.20)
    /// `#FFFFFF` @ 22% / 38% — Minimal top grab capsule.
    public static let grabCapsule = Color.white.opacity(0.22)
    public static let grabCapsuleHover = Color.white.opacity(0.38)

    // MARK: - Ink Tokens

    /// `#F8FAFC` — Task titles, bold tabular ETA readouts, Open button label.
    public static let inkPrimary = Color(hex: 0xF8FAFC)
    /// `#94A3B8` — Stage subtitle, percentages, relative timestamps, collapse glyph.
    public static let inkSecondary = Color(hex: 0x94A3B8)
    /// `#CBD5E1` — Subagent names & elevated banner subtitle for strong contrast over dark well.
    public static let inkSubtleLight = Color(hex: 0xCBD5E1)

    // MARK: - Semantic Accent Tokens

    /// `#2F7CF6` — Primary active status dot & progress bar fill (sapphire cobalt).
    public static let accentProgress = Color(hex: 0x2F7CF6)
    /// `#5395FF` — Subagent mini-bar fill.
    public static let accentSubagent = Color(hex: 0x5395FF)
    /// `#F5A524` — Warm signal amber (`waiting_user` banner & `stalled` hatch/label).
    public static let accentAttention = Color(hex: 0xF5A524)
    /// `#FF453A` — Crisp macOS system-red top-right attention badge.
    public static let accentBadge = Color(hex: 0xFF453A)
    /// `#34D399` — Calm emerald for unviewed `done` notices.
    public static let accentDone = Color(hex: 0x34D399)
    /// `#FB7185` — Muted coral-rose for `failed` / `interrupted` notices.
    public static let accentFailed = Color(hex: 0xFB7185)

    // MARK: - Progress Tracks & Peak Marker

    /// `#FFFFFF` @ 13% — Unfilled progress track in Expanded HUD.
    public static let trackBase = Color.white.opacity(0.13)
    /// `#FFFFFF` @ 16% — Unfilled progress hairline in Compact Pill.
    public static let trackBaseCompact = Color.white.opacity(0.16)
    /// `#E2E8F0` @ 72% — `1.5pt × 11pt` vertical high-water peak tick for `eta.scopeExpanded`.
    public static let markerPeak = Color(hex: 0xE2E8F0).opacity(0.72)

    // MARK: - Spatial Metrics (`4pt` rhythm)

    public static let expandedWidth: CGFloat = 320
    public static let expandedMaxHeight: CGFloat = 420
    public static let expandedCornerRadius: CGFloat = 16

    public static let compactWidth: CGFloat = 268
    public static let compactHeight: CGFloat = 40
    public static let compactCornerRadius: CGFloat = 12

    public static let restingWidth: CGFloat = 108
    public static let restingHeight: CGFloat = 28

    public static let notchPopoverWidth: CGFloat = 344

    /// Transparent outer padding around the floating panel card so shadows & top-right red badge never clip.
    public static let floatingOuterPadding: CGFloat = 18
    public static let floatingWindowContentInsets = WindowContentInsets(
        top: 26,
        leading: 32,
        bottom: 40,
        trailing: 32
    )
    public static let floatingOuterInsets = EdgeInsets(
        top: floatingWindowContentInsets.top,
        leading: floatingWindowContentInsets.leading,
        bottom: floatingWindowContentInsets.bottom,
        trailing: floatingWindowContentInsets.trailing
    )

    /// Title column indent to align stage, progress bar, and subagents cleanly past the `7pt` dot + `7pt` gap.
    public static let taskContentIndent: CGFloat = 14

    // MARK: - Typography (SF Pro Display / Text, sentence case)

    public static let taskTitleFont = Font.system(size: 13.5, weight: .semibold, design: .default)
    public static let etaHeroFont = Font.system(size: 13.5, weight: .semibold, design: .default).monospacedDigit()
    public static let compactTitleFont = Font.system(size: 12.5, weight: .semibold, design: .default)
    public static let compactEtaFont = Font.system(size: 12.5, weight: .semibold, design: .default).monospacedDigit()
    public static let stageSubtitleFont = Font.system(size: 11.5, weight: .regular, design: .default)
    public static let percentCaptionFont = Font.system(size: 11.5, weight: .regular, design: .default).monospacedDigit()
    public static let subagentNameFont = Font.system(size: 11.5, weight: .regular, design: .default)
    public static let anomalyCaptionFont = Font.system(size: 11.5, weight: .medium, design: .default).monospacedDigit()
    public static let actionButtonFont = Font.system(size: 11.5, weight: .medium, design: .default)
    public static let badgeCountFont = Font.system(size: 10.5, weight: .semibold, design: .default).monospacedDigit()
    public static let extraCountFont = Font.system(size: 10.5, weight: .medium, design: .default).monospacedDigit()
}

public extension Color {
    init(hex: UInt32, opacity: Double = 1.0) {
        let r = Double((hex >> 16) & 0xFF) / 255.0
        let g = Double((hex >> 8) & 0xFF) / 255.0
        let b = Double(hex & 0xFF) / 255.0
        self.init(.sRGB, red: r, green: g, blue: b, opacity: opacity)
    }
}
