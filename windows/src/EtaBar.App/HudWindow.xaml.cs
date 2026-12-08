using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using EtaBar.App.Controls;
using EtaBar.Core;
using WpfSize = System.Windows.Size;

namespace EtaBar.App;

/// <summary>
/// Borderless, strictly non-activating (<c>WS_EX_NOACTIVATE</c> + <c>WM_MOUSEACTIVATE -> MA_NOACTIVATE</c>)
/// floating Obsidian Ceramic HUD window with 1:1 DPI-independent dragging, magnetic 12-DIP edge snapping,
/// smart expansion anchoring, and per-monitor position persistence.
/// </summary>
public partial class HudWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;
    private const int WmDisplayChange = 0x007E;
    private const int WmSettingChange = 0x001A;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    private static readonly IntPtr HwndTopMost = new(-1);
    private static readonly IntPtr HwndNoTopMost = new(-2);

    private readonly HudViewModel _viewModel;
    private readonly HudRootControl _rootControl;

    private IntPtr _hwnd;
    private HwndSource? _hwndSource;
    private bool _hasPositionedOnce;
    private bool _allowClose;

    private bool _isPointerInteractionActive;
    private bool _hasPendingSync;
    private bool _hasPendingDisplayReposition;
    private int _syncVersion;
    private MonitorHelper.POINT _dragStartCursorPx;
    private MonitorHelper.RECT _dragStartRectPx;
    private double _dragThresholdPx;
    private bool _dragMovedPastThreshold;
    private Action? _pendingClickAction;

    public HudWindow(HudViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();

        _rootControl = new HudRootControl(_viewModel, animateIndeterminate: true, autoSubscribe: false);
        _rootControl.InteractiveDragSurfaceMouseDown += OnDragSurfaceMouseDown;
        OuterContainer.Children.Add(_rootControl);

        OuterContainer.MouseEnter += (_, _) => _viewModel.IsHovered = true;
        OuterContainer.MouseLeave += (_, _) => _viewModel.IsHovered = false;
        OuterContainer.MouseMove += OnDragContainerMouseMove;
        OuterContainer.MouseLeftButtonUp += OnDragContainerMouseUp;
        OuterContainer.LostMouseCapture += OnDragContainerLostCapture;

        var menu = new ContextMenu();
        menu.Opened += (_, _) => PopulateContextMenu(menu);
        OuterContainer.ContextMenu = menu;

        _viewModel.StateChanged += OnViewModelStateChanged;
        _viewModel.ResetPositionRequested += OnResetPositionRequested;
    }

    public void ForceCloseForShutdown()
    {
        _allowClose = true;
        Close();
    }

    public void SyncInitialDisplayState()
    {
        SyncWithViewModel();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        ApplyExtendedWindowStyles();
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            _viewModel.IsManuallyHidden = true;
            Hide();
            return;
        }

        if (_isPointerInteractionActive && OuterContainer.IsMouseCaptured)
        {
            OuterContainer.ReleaseMouseCapture();
        }
        _isPointerInteractionActive = false;

        _viewModel.StateChanged -= OnViewModelStateChanged;
        _viewModel.ResetPositionRequested -= OnResetPositionRequested;
        _rootControl.InteractiveDragSurfaceMouseDown -= OnDragSurfaceMouseDown;
        OuterContainer.MouseMove -= OnDragContainerMouseMove;
        OuterContainer.MouseLeftButtonUp -= OnDragContainerMouseUp;
        OuterContainer.LostMouseCapture -= OnDragContainerLostCapture;
        _rootControl.Detach();
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
        base.OnClosing(e);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WmMouseActivate:
                handled = true;
                return new IntPtr(MaNoActivate);

            case WmDisplayChange:
            case WmSettingChange:
                Dispatcher.BeginInvoke(RepositionForDisplayChange);
                break;
        }
        return IntPtr.Zero;
    }

    private void OnViewModelStateChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(SyncWithViewModel);
            return;
        }
        SyncWithViewModel();
    }

    private void OnResetPositionRequested(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnResetPositionRequested(sender, e));
            return;
        }

        var monitor = (_hwnd != IntPtr.Zero && IsVisible)
            ? MonitorHelper.GetMonitorForWindow(_hwnd)
            : MonitorHelper.GetPrimaryOrFirstMonitor();

        if (monitor is not null)
        {
            _viewModel.Settings.RemoveAnchor(monitor.DeviceId);
            _viewModel.Settings.SetLastFloatingDisplayId(monitor.DeviceId);
        }

        _hasPositionedOnce = false;
        SyncWithViewModel();
    }

    private void SyncWithViewModel()
    {
        if (_isPointerInteractionActive)
        {
            _hasPendingSync = true;
            return;
        }

        _syncVersion++;

        Topmost = _viewModel.PinOnTop;
        ShowInTaskbar = _viewModel.ShowInTaskbar;
        if (_hwnd != IntPtr.Zero)
        {
            ApplyExtendedWindowStyles();
        }

        if (!_viewModel.ShouldShowFloatingWindow)
        {
            if (IsVisible)
            {
                Hide();
            }
            return;
        }

        var wasVisible = IsVisible;
        MonitorHelper.RECT previousRectPx = default;
        var hasPreviousRect = wasVisible
            && _hasPositionedOnce
            && _hwnd != IntPtr.Zero
            && GetWindowRect(_hwnd, out previousRectPx);

        _rootControl.Rebuild();

        if (!wasVisible)
        {
            // Place initially near target monitor before showing so DPI/work-area restoration has zero flicker.
            var initialMonitor = SelectTargetMonitor(preferSavedDisplay: true);
            if (initialMonitor is not null)
            {
                var estimatedSize = MeasureCurrentWindowDipSize();
                var originDip = RestoredOrDefaultOrigin(estimatedSize, initialMonitor);
                Left = originDip.X;
                Top = originDip.Y;
            }
            Show();
        }

        UpdateLayout();
        var actualDipSize = CurrentWindowDipSize();

        if (!wasVisible || !_hasPositionedOnce || !hasPreviousRect)
        {
            var monitor = SelectTargetMonitor(preferSavedDisplay: true);
            if (monitor is not null)
            {
                var originDip = RestoredOrDefaultOrigin(actualDipSize, monitor);
                MoveWindowPhysical(originDip, monitor.Scale);
                _viewModel.Settings.SetLastFloatingDisplayId(monitor.DeviceId);
                _hasPositionedOnce = true;
            }
        }
        else
        {
            var monitor = MonitorForVisibleCard(previousRectPx) ?? MonitorHelper.GetPrimaryOrFirstMonitor();
            if (monitor is not null)
            {
                var previousFrameDip = new DipRect(
                    previousRectPx.Left / monitor.Scale,
                    previousRectPx.Top / monitor.Scale,
                    (previousRectPx.Right - previousRectPx.Left) / monitor.Scale,
                    (previousRectPx.Bottom - previousRectPx.Top) / monitor.Scale);

                var anchoredDip = PlacementMath.AnchoredFrame(
                    previousFrameDip,
                    actualDipSize,
                    monitor.WorkAreaDip,
                    contentInsets: DesignTokens.FloatingWindowContentInsets);

                MoveWindowPhysical(new DipPoint(anchoredDip.X, anchoredDip.Y), monitor.Scale);
            }
        }
    }

    private void RepositionForDisplayChange()
    {
        if (_isPointerInteractionActive)
        {
            _hasPendingDisplayReposition = true;
            return;
        }
        if (!IsVisible)
        {
            return;
        }

        UpdateLayout();
        var sizeDip = CurrentWindowDipSize();
        var monitor = SelectTargetMonitor(preferSavedDisplay: true);
        if (monitor is null)
        {
            return;
        }

        var originDip = RestoredOrDefaultOrigin(sizeDip, monitor);
        MoveWindowPhysical(originDip, monitor.Scale);
    }

    private DipSize CurrentWindowDipSize()
    {
        if (IsVisible && ActualWidth > 1 && ActualHeight > 1)
        {
            return new DipSize(ActualWidth, ActualHeight);
        }
        return MeasureCurrentWindowDipSize();
    }

    private DipSize MeasureCurrentWindowDipSize()
    {
        OuterContainer.InvalidateMeasure();
        OuterContainer.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
        // OuterContainer already carries Margin="32,26,32,40", so DesiredSize includes WindowContentInsets.
        var desired = OuterContainer.DesiredSize;
        var w = Math.Max(120, Math.Ceiling(desired.Width));
        var h = Math.Max(48, Math.Ceiling(desired.Height));
        return new DipSize(w, h);
    }

    private MonitorDescriptor? SelectTargetMonitor(bool preferSavedDisplay)
    {
        var monitors = MonitorHelper.GetConnectedMonitors();
        if (monitors.Count == 0)
        {
            return null;
        }

        if (!preferSavedDisplay && _hwnd != IntPtr.Zero)
        {
            return MonitorHelper.GetMonitorForWindow(_hwnd);
        }

        var ids = monitors.Select(m => m.DeviceId).ToList();
        var preferred = _viewModel.Settings.GetLastFloatingDisplayId();
        var fallback = monitors.FirstOrDefault(m => m.IsPrimary)?.DeviceId ?? ids[0];
        var chosenId = PlacementMath.SelectFloatingDisplayId(preferred, ids, fallback);

        return monitors.FirstOrDefault(m => string.Equals(m.DeviceId, chosenId, StringComparison.OrdinalIgnoreCase))
            ?? monitors[0];
    }

    private DipPoint RestoredOrDefaultOrigin(DipSize windowSizeDip, MonitorDescriptor monitor)
    {
        var saved = _viewModel.Settings.GetAnchor(monitor.DeviceId);
        if (saved is not null)
        {
            return PlacementMath.ResolveAnchor(
                saved,
                windowSizeDip,
                monitor.WorkAreaDip,
                contentInsets: DesignTokens.FloatingWindowContentInsets);
        }

        return PlacementMath.DefaultParkedOrigin(
            windowSizeDip,
            monitor.WorkAreaDip,
            contentInsets: DesignTokens.FloatingWindowContentInsets);
    }

    private MonitorDescriptor? MonitorForVisibleCard(MonitorHelper.RECT rectPx)
    {
        var currentMon = MonitorHelper.GetMonitorForWindow(_hwnd);
        var scale = currentMon?.Scale ?? 1.0;
        var insets = DesignTokens.FloatingWindowContentInsets;
        var cardLeft = rectPx.Left + (int)Math.Round(insets.Left * scale);
        var cardRight = rectPx.Right - (int)Math.Round(insets.Right * scale);
        var cardTop = rectPx.Top + (int)Math.Round(insets.Top * scale);
        var cardBottom = rectPx.Bottom - (int)Math.Round(insets.Bottom * scale);

        var centerX = (cardLeft + cardRight) / 2;
        var centerY = (cardTop + cardBottom) / 2;
        return MonitorHelper.GetMonitorAtPhysicalPoint(centerX, centerY);
    }

    private void MoveWindowPhysical(DipPoint originDip, double scale)
    {
        if (_hwnd == IntPtr.Zero)
        {
            Left = originDip.X;
            Top = originDip.Y;
            return;
        }

        var targetX = (int)Math.Round(originDip.X * scale);
        var targetY = (int)Math.Round(originDip.Y * scale);
        SetWindowPos(_hwnd, IntPtr.Zero, targetX, targetY, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    private void ApplyExtendedWindowStyles()
    {
        if (_hwnd == IntPtr.Zero) return;

        var exStyle = GetWindowLongPtr(_hwnd, GwlExStyle).ToInt64();
        var updated = exStyle | WsExNoActivate;
        if (_viewModel.ShowInTaskbar)
        {
            updated &= ~WsExToolWindow;
        }
        else
        {
            updated |= WsExToolWindow;
        }

        if (updated != exStyle)
        {
            SetWindowLongPtr(_hwnd, GwlExStyle, new IntPtr(updated));
            SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        }

        var zOrderTarget = _viewModel.PinOnTop ? HwndTopMost : HwndNoTopMost;
        SetWindowPos(_hwnd, zOrderTarget, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    // MARK: - 1:1 Interactive Mouse-Capture Dragging & Release-Only Magnetic Snap

    private void OnDragSurfaceMouseDown(object? sender, DragSurfaceInteractionEventArgs e)
    {
        var mouseArgs = e.MouseEvent;
        if (mouseArgs.ClickCount >= 2 && e.OnDoubleClick is not null)
        {
            mouseArgs.Handled = true;
            if (_isPointerInteractionActive)
            {
                FinishDragInteraction(runClickIfNotMoved: false);
            }
            e.OnDoubleClick();
            return;
        }

        if (_isPointerInteractionActive)
        {
            FinishDragInteraction(runClickIfNotMoved: false);
        }

        if (_hwnd == IntPtr.Zero || !GetCursorPos(out _dragStartCursorPx) || !GetWindowRect(_hwnd, out _dragStartRectPx))
        {
            return;
        }

        // Capture on the persistent OuterContainer so child visual updates can never drop capture mid-drag.
        if (!OuterContainer.CaptureMouse())
        {
            return;
        }

        mouseArgs.Handled = true;
        _isPointerInteractionActive = true;
        _dragThresholdPx = e.DragThresholdPx;
        _dragMovedPastThreshold = false;
        _pendingClickAction = e.OnClickWithoutDrag;
    }

    private void OnDragContainerMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isPointerInteractionActive || _hwnd == IntPtr.Zero || !GetCursorPos(out var currentPx))
        {
            return;
        }

        var dx = currentPx.X - _dragStartCursorPx.X;
        var dy = currentPx.Y - _dragStartCursorPx.Y;

        if (!_dragMovedPastThreshold)
        {
            var scale = MonitorHelper.GetMonitorForWindow(_hwnd)?.Scale ?? 1.0;
            var threshold = _dragThresholdPx * scale;
            if (Math.Sqrt((dx * (double)dx) + (dy * (double)dy)) <= threshold)
            {
                return;
            }
            _dragMovedPastThreshold = true;
        }

        SetWindowPos(
            _hwnd,
            IntPtr.Zero,
            _dragStartRectPx.Left + dx,
            _dragStartRectPx.Top + dy,
            0,
            0,
            SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    private void OnDragContainerMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPointerInteractionActive)
        {
            return;
        }
        e.Handled = true;
        FinishDragInteraction(runClickIfNotMoved: true);
    }

    private void OnDragContainerLostCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isPointerInteractionActive)
        {
            return;
        }
        FinishDragInteraction(runClickIfNotMoved: false);
    }

    private void FinishDragInteraction(bool runClickIfNotMoved)
    {
        if (!_isPointerInteractionActive)
        {
            return;
        }

        var moved = _dragMovedPastThreshold;
        var clickAction = _pendingClickAction;
        var hadPendingSync = _hasPendingSync;
        var hadPendingDisplay = _hasPendingDisplayReposition;

        _isPointerInteractionActive = false;
        _dragMovedPastThreshold = false;
        _pendingClickAction = null;
        _hasPendingSync = false;
        _hasPendingDisplayReposition = false;

        if (OuterContainer.IsMouseCaptured)
        {
            OuterContainer.ReleaseMouseCapture();
        }

        if (!moved)
        {
            var versionBefore = _syncVersion;
            if (runClickIfNotMoved)
            {
                clickAction?.Invoke();
            }

            if (hadPendingSync && _syncVersion == versionBefore)
            {
                SyncWithViewModel();
            }

            if (hadPendingDisplay)
            {
                RepositionForDisplayChange();
            }
            return;
        }

        if (_hwnd != IntPtr.Zero && GetWindowRect(_hwnd, out var rectPx))
        {
            var monitor = MonitorForVisibleCard(rectPx);
            if (monitor is not null)
            {
                var originDip = new DipPoint(rectPx.Left / monitor.Scale, rectPx.Top / monitor.Scale);
                var sizeDip = new DipSize(
                    (rectPx.Right - rectPx.Left) / monitor.Scale,
                    (rectPx.Bottom - rectPx.Top) / monitor.Scale);

                var snappedDip = PlacementMath.SnappedOrigin(
                    originDip,
                    sizeDip,
                    monitor.WorkAreaDip,
                    contentInsets: DesignTokens.FloatingWindowContentInsets);

                var anchor = PlacementMath.NormalizeAnchor(
                    snappedDip,
                    sizeDip,
                    monitor.WorkAreaDip,
                    contentInsets: DesignTokens.FloatingWindowContentInsets);

                _viewModel.Settings.SaveAnchor(monitor.DeviceId, anchor);
                _viewModel.Settings.SetLastFloatingDisplayId(monitor.DeviceId);
                MoveWindowPhysical(snappedDip, monitor.Scale);
            }
        }

        if (hadPendingSync)
        {
            SyncWithViewModel();
        }

        if (hadPendingDisplay)
        {
            RepositionForDisplayChange();
        }
    }

    private void PopulateContextMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        var lang = _viewModel.ResolvedLanguage;

        if (_viewModel.CompactRepresentative is TaskSnapshot rep)
        {
            var openItem = new MenuItem { Header = L10n.MenuOpenTask(rep.Title, lang) };
            openItem.Click += (_, _) => _viewModel.OpenTask(rep);
            menu.Items.Add(openItem);
            menu.Items.Add(new Separator());
        }

        var toggleItem = new MenuItem
        {
            Header = _viewModel.PresentationMode == HudPresentationMode.Expanded
                ? L10n.MenuCollapseToCompact(lang)
                : L10n.MenuExpandFloatingHud(lang)
        };
        toggleItem.Click += (_, _) => _viewModel.TogglePresentationMode();
        menu.Items.Add(toggleItem);

        menu.Items.Add(new Separator());

        var pinItem = new MenuItem
        {
            Header = L10n.MenuPinOnTop(lang),
            IsCheckable = true,
            IsChecked = _viewModel.PinOnTop
        };
        pinItem.Click += (_, _) => _viewModel.PinOnTop = !_viewModel.PinOnTop;
        menu.Items.Add(pinItem);

        var taskbarItem = new MenuItem
        {
            Header = L10n.MenuShowInTaskbar(lang),
            IsCheckable = true,
            IsChecked = _viewModel.ShowInTaskbar
        };
        taskbarItem.Click += (_, _) => _viewModel.ShowInTaskbar = !_viewModel.ShowInTaskbar;
        menu.Items.Add(taskbarItem);

        var idleMenu = new MenuItem { Header = L10n.MenuIdleBehavior(lang) };
        var autoHideItem = new MenuItem
        {
            Header = L10n.MenuAutoHideWhenIdle(lang),
            IsCheckable = true,
            IsChecked = _viewModel.IdleBehavior == IdleBehavior.AutoHide
        };
        autoHideItem.Click += (_, _) => _viewModel.IdleBehavior = IdleBehavior.AutoHide;

        var restingItem = new MenuItem
        {
            Header = L10n.MenuQuietRestingPill(lang),
            IsCheckable = true,
            IsChecked = _viewModel.IdleBehavior == IdleBehavior.RestingPill
        };
        restingItem.Click += (_, _) => _viewModel.IdleBehavior = IdleBehavior.RestingPill;

        idleMenu.Items.Add(autoHideItem);
        idleMenu.Items.Add(restingItem);
        menu.Items.Add(idleMenu);

        var demoItem = new MenuItem
        {
            Header = L10n.MenuPreviewDemo(lang),
            IsCheckable = true,
            IsChecked = _viewModel.IsDemoPreview,
            IsEnabled = !_viewModel.IsDemoLaunchMode
        };
        demoItem.Click += (_, _) => _viewModel.IsDemoPreview = !_viewModel.IsDemoPreview;
        menu.Items.Add(demoItem);

        var resetItem = new MenuItem { Header = L10n.MenuResetPosition(lang) };
        resetItem.Click += (_, _) => _viewModel.RequestResetPosition();
        menu.Items.Add(resetItem);

        menu.Items.Add(new Separator());

        var settingsItem = new MenuItem { Header = L10n.MenuSettings(lang) };
        settingsItem.Click += (_, _) => _viewModel.RequestOpenSettings();
        menu.Items.Add(settingsItem);

        menu.Items.Add(new Separator());

        var quitItem = new MenuItem { Header = L10n.MenuQuit(lang) };
        quitItem.Click += (_, _) => _viewModel.RequestQuit();
        menu.Items.Add(quitItem);
    }

    // MARK: - Win32 Interop

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out MonitorHelper.POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out MonitorHelper.RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int X,
        int Y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));
}
