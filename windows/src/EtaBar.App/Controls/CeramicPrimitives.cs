using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfRectangle = System.Windows.Shapes.Rectangle;

namespace EtaBar.App.Controls;

public static class CeramicPrimitives
{
    public static TextBlock CreateTextBlock(
        string text,
        double fontSize,
        FontWeight fontWeight,
        WpfBrush foreground,
        bool tabularDigits = false,
        bool singleLineEllipsis = false)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontFamily = DesignTokens.PrimaryFontFamily,
            FontSize = fontSize,
            FontWeight = fontWeight,
            Foreground = foreground,
            SnapsToDevicePixels = true
        };

        if (tabularDigits)
        {
            Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
        }

        if (singleLineEllipsis)
        {
            tb.TextTrimming = TextTrimming.CharacterEllipsis;
            tb.TextWrapping = TextWrapping.NoWrap;
        }

        return tb;
    }

    public static Grid CreateStatusDot(WpfColor color, double size = 7.0, double glowBlur = 8.0)
    {
        var dot = new Ellipse
        {
            Width = size,
            Height = size,
            Fill = DesignTokens.Freeze(new SolidColorBrush(color)),
            Effect = new DropShadowEffect
            {
                Color = color,
                Opacity = 0.55,
                BlurRadius = glowBlur,
                ShadowDepth = 0
            }
        };

        return new Grid
        {
            Width = size,
            Height = size,
            ClipToBounds = false,
            IsHitTestVisible = false,
            Children = { dot }
        };
    }

    public static Border CreateAttentionBadge(int count)
    {
        var label = count > 99 ? "99+" : count.ToString();
        var text = CreateTextBlock(
            label,
            fontSize: 10.5,
            fontWeight: FontWeights.SemiBold,
            foreground: System.Windows.Media.Brushes.White,
            tabularDigits: true);
        text.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(0, -0.5, 0, 0);

        return new Border
        {
            Background = DesignTokens.AccentBadgeBrush,
            BorderBrush = DesignTokens.SurfaceHudOpaqueBrush,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(8.5),
            MinWidth = 16,
            MinHeight = 16,
            Padding = count >= 10 ? new Thickness(5, 0, 5, 0) : new Thickness(0),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Effect = new DropShadowEffect
            {
                Color = DesignTokens.AccentBadgeColor,
                Opacity = 0.28,
                BlurRadius = 4,
                ShadowDepth = 1,
                Direction = 270
            },
            Child = text
        };
    }

    public static Path CreateBranchCornerMark()
    {
        var geometry = Geometry.Parse("M 2.5,0.5 L 2.5,5.5 Q 2.5,7.5 4.5,7.5 L 8.5,7.5");
        return new Path
        {
            Width = 9,
            Height = 10,
            Data = geometry,
            Stroke = DesignTokens.BranchGuideBrush,
            StrokeThickness = 1.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false
        };
    }

    public static WpfBrush CreateStalledHatchBrush()
    {
        var hatchGeometry = new GeometryGroup();
        hatchGeometry.Children.Add(new LineGeometry(new WpfPoint(-2, 6), new WpfPoint(6, -2)));
        hatchGeometry.Children.Add(new LineGeometry(new WpfPoint(-2, 2), new WpfPoint(2, -2)));
        hatchGeometry.Children.Add(new LineGeometry(new WpfPoint(2, 6), new WpfPoint(6, 2)));

        var pen = new System.Windows.Media.Pen(DesignTokens.StalledStripeBrush, 1.75)
        {
            StartLineCap = PenLineCap.Flat,
            EndLineCap = PenLineCap.Flat
        };
        if (pen.CanFreeze) pen.Freeze();

        var drawing = new GeometryDrawing(null, pen, hatchGeometry);
        if (drawing.CanFreeze) drawing.Freeze();

        var brush = new DrawingBrush(drawing)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 4, 4),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 4, 4),
            ViewboxUnits = BrushMappingMode.Absolute
        };
        if (brush.CanFreeze) brush.Freeze();
        return brush;
    }

    public static WpfRectangle CreateDivider()
    {
        return new WpfRectangle
        {
            Height = 1,
            Fill = DesignTokens.DividerHairlineBrush,
            Margin = new Thickness(0, 10, 0, 10),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch
        };
    }
}

/// <summary>
/// Primary Obsidian Ceramic progress bar supporting determinate fill, indeterminate sweep,
/// <c>scopeExpanded</c> high-water peak tick, and static 45° diagonal stalled hatch.
/// </summary>
public sealed class CeramicProgressBar : Grid
{
    private static readonly WpfBrush SharedStalledHatchBrush = CeramicPrimitives.CreateStalledHatchBrush();

    private readonly int? _percent;
    private readonly bool _stalled;
    private readonly int? _peakPercent;
    private readonly double _barHeight;
    private readonly WpfColor _fillColor;
    private readonly WpfBrush _trackBrush;
    private readonly bool _showPeakTick;
    private readonly bool _animateIndeterminate;
    private double _lastBuiltWidth = -1;

    public CeramicProgressBar(
        int? percent,
        bool stalled = false,
        int? peakPercent = null,
        double height = 5.0,
        WpfColor? fillColor = null,
        WpfBrush? trackBrush = null,
        bool showPeakTick = true,
        bool animateIndeterminate = true)
    {
        _percent = percent;
        _stalled = stalled;
        _peakPercent = peakPercent;
        _barHeight = height;
        _fillColor = fillColor ?? DesignTokens.AccentProgressColor;
        _trackBrush = trackBrush ?? DesignTokens.TrackBaseBrush;
        _showPeakTick = showPeakTick;
        _animateIndeterminate = animateIndeterminate;

        Height = height;
        ClipToBounds = false;
        HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;
        IsHitTestVisible = false;

        SizeChanged += (_, _) => Rebuild();
        Loaded += (_, _) => Rebuild();
    }

    private void Rebuild()
    {
        var width = ActualWidth > 1 ? ActualWidth : (Width > 1 && !double.IsNaN(Width) ? Width : 200.0);
        if (Math.Abs(width - _lastBuiltWidth) < 0.25 && Children.Count > 0)
        {
            return;
        }
        _lastBuiltWidth = width;
        Children.Clear();
        var radius = _barHeight / 2.0;

        if (_stalled)
        {
            var stalledTrack = new Grid
            {
                Width = width,
                Height = _barHeight,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left
            };

            stalledTrack.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(radius),
                Background = DesignTokens.StalledTrackFillBrush
            });

            stalledTrack.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(radius),
                Background = SharedStalledHatchBrush
            });

            stalledTrack.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(radius),
                BorderBrush = DesignTokens.StalledBorderBrush,
                BorderThickness = new Thickness(0.75)
            });

            Children.Add(stalledTrack);
            return;
        }

        Children.Add(new Border
        {
            Width = width,
            Height = _barHeight,
            CornerRadius = new CornerRadius(radius),
            Background = _trackBrush,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left
        });

        if (_percent is int pct)
        {
            var clamped = Math.Clamp(pct, 0, 100);
            var fillWidth = clamped == 0
                ? 0
                : Math.Min(width, Math.Max(_barHeight, width * (clamped / 100.0)));

            if (fillWidth > 0)
            {
                var gradient = new LinearGradientBrush(
                    WpfColor.FromArgb(0xF2, _fillColor.R, _fillColor.G, _fillColor.B),
                    _fillColor,
                    new WpfPoint(0, 0.5),
                    new WpfPoint(1, 0.5));
                if (gradient.CanFreeze) gradient.Freeze();

                Children.Add(new Border
                {
                    Width = fillWidth,
                    Height = _barHeight,
                    CornerRadius = new CornerRadius(radius),
                    Background = gradient,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Left
                });
            }
        }
        else
        {
            var sweepContainer = new Border
            {
                Width = width,
                Height = _barHeight,
                CornerRadius = new CornerRadius(radius),
                ClipToBounds = true,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left
            };
            sweepContainer.Clip = new RectangleGeometry(new Rect(0, 0, width, _barHeight), radius, radius);

            var sweepWidth = Math.Min(width, Math.Max(44.0, width * 0.36));
            var sweepGradient = new LinearGradientBrush
            {
                StartPoint = new WpfPoint(0, 0.5),
                EndPoint = new WpfPoint(1, 0.5),
                GradientStops =
                {
                    new GradientStop(WpfColor.FromArgb(0x59, _fillColor.R, _fillColor.G, _fillColor.B), 0.0),
                    new GradientStop(WpfColor.FromArgb(0xF2, _fillColor.R, _fillColor.G, _fillColor.B), 0.5),
                    new GradientStop(WpfColor.FromArgb(0x59, _fillColor.R, _fillColor.G, _fillColor.B), 1.0)
                }
            };
            if (sweepGradient.CanFreeze) sweepGradient.Freeze();

            var maxTravel = Math.Max(0, width - sweepWidth);
            var translate = new TranslateTransform(maxTravel * 0.5, 0);

            var sweepBar = new Border
            {
                Width = sweepWidth,
                Height = _barHeight,
                CornerRadius = new CornerRadius(radius),
                Background = sweepGradient,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                RenderTransform = translate
            };

            if (_animateIndeterminate && SystemParameters.ClientAreaAnimation && maxTravel > 1)
            {
                var anim = new DoubleAnimation
                {
                    From = 0,
                    To = maxTravel,
                    Duration = TimeSpan.FromSeconds(1.4),
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                translate.BeginAnimation(TranslateTransform.XProperty, anim);
            }

            sweepContainer.Child = sweepBar;
            Children.Add(sweepContainer);
        }

        if (_showPeakTick && _peakPercent is int peak)
        {
            var fraction = Math.Clamp(peak, 2, 98) / 100.0;
            var tickX = width * fraction;
            var tick = new Line
            {
                X1 = tickX,
                Y1 = (_barHeight / 2.0) - 5.5,
                X2 = tickX,
                Y2 = (_barHeight / 2.0) + 5.5,
                Stroke = DesignTokens.MarkerPeakBrush,
                StrokeThickness = 1.5,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeDashArray = new DoubleCollection { 2.1, 1.3 },
                IsHitTestVisible = false
            };
            Children.Add(tick);
        }
    }
}
