import assert from "node:assert/strict";
import test from "node:test";
import {
  DEFAULT_STALL_THRESHOLD_MS,
  evaluateTaskEta,
  snapMinutesToBand,
} from "../src/eta-engine.mjs";

const T0 = Date.parse("2026-12-06T08:00:00.000Z");

test("snapMinutesToBand maps all coarse ETA bands accurately", () => {
  assert.deepEqual(snapMinutesToBand(0.4), {
    label: "<1m",
    minMinutes: 0,
    maxMinutes: 1,
  });
  assert.deepEqual(snapMinutesToBand(1), {
    label: "~1-3m",
    minMinutes: 1,
    maxMinutes: 3,
  });
  assert.deepEqual(snapMinutesToBand(2.9), {
    label: "~1-3m",
    minMinutes: 1,
    maxMinutes: 3,
  });
  assert.deepEqual(snapMinutesToBand(3), {
    label: "~3-6m",
    minMinutes: 3,
    maxMinutes: 6,
  });
  assert.deepEqual(snapMinutesToBand(6), {
    label: "~6-10m",
    minMinutes: 6,
    maxMinutes: 10,
  });
  assert.deepEqual(snapMinutesToBand(10), {
    label: "~10-20m",
    minMinutes: 10,
    maxMinutes: 20,
  });
  assert.deepEqual(snapMinutesToBand(20), {
    label: "~20-40m",
    minMinutes: 20,
    maxMinutes: 40,
  });
  assert.deepEqual(snapMinutesToBand(45), {
    label: "~40-60m",
    minMinutes: 40,
    maxMinutes: 60,
  });
  assert.deepEqual(snapMinutesToBand(90), {
    label: "~1-2h",
    minMinutes: 60,
    maxMinutes: 120,
  });
  assert.deepEqual(snapMinutesToBand(180), {
    label: "~2-4h",
    minMinutes: 120,
    maxMinutes: 240,
  });
  assert.deepEqual(snapMinutesToBand(360), {
    label: "~4-8h",
    minMinutes: 240,
    maxMinutes: 480,
  });
  assert.deepEqual(snapMinutesToBand(600), {
    label: "~8-12h",
    minMinutes: 480,
    maxMinutes: 720,
  });
  assert.deepEqual(snapMinutesToBand(900), {
    label: "~12h+",
    minMinutes: 720,
    maxMinutes: null,
  });
});

test("evaluateTaskEta extrapolates multi-hour velocity, elapsed ratio, and plan elapsed floor", () => {
  // 20% in 100m -> 80% remaining = 400m -> ~4-8h
  const longVelocity = evaluateTaskEta(
    {
      id: "task-long-vel",
      status: "working",
      percent: 40,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 100 * 60_000).toISOString(),
      samples: [
        {
          timestamp: new Date(T0).toISOString(),
          percent: 20,
          stage: "Batch sweep",
          status: "working",
        },
        {
          timestamp: new Date(T0 + 100 * 60_000).toISOString(),
          percent: 40,
          stage: "Batch sweep",
          status: "working",
        },
      ],
    },
    { nowMs: T0 + 101 * 60_000 },
  );
  assert.equal(longVelocity.eta.label, "~4-8h");
  assert.equal(longVelocity.eta.minMinutes, 240);
  assert.equal(longVelocity.eta.maxMinutes, 480);

  // Elapsed-ratio fallback past 3h cap: 20% complete after 150m -> 600m remaining -> ~8-12h
  const longElapsedRatio = evaluateTaskEta(
    {
      id: "task-long-ratio",
      status: "working",
      percent: 20,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 150 * 60_000).toISOString(),
    },
    { nowMs: T0 + 150 * 60_000 },
  );
  assert.equal(longElapsedRatio.eta.label, "~8-12h");

  // Very long single-step/overnight run caps at MAX_EXTRAPOLATED_MINUTES (24h) -> ~12h+
  const overnightRatio = evaluateTaskEta(
    {
      id: "task-overnight",
      status: "working",
      percent: 10,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 180 * 60_000).toISOString(),
    },
    { nowMs: T0 + 180 * 60_000 },
  );
  assert.equal(overnightRatio.eta.label, "~12h+");
  assert.equal(overnightRatio.eta.minMinutes, 720);
  assert.equal(overnightRatio.eta.maxMinutes, null);

  // Quick early completed step + 3h elapsed active step -> elapsedFloorMs = 180m * (2/2) = 180m -> ~2-4h
  const planElapsedFloor = evaluateTaskEta(
    {
      id: "task-plan-floor",
      source: "t3",
      status: "working",
      percent: null,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 180 * 60_000).toISOString(),
      planSteps: [
        { id: "1", text: "Setup", status: "completed", durationMs: 30_000 },
        { id: "2", text: "Deep simulation", status: "in_progress", durationMs: null },
        { id: "3", text: "Verify", status: "pending", durationMs: null },
      ],
    },
    { nowMs: T0 + 180 * 60_000 },
  );
  assert.equal(planElapsedFloor.eta.label, "~2-4h");
  assert.equal(planElapsedFloor.eta.minMinutes, 120);
  assert.equal(planElapsedFloor.eta.maxMinutes, 240);
});

test("evaluateTaskEta decays explicit eta_minutes gently and extrapolates velocity", () => {
  const result = evaluateTaskEta(
    {
      id: "task-1",
      title: "auth-refactor",
      status: "working",
      percent: 50,
      etaMinutes: 5,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 120_000).toISOString(),
      samples: [
        {
          timestamp: new Date(T0).toISOString(),
          percent: 10,
          etaMinutes: 9,
          stage: "Planning",
          status: "working",
        },
        {
          timestamp: new Date(T0 + 120_000).toISOString(),
          percent: 50,
          etaMinutes: 5,
          stage: "Implementing",
          status: "working",
        },
      ],
    },
    { nowMs: T0 + 180_000 },
  );

  // 1 minute elapsed since etaMinutes=5 report => decayed explicit = 4.25m, velocity = 2.5m => ~3-6m
  assert.equal(result.percent, 50);
  assert.equal(result.percentSource, "mcp");
  assert.equal(result.eta.label, "~3-6m");
  assert.equal(result.eta.minMinutes, 3);
  assert.equal(result.eta.maxMinutes, 6);
  assert.equal(result.eta.confidence, "medium");
  assert.equal(result.eta.scopeExpanded, false);
  assert.equal(result.stalled, false);
});

test("evaluateTaskEta detects velocity-only ETA when eta_minutes is absent", () => {
  const result = evaluateTaskEta(
    {
      id: "task-vel",
      status: "working",
      percent: 40,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 60_000).toISOString(),
      samples: [
        {
          timestamp: new Date(T0).toISOString(),
          percent: 20,
          stage: "Build",
          status: "working",
        },
        {
          timestamp: new Date(T0 + 60_000).toISOString(),
          percent: 40,
          stage: "Test",
          status: "working",
        },
      ],
    },
    { nowMs: T0 + 70_000 },
  );

  // 20% per minute => 60% remaining = 3.0m => ~3-6m
  assert.equal(result.eta.label, "~3-6m");
  assert.equal(result.eta.confidence, "medium");
});

test("evaluateTaskEta detects scopeExpanded when percent drops below an earlier peak", () => {
  const result = evaluateTaskEta(
    {
      id: "task-scope",
      status: "working",
      percent: 40,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 120_000).toISOString(),
      samples: [
        {
          timestamp: new Date(T0).toISOString(),
          percent: 30,
          stage: "Draft",
          status: "working",
        },
        {
          timestamp: new Date(T0 + 60_000).toISOString(),
          percent: 65,
          stage: "Test",
          status: "working",
        },
        {
          timestamp: new Date(T0 + 120_000).toISOString(),
          percent: 40,
          stage: "Fixing edge cases",
          status: "working",
        },
      ],
    },
    { nowMs: T0 + 125_000 },
  );

  assert.equal(result.eta.scopeExpanded, true);
  assert.equal(result.stalled, false);
  // Immediately after drop, old pre-drop velocity is discarded, falls back to elapsed ratio -> ~3-6m
  assert.equal(result.eta.label, "~3-6m");
});

test("evaluateTaskEta detects stall when working task makes zero forward progress >= 180000ms", () => {
  const belowThreshold = evaluateTaskEta(
    {
      id: "task-stall",
      status: "working",
      percent: 45,
      stage: "Running tests",
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 120_000).toISOString(),
      samples: [
        {
          timestamp: new Date(T0).toISOString(),
          percent: 45,
          stage: "Running tests",
          status: "working",
        },
        {
          timestamp: new Date(T0 + 120_000).toISOString(),
          percent: 45,
          stage: "Running tests",
          status: "working",
        },
      ],
    },
    { nowMs: T0 + DEFAULT_STALL_THRESHOLD_MS - 1 },
  );

  assert.equal(belowThreshold.stalled, false);
  assert.equal(belowThreshold.stalledForMs, DEFAULT_STALL_THRESHOLD_MS - 1);

  const atThreshold = evaluateTaskEta(
    {
      id: "task-stall",
      status: "working",
      percent: 45,
      stage: "Running tests",
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 120_000).toISOString(),
      samples: [
        {
          timestamp: new Date(T0).toISOString(),
          percent: 45,
          stage: "Running tests",
          status: "working",
        },
        {
          timestamp: new Date(T0 + 120_000).toISOString(),
          percent: 45,
          stage: "Running tests",
          status: "working",
        },
      ],
    },
    { nowMs: T0 + DEFAULT_STALL_THRESHOLD_MS },
  );

  assert.equal(atThreshold.stalled, true);
  assert.equal(atThreshold.stalledForMs, DEFAULT_STALL_THRESHOLD_MS);
  assert.equal(atThreshold.needsAttention, true);
  assert.equal(atThreshold.eta.label, "stalled");
  assert.equal(atThreshold.eta.confidence, "stalled");
});

test("evaluateTaskEta falls back to planSteps when explicit MCP percent is missing", () => {
  const result = evaluateTaskEta(
    {
      id: "t3-thread-1",
      source: "t3",
      status: "working",
      percent: null,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 60_000).toISOString(),
      planSteps: [
        { id: "1", text: "Read docs", status: "completed", durationMs: 60_000 },
        { id: "2", text: "Write code", status: "completed", durationMs: 60_000 },
        { id: "3", text: "Write tests", status: "in_progress", durationMs: null },
        { id: "4", text: "Review", status: "pending", durationMs: null },
      ],
    },
    { nowMs: T0 + 90_000 },
  );

  assert.equal(result.percent, 50);
  assert.equal(result.percentSource, "plan");
  // Avg step duration 1m * 2 remaining steps = 2m -> ~1-3m
  assert.equal(result.eta.label, "~1-3m");
  assert.equal(result.eta.confidence, "low");
});

test("evaluateTaskEta handles waiting and terminal states accurately", () => {
  const waitingUser = evaluateTaskEta(
    {
      id: "w-user",
      status: "waiting_user",
      percent: 70,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0).toISOString(),
    },
    { nowMs: T0 + 600_000 },
  );
  assert.equal(waitingUser.eta.label, "waiting");
  assert.equal(waitingUser.needsAttention, true);
  assert.equal(waitingUser.stalled, false);
  assert.equal(waitingUser.stalledForMs, 0);

  const waitingBg = evaluateTaskEta(
    {
      id: "w-bg",
      status: "waiting_background",
      percent: 70,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0).toISOString(),
    },
    { nowMs: T0 + 600_000 },
  );
  assert.equal(waitingBg.eta.label, "waiting");
  assert.equal(waitingBg.needsAttention, false);
  assert.equal(waitingBg.stalled, false);

  const recentDone = evaluateTaskEta(
    {
      id: "done-recent",
      status: "done",
      percent: 100,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 60_000).toISOString(),
    },
    { nowMs: T0 + 120_000 },
  );
  assert.equal(recentDone.eta.label, "done");
  assert.equal(recentDone.needsAttention, true);

  const oldFailed = evaluateTaskEta(
    {
      id: "failed-old",
      status: "failed",
      percent: 60,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 60_000).toISOString(),
    },
    { nowMs: T0 + 600_000 },
  );
  assert.equal(oldFailed.eta.label, "done");
  assert.equal(oldFailed.status, "failed");
  assert.equal(oldFailed.needsAttention, false);

  const interrupted = evaluateTaskEta(
    {
      id: "interrupted",
      status: "interrupted",
      percent: 30,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 60_000).toISOString(),
    },
    { nowMs: T0 + 70_000 },
  );
  assert.equal(interrupted.eta.label, "done");
  assert.equal(interrupted.status, "interrupted");
  assert.equal(interrupted.needsAttention, true);
  assert.equal(interrupted.seenByUser, null);
});

test("evaluateTaskEta computes needsAttention from seenByUser and standalone expiry", () => {
  const seenDone = evaluateTaskEta(
    {
      id: "seen-done",
      status: "done",
      percent: 100,
      seenByUser: true,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 60_000).toISOString(),
    },
    { nowMs: T0 + 65_000 },
  );
  assert.equal(seenDone.seenByUser, true);
  assert.equal(seenDone.needsAttention, false);

  const unseenFailed = evaluateTaskEta(
    {
      id: "unseen-failed",
      status: "failed",
      percent: 80,
      seenByUser: false,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 60_000).toISOString(),
    },
    { nowMs: T0 + 600_000 },
  );
  assert.equal(unseenFailed.seenByUser, false);
  assert.equal(unseenFailed.needsAttention, true);

  const mcpExpiredDone = evaluateTaskEta(
    {
      id: "mcp-expired",
      status: "done",
      percent: 100,
      seenByUser: null,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 60_000).toISOString(),
    },
    { nowMs: T0 + 500_000 },
  );
  assert.equal(mcpExpiredDone.seenByUser, null);
  assert.equal(mcpExpiredDone.needsAttention, false);

  const mcpAckedDone = evaluateTaskEta(
    {
      id: "mcp-acked",
      status: "done",
      percent: 100,
      acknowledged: true,
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 60_000).toISOString(),
    },
    { nowMs: T0 + 65_000 },
  );
  assert.equal(mcpAckedDone.seenByUser, null);
  assert.equal(mcpAckedDone.needsAttention, false);
});

test("M7 & M8: evaluateTaskEta guards out-of-range timestamps and strips ANSI/control chars from display fields", () => {
  const result = evaluateTaskEta(
    {
      id: "extreme-ts-and-ctrl",
      title: "Build\n\r\t\x1b[31mApp\x1b[0m\x00\x7f",
      stage: "\x1b]0;hidden\x07Step\n\tOne\r!",
      agent: "codex\x1b[33m\n",
      status: "working",
      percent: 45,
      startedAt: 1e20,
      updatedAt: -1e20,
      lastProgressAt: 9e15,
      cwd: "/tmp/keep raw cwd",
      threadId: "thread-raw-id",
      samples: [
        { timestamp: 1e20, percent: 10, stage: "Bad ts", status: "working" },
        { timestamp: T0, percent: 45, stage: "Good\n\tStage", status: "working" },
      ],
      planSteps: [
        { id: "1", text: "Plan\r\n\t\x1b[32mStep\x1b[0m", status: "in_progress" },
      ],
      subagents: [
        { id: "sub-1", title: "Sub\n\t\x1b[34mAgent\x1b[0m", agent: "codex\x07", status: "working" },
      ],
    },
    { nowMs: T0 + 30_000 },
  );

  assert.equal(result.startedAt, new Date(T0).toISOString());
  assert.equal(result.updatedAt, new Date(T0).toISOString());
  assert.equal(result.title, "Build App");
  assert.equal(result.stage, "Step One !");
  assert.equal(result.agent, "codex");
  assert.equal(result.planSteps[0].text, "Plan Step");
  assert.equal(result.subagents[0].title, "Sub Agent");
  assert.equal(result.subagents[0].agent, "codex");
  assert.equal(result.cwd, "/tmp/keep raw cwd");
  assert.equal(result.threadId, "thread-raw-id");
});

test("evaluateTaskEta sorts subagents by urgency (waiting_user > working > waiting_background > failed > done) then recency", () => {
  const result = evaluateTaskEta(
    {
      id: "task-many-subagents",
      title: "Swarm research",
      status: "working",
      startedAt: new Date(T0).toISOString(),
      updatedAt: new Date(T0 + 60_000).toISOString(),
      subagents: [
        { id: "s-done-old", title: "Done old", status: "done", updatedAt: new Date(T0 + 10_000).toISOString() },
        { id: "s-done-new", title: "Done new", status: "done", updatedAt: new Date(T0 + 50_000).toISOString() },
        { id: "s-failed", title: "Failed", status: "failed", updatedAt: new Date(T0 + 20_000).toISOString() },
        { id: "s-working-old", title: "Working old", status: "working", updatedAt: new Date(T0 + 15_000).toISOString() },
        { id: "s-working-new", title: "Working new", status: "working", updatedAt: new Date(T0 + 55_000).toISOString() },
        { id: "s-bg", title: "Waiting bg", status: "waiting_background", updatedAt: new Date(T0 + 30_000).toISOString() },
        { id: "s-wait-user", title: "Waiting user", status: "waiting_user", updatedAt: new Date(T0 + 5_000).toISOString() },
      ],
    },
    { nowMs: T0 + 60_000 },
  );

  assert.deepEqual(
    result.subagents.map((s) => s.id),
    [
      "s-wait-user",
      "s-working-new",
      "s-working-old",
      "s-bg",
      "s-failed",
      "s-done-new",
      "s-done-old",
    ],
  );
});
