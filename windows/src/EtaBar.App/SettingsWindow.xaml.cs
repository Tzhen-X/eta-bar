using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using EtaBar.App.Controls;
using EtaBar.Core;

namespace EtaBar.App;

/// <summary>
/// Singleton Obsidian Ceramic 3-tab Settings window with Win32 dark titlebar,
/// live language title updates, and hide-on-close lifecycle.
/// </summary>
public partial class SettingsWindow : Window
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;

    private readonly HudViewModel _viewModel;
    private readonly StartupManager _startupManager;
    private readonly string? _cliPathOverride;
    private readonly SettingsViewControl _settingsView;
    private bool _allowClose;

    public SettingsWindow(HudViewModel viewModel, string? cliPathOverride = null)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _cliPathOverride = cliPathOverride;
        _startupManager = new StartupManager();

        InitializeComponent();

        var diagnostics = IntegrationDiagnostics.Capture(cliPathOverride: _cliPathOverride);

        _settingsView = new SettingsViewControl(
            _viewModel,
            _startupManager,
            diagnostics,
            diagnostics.ResolvedCommand,
            SettingsTab.General,
            onRefreshDiagnostics: RefreshState);
        ContentHost.Children.Add(_settingsView);

        UpdateWindowTitle(_viewModel.ResolvedLanguage);
        _viewModel.LanguageChanged += OnLanguageChanged;
    }

    public void ShowAndActivate()
    {
        RefreshState();
        if (!IsVisible)
        {
            Show();
        }
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
    }

    public void ForceCloseForShutdown()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyDarkTitleBar();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        _viewModel.LanguageChanged -= OnLanguageChanged;
        _settingsView.Dispose();
        base.OnClosing(e);
    }

    private void OnLanguageChanged(object? sender, ResolvedLanguage language)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => UpdateWindowTitle(language));
            return;
        }
        UpdateWindowTitle(language);
    }

    private void UpdateWindowTitle(ResolvedLanguage language)
    {
        Title = L10n.SettingsWindowTitle(language);
    }

    private void RefreshState()
    {
        _startupManager.Refresh();
        var diagnostics = IntegrationDiagnostics.Capture(cliPathOverride: _cliPathOverride);
        _settingsView.UpdateDiagnostics(diagnostics, diagnostics.ResolvedCommand);
    }

    private void ApplyDarkTitleBar()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !OperatingSystem.IsWindows())
        {
            return;
        }

        var useDarkMode = 1;
        var hr = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDarkMode, sizeof(int));
        if (hr != 0)
        {
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeLegacy, ref useDarkMode, sizeof(int));
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int dwAttribute,
        ref int pvAttribute,
        int cbAttribute);
}
