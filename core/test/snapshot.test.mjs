import assert from "node:assert/strict";
import { execFileSync, spawn } from "node:child_process";
import {
  mkdirSync,
  mkdtempSync,
  readFileSync,
  rmSync,
  symlinkSync,
  writeFileSync,
} from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { PassThrough } from "node:stream";
import test from "node:test";
import { fileURLToPath } from "node:url";
import { runCli } from "../src/cli.mjs";
import { buildSnapshot, formatSnapshotSummary } from "../src/snapshot.mjs";
import { upsertTaskProgress } from "../src/store.mjs";
import { supportsReadOnlySqlite } from "../src/t3-adapter.mjs";

const __dirname = dirname(fileURLToPath(import.meta.url));
const REPO_ROOT = resolve(__dirname, "../..");
const CLI_PATH = resolve(__dirname, "../src/cli.mjs");

async function loadDatabaseSync() {
  if (!supportsReadOnlySqlite()) return null;
  try {
    const mod = await import("node:sqlite");
    return mod.DatabaseSync;
  } catch {
    return null;
  }
}

function setupT3Db(DatabaseSync, dbPath) {
  const db = new DatabaseSync(dbPath);
  db.exec(`
    CREATE TABLE projection_threads (
      thread_id TEXT PRIMARY KEY,
      project_id TEXT NOT NULL,
      title TEXT NOT NULL,
      worktree_path TEXT,
      created_at TEXT NOT NULL,
      updated_at TEXT NOT NULL,
      deleted_at TEXT,
      archived_at TEXT,
      pending_approval_count INTEGER NOT NULL DEFAULT 0,
      pending_user_input_count INTEGER NOT NULL DEFAULT 0
    );
    CREATE TABLE orchestration_v2_projection_runs (
      run_id TEXT PRIMARY KEY,
      thread_id TEXT NOT NULL,
      ordinal INTEGER NOT NULL,
      provider TEXT NOT NULL,
      provider_instance_id TEXT,
      status TEXT NOT NULL,
      requested_at TEXT NOT NULL,
      completed_at TEXT,
      payload_json TEXT NOT NULL
    );
    CREATE TABLE orchestration_v2_projection_subagents (
      subagent_id TEXT PRIMARY KEY,
      thread_id TEXT NOT NULL,
      run_id TEXT,
      parent_node_id TEXT NOT NULL,
      provider TEXT NOT NULL,
      child_thread_id TEXT,
      status TEXT NOT NULL,
      started_at TEXT,
      completed_at TEXT,
      updated_at TEXT NOT NULL,
      payload_json TEXT NOT NULL
    );
    CREATE TABLE orchestration_v2_projection_plans (
      plan_id TEXT PRIMARY KEY,
      thread_id TEXT NOT NULL,
      run_id TEXT,
      node_id TEXT NOT NULL,
      kind TEXT NOT NULL,
      status TEXT NOT NULL,
      payload_json TEXT NOT NULL
    );
    CREATE TABLE orchestration_v2_projection_runtime_requests (
      runtime_request_id TEXT PRIMARY KEY,
      thread_id TEXT NOT NULL,
      node_id TEXT NOT NULL,
      kind TEXT NOT NULL,
      status TEXT NOT NULL,
      created_at TEXT NOT NULL,
      resolved_at TEXT,
      payload_json TEXT NOT NULL
    );
    INSERT INTO projection_threads VALUES
      ('thread-merge-done', 'p1', 'auth-refactor', '/workspace/a', '2026-12-06T07:55:00.000Z', '2026-12-06T07:59:30.000Z', NULL, NULL, 0, 0),
      ('thread-only-t3', 'p1', 'run-tests', '/workspace/b', '2026-12-06T07:56:00.000Z', '2026-12-06T07:59:50.000Z', NULL, NULL, 0, 0),
      ('thread-next-run', 'p1', 'second-run-task', '/workspace/c', '2026-12-06T07:00:00.000Z', '2026-12-06T07:59:55.000Z', NULL, NULL, 0, 0);
    INSERT INTO orchestration_v2_projection_runs VALUES
      ('run-a', 'thread-merge-done', 1, 'codex', NULL, 'completed', '2026-12-06T07:55:00.000Z', '2026-12-06T07:59:30.000Z', '{}'),
      ('run-b', 'thread-only-t3', 1, 'antigravity', NULL, 'running', '2026-12-06T07:56:00.000Z', NULL, '{}'),
      ('run-c-old', 'thread-next-run', 1, 'codex', NULL, 'completed', '2026-12-06T07:00:00.000Z', '2026-12-06T07:05:00.000Z', '{}'),
      ('run-c-new', 'thread-next-run', 2, 'codex', NULL, 'running', '2026-12-06T07:58:00.000Z', NULL, '{}');
    INSERT INTO orchestration_v2_projection_plans VALUES
      ('plan-b', 'thread-only-t3', 'run-b', 'n1', 'todo_list', 'active', '{"steps":[{"id":"1","text":"Setup","status":"completed","durationMs":60000},{"id":"2","text":"Verify","status":"in_progress"}]}');
  `);
  db.close();
}

test("buildSnapshot merges MCP + T3, reconciles terminal runs, avoids stale shadowing, and conforms to schemaVersion 1", async (t) => {
  const DatabaseSync = await loadDatabaseSync();
  if (!DatabaseSync) {
    t.skip("read-only node:sqlite unavailable on this Node runtime");
    return;
  }

  const dir = mkdtempSync(join(tmpdir(), "eta-bar-snap-"));
  const dbPath = join(dir, "statev2.sqlite");
  const nowMs = Date.parse("2026-12-06T08:00:00.000Z");

  try {
    setupT3Db(DatabaseSync, dbPath);

    // MCP session forgot to send 100%, still reports 85% working on thread-merge-done
    upsertTaskProgress(
      "mcp-reconcile",
      {
        percent: 85,
        eta_minutes: 1,
        stage: "Wrapping up",
        status: "working",
        title: "auth-refactor",
        threadId: "thread-merge-done",
        agent: "codex",
      },
      { homeDir: dir, nowMs: nowMs - 60_000 },
    );

    // Old completed MCP task from an earlier run on thread-next-run must NOT shadow run-c-new!
    upsertTaskProgress(
      "mcp-old-done",
      {
        percent: 100,
        status: "done",
        title: "earlier-run",
        threadId: "thread-next-run",
        agent: "codex",
      },
      { homeDir: dir, nowMs: Date.parse("2026-12-06T07:05:00.000Z") },
    );

    // Standalone MCP-only task
    upsertTaskProgress(
      "mcp-solo",
      {
        percent: 30,
        eta_minutes: 5,
        stage: "Editing handlers",
        status: "working",
        title: "api-cleanup",
        agent: "claude",
      },
      { homeDir: dir, nowMs: nowMs - 10_000 },
    );

    const snapshot = await buildSnapshot({ homeDir: dir, dbPath, nowMs });
    assert.equal(snapshot.schemaVersion, 1);
    assert.equal(snapshot.generatedAt, "2026-12-06T08:00:00.000Z");
    // mcp-reconcile (merged), t3-thread-only-t3 (t3), t3-thread-next-run (t3 working!), mcp-solo (mcp); mcp-old-done aged out past retention
    assert.equal(snapshot.tasks.length, 4);

    const byId = new Map(snapshot.tasks.map((task) => [task.id, task]));

    const reconciled = byId.get("mcp-reconcile");
    assert.equal(reconciled.source, "merged");
    assert.equal(reconciled.status, "done");
    assert.equal(reconciled.percent, 100);
    assert.equal(reconciled.eta.label, "done");
    assert.equal(reconciled.needsAttention, true);

    const nextRun = byId.get("t3-thread-next-run");
    assert.ok(nextRun, "New active T3 run must not be shadowed by old MCP task");
    assert.equal(nextRun.source, "t3");
    assert.equal(nextRun.status, "working");

    const t3Only = byId.get("t3-thread-only-t3");
    assert.equal(t3Only.source, "t3");
    assert.equal(t3Only.status, "working");
    assert.equal(t3Only.percent, 50);
    assert.equal(t3Only.percentSource, "plan");
    assert.equal(t3Only.stage, "Verify");

    const solo = byId.get("mcp-solo");
    assert.equal(solo.source, "mcp");
    assert.equal(solo.eta.label, "~3-6m");

    const requiredKeys = [
      "id",
      "source",
      "title",
      "agent",
      "status",
      "percent",
      "percentSource",
      "stage",
      "eta",
      "stalled",
      "stalledForMs",
      "elapsedMs",
      "startedAt",
      "updatedAt",
      "needsAttention",
      "seenByUser",
      "subagents",
      "planSteps",
      "cwd",
      "threadId",
    ];
    for (const task of snapshot.tasks) {
      for (const key of requiredKeys) {
        assert.ok(key in task, `Missing key ${key} on task ${task.id}`);
      }
    }

    const summary = formatSnapshotSummary(snapshot);
    assert.ok(summary.includes("api-cleanup"));
    assert.ok(summary.includes("auth-refactor"));
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("buildSnapshot omits seenByUser=true terminal tasks and enforces Urgency-First ordering", async (t) => {
  const DatabaseSync = await loadDatabaseSync();
  if (!DatabaseSync) {
    t.skip("read-only node:sqlite unavailable on this Node runtime");
    return;
  }

  const dir = mkdtempSync(join(tmpdir(), "eta-bar-urgency-"));
  const dbPath = join(dir, "statev2.sqlite");
  const nowMs = Date.parse("2026-12-06T08:10:00.000Z");

  try {
    const db = new DatabaseSync(dbPath);
    db.exec(`
      CREATE TABLE projection_threads (
        thread_id TEXT PRIMARY KEY,
        project_id TEXT NOT NULL,
        title TEXT NOT NULL,
        worktree_path TEXT,
        created_at TEXT NOT NULL,
        updated_at TEXT NOT NULL,
        deleted_at TEXT,
        archived_at TEXT,
        pending_approval_count INTEGER NOT NULL DEFAULT 0,
        pending_user_input_count INTEGER NOT NULL DEFAULT 0
      );
      CREATE TABLE orchestration_v2_projection_runs (
        run_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        ordinal INTEGER NOT NULL,
        provider TEXT NOT NULL,
        provider_instance_id TEXT,
        status TEXT NOT NULL,
        requested_at TEXT NOT NULL,
        completed_at TEXT,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_subagents (
        subagent_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        run_id TEXT,
        parent_node_id TEXT NOT NULL,
        provider TEXT NOT NULL,
        child_thread_id TEXT,
        status TEXT NOT NULL,
        started_at TEXT,
        completed_at TEXT,
        updated_at TEXT NOT NULL,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_plans (
        plan_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        run_id TEXT,
        node_id TEXT NOT NULL,
        kind TEXT NOT NULL,
        status TEXT NOT NULL,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_runtime_requests (
        runtime_request_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        node_id TEXT NOT NULL,
        kind TEXT NOT NULL,
        status TEXT NOT NULL,
        created_at TEXT NOT NULL,
        resolved_at TEXT,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_threads (
        thread_id TEXT PRIMARY KEY,
        archived_at TEXT,
        deleted_at TEXT,
        payload_json TEXT NOT NULL
      );

      INSERT INTO projection_threads VALUES
        ('t-seen-done', 'p1', 'seen-done', NULL, '2026-12-06T08:05:00.000Z', '2026-12-06T08:09:50.000Z', NULL, NULL, 0, 0),
        ('t-unseen-done', 'p1', 'unseen-done', NULL, '2026-12-06T08:05:00.000Z', '2026-12-06T08:09:40.000Z', NULL, NULL, 0, 0),
        ('t-unseen-fail', 'p1', 'unseen-fail', NULL, '2026-12-06T08:05:00.000Z', '2026-12-06T08:09:30.000Z', NULL, NULL, 0, 0),
        ('t-waiting', 'p1', 'needs-approval', NULL, '2026-12-06T08:05:00.000Z', '2026-12-06T08:08:00.000Z', NULL, NULL, 1, 0);

      INSERT INTO orchestration_v2_projection_threads VALUES
        ('t-seen-done', NULL, NULL, '{"lastVisitedAt":"2026-12-06T08:09:55.000Z"}'),
        ('t-unseen-done', NULL, NULL, '{"lastVisitedAt":"2026-12-06T08:06:00.000Z"}'),
        ('t-unseen-fail', NULL, NULL, '{"lastVisitedAt":"2026-12-06T08:06:00.000Z"}'),
        ('t-waiting', NULL, NULL, '{}');

      INSERT INTO orchestration_v2_projection_runs VALUES
        ('r-1', 't-seen-done', 1, 'codex', NULL, 'completed', '2026-12-06T08:05:00.000Z', '2026-12-06T08:09:50.000Z', '{}'),
        ('r-2', 't-unseen-done', 1, 'codex', NULL, 'completed', '2026-12-06T08:05:00.000Z', '2026-12-06T08:09:40.000Z', '{}'),
        ('r-3', 't-unseen-fail', 1, 'codex', NULL, 'failed', '2026-12-06T08:05:00.000Z', '2026-12-06T08:09:30.000Z', '{}'),
        ('r-4', 't-waiting', 1, 'antigravity', NULL, 'running', '2026-12-06T08:05:00.000Z', NULL, '{}');
    `);
    db.close();

    // Merged MCP task attached to t-seen-done must also be omitted once seenByUser=true
    upsertTaskProgress(
      "mcp-seen-merged",
      {
        percent: 90,
        status: "working",
        title: "seen-done",
        threadId: "t-seen-done",
      },
      { homeDir: dir, nowMs: nowMs - 30_000 },
    );

    // Stalled working task
    upsertTaskProgress(
      "mcp-stalled",
      {
        percent: 40,
        eta_minutes: 3,
        status: "working",
        title: "stalled-work",
      },
      { homeDir: dir, nowMs: nowMs - 240_000 },
    );

    // Working task with scopeExpanded=true
    upsertTaskProgress(
      "mcp-expanded",
      { percent: 65, eta_minutes: 2, status: "working", title: "expanded-work" },
      { homeDir: dir, nowMs: nowMs - 30_000 },
    );
    upsertTaskProgress(
      "mcp-expanded",
      { percent: 45, eta_minutes: 8, status: "working", title: "expanded-work" },
      { homeDir: dir, nowMs: nowMs - 10_000 },
    );

    // Working task with soonest ETA (<1m)
    upsertTaskProgress(
      "mcp-fast",
      { percent: 85, eta_minutes: 0.5, status: "working", title: "fast-work" },
      { homeDir: dir, nowMs: nowMs - 5_000 },
    );

    // Working task with slower ETA (~6-10m)
    upsertTaskProgress(
      "mcp-slow",
      { percent: 20, eta_minutes: 8, status: "working", title: "slow-work" },
      { homeDir: dir, nowMs: nowMs - 2_000 },
    );

    // Waiting background
    upsertTaskProgress(
      "mcp-bg",
      { percent: 50, status: "waiting_background", title: "bg-wait" },
      { homeDir: dir, nowMs: nowMs - 1_000 },
    );

    const snapshot = await buildSnapshot({ homeDir: dir, dbPath, nowMs });
    const orderedIds = snapshot.tasks.map((task) => task.id);

    assert.equal(orderedIds.includes("mcp-seen-merged"), false);
    assert.equal(orderedIds.includes("t3-t-seen-done"), false);

    assert.deepEqual(orderedIds, [
      "t3-t-waiting",
      "mcp-stalled",
      "t3-t-unseen-fail",
      "mcp-expanded",
      "mcp-fast",
      "mcp-slow",
      "mcp-bg",
      "t3-t-unseen-done",
    ]);

    const byId = new Map(snapshot.tasks.map((task) => [task.id, task]));
    assert.equal(byId.get("t3-t-unseen-done").seenByUser, false);
    assert.equal(byId.get("t3-t-unseen-done").needsAttention, true);
    assert.equal(byId.get("mcp-fast").seenByUser, null);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("buildSnapshot suppresses archived MCP tasks, overrides optimistic MCP done on host failure, and ranks unread host done ahead of standalone MCP done", async (t) => {
  const DatabaseSync = await loadDatabaseSync();
  if (!DatabaseSync) {
    t.skip("node:sqlite DatabaseSync unavailable in this Node runtime");
    return;
  }

  const dir = mkdtempSync(join(tmpdir(), "eta-bar-snap-reg-"));
  const dbPath = join(dir, "statev2.sqlite");
  const nowMs = Date.parse("2026-12-06T08:10:00.000Z");

  try {
    const db = new DatabaseSync(dbPath);
    db.exec(`
      CREATE TABLE orchestration_v2_projection_threads (
        thread_id TEXT PRIMARY KEY,
        project_id TEXT NOT NULL,
        title TEXT NOT NULL,
        default_provider TEXT,
        created_at TEXT NOT NULL,
        updated_at TEXT NOT NULL,
        archived_at TEXT,
        deleted_at TEXT,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_runs (
        run_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        ordinal INTEGER NOT NULL,
        provider TEXT NOT NULL,
        provider_instance_id TEXT,
        status TEXT NOT NULL,
        requested_at TEXT NOT NULL,
        completed_at TEXT,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_subagents (
        subagent_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        run_id TEXT,
        parent_node_id TEXT NOT NULL,
        provider TEXT NOT NULL,
        child_thread_id TEXT,
        status TEXT NOT NULL,
        started_at TEXT,
        completed_at TEXT,
        updated_at TEXT NOT NULL,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_plans (
        plan_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        run_id TEXT,
        node_id TEXT NOT NULL,
        kind TEXT NOT NULL,
        status TEXT NOT NULL,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_runtime_requests (
        runtime_request_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        node_id TEXT NOT NULL,
        kind TEXT NOT NULL,
        status TEXT NOT NULL,
        created_at TEXT NOT NULL,
        resolved_at TEXT,
        payload_json TEXT NOT NULL
      );

      INSERT INTO orchestration_v2_projection_threads VALUES
        ('t-archived', 'p1', 'archived-work', 'codex', '2026-12-06T08:00:00.000Z', '2026-12-06T08:05:00.000Z', '2026-12-06T08:06:00.000Z', NULL, '{}'),
        ('t-fail-merge', 'p1', 'host-failed', 'codex', '2026-12-06T08:00:00.000Z', '2026-12-06T08:04:00.000Z', NULL, NULL, '{"lastVisitedAt":"2026-12-06T08:01:00.000Z"}'),
        ('t-host-unread', 'p1', 'host-unread-done', 'codex', '2026-12-06T08:00:00.000Z', '2026-12-06T08:08:00.000Z', NULL, NULL, '{"lastVisitedAt":"2026-12-06T08:02:00.000Z"}');

      INSERT INTO orchestration_v2_projection_runs VALUES
        ('run-arch', 't-archived', 1, 'codex', NULL, 'running', '2026-12-06T08:00:00.000Z', NULL, '{}'),
        ('run-fail', 't-fail-merge', 1, 'codex', NULL, 'failed', '2026-12-06T08:00:00.000Z', '2026-12-06T08:04:00.000Z', '{}'),
        ('run-host-done', 't-host-unread', 1, 'codex', NULL, 'completed', '2026-12-06T08:00:00.000Z', '2026-12-06T08:08:00.000Z', '{}');
    `);
    db.close();

    // Archived thread's MCP progress must stay suppressed.
    upsertTaskProgress(
      "mcp-archived",
      {
        percent: 55,
        status: "working",
        title: "archived-mcp",
        threadId: "t-archived",
        runId: "run-arch",
      },
      { homeDir: dir, nowMs: nowMs - 20_000 },
    );

    // Same runId where MCP optimistically reported done, but host run failed.
    upsertTaskProgress(
      "mcp-optimistic-done",
      {
        percent: 100,
        status: "done",
        stage: "Finished",
        title: "optimistic-done",
        threadId: "t-fail-merge",
        runId: "run-fail",
      },
      { homeDir: dir, nowMs: nowMs - 30_000 },
    );

    // Standalone MCP working task.
    upsertTaskProgress(
      "mcp-working",
      {
        percent: 40,
        eta_minutes: 5,
        status: "working",
        title: "active-mcp",
      },
      { homeDir: dir, nowMs: nowMs - 10_000 },
    );

    // Newer standalone MCP done (seenByUser: null) must stay below older unread host done (seenByUser: false).
    upsertTaskProgress(
      "mcp-standalone-done",
      {
        percent: 100,
        status: "done",
        title: "standalone-done",
      },
      { homeDir: dir, nowMs: nowMs - 5_000 },
    );

    const snapshot = await buildSnapshot({ homeDir: dir, dbPath, nowMs });
    assert.deepEqual(
      snapshot.tasks.map((task) => task.id),
      [
        "mcp-optimistic-done",
        "mcp-working",
        "t3-t-host-unread",
        "mcp-standalone-done",
      ],
    );

    const mergedFail = snapshot.tasks[0];
    assert.equal(mergedFail.status, "failed");
    assert.equal(mergedFail.stage, "Failed");
    assert.equal(mergedFail.seenByUser, false);
    assert.equal(mergedFail.needsAttention, true);

    const standaloneDone = snapshot.tasks[3];
    assert.equal(standaloneDone.seenByUser, null);
    assert.equal(standaloneDone.needsAttention, true);

    // Once temporary standalone notice expires, it stays behind unread host done and loses needsAttention.
    const expiredNoticeSnapshot = await buildSnapshot({
      homeDir: dir,
      dbPath,
      nowMs,
      attentionWindowMs: 1_000,
    });
    assert.deepEqual(
      expiredNoticeSnapshot.tasks.map((task) => task.id),
      [
        "mcp-optimistic-done",
        "mcp-working",
        "t3-t-host-unread",
        "mcp-standalone-done",
      ],
    );
    assert.equal(expiredNoticeSnapshot.tasks[3].needsAttention, false);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("CLI works via npm-style symlink and emits valid snapshot JSON and watch NDJSON", async () => {
  const dir = mkdtempSync(join(tmpdir(), "eta-bar-cli-"));
  const t3Dir = join(dir, "t3-empty");
  const symlinkBin = join(dir, "eta-bar-symlink");
  try {
    upsertTaskProgress(
      "cli-task",
      { percent: 25, eta_minutes: 4, stage: "Indexing", title: "cli-check" },
      { homeDir: dir },
    );

    let cliEntry = symlinkBin;
    try {
      symlinkSync(CLI_PATH, symlinkBin);
    } catch (err) {
      if (err?.code === "EPERM") {
        cliEntry = CLI_PATH;
      } else {
        throw err;
      }
    }

    const jsonOut = execFileSync(
      process.execPath,
      [cliEntry, "snapshot", "--json"],
      {
        env: { ...process.env, ETA_BAR_HOME: dir, T3_DATA_DIR: t3Dir },
        encoding: "utf8",
      },
    );
    const parsed = JSON.parse(jsonOut);
    assert.equal(parsed.schemaVersion, 1);
    assert.equal(parsed.tasks.length, 1);
    assert.equal(parsed.tasks[0].title, "cli-check");

    const watcher = spawn(
      process.execPath,
      [cliEntry, "watch", "--interval-ms", "120"],
      {
        env: { ...process.env, ETA_BAR_HOME: dir, T3_DATA_DIR: t3Dir },
        stdio: ["ignore", "pipe", "pipe"],
      },
    );

    const lines = [];
    await new Promise((resolveDone, rejectDone) => {
      const timeout = setTimeout(
        () => rejectDone(new Error("Timed out waiting for watch NDJSON")),
        5000,
      );
      let buf = "";
      watcher.stdout.on("data", (chunk) => {
        buf += chunk.toString("utf8");
        const parts = buf.split("\n");
        buf = parts.pop() ?? "";
        for (const line of parts) {
          if (!line.trim()) continue;
          lines.push(JSON.parse(line));
          if (lines.length === 1) {
            upsertTaskProgress(
              "cli-task",
              { percent: 60, eta_minutes: 2, stage: "Testing" },
              { homeDir: dir },
            );
          } else if (lines.length >= 2) {
            clearTimeout(timeout);
            watcher.kill("SIGTERM");
            resolveDone();
          }
        }
      });
    });

    assert.equal(lines[0].tasks[0].percent, 25);
    assert.equal(lines[1].tasks[0].percent, 60);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("open-source cleanliness check: tracked and new files contain no personal home paths, private IPs, or env leaks", () => {
  const trackedRaw = execFileSync(
    "git",
    ["ls-files", "--cached", "--others", "--exclude-standard", "-z"],
    {
      cwd: REPO_ROOT,
      encoding: "utf8",
    },
  );
  const trackedFiles = trackedRaw.split("\0").filter(Boolean);
  assert.ok(trackedFiles.length > 0);

  const forbiddenPatterns = [
    { name: "macOS user home path", regex: /\/Users\/[A-Za-z0-9._-]+\// },
    { name: "Linux user home path", regex: /\/home\/[A-Za-z0-9._-]+\// },
    {
      name: "Windows user home path",
      regex: /[A-Za-z]:\\Users\\[A-Za-z0-9._-]+\\/,
    },
    {
      name: "private IPv4 literal",
      regex:
        /\b(?:10\.\d{1,3}\.\d{1,3}\.\d{1,3}|192\.168\.\d{1,3}\.\d{1,3}|172\.(?:1[6-9]|2\d|3[01])\.\d{1,3}\.\d{1,3}|100\.(?:6[4-9]|[7-9]\d|1[01]\d|12[0-7])\.\d{1,3}\.\d{1,3})\b/,
    },
  ];

  for (const relPath of trackedFiles) {
    assert.equal(
      /\.env(\.|$)/.test(relPath),
      false,
      `Tracked .env file found: ${relPath}`,
    );
    const content = readFileSync(join(REPO_ROOT, relPath), "utf8");
    for (const rule of forbiddenPatterns) {
      assert.equal(
        rule.regex.test(content),
        false,
        `Open-source hygiene violation (${rule.name}) in ${relPath}`,
      );
    }
  }
});

test("buildSnapshot separates older no-runId T3 failure from newer MCP done and overrides same-window no-runId done", async (t) => {
  const DatabaseSync = await loadDatabaseSync();
  if (!DatabaseSync) {
    t.skip("node:sqlite DatabaseSync unavailable in this Node runtime");
    return;
  }

  const dir = mkdtempSync(join(tmpdir(), "eta-bar-norunid-"));
  const dbPath = join(dir, "statev2.sqlite");
  const nowMs = Date.parse("2026-12-06T08:10:00.000Z");

  try {
    const db = new DatabaseSync(dbPath);
    db.exec(`
      CREATE TABLE orchestration_v2_projection_threads (
        thread_id TEXT PRIMARY KEY,
        project_id TEXT NOT NULL,
        title TEXT NOT NULL,
        default_provider TEXT,
        created_at TEXT NOT NULL,
        updated_at TEXT NOT NULL,
        archived_at TEXT,
        deleted_at TEXT,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_runs (
        run_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        ordinal INTEGER NOT NULL,
        provider TEXT NOT NULL,
        provider_instance_id TEXT,
        status TEXT NOT NULL,
        requested_at TEXT NOT NULL,
        completed_at TEXT,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_subagents (
        subagent_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        run_id TEXT,
        parent_node_id TEXT NOT NULL,
        provider TEXT NOT NULL,
        child_thread_id TEXT,
        status TEXT NOT NULL,
        started_at TEXT,
        completed_at TEXT,
        updated_at TEXT NOT NULL,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_plans (
        plan_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        run_id TEXT,
        node_id TEXT NOT NULL,
        kind TEXT NOT NULL,
        status TEXT NOT NULL,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_runtime_requests (
        runtime_request_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        node_id TEXT NOT NULL,
        kind TEXT NOT NULL,
        status TEXT NOT NULL,
        created_at TEXT NOT NULL,
        resolved_at TEXT,
        payload_json TEXT NOT NULL
      );

      INSERT INTO orchestration_v2_projection_threads VALUES
        ('t-older-fail', 'p1', 'older-host-failure', 'codex', '2026-12-06T08:08:00.000Z', '2026-12-06T08:09:00.000Z', NULL, NULL, '{"lastVisitedAt":"2026-12-06T08:08:30.000Z"}'),
        ('t-same-window-fail', 'p1', 'same-window-failure', 'codex', '2026-12-06T08:09:10.000Z', '2026-12-06T08:09:20.000Z', NULL, NULL, '{"lastVisitedAt":"2026-12-06T08:09:12.000Z"}');

      INSERT INTO orchestration_v2_projection_runs VALUES
        ('r-older-fail', 't-older-fail', 1, 'codex', NULL, 'failed', '2026-12-06T08:08:00.000Z', '2026-12-06T08:09:00.000Z', '{}'),
        ('r-same-window-fail', 't-same-window-fail', 1, 'codex', NULL, 'failed', '2026-12-06T08:09:10.000Z', '2026-12-06T08:09:20.000Z', '{}');
    `);
    db.close();

    // Case A: Newer MCP done (without runId) starts >2s after an older T3 failure ended.
    upsertTaskProgress(
      "mcp-newer-done",
      {
        percent: 100,
        status: "done",
        stage: "Finished",
        title: "newer-mcp-run",
        threadId: "t-older-fail",
      },
      { homeDir: dir, nowMs: nowMs - 30_000 },
    );

    // Case B: Same-window MCP done (without runId) within 2s after T3 failure completed.
    upsertTaskProgress(
      "mcp-same-window-done",
      {
        percent: 100,
        status: "done",
        stage: "Finished",
        title: "same-window-mcp-run",
        threadId: "t-same-window-fail",
      },
      { homeDir: dir, nowMs: nowMs - 39_000 },
    );

    const snapshot = await buildSnapshot({ homeDir: dir, dbPath, nowMs });
    assert.deepEqual(
      snapshot.tasks.map((task) => task.id),
      ["mcp-same-window-done", "t3-t-older-fail", "mcp-newer-done"],
    );

    const [sameWindow, olderFail, newerMcp] = snapshot.tasks;
    assert.equal(sameWindow.source, "merged");
    assert.equal(sameWindow.status, "failed");
    assert.equal(sameWindow.stage, "Failed");
    assert.equal(sameWindow.seenByUser, false);

    assert.equal(olderFail.source, "t3");
    assert.equal(olderFail.status, "failed");
    assert.equal(olderFail.seenByUser, false);

    assert.equal(newerMcp.source, "mcp");
    assert.equal(newerMcp.status, "done");
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("M7 & M8: out-of-range timestamps coexist with healthy tasks and control chars render on one line per task", async () => {
  const dir = mkdtempSync(join(tmpdir(), "eta-bar-snap-m7-m8-"));
  const t3Dir = join(dir, "t3-empty");
  const nowMs = Date.parse("2026-12-06T08:10:00.000Z");

  try {
    // Healthy task
    upsertTaskProgress(
      "healthy-task",
      {
        percent: 50,
        eta_minutes: 3,
        stage: "Compiling\n\t\x1b[32mmodules\x1b[0m",
        title: "Healthy\r\nTask\x1b[31m!\x1b[0m",
      },
      { homeDir: dir, nowMs: nowMs - 10_000 },
    );

    // Manually write a session with out-of-range finite numeric timestamps (1e20, -1e20)
    const sessionsDir = join(dir, "state", "sessions");
    mkdirSync(sessionsDir, { recursive: true });
    writeFileSync(
      join(sessionsDir, "bad-ts-session.json"),
      JSON.stringify({
        schemaVersion: 1,
        sessionId: "bad-ts-session",
        agent: "codex",
        cwd: "/tmp/valid cwd",
        threadId: "thread-bad-ts",
        createdAt: 1e20,
        updatedAt: -1e20,
        tasks: {
          __implicit__: {
            id: "bad-ts-task",
            taskKey: "__implicit__",
            title: "Bad\n\r\t\x1b[33mTimestamp\x1b[0m Task",
            status: "working",
            percent: 20,
            stage: "Phase\n\t1\x1b[0m",
            startedAt: 1e20,
            updatedAt: -1e20,
            lastProgressAt: 9e15,
            samples: [{ timestamp: 1e20, percent: 20, status: "working" }],
          },
        },
      }),
      "utf8",
    );

    const snapshot = await buildSnapshot({ homeDir: dir, dataDir: t3Dir, nowMs });
    assert.equal(snapshot.tasks.length, 2);

    const byId = new Map(snapshot.tasks.map((task) => [task.id, task]));
    assert.ok(byId.has("healthy-task"));
    assert.ok(byId.has("bad-ts-task"));
    assert.equal(byId.get("bad-ts-task").startedAt, new Date(nowMs).toISOString());
    assert.equal(byId.get("bad-ts-task").title, "Bad Timestamp Task");
    assert.equal(byId.get("bad-ts-task").stage, "Phase 1");
    assert.equal(byId.get("healthy-task").title, "Healthy Task!");
    assert.equal(byId.get("healthy-task").stage, "Compiling modules");

    const summary = formatSnapshotSummary(snapshot);
    const lines = summary.split("\n");
    assert.equal(lines.length, snapshot.tasks.length);
    assert.equal(/[\x00-\x09\x0b-\x1f\x7f-\x9f]/.test(summary), false);
    assert.equal(summary.includes("\x1b"), false);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("M7 & M22: watch recovers from transient snapshot error and emits on cwd/threadId changes while ignoring generatedAt", async () => {
  const makeTask = (overrides = {}) => ({
    id: "t-1",
    source: "merged",
    title: "Watch task",
    agent: "codex",
    status: "working",
    percent: 40,
    percentSource: "mcp",
    stage: "Testing",
    eta: {
      label: "~1-3m",
      minMinutes: 1,
      maxMinutes: 3,
      confidence: "medium",
      scopeExpanded: false,
    },
    stalled: false,
    stalledForMs: 0,
    elapsedMs: 10_000,
    startedAt: "2026-12-06T08:00:00.000Z",
    updatedAt: "2026-12-06T08:01:00.000Z",
    needsAttention: false,
    seenByUser: null,
    subagents: [],
    planSteps: [],
    cwd: "/workspace/alpha",
    threadId: "thread-alpha",
    ...overrides,
  });

  // Sequence of polls:
  // 1. initial snapshot
  // 2. only generatedAt changes -> must NOT emit
  // 3. transient error -> must NOT crash, logs to stderr
  // 4. only cwd changes -> must emit
  // 5. only threadId changes -> must emit
  const steps = [
    () => ({
      schemaVersion: 1,
      generatedAt: "2026-12-06T08:01:00.000Z",
      tasks: [makeTask()],
    }),
    () => ({
      schemaVersion: 1,
      generatedAt: "2026-12-06T08:01:05.000Z",
      tasks: [makeTask()],
    }),
    () => {
      throw new Error("transient sqlite busy");
    },
    () => ({
      schemaVersion: 1,
      generatedAt: "2026-12-06T08:01:10.000Z",
      tasks: [makeTask({ cwd: "/workspace/beta" })],
    }),
    () => ({
      schemaVersion: 1,
      generatedAt: "2026-12-06T08:01:15.000Z",
      tasks: [makeTask({ cwd: "/workspace/beta", threadId: "thread-beta" })],
    }),
  ];

  let idx = 0;
  const controller = new AbortController();
  const stdout = new PassThrough();
  const stderr = new PassThrough();
  const emitted = [];
  let errOutput = "";

  stderr.on("data", (chunk) => {
    errOutput += chunk.toString("utf8");
  });

  let buf = "";
  stdout.on("data", (chunk) => {
    buf += chunk.toString("utf8");
    const parts = buf.split("\n");
    buf = parts.pop() ?? "";
    for (const part of parts) {
      if (part.trim()) emitted.push(JSON.parse(part));
    }
    if (emitted.length >= 3) {
      controller.abort();
    }
  });

  const code = await runCli(["watch", "--interval-ms", "100"], {
    stdout,
    stderr,
    signal: controller.signal,
    buildSnapshot: async () => {
      const fn = steps[Math.min(idx, steps.length - 1)];
      idx += 1;
      return fn();
    },
  });

  assert.equal(code, 0);
  assert.ok(errOutput.includes("transient sqlite busy"));
  assert.equal(emitted.length, 3);
  assert.equal(emitted[0].tasks[0].cwd, "/workspace/alpha");
  assert.equal(emitted[0].tasks[0].threadId, "thread-alpha");
  assert.equal(emitted[1].tasks[0].cwd, "/workspace/beta");
  assert.equal(emitted[1].tasks[0].threadId, "thread-alpha");
  assert.equal(emitted[2].tasks[0].cwd, "/workspace/beta");
  assert.equal(emitted[2].tasks[0].threadId, "thread-beta");
});

test("buildSnapshot preserves last good T3 state across bounded transient SQLite errors when t3StateCache is supplied", async () => {
  const dir = mkdtempSync(join(tmpdir(), "eta-bar-snap-cache-"));
  const nowMs = Date.parse("2026-12-25T12:00:00.000Z");
  try {
    const goodState = {
      projections: [
        {
          threadId: "thread-live",
          runId: "run-live",
          runStatus: "running",
          title: "long-running-job",
          agent: "codex",
          status: "working",
          seenByUser: null,
          startedAt: "2026-12-25T11:55:00.000Z",
          updatedAt: "2026-12-25T11:59:50.000Z",
          completedAt: null,
          cwd: "/workspace/demo",
          pendingRequests: [],
          subagents: [],
          planSteps: [],
        },
      ],
      suppressedThreadIds: new Set(),
    };
    const busyState = {
      projections: [],
      suppressedThreadIds: new Set(),
      transientError: true,
      error: "SQLITE_BUSY",
    };

    const cache = { lastGood: null, consecutiveErrors: 0, maxStaleErrors: 2 };

    // Poll 1: healthy read populates cache.
    const snap1 = await buildSnapshot({
      homeDir: dir,
      nowMs,
      t3StateCache: cache,
      readT3State: async () => goodState,
    });
    assert.equal(snap1.tasks.length, 1);
    assert.equal(snap1.tasks[0].id, "t3-thread-live");

    // Polls 2-3: transient errors within maxStaleErrors preserve last good T3 tasks.
    const snap2 = await buildSnapshot({
      homeDir: dir,
      nowMs: nowMs + 1000,
      t3StateCache: cache,
      readT3State: async () => busyState,
    });
    assert.equal(snap2.tasks.length, 1);
    assert.equal(snap2.tasks[0].id, "t3-thread-live");

    const snap3 = await buildSnapshot({
      homeDir: dir,
      nowMs: nowMs + 2000,
      t3StateCache: cache,
      readT3State: async () => busyState,
    });
    assert.equal(snap3.tasks.length, 1);

    // Poll 4: exceeding maxStaleErrors degrades cleanly instead of freezing forever.
    const snap4 = await buildSnapshot({
      homeDir: dir,
      nowMs: nowMs + 3000,
      t3StateCache: cache,
      readT3State: async () => busyState,
    });
    assert.equal(snap4.tasks.length, 0);

    // Poll 5: recovery resets error streak and restores live tasks.
    const snap5 = await buildSnapshot({
      homeDir: dir,
      nowMs: nowMs + 4000,
      t3StateCache: cache,
      readT3State: async () => goodState,
    });
    assert.equal(snap5.tasks.length, 1);
    assert.equal(cache.consecutiveErrors, 0);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("buildSnapshot keeps merged MCP-terminal task active when T3 reports live waiting_user or waiting_background subagents", async () => {
  const dir = mkdtempSync(join(tmpdir(), "eta-bar-snap-mcp-sub-"));
  const startMs = Date.parse("2026-12-25T12:00:00.000Z");
  // Simulate 16 minutes later (past DEFAULT_TERMINAL_RETENTION_MS = 15m).
  const nowMs = startMs + 16 * 60 * 1000;

  try {
    upsertTaskProgress(
      "mcp-wait-child",
      {
        percent: 100,
        status: "done",
        title: "parent-approval-task",
        threadId: "thread-wait-child",
        runId: "run-wait-1",
        agent: "codex",
      },
      { homeDir: dir, nowMs: startMs + 30_000 },
    );

    upsertTaskProgress(
      "mcp-bg-child",
      {
        percent: 100,
        status: "done",
        title: "parent-bg-task",
        threadId: "thread-bg-child",
        runId: "run-bg-1",
        agent: "codex",
      },
      { homeDir: dir, nowMs: startMs + 30_000 },
    );

    const t3State = {
      projections: [
        {
          threadId: "thread-wait-child",
          runId: "run-wait-1",
          runStatus: "completed",
          title: "parent-approval-task",
          agent: "codex",
          status: "waiting_user",
          seenByUser: null,
          startedAt: "2026-12-25T12:00:00.000Z",
          updatedAt: "2026-12-25T12:15:30.000Z",
          completedAt: null,
          cwd: "/workspace/demo",
          pendingRequests: [],
          subagents: [
            {
              id: "sub-wait",
              title: "child-approval",
              agent: "dsh",
              status: "waiting_user",
              percent: null,
              etaLabel: "estimating",
              startedAt: "2026-12-25T12:00:10.000Z",
              updatedAt: "2026-12-25T12:15:30.000Z",
            },
          ],
          planSteps: [],
        },
        {
          threadId: "thread-bg-child",
          runId: "run-bg-1",
          runStatus: "completed",
          title: "parent-bg-task",
          agent: "codex",
          status: "waiting_background",
          seenByUser: null,
          startedAt: "2026-12-25T12:00:00.000Z",
          updatedAt: "2026-12-25T12:15:40.000Z",
          completedAt: null,
          cwd: "/workspace/demo",
          pendingRequests: [],
          subagents: [
            {
              id: "sub-bg",
              title: "child-worker",
              agent: "dsh",
              status: "working",
              percent: null,
              etaLabel: "estimating",
              startedAt: "2026-12-25T12:00:10.000Z",
              updatedAt: "2026-12-25T12:15:40.000Z",
            },
          ],
          planSteps: [],
        },
      ],
      suppressedThreadIds: new Set(),
    };

    const snapshot = await buildSnapshot({
      homeDir: dir,
      nowMs,
      readT3State: async () => t3State,
    });
    const byId = new Map(snapshot.tasks.map((task) => [task.id, task]));

    const waitTask = byId.get("mcp-wait-child");
    assert.ok(waitTask, "Waiting subagent must keep merged MCP-done parent visible past 15m");
    assert.equal(waitTask.source, "merged");
    assert.equal(waitTask.status, "waiting_user");
    assert.equal(waitTask.needsAttention, true);
    assert.equal(waitTask.seenByUser, null);
    assert.equal(waitTask.subagents[0].status, "waiting_user");

    const bgTask = byId.get("mcp-bg-child");
    assert.ok(bgTask, "Working subagent must keep merged MCP-done parent visible past 15m");
    assert.equal(bgTask.source, "merged");
    assert.equal(bgTask.status, "waiting_background");
    assert.equal(bgTask.seenByUser, null);
    assert.equal(bgTask.subagents[0].status, "working");
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("buildSnapshot imports fresh external snapshots without double-eval, handles clock skew, and enforces symlink/size/TTL guards", async () => {
  const dir = mkdtempSync(join(tmpdir(), "eta-bar-snap-external-"));
  const externalDir = join(dir, "state", "external");
  mkdirSync(externalDir, { recursive: true });
  const nowMs = Date.parse("2026-12-25T18:00:00.000Z");

  try {
    // Simulate remote host whose clock is 2 minutes behind Mac (`generatedAt` = 17:58:00Z).
    // Task 1: stalled working task (must NOT lose stalled=true or stalledForMs via double-eval).
    // Task 2: unread done task completed 14m before remote generatedAt (16m before Mac nowMs -> must stay visible!).
    // Task 3: already-viewed done task (`seenByUser: true` -> must be dropped).
    // Task 4: malformed task (invalid status -> must be dropped without breaking siblings).
    writeFileSync(
      join(externalDir, "remote-box.json"),
      JSON.stringify({
        schemaVersion: 1,
        generatedAt: "2026-12-25T17:58:00.000Z",
        fetchedAt: "2026-12-25T17:59:55.000Z",
        ttlMs: 30_000,
        environmentId: "remote-env-1",
        environmentLabel: "remote-box",
        tasks: [
          {
            id: "t3-stalled",
            source: "t3",
            title: "stalled-remote-job",
            agent: "codex",
            status: "working",
            percent: 40,
            percentSource: "plan",
            stage: "Compiling",
            eta: {
              label: "stalled",
              minMinutes: null,
              maxMinutes: null,
              confidence: "stalled",
              scopeExpanded: false,
            },
            stalled: true,
            stalledForMs: 360_000,
            elapsedMs: 420_000,
            startedAt: "2026-12-25T17:51:00.000Z",
            updatedAt: "2026-12-25T17:52:00.000Z",
            needsAttention: true,
            seenByUser: null,
            subagents: [],
            planSteps: [],
            cwd: "/remote/secret/workspace",
            threadId: "thread-remote-stalled",
          },
          {
            id: "t3-unread-14m",
            source: "t3",
            title: "unread-14m-done",
            agent: "antigravity",
            status: "done",
            percent: 100,
            percentSource: "none",
            stage: "Completed",
            eta: {
              label: "done",
              minMinutes: null,
              maxMinutes: null,
              confidence: "indeterminate",
              scopeExpanded: false,
            },
            stalled: false,
            stalledForMs: 0,
            elapsedMs: 60_000,
            startedAt: "2026-12-25T17:43:00.000Z",
            updatedAt: "2026-12-25T17:44:00.000Z",
            needsAttention: true,
            seenByUser: false,
            subagents: [],
            planSteps: [],
            cwd: "/remote/other",
            threadId: "thread-remote-done",
          },
          {
            id: "t3-read-done",
            source: "t3",
            title: "already-read-done",
            agent: "codex",
            status: "done",
            percent: 100,
            percentSource: "none",
            stage: "Completed",
            eta: {
              label: "done",
              minMinutes: null,
              maxMinutes: null,
              confidence: "indeterminate",
              scopeExpanded: false,
            },
            stalled: false,
            stalledForMs: 0,
            elapsedMs: 30_000,
            startedAt: "2026-12-25T17:57:00.000Z",
            updatedAt: "2026-12-25T17:57:30.000Z",
            needsAttention: false,
            seenByUser: true,
            subagents: [],
            planSteps: [],
            cwd: null,
            threadId: "thread-remote-read",
          },
          {
            id: "t3-broken",
            source: "t3",
            title: "broken-status",
            status: "not_a_real_status",
            eta: { label: "estimating", confidence: "indeterminate" },
          },
        ],
      }),
    );

    // Expired external file must be ignored.
    writeFileSync(
      join(externalDir, "stale-box.json"),
      JSON.stringify({
        schemaVersion: 1,
        generatedAt: "2026-12-25T17:58:00.000Z",
        fetchedAt: "2026-12-25T17:58:00.000Z",
        ttlMs: 30_000,
        environmentId: "remote-env-stale",
        environmentLabel: "stale-box",
        tasks: [
          {
            id: "t3-expired",
            source: "t3",
            title: "expired-task",
            agent: "codex",
            status: "working",
            percent: null,
            percentSource: "none",
            stage: null,
            eta: { label: "estimating", confidence: "indeterminate", scopeExpanded: false },
            stalled: false,
            stalledForMs: 0,
            elapsedMs: 10_000,
            startedAt: "2026-12-25T17:57:50.000Z",
            updatedAt: "2026-12-25T17:58:00.000Z",
            needsAttention: false,
            seenByUser: null,
            subagents: [],
            planSteps: [],
            cwd: null,
            threadId: "thread-expired",
          },
        ],
      }),
    );

    // Future fetchedAt (>60s ahead) must be rejected.
    writeFileSync(
      join(externalDir, "future-box.json"),
      JSON.stringify({
        schemaVersion: 1,
        generatedAt: "2026-12-25T18:05:00.000Z",
        fetchedAt: "2026-12-25T18:05:00.000Z",
        ttlMs: 30_000,
        environmentId: "remote-env-future",
        environmentLabel: "future-box",
        tasks: [
          {
            id: "t3-future",
            source: "t3",
            title: "future-task",
            agent: "codex",
            status: "working",
            percent: null,
            percentSource: "none",
            stage: null,
            eta: { label: "estimating", confidence: "indeterminate", scopeExpanded: false },
            stalled: false,
            stalledForMs: 0,
            elapsedMs: 10_000,
            startedAt: "2026-12-25T18:04:50.000Z",
            updatedAt: "2026-12-25T18:05:00.000Z",
            needsAttention: false,
            seenByUser: null,
            subagents: [],
            planSteps: [],
            cwd: null,
            threadId: "thread-future",
          },
        ],
      }),
    );

    // Symlinked external JSON must be ignored.
    const outsideTarget = join(dir, "outside.json");
    writeFileSync(outsideTarget, readFileSync(join(externalDir, "remote-box.json")));
    symlinkSync(outsideTarget, join(externalDir, "linked-box.json"));

    const snapshot = await buildSnapshot({
      homeDir: dir,
      nowMs,
      readT3State: async () => ({
        projections: [],
        suppressedThreadIds: new Set(),
        environmentId: "local-env-1",
        t3Status: "ok",
      }),
    });

    assert.equal(snapshot.tasks.length, 2);
    const byId = new Map(snapshot.tasks.map((task) => [task.id, task]));

    const stalledTask = byId.get("ext:remote-box:t3-stalled");
    assert.ok(stalledTask);
    assert.equal(stalledTask.stalled, true);
    assert.equal(stalledTask.stalledForMs, 365_000);
    assert.equal(stalledTask.needsAttention, true);
    assert.equal(stalledTask.seenByUser, null);
    assert.equal(stalledTask.cwd, null);
    assert.equal(stalledTask.environmentId, "remote-env-1");
    assert.equal(stalledTask.environmentLabel, "remote-box");
    assert.equal(stalledTask.isRemote, true);

    const unreadTask = byId.get("ext:remote-box:t3-unread-14m");
    assert.ok(unreadTask, "Clock-skewed 14m unread remote completion must not be dropped early");
    assert.equal(unreadTask.seenByUser, false);
    assert.equal(unreadTask.needsAttention, true);
    assert.equal(unreadTask.cwd, null);
    assert.equal(unreadTask.isRemote, true);

    // `--no-external` equivalent must suppress all external tasks and `--include-meta` exposes read health.
    const metaOnly = await buildSnapshot({
      homeDir: dir,
      nowMs,
      includeExternal: false,
      includeMeta: true,
      readT3State: async () => ({
        projections: [],
        suppressedThreadIds: new Set(),
        environmentId: "local-env-1",
        t3Status: "transient_error",
        transientError: true,
      }),
    });
    assert.equal(metaOnly.tasks.length, 0);
    assert.deepEqual(metaOnly.meta, {
      t3Status: "transient_error",
      environmentId: "local-env-1",
    });
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});
