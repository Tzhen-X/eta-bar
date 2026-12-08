import CoreGraphics
import EtaBarCore
import Testing

@Suite("Window Placement, Clamping & Smart Anchoring")
struct PlacementMathTests {
    let screenFrame = CGRect(x: 0, y: 0, width: 1512, height: 940)

    @Test("Clamps offscreen origin inside visibleFrame with 12pt safety inset")
    func clampsInsideVisibleFrame() {
        let size = CGSize(width: 320, height: 260)
        let offBottomLeft = PlacementMath.clampedOrigin(CGPoint(x: -100, y: -50), windowSize: size, in: screenFrame)
        #expect(offBottomLeft == CGPoint(x: 12, y: 12))

        let offTopRight = PlacementMath.clampedOrigin(CGPoint(x: 2000, y: 1200), windowSize: size, in: screenFrame)
        #expect(offTopRight == CGPoint(x: 1512 - 320 - 12, y: 940 - 260 - 12))
    }

    @Test("Snaps magnetically within 12pt of screen edges")
    func snapsMagneticallyNearEdges() {
        let size = CGSize(width: 268, height: 40)
        let nearRightTop = CGPoint(x: 1512 - 268 - 20, y: 940 - 40 - 18)
        let snapped = PlacementMath.snappedOrigin(nearRightTop, windowSize: size, in: screenFrame)
        #expect(snapped.x == CGFloat(1512 - 268 - 12))
        #expect(snapped.y == CGFloat(940 - 40 - 12))
    }

    @Test("Smart anchoring grows downward in top half and upward in bottom half")
    func smartAnchoringTopVsBottomHalf() {
        let compactSize = CGSize(width: 268, height: 40)
        let expandedSize = CGSize(width: 320, height: 280)

        // Parked in top-right half -> top edge and right edge remain anchored.
        let topRightCompact = CGRect(x: 1200, y: 800, width: compactSize.width, height: compactSize.height)
        let expandedFromTop = PlacementMath.anchoredFrame(from: topRightCompact, to: expandedSize, in: screenFrame)
        #expect(expandedFromTop.maxY == topRightCompact.maxY)
        #expect(expandedFromTop.maxX == topRightCompact.maxX)

        // Parked in bottom-left half -> bottom edge and left edge remain anchored.
        let bottomLeftCompact = CGRect(x: 36, y: 40, width: compactSize.width, height: compactSize.height)
        let expandedFromBottom = PlacementMath.anchoredFrame(from: bottomLeftCompact, to: expandedSize, in: screenFrame)
        #expect(expandedFromBottom.minY == bottomLeftCompact.minY)
        #expect(expandedFromBottom.minX == bottomLeftCompact.minX)
    }

    @Test("Normalized display anchor round-trips and clamps safely after monitor disconnect")
    func normalizedAnchorPersistenceAndDisconnectFallback() {
        let largeExternal = CGRect(x: 1512, y: 0, width: 2560, height: 1415)
        let size = CGSize(width: 320, height: 240)
        let parked = CGPoint(x: 1512 + 2100, y: 900)

        let anchor = PlacementMath.normalizeAnchor(origin: parked, windowSize: size, in: largeExternal)
        let restoredOnExternal = PlacementMath.resolveAnchor(anchor, windowSize: size, in: largeExternal)
        #expect(abs(restoredOnExternal.x - parked.x) < 1.0)
        #expect(abs(restoredOnExternal.y - parked.y) < 1.0)

        // External display disconnects -> falls back onto smaller built-in display without overflowing.
        let clampedOnLaptop = PlacementMath.resolveAnchor(anchor, windowSize: size, in: screenFrame)
        #expect(clampedOnLaptop.x >= screenFrame.minX + 12)
        #expect(clampedOnLaptop.x + size.width <= screenFrame.maxX - 12)
        #expect(clampedOnLaptop.y >= screenFrame.minY + 12)
        #expect(clampedOnLaptop.y + size.height <= screenFrame.maxY - 12)
    }

    @Test("Restores external display UUID across Floating -> Notch -> Floating when connected, falls back when disconnected")
    func floatingDisplaySelectionAcrossNotchToggle() {
        let external = "display-external-4k"
        let builtin = "display-builtin-notch"

        let restored = PlacementMath.selectFloatingDisplayId(
            preferredDisplayId: external,
            availableDisplayIds: [builtin, external],
            fallbackDisplayId: builtin
        )
        #expect(restored == external)

        let disconnected = PlacementMath.selectFloatingDisplayId(
            preferredDisplayId: external,
            availableDisplayIds: [builtin],
            fallbackDisplayId: builtin
        )
        #expect(disconnected == builtin)
    }

    @Test("Measures clamping, edge snapping, anchoring, and normalized anchors against visible card bounds")
    func contentInsetsMeasureVisibleCardAtAllFourEdges() {
        let contentInsets = WindowContentInsets(top: 26, leading: 32, bottom: 40, trailing: 32)
        // Visible 320x200 card inside 384x266 window frame with transparent shadow headroom.
        let windowSize = CGSize(width: 384, height: 266)

        let clampedBottomLeft = PlacementMath.clampedOrigin(
            CGPoint(x: -100, y: -100),
            windowSize: windowSize,
            in: screenFrame,
            contentInsets: contentInsets
        )
        #expect(clampedBottomLeft.x + contentInsets.leading == screenFrame.minX + 12)
        #expect(clampedBottomLeft.y + contentInsets.bottom == screenFrame.minY + 12)
        #expect(clampedBottomLeft.x < screenFrame.minX)
        #expect(clampedBottomLeft.y < screenFrame.minY)

        let clampedTopRight = PlacementMath.clampedOrigin(
            CGPoint(x: 2000, y: 1200),
            windowSize: windowSize,
            in: screenFrame,
            contentInsets: contentInsets
        )
        #expect(clampedTopRight.x + windowSize.width - contentInsets.trailing == screenFrame.maxX - 12)
        #expect(clampedTopRight.y + windowSize.height - contentInsets.top == screenFrame.maxY - 12)

        // Snap card positioned 20pt from right & 20pt from top (within 12pt snap band beyond 12pt inset).
        let nearTopRight = CGPoint(
            x: screenFrame.maxX - 20 - (windowSize.width - contentInsets.trailing),
            y: screenFrame.maxY - 20 - (windowSize.height - contentInsets.top)
        )
        let snappedTopRight = PlacementMath.snappedOrigin(
            nearTopRight,
            windowSize: windowSize,
            in: screenFrame,
            contentInsets: contentInsets
        )
        #expect(snappedTopRight == clampedTopRight)

        // Normalized anchor round-trips exact edge-snapped coordinates cleanly.
        let anchor = PlacementMath.normalizeAnchor(
            origin: clampedTopRight,
            windowSize: windowSize,
            in: screenFrame,
            contentInsets: contentInsets
        )
        #expect(abs(anchor.normalizedX - 1.0) < 0.001)
        #expect(abs(anchor.normalizedY - 1.0) < 0.001)

        let resolved = PlacementMath.resolveAnchor(
            anchor,
            windowSize: windowSize,
            in: screenFrame,
            contentInsets: contentInsets
        )
        #expect(abs(resolved.x - clampedTopRight.x) < 0.5)
        #expect(abs(resolved.y - clampedTopRight.y) < 0.5)

        // Anchored resize preserves visible card's anchored edge cleanly.
        let compactSize = CGSize(width: 268 + 64, height: 40 + 66)
        let compactTopRight = CGRect(
            origin: PlacementMath.clampedOrigin(
                CGPoint(x: 2000, y: 1200),
                windowSize: compactSize,
                in: screenFrame,
                contentInsets: contentInsets
            ),
            size: compactSize
        )
        let expandedFrame = PlacementMath.anchoredFrame(
            from: compactTopRight,
            to: windowSize,
            in: screenFrame,
            contentInsets: contentInsets
        )
        #expect(expandedFrame.maxX - contentInsets.trailing == screenFrame.maxX - 12)
        #expect(expandedFrame.maxY - contentInsets.top == screenFrame.maxY - 12)
    }
}
