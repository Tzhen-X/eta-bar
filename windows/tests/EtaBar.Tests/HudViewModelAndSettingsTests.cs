using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using EtaBar.App;
using EtaBar.App.Controls;
using EtaBar.Core;
using Xunit;
using TaskStatus = EtaBar.Core.TaskStatus;

namespace EtaBar.Tests;

public sealed class HudViewModelAndSettingsTests
{
    [Fact]
    public void SettingsStorePersistsAndClampsNewPreferences()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"eta-bar-settings-{Guid.NewGuid():N}");
        var settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            var store = new SettingsStore(settingsPath);
            Assert.Equal(AppLanguage.System, store.GetAppLanguage());
            Assert.Equal(3, store.GetStallThresholdMinutes());
            Assert.Equal(5.0, store.GetStandaloneNoticeSeconds());
            Assert.Equal(OpenTargetPreference.Auto, store.GetOpenTargetPreference());

            store.SetAppLanguage(AppLanguage.SimplifiedChinese);
            store.SetStallThresholdMinutes(999);
            store.SetStandaloneNoticeSeconds(0.5);
            store.SetOpenTargetPreference(OpenTargetPreference.LocalWeb);

            var reloaded = new SettingsStore(settingsPath);
            Assert.Equal(AppLanguage.SimplifiedChinese, reloaded.GetAppLanguage());
            Assert.Equal(60, reloaded.GetStallThresholdMinutes());
            Assert.Equal(2.0, reloaded.GetStandaloneNoticeSeconds());
            Assert.Equal(OpenTargetPreference.LocalWeb, reloaded.GetOpenTargetPreference());

            var rawJson = File.ReadAllText(settingsPath);
            using var doc = JsonDocument.Parse(rawJson);
            Assert.Equal("zh-Hans", doc.RootElement.GetProperty("appLanguage").GetString());
            Assert.Equal("local_web", doc.RootElement.GetProperty("openTargetPreference").GetString());
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ViewModelFiresEventsAndRecalculatesStandaloneExpiry()
    {
        var settings = new SettingsStore(inMemoryOnly: true);
        var now = DateTimeOffset.UtcNow;
        var initial = new EtaSnapshot
        {
            SchemaVersion = 1,
            GeneratedAt = SnapshotDateParser.FormatIso8601(now),
            Tasks = new[]
            {
                new TaskSnapshot
                {
                    Id = "standalone-done",
                    Source = TaskSource.Mcp,
                    Title = "lint-api",
                    Status = TaskStatus.Done,
                    Percent = 100,
                    NeedsAttention = true,
                    SeenByUser = null,
                    UpdatedAt = SnapshotDateParser.FormatIso8601(now.AddSeconds(-4))
                }
            }
        };

        using var vm = new HudViewModel(
            settings,
            initial,
            systemCultureOverride: "zh-CN");

        Assert.Equal(ResolvedLanguage.SimplifiedChinese, vm.ResolvedLanguage);
        Assert.Single(vm.VisibleTasks);

        ResolvedLanguage? observedLang = null;
        int? observedStall = null;
        var openSettingsCount = 0;

        vm.LanguageChanged += (_, l) => observedLang = l;
        vm.StallThresholdChanged += (_, m) => observedStall = m;
        vm.OpenSettingsRequested += (_, _) => openSettingsCount++;

        vm.AppLanguage = AppLanguage.English;
        Assert.Equal(ResolvedLanguage.English, vm.ResolvedLanguage);
        Assert.Equal(ResolvedLanguage.English, observedLang);

        vm.StallThresholdMinutes = 15;
        Assert.Equal(15, observedStall);
        Assert.Equal(15, settings.GetStallThresholdMinutes());

        vm.RequestOpenSettings();
        Assert.Equal(1, openSettingsCount);

        // Lower standalone notice window to 2s so the 4s-old task expires immediately when re-evaluated
        vm.StandaloneNoticeSeconds = 2.0;
        Assert.Empty(vm.VisibleTasks);
    }

    [Fact]
    public void DemoPreviewIsNonDestructiveAndPreservesLiveTracking()
    {
        var settings = new SettingsStore(inMemoryOnly: true);
        var t0 = DemoFixtures.ReferenceNowDate;

        var liveWorking = new EtaSnapshot
        {
            SchemaVersion = 1,
            GeneratedAt = SnapshotDateParser.FormatIso8601(t0),
            Tasks = new[]
            {
                new TaskSnapshot
                {
                    Id = "live-task-1",
                    Title = "live-migration",
                    Status = TaskStatus.Working,
                    Percent = 75,
                    Eta = new EtaEstimate { Label = "~1-3m", ScopeExpanded = false },
                    UpdatedAt = SnapshotDateParser.FormatIso8601(t0)
                },
                new TaskSnapshot
                {
                    Id = "live-wait-1",
                    Title = "live-approval",
                    Status = TaskStatus.WaitingUser,
                    Stage = "Approve write",
                    NeedsAttention = true,
                    UpdatedAt = SnapshotDateParser.FormatIso8601(t0)
                }
            }
        };

        using var vm = new HudViewModel(
            settings,
            liveWorking,
            initialPresentationMode: HudPresentationMode.Compact);

        // Toggle Demo Preview ON
        vm.IsDemoPreview = true;
        Assert.True(vm.IsDemoPreview);
        Assert.Null(vm.TransientAlertTaskId);
        Assert.Null(vm.TransientWaitingBannerTask);
        Assert.Equal(4, vm.VisibleTasks.Count);
        Assert.Equal(2, vm.LiveVisibleTasksCount);
        Assert.Equal(1, vm.LiveAttentionCount);
        var demoCacheTask = vm.VisibleTasks.First(t => t.Id == "task-build-cache");
        Assert.Equal(68, vm.PeakPercent(demoCacheTask));

        // While Demo Preview is active, receive a live snapshot where live-task-1 expanded scope
        // and a new waiting task arrives (must update live state without leaking demo overlay)
        var liveUpdated = new EtaSnapshot
        {
            SchemaVersion = 1,
            GeneratedAt = SnapshotDateParser.FormatIso8601(t0.AddSeconds(10)),
            Tasks = new[]
            {
                new TaskSnapshot
                {
                    Id = "live-task-1",
                    Title = "live-migration",
                    Status = TaskStatus.Working,
                    Percent = 40,
                    Eta = new EtaEstimate { Label = "~6-10m", ScopeExpanded = true },
                    UpdatedAt = SnapshotDateParser.FormatIso8601(t0.AddSeconds(10))
                }
            }
        };
        vm.ApplyLiveSnapshot(liveUpdated, t0.AddSeconds(10));

        // Demo preview remains displayed while toggled ON, while live-only counts reflect real snapshot
        Assert.Equal(4, vm.VisibleTasks.Count);
        Assert.Equal(1, vm.LiveVisibleTasksCount);
        Assert.Equal(0, vm.LiveAttentionCount);

        // Toggle Demo Preview OFF: live state and peak tracker (75%) are intact!
        vm.IsDemoPreview = false;
        Assert.False(vm.IsDemoPreview);
        var restoredLive = Assert.Single(vm.VisibleTasks);
        Assert.Equal("live-task-1", restoredLive.Id);
        Assert.Equal(75, vm.PeakPercent(restoredLive));
    }

    [Fact]
    public void DemoLaunchModeBlocksTogglingDemoPreview()
    {
        var settings = new SettingsStore(inMemoryOnly: true);
        using var vm = new HudViewModel(
            settings,
            DemoFixtures.PrimaryShowcase(),
            isDemoPreview: true,
            useSnapshotTimestampForExpiry: true,
            isDemoLaunchMode: true);

        Assert.True(vm.IsDemoLaunchMode);
        Assert.True(vm.IsDemoPreview);
        Assert.Equal(4, vm.VisibleTasks.Count);
        Assert.Equal(0, vm.LiveVisibleTasksCount);
        Assert.Equal(0, vm.LiveAttentionCount);

        vm.IsDemoPreview = false;
        Assert.True(vm.IsDemoPreview);
    }

    [Fact]
    public void StartupManagerQuotesProcessPathAndHandlesErrorsGracefully()
    {
        string? storedValue = null;

        var manager = new StartupManager(
            getProcessPath: () => @"C:\Program Files\eta-bar\EtaBar.exe",
            readRunValue: () => storedValue,
            writeRunValue: v => storedValue = v,
            deleteRunValue: () => storedValue = null,
            isPlatformSupported: true);

        Assert.True(manager.IsSupported);
        Assert.Equal(StartupStatusKind.Disabled, manager.Status);

        manager.SetEnabled(true);
        Assert.Equal(StartupStatusKind.Enabled, manager.Status);
        Assert.Equal("\"C:\\Program Files\\eta-bar\\EtaBar.exe\"", storedValue);
        Assert.Null(manager.LastErrorMessage);

        manager.SetEnabled(false);
        Assert.Equal(StartupStatusKind.Disabled, manager.Status);
        Assert.Null(storedValue);

        var failingManager = new StartupManager(
            getProcessPath: () => @"C:\Tools\EtaBar.exe",
            readRunValue: () => null,
            writeRunValue: _ => throw new UnauthorizedAccessException("Access denied"),
            deleteRunValue: () => { },
            isPlatformSupported: true);

        failingManager.SetEnabled(true);
        Assert.Equal("Access denied", failingManager.LastErrorMessage);
        Assert.Equal(StartupErrorKind.EnableFailed, failingManager.LastErrorKind);
        Assert.Contains("Could not enable launch at sign-in", failingManager.GetErrorDescription(ResolvedLanguage.English));
        Assert.Contains("无法开启登录时自动启动", failingManager.GetErrorDescription(ResolvedLanguage.SimplifiedChinese));

        var unavailable = new StartupManager(
            getProcessPath: () => null,
            readRunValue: () => null,
            writeRunValue: _ => { },
            deleteRunValue: () => { },
            isPlatformSupported: false);
        Assert.False(unavailable.IsSupported);
        Assert.Equal(StartupStatusKind.Unavailable, unavailable.Status);
    }

    [Fact]
    public void SettingsViewControlDoesNotRebuildOnLiveSnapshotUpdates()
    {
        RunOnStaThread(() =>
        {
            var settings = new SettingsStore(inMemoryOnly: true);
            var t0 = DemoFixtures.ReferenceNowDate;
            var initialSnapshot = new EtaSnapshot
            {
                SchemaVersion = 1,
                GeneratedAt = SnapshotDateParser.FormatIso8601(t0),
                Tasks = new[]
                {
                    new TaskSnapshot
                    {
                        Id = "live-1",
                        Title = "compile-core",
                        Status = TaskStatus.Working,
                        Percent = 40,
                        UpdatedAt = SnapshotDateParser.FormatIso8601(t0)
                    }
                }
            };

            using var vm = new HudViewModel(
                settings,
                initialSnapshot,
                initialLanguage: AppLanguage.English);

            var startup = StartupManager.CreateStaticForQa(StartupStatusKind.Disabled);
            var diagnostics = new IntegrationDiagnostics { CliDetected = false };

            using var control = new SettingsViewControl(
                vm,
                startup,
                diagnostics,
                initialTab: SettingsTab.General,
                autoSubscribe: true);

            Assert.Equal(1, control.RebuildCount);
            var initialCombo = FindFirstLogicalDescendant<System.Windows.Controls.ComboBox>(control);
            Assert.NotNull(initialCombo);

            var updatedSnapshot = new EtaSnapshot
            {
                SchemaVersion = 1,
                GeneratedAt = SnapshotDateParser.FormatIso8601(t0.AddSeconds(5)),
                Tasks = new[]
                {
                    new TaskSnapshot
                    {
                        Id = "live-1",
                        Title = "compile-core",
                        Status = TaskStatus.Working,
                        Percent = 65,
                        UpdatedAt = SnapshotDateParser.FormatIso8601(t0.AddSeconds(5))
                    },
                    new TaskSnapshot
                    {
                        Id = "live-2",
                        Title = "review-gate",
                        Status = TaskStatus.WaitingUser,
                        NeedsAttention = true,
                        UpdatedAt = SnapshotDateParser.FormatIso8601(t0.AddSeconds(5))
                    }
                }
            };

            // Live snapshot update on General tab must NOT rebuild or recreate controls
            vm.ApplyLiveSnapshot(updatedSnapshot, t0.AddSeconds(5));
            Assert.Equal(1, control.RebuildCount);
            Assert.Same(initialCombo, FindFirstLogicalDescendant<System.Windows.Controls.ComboBox>(control));

            // Switch to Integrations tab and check in-place live feed summary update + demo exclusion
            control.SelectedTab = SettingsTab.Integrations;
            var rebuildAfterTabSwitch = control.RebuildCount;
            Assert.Equal(L10n.ActiveFeedSummary(2, 1, ResolvedLanguage.English), control.CurrentFeedSummaryText);

            var singleTaskSnapshot = new EtaSnapshot
            {
                SchemaVersion = 1,
                GeneratedAt = SnapshotDateParser.FormatIso8601(t0.AddSeconds(10)),
                Tasks = new[] { updatedSnapshot.Tasks[0] }
            };
            vm.ApplyLiveSnapshot(singleTaskSnapshot, t0.AddSeconds(10));
            Assert.Equal(rebuildAfterTabSwitch, control.RebuildCount);
            Assert.Equal(L10n.ActiveFeedSummary(1, 0, ResolvedLanguage.English), control.CurrentFeedSummaryText);

            vm.ApplyLiveSnapshot(updatedSnapshot, t0.AddSeconds(15));
            Assert.Equal(rebuildAfterTabSwitch, control.RebuildCount);
            Assert.Equal(L10n.ActiveFeedSummary(2, 1, ResolvedLanguage.English), control.CurrentFeedSummaryText);

            // Toggling Demo Preview changes settings state -> triggers Rebuild, yet live feed summary stays live-only
            vm.IsDemoPreview = true;
            Assert.Equal(rebuildAfterTabSwitch + 1, control.RebuildCount);
            Assert.Equal(L10n.ActiveFeedSummary(2, 1, ResolvedLanguage.English), control.CurrentFeedSummaryText);

            // Language change changes settings state -> rebuilds header/labels and updates feed summary language
            vm.AppLanguage = AppLanguage.SimplifiedChinese;
            Assert.Equal(rebuildAfterTabSwitch + 2, control.RebuildCount);
            Assert.Equal(L10n.ActiveFeedSummary(2, 1, ResolvedLanguage.SimplifiedChinese), control.CurrentFeedSummaryText);
        });
    }

    [Fact]
    public void SettingsViewControlDoesNotRebuildOnIdleDropTransientModeRestore()
    {
        RunOnStaThread(() =>
        {
            var settings = new SettingsStore(inMemoryOnly: true);
            settings.SetIdleBehavior(IdleBehavior.AutoHide);
            settings.SetPresentationMode(HudPresentationMode.Expanded);

            var t0 = DemoFixtures.ReferenceNowDate;
            var emptySnapshot = new EtaSnapshot
            {
                SchemaVersion = 1,
                GeneratedAt = SnapshotDateParser.FormatIso8601(t0),
                Tasks = Array.Empty<TaskSnapshot>()
            };

            using var vm = new HudViewModel(
                settings,
                emptySnapshot,
                transientAlertDuration: TimeSpan.FromMilliseconds(50),
                initialLanguage: AppLanguage.English);

            var startup = StartupManager.CreateStaticForQa(StartupStatusKind.Disabled);
            var diagnostics = new IntegrationDiagnostics { CliDetected = false };

            using var control = new SettingsViewControl(
                vm,
                startup,
                diagnostics,
                initialTab: SettingsTab.General,
                autoSubscribe: true);

            var initialRebuild = control.RebuildCount;
            var initialCombo = FindFirstLogicalDescendant<System.Windows.Controls.ComboBox>(control);
            Assert.NotNull(initialCombo);

            // Waiting task arrives while idle -> triggers transient idle-drop banner
            var waitingSnapshot = new EtaSnapshot
            {
                SchemaVersion = 1,
                GeneratedAt = SnapshotDateParser.FormatIso8601(t0.AddSeconds(1)),
                Tasks = new[]
                {
                    new TaskSnapshot
                    {
                        Id = "wait-idle-1",
                        Title = "approve-write",
                        Status = TaskStatus.WaitingUser,
                        NeedsAttention = true,
                        UpdatedAt = SnapshotDateParser.FormatIso8601(t0.AddSeconds(1))
                    }
                }
            };
            vm.ApplyLiveSnapshot(waitingSnapshot, t0.AddSeconds(1));
            Assert.Equal(HudPresentationMode.Expanded, vm.PresentationMode);
            Assert.Equal(initialRebuild, control.RebuildCount);

            // Pump dispatcher until the 50ms transient timer fires and settles HUD to Compact
            var frame = new DispatcherFrame();
            var watchdog = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            void OnStateCheck(object? _, EventArgs __)
            {
                if (vm.PresentationMode == HudPresentationMode.Compact)
                {
                    frame.Continue = false;
                }
            }
            vm.StateChanged += OnStateCheck;
            watchdog.Tick += (_, _) => frame.Continue = false;
            watchdog.Start();
            try
            {
                Dispatcher.PushFrame(frame);
            }
            finally
            {
                watchdog.Stop();
                vm.StateChanged -= OnStateCheck;
            }

            Assert.Equal(HudPresentationMode.Compact, vm.PresentationMode);
            Assert.Equal(HudPresentationMode.Expanded, vm.PreferredPresentationMode);
            Assert.Equal(initialRebuild, control.RebuildCount);
            Assert.Same(initialCombo, FindFirstLogicalDescendant<System.Windows.Controls.ComboBox>(control));

            // Clearing the waiting task restores preferred Expanded mode -> STILL must not rebuild Settings!
            vm.ApplyLiveSnapshot(emptySnapshot, t0.AddSeconds(3));
            Assert.Equal(HudPresentationMode.Expanded, vm.PresentationMode);
            Assert.Equal(HudPresentationMode.Expanded, vm.PreferredPresentationMode);
            Assert.Equal(initialRebuild, control.RebuildCount);
            Assert.Same(initialCombo, FindFirstLogicalDescendant<System.Windows.Controls.ComboBox>(control));
        });
    }

    [Fact]
    public void ViewModelTracksExpandedSubagentsAndHudRootCapsHeightWithDenseSubagents()
    {
        RunOnStaThread(() =>
        {
            var settings = new SettingsStore(inMemoryOnly: true);
            var t0 = DemoFixtures.ReferenceNowDate;

            var shortSnapshot = new EtaSnapshot
            {
                SchemaVersion = 1,
                GeneratedAt = SnapshotDateParser.FormatIso8601(t0),
                Tasks = new[]
                {
                    new TaskSnapshot
                    {
                        Id = "short-task",
                        Title = "Short task",
                        Status = TaskStatus.Working,
                        Percent = 60,
                        Stage = "Running unit tests",
                        Eta = new EtaEstimate { Label = "~2-4m", MinMinutes = 2, MaxMinutes = 4 },
                        UpdatedAt = SnapshotDateParser.FormatIso8601(t0),
                        Subagents = new[]
                        {
                            new SubagentSnapshot
                            {
                                Id = "s-1",
                                Title = "worker-1",
                                Agent = "codex",
                                Status = TaskStatus.Working,
                                Percent = 50
                            }
                        }
                    }
                }
            };

            using var shortVm = new HudViewModel(
                settings,
                shortSnapshot,
                initialPresentationMode: HudPresentationMode.Expanded,
                useSnapshotTimestampForExpiry: true,
                initialLanguage: AppLanguage.English);
            var shortHud = new HudRootControl(shortVm, animateIndeterminate: false, autoSubscribe: false);
            shortHud.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.InRange(shortHud.DesiredSize.Height, 80, 260);

            var manySubagents = Enumerable.Range(0, 100)
                .Select(i => new SubagentSnapshot
                {
                    Id = $"sub-{i}",
                    Title = $"worker-{i}",
                    Agent = "antigravity",
                    Status = i < 6 ? TaskStatus.Working : (i < 9 ? TaskStatus.Failed : TaskStatus.Done),
                    Percent = i < 6 ? 55 : (i < 9 ? null : 100)
                })
                .ToArray();

            var denseSnapshot = new EtaSnapshot
            {
                SchemaVersion = 1,
                GeneratedAt = SnapshotDateParser.FormatIso8601(t0),
                Tasks = new[]
                {
                    new TaskSnapshot
                    {
                        Id = "dense-task",
                        Title = "Multi-agent research campaign",
                        Status = TaskStatus.Working,
                        Percent = 91,
                        Stage = "Synthesizing results",
                        Eta = new EtaEstimate { Label = "~3-6m", MinMinutes = 3, MaxMinutes = 6 },
                        UpdatedAt = SnapshotDateParser.FormatIso8601(t0),
                        Subagents = manySubagents
                    }
                }
            };

            using var denseVm = new HudViewModel(
                settings,
                denseSnapshot,
                initialPresentationMode: HudPresentationMode.Expanded,
                useSnapshotTimestampForExpiry: true,
                initialLanguage: AppLanguage.SimplifiedChinese);

            Assert.False(denseVm.IsShowingAllSubagents("dense-task"));
            var denseHud = new HudRootControl(denseVm, animateIndeterminate: false, autoSubscribe: true);
            denseHud.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.True(denseHud.DesiredSize.Height <= DesignTokens.ExpandedMaxHeight + 4);
            Assert.NotNull(FindFirstLogicalDescendant<System.Windows.Controls.ScrollViewer>(denseHud));

            // Expand all 100 subagents: ScrollViewer must still cap total card height cleanly.
            denseVm.ToggleShowAllSubagents("dense-task");
            Assert.True(denseVm.IsShowingAllSubagents("dense-task"));
            denseHud.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.InRange(denseHud.DesiredSize.Height, DesignTokens.ExpandedMaxHeight - 10, DesignTokens.ExpandedMaxHeight + 4);

            // Snapshot update keeping dense-task preserves expanded state; removing it prunes stale ID.
            denseVm.ApplyLiveSnapshot(denseSnapshot, t0.AddSeconds(2));
            Assert.True(denseVm.IsShowingAllSubagents("dense-task"));

            // Pinned waiting_user banners must sit OUTSIDE the non-waiting ScrollViewer and keep total card height capped.
            var waitingTasks = Enumerable.Range(0, 6)
                .Select(idx => new TaskSnapshot
                {
                    Id = $"wait-{idx}",
                    Title = $"approval-{idx}",
                    Status = TaskStatus.WaitingUser,
                    Stage = "Needs confirmation",
                    NeedsAttention = true,
                    UpdatedAt = SnapshotDateParser.FormatIso8601(t0.AddSeconds(3))
                })
                .ToArray();
            var mixedSnapshot = new EtaSnapshot
            {
                SchemaVersion = 1,
                GeneratedAt = SnapshotDateParser.FormatIso8601(t0.AddSeconds(3)),
                Tasks = new[] { waitingTasks[0] }.Concat(denseSnapshot.Tasks).ToArray()
            };
            denseVm.ApplyLiveSnapshot(mixedSnapshot, t0.AddSeconds(3));
            denseHud.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.True(denseHud.DesiredSize.Height <= DesignTokens.ExpandedMaxHeight + 4);

            var scrollViewers = FindAllLogicalDescendants<System.Windows.Controls.ScrollViewer>(denseHud);
            Assert.Equal(2, scrollViewers.Count);
            // Row 1 ScrollViewer holds WaitingBannerControl; Row 2 ScrollViewer holds TaskRowControl (strictly separated).
            Assert.NotNull(FindFirstLogicalDescendant<WaitingBannerControl>(scrollViewers[0]));
            Assert.Null(FindFirstLogicalDescendant<TaskRowControl>(scrollViewers[0]));
            Assert.Null(FindFirstLogicalDescendant<WaitingBannerControl>(scrollViewers[1]));
            Assert.NotNull(FindFirstLogicalDescendant<TaskRowControl>(scrollViewers[1]));

            // Even 6 waiting banners + 100 expanded subagents stay strictly capped at ExpandedMaxHeight.
            var extremeSnapshot = new EtaSnapshot
            {
                SchemaVersion = 1,
                GeneratedAt = SnapshotDateParser.FormatIso8601(t0.AddSeconds(3)),
                Tasks = waitingTasks.Concat(denseSnapshot.Tasks).ToArray()
            };
            denseVm.ApplyLiveSnapshot(extremeSnapshot, t0.AddSeconds(3));
            denseHud.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.True(denseHud.DesiredSize.Height <= DesignTokens.ExpandedMaxHeight + 4);

            denseVm.ApplyLiveSnapshot(EtaSnapshot.Empty(t0.AddSeconds(4)), t0.AddSeconds(4));
            Assert.False(denseVm.IsShowingAllSubagents("dense-task"));
            denseHud.Detach();
        });
    }

    private static List<T> FindAllLogicalDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        var results = new List<T>();
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is T match)
            {
                results.Add(match);
            }
            if (child is DependencyObject dep)
            {
                results.AddRange(FindAllLogicalDescendants<T>(dep));
            }
        }
        return results;
    }

    private static T? FindFirstLogicalDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is T match)
            {
                return match;
            }
            if (child is DependencyObject dep)
            {
                var nested = FindFirstLogicalDescendant<T>(dep);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }
        return null;
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? caught = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                caught = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (caught is not null)
        {
            ExceptionDispatchInfo.Capture(caught).Throw();
        }
    }
}
