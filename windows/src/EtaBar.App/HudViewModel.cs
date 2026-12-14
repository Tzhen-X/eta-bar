using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using EtaBar.Core;

namespace EtaBar.App;

/// <summary>
/// Observable view model mirroring <c>HudStore.swift</c> for Windows WPF + Tray:
/// manages presentation modes, idle auto-hide / resting pill, 5s transient drop banner,
/// 5s standalone terminal notice expiry, 15s live clock ticks, and demo preview toggle.
/// </summary>
public sealed class HudViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly SettingsStore _settings;
    private readonly PeakProgressTracker _peakTracker;
    private readonly Dictionary<string, DateTimeOffset> _standaloneFirstSeenTerminal = new(StringComparer.Ordinal);
    private readonly HashSet<string> _knownWaitingTaskIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _expandedAllSubagentTaskIds = new(StringComparer.Ordinal);

    private readonly DispatcherTimer _transientAlertTimer;
    private readonly DispatcherTimer _standaloneExpiryTimer;
    private readonly DispatcherTimer _liveClockTimer;

    private EtaSnapshot _snapshot;
    private EtaSnapshot? _demoPreviewSnapshot;
    private DateTimeOffset _referenceNow;
    private readonly string? _systemCultureOverride;
    private AppLanguage _appLanguage;
    private int _stallThresholdMinutes;
    private double _standaloneNoticeSeconds;
    private OpenTargetPreference _openTargetPreference;
    private HudPresentationMode _presentationMode;
    private HudPresentationMode _preferredPresentationMode;
    private IdleBehavior _idleBehavior;
    private bool _pinOnTop;
    private bool _showInTaskbar;
    private bool _isManuallyHidden;
    private bool _isHovered;
    private bool _isDemoPreview;
    private string? _transientAlertTaskId;
    private bool _isTransientDropOnly;
    private bool _suppressPresentationPersistence;
    private bool _settledToCompactFromIdleDrop;
    private bool _disposed;

    public bool UseSnapshotTimestampForExpiry { get; private set; }
    public bool IsDemoLaunchMode { get; }
    public TimeSpan TransientAlertDuration { get; }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? StateChanged;
    public event EventHandler<ResolvedLanguage>? LanguageChanged;
    public event EventHandler<int>? StallThresholdChanged;
    public event EventHandler? OpenSettingsRequested;
    public event EventHandler? ResetPositionRequested;
    public event EventHandler? QuitRequested;

    public HudViewModel(
        SettingsStore settings,
        EtaSnapshot? initialSnapshot = null,
        HudPresentationMode? initialPresentationMode = null,
        bool isDemoPreview = false,
        bool useSnapshotTimestampForExpiry = false,
        TimeSpan? transientAlertDuration = null,
        IDictionary<string, int>? initialPeaks = null,
        bool isDemoLaunchMode = false,
        AppLanguage? initialLanguage = null,
        string? systemCultureOverride = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        UseSnapshotTimestampForExpiry = useSnapshotTimestampForExpiry;
        IsDemoLaunchMode = isDemoLaunchMode;
        _systemCultureOverride = systemCultureOverride;
        TransientAlertDuration = transientAlertDuration is { TotalMilliseconds: >= 50 } d
            ? d
            : TimeSpan.FromSeconds(5.0);

        _appLanguage = initialLanguage ?? _settings.GetAppLanguage();
        _stallThresholdMinutes = _settings.GetStallThresholdMinutes();
        _standaloneNoticeSeconds = _settings.GetStandaloneNoticeSeconds();
        _openTargetPreference = _settings.GetOpenTargetPreference();
        _presentationMode = initialPresentationMode ?? _settings.GetPresentationMode();
        _preferredPresentationMode = _presentationMode;
        _idleBehavior = _settings.GetIdleBehavior();
        _pinOnTop = _settings.GetPinOnTop();
        _showInTaskbar = _settings.GetShowInTaskbar();
        _isDemoPreview = isDemoPreview || isDemoLaunchMode;

        _snapshot = initialSnapshot ?? EtaSnapshot.Empty();
        _referenceNow = (UseSnapshotTimestampForExpiry ? _snapshot.GeneratedDate : null) ?? DateTimeOffset.UtcNow;
        _peakTracker = new PeakProgressTracker(initialPeaks);
        _peakTracker.Ingest(_snapshot.Tasks);

        foreach (var task in _snapshot.Tasks)
        {
            if (task.Status == EtaBar.Core.TaskStatus.WaitingUser)
            {
                _knownWaitingTaskIds.Add(task.Id);
            }
        }

        _transientAlertTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TransientAlertDuration
        };
        _transientAlertTimer.Tick += OnTransientAlertTimerTick;

        _standaloneExpiryTimer = new DispatcherTimer(DispatcherPriority.Normal);
        _standaloneExpiryTimer.Tick += OnStandaloneExpiryTimerTick;

        _liveClockTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromSeconds(15)
        };
        _liveClockTimer.Tick += OnLiveClockTimerTick;
    }

    public SettingsStore Settings => _settings;

    public EtaSnapshot Snapshot => _snapshot;

    public EtaSnapshot DisplayedSnapshot => _demoPreviewSnapshot ?? _snapshot;

    public DateTimeOffset ReferenceNow => _demoPreviewSnapshot?.GeneratedDate ?? _referenceNow;

    public AppLanguage AppLanguage
    {
        get => _appLanguage;
        set
        {
            if (_appLanguage == value) return;
            _appLanguage = value;
            _settings.SetAppLanguage(value);
            LanguageChanged?.Invoke(this, ResolvedLanguage);
            RaiseAllDerivedChanged();
        }
    }

    public ResolvedLanguage ResolvedLanguage => AppLanguageResolver.Resolve(_appLanguage, _systemCultureOverride);

    public int StallThresholdMinutes
    {
        get => _stallThresholdMinutes;
        set
        {
            var clamped = Math.Clamp(value, 1, 60);
            if (_stallThresholdMinutes == clamped) return;
            _stallThresholdMinutes = clamped;
            _settings.SetStallThresholdMinutes(clamped);
            StallThresholdChanged?.Invoke(this, clamped);
            RaiseAllDerivedChanged();
        }
    }

    public double StandaloneNoticeSeconds
    {
        get => _standaloneNoticeSeconds;
        set
        {
            var clamped = double.IsFinite(value) ? Math.Clamp(value, 2.0, 15.0) : 5.0;
            if (Math.Abs(_standaloneNoticeSeconds - clamped) < 0.001) return;
            _standaloneNoticeSeconds = clamped;
            _settings.SetStandaloneNoticeSeconds(clamped);
            if (!UseSnapshotTimestampForExpiry)
            {
                _referenceNow = DateTimeOffset.UtcNow;
            }
            ScheduleStandaloneNoticeExpiryIfNeeded();
            RaiseAllDerivedChanged();
        }
    }

    public OpenTargetPreference OpenTargetPreference
    {
        get => _openTargetPreference;
        set
        {
            if (_openTargetPreference == value) return;
            _openTargetPreference = value;
            _settings.SetOpenTargetPreference(value);
            RaiseAllDerivedChanged();
        }
    }

    public HudPresentationMode PreferredPresentationMode => _preferredPresentationMode;

    public HudPresentationMode PresentationMode
    {
        get => _presentationMode;
        set
        {
            if (_presentationMode == value &&
                (_suppressPresentationPersistence || (!_settledToCompactFromIdleDrop && _preferredPresentationMode == value)))
            {
                return;
            }
            _presentationMode = value;
            if (!_suppressPresentationPersistence)
            {
                _settledToCompactFromIdleDrop = false;
                _preferredPresentationMode = value;
                _settings.SetPresentationMode(value);
            }
            RaiseAllDerivedChanged();
        }
    }

    public IdleBehavior IdleBehavior
    {
        get => _idleBehavior;
        set
        {
            if (_idleBehavior == value) return;
            _idleBehavior = value;
            _settings.SetIdleBehavior(value);
            RaiseAllDerivedChanged();
        }
    }

    public bool PinOnTop
    {
        get => _pinOnTop;
        set
        {
            if (_pinOnTop == value) return;
            _pinOnTop = value;
            _settings.SetPinOnTop(value);
            RaiseAllDerivedChanged();
        }
    }

    public bool ShowInTaskbar
    {
        get => _showInTaskbar;
        set
        {
            if (_showInTaskbar == value) return;
            _showInTaskbar = value;
            _settings.SetShowInTaskbar(value);
            RaiseAllDerivedChanged();
        }
    }

    public bool IsManuallyHidden
    {
        get => _isManuallyHidden;
        set
        {
            if (_isManuallyHidden == value) return;
            _isManuallyHidden = value;
            RaiseAllDerivedChanged();
        }
    }

    public bool IsHovered
    {
        get => _isHovered;
        set
        {
            if (_isHovered == value) return;
            _isHovered = value;
            if (!_isHovered && _transientAlertTaskId is not null)
            {
                ScheduleTransientAlertClear();
            }
            else if (_isHovered)
            {
                _transientAlertTimer.Stop();
            }
            OnPropertyChanged();
        }
    }

    public bool IsDemoPreview
    {
        get => _isDemoPreview;
        set
        {
            if (IsDemoLaunchMode) return;
            if (_isDemoPreview == value) return;
            _isDemoPreview = value;
            if (value)
            {
                ClearTransientAlert(notify: false);
                _demoPreviewSnapshot = DemoFixtures.LivePreview(DateTimeOffset.UtcNow);
                _isManuallyHidden = false;
            }
            else
            {
                _demoPreviewSnapshot = null;
                _referenceNow = (UseSnapshotTimestampForExpiry ? _snapshot.GeneratedDate : null) ?? DateTimeOffset.UtcNow;
                ScheduleStandaloneNoticeExpiryIfNeeded();
                ScheduleLiveClockTickIfNeeded();
            }
            RaiseAllDerivedChanged();
        }
    }

    public string? TransientAlertTaskId => _transientAlertTaskId;
    public bool IsTransientDropOnly => _isTransientDropOnly;

    public IReadOnlyList<TaskSnapshot> VisibleTasks
    {
        get
        {
            if (_demoPreviewSnapshot is not null)
            {
                return TaskOrdering.VisibleTasks(
                    _demoPreviewSnapshot.Tasks,
                    _demoPreviewSnapshot.GeneratedDate ?? _referenceNow,
                    disableStandaloneExpiry: true);
            }
            return TaskOrdering.VisibleTasks(
                _snapshot.Tasks,
                _referenceNow,
                _standaloneFirstSeenTerminal,
                standaloneNoticeWindow: TimeSpan.FromSeconds(_standaloneNoticeSeconds),
                disableStandaloneExpiry: UseSnapshotTimestampForExpiry);
        }
    }

    public IReadOnlyList<TaskSnapshot> LiveVisibleTasks
    {
        get
        {
            if (IsDemoLaunchMode)
            {
                return Array.Empty<TaskSnapshot>();
            }
            return TaskOrdering.VisibleTasks(
                _snapshot.Tasks,
                _referenceNow,
                _standaloneFirstSeenTerminal,
                standaloneNoticeWindow: TimeSpan.FromSeconds(_standaloneNoticeSeconds),
                disableStandaloneExpiry: UseSnapshotTimestampForExpiry);
        }
    }

    public int LiveVisibleTasksCount => LiveVisibleTasks.Count;

    public int LiveAttentionCount => TaskOrdering.AttentionCount(LiveVisibleTasks);

    public IReadOnlyList<TaskSnapshot> WaitingUserTasks =>
        VisibleTasks.Where(t => t.Status == EtaBar.Core.TaskStatus.WaitingUser).ToList();

    public IReadOnlyList<TaskSnapshot> NonWaitingTasks =>
        VisibleTasks.Where(t => t.Status != EtaBar.Core.TaskStatus.WaitingUser).ToList();

    public TaskSnapshot? CompactRepresentative => TaskOrdering.CompactRepresentative(VisibleTasks);

    public int AttentionCount => TaskOrdering.AttentionCount(VisibleTasks);

    public int AdditionalTaskCount => Math.Max(0, VisibleTasks.Count - 1);

    public bool IsIdle => VisibleTasks.Count == 0;

    public TaskSnapshot? TransientWaitingBannerTask =>
        _demoPreviewSnapshot is null && _transientAlertTaskId is string id
            ? WaitingUserTasks.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.Ordinal))
            : null;

    public bool ShouldShowFloatingWindow
    {
        get
        {
            if (_isManuallyHidden) return false;
            if (!IsIdle) return true;
            if (TransientWaitingBannerTask is not null) return true;
            return _idleBehavior == IdleBehavior.RestingPill;
        }
    }

    public int? PeakPercent(TaskSnapshot task)
    {
        if (_demoPreviewSnapshot is not null)
        {
            return string.Equals(task.Id, "task-build-cache", StringComparison.Ordinal) ? 68 : null;
        }
        return _peakTracker.PeakPercent(task);
    }

    public bool IsShowingAllSubagents(string taskId) =>
        _expandedAllSubagentTaskIds.Contains(taskId);

    public void ToggleShowAllSubagents(string taskId)
    {
        if (!_expandedAllSubagentTaskIds.Add(taskId))
        {
            _expandedAllSubagentTaskIds.Remove(taskId);
        }
        RaiseAllDerivedChanged();
    }

    public void ApplyLiveSnapshot(EtaSnapshot newSnapshot, DateTimeOffset? now = null)
    {
        ApplySnapshotInternal(newSnapshot, now);
    }

    public void ApplySnapshot(EtaSnapshot newSnapshot, DateTimeOffset? now = null)
    {
        ApplySnapshotInternal(newSnapshot, now);
    }

    private void ApplySnapshotInternal(EtaSnapshot newSnapshot, DateTimeOffset? now)
    {

        var effectiveNow = now ?? (UseSnapshotTimestampForExpiry ? newSnapshot.GeneratedDate : null) ?? DateTimeOffset.UtcNow;
        var wasHiddenWhileIdle = !_isManuallyHidden && IsIdle && _idleBehavior == IdleBehavior.AutoHide;

        _referenceNow = effectiveNow;
        _snapshot = newSnapshot;
        _peakTracker.Ingest(newSnapshot.Tasks);

        if (_expandedAllSubagentTaskIds.Count > 0)
        {
            var presentTaskIds = newSnapshot.Tasks.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
            _expandedAllSubagentTaskIds.IntersectWith(presentTaskIds);
        }

        var currentStandaloneTerminalIds = newSnapshot.Tasks
            .Where(t => t.Status.IsTerminal() && t.SeenByUser is null && t.NeedsAttention)
            .Select(t => t.Id)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var existingKey in _standaloneFirstSeenTerminal.Keys.Where(k => !currentStandaloneTerminalIds.Contains(k)).ToList())
        {
            _standaloneFirstSeenTerminal.Remove(existingKey);
        }
        foreach (var id in currentStandaloneTerminalIds)
        {
            if (!_standaloneFirstSeenTerminal.ContainsKey(id))
            {
                _standaloneFirstSeenTerminal[id] = effectiveNow;
            }
        }

        var newWaitingTasks = newSnapshot.Tasks.Where(t => t.Status == EtaBar.Core.TaskStatus.WaitingUser).ToList();
        var newWaitingIds = newWaitingTasks.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var newlyArrived = newWaitingTasks.FirstOrDefault(t => !_knownWaitingTaskIds.Contains(t.Id));

        _knownWaitingTaskIds.Clear();
        foreach (var id in newWaitingIds)
        {
            _knownWaitingTaskIds.Add(id);
        }

        if (_transientAlertTaskId is not null && !newWaitingIds.Contains(_transientAlertTaskId))
        {
            ClearTransientAlert(notify: false);
        }

        if (newlyArrived is not null &&
            _demoPreviewSnapshot is null &&
            (_presentationMode == HudPresentationMode.Compact || wasHiddenWhileIdle))
        {
            _transientAlertTaskId = newlyArrived.Id;
            _isTransientDropOnly = wasHiddenWhileIdle;
            _settledToCompactFromIdleDrop = false;
            ScheduleTransientAlertClear();
        }

        if (IsIdle && _settledToCompactFromIdleDrop)
        {
            RestorePreferredPresentationAfterIdleDrop();
        }

        ScheduleStandaloneNoticeExpiryIfNeeded();
        ScheduleLiveClockTickIfNeeded();
        RaiseAllDerivedChanged();
    }

    public void TogglePresentationMode()
    {
        ClearTransientAlert(notify: false);
        _settledToCompactFromIdleDrop = false;
        PresentationMode = _presentationMode == HudPresentationMode.Expanded
            ? HudPresentationMode.Compact
            : HudPresentationMode.Expanded;
    }

    public void ExpandFromCompact()
    {
        ClearTransientAlert(notify: false);
        _settledToCompactFromIdleDrop = false;
        _isManuallyHidden = false;
        PresentationMode = HudPresentationMode.Expanded;
    }

    public void CollapseToCompact()
    {
        ClearTransientAlert(notify: false);
        _settledToCompactFromIdleDrop = false;
        PresentationMode = HudPresentationMode.Compact;
    }

    public void ToggleManualVisibility()
    {
        _isManuallyHidden = !_isManuallyHidden;
        if (!_isManuallyHidden && IsIdle && _idleBehavior == IdleBehavior.AutoHide)
        {
            _idleBehavior = IdleBehavior.RestingPill;
            _settings.SetIdleBehavior(_idleBehavior);
        }
        RaiseAllDerivedChanged();
    }

    public void ShowFromTrayOrToggle()
    {
        if (_isManuallyHidden)
        {
            _isManuallyHidden = false;
            if (IsIdle && _idleBehavior == IdleBehavior.AutoHide)
            {
                _idleBehavior = IdleBehavior.RestingPill;
                _settings.SetIdleBehavior(_idleBehavior);
            }
            RaiseAllDerivedChanged();
            return;
        }

        if (IsIdle)
        {
            _idleBehavior = _idleBehavior == IdleBehavior.RestingPill
                ? IdleBehavior.AutoHide
                : IdleBehavior.RestingPill;
            _settings.SetIdleBehavior(_idleBehavior);
            RaiseAllDerivedChanged();
            return;
        }

        TogglePresentationMode();
    }

    public void OpenTask(TaskSnapshot task)
    {
        _ = TaskFocusAction.Open(task, preference: _openTargetPreference);
    }

    public void RequestOpenSettings()
    {
        OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    public void RequestResetPosition()
    {
        _isManuallyHidden = false;
        ResetPositionRequested?.Invoke(this, EventArgs.Empty);
    }

    public void RequestQuit()
    {
        QuitRequested?.Invoke(this, EventArgs.Empty);
    }

    public void ClearTransientAlert(bool notify = true)
    {
        _transientAlertTimer.Stop();
        _transientAlertTaskId = null;
        _isTransientDropOnly = false;
        if (notify)
        {
            RaiseAllDerivedChanged();
        }
    }

    public void StopTimers()
    {
        _transientAlertTimer.Stop();
        _standaloneExpiryTimer.Stop();
        _liveClockTimer.Stop();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopTimers();
        _transientAlertTimer.Tick -= OnTransientAlertTimerTick;
        _standaloneExpiryTimer.Tick -= OnStandaloneExpiryTimerTick;
        _liveClockTimer.Tick -= OnLiveClockTimerTick;
    }

    private void ScheduleTransientAlertClear()
    {
        _transientAlertTimer.Stop();
        if (_transientAlertTaskId is null || _isHovered)
        {
            return;
        }
        _transientAlertTimer.Interval = TransientAlertDuration;
        _transientAlertTimer.Start();
    }

    private void OnTransientAlertTimerTick(object? sender, EventArgs e)
    {
        _transientAlertTimer.Stop();
        if (_isHovered || _transientAlertTaskId is null)
        {
            return;
        }

        var settleToCompact = _isTransientDropOnly;
        _transientAlertTaskId = null;
        _isTransientDropOnly = false;

        if (settleToCompact && !IsIdle)
        {
            _settledToCompactFromIdleDrop = true;
            _suppressPresentationPersistence = true;
            _presentationMode = HudPresentationMode.Compact;
            _suppressPresentationPersistence = false;
        }

        RaiseAllDerivedChanged();
    }

    private void RestorePreferredPresentationAfterIdleDrop()
    {
        _settledToCompactFromIdleDrop = false;
        _suppressPresentationPersistence = true;
        _presentationMode = _preferredPresentationMode;
        _suppressPresentationPersistence = false;
    }

    private void ScheduleStandaloneNoticeExpiryIfNeeded()
    {
        _standaloneExpiryTimer.Stop();
        if (UseSnapshotTimestampForExpiry)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var window = TimeSpan.FromSeconds(_standaloneNoticeSeconds);
        DateTimeOffset? earliest = null;

        foreach (var firstSeen in _standaloneFirstSeenTerminal.Values)
        {
            if ((now - firstSeen) <= window && (earliest is null || firstSeen < earliest))
            {
                earliest = firstSeen;
            }
        }

        if (earliest is not DateTimeOffset earliestFirstSeen)
        {
            return;
        }

        var fireAt = earliestFirstSeen + window + TimeSpan.FromMilliseconds(100);
        var delay = fireAt - now;
        _standaloneExpiryTimer.Interval = delay > TimeSpan.FromMilliseconds(100)
            ? delay
            : TimeSpan.FromMilliseconds(100);
        _standaloneExpiryTimer.Start();
    }

    private void OnStandaloneExpiryTimerTick(object? sender, EventArgs e)
    {
        _standaloneExpiryTimer.Stop();
        _referenceNow = DateTimeOffset.UtcNow;
        if (IsIdle && _settledToCompactFromIdleDrop)
        {
            RestorePreferredPresentationAfterIdleDrop();
        }
        ScheduleStandaloneNoticeExpiryIfNeeded();
        ScheduleLiveClockTickIfNeeded();
        RaiseAllDerivedChanged();
    }

    private void ScheduleLiveClockTickIfNeeded()
    {
        _liveClockTimer.Stop();
        if (UseSnapshotTimestampForExpiry)
        {
            return;
        }

        if (VisibleTasks.Any(t => t.Stalled || t.Status.IsTerminal()))
        {
            _liveClockTimer.Start();
        }
    }

    private void OnLiveClockTimerTick(object? sender, EventArgs e)
    {
        _referenceNow = DateTimeOffset.UtcNow;
        ScheduleLiveClockTickIfNeeded();
        RaiseAllDerivedChanged();
    }

    private void RaiseAllDerivedChanged()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
