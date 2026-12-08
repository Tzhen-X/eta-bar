using System.Text.Json.Serialization;

namespace EtaBar.Core;

public enum HudPresentationMode
{
    Expanded,
    Compact
}

public enum IdleBehavior
{
    AutoHide,
    RestingPill
}

public readonly record struct DipPoint(double X, double Y);

public readonly record struct DipSize(double Width, double Height);

public readonly record struct DipRect(double X, double Y, double Width, double Height)
{
    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double MidX => X + (Width / 2.0);
    public double MidY => Y + (Height / 2.0);
}

/// <summary>
/// Display-relative normalized position so the HUD restores cleanly across resolutions and monitors.
/// In Windows top-down coordinates (<c>Y</c> increases downward):
/// <c>NormalizedX</c>: <c>0.0</c> = left edge inside inset, <c>1.0</c> = right edge inside inset.
/// <c>NormalizedY</c>: <c>0.0</c> = top edge inside inset, <c>1.0</c> = bottom edge inside inset.
/// </summary>
public sealed record NormalizedWindowAnchor
{
    [JsonPropertyName("normalizedX")]
    public double NormalizedX { get; init; }

    [JsonPropertyName("normalizedY")]
    public double NormalizedY { get; init; }

    [JsonConstructor]
    public NormalizedWindowAnchor(double normalizedX, double normalizedY)
    {
        NormalizedX = Math.Clamp(double.IsFinite(normalizedX) ? normalizedX : 0.0, 0.0, 1.0);
        NormalizedY = Math.Clamp(double.IsFinite(normalizedY) ? normalizedY : 0.0, 0.0, 1.0);
    }
}

/// <summary>
/// Transparent padding between a window's outer frame and its visible card bounds
/// (used so drop shadows and badges never clip, while clamping/snapping measure the visible card).
/// </summary>
public readonly record struct WindowContentInsets(double Top, double Left, double Bottom, double Right)
{
    public static readonly WindowContentInsets Zero = new(0, 0, 0, 0);
    public static readonly WindowContentInsets FloatingHudDefault = new(Top: 26, Left: 32, Bottom: 40, Right: 32);
}

/// <summary>
/// Pure Windows top-down (<c>Y</c> increases downward) DIP screen-geometry math for clamping,
/// magnetic edge snapping, smart expansion anchoring, and per-monitor anchor persistence.
/// </summary>
public static class PlacementMath
{
    public const double DefaultSafetyInset = 12.0;
    public const double DefaultSnapThreshold = 12.0;

    private static (double MinX, double MaxX, double MinY, double MaxY) OriginBounds(
        DipSize windowSize,
        DipRect workArea,
        double inset,
        WindowContentInsets contentInsets)
    {
        var minX = workArea.Left + inset - contentInsets.Left;
        var maxX = Math.Max(minX, workArea.Right - inset - windowSize.Width + contentInsets.Right);
        var minY = workArea.Top + inset - contentInsets.Top;
        var maxY = Math.Max(minY, workArea.Bottom - inset - windowSize.Height + contentInsets.Bottom);
        return (minX, maxX, minY, maxY);
    }

    /// <summary>
    /// Clamp a window origin so the visible card stays inside <paramref name="workArea"/> with <paramref name="inset"/>.
    /// </summary>
    public static DipPoint ClampedOrigin(
        DipPoint origin,
        DipSize windowSize,
        DipRect workArea,
        double inset = DefaultSafetyInset,
        WindowContentInsets? contentInsets = null)
    {
        var insets = contentInsets ?? WindowContentInsets.Zero;
        var bounds = OriginBounds(windowSize, workArea, inset, insets);
        return new DipPoint(
            Math.Clamp(origin.X, bounds.MinX, bounds.MaxX),
            Math.Clamp(origin.Y, bounds.MinY, bounds.MaxY));
    }

    /// <summary>
    /// Gently magnetically snap the visible card's edges within <paramref name="snapThreshold"/> of the inset screen bounds.
    /// </summary>
    public static DipPoint SnappedOrigin(
        DipPoint origin,
        DipSize windowSize,
        DipRect workArea,
        double snapThreshold = DefaultSnapThreshold,
        double inset = DefaultSafetyInset,
        WindowContentInsets? contentInsets = null)
    {
        var insets = contentInsets ?? WindowContentInsets.Zero;
        var clamped = ClampedOrigin(origin, windowSize, workArea, inset, insets);
        var bounds = OriginBounds(windowSize, workArea, inset, insets);

        var x = clamped.X;
        var y = clamped.Y;

        if (Math.Abs(x - bounds.MinX) <= snapThreshold)
        {
            x = bounds.MinX;
        }
        else if (Math.Abs(bounds.MaxX - x) <= snapThreshold)
        {
            x = bounds.MaxX;
        }

        if (Math.Abs(y - bounds.MinY) <= snapThreshold)
        {
            y = bounds.MinY;
        }
        else if (Math.Abs(bounds.MaxY - y) <= snapThreshold)
        {
            y = bounds.MaxY;
        }

        return new DipPoint(x, y);
    }

    /// <summary>
    /// Default parked coordinates on the right edge (<c>Right - width - 16</c>, top-aligned <c>44</c> DIP below top of <paramref name="workArea"/>)
    /// measured against the visible card bounds.
    /// </summary>
    public static DipPoint DefaultParkedOrigin(
        DipSize windowSize,
        DipRect workArea,
        double inset = DefaultSafetyInset,
        WindowContentInsets? contentInsets = null)
    {
        var insets = contentInsets ?? WindowContentInsets.Zero;
        var proposed = new DipPoint(
            workArea.Right - windowSize.Width + insets.Right - Math.Max(16.0, inset),
            workArea.Top + 44.0 - insets.Top);

        return ClampedOrigin(proposed, windowSize, workArea, inset, insets);
    }

    /// <summary>
    /// Smart anchoring when resizing between Compact Pill and Expanded HUD in Windows top-down coordinates:
    /// - Parked in top half of screen (<c>cardMidY &lt;= workArea.MidY</c>): keep top edge fixed (grow/shrink downward).
    /// - Parked in bottom half of screen (<c>cardMidY &gt; workArea.MidY</c>): keep bottom edge fixed (grow/shrink upward).
    /// - Parked in right half of screen (<c>cardMidX &gt;= workArea.MidX</c>): keep right edge fixed.
    /// </summary>
    public static DipRect AnchoredFrame(
        DipRect currentFrame,
        DipSize newSize,
        DipRect workArea,
        double inset = DefaultSafetyInset,
        WindowContentInsets? contentInsets = null)
    {
        var insets = contentInsets ?? WindowContentInsets.Zero;
        var cardLeft = currentFrame.Left + insets.Left;
        var cardRight = currentFrame.Right - insets.Right;
        var cardTop = currentFrame.Top + insets.Top;
        var cardBottom = currentFrame.Bottom - insets.Bottom;

        var cardMidX = (cardLeft + cardRight) / 2.0;
        var cardMidY = (cardTop + cardBottom) / 2.0;

        var inTopHalf = cardMidY <= workArea.MidY;
        var inRightHalf = cardMidX >= workArea.MidX;

        var rawX = inRightHalf
            ? currentFrame.Right - newSize.Width
            : currentFrame.Left;

        var rawY = inTopHalf
            ? currentFrame.Top
            : currentFrame.Bottom - newSize.Height;

        var clamped = ClampedOrigin(new DipPoint(rawX, rawY), newSize, workArea, inset, insets);
        return new DipRect(clamped.X, clamped.Y, newSize.Width, newSize.Height);
    }

    /// <summary>
    /// Normalize a window origin relative to <paramref name="workArea"/> so it survives monitor resolution/DPI changes.
    /// </summary>
    public static NormalizedWindowAnchor NormalizeAnchor(
        DipPoint origin,
        DipSize windowSize,
        DipRect workArea,
        double inset = DefaultSafetyInset,
        WindowContentInsets? contentInsets = null)
    {
        var insets = contentInsets ?? WindowContentInsets.Zero;
        var bounds = OriginBounds(windowSize, workArea, inset, insets);
        var spanX = Math.Max(1.0, bounds.MaxX - bounds.MinX);
        var spanY = Math.Max(1.0, bounds.MaxY - bounds.MinY);

        var nx = (origin.X - bounds.MinX) / spanX;
        var ny = (origin.Y - bounds.MinY) / spanY;
        return new NormalizedWindowAnchor(nx, ny);
    }

    /// <summary>
    /// Resolve a stored anchor back into concrete DIP coordinates, clamped safely inside <paramref name="workArea"/>.
    /// </summary>
    public static DipPoint ResolveAnchor(
        NormalizedWindowAnchor anchor,
        DipSize windowSize,
        DipRect workArea,
        double inset = DefaultSafetyInset,
        WindowContentInsets? contentInsets = null)
    {
        var insets = contentInsets ?? WindowContentInsets.Zero;
        var bounds = OriginBounds(windowSize, workArea, inset, insets);

        var x = bounds.MinX + (anchor.NormalizedX * (bounds.MaxX - bounds.MinX));
        var y = bounds.MinY + (anchor.NormalizedY * (bounds.MaxY - bounds.MinY));
        return ClampedOrigin(new DipPoint(x, y), windowSize, workArea, inset, insets);
    }

    /// <summary>
    /// Choose which connected monitor key should host the Floating HUD when restoring after disconnect or restart.
    /// </summary>
    public static string? SelectFloatingDisplayId(
        string? preferredDisplayId,
        IReadOnlyList<string> availableDisplayIds,
        string? fallbackDisplayId)
    {
        if (!string.IsNullOrWhiteSpace(preferredDisplayId) &&
            availableDisplayIds.Contains(preferredDisplayId, StringComparer.OrdinalIgnoreCase))
        {
            return availableDisplayIdMatch(preferredDisplayId, availableDisplayIds);
        }
        if (!string.IsNullOrWhiteSpace(fallbackDisplayId) &&
            availableDisplayIds.Contains(fallbackDisplayId, StringComparer.OrdinalIgnoreCase))
        {
            return availableDisplayIdMatch(fallbackDisplayId, availableDisplayIds);
        }
        return availableDisplayIds.Count > 0 ? availableDisplayIds[0] : null;
    }

    private static string availableDisplayIdMatch(string candidate, IReadOnlyList<string> available)
    {
        foreach (var item in available)
        {
            if (string.Equals(item, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }
        return candidate;
    }
}
