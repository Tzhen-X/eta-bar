import { constants as fsConstants, closeSync, existsSync, fstatSync, lstatSync, openSync, readFileSync } from "node:fs";
import { homedir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { sanitizeDisplayText } from "./store.mjs";

const REQUIRED_V2_TABLES = [
  "orchestration_v2_projection_runs",
  "orchestration_v2_projection_subagents",
  "orchestration_v2_projection_plans",
  "orchestration_v2_projection_runtime_requests",
];

const ACTIVE_RUN_STATUSES = new Set([
  "running",
  "starting",
  "queued",
  "preparing",
]);
const WAITING_RUN_STATUSES = new Set(["waiting", "waiting_for_children"]);
const PENDING_REQUEST_STATUSES = new Set(["pending", "waiting", "open"]);
const TERMINAL_REQUEST_STATUSES = new Set([
  "resolved",
  "cancelled",
  "canceled",
  "dismissed",
  "expired",
  "denied",
  "approved",
]);

/**
 * Node.js added `DatabaseSync({ readOnly: true })` in v22.12.0 and v23.2.0.
 * Earlier Node 22.5-22.11 and 23.0-23.1 releases ignore `readOnly` and open read-write/create.
 * @param {string} [nodeVersion]
 * @returns {boolean}
 */
export function supportsReadOnlySqlite(nodeVersion = process.versions.node) {
  const parts = String(nodeVersion).split(".");
  const major = Number.parseInt(parts[0] ?? "0", 10);
  const minor = Number.parseInt(parts[1] ?? "0", 10);
  if (!Number.isFinite(major) || !Number.isFinite(minor)) return false;
  return (
    (major === 22 && minor >= 12) ||
    (major === 23 && minor >= 2) ||
    major >= 24
  );
}

/**
 * Resolve the T3 Code `statev2.sqlite` path (`$T3_DATA_DIR/statev2.sqlite` or `~/.t3/userdata/statev2.sqlite`).
 * @param {{ dbPath?: string, dataDir?: string }} [options]
 * @returns {string}
 */
export function resolveT3DatabasePath(options = {}) {
  if (typeof options.dbPath === "string" && options.dbPath.trim().length > 0) {
    return resolve(options.dbPath.trim());
  }
  if (typeof options.dataDir === "string" && options.dataDir.trim().length > 0) {
    return resolve(join(options.dataDir.trim(), "statev2.sqlite"));
  }
  const envDir = process.env.T3_DATA_DIR;
  if (typeof envDir === "string" && envDir.trim().length > 0) {
    return resolve(join(envDir.trim(), "statev2.sqlite"));
  }
  return resolve(join(homedir(), ".t3", "userdata", "statev2.sqlite"));
}

const SAFE_ENV_ID_RE = /^[A-Za-z0-9._:@-]{1,128}$/;

/**
 * Strictly read-only reader for T3 Code's `environment-id` file co-located with `statev2.sqlite`.
 * Rejects symlinks and oversized or malformed tokens.
 * @param {{ dbPath?: string, dataDir?: string }} [options]
 * @returns {string | null}
 */
export function readT3EnvironmentId(options = {}) {
  const dbPath = resolveT3DatabasePath(options);
  const envIdPath = join(dirname(dbPath), "environment-id");
  let fd;
  try {
    const lst = lstatSync(envIdPath);
    if (lst.isSymbolicLink() || !lst.isFile()) return null;
    const flags =
      fsConstants.O_RDONLY | (fsConstants.O_NOFOLLOW ?? 0);
    fd = openSync(envIdPath, flags);
    const st = fstatSync(fd);
    if (!st.isFile() || st.size <= 0 || st.size > 512) return null;
    const raw = readFileSync(fd, "utf8").trim();
    if (!SAFE_ENV_ID_RE.test(raw)) return null;
    return raw;
  } catch {
    return null;
  } finally {
    if (fd !== undefined) {
      try {
        closeSync(fd);
      } catch {
        // Ignore close errors.
      }
    }
  }
}

function getColumnSet(db, tableName) {
  const rows = db.prepare(`PRAGMA table_info(${tableName})`).all();
  return new Set(rows.map((row) => String(row.name)));
}

function selectIfColumn(cols, colName, alias = colName) {
  return cols.has(colName) ? `${colName} AS ${alias}` : `NULL AS ${alias}`;
}

function normalizeRunStatus(rawStatus) {
  const status = String(rawStatus ?? "").toLowerCase();
  if (status === "completed") return "done";
  if (status === "failed") return "failed";
  if (
    status === "interrupted" ||
    status === "cancelled" ||
    status === "canceled" ||
    status === "rolled_back"
  ) {
    return "interrupted";
  }
  if (WAITING_RUN_STATUSES.has(status)) return "waiting_background";
  if (ACTIVE_RUN_STATUSES.has(status)) return "working";
  return "working";
}

function normalizeSubagentStatus(rawStatus) {
  const status = String(rawStatus ?? "").toLowerCase();
  if (status === "completed" || status === "done" || status === "idle") {
    return "done";
  }
  if (status === "failed" || status === "error") return "failed";
  if (
    status === "interrupted" ||
    status === "cancelled" ||
    status === "canceled" ||
    status === "killed"
  ) {
    return "interrupted";
  }
  if (status === "waiting" || status === "waiting_for_children") {
    return "waiting_background";
  }
  return "working";
}

function normalizePlanStepStatus(rawStatus) {
  const status = String(rawStatus ?? "").toLowerCase();
  if (status === "completed" || status === "done") return "completed";
  if (status === "in_progress" || status === "running") return "in_progress";
  if (status === "failed" || status === "error") return "failed";
  if (status === "skipped" || status === "cancelled" || status === "canceled") {
    return "skipped";
  }
  return "pending";
}

function parseProjectedSteps(stepsJson) {
  if (typeof stepsJson !== "string" || stepsJson.trim().length === 0) {
    return [];
  }
  try {
    const rawSteps = JSON.parse(stepsJson);
    if (!Array.isArray(rawSteps)) return [];
    return rawSteps.map((step, index) => ({
      id: String(step?.id ?? index),
      text: sanitizeDisplayText(step?.text ?? "", 120),
      status: normalizePlanStepStatus(step?.status),
      durationMs:
        typeof step?.durationMs === "number" && Number.isFinite(step.durationMs)
          ? step.durationMs
          : null,
    }));
  } catch {
    return [];
  }
}

function pickLatestRun(runs) {
  if (!runs || runs.length === 0) return null;
  let best = runs[0];
  for (let i = 1; i < runs.length; i += 1) {
    const candidate = runs[i];
    const bestOrd =
      typeof best.ordinal === "number" ? best.ordinal : Number.NEGATIVE_INFINITY;
    const candOrd =
      typeof candidate.ordinal === "number"
        ? candidate.ordinal
        : Number.NEGATIVE_INFINITY;

    if (candOrd !== bestOrd) {
      if (candOrd > bestOrd) best = candidate;
      continue;
    }
    const bestTime = Date.parse(best.requestedAt ?? "") || 0;
    const candTime = Date.parse(candidate.requestedAt ?? "") || 0;
    if (candTime >= bestTime) {
      best = candidate;
    }
  }
  return best;
}

const EMPTY_T3_STATE = Object.freeze({
  projections: [],
  suppressedThreadIds: new Set(),
});

const DEFAULT_SQLITE_BUSY_TIMEOUT_MS = 1500;

function isActiveSubagentStatus(status) {
  return (
    status === "working" ||
    status === "waiting_user" ||
    status === "waiting_background"
  );
}

function pickLatestIsoTimestamp(...values) {
  let best = null;
  let bestMs = Number.NEGATIVE_INFINITY;
  for (const raw of values) {
    if (typeof raw !== "string" || raw.trim().length === 0) continue;
    const ms = Date.parse(raw);
    if (Number.isFinite(ms)) {
      if (ms > bestMs) {
        bestMs = ms;
        best = raw;
      }
    } else if (best === null) {
      best = raw;
    }
  }
  return best;
}

/**
 * Strictly read-only reader for T3 Code's `statev2.sqlite` structural metadata.
 * Returns active projections plus `suppressedThreadIds` for archived/deleted threads.
 * Gracefully returns empty state if read-only `node:sqlite`, DB file, or tables are missing.
 * Never reads prompt text, message transcripts, or secrets.
 *
 * @param {{ dbPath?: string, dataDir?: string, nodeVersion?: string, DatabaseSync?: typeof import("node:sqlite").DatabaseSync }} [options]
 * @returns {Promise<{ projections: Array<object>, suppressedThreadIds: Set<string> }>}
 */
export async function readT3State(options = {}) {
  const environmentId = readT3EnvironmentId(options);

  // Always enforce the actual runtime gate so caller options cannot relax it.
  if (
    !supportsReadOnlySqlite(process.versions.node) ||
    (options.nodeVersion !== undefined &&
      !supportsReadOnlySqlite(options.nodeVersion))
  ) {
    return {
      projections: [],
      suppressedThreadIds: new Set(),
      environmentId,
      t3Status: "unavailable",
    };
  }

  const dbPath = resolveT3DatabasePath(options);
  if (!existsSync(dbPath)) {
    return {
      projections: [],
      suppressedThreadIds: new Set(),
      environmentId,
      t3Status: "unavailable",
    };
  }

  let DatabaseSync = options.DatabaseSync;
  if (!DatabaseSync) {
    try {
      ({ DatabaseSync } = await import("node:sqlite"));
    } catch {
      return {
        projections: [],
        suppressedThreadIds: new Set(),
        environmentId,
        t3Status: "unavailable",
      };
    }
  }

  let db;
  try {
    if (!supportsReadOnlySqlite(process.versions.node)) {
      return {
        projections: [],
        suppressedThreadIds: new Set(),
        environmentId,
        t3Status: "unavailable",
      };
    }
    db = new DatabaseSync(dbPath, { readOnly: true });
    const busyTimeoutMs =
      typeof options.busyTimeoutMs === "number" &&
      Number.isInteger(options.busyTimeoutMs) &&
      options.busyTimeoutMs >= 0
        ? options.busyTimeoutMs
        : DEFAULT_SQLITE_BUSY_TIMEOUT_MS;
    try {
      db.exec(`PRAGMA busy_timeout = ${busyTimeoutMs}`);
    } catch {
      // Ignore if a custom DatabaseSync test double does not accept PRAGMA busy_timeout.
    }

    const tableRows = db
      .prepare(
        `SELECT name FROM sqlite_master WHERE type = 'table' AND name IN (
          'orchestration_v2_projection_runs',
          'projection_threads',
          'orchestration_v2_projection_subagents',
          'orchestration_v2_projection_plans',
          'orchestration_v2_projection_runtime_requests',
          'orchestration_v2_projection_threads'
        )`,
      )
      .all();

    const presentTables = new Set(tableRows.map((row) => String(row.name)));
    for (const required of REQUIRED_V2_TABLES) {
      if (!presentTables.has(required)) {
        return {
          projections: [],
          suppressedThreadIds: new Set(),
          environmentId,
          t3Status: "unavailable",
        };
      }
    }
    const hasV2Threads = presentTables.has("orchestration_v2_projection_threads");
    const hasLegacyThreads = presentTables.has("projection_threads");
    if (!hasV2Threads && !hasLegacyThreads) {
      return {
        projections: [],
        suppressedThreadIds: new Set(),
        environmentId,
        t3Status: "unavailable",
      };
    }

    const runCols = getColumnSet(db, "orchestration_v2_projection_runs");
    const subagentCols = getColumnSet(
      db,
      "orchestration_v2_projection_subagents",
    );
    const planCols = getColumnSet(db, "orchestration_v2_projection_plans");
    const requestCols = getColumnSet(
      db,
      "orchestration_v2_projection_runtime_requests",
    );

    if (
      !runCols.has("run_id") ||
      !runCols.has("thread_id") ||
      !runCols.has("status")
    ) {
      return {
        projections: [],
        suppressedThreadIds: new Set(),
        environmentId,
        t3Status: "unavailable",
      };
    }

    const nonEmptyStr = (value) =>
      value != null && String(value).trim() !== "" ? String(value) : null;

    const combinedByThreadId = new Map();

    if (hasV2Threads) {
      const v2ThreadCols = getColumnSet(
        db,
        "orchestration_v2_projection_threads",
      );
      if (v2ThreadCols.has("thread_id")) {
        const hasPayload = v2ThreadCols.has("payload_json");
        const v2Sql = `SELECT
          thread_id AS threadId,
          ${selectIfColumn(v2ThreadCols, "title", "title")},
          ${selectIfColumn(v2ThreadCols, "created_at", "createdAt")},
          ${selectIfColumn(v2ThreadCols, "updated_at", "updatedAt")},
          ${selectIfColumn(v2ThreadCols, "archived_at", "archivedAt")},
          ${selectIfColumn(v2ThreadCols, "deleted_at", "deletedAt")},
          ${selectIfColumn(v2ThreadCols, "default_provider", "defaultProvider")},
          ${selectIfColumn(v2ThreadCols, "provider_instance_id", "providerInstanceId")},
          ${
            hasPayload
              ? "CASE WHEN json_valid(payload_json) AND json_type(payload_json, '$.worktreePath') = 'text' THEN json_extract(payload_json, '$.worktreePath') ELSE NULL END AS worktreePath"
              : "NULL AS worktreePath"
          },
          ${
            hasPayload
              ? "CASE WHEN json_valid(payload_json) AND json_type(payload_json, '$.lastVisitedAt') = 'text' THEN json_extract(payload_json, '$.lastVisitedAt') ELSE NULL END AS lastVisitedAt"
              : "NULL AS lastVisitedAt"
          },
          ${
            hasPayload
              ? "CASE WHEN json_valid(payload_json) AND json_type(payload_json, '$.settledAt') = 'text' THEN json_extract(payload_json, '$.settledAt') ELSE NULL END AS settledAt"
              : "NULL AS settledAt"
          },
          ${
            hasPayload
              ? "CASE WHEN json_valid(payload_json) AND json_type(payload_json, '$.lineage.parentThreadId') = 'text' THEN json_extract(payload_json, '$.lineage.parentThreadId') ELSE NULL END AS parentThreadId"
              : "NULL AS parentThreadId"
          },
          ${
            hasPayload
              ? "CASE WHEN json_valid(payload_json) AND json_type(payload_json, '$.lineage.relationshipToParent') = 'text' THEN json_extract(payload_json, '$.lineage.relationshipToParent') ELSE NULL END AS relationshipToParent"
              : "NULL AS relationshipToParent"
          }
        FROM orchestration_v2_projection_threads`;
        for (const row of db.prepare(v2Sql).all()) {
          const threadId = String(row.threadId);
          combinedByThreadId.set(threadId, {
            threadId,
            title: nonEmptyStr(row.title) ?? threadId,
            cwd: nonEmptyStr(row.worktreePath),
            pendingApprovalCount: 0,
            pendingUserInputCount: 0,
            settledAt: nonEmptyStr(row.settledAt),
            archivedAt: nonEmptyStr(row.archivedAt),
            deletedAt: nonEmptyStr(row.deletedAt),
            latestUserMessageAt: null,
            lastVisitedAt: nonEmptyStr(row.lastVisitedAt),
            parentThreadId: nonEmptyStr(row.parentThreadId),
            relationshipToParent: nonEmptyStr(row.relationshipToParent),
            defaultProvider: nonEmptyStr(row.defaultProvider),
            createdAt: nonEmptyStr(row.createdAt),
            updatedAt: nonEmptyStr(row.updatedAt),
          });
        }
      }
    }

    if (hasLegacyThreads) {
      const threadCols = getColumnSet(db, "projection_threads");
      if (threadCols.has("thread_id") && threadCols.has("title")) {
        const threadSql = `SELECT
          thread_id AS threadId,
          title AS title,
          ${selectIfColumn(threadCols, "worktree_path", "worktreePath")},
          ${selectIfColumn(threadCols, "pending_approval_count", "pendingApprovalCount")},
          ${selectIfColumn(threadCols, "pending_user_input_count", "pendingUserInputCount")},
          ${selectIfColumn(threadCols, "settled_at", "settledAt")},
          ${selectIfColumn(threadCols, "latest_user_message_at", "latestUserMessageAt")},
          ${selectIfColumn(threadCols, "created_at", "createdAt")},
          ${selectIfColumn(threadCols, "updated_at", "updatedAt")},
          ${selectIfColumn(threadCols, "deleted_at", "deletedAt")},
          ${selectIfColumn(threadCols, "archived_at", "archivedAt")}
        FROM projection_threads`;
        for (const row of db.prepare(threadSql).all()) {
          const threadId = String(row.threadId);
          const existing = combinedByThreadId.get(threadId);
          const legacyTitle = nonEmptyStr(row.title);
          const legacyUpdated = nonEmptyStr(row.updatedAt);
          if (existing) {
            if (!existing.title || existing.title === threadId) {
              existing.title = legacyTitle ?? threadId;
            }
            existing.cwd = existing.cwd ?? nonEmptyStr(row.worktreePath);
            existing.pendingApprovalCount =
              Number(row.pendingApprovalCount ?? 0) || 0;
            existing.pendingUserInputCount =
              Number(row.pendingUserInputCount ?? 0) || 0;
            existing.settledAt =
              nonEmptyStr(row.settledAt) ?? existing.settledAt;
            existing.archivedAt =
              existing.archivedAt ?? nonEmptyStr(row.archivedAt);
            existing.deletedAt =
              existing.deletedAt ?? nonEmptyStr(row.deletedAt);
            existing.latestUserMessageAt =
              nonEmptyStr(row.latestUserMessageAt) ??
              existing.latestUserMessageAt;
            existing.createdAt =
              existing.createdAt ?? nonEmptyStr(row.createdAt);
            if (legacyUpdated) {
              const exMs = Date.parse(existing.updatedAt ?? "") || 0;
              const legMs = Date.parse(legacyUpdated) || 0;
              if (legMs > exMs) existing.updatedAt = legacyUpdated;
            }
          } else {
            combinedByThreadId.set(threadId, {
              threadId,
              title: legacyTitle ?? threadId,
              cwd: nonEmptyStr(row.worktreePath),
              pendingApprovalCount:
                Number(row.pendingApprovalCount ?? 0) || 0,
              pendingUserInputCount:
                Number(row.pendingUserInputCount ?? 0) || 0,
              settledAt: nonEmptyStr(row.settledAt),
              archivedAt: nonEmptyStr(row.archivedAt),
              deletedAt: nonEmptyStr(row.deletedAt),
              latestUserMessageAt: nonEmptyStr(row.latestUserMessageAt),
              lastVisitedAt: null,
              parentThreadId: null,
              relationshipToParent: null,
              defaultProvider: null,
              createdAt: nonEmptyStr(row.createdAt),
              updatedAt: legacyUpdated,
            });
          }
        }
      }
    }

    const threadTitleById = new Map();
    const activeThreadMeta = new Map();
    const suppressedThreadIds = new Set();
    for (const [threadId, entry] of combinedByThreadId.entries()) {
      threadTitleById.set(threadId, entry.title);
      if (entry.deletedAt != null || entry.archivedAt != null) {
        suppressedThreadIds.add(threadId);
        continue;
      }
      activeThreadMeta.set(threadId, {
        ...entry,
        title:
          sanitizeDisplayText(entry.title, 80) ||
          sanitizeDisplayText(threadId, 80) ||
          "Untitled task",
      });
    }

    const runSql = `SELECT
      run_id AS runId,
      thread_id AS threadId,
      ${selectIfColumn(runCols, "ordinal", "ordinal")},
      ${selectIfColumn(runCols, "provider", "provider")},
      ${selectIfColumn(runCols, "provider_instance_id", "providerInstanceId")},
      status AS status,
      ${selectIfColumn(runCols, "requested_at", "requestedAt")},
      ${selectIfColumn(runCols, "completed_at", "completedAt")}
    FROM orchestration_v2_projection_runs`;
    const runsByThread = new Map();
    for (const row of db.prepare(runSql).all()) {
      const threadId = String(row.threadId);
      if (!activeThreadMeta.has(threadId)) continue;
      if (!runsByThread.has(threadId)) runsByThread.set(threadId, []);
      runsByThread.get(threadId).push({
        runId: String(row.runId),
        threadId,
        ordinal: typeof row.ordinal === "number" ? row.ordinal : null,
        provider: row.provider ? String(row.provider) : "t3",
        providerInstanceId: row.providerInstanceId
          ? String(row.providerInstanceId)
          : null,
        status: String(row.status),
        requestedAt: row.requestedAt ? String(row.requestedAt) : null,
        completedAt: row.completedAt ? String(row.completedAt) : null,
      });
    }

    const reqSql = `SELECT
      ${selectIfColumn(requestCols, "thread_id", "threadId")},
      kind AS kind,
      status AS status,
      ${selectIfColumn(requestCols, "resolved_at", "resolvedAt")}
    FROM orchestration_v2_projection_runtime_requests`;
    const pendingRequestsByThread = new Map();
    for (const row of db.prepare(reqSql).all()) {
      if (!row.threadId) continue;
      if (nonEmptyStr(row.resolvedAt) !== null) {
        continue;
      }
      const status = String(row.status ?? "").toLowerCase();
      const isPending =
        PENDING_REQUEST_STATUSES.has(status) ||
        !TERMINAL_REQUEST_STATUSES.has(status);
      if (!isPending) continue;
      const threadId = String(row.threadId);
      if (!pendingRequestsByThread.has(threadId)) {
        pendingRequestsByThread.set(threadId, []);
      }
      pendingRequestsByThread.get(threadId).push({
        kind: String(row.kind ?? ""),
        status,
      });
    }

    const subagentSql = `SELECT
      subagent_id AS subagentId,
      thread_id AS threadId,
      ${selectIfColumn(subagentCols, "run_id", "runId")},
      ${selectIfColumn(subagentCols, "provider", "provider")},
      ${selectIfColumn(subagentCols, "child_thread_id", "childThreadId")},
      status AS status,
      ${selectIfColumn(subagentCols, "started_at", "startedAt")},
      ${selectIfColumn(subagentCols, "completed_at", "completedAt")},
      ${selectIfColumn(subagentCols, "updated_at", "updatedAt")}
    FROM orchestration_v2_projection_subagents`;
    const childThreadIds = new Set();
    const subagentsByThread = new Map();
    for (const row of db.prepare(subagentSql).all()) {
      const childThreadId =
        row.childThreadId != null && String(row.childThreadId).trim() !== ""
          ? String(row.childThreadId)
          : null;
      if (childThreadId) {
        childThreadIds.add(childThreadId);
      }
      const threadId = String(row.threadId);
      if (!activeThreadMeta.has(threadId)) continue;
      if (!subagentsByThread.has(threadId)) subagentsByThread.set(threadId, []);
      const childTitle =
        childThreadId && threadTitleById.has(childThreadId)
          ? threadTitleById.get(childThreadId)
          : null;
      const childThread = childThreadId
        ? combinedByThreadId.get(childThreadId) ?? null
        : null;
      const childPendingReqs = childThreadId
        ? pendingRequestsByThread.get(childThreadId) ?? []
        : [];
      const childHasPendingUser =
        (childThread?.pendingApprovalCount ?? 0) > 0 ||
        (childThread?.pendingUserInputCount ?? 0) > 0 ||
        childPendingReqs.length > 0;
      let status = normalizeSubagentStatus(row.status);
      if (
        (status === "working" || status === "waiting_background") &&
        childHasPendingUser
      ) {
        status = "waiting_user";
      }
      const rowStartedAt = row.startedAt
        ? String(row.startedAt)
        : row.updatedAt
          ? String(row.updatedAt)
          : null;
      const rowUpdatedAt = row.updatedAt
        ? String(row.updatedAt)
        : row.completedAt
          ? String(row.completedAt)
          : row.startedAt
            ? String(row.startedAt)
            : null;
      const effectiveUpdatedAt = isActiveSubagentStatus(status)
        ? pickLatestIsoTimestamp(
            rowUpdatedAt,
            childThread?.updatedAt,
            rowStartedAt,
          )
        : rowUpdatedAt;
      subagentsByThread.get(threadId).push({
        runId: row.runId ? String(row.runId) : null,
        snapshot: {
          id: String(row.subagentId),
          title:
            sanitizeDisplayText(
              childTitle ?? String(row.provider ?? row.subagentId),
              80,
            ) || sanitizeDisplayText(row.subagentId, 80),
          agent: row.provider
            ? sanitizeDisplayText(row.provider, 48) || "subagent"
            : "subagent",
          status,
          percent: status === "done" ? 100 : null,
          etaLabel:
            status === "done"
              ? "done"
              : status === "waiting_background"
                ? "waiting"
                : "estimating",
          startedAt: rowStartedAt,
          updatedAt: effectiveUpdatedAt,
        },
      });
    }

    // Project only `steps` structural fields in SQL so non-step keys never enter Node.
    const planSql = `SELECT
      ${selectIfColumn(planCols, "thread_id", "threadId")},
      ${selectIfColumn(planCols, "run_id", "runId")},
      status AS status,
      (
        SELECT json_group_array(
          json_object(
            'id', json_extract(step.value, '$.id'),
            'text', COALESCE(json_extract(step.value, '$.text'), json_extract(step.value, '$.title')),
            'status', json_extract(step.value, '$.status'),
            'durationMs', json_extract(step.value, '$.durationMs')
          )
        )
        FROM json_each(
          CASE
            WHEN json_valid(payload_json) AND json_type(payload_json, '$.steps') = 'array'
              THEN json_extract(payload_json, '$.steps')
            WHEN json_valid(payload_json) AND json_type(payload_json) = 'array'
              THEN payload_json
            ELSE '[]'
          END
        ) AS step
      ) AS stepsJson
    FROM orchestration_v2_projection_plans
    WHERE kind = 'todo_list'`;
    const plansByThread = new Map();
    for (const row of db.prepare(planSql).all()) {
      if (!row.threadId) continue;
      const threadId = String(row.threadId);
      if (!activeThreadMeta.has(threadId)) continue;
      const steps = parseProjectedSteps(row.stepsJson);
      if (steps.length === 0) continue;
      if (!plansByThread.has(threadId)) plansByThread.set(threadId, []);
      plansByThread.get(threadId).push({
        runId: row.runId ? String(row.runId) : null,
        status: String(row.status ?? ""),
        steps,
      });
    }

    for (const [threadId, thread] of activeThreadMeta.entries()) {
      if (childThreadIds.has(threadId)) continue;
      if (
        thread.parentThreadId == null ||
        thread.relationshipToParent === "fork" ||
        !activeThreadMeta.has(thread.parentThreadId)
      ) {
        continue;
      }
      const childRuns = runsByThread.get(threadId) ?? [];
      const childLatestRun = pickLatestRun(childRuns);
      const childPendingReqs = pendingRequestsByThread.get(threadId) ?? [];
      const childHasPendingUser =
        thread.pendingApprovalCount > 0 ||
        thread.pendingUserInputCount > 0 ||
        childPendingReqs.length > 0;
      if (!childLatestRun && !childHasPendingUser) {
        continue;
      }
      let childStatus = childLatestRun
        ? normalizeRunStatus(childLatestRun.status)
        : "working";
      if (
        (childStatus === "working" || childStatus === "waiting_background") &&
        childHasPendingUser
      ) {
        childStatus = "waiting_user";
      }
      const parentId = thread.parentThreadId;
      if (!subagentsByThread.has(parentId)) {
        subagentsByThread.set(parentId, []);
      }
      subagentsByThread.get(parentId).push({
        runId: null,
        lineageAttached: true,
        snapshot: {
          id: threadId,
          title: thread.title,
          agent:
            sanitizeDisplayText(
              childLatestRun?.provider ?? thread.defaultProvider ?? "subagent",
              48,
            ) || "subagent",
          status: childStatus,
          percent: childStatus === "done" ? 100 : null,
          etaLabel:
            childStatus === "done"
              ? "done"
              : childStatus === "waiting_background"
                ? "waiting"
                : "estimating",
          startedAt:
            childLatestRun?.requestedAt ?? thread.createdAt ?? thread.updatedAt,
          updatedAt:
            childLatestRun?.completedAt ??
            thread.updatedAt ??
            childLatestRun?.requestedAt ??
            thread.createdAt,
        },
      });
    }

    const projections = [];
    for (const [threadId, thread] of activeThreadMeta.entries()) {
      const isChildThread =
        childThreadIds.has(threadId) ||
        (thread.parentThreadId != null &&
          thread.relationshipToParent !== "fork" &&
          threadTitleById.has(thread.parentThreadId));
      if (isChildThread) {
        continue;
      }
      const runs = runsByThread.get(threadId) ?? [];
      const latestRun = pickLatestRun(runs);
      const pendingReqs = pendingRequestsByThread.get(threadId) ?? [];
      const threadSubagents = subagentsByThread.get(threadId) ?? [];

      const latestRunStartMs = latestRun?.requestedAt
        ? Date.parse(latestRun.requestedAt)
        : Number.NaN;
      const relevantSubagents = latestRun
        ? threadSubagents
            .filter((item) => {
              const st = item.snapshot?.status;
              if (isActiveSubagentStatus(st)) {
                return true;
              }
              if (item.runId === latestRun.runId) return true;
              if (!item.lineageAttached) return false;
              if (!Number.isFinite(latestRunStartMs)) return true;
              const subUpdatedMs = Date.parse(
                item.snapshot?.updatedAt ?? item.snapshot?.startedAt ?? "",
              );
              return (
                Number.isFinite(subUpdatedMs) &&
                subUpdatedMs >= latestRunStartMs
              );
            })
            .map((item) => item.snapshot)
        : threadSubagents
            .filter(
              (item) =>
                isActiveSubagentStatus(item.snapshot?.status) ||
                item.lineageAttached ||
                item.runId === null,
            )
            .map((item) => item.snapshot);

      if (
        !latestRun &&
        pendingReqs.length === 0 &&
        thread.pendingApprovalCount === 0 &&
        thread.pendingUserInputCount === 0 &&
        relevantSubagents.length === 0
      ) {
        continue;
      }

      const runStatus = latestRun
        ? normalizeRunStatus(latestRun.status)
        : "working";
      const hasPendingUser =
        thread.pendingApprovalCount > 0 ||
        thread.pendingUserInputCount > 0 ||
        pendingReqs.length > 0;
      const hasWaitingUserSubagent = relevantSubagents.some(
        (sub) => sub.status === "waiting_user",
      );
      const hasActiveSubagent = relevantSubagents.some((sub) =>
        isActiveSubagentStatus(sub.status),
      );

      let effectiveStatus = runStatus;
      if (runStatus === "working" || runStatus === "waiting_background") {
        if (hasPendingUser || hasWaitingUserSubagent) {
          effectiveStatus = "waiting_user";
        } else if (runStatus === "waiting_background") {
          effectiveStatus = "waiting_background";
        }
      } else if (hasActiveSubagent) {
        // Parent turn finished (e.g., async delegate_task returned control),
        // but at least one subagent is still running or awaiting input.
        effectiveStatus = hasWaitingUserSubagent
          ? "waiting_user"
          : "waiting_background";
      }

      // Only associate plans matching the active/latest runId (never leak old-run plans).
      const threadPlans = plansByThread.get(threadId) ?? [];
      const matchingPlan = latestRun
        ? threadPlans.findLast((plan) => plan.runId === latestRun.runId) ?? null
        : threadPlans.findLast((plan) => plan.runId === null) ?? null;

      const isEffectiveTerminal =
        effectiveStatus === "done" ||
        effectiveStatus === "failed" ||
        effectiveStatus === "interrupted";
      const startedAt =
        latestRun?.requestedAt ?? thread.createdAt ?? thread.updatedAt;
      const baseUpdatedAt =
        latestRun?.completedAt ??
        thread.updatedAt ??
        latestRun?.requestedAt ??
        thread.createdAt;
      const updatedAt = hasActiveSubagent
        ? pickLatestIsoTimestamp(
            baseUpdatedAt,
            thread.updatedAt,
            ...relevantSubagents
              .filter((sub) => isActiveSubagentStatus(sub.status))
              .map((sub) => sub.updatedAt ?? sub.startedAt),
          )
        : baseUpdatedAt;
      const completedAt = isEffectiveTerminal
        ? latestRun?.completedAt ?? null
        : null;

      let seenByUser = null;
      if (isEffectiveTerminal) {
        const parsedCompleted = Date.parse(completedAt ?? "");
        const parsedThreadUpdated = Date.parse(thread.updatedAt ?? "");
        const completionMs = Number.isFinite(parsedCompleted)
          ? parsedCompleted
          : Number.isFinite(parsedThreadUpdated)
            ? parsedThreadUpdated
            : null;
        const lastVisitedMs = Date.parse(thread.lastVisitedAt ?? "");
        const latestUserMsgMs = Date.parse(thread.latestUserMessageAt ?? "");
        const settled = Boolean(thread.settledAt);
        const archived = Boolean(thread.archivedAt);
        seenByUser = Boolean(
          settled ||
            archived ||
            (completionMs !== null &&
              ((Number.isFinite(lastVisitedMs) &&
                lastVisitedMs >= completionMs) ||
                (Number.isFinite(latestUserMsgMs) &&
                  latestUserMsgMs >= completionMs))),
        );
      }

      projections.push({
        threadId,
        runId: latestRun?.runId ?? null,
        runStatus: latestRun?.status ?? null,
        title: thread.title,
        agent:
          sanitizeDisplayText(latestRun?.provider ?? "t3", 48) || "t3",
        status: effectiveStatus,
        seenByUser,
        startedAt,
        updatedAt,
        completedAt,
        cwd: thread.cwd,
        pendingRequests: pendingReqs,
        subagents: relevantSubagents,
        planSteps: matchingPlan ? matchingPlan.steps : [],
      });
    }

    return {
      projections,
      suppressedThreadIds,
      environmentId,
      t3Status: "ok",
    };
  } catch (err) {
    return {
      projections: [],
      suppressedThreadIds: new Set(),
      environmentId,
      t3Status: "transient_error",
      transientError: true,
      error: err instanceof Error ? err.message : String(err),
    };
  } finally {
    try {
      db?.close();
    } catch {
      // Ignore close errors.
    }
  }
}

/**
 * Strictly read-only reader for active T3 Code task projections.
 *
 * @param {{ dbPath?: string, dataDir?: string, nodeVersion?: string }} [options]
 * @returns {Promise<Array<object>>}
 */
export async function readT3Projections(options = {}) {
  const { projections } = await readT3State(options);
  return projections;
}
