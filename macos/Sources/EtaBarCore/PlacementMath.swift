import CoreGraphics
import Foundation

public enum PlacementMode: String, Codable, Sendable, CaseIterable {
    case floating
    case topNotch = "notch"

    public var displayName: String {
        displayName(in: .english)
    }

    public func displayName(in language: ResolvedLanguage) -> String {
        switch (self, language) {
        case (.floating, .english): return "Floating Window"
        case (.floating, .simplifiedChinese): return "浮动窗口"
        case (.topNotch, .english): return "Top Notch / Edge"
        case (.topNotch, .simplifiedChinese): return "顶部刘海/屏幕边缘"
        }
    }
}

public enum HudPresentationMode: String, Codable, Sendable, CaseIterable {
    case expanded
    case compact

    public var displayName: String {
        displayName(in: .english)
    }

    public func displayName(in language: ResolvedLanguage) -> String {
        switch (self, language) {
        case (.expanded, .english): return "Expanded Card"
        case (.expanded, .simplifiedChinese): return "展开卡片"
        case (.compact, .english): return "Compact Pill"
        case (.compact, .simplifiedChinese): return "紧凑胶囊"
        }
    }
}

public enum IdleBehavior: String, Codable, Sendable, CaseIterable {
    case autoHide = "auto_hide"
    case restingPill = "resting_pill"

    public var displayName: String {
        displayName(in: .english)
    }

    public func displayName(in language: ResolvedLanguage) -> String {
        switch (self, language) {
        case (.autoHide, .english): return "Auto-Hide When Idle"
        case (.autoHide, .simplifiedChinese): return "空闲时自动隐藏"
        case (.restingPill, .english): return "Quiet Resting Pill"
        case (.restingPill, .simplifiedChinese): return "安静休眠胶囊"
        }
    }
}

/// Display-relative normalized position so the HUD restores cleanly across resolutions and monitors.
public struct NormalizedWindowAnchor: Codable, Sendable, Equatable {
    /// Normalized X (`0.0` = left edge inside inset, `1.0` = right edge inside inset).
    public let normalizedX: Double
    /// Normalized Y (`0.0` = bottom edge inside inset, `1.0` = top edge inside inset, AppKit coordinate space).
    public let normalizedY: Double

    public init(normalizedX: Double, normalizedY: Double) {
        self.normalizedX = min(1, max(0, normalizedX))
        self.normalizedY = min(1, max(0, normalizedY))
    }
}

/// Transparent padding between a panel's frame and its visible card bounds
/// (used so soft shadows never clip, while clamping/snapping measure the visible card).
public struct WindowContentInsets: Sendable, Equatable {
    public let top: CGFloat
    public let leading: CGFloat
    public let bottom: CGFloat
    public let trailing: CGFloat

    public static let zero = WindowContentInsets(top: 0, leading: 0, bottom: 0, trailing: 0)

    public init(top: CGFloat = 0, leading: CGFloat = 0, bottom: CGFloat = 0, trailing: CGFloat = 0) {
        self.top = top
        self.leading = leading
        self.bottom = bottom
        self.trailing = trailing
    }
}

/// Pure screen-geometry math for clamping, magnetic snapping, smart expansion anchoring,
/// and per-display persistence (`docs/DESIGN.md` §5 and §8).
public enum PlacementMath {
    public static let defaultSafetyInset: CGFloat = 12
    public static let defaultSnapThreshold: CGFloat = 12

    private static func originBounds(
        windowSize: CGSize,
        in visibleFrame: CGRect,
        inset: CGFloat,
        contentInsets: WindowContentInsets
    ) -> (minX: CGFloat, maxX: CGFloat, minY: CGFloat, maxY: CGFloat) {
        let minX = visibleFrame.minX + inset - contentInsets.leading
        let maxX = max(minX, visibleFrame.maxX - inset - windowSize.width + contentInsets.trailing)
        let minY = visibleFrame.minY + inset - contentInsets.bottom
        let maxY = max(minY, visibleFrame.maxY - inset - windowSize.height + contentInsets.top)
        return (minX, maxX, minY, maxY)
    }

    /// Clamp a window origin so the visible card stays inside `visibleFrame` with `inset`.
    public static func clampedOrigin(
        _ origin: CGPoint,
        windowSize: CGSize,
        in visibleFrame: CGRect,
        inset: CGFloat = defaultSafetyInset,
        contentInsets: WindowContentInsets = .zero
    ) -> CGPoint {
        let bounds = originBounds(
            windowSize: windowSize,
            in: visibleFrame,
            inset: inset,
            contentInsets: contentInsets
        )

        return CGPoint(
            x: min(bounds.maxX, max(bounds.minX, origin.x)),
            y: min(bounds.maxY, max(bounds.minY, origin.y))
        )
    }

    /// Gently magnetically snap the visible card's edges within `snapThreshold` of the inset screen bounds.
    public static func snappedOrigin(
        _ origin: CGPoint,
        windowSize: CGSize,
        in visibleFrame: CGRect,
        snapThreshold: CGFloat = defaultSnapThreshold,
        inset: CGFloat = defaultSafetyInset,
        contentInsets: WindowContentInsets = .zero
    ) -> CGPoint {
        let clamped = clampedOrigin(
            origin,
            windowSize: windowSize,
            in: visibleFrame,
            inset: inset,
            contentInsets: contentInsets
        )
        let bounds = originBounds(
            windowSize: windowSize,
            in: visibleFrame,
            inset: inset,
            contentInsets: contentInsets
        )

        var x = clamped.x
        var y = clamped.y

        if abs(x - bounds.minX) <= snapThreshold {
            x = bounds.minX
        } else if abs(bounds.maxX - x) <= snapThreshold {
            x = bounds.maxX
        }

        if abs(y - bounds.minY) <= snapThreshold {
            y = bounds.minY
        } else if abs(bounds.maxY - y) <= snapThreshold {
            y = bounds.maxY
        }

        return CGPoint(x: x, y: y)
    }

    /// Default parked coordinates on the right edge (`maxX - width - 16`, top-aligned `- 44pt` below menu bar)
    /// measured against the visible card bounds.
    public static func defaultParkedOrigin(
        windowSize: CGSize,
        in visibleFrame: CGRect,
        inset: CGFloat = defaultSafetyInset,
        contentInsets: WindowContentInsets = .zero
    ) -> CGPoint {
        let proposed = CGPoint(
            x: visibleFrame.maxX - windowSize.width + contentInsets.trailing - max(16, inset),
            y: visibleFrame.maxY - windowSize.height + contentInsets.top - 44
        )
        return clampedOrigin(
            proposed,
            windowSize: windowSize,
            in: visibleFrame,
            inset: inset,
            contentInsets: contentInsets
        )
    }

    /// Smart anchoring when resizing between Compact Pill and Expanded HUD (`docs/DESIGN.md` §5):
    /// - Parked in top half of screen: keep top edge fixed (grow/shrink downward).
    /// - Parked in bottom half of screen: keep bottom edge fixed (grow/shrink upward).
    /// - Parked in right half of screen: keep right edge fixed so it stays hugged to the workspace margin.
    public static func anchoredFrame(
        from currentFrame: CGRect,
        to newSize: CGSize,
        in visibleFrame: CGRect,
        inset: CGFloat = defaultSafetyInset,
        contentInsets: WindowContentInsets = .zero
    ) -> CGRect {
        let cardMidX = ((currentFrame.minX + contentInsets.leading) + (currentFrame.maxX - contentInsets.trailing)) / 2
        let cardMidY = ((currentFrame.minY + contentInsets.bottom) + (currentFrame.maxY - contentInsets.top)) / 2
        let inTopHalf = cardMidY >= visibleFrame.midY
        let inRightHalf = cardMidX >= visibleFrame.midX

        let rawX: CGFloat = inRightHalf
            ? currentFrame.maxX - newSize.width
            : currentFrame.minX

        let rawY: CGFloat = inTopHalf
            ? currentFrame.maxY - newSize.height
            : currentFrame.minY

        let clamped = clampedOrigin(
            CGPoint(x: rawX, y: rawY),
            windowSize: newSize,
            in: visibleFrame,
            inset: inset,
            contentInsets: contentInsets
        )
        return CGRect(origin: clamped, size: newSize)
    }

    /// Normalize a window origin relative to `visibleFrame` so it survives monitor resolution changes.
    public static func normalizeAnchor(
        origin: CGPoint,
        windowSize: CGSize,
        in visibleFrame: CGRect,
        inset: CGFloat = defaultSafetyInset,
        contentInsets: WindowContentInsets = .zero
    ) -> NormalizedWindowAnchor {
        let bounds = originBounds(
            windowSize: windowSize,
            in: visibleFrame,
            inset: inset,
            contentInsets: contentInsets
        )
        let spanX = max(1, bounds.maxX - bounds.minX)
        let spanY = max(1, bounds.maxY - bounds.minY)

        let nx = Double((origin.x - bounds.minX) / spanX)
        let ny = Double((origin.y - bounds.minY) / spanY)
        return NormalizedWindowAnchor(normalizedX: nx, normalizedY: ny)
    }

    /// Resolve a stored anchor back into concrete coordinates, clamped safely inside `visibleFrame`.
    public static func resolveAnchor(
        _ anchor: NormalizedWindowAnchor,
        windowSize: CGSize,
        in visibleFrame: CGRect,
        inset: CGFloat = defaultSafetyInset,
        contentInsets: WindowContentInsets = .zero
    ) -> CGPoint {
        let bounds = originBounds(
            windowSize: windowSize,
            in: visibleFrame,
            inset: inset,
            contentInsets: contentInsets
        )

        let x = bounds.minX + CGFloat(anchor.normalizedX) * (bounds.maxX - bounds.minX)
        let y = bounds.minY + CGFloat(anchor.normalizedY) * (bounds.maxY - bounds.minY)
        return clampedOrigin(
            CGPoint(x: x, y: y),
            windowSize: windowSize,
            in: visibleFrame,
            inset: inset,
            contentInsets: contentInsets
        )
    }

    /// Compute the centered top-edge frame for optional Top Notch / Screen-Edge Dock mode.
    public static func notchWindowFrame(
        windowSize: CGSize,
        screenFrame: CGRect
    ) -> CGRect {
        let x = round(screenFrame.midX - windowSize.width / 2)
        let y = screenFrame.maxY - windowSize.height
        return CGRect(x: x, y: y, width: windowSize.width, height: windowSize.height)
    }

    /// Choose which connected display UUID should host the Floating HUD when restoring or switching modes.
    public static func selectFloatingDisplayId(
        preferredDisplayId: String?,
        availableDisplayIds: [String],
        fallbackDisplayId: String?
    ) -> String? {
        if let preferredDisplayId, availableDisplayIds.contains(preferredDisplayId) {
            return preferredDisplayId
        }
        if let fallbackDisplayId, availableDisplayIds.contains(fallbackDisplayId) {
            return fallbackDisplayId
        }
        return availableDisplayIds.first
    }
}
