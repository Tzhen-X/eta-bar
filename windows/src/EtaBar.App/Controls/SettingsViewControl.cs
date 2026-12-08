using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using EtaBar.Core;
using WpfBinding = System.Windows.Data.Binding;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfCursors = System.Windows.Input.Cursors;
using WpfOrientation = System.Windows.Controls.Orientation;

namespace EtaBar.App.Controls;

public enum SettingsTab
{
    General,
    Appearance,
    Integrations
}

/// <summary>
/// 1:1 Obsidian Ceramic 3-tab Settings surface mirroring <c>SettingsView.swift</c>,
/// with live English / Simplified Chinese / Follow System switching and read-only MCP diagnostics.
/// </summary>
public sealed class SettingsViewControl : Grid, IDisposable
{
    private static readonly int[] StallMinuteOptions = { 1, 2, 3, 5, 10, 15, 30 };
    private static readonly double[] NoticeSecondOptions = { 3.0, 5.0, 8.0, 10.0 };

    private readonly HudViewModel _viewModel;
    private readonly StartupManager _startupManager;
    private readonly Action? _onRefreshDiagnostics;
    private readonly bool _autoSubscribe;
    private readonly DispatcherTimer _copyResetTimer;

    private readonly record struct SettingsRenderKey(
        ResolvedLanguage ResolvedLanguage,
        AppLanguage AppLanguage,
        bool ShowInTaskbar,
        int StallThresholdMinutes,
        double StandaloneNoticeSeconds,
        OpenTargetPreference OpenTargetPreference,
        HudPresentationMode PresentationMode,
        IdleBehavior IdleBehavior,
        bool PinOnTop,
        bool IsDemoPreview,
        bool IsDemoLaunchMode);

    private IntegrationDiagnostics _diagnostics;
    private CliCommand? _resolvedCommand;
    private SettingsTab _selectedTab;
    private McpClientTarget _selectedClient = McpClientTarget.ClaudeCode;
    private McpClientTarget? _copiedClient;
    private SettingsRenderKey _lastRenderKey;
    private System.Windows.Controls.TextBlock? _feedSummaryTextBlock;
    private ScrollViewer? _scrollViewer;
    private bool _disposed;

    public int RebuildCount { get; private set; }
    public string? CurrentFeedSummaryText => _feedSummaryTextBlock?.Text;

    public SettingsViewControl(
        HudViewModel viewModel,
        StartupManager startupManager,
        IntegrationDiagnostics diagnostics,
        CliCommand? resolvedCommand = null,
        SettingsTab initialTab = SettingsTab.General,
        Action? onRefreshDiagnostics = null,
        bool autoSubscribe = true)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _startupManager = startupManager ?? throw new ArgumentNullException(nameof(startupManager));
        _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        _resolvedCommand = resolvedCommand;
        _selectedTab = initialTab;
        _onRefreshDiagnostics = onRefreshDiagnostics;
        _autoSubscribe = autoSubscribe;

        Background = DesignTokens.SettingsBackgroundBrush;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        _copyResetTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromSeconds(1.5)
        };
        _copyResetTimer.Tick += OnCopyResetTick;

        if (_autoSubscribe)
        {
            _viewModel.StateChanged += OnViewModelStateChanged;
        }

        Rebuild();
    }

    public SettingsTab SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (_selectedTab == value) return;
            _selectedTab = value;
            _scrollViewer = null;
            Rebuild();
        }
    }

    public void UpdateDiagnostics(IntegrationDiagnostics diagnostics, CliCommand? resolvedCommand)
    {
        _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        _resolvedCommand = resolvedCommand;
        Rebuild();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _copyResetTimer.Stop();
        _copyResetTimer.Tick -= OnCopyResetTick;
        if (_autoSubscribe)
        {
            _viewModel.StateChanged -= OnViewModelStateChanged;
        }
    }

    private void OnViewModelStateChanged(object? sender, EventArgs e)
    {
        if (_disposed) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(HandleViewModelStateChanged);
            return;
        }
        HandleViewModelStateChanged();
    }

    private void HandleViewModelStateChanged()
    {
        if (_disposed) return;
        var currentKey = CaptureRenderKey();
        if (currentKey != _lastRenderKey)
        {
            Rebuild();
            return;
        }
        UpdateLiveFeedSummaryInPlace();
    }

    private SettingsRenderKey CaptureRenderKey() => new(
        _viewModel.ResolvedLanguage,
        _viewModel.AppLanguage,
        _viewModel.ShowInTaskbar,
        _viewModel.StallThresholdMinutes,
        _viewModel.StandaloneNoticeSeconds,
        _viewModel.OpenTargetPreference,
        _viewModel.PreferredPresentationMode,
        _viewModel.IdleBehavior,
        _viewModel.PinOnTop,
        _viewModel.IsDemoPreview,
        _viewModel.IsDemoLaunchMode);

    private void UpdateLiveFeedSummaryInPlace()
    {
        if (_feedSummaryTextBlock is not null)
        {
            _feedSummaryTextBlock.Text = L10n.ActiveFeedSummary(
                _viewModel.LiveVisibleTasksCount,
                _viewModel.LiveAttentionCount,
                _viewModel.ResolvedLanguage);
        }
    }

    private void OnCopyResetTick(object? sender, EventArgs e)
    {
        _copyResetTimer.Stop();
        if (_copiedClient is not null)
        {
            _copiedClient = null;
            if (_selectedTab == SettingsTab.Integrations)
            {
                Rebuild();
            }
        }
    }

    public void Rebuild()
    {
        var savedOffset = _scrollViewer?.VerticalOffset ?? 0;
        _feedSummaryTextBlock = null;
        _lastRenderKey = CaptureRenderKey();
        RebuildCount++;

        Children.Clear();
        RowDefinitions.Clear();

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var lang = _viewModel.ResolvedLanguage;

        var header = BuildHeaderBar(lang);
        SetRow(header, 0);
        Children.Add(header);

        var divider = new System.Windows.Shapes.Rectangle
        {
            Height = 1,
            Fill = DesignTokens.DividerHairlineBrush,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch
        };
        SetRow(divider, 1);
        Children.Add(divider);

        var bodyContent = _selectedTab switch
        {
            SettingsTab.General => BuildGeneralTab(lang),
            SettingsTab.Appearance => BuildAppearanceTab(lang),
            SettingsTab.Integrations => BuildIntegrationsTab(lang),
            _ => BuildGeneralTab(lang)
        };

        var bodyHost = new Border
        {
            Padding = new Thickness(20, 16, 20, 18),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            Child = bodyContent
        };

        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = bodyHost
        };
        _scrollViewer = scroller;
        if (savedOffset > 0)
        {
            scroller.ScrollToVerticalOffset(savedOffset);
        }
        SetRow(scroller, 2);
        Children.Add(scroller);
    }

    // MARK: - Header & 3-Tab Switcher

    private Border BuildHeaderBar(ResolvedLanguage lang)
    {
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var emblem = BuildEmblem();
        emblem.VerticalAlignment = VerticalAlignment.Center;
        emblem.Margin = new Thickness(0, 0, 12, 0);
        SetColumn(emblem, 0);
        headerGrid.Children.Add(emblem);

        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

        var titleRow = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleRow.Children.Add(CeramicPrimitives.CreateTextBlock(
            "eta-bar",
            fontSize: 14,
            fontWeight: FontWeights.SemiBold,
            foreground: DesignTokens.InkPrimaryBrush));

        var versionPill = new Border
        {
            CornerRadius = new CornerRadius(9),
            Background = DesignTokens.WithOpacity(WpfColor.FromRgb(0xFF, 0xFF, 0xFF), 0.08),
            Padding = new Thickness(6, 1.5, 6, 1.5),
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = CeramicPrimitives.CreateTextBlock(
                "v0.2.0",
                fontSize: 10.5,
                fontWeight: FontWeights.Medium,
                foreground: DesignTokens.InkSecondaryBrush,
                tabularDigits: true)
        };
        titleRow.Children.Add(versionPill);
        titleStack.Children.Add(titleRow);

        var subtitle = CeramicPrimitives.CreateTextBlock(
            L10n.SettingsHeaderSubtitle(lang),
            fontSize: 11,
            fontWeight: FontWeights.Normal,
            foreground: DesignTokens.InkSecondaryBrush,
            singleLineEllipsis: true);
        subtitle.Margin = new Thickness(0, 1, 8, 0);
        titleStack.Children.Add(subtitle);

        SetColumn(titleStack, 1);
        headerGrid.Children.Add(titleStack);

        var tabItems = new (SettingsTab Tab, string Label)[]
        {
            (SettingsTab.General, L10n.SettingsTabGeneral(lang)),
            (SettingsTab.Appearance, L10n.SettingsTabAppearance(lang)),
            (SettingsTab.Integrations, L10n.SettingsTabIntegrations(lang))
        };

        var tabBar = BuildSegmentedSwitcher(
            tabItems,
            _selectedTab,
            tab => SelectedTab = tab,
            fontSize: 11.5,
            itemPadding: new Thickness(10, 5, 10, 5),
            outerPadding: new Thickness(3),
            outerCornerRadius: 8,
            itemCornerRadius: 6);
        tabBar.VerticalAlignment = VerticalAlignment.Center;
        SetColumn(tabBar, 2);
        headerGrid.Children.Add(tabBar);

        return new Border
        {
            Background = DesignTokens.SurfaceHudOpaqueBrush,
            Padding = new Thickness(18, 12, 18, 12),
            Child = headerGrid
        };
    }

    private static Border BuildEmblem()
    {
        var frame = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(8),
            Background = DesignTokens.SettingsEmblemBgBrush,
            BorderBrush = DesignTokens.WithOpacity(WpfColor.FromRgb(0xFF, 0xFF, 0xFF), 0.16),
            BorderThickness = new Thickness(1),
            SnapsToDevicePixels = true
        };

        var bars = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };

        var topRow = new StackPanel { Orientation = WpfOrientation.Horizontal };
        topRow.Children.Add(new Ellipse
        {
            Width = 4,
            Height = 4,
            Fill = DesignTokens.AccentProgressBrush,
            VerticalAlignment = VerticalAlignment.Center
        });
        topRow.Children.Add(new Border
        {
            Width = 12,
            Height = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = DesignTokens.AccentProgressBrush,
            Margin = new Thickness(3, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });

        var bottomRow = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            Width = 19,
            Margin = new Thickness(0, 4, 0, 0)
        };
        bottomRow.Children.Add(new Ellipse
        {
            Width = 4,
            Height = 4,
            Fill = DesignTokens.AccentDoneBrush,
            VerticalAlignment = VerticalAlignment.Center
        });
        bottomRow.Children.Add(new Border
        {
            Width = 8,
            Height = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = DesignTokens.WithOpacity(DesignTokens.AccentDoneColor, 0.85),
            Margin = new Thickness(3, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });

        bars.Children.Add(topRow);
        bars.Children.Add(bottomRow);
        frame.Child = bars;
        return frame;
    }

    // MARK: - Tab 1: General

    private UIElement BuildGeneralTab(ResolvedLanguage lang)
    {
        var root = new StackPanel { Orientation = WpfOrientation.Vertical };

        // Group 1: Startup & Management
        var startupError = _startupManager.GetErrorDescription(lang);
        var startupSubtitle = startupError ?? _startupManager.GetStatusDescription(lang);
        var startupSubtitleBrush = startupError is not null
            ? DesignTokens.AccentFailedBrush
            : DesignTokens.InkSecondaryBrush;

        var startupSwitch = CreateCeramicSwitch(
            isOn: _startupManager.Status == StartupStatusKind.Enabled,
            isEnabled: _startupManager.IsSupported,
            onToggle: next =>
            {
                _startupManager.SetEnabled(next);
                Rebuild();
            });

        var taskbarSwitch = CreateCeramicSwitch(
            isOn: _viewModel.ShowInTaskbar,
            isEnabled: true,
            onToggle: next => _viewModel.ShowInTaskbar = next);

        var languageOptions = new (AppLanguage Lang, string Label)[]
        {
            (AppLanguage.System, L10n.LanguageSegmentLabel(AppLanguage.System, lang)),
            (AppLanguage.English, L10n.LanguageSegmentLabel(AppLanguage.English, lang)),
            (AppLanguage.SimplifiedChinese, L10n.LanguageSegmentLabel(AppLanguage.SimplifiedChinese, lang))
        };

        var languageSwitcher = BuildSegmentedSwitcher(
            languageOptions,
            _viewModel.AppLanguage,
            selected => _viewModel.AppLanguage = selected,
            fontSize: 11,
            itemPadding: new Thickness(9, 4, 9, 4),
            outerPadding: new Thickness(2),
            outerCornerRadius: 7,
            itemCornerRadius: 5);

        root.Children.Add(BuildSettingsGroup(
            L10n.SettingsGroupStartupManagement(lang),
            new UIElement[]
            {
                BuildRow(
                    L10n.LaunchAtSignInTitle(lang),
                    startupSubtitle,
                    startupSwitch,
                    subtitleBrush: startupSubtitleBrush),
                BuildGroupDivider(),
                BuildRow(
                    L10n.ShowInTaskbarTitle(lang),
                    L10n.ShowInTaskbarSubtitle(lang),
                    taskbarSwitch),
                BuildGroupDivider(),
                BuildRow(
                    L10n.LanguageTitle(lang),
                    L10n.LanguageSubtitle(lang),
                    languageSwitcher)
            }));

        // Group 2: Timing & Navigation
        var stallCombo = CreateCeramicComboBox(
            StallMinuteOptions.Select(m => (m, L10n.MinutesUnit(m, lang))).ToList(),
            _viewModel.StallThresholdMinutes,
            width: 112,
            onSelected: mins => _viewModel.StallThresholdMinutes = mins);

        var noticeCombo = CreateCeramicComboBox(
            NoticeSecondOptions.Select(s => (s, L10n.SecondsUnit((int)s, lang))).ToList(),
            NearestNoticeOption(_viewModel.StandaloneNoticeSeconds),
            width: 112,
            onSelected: secs => _viewModel.StandaloneNoticeSeconds = secs);

        var openTargetOptions = new[]
        {
            OpenTargetPreference.Auto,
            OpenTargetPreference.DesktopApp,
            OpenTargetPreference.LocalWeb
        }.Select(p => (p, L10n.OpenTargetDisplayName(p, lang))).ToList();

        var openTargetCombo = CreateCeramicComboBox(
            openTargetOptions,
            _viewModel.OpenTargetPreference,
            width: 214,
            onSelected: pref => _viewModel.OpenTargetPreference = pref);

        var timingGroup = BuildSettingsGroup(
            L10n.SettingsGroupTimingNavigation(lang),
            new UIElement[]
            {
                BuildRow(L10n.StallThresholdTitle(lang), L10n.StallThresholdSubtitle(lang), stallCombo),
                BuildGroupDivider(),
                BuildRow(L10n.StandaloneNoticeTitle(lang), L10n.StandaloneNoticeSubtitle(lang), noticeCombo),
                BuildGroupDivider(),
                BuildRow(L10n.ClickTaskOpensTitle(lang), L10n.ClickTaskOpensSubtitle(lang), openTargetCombo)
            });
        timingGroup.Margin = new Thickness(0, 14, 0, 0);
        root.Children.Add(timingGroup);

        return root;
    }

    // MARK: - Tab 2: Appearance

    private UIElement BuildAppearanceTab(ResolvedLanguage lang)
    {
        var root = new StackPanel { Orientation = WpfOrientation.Vertical };

        var styleCombo = CreateCeramicComboBox(
            new[]
            {
                (HudPresentationMode.Expanded, L10n.PresentationModeDisplayName(HudPresentationMode.Expanded, lang)),
                (HudPresentationMode.Compact, L10n.PresentationModeDisplayName(HudPresentationMode.Compact, lang))
            },
            _viewModel.PreferredPresentationMode,
            width: 178,
            onSelected: mode => _viewModel.PresentationMode = mode);

        var idleCombo = CreateCeramicComboBox(
            new[]
            {
                (IdleBehavior.AutoHide, L10n.IdleBehaviorDisplayName(IdleBehavior.AutoHide, lang)),
                (IdleBehavior.RestingPill, L10n.IdleBehaviorDisplayName(IdleBehavior.RestingPill, lang))
            },
            _viewModel.IdleBehavior,
            width: 178,
            onSelected: behavior => _viewModel.IdleBehavior = behavior);

        root.Children.Add(BuildSettingsGroup(
            L10n.SettingsGroupHudLayout(lang),
            new UIElement[]
            {
                BuildRow(L10n.FloatingStyleTitle(lang), L10n.FloatingStyleSubtitle(lang), styleCombo),
                BuildGroupDivider(),
                BuildRow(L10n.WhenIdleTitle(lang), L10n.WhenIdleSubtitle(lang), idleCombo)
            }));

        var pinSwitch = CreateCeramicSwitch(
            isOn: _viewModel.PinOnTop,
            isEnabled: true,
            onToggle: next => _viewModel.PinOnTop = next);

        var actionsRow = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var resetBtn = CreateCeramicButton(
            L10n.ResetPositionButton(lang),
            isActive: false,
            isEnabled: true,
            onClick: () => _viewModel.RequestResetPosition());
        resetBtn.Margin = new Thickness(0, 0, 8, 0);
        actionsRow.Children.Add(resetBtn);

        var demoBtn = CreateCeramicButton(
            L10n.DemoPreviewButton(lang),
            isActive: _viewModel.IsDemoPreview,
            isEnabled: !_viewModel.IsDemoLaunchMode,
            onClick: () => _viewModel.IsDemoPreview = !_viewModel.IsDemoPreview);
        actionsRow.Children.Add(demoBtn);

        var behaviorGroup = BuildSettingsGroup(
            L10n.SettingsGroupWindowPreview(lang),
            new UIElement[]
            {
                BuildRow(L10n.PinAboveWindowsTitle(lang), L10n.PinAboveWindowsSubtitle(lang), pinSwitch),
                BuildGroupDivider(),
                BuildRow(L10n.PositionPreviewTitle(lang), L10n.PositionPreviewSubtitle(lang), actionsRow)
            });
        behaviorGroup.Margin = new Thickness(0, 14, 0, 0);
        root.Children.Add(behaviorGroup);

        return root;
    }

    // MARK: - Tab 3: Integrations

    private UIElement BuildIntegrationsTab(ResolvedLanguage lang)
    {
        var root = new StackPanel { Orientation = WpfOrientation.Vertical };

        var refreshBtn = CreateCeramicButton(
            L10n.RefreshButton(lang),
            isActive: false,
            isEnabled: true,
            onClick: () => _onRefreshDiagnostics?.Invoke());

        root.Children.Add(BuildSettingsGroup(
            L10n.SettingsGroupLiveSources(lang),
            new UIElement[]
            {
                BuildDiagnosticRow(
                    L10n.CoreEngineCliTitle(lang),
                    _diagnostics.GetCliCommandSummary(lang),
                    active: _diagnostics.CliDetected),
                BuildGroupDivider(),
                BuildDiagnosticRow(
                    L10n.T3CodeProjectionTitle(lang),
                    _diagnostics.GetT3SummaryText(lang),
                    active: _diagnostics.T3SqliteDetected),
                BuildGroupDivider(),
                BuildRow(
                    L10n.SnapshotFeedTitle(lang),
                    L10n.ActiveFeedSummary(_viewModel.LiveVisibleTasksCount, _viewModel.LiveAttentionCount, lang),
                    refreshBtn,
                    tabularSubtitle: true,
                    onSubtitleCreated: tb => _feedSummaryTextBlock = tb)
            }));

        var snippet = IntegrationDiagnostics.Snippet(_selectedClient, _resolvedCommand, lang);

        var clientHeaderGrid = new Grid();
        clientHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        clientHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var instructionBlock = CeramicPrimitives.CreateTextBlock(
            snippet.Instruction,
            fontSize: 11.5,
            fontWeight: FontWeights.Normal,
            foreground: DesignTokens.InkSecondaryBrush);
        instructionBlock.TextWrapping = TextWrapping.Wrap;
        instructionBlock.VerticalAlignment = VerticalAlignment.Center;
        instructionBlock.Margin = new Thickness(0, 0, 10, 0);
        SetColumn(instructionBlock, 0);
        clientHeaderGrid.Children.Add(instructionBlock);

        var targetSwitcher = BuildSegmentedSwitcher(
            McpClientTargetExtensions.All.Select(t => (t, t.ShortLabel())).ToList(),
            _selectedClient,
            target =>
            {
                _selectedClient = target;
                Rebuild();
            },
            fontSize: 11,
            itemPadding: new Thickness(8, 4, 8, 4),
            outerPadding: new Thickness(2),
            outerCornerRadius: 7,
            itemCornerRadius: 5);
        targetSwitcher.VerticalAlignment = VerticalAlignment.Center;
        SetColumn(targetSwitcher, 1);
        clientHeaderGrid.Children.Add(targetSwitcher);

        var codeCard = BuildCodeSnippetCard(snippet, lang);
        codeCard.Margin = new Thickness(0, 2, 0, 0);

        var mcpGroup = BuildSettingsGroup(
            L10n.SettingsGroupConnectMcp(lang),
            new UIElement[]
            {
                clientHeaderGrid,
                codeCard
            });
        mcpGroup.Margin = new Thickness(0, 14, 0, 0);
        root.Children.Add(mcpGroup);

        return root;
    }

    private Border BuildCodeSnippetCard(McpConfigSnippet snippet, ResolvedLanguage lang)
    {
        var isCopied = _copiedClient == _selectedClient;

        var cardStack = new StackPanel { Orientation = WpfOrientation.Vertical };

        // Card header strip
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleBlock = CeramicPrimitives.CreateTextBlock(
            snippet.Title,
            fontSize: 10.5,
            fontWeight: FontWeights.Medium,
            foreground: DesignTokens.InkSecondaryBrush,
            singleLineEllipsis: true);
        titleBlock.VerticalAlignment = VerticalAlignment.Center;
        SetColumn(titleBlock, 0);
        headerGrid.Children.Add(titleBlock);

        var copyLabel = CeramicPrimitives.CreateTextBlock(
            isCopied ? L10n.CopiedButton(lang) : L10n.CopyButton(lang),
            fontSize: 11,
            fontWeight: FontWeights.Medium,
            foreground: isCopied ? DesignTokens.AccentDoneBrush : DesignTokens.InkPrimaryBrush);

        var copyBtn = new Border
        {
            CornerRadius = new CornerRadius(11),
            Background = DesignTokens.WithOpacity(WpfColor.FromRgb(0xFF, 0xFF, 0xFF), 0.10),
            BorderBrush = DesignTokens.WithOpacity(WpfColor.FromRgb(0xFF, 0xFF, 0xFF), 0.16),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 3, 10, 3),
            Cursor = WpfCursors.Hand,
            Child = copyLabel
        };
        copyBtn.MouseEnter += (_, _) =>
            copyBtn.Background = DesignTokens.WithOpacity(WpfColor.FromRgb(0xFF, 0xFF, 0xFF), 0.18);
        copyBtn.MouseLeave += (_, _) =>
            copyBtn.Background = DesignTokens.WithOpacity(WpfColor.FromRgb(0xFF, 0xFF, 0xFF), 0.10);
        copyBtn.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            try
            {
                System.Windows.Clipboard.SetText(snippet.Code);
            }
            catch
            {
                // Ignore transient Win32 clipboard lock contention.
            }
            _copiedClient = _selectedClient;
            _copyResetTimer.Stop();
            _copyResetTimer.Start();
            Rebuild();
        };

        SetColumn(copyBtn, 1);
        headerGrid.Children.Add(copyBtn);

        cardStack.Children.Add(new Border
        {
            Background = DesignTokens.SettingsCodeHeaderBgBrush,
            Padding = new Thickness(12, 8, 12, 8),
            Child = headerGrid
        });

        cardStack.Children.Add(new System.Windows.Shapes.Rectangle
        {
            Height = 1,
            Fill = DesignTokens.SettingsCodeDividerBrush,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch
        });

        var codeBox = new System.Windows.Controls.TextBox
        {
            Text = snippet.Code,
            IsReadOnly = true,
            IsReadOnlyCaretVisible = false,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = DesignTokens.MonospaceFontFamily,
            FontSize = 11.5,
            Foreground = DesignTokens.InkPrimaryBrush,
            Background = WpfBrushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(12),
            FocusVisualStyle = null,
            Template = CreatePlainTextBoxTemplate()
        };
        cardStack.Children.Add(codeBox);

        return new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = DesignTokens.SettingsCodeCardBgBrush,
            BorderBrush = DesignTokens.SettingsCodeCardBorderBrush,
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = cardStack
        };
    }

    // MARK: - Group & Row Primitives

    private static StackPanel BuildSettingsGroup(string title, IReadOnlyList<UIElement> children)
    {
        var outer = new StackPanel { Orientation = WpfOrientation.Vertical };

        var header = CeramicPrimitives.CreateTextBlock(
            title.ToUpperInvariant(),
            fontSize: 10.5,
            fontWeight: FontWeights.SemiBold,
            foreground: DesignTokens.InkSecondaryBrush);
        header.Margin = new Thickness(4, 0, 4, 7);
        outer.Children.Add(header);

        var innerStack = new StackPanel { Orientation = WpfOrientation.Vertical };
        for (var i = 0; i < children.Count; i++)
        {
            var item = children[i];
            if (item is FrameworkElement fe && i > 0)
            {
                if (fe is System.Windows.Shapes.Rectangle)
                {
                    fe.Margin = new Thickness(0, 9, 0, 9);
                }
            }
            innerStack.Children.Add(item);
        }

        outer.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = DesignTokens.SettingsGroupBgBrush,
            BorderBrush = DesignTokens.SettingsGroupBorderBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 12, 14, 12),
            Child = innerStack
        });

        return outer;
    }

    private static System.Windows.Shapes.Rectangle BuildGroupDivider()
    {
        return new System.Windows.Shapes.Rectangle
        {
            Height = 1,
            Fill = DesignTokens.DividerHairlineBrush,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch
        };
    }

    private static Grid BuildRow(
        string title,
        string subtitle,
        UIElement control,
        System.Windows.Media.Brush? subtitleBrush = null,
        bool tabularSubtitle = false,
        Action<System.Windows.Controls.TextBlock>? onSubtitleCreated = null)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var textStack = new StackPanel
        {
            Orientation = WpfOrientation.Vertical,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 14, 0)
        };

        textStack.Children.Add(CeramicPrimitives.CreateTextBlock(
            title,
            fontSize: 13,
            fontWeight: FontWeights.Medium,
            foreground: DesignTokens.InkPrimaryBrush));

        var subBlock = CeramicPrimitives.CreateTextBlock(
            subtitle,
            fontSize: 11.5,
            fontWeight: FontWeights.Normal,
            foreground: subtitleBrush ?? DesignTokens.InkSecondaryBrush,
            tabularDigits: tabularSubtitle);
        subBlock.TextWrapping = TextWrapping.Wrap;
        subBlock.Margin = new Thickness(0, 2, 0, 0);
        onSubtitleCreated?.Invoke(subBlock);
        textStack.Children.Add(subBlock);

        SetColumn(textStack, 0);
        grid.Children.Add(textStack);

        if (control is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
        }
        SetColumn(control, 1);
        grid.Children.Add(control);

        return grid;
    }

    private static Grid BuildDiagnosticRow(string title, string detail, bool active)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var dotColor = active
            ? DesignTokens.AccentDoneColor
            : WpfColor.FromArgb(0x80, DesignTokens.InkSecondaryColor.R, DesignTokens.InkSecondaryColor.G, DesignTokens.InkSecondaryColor.B);

        var dot = CeramicPrimitives.CreateStatusDot(dotColor, size: 7, glowBlur: active ? 4 : 0);
        dot.VerticalAlignment = VerticalAlignment.Center;
        dot.Margin = new Thickness(0, 0, 10, 0);
        SetColumn(dot, 0);
        grid.Children.Add(dot);

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(CeramicPrimitives.CreateTextBlock(
            title,
            fontSize: 13,
            fontWeight: FontWeights.Medium,
            foreground: DesignTokens.InkPrimaryBrush));

        var detailBlock = CeramicPrimitives.CreateTextBlock(
            detail,
            fontSize: 11.5,
            fontWeight: FontWeights.Normal,
            foreground: DesignTokens.InkSecondaryBrush,
            singleLineEllipsis: true);
        detailBlock.Margin = new Thickness(0, 2, 0, 0);
        detailBlock.ToolTip = detail;
        textStack.Children.Add(detailBlock);

        SetColumn(textStack, 1);
        grid.Children.Add(textStack);
        return grid;
    }

    // MARK: - Obsidian Ceramic Controls

    private static Border BuildSegmentedSwitcher<T>(
        IReadOnlyList<(T Value, string Label)> items,
        T selected,
        Action<T> onSelect,
        double fontSize,
        Thickness itemPadding,
        Thickness outerPadding,
        double outerCornerRadius,
        double itemCornerRadius) where T : notnull
    {
        var panel = new StackPanel { Orientation = WpfOrientation.Horizontal };
        var comparer = EqualityComparer<T>.Default;

        foreach (var (value, label) in items)
        {
            var isSelected = comparer.Equals(value, selected);
            var textBlock = CeramicPrimitives.CreateTextBlock(
                label,
                fontSize: fontSize,
                fontWeight: isSelected ? FontWeights.SemiBold : FontWeights.Medium,
                foreground: isSelected ? DesignTokens.InkPrimaryBrush : DesignTokens.InkSecondaryBrush);
            textBlock.TextWrapping = TextWrapping.NoWrap;

            var btn = new Border
            {
                CornerRadius = new CornerRadius(itemCornerRadius),
                Background = isSelected ? DesignTokens.SettingsSelectedSegmentBgBrush : WpfBrushes.Transparent,
                Padding = itemPadding,
                Cursor = WpfCursors.Hand,
                Child = textBlock
            };

            if (!isSelected)
            {
                btn.MouseEnter += (_, _) => btn.Background = DesignTokens.SettingsHoverSegmentBgBrush;
                btn.MouseLeave += (_, _) => btn.Background = WpfBrushes.Transparent;
            }

            var captured = value;
            btn.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                onSelect(captured);
            };

            panel.Children.Add(btn);
        }

        return new Border
        {
            CornerRadius = new CornerRadius(outerCornerRadius),
            Background = DesignTokens.SettingsWellBgBrush,
            BorderBrush = DesignTokens.SettingsWellBorderBrush,
            BorderThickness = new Thickness(1),
            Padding = outerPadding,
            Child = panel
        };
    }

    private static Border CreateCeramicSwitch(bool isOn, bool isEnabled, Action<bool> onToggle)
    {
        var trackColor = isOn
            ? DesignTokens.AccentProgressBrush
            : DesignTokens.WithOpacity(WpfColor.FromRgb(0xFF, 0xFF, 0xFF), 0.14);
        var borderColor = isOn
            ? DesignTokens.AccentSubagentBrush
            : DesignTokens.WithOpacity(WpfColor.FromRgb(0xFF, 0xFF, 0xFF), 0.18);

        var thumb = new Ellipse
        {
            Width = 16,
            Height = 16,
            Fill = isOn ? WpfBrushes.White : DesignTokens.InkSubtleLightBrush,
            HorizontalAlignment = isOn ? System.Windows.HorizontalAlignment.Right : System.Windows.HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 2, 0)
        };

        var track = new Border
        {
            Width = 40,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = trackColor,
            BorderBrush = borderColor,
            BorderThickness = new Thickness(1),
            Opacity = isEnabled ? 1.0 : 0.45,
            Cursor = isEnabled ? WpfCursors.Hand : WpfCursors.Arrow,
            IsEnabled = isEnabled,
            Child = new Grid { Children = { thumb } }
        };

        if (isEnabled)
        {
            track.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                onToggle(!isOn);
            };
        }

        return track;
    }

    private static Border CreateCeramicButton(string label, bool isActive, bool isEnabled, Action onClick)
    {
        var idleBg = isActive ? DesignTokens.SettingsActiveToggleBgBrush : DesignTokens.SettingsButtonBgBrush;
        var idleBorder = isActive ? DesignTokens.SettingsActiveToggleBorderBrush : DesignTokens.SettingsButtonBorderBrush;

        var text = CeramicPrimitives.CreateTextBlock(
            label,
            fontSize: 11.5,
            fontWeight: isActive ? FontWeights.SemiBold : FontWeights.Medium,
            foreground: DesignTokens.InkPrimaryBrush);

        var btn = new Border
        {
            CornerRadius = new CornerRadius(7),
            Background = idleBg,
            BorderBrush = idleBorder,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 5, 11, 5),
            Opacity = isEnabled ? 1.0 : 0.45,
            Cursor = isEnabled ? WpfCursors.Hand : WpfCursors.Arrow,
            IsEnabled = isEnabled,
            Child = text
        };

        if (isEnabled)
        {
            btn.MouseEnter += (_, _) =>
            {
                if (!isActive) btn.Background = DesignTokens.SettingsButtonHoverBgBrush;
            };
            btn.MouseLeave += (_, _) => btn.Background = idleBg;
            btn.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                onClick();
            };
        }

        return btn;
    }

    private static System.Windows.Controls.ComboBox CreateCeramicComboBox<T>(
        IReadOnlyList<(T Value, string Label)> options,
        T selectedValue,
        double width,
        Action<T> onSelected) where T : notnull
    {
        var items = options.Select(o => new ComboOption<T>(o.Value, o.Label)).ToList();
        var comparer = EqualityComparer<T>.Default;
        var current = items.FirstOrDefault(i => comparer.Equals(i.Value, selectedValue)) ?? items.FirstOrDefault();

        var combo = new System.Windows.Controls.ComboBox
        {
            Width = width,
            Height = 28,
            FontFamily = DesignTokens.PrimaryFontFamily,
            FontSize = 11.5,
            FontWeight = FontWeights.Medium,
            Foreground = DesignTokens.InkPrimaryBrush,
            ItemsSource = items,
            SelectedItem = current,
            SnapsToDevicePixels = true,
            Cursor = WpfCursors.Hand,
            Template = CreateDarkComboTemplate(),
            ItemContainerStyle = CreateDarkComboItemStyle()
        };

        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboOption<T> chosen)
            {
                onSelected(chosen.Value);
            }
        };

        return combo;
    }

    private static ControlTemplate CreateDarkComboTemplate()
    {
        var template = new ControlTemplate(typeof(System.Windows.Controls.ComboBox));

        var root = new FrameworkElementFactory(typeof(Grid));

        var toggle = new FrameworkElementFactory(typeof(ToggleButton));
        toggle.Name = "ToggleButton";
        toggle.SetValue(ToggleButton.FocusableProperty, false);
        toggle.SetValue(ToggleButton.ClickModeProperty, ClickMode.Press);
        toggle.SetBinding(
            ToggleButton.IsCheckedProperty,
            new WpfBinding("IsDropDownOpen")
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent),
                Mode = BindingMode.TwoWay
            });
        toggle.SetValue(Control.TemplateProperty, CreateDarkComboToggleTemplate());
        root.AppendChild(toggle);

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.Name = "ContentSite";
        presenter.SetValue(ContentPresenter.IsHitTestVisibleProperty, false);
        presenter.SetBinding(
            ContentPresenter.ContentProperty,
            new WpfBinding(nameof(System.Windows.Controls.ComboBox.SelectionBoxItem))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent)
            });
        presenter.SetBinding(
            ContentPresenter.ContentTemplateProperty,
            new WpfBinding(nameof(System.Windows.Controls.ComboBox.SelectionBoxItemTemplate))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent)
            });
        presenter.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 4, 24, 4));
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Left);
        root.AppendChild(presenter);

        var popup = new FrameworkElementFactory(typeof(Popup));
        popup.Name = "Popup";
        popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
        popup.SetValue(Popup.AllowsTransparencyProperty, true);
        popup.SetValue(Popup.FocusableProperty, false);
        popup.SetValue(Popup.PopupAnimationProperty, PopupAnimation.Fade);
        popup.SetBinding(
            Popup.IsOpenProperty,
            new WpfBinding(nameof(System.Windows.Controls.ComboBox.IsDropDownOpen))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent),
                Mode = BindingMode.TwoWay
            });

        var dropBorder = new FrameworkElementFactory(typeof(Border));
        dropBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        dropBorder.SetValue(Border.BackgroundProperty, DesignTokens.SettingsComboPopupBgBrush);
        dropBorder.SetValue(Border.BorderBrushProperty, DesignTokens.BorderHoverBrush);
        dropBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        dropBorder.SetValue(Border.PaddingProperty, new Thickness(4));
        dropBorder.SetValue(Border.MarginProperty, new Thickness(0, 4, 0, 0));
        dropBorder.SetBinding(
            FrameworkElement.MinWidthProperty,
            new WpfBinding(nameof(FrameworkElement.ActualWidth))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent)
            });

        var dropScroll = new FrameworkElementFactory(typeof(ScrollViewer));
        dropScroll.SetValue(ScrollViewer.MaxHeightProperty, 240.0);
        dropScroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        dropScroll.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);

        var itemsPresenter = new FrameworkElementFactory(typeof(ItemsPresenter));
        dropScroll.AppendChild(itemsPresenter);
        dropBorder.AppendChild(dropScroll);
        popup.AppendChild(dropBorder);
        root.AppendChild(popup);

        template.VisualTree = root;
        return template;
    }

    private static ControlTemplate CreateDarkComboToggleTemplate()
    {
        var template = new ControlTemplate(typeof(ToggleButton));

        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "Chrome";
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        border.SetValue(Border.BackgroundProperty, DesignTokens.SettingsComboBgBrush);
        border.SetValue(Border.BorderBrushProperty, DesignTokens.SettingsButtonBorderBrush);
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));

        var chevron = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
        chevron.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 0,0 L 3.5,3.5 L 7,0"));
        chevron.SetValue(Shape.StrokeProperty, DesignTokens.InkSecondaryBrush);
        chevron.SetValue(Shape.StrokeThicknessProperty, 1.3);
        chevron.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
        chevron.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
        chevron.SetValue(Shape.StrokeLineJoinProperty, PenLineJoin.Round);
        chevron.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Right);
        chevron.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        chevron.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 1, 10, 0));
        border.AppendChild(chevron);

        template.VisualTree = border;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, DesignTokens.BorderHoverBrush, "Chrome"));
        template.Triggers.Add(hoverTrigger);

        return template;
    }

    private static Style CreateDarkComboItemStyle()
    {
        var style = new Style(typeof(ComboBoxItem));
        style.Setters.Add(new Setter(Control.ForegroundProperty, DesignTokens.InkPrimaryBrush));
        style.Setters.Add(new Setter(Control.FontFamilyProperty, DesignTokens.PrimaryFontFamily));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 11.5));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 5, 8, 5)));
        style.Setters.Add(new Setter(FrameworkElement.CursorProperty, WpfCursors.Hand));

        var itemTemplate = new ControlTemplate(typeof(ComboBoxItem));
        var itemBorder = new FrameworkElementFactory(typeof(Border));
        itemBorder.Name = "ItemBorder";
        itemBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        itemBorder.SetValue(Border.BackgroundProperty, WpfBrushes.Transparent);
        itemBorder.SetBinding(
            Border.PaddingProperty,
            new WpfBinding(nameof(Control.Padding))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent)
            });

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetBinding(
            ContentPresenter.ContentProperty,
            new WpfBinding(nameof(ComboBoxItem.Content))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent)
            });
        presenter.SetBinding(
            ContentPresenter.ContentTemplateProperty,
            new WpfBinding(nameof(ComboBoxItem.ContentTemplate))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent)
            });
        itemBorder.AppendChild(presenter);
        itemTemplate.VisualTree = itemBorder;

        var selectedTrigger = new Trigger { Property = ComboBoxItem.IsSelectedProperty, Value = true };
        selectedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, DesignTokens.SettingsSelectedSegmentBgBrush, "ItemBorder"));
        itemTemplate.Triggers.Add(selectedTrigger);

        var highlightTrigger = new Trigger { Property = ComboBoxItem.IsHighlightedProperty, Value = true };
        highlightTrigger.Setters.Add(new Setter(Border.BackgroundProperty, DesignTokens.SettingsHoverSegmentBgBrush, "ItemBorder"));
        itemTemplate.Triggers.Add(highlightTrigger);

        style.Setters.Add(new Setter(Control.TemplateProperty, itemTemplate));
        return style;
    }

    private static ControlTemplate CreatePlainTextBoxTemplate()
    {
        var template = new ControlTemplate(typeof(System.Windows.Controls.TextBox));
        var scrollViewer = new FrameworkElementFactory(typeof(ScrollViewer));
        scrollViewer.Name = "PART_ContentHost";
        scrollViewer.SetValue(Control.BackgroundProperty, WpfBrushes.Transparent);
        scrollViewer.SetValue(Control.BorderThicknessProperty, new Thickness(0));
        template.VisualTree = scrollViewer;
        return template;
    }

    private static double NearestNoticeOption(double currentSeconds)
    {
        var best = NoticeSecondOptions[0];
        var bestDiff = Math.Abs(currentSeconds - best);
        foreach (var candidate in NoticeSecondOptions)
        {
            var diff = Math.Abs(currentSeconds - candidate);
            if (diff < bestDiff)
            {
                best = candidate;
                bestDiff = diff;
            }
        }
        return best;
    }

    private sealed record ComboOption<T>(T Value, string Label)
    {
        public override string ToString() => Label;
    }
}
