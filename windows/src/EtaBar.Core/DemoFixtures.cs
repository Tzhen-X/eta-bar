namespace EtaBar.Core;

/// <summary>
/// Deterministic open-source-safe <c>schemaVersion: 1</c> fixtures for <c>--demo</c> mode,
/// unit tests, and offscreen PNG QA captures.
/// </summary>
public static class DemoFixtures
{
    public const string ReferenceNowIso = "2026-12-06T10:42:00.000Z";
    public static readonly DateTimeOffset ReferenceNowDate =
        SnapshotDateParser.ParseIso8601(ReferenceNowIso) ?? DateTimeOffset.UtcNow;

    /// <summary>
    /// Primary showcase matching <c>docs/concepts/concept-a-floating-hud.png</c>:
    /// <c>waiting_user</c> + <c>working</c> with 2 subagents + <c>scopeExpanded</c> + <c>stalled</c>.
    /// </summary>
    public static EtaSnapshot PrimaryShowcase()
    {
        return new EtaSnapshot
        {
            SchemaVersion = 1,
            GeneratedAt = ReferenceNowIso,
            Tasks = new[]
            {
                new TaskSnapshot
                {
                    Id = "task-waiting-sqlite",
                    Source = TaskSource.T3,
                    Title = "fix-sqlite-lock",
                    Agent = "codex",
                    Status = TaskStatus.WaitingUser,
                    Percent = 60,
                    PercentSource = PercentSource.Mcp,
                    Stage = "Needs shell approval",
                    Eta = new EtaEstimate
                    {
                        Label = "waiting",
                        Confidence = EtaConfidence.Indeterminate,
                        ScopeExpanded = false
                    },
                    Stalled = false,
                    StalledForMs = 0,
                    ElapsedMs = 185_000,
                    StartedAt = "2026-12-06T10:38:55.000Z",
                    UpdatedAt = "2026-12-06T10:41:50.000Z",
                    NeedsAttention = true,
                    SeenByUser = null,
                    ThreadId = "thread-sqlite-lock"
                },
                new TaskSnapshot
                {
                    Id = "task-auth-refactor",
                    Source = TaskSource.Merged,
                    Title = "auth-refactor",
                    Agent = "antigravity",
                    Status = TaskStatus.Working,
                    Percent = 55,
                    PercentSource = PercentSource.Mcp,
                    Stage = "Running unit tests",
                    Eta = new EtaEstimate
                    {
                        Label = "~3-6m",
                        MinMinutes = 3,
                        MaxMinutes = 6,
                        Confidence = EtaConfidence.Medium,
                        ScopeExpanded = false
                    },
                    Stalled = false,
                    StalledForMs = 0,
                    ElapsedMs = 240_000,
                    StartedAt = "2026-12-06T10:38:00.000Z",
                    UpdatedAt = "2026-12-06T10:41:56.000Z",
                    NeedsAttention = false,
                    SeenByUser = null,
                    Subagents = new[]
                    {
                        new SubagentSnapshot
                        {
                            Id = "sub-test-runner",
                            Title = "test-runner",
                            Agent = "subagent",
                            Status = TaskStatus.Working,
                            Percent = 70,
                            EtaLabel = "~1-3m",
                            StartedAt = "2026-12-06T10:39:10.000Z",
                            UpdatedAt = "2026-12-06T10:41:54.000Z"
                        },
                        new SubagentSnapshot
                        {
                            Id = "sub-type-check",
                            Title = "type-check",
                            Agent = "subagent",
                            Status = TaskStatus.Working,
                            Percent = 40,
                            EtaLabel = "~3-6m",
                            StartedAt = "2026-12-06T10:39:40.000Z",
                            UpdatedAt = "2026-12-06T10:41:52.000Z"
                        }
                    },
                    ThreadId = "thread-auth-refactor"
                },
                new TaskSnapshot
                {
                    Id = "task-build-cache",
                    Source = TaskSource.Mcp,
                    Title = "build-cache",
                    Agent = "antigravity",
                    Status = TaskStatus.Working,
                    Percent = 45,
                    PercentSource = PercentSource.Mcp,
                    Stage = "Rebuilding lockfile graph",
                    Eta = new EtaEstimate
                    {
                        Label = "~6-10m",
                        MinMinutes = 6,
                        MaxMinutes = 10,
                        Confidence = EtaConfidence.Medium,
                        ScopeExpanded = true
                    },
                    Stalled = false,
                    StalledForMs = 0,
                    ElapsedMs = 310_000,
                    StartedAt = "2026-12-06T10:36:50.000Z",
                    UpdatedAt = "2026-12-06T10:41:48.000Z",
                    NeedsAttention = false,
                    SeenByUser = null,
                    ThreadId = "thread-build-cache"
                },
                new TaskSnapshot
                {
                    Id = "task-run-e2e",
                    Source = TaskSource.Mcp,
                    Title = "run-e2e-suite",
                    Agent = "codex",
                    Status = TaskStatus.Working,
                    Percent = 62,
                    PercentSource = PercentSource.Mcp,
                    Stage = "Waiting for browser worker",
                    Eta = new EtaEstimate
                    {
                        Label = "stalled",
                        Confidence = EtaConfidence.Stalled,
                        ScopeExpanded = false
                    },
                    Stalled = true,
                    StalledForMs = 245_000,
                    ElapsedMs = 490_000,
                    StartedAt = "2026-12-06T10:33:50.000Z",
                    UpdatedAt = "2026-12-06T10:37:55.000Z",
                    NeedsAttention = true,
                    SeenByUser = null,
                    ThreadId = "thread-e2e-suite"
                }
            }
        };
    }

    /// <summary>
    /// Working-only showcase (ideal for checking calm compact pill without red alert badge).
    /// </summary>
    public static EtaSnapshot WorkingOnly()
    {
        var baseSnap = PrimaryShowcase();
        var workingTasks = baseSnap.Tasks
            .Where(t => t.Status == TaskStatus.Working && !t.Stalled)
            .ToList();

        workingTasks.Add(new TaskSnapshot
        {
            Id = "task-docs-sync",
            Source = TaskSource.Mcp,
            Title = "docs-sync",
            Agent = "antigravity",
            Status = TaskStatus.WaitingBackground,
            Percent = 80,
            PercentSource = PercentSource.Mcp,
            Stage = "Waiting on subagents",
            Eta = new EtaEstimate
            {
                Label = "waiting",
                Confidence = EtaConfidence.Indeterminate,
                ScopeExpanded = false
            },
            Stalled = false,
            StalledForMs = 0,
            ElapsedMs = 95_000,
            StartedAt = "2026-12-06T10:40:25.000Z",
            UpdatedAt = "2026-12-06T10:41:55.000Z",
            NeedsAttention = false,
            SeenByUser = null
        });

        return new EtaSnapshot
        {
            SchemaVersion = 1,
            GeneratedAt = baseSnap.GeneratedAt,
            Tasks = workingTasks
        };
    }

    /// <summary>
    /// Terminal notices showcase: unviewed <c>failed</c> + active task + two back-to-back unviewed <c>done</c> items (<c>lint-api</c>, <c>build-docs</c>).
    /// </summary>
    public static EtaSnapshot TerminalNotices()
    {
        return new EtaSnapshot
        {
            SchemaVersion = 1,
            GeneratedAt = ReferenceNowIso,
            Tasks = new[]
            {
                new TaskSnapshot
                {
                    Id = "task-migrate-failed",
                    Source = TaskSource.T3,
                    Title = "migrate-schema",
                    Agent = "codex",
                    Status = TaskStatus.Failed,
                    Percent = 78,
                    PercentSource = PercentSource.Mcp,
                    Stage = "Migration checksum mismatch",
                    Eta = new EtaEstimate { Label = "done", Confidence = EtaConfidence.Indeterminate },
                    ElapsedMs = 140_000,
                    StartedAt = "2026-12-06T10:39:32.000Z",
                    UpdatedAt = "2026-12-06T10:41:52.000Z",
                    NeedsAttention = true,
                    SeenByUser = false,
                    ThreadId = "thread-migrate-schema"
                },
                new TaskSnapshot
                {
                    Id = "task-auth-active",
                    Source = TaskSource.Merged,
                    Title = "auth-refactor",
                    Agent = "antigravity",
                    Status = TaskStatus.Working,
                    Percent = 55,
                    PercentSource = PercentSource.Mcp,
                    Stage = "Running unit tests",
                    Eta = new EtaEstimate
                    {
                        Label = "~3-6m",
                        MinMinutes = 3,
                        MaxMinutes = 6,
                        Confidence = EtaConfidence.Medium
                    },
                    ElapsedMs = 210_000,
                    StartedAt = "2026-12-06T10:38:30.000Z",
                    UpdatedAt = "2026-12-06T10:41:57.000Z",
                    NeedsAttention = false,
                    SeenByUser = null,
                    ThreadId = "thread-auth-refactor"
                },
                new TaskSnapshot
                {
                    Id = "task-lint-done",
                    Source = TaskSource.T3,
                    Title = "lint-api",
                    Agent = "antigravity",
                    Status = TaskStatus.Done,
                    Percent = 100,
                    PercentSource = PercentSource.Mcp,
                    Stage = "Completed",
                    Eta = new EtaEstimate { Label = "done", Confidence = EtaConfidence.Indeterminate },
                    ElapsedMs = 68_000,
                    StartedAt = "2026-12-06T10:40:40.000Z",
                    UpdatedAt = "2026-12-06T10:41:48.000Z",
                    NeedsAttention = true,
                    SeenByUser = false,
                    ThreadId = "thread-lint-api"
                },
                new TaskSnapshot
                {
                    Id = "task-docs-done",
                    Source = TaskSource.Mcp,
                    Title = "build-docs",
                    Agent = "codex",
                    Status = TaskStatus.Done,
                    Percent = 100,
                    PercentSource = PercentSource.Mcp,
                    Stage = "Completed",
                    Eta = new EtaEstimate { Label = "done", Confidence = EtaConfidence.Indeterminate },
                    ElapsedMs = 42_000,
                    StartedAt = "2026-12-06T10:40:53.000Z",
                    UpdatedAt = "2026-12-06T10:41:35.000Z",
                    NeedsAttention = true,
                    SeenByUser = false,
                    ThreadId = "thread-build-docs"
                }
            }
        };
    }

    public static EtaSnapshot Snapshot(DemoScenario scenario)
    {
        return scenario switch
        {
            DemoScenario.Default or DemoScenario.CompactAlert => PrimaryShowcase(),
            DemoScenario.DoneNotice => TerminalNotices(),
            DemoScenario.FailedNotice => new EtaSnapshot
            {
                SchemaVersion = 1,
                GeneratedAt = ReferenceNowIso,
                Tasks = TerminalNotices().Tasks.Where(t => t.Status != TaskStatus.Done).ToList()
            },
            DemoScenario.Idle => new EtaSnapshot
            {
                SchemaVersion = 1,
                GeneratedAt = ReferenceNowIso,
                Tasks = Array.Empty<TaskSnapshot>()
            },
            _ => PrimaryShowcase()
        };
    }

    /// <summary>
    /// Re-timestamps <see cref="PrimaryShowcase"/> relative to <paramref name="now"/> so interactive
    /// Settings Demo Preview displays crisp <c>Stalled 4m</c> / <c>停滞 4m</c> durations regardless of wall clock time.
    /// </summary>
    public static EtaSnapshot LivePreview(DateTimeOffset? now = null)
    {
        var effectiveNow = now ?? DateTimeOffset.UtcNow;
        var baseSnap = PrimaryShowcase();
        var delta = effectiveNow - ReferenceNowDate;

        var shiftedTasks = baseSnap.Tasks.Select(task =>
        {
            var shiftedSubagents = task.Subagents.Select(sub => sub with
            {
                StartedAt = ShiftIso(sub.StartedAt, delta),
                UpdatedAt = ShiftIso(sub.UpdatedAt, delta)
            }).ToList();

            return task with
            {
                StartedAt = ShiftIso(task.StartedAt, delta) ?? task.StartedAt,
                UpdatedAt = ShiftIso(task.UpdatedAt, delta) ?? task.UpdatedAt,
                Subagents = shiftedSubagents
            };
        }).ToList();

        return new EtaSnapshot
        {
            SchemaVersion = baseSnap.SchemaVersion,
            GeneratedAt = SnapshotDateParser.FormatIso8601(effectiveNow),
            Tasks = shiftedTasks
        };
    }

    private static string? ShiftIso(string? raw, TimeSpan delta)
    {
        if (raw is null || SnapshotDateParser.ParseIso8601(raw) is not DateTimeOffset parsed)
        {
            return raw;
        }
        return SnapshotDateParser.FormatIso8601(parsed + delta);
    }
}
