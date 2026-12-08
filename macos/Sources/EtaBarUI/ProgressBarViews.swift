import EtaBarCore
import SwiftUI

/// Crisp 7pt–8pt status dot with a restrained ceramic glow.
public struct StatusDotView: View {
    public let color: Color
    public let size: CGFloat
    public let glowRadius: CGFloat

    public init(color: Color, size: CGFloat = 7, glowRadius: CGFloat = 4) {
        self.color = color
        self.size = size
        self.glowRadius = glowRadius
    }

    public var body: some View {
        Circle()
            .fill(color)
            .frame(width: size, height: size)
            .shadow(color: color.opacity(0.55), radius: glowRadius, x: 0, y: 0)
            .accessibilityHidden(true)
    }
}

/// Primary task progress bar supporting:
/// - Determinate sapphire fill (`#2F7CF6`)
/// - Calm indeterminate sweep when `percent == nil`
/// - Scope-expanded peak tick (`1.5pt × 11pt` vertical dashed marker in `#E2E8F0 @ 72%`)
/// - Static `45°` diagonal amber hatch (`#F5A524 @ 75%` / `22%`, `4pt` stride) when `stalled == true`
public struct CeramicProgressBar: View {
    public let percent: Int?
    public let stalled: Bool
    public let peakPercent: Int?
    public let height: CGFloat
    public let fillColor: Color
    public let trackColor: Color
    public let showPeakTick: Bool

    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    public init(
        percent: Int?,
        stalled: Bool = false,
        peakPercent: Int? = nil,
        height: CGFloat = 5,
        fillColor: Color = DesignTokens.accentProgress,
        trackColor: Color = DesignTokens.trackBase,
        showPeakTick: Bool = true
    ) {
        self.percent = percent
        self.stalled = stalled
        self.peakPercent = peakPercent
        self.height = height
        self.fillColor = fillColor
        self.trackColor = trackColor
        self.showPeakTick = showPeakTick
    }

    public var body: some View {
        GeometryReader { proxy in
            let width = max(1, proxy.size.width)
            ZStack(alignment: .leading) {
                if stalled {
                    StalledHatchTrack(height: height)
                } else {
                    Capsule(style: .continuous)
                        .fill(trackColor)
                        .frame(width: width, height: height)

                    if let percent {
                        let fraction = CGFloat(min(100, max(0, percent))) / 100.0
                        let fillWidth = percent == 0 ? 0 : max(height, width * fraction)
                        Capsule(style: .continuous)
                            .fill(
                                LinearGradient(
                                    colors: [fillColor.opacity(0.95), fillColor],
                                    startPoint: .leading,
                                    endPoint: .trailing
                                )
                            )
                            .frame(width: min(width, fillWidth), height: height)
                    } else {
                        // Continuous calm luminous sweep strictly within the visible rounded track.
                        IndeterminateSweepBar(
                            width: width,
                            height: height,
                            fillColor: fillColor,
                            reduceMotion: reduceMotion
                        )
                    }

                    // High-water peak tick when `eta.scopeExpanded == true`.
                    if showPeakTick, let peakPercent {
                        let peakFraction = CGFloat(min(98, max(2, peakPercent))) / 100.0
                        let tickX = width * peakFraction
                        PeakMarkerTick()
                            .position(x: tickX, y: height / 2)
                    }
                }
            }
            .frame(width: width, height: height)
        }
        .frame(height: height)
    }
}

/// Smooth `TimelineView`-driven indeterminate sweep that stays cleanly inside the rounded track.
private struct IndeterminateSweepBar: View {
    let width: CGFloat
    let height: CGFloat
    let fillColor: Color
    let reduceMotion: Bool

    var body: some View {
        TimelineView(.animation(minimumInterval: 1.0 / 30.0, paused: reduceMotion)) { context in
            let phase = reduceMotion
                ? 0.5
                : (0.5 - 0.5 * cos(context.date.timeIntervalSinceReferenceDate * .pi / 1.4))
            let barWidth = max(44, width * 0.36)
            let clampedBarWidth = min(width, barWidth)
            let offsetX = max(0, (width - clampedBarWidth) * phase)

            ZStack(alignment: .leading) {
                Capsule(style: .continuous)
                    .fill(
                        LinearGradient(
                            colors: [
                                fillColor.opacity(0.35),
                                fillColor.opacity(0.95),
                                fillColor.opacity(0.35),
                            ],
                            startPoint: .leading,
                            endPoint: .trailing
                        )
                    )
                    .frame(width: clampedBarWidth, height: height)
                    .offset(x: offsetX)
            }
            .frame(width: width, height: height, alignment: .leading)
            .clipShape(Capsule(style: .continuous))
        }
    }
}

/// `1.5pt × 11pt` vertical dashed peak marker (`#E2E8F0 @ 72%`) extending cleanly above and below the 5pt bar.
private struct PeakMarkerTick: View {
    var body: some View {
        Canvas { context, size in
            var path = Path()
            let midX = size.width / 2
            path.move(to: CGPoint(x: midX, y: 0.5))
            path.addLine(to: CGPoint(x: midX, y: size.height - 0.5))
            context.stroke(
                path,
                with: .color(DesignTokens.markerPeak),
                style: StrokeStyle(lineWidth: 1.5, lineCap: .round, dash: [3.2, 2.0])
            )
        }
        .frame(width: 4, height: 11)
        .allowsHitTesting(false)
    }
}

/// Static `45°` diagonal amber hatch (`#F5A524 @ 75%` / `22%`, `4pt` stride). Zero frantic flashing.
public struct StalledHatchTrack: View {
    public let height: CGFloat

    public init(height: CGFloat = 5.5) {
        self.height = height
    }

    public var body: some View {
        Canvas { context, size in
            let rect = CGRect(origin: .zero, size: size)
            context.fill(
                Path(roundedRect: rect, cornerRadius: size.height / 2),
                with: .color(DesignTokens.accentAttention.opacity(0.22))
            )

            // Draw crisp 45° diagonal stripes with a 4pt repeat period (2pt stroke + 2pt gap).
            let stride: CGFloat = 4.0
            let diagSpan = size.width + size.height
            var path = Path()
            var x: CGFloat = -size.height
            while x <= diagSpan {
                path.move(to: CGPoint(x: x, y: size.height + 2))
                path.addLine(to: CGPoint(x: x + size.height + 4, y: -2))
                x += stride
            }

            context.stroke(
                path,
                with: .color(DesignTokens.accentAttention.opacity(0.75)),
                style: StrokeStyle(lineWidth: 1.75, lineCap: .butt)
            )
        }
        .frame(height: height)
        .clipShape(Capsule(style: .continuous))
        .overlay(
            Capsule(style: .continuous)
                .strokeBorder(DesignTokens.accentAttention.opacity(0.32), lineWidth: 0.75)
        )
    }
}

/// Crisp vector `└` branch mark (`#FFFFFF @ 20%`) for indented subagent mini-bars.
public struct BranchCornerMark: View {
    public var body: some View {
        Canvas { context, size in
            var path = Path()
            let x: CGFloat = 2.5
            let yBottom = size.height - 2.5
            path.move(to: CGPoint(x: x, y: 0.5))
            path.addLine(to: CGPoint(x: x, y: yBottom - 2))
            path.addQuadCurve(
                to: CGPoint(x: x + 2, y: yBottom),
                control: CGPoint(x: x, y: yBottom)
            )
            path.addLine(to: CGPoint(x: size.width - 0.5, y: yBottom))
            context.stroke(
                path,
                with: .color(DesignTokens.branchGuide),
                style: StrokeStyle(lineWidth: 1.0, lineCap: .round, lineJoin: .round)
            )
        }
        .frame(width: 9, height: 10)
        .accessibilityHidden(true)
    }
}

/// Indented subagent progress row matching `concept-a-floating-hud.png`:
/// `└  test-runner`
/// `   [========-----]  70%`
public struct SubagentRowView: View {
    public let subagent: SubagentSnapshot
    public let compactInline: Bool
    public let language: ResolvedLanguage

    public init(subagent: SubagentSnapshot, compactInline: Bool = false, language: ResolvedLanguage = .english) {
        self.subagent = subagent
        self.compactInline = compactInline
        self.language = language
    }

    private var barColor: Color {
        switch subagent.status {
        case .done: return DesignTokens.accentDone.opacity(0.85)
        case .failed, .interrupted: return DesignTokens.accentFailed
        case .waitingUser: return DesignTokens.accentAttention
        case .working, .waitingBackground: return DesignTokens.accentSubagent
        }
    }

    public var body: some View {
        if compactInline {
            // Notch popover compact single-line style matching `concept-a-notch-ceramic.png`
            HStack(spacing: 8) {
                Text(subagent.title)
                    .font(DesignTokens.subagentNameFont)
                    .foregroundStyle(DesignTokens.inkSubtleLight)
                    .lineLimit(1)
                    .truncationMode(.tail)
                    .frame(width: 82, alignment: .leading)

                CeramicProgressBar(
                    percent: subagent.clampedPercent,
                    stalled: false,
                    height: 3.5,
                    fillColor: barColor,
                    trackColor: DesignTokens.trackBase,
                    showPeakTick: false
                )

                Text(subagent.rightReadout(in: language))
                    .font(DesignTokens.percentCaptionFont)
                    .foregroundStyle(DesignTokens.inkSecondary)
                    .fixedSize()
                    .frame(minWidth: 32, alignment: .trailing)
            }
        } else {
            // Floating HUD stacked style matching `concept-a-floating-hud.png`
            HStack(alignment: .top, spacing: 6) {
                BranchCornerMark()
                    .padding(.top, 2)

                VStack(alignment: .leading, spacing: 4) {
                    Text(subagent.title)
                        .font(DesignTokens.subagentNameFont)
                        .foregroundStyle(DesignTokens.inkSubtleLight)
                        .lineLimit(1)
                        .truncationMode(.tail)

                    HStack(spacing: 8) {
                        CeramicProgressBar(
                            percent: subagent.clampedPercent,
                            stalled: false,
                            height: 3.5,
                            fillColor: barColor,
                            trackColor: DesignTokens.trackBase,
                            showPeakTick: false
                        )

                        Text(subagent.rightReadout(in: language))
                            .font(DesignTokens.percentCaptionFont)
                            .foregroundStyle(DesignTokens.inkSecondary)
                            .fixedSize()
                            .frame(minWidth: 32, alignment: .trailing)
                    }
                }
            }
        }
    }
}

/// Crisp macOS system-red top-right attention badge (`#FF453A`) with `1.5pt` `#07080A` cutout ring.
public struct AttentionBadgeView: View {
    public let count: Int
    public let cutoutColor: Color
    public let language: ResolvedLanguage

    public init(count: Int, cutoutColor: Color = DesignTokens.surfaceHudOpaque, language: ResolvedLanguage = .english) {
        self.count = count
        self.cutoutColor = cutoutColor
        self.language = language
    }

    public var body: some View {
        if count > 0 {
            let label = count > 99 ? "99+" : "\(count)"
            Text(label)
                .font(DesignTokens.badgeCountFont)
                .foregroundStyle(Color.white)
                .padding(.horizontal, count >= 10 ? 5 : 0)
                .frame(minWidth: 16, minHeight: 16)
                .background(
                    Capsule(style: .continuous)
                        .fill(DesignTokens.accentBadge)
                )
                .overlay(
                    Capsule(style: .continuous)
                        .strokeBorder(cutoutColor, lineWidth: 1.5)
                )
                .shadow(color: DesignTokens.accentBadge.opacity(0.28), radius: 2.5, x: 0, y: 1)
                .accessibilityLabel(language == .simplifiedChinese ? "\(count) 项待关注" : "\(count) attention items")
        }
    }
}
