using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using EtaBar.Core;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfCursors = System.Windows.Input.Cursors;
using WpfPoint = System.Windows.Point;

namespace EtaBar.App.Controls;

/// <summary>
/// Elevated amber-rimmed <c>waiting_user</c> banner (<c>docs/DESIGN.md</c> §4.4, §6).
/// </summary>
public sealed class WaitingBannerControl : Border
{
    public WaitingBannerControl(TaskSnapshot task, Action onOpen)
        : this(task, ResolvedLanguage.English, onOpen)
    {
    }

    public WaitingBannerControl(TaskSnapshot task, ResolvedLanguage language, Action onOpen)
    {
        CornerRadius = new CornerRadius(12);
        Background = DesignTokens.SurfaceBannerWellBrush;
        BorderBrush = DesignTokens.BannerOuterBorderBrush;
        BorderThickness = new Thickness(1);
        SnapsToDevicePixels = true;

        var wash = new LinearGradientBrush
        {
            StartPoint = new WpfPoint(0, 0),
            EndPoint = new WpfPoint(1, 1),
            GradientStops =
            {
                new GradientStop(WpfColor.FromArgb(0x1C, 0xF5, 0xA5, 0x24), 0.0),
                new GradientStop(WpfColor.FromArgb(0x0D, 0xF5, 0xA5, 0x24), 0.5),
                new GradientStop(WpfColor.FromArgb(0x05, 0xF5, 0xA5, 0x24), 1.0)
            }
        };
        if (wash.CanFreeze) wash.Freeze();

        var innerFrame = new Border
        {
            CornerRadius = new CornerRadius(11),
            BorderBrush = DesignTokens.BannerInnerBorderBrush,
            BorderThickness = new Thickness(1),
            Background = wash,
            Padding = new Thickness(10, 8, 10, 8)
        };

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dot = CeramicPrimitives.CreateStatusDot(DesignTokens.AccentAttentionColor, size: 8, glowBlur: 9);
        dot.Margin = new Thickness(0, 0, 10, 0);
        dot.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(dot, 0);
        row.Children.Add(dot);

        var textStack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        textStack.Children.Add(CeramicPrimitives.CreateTextBlock(
            task.Title,
            fontSize: 13.5,
            fontWeight: FontWeights.SemiBold,
            foreground: DesignTokens.InkPrimaryBrush,
            singleLineEllipsis: true));

        var subtitle = CeramicPrimitives.CreateTextBlock(
            task.GetWaitingReason(language),
            fontSize: 11.5,
            fontWeight: FontWeights.Normal,
            foreground: DesignTokens.InkSecondaryBrush,
            singleLineEllipsis: true);
        subtitle.Margin = new Thickness(0, 2, 0, 0);
        textStack.Children.Add(subtitle);

        Grid.SetColumn(textStack, 1);
        row.Children.Add(textStack);

        var openLabel = CeramicPrimitives.CreateTextBlock(
            L10n.OpenAction(language),
            fontSize: 11.5,
            fontWeight: FontWeights.Medium,
            foreground: DesignTokens.InkPrimaryBrush);

        var openButton = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = DesignTokens.OpenButtonBgBrush,
            BorderBrush = DesignTokens.OpenButtonBorderBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 4, 12, 4),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = WpfCursors.Hand,
            Child = openLabel
        };

        openButton.MouseEnter += (_, _) =>
        {
            openButton.Background = DesignTokens.OpenButtonHoverBgBrush;
            openButton.BorderBrush = DesignTokens.OpenButtonHoverBorderBrush;
        };
        openButton.MouseLeave += (_, _) =>
        {
            openButton.Background = DesignTokens.OpenButtonBgBrush;
            openButton.BorderBrush = DesignTokens.OpenButtonBorderBrush;
        };
        openButton.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onOpen();
        };

        Grid.SetColumn(openButton, 2);
        row.Children.Add(openButton);

        innerFrame.Child = row;
        Child = innerFrame;
    }
}

/// <summary>
/// Quiet single-line emerald (<c>#34D399 @ 42%</c>) or coral-rose (<c>#FB7185 @ 55%</c>) notice
/// for newly completed or failed/interrupted tasks (<c>docs/DESIGN.md</c> §4.4).
/// </summary>
public sealed class TerminalNoticeControl : Border
{
    public TerminalNoticeControl(TaskSnapshot task, DateTimeOffset referenceNow, Action onOpen)
        : this(task, referenceNow, ResolvedLanguage.English, onOpen)
    {
    }

    public TerminalNoticeControl(
        TaskSnapshot task,
        DateTimeOffset referenceNow,
        ResolvedLanguage language,
        Action onOpen)
    {
        var accentColor = task.Status == EtaBar.Core.TaskStatus.Done
            ? DesignTokens.AccentDoneColor
            : DesignTokens.AccentFailedColor;
        var borderOpacity = task.Status == EtaBar.Core.TaskStatus.Done ? 0.42 : 0.55;
        var prefix = L10n.DonePrefix(task.Status, language);

        var idleBg = DesignTokens.WithOpacity(accentColor, 0.06);
        var hoverBg = DesignTokens.WithOpacity(accentColor, 0.11);

        CornerRadius = new CornerRadius(10);
        Background = idleBg;
        BorderBrush = DesignTokens.WithOpacity(accentColor, borderOpacity);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(10, 7, 10, 7);
        Cursor = WpfCursors.Hand;
        SnapsToDevicePixels = true;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dot = CeramicPrimitives.CreateStatusDot(accentColor, size: 6.5, glowBlur: 6);
        dot.Margin = new Thickness(0, 0, 8, 0);
        dot.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(dot, 0);
        grid.Children.Add(dot);

        var prefixBlock = CeramicPrimitives.CreateTextBlock(
            prefix,
            fontSize: 11.5,
            fontWeight: FontWeights.Medium,
            foreground: DesignTokens.Freeze(new SolidColorBrush(accentColor)));
        prefixBlock.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(prefixBlock, 1);
        grid.Children.Add(prefixBlock);

        var sepBlock = CeramicPrimitives.CreateTextBlock(
            " · ",
            fontSize: 11.5,
            fontWeight: FontWeights.Normal,
            foreground: DesignTokens.WithOpacity(DesignTokens.InkSecondaryColor, 0.6));
        sepBlock.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(sepBlock, 2);
        grid.Children.Add(sepBlock);

        var titleBlock = CeramicPrimitives.CreateTextBlock(
            task.Title,
            fontSize: 12.5,
            fontWeight: FontWeights.SemiBold,
            foreground: DesignTokens.InkPrimaryBrush,
            singleLineEllipsis: true);
        titleBlock.VerticalAlignment = VerticalAlignment.Center;
        titleBlock.Margin = new Thickness(0, 0, 6, 0);
        Grid.SetColumn(titleBlock, 3);
        grid.Children.Add(titleBlock);

        var ageBlock = CeramicPrimitives.CreateTextBlock(
            task.GetRelativeAgeLabel(referenceNow, language),
            fontSize: 11.5,
            fontWeight: FontWeights.Normal,
            foreground: DesignTokens.InkSecondaryBrush,
            tabularDigits: true);
        ageBlock.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(ageBlock, 4);
        grid.Children.Add(ageBlock);

        Child = grid;

        MouseEnter += (_, _) => Background = hoverBg;
        MouseLeave += (_, _) => Background = idleBg;
        MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onOpen();
        };
    }
}

/// <summary>
/// Single active task block rendered inside the Expanded Floating HUD.
/// </summary>
public sealed class TaskRowControl : Border
{
    public TaskRowControl(
        TaskSnapshot task,
        int? peakPercent,
        DateTimeOffset referenceNow,
        DateTimeOffset? snapshotGeneratedAt,
        bool animateIndeterminate,
        Action onOpen)
        : this(task, peakPercent, referenceNow, snapshotGeneratedAt, ResolvedLanguage.English, animateIndeterminate, onOpen)
    {
    }

    public TaskRowControl(
        TaskSnapshot task,
        int? peakPercent,
        DateTimeOffset referenceNow,
        DateTimeOffset? snapshotGeneratedAt,
        ResolvedLanguage language,
        bool animateIndeterminate,
        Action onOpen,
        bool isShowingAllSubagents = false,
        Action? onToggleShowAllSubagents = null)
    {
        CornerRadius = new CornerRadius(8);
        Background = System.Windows.Media.Brushes.Transparent;
        Padding = new Thickness(6, 4, 6, 4);
        Cursor = WpfCursors.Hand;
        SnapsToDevicePixels = true;

        var dotColor = (task.Stalled || task.Status == EtaBar.Core.TaskStatus.WaitingUser)
            ? DesignTokens.AccentAttentionColor
            : DesignTokens.AccentProgressColor;

        var stack = new StackPanel { Orientation = System.Windows.Controls.Orientation.Vertical };

        // Line 1: 7pt status dot + title on left; bold tabular ETA (or Stalled Xm) on right.
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dot = CeramicPrimitives.CreateStatusDot(dotColor, size: 7, glowBlur: 8);
        dot.VerticalAlignment = VerticalAlignment.Center;
        dot.Margin = new Thickness(0, 1, 7, 0);
        Grid.SetColumn(dot, 0);
        headerGrid.Children.Add(dot);

        var titleBlock = CeramicPrimitives.CreateTextBlock(
            task.Title,
            fontSize: 13.5,
            fontWeight: FontWeights.SemiBold,
            foreground: DesignTokens.InkPrimaryBrush,
            singleLineEllipsis: true);
        titleBlock.VerticalAlignment = VerticalAlignment.Center;
        titleBlock.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(titleBlock, 1);
        headerGrid.Children.Add(titleBlock);

        if (task.Stalled)
        {
            var stalledBlock = CeramicPrimitives.CreateTextBlock(
                task.GetStalledReadout(referenceNow, snapshotGeneratedAt, language),
                fontSize: 12.5,
                fontWeight: FontWeights.SemiBold,
                foreground: DesignTokens.AccentAttentionBrush,
                tabularDigits: true);
            stalledBlock.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(stalledBlock, 2);
            headerGrid.Children.Add(stalledBlock);
        }
        else if (!task.Eta.ScopeExpanded)
        {
            var headerEtaLabel = task.Status == EtaBar.Core.TaskStatus.WaitingBackground
                ? L10n.EtaLabel("waiting", language)
                : task.GetLocalizedEtaLabel(language);
            var etaBlock = CeramicPrimitives.CreateTextBlock(
                headerEtaLabel,
                fontSize: 13.5,
                fontWeight: FontWeights.SemiBold,
                foreground: DesignTokens.InkPrimaryBrush,
                tabularDigits: true);
            etaBlock.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(etaBlock, 2);
            headerGrid.Children.Add(etaBlock);
        }

        stack.Children.Add(headerGrid);

        // Line 2 (indented 14dip): stage / scope-expanded caption + percent%.
        if (!task.Stalled)
        {
            var subtitleText = GetSubtitleText(task, language);
            var subGrid = new Grid
            {
                Margin = new Thickness(DesignTokens.TaskContentIndent, 5, 0, 0)
            };
            subGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            subGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var subBlock = CeramicPrimitives.CreateTextBlock(
                subtitleText,
                fontSize: 11.5,
                fontWeight: task.Eta.ScopeExpanded ? FontWeights.Medium : FontWeights.Normal,
                foreground: DesignTokens.InkSecondaryBrush,
                tabularDigits: task.Eta.ScopeExpanded,
                singleLineEllipsis: true);
            subBlock.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetColumn(subBlock, 0);
            subGrid.Children.Add(subBlock);

            if (task.ClampedPercent is int pct)
            {
                var pctBlock = CeramicPrimitives.CreateTextBlock(
                    $"{pct}%",
                    fontSize: 11.5,
                    fontWeight: FontWeights.Normal,
                    foreground: DesignTokens.InkSecondaryBrush,
                    tabularDigits: true);
                Grid.SetColumn(pctBlock, 1);
                subGrid.Children.Add(pctBlock);
            }

            stack.Children.Add(subGrid);
        }

        // Line 3 (indented 14dip): 5dip progress bar (or 6dip static diagonal stalled hatch).
        var bar = new CeramicProgressBar(
            percent: task.ClampedPercent,
            stalled: task.Stalled,
            peakPercent: peakPercent,
            height: task.Stalled ? 6 : 5,
            fillColor: DesignTokens.AccentProgressColor,
            trackBrush: DesignTokens.TrackBaseBrush,
            showPeakTick: task.Eta.ScopeExpanded,
            animateIndeterminate: animateIndeterminate)
        {
            Margin = new Thickness(DesignTokens.TaskContentIndent, task.Stalled ? 7 : 6, 0, 0)
        };
        stack.Children.Add(bar);

        // Subagents (urgency-sorted and folded beyond 4 rows unless explicitly expanded)
        if (task.Subagents.Count > 0)
        {
            var plan = TaskOrdering.BuildSubagentDisplayPlan(task.Subagents, isShowingAllSubagents);
            var subList = new StackPanel
            {
                Margin = new Thickness(DesignTokens.TaskContentIndent + 2, 9, 0, 0)
            };

            for (var i = 0; i < plan.Visible.Count; i++)
            {
                var subRow = CreateSubagentRow(plan.Visible[i], language, animateIndeterminate);
                if (i > 0)
                {
                    subRow.Margin = new Thickness(0, 7, 0, 0);
                }
                subList.Children.Add(subRow);
            }

            if (plan.CanToggle)
            {
                var toggleRow = CreateSubagentFoldToggleRow(plan, language, onToggleShowAllSubagents);
                toggleRow.Margin = new Thickness(0, 7, 0, 0);
                subList.Children.Add(toggleRow);
            }

            stack.Children.Add(subList);
        }

        Child = stack;

        MouseEnter += (_, _) => Background = DesignTokens.RowHoverBrush;
        MouseLeave += (_, _) => Background = System.Windows.Media.Brushes.Transparent;
        MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onOpen();
        };
    }

    private static Grid CreateSubagentRow(SubagentSnapshot subagent, ResolvedLanguage language, bool animateIndeterminate)
    {
        var barColor = subagent.Status switch
        {
            EtaBar.Core.TaskStatus.Done => DesignTokens.AccentDoneColor,
            EtaBar.Core.TaskStatus.Failed or EtaBar.Core.TaskStatus.Interrupted => DesignTokens.AccentFailedColor,
            EtaBar.Core.TaskStatus.WaitingUser => DesignTokens.AccentAttentionColor,
            _ => DesignTokens.AccentSubagentColor
        };

        var outer = new Grid();
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var branch = CeramicPrimitives.CreateBranchCornerMark();
        branch.VerticalAlignment = VerticalAlignment.Top;
        branch.Margin = new Thickness(0, 2, 6, 0);
        Grid.SetColumn(branch, 0);
        outer.Children.Add(branch);

        var body = new StackPanel();
        body.Children.Add(CeramicPrimitives.CreateTextBlock(
            subagent.Title,
            fontSize: 11.5,
            fontWeight: FontWeights.Normal,
            foreground: DesignTokens.InkSubtleLightBrush,
            singleLineEllipsis: true));

        var barRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        barRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var subBar = new CeramicProgressBar(
            percent: subagent.ClampedPercent,
            stalled: false,
            peakPercent: null,
            height: 3.5,
            fillColor: barColor,
            trackBrush: DesignTokens.TrackBaseBrush,
            showPeakTick: false,
            animateIndeterminate: animateIndeterminate);
        subBar.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(subBar, 0);
        barRow.Children.Add(subBar);

        var readout = CeramicPrimitives.CreateTextBlock(
            subagent.GetRightReadout(language),
            fontSize: 11.5,
            fontWeight: FontWeights.Normal,
            foreground: DesignTokens.InkSecondaryBrush,
            tabularDigits: true);
        readout.MinWidth = 32;
        readout.TextAlignment = TextAlignment.Right;
        readout.Margin = new Thickness(8, 0, 0, 0);
        readout.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(readout, 1);
        barRow.Children.Add(readout);

        body.Children.Add(barRow);
        Grid.SetColumn(body, 1);
        outer.Children.Add(body);
        return outer;
    }

    private static Border CreateSubagentFoldToggleRow(
        SubagentDisplayPlan plan,
        ResolvedLanguage language,
        Action? onToggle)
    {
        var labelText = plan.IsExpandedAll
            ? L10n.CollapseSubagentsLabel(language)
            : L10n.HiddenSubagentsSummary(plan, language);
        var glyph = plan.IsExpandedAll ? "▾" : "▸";

        var glyphBlock = CeramicPrimitives.CreateTextBlock(
            glyph,
            fontSize: 10.5,
            fontWeight: FontWeights.SemiBold,
            foreground: DesignTokens.InkSecondaryBrush);
        glyphBlock.VerticalAlignment = VerticalAlignment.Center;
        glyphBlock.Margin = new Thickness(0, 0, 5, 0);

        var textBlock = CeramicPrimitives.CreateTextBlock(
            labelText,
            fontSize: 11.0,
            fontWeight: FontWeights.Medium,
            foreground: DesignTokens.InkSecondaryBrush,
            tabularDigits: true,
            singleLineEllipsis: true);
        textBlock.VerticalAlignment = VerticalAlignment.Center;

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(glyphBlock, 0);
        Grid.SetColumn(textBlock, 1);
        row.Children.Add(glyphBlock);
        row.Children.Add(textBlock);

        var hoverBg = DesignTokens.WithOpacity(System.Windows.Media.Colors.White, 0.06);
        var border = new Border
        {
            CornerRadius = new CornerRadius(5),
            Background = System.Windows.Media.Brushes.Transparent,
            Padding = new Thickness(4, 2, 4, 2),
            Cursor = WpfCursors.Hand,
            Tag = "SubagentFoldToggle",
            Child = row
        };

        border.MouseEnter += (_, _) =>
        {
            border.Background = hoverBg;
            glyphBlock.Foreground = DesignTokens.InkSubtleLightBrush;
            textBlock.Foreground = DesignTokens.InkSubtleLightBrush;
        };
        border.MouseLeave += (_, _) =>
        {
            border.Background = System.Windows.Media.Brushes.Transparent;
            glyphBlock.Foreground = DesignTokens.InkSecondaryBrush;
            textBlock.Foreground = DesignTokens.InkSecondaryBrush;
        };
        border.MouseLeftButtonDown += (_, e) => e.Handled = true;
        border.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onToggle?.Invoke();
        };

        return border;
    }

    private static string GetSubtitleText(TaskSnapshot task, ResolvedLanguage language)
    {
        if (task.Eta.ScopeExpanded)
        {
            return L10n.ScopeExpandedCaption(task.Eta.Label, language);
        }
        if (!string.IsNullOrWhiteSpace(task.Stage))
        {
            return task.Stage;
        }
        if (task.Status == EtaBar.Core.TaskStatus.WaitingBackground)
        {
            return L10n.WaitingBackgroundSubtitle(language);
        }
        return L10n.WorkingSubtitle(language);
    }
}

/// <summary>
/// Compact Floating Pill (<c>268×40</c>) surfacing strictly the single highest-urgency task
/// with a top-right red attention badge (<c>#FF453A</c>).
/// </summary>
public sealed class CompactPillControl : Grid
{
    public CompactPillControl(
        TaskSnapshot task,
        int additionalCount,
        int attentionCount,
        DateTimeOffset referenceNow,
        DateTimeOffset? snapshotGeneratedAt,
        bool animateIndeterminate)
        : this(task, additionalCount, attentionCount, referenceNow, snapshotGeneratedAt, ResolvedLanguage.English, animateIndeterminate)
    {
    }

    public CompactPillControl(
        TaskSnapshot task,
        int additionalCount,
        int attentionCount,
        DateTimeOffset referenceNow,
        DateTimeOffset? snapshotGeneratedAt,
        ResolvedLanguage language,
        bool animateIndeterminate)
    {
        Width = DesignTokens.CompactWidth;
        Height = DesignTokens.CompactHeight;
        ClipToBounds = false;
        Cursor = WpfCursors.Hand;
        SnapsToDevicePixels = true;

        var dotColor = (task.Status == EtaBar.Core.TaskStatus.WaitingUser || task.Stalled)
            ? DesignTokens.AccentAttentionColor
            : task.Status switch
            {
                EtaBar.Core.TaskStatus.Done => DesignTokens.AccentDoneColor,
                EtaBar.Core.TaskStatus.Failed or EtaBar.Core.TaskStatus.Interrupted => DesignTokens.AccentFailedColor,
                _ => DesignTokens.AccentProgressColor
            };

        var barColor = task.Status switch
        {
            EtaBar.Core.TaskStatus.WaitingUser => DesignTokens.AccentAttentionColor,
            EtaBar.Core.TaskStatus.Done => DesignTokens.AccentDoneColor,
            EtaBar.Core.TaskStatus.Failed or EtaBar.Core.TaskStatus.Interrupted => DesignTokens.AccentFailedColor,
            _ => DesignTokens.AccentProgressColor
        };

        var readoutBrush = (task.Status == EtaBar.Core.TaskStatus.WaitingUser || task.Stalled)
            ? DesignTokens.AccentAttentionBrush
            : task.Status == EtaBar.Core.TaskStatus.Done
                ? DesignTokens.AccentDoneBrush
                : task.Status.IsFailureOrInterrupted()
                    ? DesignTokens.AccentFailedBrush
                    : DesignTokens.InkPrimaryBrush;

        var card = new Border
        {
            Width = DesignTokens.CompactWidth,
            Height = DesignTokens.CompactHeight,
            CornerRadius = new CornerRadius(DesignTokens.CompactCornerRadius),
            Background = DesignTokens.SurfaceHudBrush,
            BorderBrush = DesignTokens.BorderSpecularBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 0, 12, 0),
            Effect = new DropShadowEffect
            {
                Color = System.Windows.Media.Colors.Black,
                Opacity = 0.52,
                BlurRadius = 18,
                ShadowDepth = 6,
                Direction = 270
            }
        };

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dot = CeramicPrimitives.CreateStatusDot(dotColor, size: 7, glowBlur: 8);
        dot.VerticalAlignment = VerticalAlignment.Center;
        dot.Margin = new Thickness(0, 0, 9, 0);
        Grid.SetColumn(dot, 0);
        row.Children.Add(dot);

        var center = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 9, 0)
        };
        center.Children.Add(CeramicPrimitives.CreateTextBlock(
            task.Title,
            fontSize: 12.5,
            fontWeight: FontWeights.SemiBold,
            foreground: DesignTokens.InkPrimaryBrush,
            singleLineEllipsis: true));

        var barPercent = task.Status == EtaBar.Core.TaskStatus.WaitingUser
            ? (task.ClampedPercent ?? 100)
            : task.ClampedPercent;

        var hairline = new CeramicProgressBar(
            percent: barPercent,
            stalled: task.Stalled,
            peakPercent: null,
            height: 3,
            fillColor: barColor,
            trackBrush: DesignTokens.TrackBaseCompactBrush,
            showPeakTick: false,
            animateIndeterminate: animateIndeterminate)
        {
            Margin = new Thickness(0, 4, 0, 0)
        };
        center.Children.Add(hairline);
        Grid.SetColumn(center, 1);
        row.Children.Add(center);

        var rightStack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        rightStack.Children.Add(CeramicPrimitives.CreateTextBlock(
            task.GetCompactReadout(referenceNow, snapshotGeneratedAt, language),
            fontSize: 12.5,
            fontWeight: FontWeights.SemiBold,
            foreground: readoutBrush,
            tabularDigits: true));

        if (additionalCount > 0)
        {
            var extraBadge = new Border
            {
                CornerRadius = new CornerRadius(5),
                Background = DesignTokens.ExtraBadgeBgBrush,
                Padding = new Thickness(5, 2, 5, 2),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = CeramicPrimitives.CreateTextBlock(
                    $"+{additionalCount}",
                    fontSize: 10.5,
                    fontWeight: FontWeights.Medium,
                    foreground: DesignTokens.InkSecondaryBrush,
                    tabularDigits: true)
            };
            rightStack.Children.Add(extraBadge);
        }

        Grid.SetColumn(rightStack, 2);
        row.Children.Add(rightStack);

        card.Child = row;
        Children.Add(card);

        if (attentionCount > 0)
        {
            var badge = CeramicPrimitives.CreateAttentionBadge(attentionCount);
            badge.Margin = new Thickness(0, -6, -6, 0);
            Children.Add(badge);
        }

        MouseEnter += (_, _) => card.BorderBrush = DesignTokens.BorderHoverBrush;
        MouseLeave += (_, _) => card.BorderBrush = DesignTokens.BorderSpecularBrush;
    }
}

/// <summary>
/// Optional Quiet Resting Pill (<c>108×28</c>, <c>0.48</c> idle opacity brightening to <c>1.0</c> on hover).
/// </summary>
public sealed class RestingPillControl : Border
{
    public RestingPillControl(ResolvedLanguage language = ResolvedLanguage.English)
    {
        MinWidth = DesignTokens.RestingWidth;
        Height = DesignTokens.RestingHeight;
        CornerRadius = new CornerRadius(DesignTokens.RestingCornerRadius);
        Background = DesignTokens.SurfaceHudBrush;
        BorderBrush = DesignTokens.BorderSpecularIdleBrush;
        BorderThickness = new Thickness(1);
        Padding = new Thickness(10, 0, 10, 0);
        Opacity = 0.48;
        Cursor = WpfCursors.Hand;
        SnapsToDevicePixels = true;
        Effect = new DropShadowEffect
        {
            Color = System.Windows.Media.Colors.Black,
            Opacity = 0.42,
            BlurRadius = 14,
            ShadowDepth = 4,
            Direction = 270
        };

        var row = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        row.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 5,
            Height = 5,
            Fill = DesignTokens.WithOpacity(DesignTokens.InkSecondaryColor, 0.55),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0)
        });

        row.Children.Add(CeramicPrimitives.CreateTextBlock(
            L10n.RestingIdleLabel(language),
            fontSize: 11,
            fontWeight: FontWeights.Medium,
            foreground: DesignTokens.InkSecondaryBrush));

        Child = row;

        MouseEnter += (_, _) => Opacity = 1.0;
        MouseLeave += (_, _) => Opacity = 0.48;
    }
}
