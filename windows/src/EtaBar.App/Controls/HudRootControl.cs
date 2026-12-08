using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using EtaBar.Core;
using WpfCursors = System.Windows.Input.Cursors;

namespace EtaBar.App.Controls;

/// <summary>
/// Root Obsidian Ceramic visual element shared identically by the live <see cref="HudWindow"/>
/// and the offscreen <see cref="QARenderer"/>.
/// </summary>
public sealed class HudRootControl : Grid
{
    private readonly bool _autoSubscribe;

    public HudViewModel ViewModel { get; }
    public bool AnimateIndeterminate { get; }

    public event EventHandler<DragSurfaceInteractionEventArgs>? InteractiveDragSurfaceMouseDown;

    public HudRootControl(HudViewModel viewModel, bool animateIndeterminate = true, bool autoSubscribe = true)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        AnimateIndeterminate = animateIndeterminate;
        _autoSubscribe = autoSubscribe;

        ClipToBounds = false;
        SnapsToDevicePixels = true;

        if (_autoSubscribe)
        {
            ViewModel.StateChanged += OnViewModelStateChanged;
        }
        Rebuild();
    }

    public void Detach()
    {
        if (_autoSubscribe)
        {
            ViewModel.StateChanged -= OnViewModelStateChanged;
        }
    }

    private void OnViewModelStateChanged(object? sender, EventArgs e)
    {
        Rebuild();
    }

    public void Rebuild()
    {
        Children.Clear();

        if (ViewModel.IsTransientDropOnly && ViewModel.TransientWaitingBannerTask is TaskSnapshot dropTask)
        {
            Children.Add(BuildTransientDropBanner(dropTask));
            return;
        }

        if (ViewModel.IsIdle)
        {
            if (ViewModel.TransientWaitingBannerTask is TaskSnapshot idleDrop)
            {
                Children.Add(BuildTransientDropBanner(idleDrop));
                return;
            }

            var resting = new RestingPillControl(ViewModel.ResolvedLanguage);
            resting.MouseLeftButtonDown += (_, e) =>
            {
                InteractiveDragSurfaceMouseDown?.Invoke(
                    this,
                    new DragSurfaceInteractionEventArgs(
                        resting,
                        e,
                        dragThresholdPx: 3.0,
                        onClickWithoutDrag: () => ViewModel.ExpandFromCompact(),
                        onDoubleClick: null));
            };
            Children.Add(resting);
            return;
        }

        if (ViewModel.PresentationMode == HudPresentationMode.Compact)
        {
            var stack = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Vertical,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right
            };

            if (ViewModel.TransientWaitingBannerTask is TaskSnapshot transient)
            {
                var banner = BuildTransientDropBanner(transient);
                banner.Margin = new Thickness(0, 0, 0, 8);
                stack.Children.Add(banner);
            }

            if (ViewModel.CompactRepresentative is TaskSnapshot rep)
            {
                var pill = new CompactPillControl(
                    rep,
                    ViewModel.AdditionalTaskCount,
                    ViewModel.AttentionCount,
                    ViewModel.ReferenceNow,
                    ViewModel.DisplayedSnapshot.GeneratedDate,
                    ViewModel.ResolvedLanguage,
                    AnimateIndeterminate);
                pill.MouseLeftButtonDown += (_, e) =>
                {
                    InteractiveDragSurfaceMouseDown?.Invoke(
                        this,
                        new DragSurfaceInteractionEventArgs(
                            pill,
                            e,
                            dragThresholdPx: 3.0,
                            onClickWithoutDrag: () => ViewModel.ExpandFromCompact(),
                            onDoubleClick: null));
                };
                stack.Children.Add(pill);
            }

            Children.Add(stack);
            return;
        }

        Children.Add(BuildExpandedCard());
    }

    private FrameworkElement BuildTransientDropBanner(TaskSnapshot task)
    {
        return new WaitingBannerControl(task, ViewModel.ResolvedLanguage, () => ViewModel.OpenTask(task))
        {
            Width = DesignTokens.ExpandedWidth - 24,
            Effect = new DropShadowEffect
            {
                Color = System.Windows.Media.Colors.Black,
                Opacity = 0.54,
                BlurRadius = 20,
                ShadowDepth = 7,
                Direction = 270
            }
        };
    }

    private Border BuildExpandedCard()
    {
        var card = new Border
        {
            Width = DesignTokens.ExpandedWidth,
            CornerRadius = new CornerRadius(DesignTokens.ExpandedCornerRadius),
            Background = DesignTokens.SurfaceHudBrush,
            BorderBrush = DesignTokens.BorderSpecularBrush,
            BorderThickness = new Thickness(1),
            SnapsToDevicePixels = true,
            Effect = new DropShadowEffect
            {
                Color = System.Windows.Media.Colors.Black,
                Opacity = 0.58,
                BlurRadius = 22,
                ShadowDepth = 7,
                Direction = 270
            }
        };

        var rootStack = new StackPanel { Orientation = System.Windows.Controls.Orientation.Vertical };
        rootStack.Children.Add(BuildGrabBar());

        var contentContainer = BuildTaskStackContent();
        if (ViewModel.VisibleTasks.Count > 4)
        {
            var scroll = new ScrollViewer
            {
                MaxHeight = DesignTokens.ExpandedMaxHeight - 28,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                PanningMode = PanningMode.VerticalOnly,
                Margin = new Thickness(12, 2, 12, 12),
                Content = contentContainer
            };
            rootStack.Children.Add(scroll);
        }
        else
        {
            contentContainer.Margin = new Thickness(12, 2, 12, 12);
            rootStack.Children.Add(contentContainer);
        }

        card.Child = rootStack;
        return card;
    }

    private Grid BuildGrabBar()
    {
        var bar = new Grid
        {
            Height = 22,
            Margin = new Thickness(10, 2, 10, 0),
            Background = System.Windows.Media.Brushes.Transparent,
            Cursor = WpfCursors.SizeAll
        };

        var capsule = new Border
        {
            Width = 32,
            Height = 3.5,
            CornerRadius = new CornerRadius(1.75),
            Background = DesignTokens.GrabCapsuleBrush,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        bar.Children.Add(capsule);

        var collapseDash = new Border
        {
            Width = 10,
            Height = 1.5,
            CornerRadius = new CornerRadius(0.75),
            Background = DesignTokens.InkSecondaryBrush,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var collapseBtn = new Border
        {
            Width = 22,
            Height = 18,
            Background = System.Windows.Media.Brushes.Transparent,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = WpfCursors.Hand,
            ToolTip = L10n.CollapseTooltip(ViewModel.ResolvedLanguage),
            Child = collapseDash
        };
        collapseBtn.MouseEnter += (_, _) => collapseDash.Background = DesignTokens.InkPrimaryBrush;
        collapseBtn.MouseLeave += (_, _) => collapseDash.Background = DesignTokens.InkSecondaryBrush;
        collapseBtn.MouseLeftButtonDown += (_, e) => e.Handled = true;
        collapseBtn.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            ViewModel.CollapseToCompact();
        };
        bar.Children.Add(collapseBtn);

        bar.MouseEnter += (_, _) => capsule.Background = DesignTokens.GrabCapsuleHoverBrush;
        bar.MouseLeave += (_, _) => capsule.Background = DesignTokens.GrabCapsuleBrush;
        bar.MouseLeftButtonDown += (_, e) =>
        {
            InteractiveDragSurfaceMouseDown?.Invoke(
                this,
                new DragSurfaceInteractionEventArgs(
                    bar,
                    e,
                    dragThresholdPx: 0.0,
                    onClickWithoutDrag: null,
                    onDoubleClick: () => ViewModel.CollapseToCompact()));
        };

        return bar;
    }

    private StackPanel BuildTaskStackContent()
    {
        var lang = ViewModel.ResolvedLanguage;
        var stack = new StackPanel { Orientation = System.Windows.Controls.Orientation.Vertical };
        var waiting = ViewModel.WaitingUserTasks;
        var remaining = ViewModel.NonWaitingTasks;

        if (waiting.Count > 0)
        {
            for (var i = 0; i < waiting.Count; i++)
            {
                var wTask = waiting[i];
                var banner = new WaitingBannerControl(wTask, lang, () => ViewModel.OpenTask(wTask));
                if (i > 0)
                {
                    banner.Margin = new Thickness(0, 8, 0, 0);
                }
                stack.Children.Add(banner);
            }

            if (remaining.Count > 0)
            {
                stack.Children.Add(CeramicPrimitives.CreateDivider());
            }
        }

        for (var i = 0; i < remaining.Count; i++)
        {
            var task = remaining[i];
            if (i > 0)
            {
                if (remaining[i - 1].Status.IsTerminal() && task.Status.IsTerminal())
                {
                    stack.Children.Add(new Border { Height = 6 });
                }
                else
                {
                    stack.Children.Add(CeramicPrimitives.CreateDivider());
                }
            }

            if (task.Status.IsTerminal())
            {
                stack.Children.Add(new TerminalNoticeControl(
                    task,
                    ViewModel.ReferenceNow,
                    lang,
                    () => ViewModel.OpenTask(task)));
            }
            else
            {
                stack.Children.Add(new TaskRowControl(
                    task,
                    ViewModel.PeakPercent(task),
                    ViewModel.ReferenceNow,
                    ViewModel.DisplayedSnapshot.GeneratedDate,
                    lang,
                    AnimateIndeterminate,
                    () => ViewModel.OpenTask(task)));
            }
        }

        return stack;
    }
}

public sealed class DragSurfaceInteractionEventArgs : EventArgs
{
    public FrameworkElement Element { get; }
    public System.Windows.Input.MouseButtonEventArgs MouseEvent { get; }
    public double DragThresholdPx { get; }
    public Action? OnClickWithoutDrag { get; }
    public Action? OnDoubleClick { get; }

    public DragSurfaceInteractionEventArgs(
        FrameworkElement element,
        System.Windows.Input.MouseButtonEventArgs mouseEvent,
        double dragThresholdPx,
        Action? onClickWithoutDrag,
        Action? onDoubleClick)
    {
        Element = element;
        MouseEvent = mouseEvent;
        DragThresholdPx = dragThresholdPx;
        OnClickWithoutDrag = onClickWithoutDrag;
        OnDoubleClick = onDoubleClick;
    }
}
