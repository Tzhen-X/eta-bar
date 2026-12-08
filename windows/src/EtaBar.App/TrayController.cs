using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using EtaBar.Core;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace EtaBar.App;

/// <summary>
/// Windows System Tray (<see cref="WinForms.NotifyIcon"/>) companion with a programmatically drawn
/// Obsidian Ceramic tray icon (showing an attention dot when <c>AttentionCount &gt; 0</c>),
/// left-click toggle, and full context menu.
/// </summary>
public sealed class TrayController : IDisposable
{
    private readonly HudViewModel _viewModel;
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ContextMenuStrip _contextMenu;
    private Drawing.Icon? _currentIcon;
    private int _lastIconAttentionCount = -1;
    private int _lastIconActiveCount = -1;
    private bool _disposed;

    public TrayController(HudViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

        _contextMenu = new WinForms.ContextMenuStrip();
        _contextMenu.Opening += (_, _) => RebuildContextMenu();

        _notifyIcon = new WinForms.NotifyIcon
        {
            Text = "eta-bar",
            ContextMenuStrip = _contextMenu,
            Visible = true
        };
        _notifyIcon.MouseClick += OnNotifyIconMouseClick;

        _viewModel.StateChanged += OnViewModelStateChanged;
        UpdateTrayAppearance();
    }

    private void OnViewModelStateChanged(object? sender, EventArgs e)
    {
        UpdateTrayAppearance();
    }

    private void OnNotifyIconMouseClick(object? sender, WinForms.MouseEventArgs e)
    {
        if (e.Button == WinForms.MouseButtons.Left)
        {
            _viewModel.ShowFromTrayOrToggle();
        }
    }

    private void UpdateTrayAppearance()
    {
        if (_disposed) return;

        var activeCount = _viewModel.VisibleTasks.Count;
        var attentionCount = _viewModel.AttentionCount;
        var lang = _viewModel.ResolvedLanguage;

        var summary = L10n.TraySummary(activeCount, attentionCount, lang);
        _notifyIcon.Text = summary.Length > 63 ? summary[..63] : summary;

        if (_lastIconAttentionCount == attentionCount && _lastIconActiveCount == activeCount && _currentIcon is not null)
        {
            return;
        }

        _lastIconAttentionCount = attentionCount;
        _lastIconActiveCount = activeCount;

        var nextIcon = CreateObsidianTrayIcon(hasActive: activeCount > 0, hasAttention: attentionCount > 0);
        _notifyIcon.Icon = nextIcon;
        _currentIcon?.Dispose();
        _currentIcon = nextIcon;
    }

    private void RebuildContextMenu()
    {
        _contextMenu.Items.Clear();

        var activeCount = _viewModel.VisibleTasks.Count;
        var attentionCount = _viewModel.AttentionCount;
        var lang = _viewModel.ResolvedLanguage;
        var summaryText = L10n.TraySummary(activeCount, attentionCount, lang);

        var headerItem = new WinForms.ToolStripMenuItem(summaryText) { Enabled = false };
        _contextMenu.Items.Add(headerItem);
        _contextMenu.Items.Add(new WinForms.ToolStripSeparator());

        var showHideItem = new WinForms.ToolStripMenuItem(
            _viewModel.IsManuallyHidden ? L10n.MenuShowHud(lang) : L10n.MenuHideHud(lang));
        showHideItem.Click += (_, _) => _viewModel.ToggleManualVisibility();
        _contextMenu.Items.Add(showHideItem);

        var expandCollapseItem = new WinForms.ToolStripMenuItem(
            _viewModel.PresentationMode == HudPresentationMode.Expanded
                ? L10n.MenuCollapseToCompact(lang)
                : L10n.MenuExpandFloatingHud(lang));
        expandCollapseItem.Click += (_, _) =>
        {
            _viewModel.IsManuallyHidden = false;
            _viewModel.TogglePresentationMode();
        };
        _contextMenu.Items.Add(expandCollapseItem);

        _contextMenu.Items.Add(new WinForms.ToolStripSeparator());

        var idleMenu = new WinForms.ToolStripMenuItem(L10n.MenuIdleBehavior(lang));
        var autoHideItem = new WinForms.ToolStripMenuItem(L10n.MenuAutoHideWhenIdle(lang))
        {
            Checked = _viewModel.IdleBehavior == IdleBehavior.AutoHide
        };
        autoHideItem.Click += (_, _) => _viewModel.IdleBehavior = IdleBehavior.AutoHide;

        var restingItem = new WinForms.ToolStripMenuItem(L10n.MenuQuietRestingPill(lang))
        {
            Checked = _viewModel.IdleBehavior == IdleBehavior.RestingPill
        };
        restingItem.Click += (_, _) => _viewModel.IdleBehavior = IdleBehavior.RestingPill;

        idleMenu.DropDownItems.Add(autoHideItem);
        idleMenu.DropDownItems.Add(restingItem);
        _contextMenu.Items.Add(idleMenu);

        var pinItem = new WinForms.ToolStripMenuItem(L10n.MenuPinOnTop(lang)) { Checked = _viewModel.PinOnTop };
        pinItem.Click += (_, _) => _viewModel.PinOnTop = !_viewModel.PinOnTop;
        _contextMenu.Items.Add(pinItem);

        var taskbarItem = new WinForms.ToolStripMenuItem(L10n.MenuShowInTaskbar(lang)) { Checked = _viewModel.ShowInTaskbar };
        taskbarItem.Click += (_, _) => _viewModel.ShowInTaskbar = !_viewModel.ShowInTaskbar;
        _contextMenu.Items.Add(taskbarItem);

        var demoItem = new WinForms.ToolStripMenuItem(L10n.MenuPreviewDemo(lang))
        {
            Checked = _viewModel.IsDemoPreview,
            Enabled = !_viewModel.IsDemoLaunchMode
        };
        demoItem.Click += (_, _) => _viewModel.IsDemoPreview = !_viewModel.IsDemoPreview;
        _contextMenu.Items.Add(demoItem);

        var resetPosItem = new WinForms.ToolStripMenuItem(L10n.MenuResetPosition(lang));
        resetPosItem.Click += (_, _) => _viewModel.RequestResetPosition();
        _contextMenu.Items.Add(resetPosItem);

        _contextMenu.Items.Add(new WinForms.ToolStripSeparator());

        var settingsItem = new WinForms.ToolStripMenuItem(L10n.MenuSettings(lang));
        settingsItem.Click += (_, _) => _viewModel.RequestOpenSettings();
        _contextMenu.Items.Add(settingsItem);

        _contextMenu.Items.Add(new WinForms.ToolStripSeparator());

        var quitItem = new WinForms.ToolStripMenuItem(L10n.MenuQuit(lang));
        quitItem.Click += (_, _) => _viewModel.RequestQuit();
        _contextMenu.Items.Add(quitItem);
    }

    private static Drawing.Icon CreateObsidianTrayIcon(bool hasActive, bool hasAttention)
    {
        const int size = 32;
        using var bmp = new Drawing.Bitmap(size, size, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Drawing.Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Drawing.Color.Transparent);

        // Obsidian ceramic rounded badge
        var badgeRect = new Drawing.RectangleF(2f, 4f, 26f, 24f);
        using (var path = CreateRoundedRect(badgeRect, 7f))
        using (var fill = new Drawing.SolidBrush(Drawing.Color.FromArgb(245, 7, 8, 10)))
        using (var rim = new Drawing.Pen(Drawing.Color.FromArgb(64, 255, 255, 255), 1.25f))
        {
            g.FillPath(fill, path);
            g.DrawPath(rim, path);
        }

        // Two crisp progress bars inside badge
        using (var trackBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(48, 255, 255, 255)))
        using (var topTrack = CreateRoundedRect(new Drawing.RectangleF(6.5f, 11f, 17f, 3.5f), 1.75f))
        using (var bottomTrack = CreateRoundedRect(new Drawing.RectangleF(6.5f, 18f, 17f, 3.5f), 1.75f))
        {
            g.FillPath(trackBrush, topTrack);
            g.FillPath(trackBrush, bottomTrack);
        }

        var topFillColor = hasAttention
            ? Drawing.Color.FromArgb(245, 165, 36)
            : (hasActive ? Drawing.Color.FromArgb(47, 124, 246) : Drawing.Color.FromArgb(148, 163, 184));
        using (var fillBrush = new Drawing.SolidBrush(topFillColor))
        using (var topBar = CreateRoundedRect(new Drawing.RectangleF(6.5f, 11f, hasActive || hasAttention ? 12.5f : 7f, 3.5f), 1.75f))
        {
            g.FillPath(fillBrush, topBar);
        }

        using (var subBrush = new Drawing.SolidBrush(hasActive ? Drawing.Color.FromArgb(83, 149, 255) : Drawing.Color.FromArgb(100, 116, 139)))
        using (var bottomBar = CreateRoundedRect(new Drawing.RectangleF(6.5f, 18f, hasActive ? 9f : 5f, 3.5f), 1.75f))
        {
            g.FillPath(subBrush, bottomBar);
        }

        // Top-right crisp #FF453A attention dot with #07080A cutout ring
        if (hasAttention)
        {
            var dotRect = new Drawing.RectangleF(21.5f, 1.5f, 9f, 9f);
            using var cutout = new Drawing.Pen(Drawing.Color.FromArgb(7, 8, 10), 2f);
            using var redBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 69, 58));
            g.FillEllipse(redBrush, dotRect);
            g.DrawEllipse(cutout, dotRect);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            using var temp = Drawing.Icon.FromHandle(hIcon);
            return (Drawing.Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath CreateRoundedRect(Drawing.RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2f;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _viewModel.StateChanged -= OnViewModelStateChanged;
        _notifyIcon.MouseClick -= OnNotifyIconMouseClick;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _contextMenu.Dispose();
        _currentIcon?.Dispose();
        _currentIcon = null;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
