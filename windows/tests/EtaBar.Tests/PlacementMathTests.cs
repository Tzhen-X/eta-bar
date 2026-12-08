using EtaBar.Core;
using Xunit;

namespace EtaBar.Tests;

public sealed class PlacementMathTests
{
    private static readonly DipRect WorkArea = new(0, 0, 1920, 1040);

    [Fact]
    public void ClampsOffscreenOriginInsideDownwardYWorkAreaWith12DipInset()
    {
        var size = new DipSize(320, 260);
        var offTopLeft = PlacementMath.ClampedOrigin(new DipPoint(-100, -50), size, WorkArea);
        Assert.Equal(new DipPoint(12, 12), offTopLeft);

        var offBottomRight = PlacementMath.ClampedOrigin(new DipPoint(2500, 1500), size, WorkArea);
        Assert.Equal(new DipPoint(1920 - 320 - 12, 1040 - 260 - 12), offBottomRight);
    }

    [Fact]
    public void SnapsMagneticallyWithin12DipOfScreenEdges()
    {
        var size = new DipSize(268, 40);
        // 20 DIP from right and 20 DIP from top (within 12 DIP snap band of 12 DIP inset)
        var nearTopRight = new DipPoint(1920 - 268 - 20, 20);
        var snapped = PlacementMath.SnappedOrigin(nearTopRight, size, WorkArea);
        Assert.Equal(1920 - 268 - 12, snapped.X);
        Assert.Equal(12, snapped.Y);
    }

    [Fact]
    public void SmartAnchoringGrowsDownInTopHalfAndUpInBottomHalfInWindowsDownwardY()
    {
        var compactSize = new DipSize(268, 40);
        var expandedSize = new DipSize(320, 280);

        // Top-right half (small Y in downward-Y coordinates) -> top edge and right edge remain anchored; grows downward.
        var topRightCompact = new DipRect(1500, 48, compactSize.Width, compactSize.Height);
        var expandedFromTop = PlacementMath.AnchoredFrame(topRightCompact, expandedSize, WorkArea);
        Assert.Equal(topRightCompact.Top, expandedFromTop.Top);
        Assert.Equal(topRightCompact.Right, expandedFromTop.Right);
        Assert.Equal(topRightCompact.Top + expandedSize.Height, expandedFromTop.Bottom);

        // Bottom-left half (large Y in downward-Y coordinates) -> bottom edge and left edge remain anchored; grows upward.
        var bottomLeftCompact = new DipRect(36, 940, compactSize.Width, compactSize.Height);
        var expandedFromBottom = PlacementMath.AnchoredFrame(bottomLeftCompact, expandedSize, WorkArea);
        Assert.Equal(bottomLeftCompact.Bottom, expandedFromBottom.Bottom);
        Assert.Equal(bottomLeftCompact.Left, expandedFromBottom.Left);
        Assert.Equal(bottomLeftCompact.Bottom - expandedSize.Height, expandedFromBottom.Top);
    }

    [Fact]
    public void MeasuresAllFourEdgesAgainstVisibleCardWithWindowContentInsets()
    {
        var insets = WindowContentInsets.FloatingHudDefault; // Top: 26, Left: 32, Bottom: 40, Right: 32
        var expandedSize = new DipSize(320 + 64, 200 + 66);

        var clampedTopLeft = PlacementMath.ClampedOrigin(
            new DipPoint(-200, -200),
            expandedSize,
            WorkArea,
            contentInsets: insets);
        Assert.Equal(WorkArea.Left + 12, clampedTopLeft.X + insets.Left);
        Assert.Equal(WorkArea.Top + 12, clampedTopLeft.Y + insets.Top);
        Assert.True(clampedTopLeft.X < WorkArea.Left);
        Assert.True(clampedTopLeft.Y < WorkArea.Top);

        var clampedBottomRight = PlacementMath.ClampedOrigin(
            new DipPoint(3000, 3000),
            expandedSize,
            WorkArea,
            contentInsets: insets);
        Assert.Equal(WorkArea.Right - 12, clampedBottomRight.X + expandedSize.Width - insets.Right);
        Assert.Equal(WorkArea.Bottom - 12, clampedBottomRight.Y + expandedSize.Height - insets.Bottom);

        // Snap card positioned 20 DIP from right and 20 DIP from bottom
        var nearBottomRight = new DipPoint(
            WorkArea.Right - 20 - (expandedSize.Width - insets.Right),
            WorkArea.Bottom - 20 - (expandedSize.Height - insets.Bottom));
        var snappedBottomRight = PlacementMath.SnappedOrigin(
            nearBottomRight,
            expandedSize,
            WorkArea,
            contentInsets: insets);
        Assert.Equal(clampedBottomRight, snappedBottomRight);

        // Normalized anchor round-trips exact bottom-right coordinates (1.0, 1.0)
        var anchor = PlacementMath.NormalizeAnchor(
            clampedBottomRight,
            expandedSize,
            WorkArea,
            contentInsets: insets);
        Assert.InRange(anchor.NormalizedX, 0.999, 1.001);
        Assert.InRange(anchor.NormalizedY, 0.999, 1.001);

        var resolved = PlacementMath.ResolveAnchor(
            anchor,
            expandedSize,
            WorkArea,
            contentInsets: insets);
        Assert.InRange(Math.Abs(resolved.X - clampedBottomRight.X), 0, 0.5);
        Assert.InRange(Math.Abs(resolved.Y - clampedBottomRight.Y), 0, 0.5);

        // Anchored resize preserves visible card's anchored bottom-right edges cleanly
        var compactSize = new DipSize(268 + 64, 40 + 66);
        var compactBottomRight = new DipRect(
            WorkArea.Right - 12 - (compactSize.Width - insets.Right),
            WorkArea.Bottom - 12 - (compactSize.Height - insets.Bottom),
            compactSize.Width,
            compactSize.Height);
        var resizedExpanded = PlacementMath.AnchoredFrame(
            compactBottomRight,
            expandedSize,
            WorkArea,
            contentInsets: insets);
        Assert.Equal(WorkArea.Right - 12, resizedExpanded.Right - insets.Right);
        Assert.Equal(WorkArea.Bottom - 12, resizedExpanded.Bottom - insets.Bottom);
    }

    [Fact]
    public void NormalizedMonitorAnchorRoundTripsAndClampsAfterMonitorDisconnect()
    {
        var largeExternal = new DipRect(1920, 0, 2560, 1400);
        var size = new DipSize(384, 306);
        var parked = new DipPoint(1920 + 2100, 900);

        var anchor = PlacementMath.NormalizeAnchor(parked, size, largeExternal, contentInsets: WindowContentInsets.FloatingHudDefault);
        var restored = PlacementMath.ResolveAnchor(anchor, size, largeExternal, contentInsets: WindowContentInsets.FloatingHudDefault);
        Assert.InRange(Math.Abs(restored.X - parked.X), 0, 1.0);
        Assert.InRange(Math.Abs(restored.Y - parked.Y), 0, 1.0);

        // External display disconnects -> falls back onto smaller primary monitor without overflowing visible card
        var clamped = PlacementMath.ResolveAnchor(anchor, size, WorkArea, contentInsets: WindowContentInsets.FloatingHudDefault);
        var insets = WindowContentInsets.FloatingHudDefault;
        Assert.True(clamped.X + insets.Left >= WorkArea.Left + 12);
        Assert.True(clamped.X + size.Width - insets.Right <= WorkArea.Right - 12);
        Assert.True(clamped.Y + insets.Top >= WorkArea.Top + 12);
        Assert.True(clamped.Y + size.Height - insets.Bottom <= WorkArea.Bottom - 12);
    }

    [Fact]
    public void SelectsPreferredMonitorOrFallsBackOnDisconnect()
    {
        const string external = @"\\.\DISPLAY2";
        const string primary = @"\\.\DISPLAY1";

        Assert.Equal(external, PlacementMath.SelectFloatingDisplayId(external, new[] { primary, external }, primary));
        Assert.Equal(primary, PlacementMath.SelectFloatingDisplayId(external, new[] { primary }, primary));
    }
}
