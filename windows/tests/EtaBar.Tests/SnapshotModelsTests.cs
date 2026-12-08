using System.Text.Json;
using EtaBar.Core;
using Xunit;
using TaskStatus = EtaBar.Core.TaskStatus;

namespace EtaBar.Tests;

public sealed class SnapshotModelsTests
{
    [Fact]
    public void DecodesFullSchemaVersion1Contract()
    {
        const string json = """
        {
          "schemaVersion": 1,
          "generatedAt": "2026-12-06T08:00:00.000Z",
          "tasks": [
            {
              "id": "task-123",
              "source": "merged",
              "title": "auth-refactor",
              "agent": "antigravity",
              "status": "working",
              "percent": 55,
              "percentSource": "mcp",
              "stage": "Running test suite",
              "eta": {
                "label": "~3-6m",
                "minMinutes": 3,
                "maxMinutes": 6,
                "confidence": "medium",
                "scopeExpanded": false
              },
              "stalled": false,
              "stalledForMs": 0,
              "elapsedMs": 142000,
              "startedAt": "2026-12-06T07:57:38.000Z",
              "updatedAt": "2026-12-06T07:59:50.000Z",
              "needsAttention": false,
              "seenByUser": null,
              "subagents": [
                {
                  "id": "sub-1",
                  "title": "test-runner",
                  "agent": "subagent",
                  "status": "working",
                  "percent": 70,
                  "etaLabel": "~1-3m",
                  "startedAt": "2026-12-06T07:58:00.000Z",
                  "updatedAt": "2026-12-06T07:59:48.000Z"
                }
              ],
              "planSteps": [
                {
                  "id": "step-1",
                  "text": "Run unit tests",
                  "status": "in_progress",
                  "durationMs": 42000
                }
              ],
              "cwd": "/workspace/auth-service",
              "threadId": "thread-abc"
            },
            {
              "id": "task-stalled",
              "source": "t3",
              "title": "run-e2e-suite",
              "agent": "codex",
              "status": "working",
              "percent": null,
              "percentSource": "none",
              "stage": null,
              "eta": {
                "label": "stalled",
                "minMinutes": null,
                "maxMinutes": null,
                "confidence": "stalled",
                "scopeExpanded": true
              },
              "stalled": true,
              "stalledForMs": 245000,
              "elapsedMs": 400000,
              "startedAt": "2026-12-06T07:53:20.000Z",
              "updatedAt": "2026-12-06T07:55:55.000Z",
              "needsAttention": true,
              "seenByUser": false,
              "subagents": [],
              "planSteps": [],
              "cwd": null,
              "threadId": "thread-def"
            }
          ]
        }
        """;

        var snapshot = SnapshotWatchClient.DecodeSnapshot(json);
        Assert.Equal(1, snapshot.SchemaVersion);
        Assert.Equal(2, snapshot.Tasks.Count);

        var first = snapshot.Tasks[0];
        Assert.Equal("task-123", first.Id);
        Assert.Equal(TaskSource.Merged, first.Source);
        Assert.Equal(TaskStatus.Working, first.Status);
        Assert.Equal(55, first.Percent);
        Assert.Equal(PercentSource.Mcp, first.PercentSource);
        Assert.Equal("~3-6m", first.Eta.Label);
        Assert.Equal(3, first.Eta.MinMinutes);
        Assert.Equal(6, first.Eta.MaxMinutes);
        Assert.Equal(EtaConfidence.Medium, first.Eta.Confidence);
        Assert.False(first.Eta.ScopeExpanded);
        Assert.Null(first.SeenByUser);
        Assert.Single(first.Subagents);
        Assert.Equal("70%", first.Subagents[0].RightReadout);
        Assert.Single(first.PlanSteps);
        Assert.Equal("/workspace/auth-service", first.Cwd);
        Assert.Equal("thread-abc", first.ThreadId);

        var second = snapshot.Tasks[1];
        Assert.True(second.Stalled);
        Assert.Equal(245_000, second.StalledForMs);
        Assert.Equal("Stalled 4m", second.StalledReadout);
        Assert.Equal("Stalled 4m", second.CompactReadout);
        Assert.True(second.Eta.ScopeExpanded);
        Assert.False(second.SeenByUser);
        Assert.True(second.NeedsAttention);
    }

    [Theory]
    [InlineData("working", TaskStatus.Working)]
    [InlineData("waiting_user", TaskStatus.WaitingUser)]
    [InlineData("waiting_background", TaskStatus.WaitingBackground)]
    [InlineData("done", TaskStatus.Done)]
    [InlineData("failed", TaskStatus.Failed)]
    [InlineData("interrupted", TaskStatus.Interrupted)]
    public void DecodesAllSixTaskStatuses(string raw, TaskStatus expected)
    {
        var decoded = JsonSerializer.Deserialize<TaskStatus>($"\"{raw}\"", SnapshotJsonOptions.Default);
        Assert.Equal(expected, decoded);
    }

    [Fact]
    public void DecodesFractionalPercentsRejectsUnsupportedSchemaAndAdvancesStall()
    {
        const string json = """
        {
          "schemaVersion": 1,
          "generatedAt": "2026-12-06T08:00:00.000Z",
          "tasks": [
            {
              "id": "task-frac",
              "source": "mcp",
              "title": "chunk-upload",
              "agent": "codex",
              "status": "working",
              "percent": 33.5,
              "percentSource": "mcp",
              "stage": "Uploading",
              "eta": {
                "label": "stalled",
                "minMinutes": null,
                "maxMinutes": null,
                "confidence": "stalled",
                "scopeExpanded": false
              },
              "stalled": true,
              "stalledForMs": 180000,
              "elapsedMs": 240000,
              "startedAt": "2026-12-06T07:56:00.000Z",
              "updatedAt": "2026-12-06T07:57:00.000Z",
              "needsAttention": true,
              "seenByUser": null,
              "subagents": [
                {
                  "id": "sub-frac",
                  "title": "worker-1",
                  "agent": "subagent",
                  "status": "working",
                  "percent": 66.6
                }
              ],
              "planSteps": []
            }
          ]
        }
        """;

        var snapshot = SnapshotWatchClient.DecodeSnapshot(json);
        var task = Assert.Single(snapshot.Tasks);
        Assert.Equal(33.5, task.Percent);
        Assert.Equal(34, task.ClampedPercent);
        Assert.Equal(67, task.Subagents[0].ClampedPercent);
        Assert.Equal("67%", task.Subagents[0].RightReadout);

        var generatedAt = Assert.NotNull(snapshot.GeneratedDate);
        Assert.Equal("Stalled 3m", task.GetStalledReadout(generatedAt, generatedAt));
        var twoMinutesLater = generatedAt.AddMinutes(2);
        Assert.Equal("Stalled 5m", task.GetStalledReadout(twoMinutesLater, generatedAt));
        Assert.Equal("Stalled 5m", task.GetCompactReadout(twoMinutesLater, generatedAt));

        var oneHourLater = generatedAt.AddMinutes(57);
        Assert.Equal("Stalled 1h", task.GetStalledReadout(oneHourLater, generatedAt));
        var twoHoursFifteenLater = generatedAt.AddMinutes(132);
        Assert.Equal("Stalled 2h15m", task.GetStalledReadout(twoHoursFifteenLater, generatedAt));
        Assert.Equal("Stalled 2h15m", task.GetCompactReadout(twoHoursFifteenLater, generatedAt));

        const string unsupported = """{ "schemaVersion": 2, "generatedAt": "2026-12-06T08:00:00.000Z", "tasks": [] }""";
        var ex = Assert.Throws<UnsupportedSchemaVersionException>(() => SnapshotWatchClient.DecodeSnapshot(unsupported));
        Assert.Equal(2, ex.SchemaVersion);
    }

    [Fact]
    public void FormatsRelativeAgeLabelsCleanly()
    {
        var now = DemoFixtures.ReferenceNowDate;
        var task = new TaskSnapshot
        {
            Id = "age-1",
            Title = "lint-api",
            Status = TaskStatus.Done,
            UpdatedAt = SnapshotDateParser.FormatIso8601(now.AddSeconds(-12))
        };
        Assert.Equal("12s ago", task.GetRelativeAgeLabel(now));
    }
}
