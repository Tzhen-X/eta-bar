using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EtaBar.App.Controls;
using EtaBar.Core;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfSize = System.Windows.Size;

namespace EtaBar.App;

/// <summary>
/// Renders real WPF HUD controls offscreen at <c>192 DPI</c> (<c>2x</c>) to PNG files
/// for visual QA verification without opening windows or stealing focus.
/// </summary>
public static class QARenderer
{
    private const double QaDpi = 192.0;
    private const double QaScale = QaDpi / 96.0;

    public static IReadOnlyList<string> RenderAllStates(string directoryPath)
    {
        Directory.CreateDirectory(directoryPath);
        var outputPaths = new List<string>(6);

        // 1. Expanded Floating HUD + Urgent Compact Pill + Working-only Compact Pill (English)
        var primarySettings = new SettingsStore(inMemoryOnly: true);
        using var primaryVm = new HudViewModel(
            primarySettings,
            DemoFixtures.PrimaryShowcase(),
            initialPresentationMode: HudPresentationMode.Expanded,
            isDemoPreview: true,
            useSnapshotTimestampForExpiry: true,
            initialPeaks: new Dictionary<string, int> { ["task-build-cache"] = 68 },
            initialLanguage: AppLanguage.English);

        outputPaths.Add(RenderFloatingShowcase(
            primaryVm,
            Path.Combine(directoryPath, "eta-bar-win-qa-floating.png"),
            includeIdlePill: false));

        // 2. Terminal Notices (consecutive done + failed + active) + Resting Idle Pill
        var noticesSettings = new SettingsStore(inMemoryOnly: true);
        using var noticesVm = new HudViewModel(
            noticesSettings,
            DemoFixtures.TerminalNotices(),
            initialPresentationMode: HudPresentationMode.Expanded,
            isDemoPreview: true,
            useSnapshotTimestampForExpiry: true);

        var noticesStack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(32)
        };
        noticesStack.Children.Add(new HudRootControl(noticesVm, animateIndeterminate: false));

        if (noticesVm.CompactRepresentative is TaskSnapshot failedRep)
        {
            var failedPill = new CompactPillControl(
                failedRep,
                noticesVm.AdditionalTaskCount,
                noticesVm.AttentionCount,
                noticesVm.ReferenceNow,
                noticesVm.Snapshot.GeneratedDate,
                animateIndeterminate: false)
            {
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                Margin = new Thickness(0, 20, 0, 0)
            };
            noticesStack.Children.Add(failedPill);
        }

        var restingPill = new RestingPillControl
        {
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0)
        };
        noticesStack.Children.Add(restingPill);

        var noticesPath = Path.Combine(directoryPath, "eta-bar-win-qa-notices.png");
        WritePng(WrapWithQaBackdrop(noticesStack), noticesPath);
        outputPaths.Add(noticesPath);

        // 3. Light #F8FAFC background check (shadow edge + indeterminate shimmer + determinate task)
        var lightSnapshot = new EtaSnapshot
        {
            SchemaVersion = 1,
            GeneratedAt = DemoFixtures.ReferenceNowIso,
            Tasks = new[]
            {
                new TaskSnapshot
                {
                    Id = "task-light-estimating",
                    Source = TaskSource.T3,
                    Title = "indexing-workspace",
                    Agent = "codex",
                    Status = EtaBar.Core.TaskStatus.Working,
                    Percent = null,
                    PercentSource = PercentSource.None,
                    Stage = "Working",
                    Eta = new EtaEstimate { Label = "estimating", Confidence = EtaConfidence.Indeterminate },
                    UpdatedAt = DemoFixtures.ReferenceNowIso
                },
                new TaskSnapshot
                {
                    Id = "task-light-determinate",
                    Source = TaskSource.Merged,
                    Title = "auth-refactor",
                    Agent = "antigravity",
                    Status = EtaBar.Core.TaskStatus.Working,
                    Percent = 55,
                    PercentSource = PercentSource.Mcp,
                    Stage = "Running unit tests",
                    Eta = new EtaEstimate { Label = "~3-6m", MinMinutes = 3, MaxMinutes = 6, Confidence = EtaConfidence.Medium },
                    UpdatedAt = DemoFixtures.ReferenceNowIso
                }
            }
        };

        var lightSettings = new SettingsStore(inMemoryOnly: true);
        using var lightVm = new HudViewModel(
            lightSettings,
            lightSnapshot,
            initialPresentationMode: HudPresentationMode.Expanded,
            isDemoPreview: true,
            useSnapshotTimestampForExpiry: true);

        var lightContainer = new Grid
        {
            Background = DesignTokens.Freeze(new SolidColorBrush(WpfColor.FromRgb(0xF8, 0xFA, 0xFC)))
        };
        var lightHud = new HudRootControl(lightVm, animateIndeterminate: false)
        {
            Margin = new Thickness(40, 34, 40, 48)
        };
        lightContainer.Children.Add(lightHud);

        var lightPath = Path.Combine(directoryPath, "eta-bar-win-qa-light-bg.png");
        WritePng(lightContainer, lightPath);
        outputPaths.Add(lightPath);

        // 4. Simplified Chinese HUD + Compact Pills + Idle Pill
        var zhSettings = new SettingsStore(inMemoryOnly: true);
        using var zhVm = new HudViewModel(
            zhSettings,
            DemoFixtures.PrimaryShowcase(),
            initialPresentationMode: HudPresentationMode.Expanded,
            isDemoPreview: true,
            useSnapshotTimestampForExpiry: true,
            initialPeaks: new Dictionary<string, int> { ["task-build-cache"] = 68 },
            initialLanguage: AppLanguage.SimplifiedChinese);

        outputPaths.Add(RenderFloatingShowcase(
            zhVm,
            Path.Combine(directoryPath, "eta-bar-win-qa-floating-zh.png"),
            includeIdlePill: true));

        // 5. English Settings Showcase (all 3 tabs side by side)
        outputPaths.Add(RenderSettingsShowcase(
            primaryVm,
            Path.Combine(directoryPath, "eta-bar-win-qa-settings-en.png")));

        // 6. Simplified Chinese Settings Showcase (all 3 tabs side by side)
        outputPaths.Add(RenderSettingsShowcase(
            zhVm,
            Path.Combine(directoryPath, "eta-bar-win-qa-settings-zh.png")));

        return outputPaths;
    }

    private static string RenderFloatingShowcase(
        HudViewModel viewModel,
        string outputPath,
        bool includeIdlePill)
    {
        var lang = viewModel.ResolvedLanguage;
        var floatingStack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(32)
        };
        floatingStack.Children.Add(new HudRootControl(viewModel, animateIndeterminate: false, autoSubscribe: false));

        if (viewModel.CompactRepresentative is TaskSnapshot urgentRep)
        {
            var urgentPill = new CompactPillControl(
                urgentRep,
                viewModel.AdditionalTaskCount,
                viewModel.AttentionCount,
                viewModel.ReferenceNow,
                viewModel.DisplayedSnapshot.GeneratedDate,
                lang,
                animateIndeterminate: false)
            {
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                Margin = new Thickness(0, 20, 0, 0)
            };
            floatingStack.Children.Add(urgentPill);
        }

        var workingSnapshot = DemoFixtures.WorkingOnly();
        var workingTasks = TaskOrdering.VisibleTasks(workingSnapshot.Tasks, DemoFixtures.ReferenceNowDate, disableStandaloneExpiry: true);
        if (TaskOrdering.CompactRepresentative(workingTasks) is TaskSnapshot workingRep)
        {
            var workingPill = new CompactPillControl(
                workingRep,
                Math.Max(0, workingTasks.Count - 1),
                0,
                DemoFixtures.ReferenceNowDate,
                workingSnapshot.GeneratedDate,
                lang,
                animateIndeterminate: false)
            {
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                Margin = new Thickness(0, 20, 0, 0)
            };
            floatingStack.Children.Add(workingPill);
        }

        if (includeIdlePill)
        {
            floatingStack.Children.Add(new RestingPillControl(lang)
            {
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                Margin = new Thickness(0, 20, 0, 0)
            });
        }

        WritePng(WrapWithQaBackdrop(floatingStack), outputPath);
        return outputPath;
    }

    private static string RenderSettingsShowcase(HudViewModel viewModel, string outputPath)
    {
        var qaStartup = StartupManager.CreateStaticForQa(StartupStatusKind.Enabled);
        var qaDiagnostics = new IntegrationDiagnostics
        {
            CliDetected = true,
            IsBundledCli = true,
            CliCommandSummary = L10n.DiagCliBundled(ResolvedLanguage.English),
            NodePathSummary = @"C:\Program Files\nodejs\node.exe",
            T3DataDirSummary = @"~\.t3\userdata",
            T3SqliteDetected = true,
            T3EnvironmentIdDetected = true,
            T3DeepLinkRegistered = true
        };
        var qaCommand = new CliCommand(
            @"C:\Program Files\nodejs\node.exe",
            new[] { @"C:\Program Files\eta-bar\core\src\cli.mjs" });

        var row = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            Margin = new Thickness(24)
        };

        var tabs = new[] { SettingsTab.General, SettingsTab.Appearance, SettingsTab.Integrations };
        for (var i = 0; i < tabs.Length; i++)
        {
            using var tabView = new SettingsViewControl(
                viewModel,
                qaStartup,
                qaDiagnostics,
                qaCommand,
                initialTab: tabs[i],
                autoSubscribe: false)
            {
                Width = 596,
                Height = 564
            };

            var frame = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderBrush = DesignTokens.BorderSpecularBrush,
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Child = tabView,
                Margin = i > 0 ? new Thickness(20, 0, 0, 0) : new Thickness(0)
            };
            row.Children.Add(frame);
        }

        var container = new Grid
        {
            Background = DesignTokens.Freeze(new SolidColorBrush(WpfColor.FromRgb(0x0D, 0x15, 0x24)))
        };
        container.Children.Add(row);

        WritePng(container, outputPath);
        return outputPath;
    }

    private static Grid WrapWithQaBackdrop(UIElement content)
    {
        var backdrop = new LinearGradientBrush
        {
            StartPoint = new WpfPoint(0, 0),
            EndPoint = new WpfPoint(1, 1),
            GradientStops =
            {
                new GradientStop(WpfColor.FromRgb(0x1A, 0x25, 0x38), 0.0),
                new GradientStop(WpfColor.FromRgb(0x11, 0x1A, 0x2B), 0.5),
                new GradientStop(WpfColor.FromRgb(0x0D, 0x15, 0x24), 1.0)
            }
        };
        if (backdrop.CanFreeze) backdrop.Freeze();

        var root = new Grid { Background = backdrop };
        root.Children.Add(content);
        return root;
    }

    private static void WritePng(FrameworkElement root, string outputPath)
    {
        root.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
        var desired = root.DesiredSize;
        var width = Math.Max(1.0, Math.Ceiling(desired.Width));
        var height = Math.Max(1.0, Math.Ceiling(desired.Height));

        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();

        var pixelWidth = Math.Max(1, (int)Math.Ceiling(width * QaScale));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(height * QaScale));

        var rtb = new RenderTargetBitmap(pixelWidth, pixelHeight, QaDpi, QaDpi, PixelFormats.Pbgra32);
        rtb.Render(root);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        var tempPath = $"{outputPath}.{Guid.NewGuid():N}.tmp";
        using (var fs = File.Create(tempPath))
        {
            encoder.Save(fs);
        }
        File.Move(tempPath, outputPath, overwrite: true);
    }
}
