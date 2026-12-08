using System.Windows;
using System.Windows.Media;
using EtaBar.Core;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfFontFamily = System.Windows.Media.FontFamily;

namespace EtaBar.App;

/// <summary>
/// Locked visual tokens for <c>Direction A · Obsidian Ceramic</c> (<c>docs/DESIGN.md</c> §2–§6).
/// </summary>
public static class DesignTokens
{
    public static readonly WpfFontFamily PrimaryFontFamily = new("Segoe UI Variable Text, Segoe UI");
    public static readonly WpfFontFamily MonospaceFontFamily = new("Cascadia Mono, Consolas, Courier New");

    // Surface & Rim Colors
    public static readonly WpfColor SurfaceHudColor = WpfColor.FromArgb(0xF5, 0x07, 0x08, 0x0A);
    public static readonly WpfColor SurfaceHudOpaqueColor = WpfColor.FromRgb(0x07, 0x08, 0x0A);
    public static readonly WpfColor SurfaceBezelColor = WpfColor.FromRgb(0x00, 0x00, 0x00);
    public static readonly WpfColor SurfaceBannerWellColor = WpfColor.FromRgb(0x06, 0x07, 0x08);
    public static readonly WpfColor SettingsBackgroundColor = WpfColor.FromRgb(0x0B, 0x0D, 0x11);
    public static readonly WpfColor SettingsEmblemBgColor = WpfColor.FromRgb(0x05, 0x06, 0x08);

    // Settings Brushes
    public static readonly WpfBrush SettingsBackgroundBrush = Freeze(new SolidColorBrush(SettingsBackgroundColor));
    public static readonly WpfBrush SettingsEmblemBgBrush = Freeze(new SolidColorBrush(SettingsEmblemBgColor));
    public static readonly WpfBrush SettingsGroupBgBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x0A, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush SettingsGroupBorderBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x17, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush SettingsWellBgBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x8C, 0x00, 0x00, 0x00)));
    public static readonly WpfBrush SettingsWellBorderBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush SettingsSelectedSegmentBgBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush SettingsHoverSegmentBgBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x0F, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush SettingsCodeCardBgBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x9E, 0x00, 0x00, 0x00)));
    public static readonly WpfBrush SettingsCodeCardBorderBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush SettingsCodeHeaderBgBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x08, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush SettingsCodeDividerBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x12, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush SettingsComboBgBrush = Freeze(new SolidColorBrush(WpfColor.FromRgb(0x13, 0x17, 0x20)));
    public static readonly WpfBrush SettingsComboPopupBgBrush = Freeze(new SolidColorBrush(WpfColor.FromRgb(0x0E, 0x11, 0x17)));
    public static readonly WpfBrush SettingsButtonBgBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x17, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush SettingsButtonHoverBgBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x26, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush SettingsButtonBorderBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x24, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush SettingsActiveToggleBgBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x3D, 0x2F, 0x7C, 0xF6)));
    public static readonly WpfBrush SettingsActiveToggleBorderBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0xCC, 0x2F, 0x7C, 0xF6)));

    public static readonly WpfColor BorderSpecularColor = WpfColor.FromArgb(0x21, 0xFF, 0xFF, 0xFF);
    public static readonly WpfColor BorderSpecularIdleColor = WpfColor.FromArgb(0x1A, 0xFF, 0xFF, 0xFF);
    public static readonly WpfColor BorderHoverColor = WpfColor.FromArgb(0x33, 0xFF, 0xFF, 0xFF);
    public static readonly WpfColor DividerHairlineColor = WpfColor.FromArgb(0x17, 0xFF, 0xFF, 0xFF);
    public static readonly WpfColor BranchGuideColor = WpfColor.FromArgb(0x33, 0xFF, 0xFF, 0xFF);
    public static readonly WpfColor GrabCapsuleColor = WpfColor.FromArgb(0x38, 0xFF, 0xFF, 0xFF);
    public static readonly WpfColor GrabCapsuleHoverColor = WpfColor.FromArgb(0x61, 0xFF, 0xFF, 0xFF);

    // Ink Colors
    public static readonly WpfColor InkPrimaryColor = WpfColor.FromRgb(0xF8, 0xFA, 0xFC);
    public static readonly WpfColor InkSecondaryColor = WpfColor.FromRgb(0x94, 0xA3, 0xB8);
    public static readonly WpfColor InkSubtleLightColor = WpfColor.FromRgb(0xCB, 0xD5, 0xE1);

    // Semantic Accent Colors
    public static readonly WpfColor AccentProgressColor = WpfColor.FromRgb(0x2F, 0x7C, 0xF6);
    public static readonly WpfColor AccentSubagentColor = WpfColor.FromRgb(0x53, 0x95, 0xFF);
    public static readonly WpfColor AccentAttentionColor = WpfColor.FromRgb(0xF5, 0xA5, 0x24);
    public static readonly WpfColor AccentBadgeColor = WpfColor.FromRgb(0xFF, 0x45, 0x3A);
    public static readonly WpfColor AccentDoneColor = WpfColor.FromRgb(0x34, 0xD3, 0x99);
    public static readonly WpfColor AccentFailedColor = WpfColor.FromRgb(0xFB, 0x71, 0x85);

    // Track & Marker Colors
    public static readonly WpfColor TrackBaseColor = WpfColor.FromArgb(0x21, 0xFF, 0xFF, 0xFF);
    public static readonly WpfColor TrackBaseCompactColor = WpfColor.FromArgb(0x29, 0xFF, 0xFF, 0xFF);
    public static readonly WpfColor MarkerPeakColor = WpfColor.FromArgb(0xB8, 0xE2, 0xE8, 0xF0);

    // Frozen Brushes
    public static readonly WpfBrush SurfaceHudBrush = Freeze(new SolidColorBrush(SurfaceHudColor));
    public static readonly WpfBrush SurfaceHudOpaqueBrush = Freeze(new SolidColorBrush(SurfaceHudOpaqueColor));
    public static readonly WpfBrush SurfaceBannerWellBrush = Freeze(new SolidColorBrush(SurfaceBannerWellColor));
    public static readonly WpfBrush BorderSpecularBrush = Freeze(new SolidColorBrush(BorderSpecularColor));
    public static readonly WpfBrush BorderSpecularIdleBrush = Freeze(new SolidColorBrush(BorderSpecularIdleColor));
    public static readonly WpfBrush BorderHoverBrush = Freeze(new SolidColorBrush(BorderHoverColor));
    public static readonly WpfBrush DividerHairlineBrush = Freeze(new SolidColorBrush(DividerHairlineColor));
    public static readonly WpfBrush BranchGuideBrush = Freeze(new SolidColorBrush(BranchGuideColor));
    public static readonly WpfBrush GrabCapsuleBrush = Freeze(new SolidColorBrush(GrabCapsuleColor));
    public static readonly WpfBrush GrabCapsuleHoverBrush = Freeze(new SolidColorBrush(GrabCapsuleHoverColor));

    public static readonly WpfBrush InkPrimaryBrush = Freeze(new SolidColorBrush(InkPrimaryColor));
    public static readonly WpfBrush InkSecondaryBrush = Freeze(new SolidColorBrush(InkSecondaryColor));
    public static readonly WpfBrush InkSubtleLightBrush = Freeze(new SolidColorBrush(InkSubtleLightColor));

    public static readonly WpfBrush AccentProgressBrush = Freeze(new SolidColorBrush(AccentProgressColor));
    public static readonly WpfBrush AccentSubagentBrush = Freeze(new SolidColorBrush(AccentSubagentColor));
    public static readonly WpfBrush AccentAttentionBrush = Freeze(new SolidColorBrush(AccentAttentionColor));
    public static readonly WpfBrush AccentBadgeBrush = Freeze(new SolidColorBrush(AccentBadgeColor));
    public static readonly WpfBrush AccentDoneBrush = Freeze(new SolidColorBrush(AccentDoneColor));
    public static readonly WpfBrush AccentFailedBrush = Freeze(new SolidColorBrush(AccentFailedColor));

    public static readonly WpfBrush TrackBaseBrush = Freeze(new SolidColorBrush(TrackBaseColor));
    public static readonly WpfBrush TrackBaseCompactBrush = Freeze(new SolidColorBrush(TrackBaseCompactColor));
    public static readonly WpfBrush MarkerPeakBrush = Freeze(new SolidColorBrush(MarkerPeakColor));

    public static readonly WpfBrush StalledTrackFillBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x38, 0xF5, 0xA5, 0x24)));
    public static readonly WpfBrush StalledStripeBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0xBF, 0xF5, 0xA5, 0x24)));
    public static readonly WpfBrush StalledBorderBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x52, 0xF5, 0xA5, 0x24)));

    public static readonly WpfBrush RowHoverBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x0D, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush ExtraBadgeBgBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush OpenButtonBgBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush OpenButtonHoverBgBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x33, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush OpenButtonBorderBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)));
    public static readonly WpfBrush OpenButtonHoverBorderBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x47, 0xFF, 0xFF, 0xFF)));

    public static readonly WpfBrush BannerOuterBorderBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0xB8, 0xF5, 0xA5, 0x24)));
    public static readonly WpfBrush BannerInnerBorderBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0x29, 0xF5, 0xA5, 0x24)));

    // Spatial Metrics (DIP)
    public const double ExpandedWidth = 320;
    public const double ExpandedMaxHeight = 420;
    public const double ExpandedCornerRadius = 16;

    public const double CompactWidth = 268;
    public const double CompactHeight = 40;
    public const double CompactCornerRadius = 12;

    public const double RestingWidth = 108;
    public const double RestingHeight = 28;
    public const double RestingCornerRadius = 10;

    public const double TaskContentIndent = 14;

    public static readonly WindowContentInsets FloatingWindowContentInsets = WindowContentInsets.FloatingHudDefault;
    public static readonly Thickness FloatingOuterMargin = new(
        FloatingWindowContentInsets.Left,
        FloatingWindowContentInsets.Top,
        FloatingWindowContentInsets.Right,
        FloatingWindowContentInsets.Bottom);

    public static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        if (brush.CanFreeze)
        {
            brush.Freeze();
        }
        return brush;
    }

    public static WpfBrush WithOpacity(WpfColor baseColor, double opacity)
    {
        var alpha = (byte)Math.Clamp(Math.Round(opacity * 255.0), 0, 255);
        return Freeze(new SolidColorBrush(WpfColor.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B)));
    }
}
