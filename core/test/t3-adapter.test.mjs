import assert from "node:assert/strict";
import { mkdtempSync, readdirSync, rmSync, statSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import test from "node:test";
import {
  readT3Projections,
  readT3State,
  supportsReadOnlySqlite,
} from "../src/t3-adapter.mjs";

async function loadDatabaseSync() {
  if (!supportsReadOnlySqlite()) return null;
  try {
    const mod = await import("node:sqlite");
    return mod.DatabaseSync;
  } catch {
    return null;
  }
}

function createSchema(db) {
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
  `);
}

function createFixtureDb(DatabaseSync, dbPath) {
  const db = new DatabaseSync(dbPath);
  createSchema(db);

  db.exec(`
    INSERT INTO projection_threads VALUES
      ('thread-active', 'proj-1', 'auth-refactor', '/workspace/repo-a', '2026-12-06T07:50:00.000Z', '2026-12-06T07:59:00.000Z', NULL, NULL, 0, 0),
      ('thread-child', 'proj-1', 'run-tests', '/workspace/repo-a', '2026-12-06T07:51:00.000Z', '2026-12-06T07:58:00.000Z', NULL, NULL, 0, 0),
      ('thread-waiting', 'proj-1', 'deploy-check', '/workspace/repo-b', '2026-12-06T07:45:00.000Z', '2026-12-06T07:55:00.000Z', NULL, NULL, 1, 0),
      ('thread-done', 'proj-1', 'docs-update', '/workspace/repo-c', '2026-12-06T07:40:00.000Z', '2026-12-06T07:48:00.000Z', NULL, NULL, 0, 0),
      ('thread-failed', 'proj-1', 'migration-fix', '/workspace/repo-d', '2026-12-06T07:30:00.000Z', '2026-12-06T07:35:00.000Z', NULL, NULL, 0, 0),
      ('thread-sequential', 'proj-1', 'follow-up-run', '/workspace/repo-e', '2026-12-06T07:30:00.000Z', '2026-12-06T07:59:30.000Z', NULL, NULL, 0, 0),
      ('thread-deleted', 'proj-1', 'deleted-thread', '/workspace/repo-x', '2026-12-06T07:00:00.000Z', '2026-12-06T07:05:00.000Z', '2026-12-06T07:06:00.000Z', NULL, 0, 0);

    INSERT INTO orchestration_v2_projection_runs VALUES
      ('run-1', 'thread-active', 1, 'antigravity', NULL, 'running', '2026-12-06T07:50:00.000Z', NULL, '{"prompt":"PRIVATE_SECRET_DO_NOT_READ"}'),
      ('run-2', 'thread-waiting', 1, 'codex', NULL, 'running', '2026-12-06T07:45:00.000Z', NULL, '{}'),
      ('run-3', 'thread-done', 1, 'claude', NULL, 'completed', '2026-12-06T07:40:00.000Z', '2026-12-06T07:48:00.000Z', '{}'),
      ('run-4', 'thread-failed', 1, 'codex', NULL, 'failed', '2026-12-06T07:30:00.000Z', '2026-12-06T07:35:00.000Z', '{}'),
      ('run-seq-1', 'thread-sequential', 1, 'codex', NULL, 'completed', '2026-12-06T07:30:00.000Z', '2026-12-06T07:40:00.000Z', '{}'),
      ('run-seq-2', 'thread-sequential', 2, 'codex', NULL, 'running', '2026-12-06T07:59:00.000Z', NULL, '{}'),
      ('run-5', 'thread-deleted', 1, 'codex', NULL, 'running', '2026-12-06T07:00:00.000Z', NULL, '{}');

    INSERT INTO orchestration_v2_projection_subagents VALUES
      ('sub-1', 'thread-active', 'run-1', 'n1', 'codex', 'thread-child', 'running', '2026-12-06T07:51:00.000Z', NULL, '2026-12-06T07:58:00.000Z', '{}');

    INSERT INTO orchestration_v2_projection_plans VALUES
      ('plan-ignored', 'thread-active', 'run-1', 'n1', 'proposed_plan', 'active', '{"steps":[{"id":"x","text":"ignore","status":"pending"}]}'),
      ('plan-todo', 'thread-active', 'run-1', 'n1', 'todo_list', 'active', '{"privateNote":"PLAN_EXTRA_SECRET_DO_NOT_READ","steps":[{"id":"1","text":"Inspect code","status":"completed","durationMs":30000,"extraField":"STEP_EXTRA_DO_NOT_READ"},{"id":"2","text":"Run tests","status":"in_progress"}]}'),
      ('plan-seq-old', 'thread-sequential', 'run-seq-1', 'n1', 'todo_list', 'completed', '{"steps":[{"id":"1","text":"Old finished step","status":"completed"}]}'),
      ('plan-bad-json', 'thread-done', 'run-3', 'n1', 'todo_list', 'active', '{malformed json');

    INSERT INTO orchestration_v2_projection_runtime_requests VALUES
      ('req-1', 'thread-waiting', 'n1', 'approval', 'pending', '2026-12-06T07:54:00.000Z', NULL, '{"secret":"DO_NOT_READ"}');
  `);

  db.close();
}

test("supportsReadOnlySqlite rejects Node versions prior to 22.12.0 and degrades gracefully", async () => {
  assert.equal(supportsReadOnlySqlite("22.5.0"), false);
  assert.equal(supportsReadOnlySqlite("22.11.0"), false);
  assert.equal(supportsReadOnlySqlite("22.12.0"), true);
  assert.equal(supportsReadOnlySqlite("24.0.0"), true);

  const dir = mkdtempSync(join(tmpdir(), "eta-bar-t3-missing-"));
  try {
    const missing = await readT3Projections({ dataDir: dir });
    assert.deepEqual(missing, []);

    const DatabaseSync = await loadDatabaseSync();
    if (!DatabaseSync) return;

    const dbPath = join(dir, "statev2.sqlite");
    const db = new DatabaseSync(dbPath);
    createSchema(db);
    db.close();

    // Even with a valid DB, simulated older Node 22.5.0 must degrade to [] before opening
    const degradedOldNode = await readT3Projections({
      dbPath,
      nodeVersion: "22.5.0",
    });
    assert.deepEqual(degradedOldNode, []);

    const unrelatedDbPath = join(dir, "unrelated.sqlite");
    const unrelatedDb = new DatabaseSync(unrelatedDbPath);
    unrelatedDb.exec("CREATE TABLE unrelated (id TEXT PRIMARY KEY);");
    unrelatedDb.close();

    const wrongSchema = await readT3Projections({ dbPath: unrelatedDbPath });
    assert.deepEqual(wrongSchema, []);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("t3-adapter parses structural metadata read-only, isolates run plans, and handles WAL DBs", async (t) => {
  const DatabaseSync = await loadDatabaseSync();
  if (!DatabaseSync) {
    t.skip("read-only node:sqlite unavailable on this Node runtime");
    return;
  }

  const dir = mkdtempSync(join(tmpdir(), "eta-bar-t3-"));
  const dbPath = join(dir, "statev2.sqlite");
  try {
    createFixtureDb(DatabaseSync, dbPath);
    const statBefore = statSync(dbPath);
    const filesBefore = readdirSync(dir);

    const projections = await readT3Projections({ dataDir: dir });

    const statAfter = statSync(dbPath);
    const filesAfter = readdirSync(dir);
    assert.equal(statAfter.mtimeMs, statBefore.mtimeMs);
    assert.equal(statAfter.size, statBefore.size);
    assert.deepEqual(filesAfter, filesBefore);

    const byId = new Map(projections.map((p) => [p.threadId, p]));
    assert.equal(byId.has("thread-deleted"), false);

    const active = byId.get("thread-active");
    assert.equal(active.status, "working");
    assert.equal(active.agent, "antigravity");
    assert.equal(active.subagents.length, 1);
    assert.equal(active.subagents[0].title, "run-tests");
    assert.equal(active.subagents[0].status, "working");
    assert.equal(active.planSteps.length, 2);
    assert.equal(active.planSteps[0].status, "completed");
    assert.equal(active.planSteps[1].status, "in_progress");

    // Sequential run on the same thread must NOT inherit old run's 100% plan
    const sequential = byId.get("thread-sequential");
    assert.equal(sequential.runId, "run-seq-2");
    assert.equal(sequential.status, "working");
    assert.deepEqual(sequential.planSteps, []);

    const waiting = byId.get("thread-waiting");
    assert.equal(waiting.status, "waiting_user");

    // Malformed todo_list payload degrades cleanly to []
    const done = byId.get("thread-done");
    assert.equal(done.status, "done");
    assert.equal(done.seenByUser, false);
    assert.deepEqual(done.planSteps, []);

    assert.equal(active.seenByUser, null);

    const failed = byId.get("thread-failed");
    assert.equal(failed.status, "failed");
    assert.equal(failed.seenByUser, false);

    // Zero prompt/secret/extra payload keys leak into projections
    const serialized = JSON.stringify(projections);
    assert.equal(serialized.includes("PRIVATE_SECRET_DO_NOT_READ"), false);
    assert.equal(serialized.includes("PLAN_EXTRA_SECRET_DO_NOT_READ"), false);
    assert.equal(serialized.includes("STEP_EXTRA_DO_NOT_READ"), false);
    assert.equal(serialized.includes("DO_NOT_READ"), false);

    // WAL mode DB read check
    const walDbPath = join(dir, "wal.sqlite");
    const walDb = new DatabaseSync(walDbPath);
    walDb.exec("PRAGMA journal_mode = WAL;");
    createSchema(walDb);
    walDb.exec(`
      INSERT INTO projection_threads VALUES
        ('t-wal', 'p1', 'wal-task', NULL, '2026-12-06T08:00:00.000Z', '2026-12-06T08:01:00.000Z', NULL, NULL, 0, 0);
      INSERT INTO orchestration_v2_projection_runs VALUES
        ('r-wal', 't-wal', 1, 'codex', NULL, 'running', '2026-12-06T08:00:00.000Z', NULL, '{}');
    `);
    const walResult = await readT3Projections({ dbPath: walDbPath });
    walDb.close();
    assert.equal(walResult.length, 1);
    assert.equal(walResult[0].threadId, "t-wal");
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("t3-adapter computes seenByUser from orchestration_v2_projection_threads and projection_threads metadata", async (t) => {
  const DatabaseSync = await loadDatabaseSync();
  if (!DatabaseSync) {
    t.skip("read-only node:sqlite unavailable on this Node runtime");
    return;
  }

  const dir = mkdtempSync(join(tmpdir(), "eta-bar-t3-seen-"));
  const dbPath = join(dir, "statev2.sqlite");
  try {
    const db = new DatabaseSync(dbPath);
    createSchema(db);
    db.exec(`
      ALTER TABLE projection_threads ADD COLUMN settled_at TEXT;
      ALTER TABLE projection_threads ADD COLUMN latest_user_message_at TEXT;
      CREATE TABLE orchestration_v2_projection_threads (
        thread_id TEXT PRIMARY KEY,
        archived_at TEXT,
        deleted_at TEXT,
        payload_json TEXT NOT NULL
      );

      INSERT INTO projection_threads (
        thread_id, project_id, title, worktree_path, created_at, updated_at,
        deleted_at, archived_at, pending_approval_count, pending_user_input_count,
        settled_at, latest_user_message_at
      ) VALUES
        ('t-visited', 'p1', 'visited-done', '/w/1', '2026-12-06T07:00:00.000Z', '2026-12-06T07:10:00.000Z', NULL, NULL, 0, 0, NULL, NULL),
        ('t-unvisited', 'p1', 'unvisited-done', '/w/2', '2026-12-06T07:00:00.000Z', '2026-12-06T07:10:00.000Z', NULL, NULL, 0, 0, NULL, NULL),
        ('t-user-msg', 'p1', 'replied-done', '/w/3', '2026-12-06T07:00:00.000Z', '2026-12-06T07:10:00.000Z', NULL, NULL, 0, 0, NULL, '2026-12-06T07:12:00.000Z'),
        ('t-settled', 'p1', 'settled-done', '/w/4', '2026-12-06T07:00:00.000Z', '2026-12-06T07:10:00.000Z', NULL, NULL, 0, 0, '2026-12-06T07:11:00.000Z', NULL),
        ('t-active-visited', 'p1', 'still-running', '/w/5', '2026-12-06T07:00:00.000Z', '2026-12-06T07:15:00.000Z', NULL, NULL, 0, 0, NULL, NULL),
        ('t-v2-archived', 'p1', 'v2-archived', '/w/6', '2026-12-06T07:00:00.000Z', '2026-12-06T07:10:00.000Z', NULL, NULL, 0, 0, NULL, NULL);

      INSERT INTO orchestration_v2_projection_threads VALUES
        ('t-visited', NULL, NULL, '{"lastVisitedAt":"2026-12-06T07:10:00.000Z","secretPayload":"DO_NOT_LEAK_V2"}'),
        ('t-unvisited', NULL, NULL, '{"lastVisitedAt":"2026-12-06T07:09:59.000Z"}'),
        ('t-user-msg', NULL, NULL, '{"lastVisitedAt":"2026-12-06T07:05:00.000Z"}'),
        ('t-settled', NULL, NULL, '{}'),
        ('t-active-visited', NULL, NULL, '{"lastVisitedAt":"2026-12-06T07:15:00.000Z"}'),
        ('t-v2-archived', '2026-12-06T07:11:00.000Z', NULL, '{}');

      INSERT INTO orchestration_v2_projection_runs VALUES
        ('r-1', 't-visited', 1, 'codex', NULL, 'completed', '2026-12-06T07:00:00.000Z', '2026-12-06T07:10:00.000Z', '{}'),
        ('r-2', 't-unvisited', 1, 'codex', NULL, 'completed', '2026-12-06T07:00:00.000Z', '2026-12-06T07:10:00.000Z', '{}'),
        ('r-3', 't-user-msg', 1, 'antigravity', NULL, 'failed', '2026-12-06T07:00:00.000Z', '2026-12-06T07:10:00.000Z', '{}'),
        ('r-4', 't-settled', 1, 'claude', NULL, 'interrupted', '2026-12-06T07:00:00.000Z', '2026-12-06T07:10:00.000Z', '{}'),
        ('r-5', 't-active-visited', 1, 'antigravity', NULL, 'running', '2026-12-06T07:00:00.000Z', NULL, '{}'),
        ('r-6', 't-v2-archived', 1, 'codex', NULL, 'completed', '2026-12-06T07:00:00.000Z', '2026-12-06T07:10:00.000Z', '{}');
    `);
    db.close();

    const projections = await readT3Projections({ dbPath });
    const byId = new Map(projections.map((p) => [p.threadId, p]));

    assert.equal(byId.get("t-visited")?.seenByUser, true);
    assert.equal(byId.get("t-unvisited")?.seenByUser, false);
    assert.equal(byId.get("t-user-msg")?.seenByUser, true);
    assert.equal(byId.get("t-settled")?.seenByUser, true);
    assert.equal(byId.get("t-active-visited")?.seenByUser, null);
    assert.equal(byId.has("t-v2-archived"), false);
    assert.equal(JSON.stringify(projections).includes("DO_NOT_LEAK_V2"), false);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("t3-adapter handles v2-only DBs (empty or absent projection_threads), deduplicates subagent children, keeps forks, and normalizes idle subagents", async (t) => {
  const DatabaseSync = await loadDatabaseSync();
  if (!DatabaseSync) {
    t.skip("read-only node:sqlite unavailable on this Node runtime");
    return;
  }

  const dir = mkdtempSync(join(tmpdir(), "eta-bar-t3-v2only-"));
  const emptyLegacyDbPath = join(dir, "v2-empty-legacy.sqlite");
  const noLegacyDbPath = join(dir, "v2-no-legacy.sqlite");

  const seedV2Tables = (db, includeEmptyLegacy) => {
    if (includeEmptyLegacy) {
      db.exec(`
        CREATE TABLE projection_threads (
          thread_id TEXT PRIMARY KEY,
          project_id TEXT NOT NULL,
          title TEXT NOT NULL,
          created_at TEXT NOT NULL,
          updated_at TEXT NOT NULL
        );
      `);
    }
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
        ('v2-parent', 'p1', 'main-refactor', 'antigravity', '2026-12-06T08:00:00.000Z', '2026-12-06T08:05:00.000Z', NULL, NULL, '{"worktreePath":"/w/main","lineage":null}'),
        ('v2-child-delegated', 'p1', 'subagent-audit', 'codex', '2026-12-06T08:01:00.000Z', '2026-12-06T08:04:00.000Z', NULL, NULL, '{"lineage":{"parentThreadId":"v2-parent","relationshipToParent":"subagent"}}'),
        ('v2-fork-top', 'p1', 'forked-experiment', 'antigravity', '2026-12-06T08:02:00.000Z', '2026-12-06T08:05:00.000Z', NULL, NULL, '{"lineage":{"parentThreadId":"v2-parent","relationshipToParent":"fork"}}'),
        ('v2-seen-done', 'p1', 'v2-seen', 'codex', '2026-12-06T07:50:00.000Z', '2026-12-06T07:55:00.000Z', NULL, NULL, '{"lastVisitedAt":"2026-12-06T07:56:00.000Z"}'),
        ('v2-unseen-done', 'p1', 'v2-unseen', 'codex', '2026-12-06T07:50:00.000Z', '2026-12-06T07:55:00.000Z', NULL, NULL, '{"lastVisitedAt":"2026-12-06T07:52:00.000Z"}');

      INSERT INTO orchestration_v2_projection_runs VALUES
        ('r-parent', 'v2-parent', 1, 'antigravity', NULL, 'running', '2026-12-06T08:00:00.000Z', NULL, '{}'),
        ('r-child', 'v2-child-delegated', 1, 'codex', NULL, 'running', '2026-12-06T08:01:00.000Z', NULL, '{}'),
        ('r-fork', 'v2-fork-top', 1, 'antigravity', NULL, 'running', '2026-12-06T08:02:00.000Z', NULL, '{}'),
        ('r-seen', 'v2-seen-done', 1, 'codex', NULL, 'completed', '2026-12-06T07:50:00.000Z', '2026-12-06T07:55:00.000Z', '{}'),
        ('r-unseen', 'v2-unseen-done', 1, 'codex', NULL, 'completed', '2026-12-06T07:50:00.000Z', '2026-12-06T07:55:00.000Z', '{}');

      INSERT INTO orchestration_v2_projection_subagents VALUES
        ('sub-del', 'v2-parent', 'r-parent', 'n1', 'codex', 'v2-child-delegated', 'running', '2026-12-06T08:01:00.000Z', NULL, '2026-12-06T08:04:00.000Z', '{}'),
        ('sub-native-idle', 'v2-parent', 'r-parent', 'n2', 'antigravity', NULL, 'idle', '2026-12-06T08:01:00.000Z', '2026-12-06T08:03:00.000Z', '2026-12-06T08:03:00.000Z', '{}');
    `);
  };

  try {
    for (const [dbPath, includeEmptyLegacy] of [
      [emptyLegacyDbPath, true],
      [noLegacyDbPath, false],
    ]) {
      const db = new DatabaseSync(dbPath);
      seedV2Tables(db, includeEmptyLegacy);
      db.close();

      const projections = await readT3Projections({ dbPath });
      const byId = new Map(projections.map((p) => [p.threadId, p]));

      assert.equal(byId.has("v2-parent"), true);
      assert.equal(byId.has("v2-child-delegated"), false);
      assert.equal(byId.has("v2-fork-top"), true);

      const parent = byId.get("v2-parent");
      assert.equal(parent.title, "main-refactor");
      assert.equal(parent.cwd, "/w/main");
      assert.equal(parent.subagents.length, 2);
      const delSub = parent.subagents.find((s) => s.id === "sub-del");
      const idleSub = parent.subagents.find((s) => s.id === "sub-native-idle");
      assert.equal(delSub?.title, "subagent-audit");
      assert.equal(delSub?.status, "working");
      assert.equal(idleSub?.status, "done");

      assert.equal(byId.get("v2-seen-done")?.seenByUser, true);
      assert.equal(byId.get("v2-unseen-done")?.seenByUser, false);
    }
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("readT3State handles archived suppression, lineage-only children, resolved requests, missing completion times, and non-text payload JSON", async (t) => {
  const DatabaseSync = await loadDatabaseSync();
  if (!DatabaseSync) {
    t.skip("node:sqlite DatabaseSync unavailable in this Node runtime");
    return;
  }

  const dir = mkdtempSync(join(tmpdir(), "eta-bar-t3-edge-"));
  const dbPath = join(dir, "statev2.sqlite");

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
        ('v2-parent', 'p1', 'parent-task', 'antigravity', '2026-12-06T08:00:00.000Z', '2026-12-06T08:05:00.000Z', NULL, NULL, '{"worktreePath":"/w/p"}'),
        ('v2-lineage-child', 'p1', 'lineage-only-subagent', 'codex', '2026-12-06T08:01:00.000Z', '2026-12-06T08:04:00.000Z', NULL, NULL, '{"lineage":{"parentThreadId":"v2-parent","relationshipToParent":"subagent"}}'),
        ('v2-archived', 'p1', 'archived-task', 'codex', '2026-12-06T08:00:00.000Z', '2026-12-06T08:04:00.000Z', '2026-12-06T08:10:00.000Z', NULL, '{}'),
        ('v2-deleted', 'p1', 'deleted-task', 'codex', '2026-12-06T08:00:00.000Z', '2026-12-06T08:04:00.000Z', NULL, '2026-12-06T08:11:00.000Z', '{}'),
        ('v2-resolved', 'p1', 'resolved-approval', 'codex', '2026-12-06T08:00:00.000Z', '2026-12-06T08:04:00.000Z', NULL, NULL, '{}'),
        ('v2-missing-comp', 'p1', 'missing-completion', 'codex', '2026-12-06T07:45:00.000Z', 'not-a-timestamp', NULL, NULL, '{"lastVisitedAt":"2026-12-06T07:59:00.000Z"}'),
        ('v2-nontext', 'p1', 'nontext-payload', 'codex', '2026-12-06T08:00:00.000Z', '2026-12-06T08:05:00.000Z', NULL, NULL, '{"worktreePath":123,"lastVisitedAt":true,"settledAt":[],"lineage":{"parentThreadId":{},"relationshipToParent":42}}');

      INSERT INTO orchestration_v2_projection_runs VALUES
        ('r-p', 'v2-parent', 1, 'antigravity', NULL, 'running', '2026-12-06T08:00:00.000Z', NULL, '{}'),
        ('r-lin', 'v2-lineage-child', 1, 'codex', NULL, 'running', '2026-12-06T08:01:00.000Z', NULL, '{}'),
        ('r-arch', 'v2-archived', 1, 'codex', NULL, 'running', '2026-12-06T08:00:00.000Z', NULL, '{}'),
        ('r-res', 'v2-resolved', 1, 'codex', NULL, 'running', '2026-12-06T08:00:00.000Z', NULL, '{}'),
        ('r-miss', 'v2-missing-comp', 1, 'codex', NULL, 'completed', '2026-12-06T07:50:00.000Z', NULL, '{}'),
        ('r-nt', 'v2-nontext', 1, 'codex', NULL, 'completed', '2026-12-06T08:00:00.000Z', '2026-12-06T08:05:00.000Z', '{}');

      INSERT INTO orchestration_v2_projection_runtime_requests VALUES
        ('req-resolved', 'v2-resolved', 'n1', 'command_execution_approval', 'pending', '2026-12-06T08:01:00.000Z', '2026-12-06T08:02:00.000Z', '{}');
    `);
    db.close();

    const { projections, suppressedThreadIds } = await readT3State({ dbPath });
    const byId = new Map(projections.map((p) => [p.threadId, p]));

    assert.equal(suppressedThreadIds.has("v2-archived"), true);
    assert.equal(suppressedThreadIds.has("v2-deleted"), true);
    assert.equal(byId.has("v2-archived"), false);
    assert.equal(byId.has("v2-deleted"), false);

    // Lineage-only child appears in parent's subagents and not at top level.
    assert.equal(byId.has("v2-lineage-child"), false);
    const parent = byId.get("v2-parent");
    assert.equal(parent?.subagents.length, 1);
    assert.equal(parent?.subagents[0].id, "v2-lineage-child");
    assert.equal(parent?.subagents[0].title, "lineage-only-subagent");
    assert.equal(parent?.subagents[0].status, "working");

    // Resolved runtime request does not keep thread in waiting_user.
    const resolved = byId.get("v2-resolved");
    assert.equal(resolved?.status, "working");
    assert.equal(resolved?.pendingRequests.length, 0);

    // Missing completion/updated timestamps must not let pre-run visit mark terminal task seen.
    assert.equal(byId.get("v2-missing-comp")?.seenByUser, false);

    // Non-text payload JSON fields fall back cleanly to null.
    const nontext = byId.get("v2-nontext");
    assert.equal(nontext?.cwd, null);
    assert.equal(nontext?.seenByUser, false);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("H5: supportsReadOnlySqlite and readT3State enforce Node 22.12+ / 23.2+ / 24+ gate strictly", async (t) => {
  const cases = [
    { version: "22.11.0", supported: false },
    { version: "22.12.0", supported: true },
    { version: "23.0.0", supported: false },
    { version: "23.1.0", supported: false },
    { version: "23.2.0", supported: true },
    { version: "24.0.0", supported: true },
  ];

  for (const c of cases) {
    assert.equal(
      supportsReadOnlySqlite(c.version),
      c.supported,
      `Expected supportsReadOnlySqlite(${c.version}) === ${c.supported}`,
    );
  }

  const RealDatabaseSync = await loadDatabaseSync();
  if (!RealDatabaseSync) {
    t.skip("read-only node:sqlite unavailable on this Node runtime");
    return;
  }

  const dir = mkdtempSync(join(tmpdir(), "eta-bar-t3-h5-"));
  const dbPath = join(dir, "statev2.sqlite");
  try {
    createFixtureDb(RealDatabaseSync, dbPath);

    for (const c of cases) {
      const calls = [];
      class SpyDatabaseSync extends RealDatabaseSync {
        constructor(path, opts) {
          calls.push({ path, opts });
          super(path, opts);
        }
      }

      const state = await readT3State({
        dbPath,
        nodeVersion: c.version,
        DatabaseSync: SpyDatabaseSync,
      });

      if (c.supported) {
        assert.equal(
          calls.length,
          1,
          `Expected DatabaseSync to be called once for ${c.version}`,
        );
        assert.deepEqual(calls[0].opts, { readOnly: true });
        assert.ok(state.projections.length > 0);
      } else {
        assert.equal(
          calls.length,
          0,
          `Expected DatabaseSync never called for ${c.version}`,
        );
        assert.deepEqual(state.projections, []);
      }
    }

    // Verify caller options.nodeVersion cannot relax the actual process.versions.node gate.
    const origDescriptor = Object.getOwnPropertyDescriptor(
      process.versions,
      "node",
    );
    const relaxCalls = [];
    class RelaxSpyDatabaseSync extends RealDatabaseSync {
      constructor(path, opts) {
        relaxCalls.push({ path, opts });
        super(path, opts);
      }
    }
    try {
      Object.defineProperty(process.versions, "node", {
        value: "23.1.0",
        configurable: true,
      });
      const blocked = await readT3State({
        dbPath,
        nodeVersion: "24.0.0",
        DatabaseSync: RelaxSpyDatabaseSync,
      });
      assert.equal(relaxCalls.length, 0);
      assert.deepEqual(blocked.projections, []);
    } finally {
      Object.defineProperty(process.versions, "node", origDescriptor);
    }
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("M8: t3-adapter strips ANSI and control chars from titles and plan steps while keeping raw identities", async (t) => {
  const DatabaseSync = await loadDatabaseSync();
  if (!DatabaseSync) {
    t.skip("read-only node:sqlite unavailable on this Node runtime");
    return;
  }

  const dir = mkdtempSync(join(tmpdir(), "eta-bar-t3-m8-"));
  const dbPath = join(dir, "statev2.sqlite");
  try {
    const db = new DatabaseSync(dbPath);
    createSchema(db);
    db.exec(`
      INSERT INTO projection_threads VALUES
        ('thread-ctrl', 'p1', 'Fix\n\t\x1b[31mLogin\x1b[0m\rBug', '/workspace/dir with spaces', '2026-12-06T08:00:00.000Z', '2026-12-06T08:05:00.000Z', NULL, NULL, 0, 0);
      INSERT INTO orchestration_v2_projection_runs VALUES
        ('run-ctrl', 'thread-ctrl', 1, 'codex', NULL, 'running', '2026-12-06T08:00:00.000Z', NULL, '{}');
      INSERT INTO orchestration_v2_projection_plans VALUES
        ('plan-ctrl', 'thread-ctrl', 'run-ctrl', 'n1', 'todo_list', 'active', '{"steps":[{"id":"1","text":"Step\\n\\t\\u001b[32mOne\\u001b[0m\\r!","status":"in_progress"}]}');
    `);
    db.close();

    const projections = await readT3Projections({ dbPath });
    assert.equal(projections.length, 1);
    const proj = projections[0];
    assert.equal(proj.title, "Fix Login Bug");
    assert.equal(proj.planSteps[0].text, "Step One !");
    assert.equal(proj.threadId, "thread-ctrl");
    assert.equal(proj.runId, "run-ctrl");
    assert.equal(proj.cwd, "/workspace/dir with spaces");
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("t3-adapter drops stale terminal lineage subagents from earlier runs while keeping active and current-run children", async (t) => {
  const DatabaseSync = await loadDatabaseSync();
  if (!DatabaseSync) {
    t.skip("read-only node:sqlite unavailable on this Node runtime");
    return;
  }

  const dir = mkdtempSync(join(tmpdir(), "eta-bar-t3-lineage-stale-"));
  const dbPath = join(dir, "statev2.sqlite");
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
        node_id TEXT,
        provider TEXT,
        child_thread_id TEXT,
        status TEXT NOT NULL,
        started_at TEXT,
        completed_at TEXT,
        updated_at TEXT,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_plans (
        plan_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        run_id TEXT,
        node_id TEXT,
        kind TEXT NOT NULL,
        status TEXT NOT NULL,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_runtime_requests (
        request_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        node_id TEXT NOT NULL,
        kind TEXT NOT NULL,
        status TEXT NOT NULL,
        created_at TEXT NOT NULL,
        resolved_at TEXT,
        payload_json TEXT NOT NULL
      );

      INSERT INTO orchestration_v2_projection_threads VALUES
        ('p-main', 'p1', 'Long swarm thread', 'antigravity', '2026-12-14T01:00:00.000Z', '2026-12-14T08:05:00.000Z', NULL, NULL, '{"lineage":null}'),
        ('c-old-done', 'p1', 'Old turn done child', 'antigravity', '2026-12-14T01:01:00.000Z', '2026-12-14T01:05:00.000Z', NULL, NULL, '{"lineage":{"parentThreadId":"p-main","relationshipToParent":"subagent"}}'),
        ('c-old-still-working', 'p1', 'Carryover active child', 'antigravity', '2026-12-14T01:02:00.000Z', '2026-12-14T01:06:00.000Z', NULL, NULL, '{"lineage":{"parentThreadId":"p-main","relationshipToParent":"subagent"}}'),
        ('c-new-done', 'p1', 'Current turn done child', 'antigravity', '2026-12-14T08:01:00.000Z', '2026-12-14T08:04:00.000Z', NULL, NULL, '{"lineage":{"parentThreadId":"p-main","relationshipToParent":"subagent"}}');

      INSERT INTO orchestration_v2_projection_runs VALUES
        ('r-1', 'p-main', 1, 'antigravity', NULL, 'completed', '2026-12-14T01:00:00.000Z', '2026-12-14T01:10:00.000Z', '{}'),
        ('r-2', 'p-main', 2, 'antigravity', NULL, 'running', '2026-12-14T08:00:00.000Z', NULL, '{}'),
        ('r-c-old-done', 'c-old-done', 1, 'antigravity', NULL, 'completed', '2026-12-14T01:01:00.000Z', '2026-12-14T01:05:00.000Z', '{}'),
        ('r-c-old-working', 'c-old-still-working', 1, 'antigravity', NULL, 'running', '2026-12-14T01:02:00.000Z', NULL, '{}'),
        ('r-c-new-done', 'c-new-done', 1, 'antigravity', NULL, 'completed', '2026-12-14T08:01:00.000Z', '2026-12-14T08:04:00.000Z', '{}');
    `);
    db.close();

    const projections = await readT3Projections({ dbPath });
    assert.equal(projections.length, 1);
    const subIds = projections[0].subagents.map((s) => s.id).sort();
    assert.deepEqual(subIds, ["c-new-done", "c-old-still-working"]);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("t3-adapter keeps completed/visited parent active while async subagents are running or waiting_user", async (t) => {
  const DatabaseSync = await loadDatabaseSync();
  if (!DatabaseSync) {
    t.skip("read-only node:sqlite unavailable on this Node runtime");
    return;
  }

  const dir = mkdtempSync(join(tmpdir(), "eta-bar-t3-async-subagent-"));
  const dbPath = join(dir, "statev2.sqlite");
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
        node_id TEXT,
        provider TEXT,
        child_thread_id TEXT,
        status TEXT NOT NULL,
        started_at TEXT,
        completed_at TEXT,
        updated_at TEXT,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_plans (
        plan_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        run_id TEXT,
        node_id TEXT,
        kind TEXT NOT NULL,
        status TEXT NOT NULL,
        payload_json TEXT NOT NULL
      );
      CREATE TABLE orchestration_v2_projection_runtime_requests (
        request_id TEXT PRIMARY KEY,
        thread_id TEXT NOT NULL,
        node_id TEXT NOT NULL,
        kind TEXT NOT NULL,
        status TEXT NOT NULL,
        created_at TEXT NOT NULL,
        resolved_at TEXT,
        payload_json TEXT NOT NULL
      );

      INSERT INTO orchestration_v2_projection_threads VALUES
        ('p-bg', 'p1', 'Parent awaiting subagent', 'codex', '2026-12-25T10:00:00.000Z', '2026-12-25T10:02:00.000Z', NULL, NULL, '{"lastVisitedAt":"2026-12-25T10:03:00.000Z","settledAt":"2026-12-25T10:03:00.000Z"}'),
        ('c-bg', 'p1', 'Async worker', 'dsh', '2026-12-25T10:01:00.000Z', '2026-12-25T10:15:00.000Z', NULL, NULL, '{"lineage":{"parentThreadId":"p-bg","relationshipToParent":"subagent"}}'),
        ('p-wait', 'p1', 'Parent with blocked child', 'codex', '2026-12-25T10:00:00.000Z', '2026-12-25T10:02:00.000Z', NULL, NULL, '{"lastVisitedAt":"2026-12-25T10:03:00.000Z"}'),
        ('c-wait', 'p1', 'Child awaiting approval', 'codex', '2026-12-25T10:01:00.000Z', '2026-12-25T10:12:00.000Z', NULL, NULL, '{"lineage":{"parentThreadId":"p-wait","relationshipToParent":"subagent"}}');

      INSERT INTO orchestration_v2_projection_runs VALUES
        ('r-bg-1', 'p-bg', 1, 'codex', NULL, 'completed', '2026-12-25T10:00:00.000Z', '2026-12-25T10:01:30.000Z', '{}'),
        ('r-bg-2', 'p-bg', 2, 'codex', NULL, 'completed', '2026-12-25T10:01:40.000Z', '2026-12-25T10:02:00.000Z', '{}'),
        ('r-c-bg', 'c-bg', 1, 'dsh', NULL, 'running', '2026-12-25T10:01:00.000Z', NULL, '{}'),
        ('r-wait-1', 'p-wait', 1, 'codex', NULL, 'completed', '2026-12-25T10:00:00.000Z', '2026-12-25T10:02:00.000Z', '{}'),
        ('r-c-wait', 'c-wait', 1, 'codex', NULL, 'running', '2026-12-25T10:01:00.000Z', NULL, '{}');

      INSERT INTO orchestration_v2_projection_subagents VALUES
        ('sub-bg', 'p-bg', 'r-bg-1', 'n1', 'dsh', 'c-bg', 'running', '2026-12-25T10:01:00.000Z', NULL, '2026-12-25T10:01:00.000Z', '{}'),
        ('sub-wait', 'p-wait', 'r-wait-1', 'n1', 'codex', 'c-wait', 'running', '2026-12-25T10:01:00.000Z', NULL, '2026-12-25T10:01:00.000Z', '{}');

      INSERT INTO orchestration_v2_projection_runtime_requests VALUES
        ('req-c-wait', 'c-wait', 'n2', 'approval', 'pending', '2026-12-25T10:12:00.000Z', NULL, '{}');
    `);
    db.close();

    const projections = await readT3Projections({ dbPath });
    const byId = new Map(projections.map((p) => [p.threadId, p]));

    const bg = byId.get("p-bg");
    assert.ok(bg, "Parent with running carryover subagent must remain projected");
    assert.equal(bg.status, "waiting_background");
    assert.equal(bg.seenByUser, null);
    assert.equal(bg.completedAt, null);
    assert.equal(bg.updatedAt, "2026-12-25T10:15:00.000Z");
    assert.equal(bg.subagents.length, 1);
    assert.equal(bg.subagents[0].status, "working");
    assert.equal(bg.subagents[0].updatedAt, "2026-12-25T10:15:00.000Z");

    const waiting = byId.get("p-wait");
    assert.ok(waiting);
    assert.equal(waiting.status, "waiting_user");
    assert.equal(waiting.seenByUser, null);
    assert.equal(waiting.subagents[0].status, "waiting_user");
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test("readT3State applies PRAGMA busy_timeout and flags transientError on SQLite failures", async (t) => {
  const RealDatabaseSync = await loadDatabaseSync();
  if (!RealDatabaseSync) {
    t.skip("read-only node:sqlite unavailable on this Node runtime");
    return;
  }

  const dir = mkdtempSync(join(tmpdir(), "eta-bar-t3-busy-"));
  const dbPath = join(dir, "statev2.sqlite");
  try {
    createFixtureDb(RealDatabaseSync, dbPath);

    const executedPragmas = [];
    class BusyTrackingDb extends RealDatabaseSync {
      exec(sql) {
        executedPragmas.push(sql);
        return super.exec(sql);
      }
    }

    const okState = await readT3State({
      dbPath,
      busyTimeoutMs: 2500,
      DatabaseSync: BusyTrackingDb,
    });
    assert.ok(
      executedPragmas.includes("PRAGMA busy_timeout = 2500"),
      `Expected busy_timeout pragma, got: ${JSON.stringify(executedPragmas)}`,
    );
    assert.equal(Boolean(okState.transientError), false);
    assert.ok(okState.projections.length > 0);

    class BusyFailingDb {
      constructor() {
        throw new Error("database is locked (SQLITE_BUSY)");
      }
    }

    const failedState = await readT3State({
      dbPath,
      DatabaseSync: BusyFailingDb,
    });
    assert.equal(failedState.transientError, true);
    assert.deepEqual(failedState.projections, []);
    assert.match(failedState.error ?? "", /SQLITE_BUSY/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});
