using System.IO;
using System.Threading;
using System.Windows;
using EtaBar.Core;

namespace EtaBar.App;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = @"Local\EtaBarWindowsApp";

    private Mutex? _singleInstanceMutex;
    private LaunchConfiguration? _launchConfig;
    private SettingsStore? _settingsStore;
    private HudViewModel? _viewModel;
    private HudWindow? _hudWindow;
    private SettingsWindow? _settingsWindow;
    private TrayController? _trayController;
    private SnapshotWatchClient? _watchClient;
    private CancellationTokenSource? _watchCts;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var config = LaunchConfiguration.Parse(e.Args);

        // Headless STA QA PNG generation (--render-qa <dir>) runs cleanly without Mutex contention or showing UI.
        if (!string.IsNullOrWhiteSpace(config.RenderQaOutputDirectory))
        {
            try
            {
                QARenderer.RenderAllStates(config.RenderQaOutputDirectory);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"eta-bar QA render failed: {ex.Message}");
                Shutdown(1);
            }
            return;
        }

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Shutdown(0);
            return;
        }

        _launchConfig = config;
        _settingsStore = new SettingsStore();

        EtaSnapshot initialSnapshot;
        bool useSnapshotTimestampForExpiry;
        IDictionary<string, int>? initialPeaks = null;

        if (config.DemoMode)
        {
            initialSnapshot = DemoFixtures.Snapshot(config.DemoScenario);
            useSnapshotTimestampForExpiry = true;
            if (config.DemoScenario is DemoScenario.Default or DemoScenario.CompactAlert)
            {
                initialPeaks = new Dictionary<string, int> { ["task-build-cache"] = 68 };
            }
        }
        else if (!string.IsNullOrWhiteSpace(config.SnapshotFilePath))
        {
            initialSnapshot = LoadSnapshotFile(config.SnapshotFilePath);
            useSnapshotTimestampForExpiry = true;
        }
        else
        {
            initialSnapshot = EtaSnapshot.Empty();
            useSnapshotTimestampForExpiry = false;
        }

        HudPresentationMode? initialMode = config.StartCompact
            ? HudPresentationMode.Compact
            : (config.DemoScenario == DemoScenario.CompactAlert ? HudPresentationMode.Compact : null);

        _viewModel = new HudViewModel(
            _settingsStore,
            initialSnapshot,
            initialPresentationMode: initialMode,
            isDemoPreview: config.DemoMode,
            useSnapshotTimestampForExpiry: useSnapshotTimestampForExpiry,
            initialPeaks: initialPeaks,
            isDemoLaunchMode: config.DemoMode);

        _viewModel.QuitRequested += (_, _) => Shutdown();
        _viewModel.OpenSettingsRequested += (_, _) => ShowSettingsWindow();
        _viewModel.StallThresholdChanged += (_, _) => RestartLiveSnapshotWatch();

        _hudWindow = new HudWindow(_viewModel);
        _trayController = new TrayController(_viewModel);

        _hudWindow.SyncInitialDisplayState();

        if (!config.DemoMode && string.IsNullOrWhiteSpace(config.SnapshotFilePath))
        {
            StartLiveSnapshotWatch(config);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        StopLiveSnapshotWatch();

        _trayController?.Dispose();
        _trayController = null;

        _settingsWindow?.ForceCloseForShutdown();
        _settingsWindow = null;

        _hudWindow?.ForceCloseForShutdown();
        _hudWindow = null;

        _viewModel?.Dispose();
        _viewModel = null;

        if (_singleInstanceMutex is not null)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch
            {
                // Ignore if not owned.
            }
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }

        base.OnExit(e);
    }

    private void ShowSettingsWindow()
    {
        if (_viewModel is null)
        {
            return;
        }

        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_viewModel, _launchConfig?.CliPath);
        }
        _settingsWindow.ShowAndActivate();
    }

    private void RestartLiveSnapshotWatch()
    {
        if (_launchConfig is null ||
            _launchConfig.DemoMode ||
            !string.IsNullOrWhiteSpace(_launchConfig.SnapshotFilePath))
        {
            return;
        }

        StopLiveSnapshotWatch();
        StartLiveSnapshotWatch(_launchConfig);
    }

    private void StopLiveSnapshotWatch()
    {
        var cts = _watchCts;
        _watchCts = null;
        var client = _watchClient;
        _watchClient = null;

        cts?.Cancel();
        cts?.Dispose();
        client?.Dispose();
    }

    private void StartLiveSnapshotWatch(LaunchConfiguration config)
    {
        var command = CliDiscovery.Resolve(explicitPath: config.CliPath);
        if (command is null || _viewModel is null)
        {
            return;
        }

        var stallMs = _viewModel.StallThresholdMinutes * 60_000;
        var client = new SnapshotWatchClient(command, config.IntervalMs, stallThresholdMs: stallMs);
        var cts = new CancellationTokenSource();
        _watchClient = client;
        _watchCts = cts;
        var token = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await foreach (var snapshot in client.WatchSnapshotsAsync(token).ConfigureAwait(false))
                {
                    if (token.IsCancellationRequested || _viewModel is null)
                    {
                        break;
                    }
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!ReferenceEquals(_watchClient, client) || token.IsCancellationRequested)
                        {
                            return;
                        }
                        _viewModel?.ApplyLiveSnapshot(snapshot);
                    });
                }
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown or stall threshold restart.
            }
        }, token);
    }

    private static EtaSnapshot LoadSnapshotFile(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            return SnapshotWatchClient.DecodeSnapshot(bytes);
        }
        catch
        {
            return EtaSnapshot.Empty();
        }
    }
}
