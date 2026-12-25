import { randomUUID } from "node:crypto";
import {
  closeSync,
  constants as fsConstants,
  fstatSync,
  lstatSync,
  mkdirSync,
  openSync,
  readdirSync,
  readFileSync,
  renameSync,
  statSync,
  unlinkSync,
  writeFileSync,
  writeSync,
} from "node:fs";
import { homedir } from "node:os";
import { dirname, join, resolve } from "node:path";

export const MAX_SAMPLES = 32;
export const DEFAULT_COMPLETED_PRUNE_MS = 60 * 60 * 1000;
export const DEFAULT_STALE_PRUNE_MS = 24 * 60 * 60 * 1000;
export const DEFAULT_MAX_EXTERNAL_SNAPSHOT_BYTES = 2 * 1024 * 1024;
export const MAX_DATE_MS = 8.64e15;

const TERMINAL_STATUSES = new Set(["done", "failed", "interrupted"]);
const LOCK_SLEEP_BUF = new Int32Array(new SharedArrayBuffer(4));

// Match ANSI CSI, OSC, ISO-2022 charset, C1 CSI, and 2-byte ESC sequences.
const ANSI_ESCAPE_RE =
  /\x1b\[[0-?]*[ -/]*[@-~]|\x1b\][^\x07\x1b]*(?:\x07|\x1b\\)|\x1b[ -/]+[@-~]|\x1b[@-Z\\-_]|\x9b[0-?]*[ -/]*[@-~]/g;
const WHITESPACE_CONTROL_RE = /[\t\n\r\v\f]+/g;
const CONTROL_CHARS_RE = /[\x00-\x1f\x7f-\x9f]/g;

/**
 * Return true if `ms` is a finite number within the valid ECMAScript Date range.
 * @param {unknown} ms
 * @returns {boolean}
 */
export function isValidDateMs(ms) {
  return (
    typeof ms === "number" &&
    Number.isFinite(ms) &&
    Math.abs(ms) <= MAX_DATE_MS
  );
}

/**
 * Strip ANSI escape sequences and ASCII/C1 control characters from a string.
 * @param {unknown} value
 * @returns {string}
 */
export function stripControlChars(value) {
  return String(value ?? "")
    .replace(ANSI_ESCAPE_RE, "")
    .replace(WHITESPACE_CONTROL_RE, " ")
    .replace(CONTROL_CHARS_RE, "");
}

/**
 * Sanitize a display string by stripping ANSI/control chars, trimming, and bounding code points.
 * @param {unknown} value
 * @param {number} [maxCodePoints]
 * @returns {string}
 */
export function sanitizeDisplayText(value, maxCodePoints) {
  const cleaned = stripControlChars(value).trim();
  if (typeof maxCodePoints === "number" && maxCodePoints > 0) {
    return sliceCodePoints(cleaned, maxCodePoints);
  }
  return cleaned;
}

/**
 * Truncate a string by Unicode code points (never splitting surrogate pairs).
 * @param {string} value
 * @param {number} maxCodePoints
 * @returns {string}
 */
export function sliceCodePoints(value, maxCodePoints) {
  const chars = [...value];
  if (chars.length <= maxCodePoints) return value;
  return chars.slice(0, maxCodePoints).join("");
}

/**
 * Count Unicode code points in a string (matching JSON Schema string length).
 * @param {string} value
 * @returns {number}
 */
export function countCodePoints(value) {
  return [...value].length;
}

function sleepSyncMs(ms) {
  Atomics.wait(LOCK_SLEEP_BUF, 0, 0, ms);
}

/**
 * Resolve the root directory for eta-bar state (`$ETA_BAR_HOME` or `~/.eta-bar`).
 * @param {string} [homeOverride]
 * @returns {string}
 */
export function resolveEtaBarHome(homeOverride) {
  if (typeof homeOverride === "string" && homeOverride.trim().length > 0) {
    return resolve(homeOverride.trim());
  }
  const envHome = process.env.ETA_BAR_HOME;
  if (typeof envHome === "string" && envHome.trim().length > 0) {
    return resolve(envHome.trim());
  }
  return resolve(join(homedir(), ".eta-bar"));
}

/**
 * Resolve the sessions directory under the eta-bar home.
 * @param {string} [homeOverride]
 * @returns {string}
 */
export function resolveSessionsDir(homeOverride) {
  return join(resolveEtaBarHome(homeOverride), "state", "sessions");
}

/**
 * Resolve the optional read-only external snapshots directory (`<ETA_BAR_HOME>/state/external`).
 * @param {string} [homeOverride]
 * @param {string} [externalDirOverride]
 * @returns {string}
 */
export function resolveExternalSnapshotsDir(homeOverride, externalDirOverride) {
  if (
    typeof externalDirOverride === "string" &&
    externalDirOverride.trim().length > 0
  ) {
    return resolve(externalDirOverride.trim());
  }
  const envDir = process.env.ETA_BAR_EXTERNAL_DIR;
  if (typeof envDir === "string" && envDir.trim().length > 0) {
    return resolve(envDir.trim());
  }
  return join(resolveEtaBarHome(homeOverride), "state", "external");
}

/**
 * Read all valid JSON external snapshot envelopes from `<ETA_BAR_HOME>/state/external`.
 * Rejects symlinked directories/files and enforces a strict byte cap on the opened fd.
 * @param {{ homeDir?: string, externalDir?: string, maxBytes?: number }} [options]
 * @returns {Array<{ sourceKey: string, payload: object }>}
 */
export function listExternalSnapshots(options = {}) {
  const externalDir = resolveExternalSnapshotsDir(
    options.homeDir,
    options.externalDir,
  );
  const maxBytes =
    typeof options.maxBytes === "number" &&
    Number.isFinite(options.maxBytes) &&
    options.maxBytes > 0
      ? Math.floor(options.maxBytes)
      : DEFAULT_MAX_EXTERNAL_SNAPSHOT_BYTES;

  let dirStat;
  try {
    dirStat = lstatSync(externalDir);
  } catch {
    return [];
  }
  if (dirStat.isSymbolicLink() || !dirStat.isDirectory()) {
    return [];
  }

  let entries;
  try {
    entries = readdirSync(externalDir, { withFileTypes: true });
  } catch {
    return [];
  }

  const results = [];
  const openFlags = fsConstants.O_RDONLY | (fsConstants.O_NOFOLLOW ?? 0);

  for (const entry of entries) {
    if (!entry.name.endsWith(".json")) continue;
    if (
      entry.name.startsWith(".") ||
      entry.name.startsWith(".tmp-") ||
      entry.name.includes("/") ||
      entry.name.includes("\\")
    ) {
      continue;
    }

    const filePath = join(externalDir, entry.name);
    let fd;
    try {
      const lst = lstatSync(filePath);
      if (lst.isSymbolicLink() || !lst.isFile()) continue;

      fd = openSync(filePath, openFlags);
      const st = fstatSync(fd);
      if (!st.isFile() || st.size <= 0 || st.size > maxBytes) continue;

      const raw = readFileSync(fd, "utf8");
      const parsed = JSON.parse(raw);
      if (parsed && typeof parsed === "object" && !Array.isArray(parsed)) {
        const stem = entry.name.slice(0, -".json".length);
        results.push({
          sourceKey: sanitizeId(stem, "external"),
          payload: parsed,
        });
      }
    } catch {
      // Ignore transient/malformed external files cleanly.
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

  return results;
}

/**
 * Sanitize an arbitrary session identifier into a safe filename segment.
 * @param {string} rawId
 * @param {string} [fallback]
 * @returns {string}
 */
export function sanitizeId(rawId, fallback = "") {
  if (typeof rawId !== "string") {
    if (fallback) return fallback;
    throw new Error("Identifier must be a non-empty string.");
  }
  const trimmed = rawId.trim();
  if (!trimmed || /^\.+$/.test(trimmed)) {
    if (fallback) return fallback;
    throw new Error("Identifier resolves to an empty or unsafe path segment.");
  }
  const replaced = trimmed
    .replace(/[/\\]/g, "_")
    .replace(/\.{2,}/g, "_")
    .replace(/[^A-Za-z0-9._-]/g, "_")
    .replace(/^\.+/, "")
    .slice(0, 128);

  if (!replaced || replaced === "." || replaced === "..") {
    if (fallback) return fallback;
    throw new Error("Identifier resolves to an empty or unsafe path segment.");
  }
  return replaced;
}

/**
 * Resolve the file path for a sanitized session ID, verifying containment.
 * @param {string} sessionId
 * @param {string} [homeOverride]
 * @returns {{ sessionsDir: string, safeSessionId: string, filePath: string }}
 */
export function getSessionFilePath(sessionId, homeOverride) {
  const sessionsDir = resolveSessionsDir(homeOverride);
  const safeSessionId = sanitizeId(sessionId);
  const filePath = resolve(sessionsDir, `${safeSessionId}.json`);
  if (dirname(filePath) !== sessionsDir) {
    throw new Error("Session path escaped sessions directory.");
  }
  return { sessionsDir, safeSessionId, filePath };
}

function assertNotSymlinkIfExists(targetPath) {
  let st;
  try {
    st = lstatSync(targetPath);
  } catch (err) {
    if (err && err.code === "ENOENT") return false;
    throw err;
  }
  if (st.isSymbolicLink()) {
    throw new Error(`Refusing to follow symlinked session file: ${targetPath}`);
  }
  if (!st.isFile()) {
    throw new Error(`Session path is not a regular file: ${targetPath}`);
  }
  return true;
}

function acquireSessionLock(
  sessionsDir,
  safeSessionId,
  timeoutMs = 3000,
  staleLockMs = 5000,
) {
  mkdirSync(sessionsDir, { recursive: true });
  const lockPath = join(sessionsDir, `.lock-${safeSessionId}`);
  const deadline = Date.now() + timeoutMs;

  while (true) {
    try {
      const fd = openSync(lockPath, "wx", 0o600);
      try {
        writeSync(fd, `${process.pid}\n`);
      } finally {
        closeSync(fd);
      }
      return () => {
        try {
          unlinkSync(lockPath);
        } catch {
          // Lock may already be removed.
        }
      };
    } catch (err) {
      if (!err || err.code !== "EEXIST") {
        throw err;
      }
      try {
        const st = statSync(lockPath);
        if (Date.now() - st.mtimeMs > staleLockMs) {
          unlinkSync(lockPath);
          continue;
        }
      } catch {
        // Lock disappeared between check and stat/unlink; retry immediately.
        continue;
      }
      if (Date.now() >= deadline) {
        throw new Error(`Timed out waiting for session lock: ${safeSessionId}`);
      }
      sleepSyncMs(10);
    }
  }
}

/**
 * Write JSON atomically via a sibling temporary file and rename.
 * @param {string} targetPath
 * @param {unknown} data
 */
export function writeJsonAtomic(targetPath, data) {
  assertNotSymlinkIfExists(targetPath);
  const dir = dirname(targetPath);
  mkdirSync(dir, { recursive: true });
  const tempPath = join(dir, `.tmp-${process.pid}-${randomUUID()}.json`);
  const payload = `${JSON.stringify(data, null, 2)}\n`;
  try {
    writeFileSync(tempPath, payload, "utf8");
    renameSync(tempPath, targetPath);
  } catch (err) {
    try {
      unlinkSync(tempPath);
    } catch {
      // Ignore cleanup errors.
    }
    throw err;
  }
}

/**
 * Read a single session file if present.
 * Returns `null` only on `ENOENT`; throws on symlink, permission, or parse errors.
 * @param {string} sessionId
 * @param {{ homeDir?: string }} [options]
 * @returns {object | null}
 */
export function readSession(sessionId, options = {}) {
  const { filePath } = getSessionFilePath(sessionId, options.homeDir);
  const exists = assertNotSymlinkIfExists(filePath);
  if (!exists) return null;

  const raw = readFileSync(filePath, "utf8");
  const parsed = JSON.parse(raw);
  if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
    throw new Error(`Invalid session JSON object in ${filePath}`);
  }
  return parsed;
}

/**
 * Persist a session document atomically.
 * @param {object} session
 * @param {{ homeDir?: string }} [options]
 * @returns {object}
 */
export function writeSession(session, options = {}) {
  const { filePath, safeSessionId } = getSessionFilePath(
    session.sessionId,
    options.homeDir,
  );
  const normalized = {
    ...session,
    schemaVersion: 1,
    sessionId: safeSessionId,
  };
  writeJsonAtomic(filePath, normalized);
  return normalized;
}

function toIso(ms, fallbackMs = Date.now()) {
  const safeMs = isValidDateMs(ms) ? ms : fallbackMs;
  return new Date(safeMs).toISOString();
}

function parseTimestampMs(value, fallbackMs) {
  if (isValidDateMs(value)) {
    return value;
  }
  if (typeof value === "string") {
    const parsed = Date.parse(value);
    if (isValidDateMs(parsed)) {
      return parsed;
    }
  }
  return fallbackMs;
}

function didProgressOrTransition(prevTask, nextValues) {
  if (!prevTask) return true;
  if (prevTask.status !== nextValues.status) {
    return true;
  }
  if (typeof prevTask.percent !== "number") {
    return true;
  }
  if (nextValues.percent !== prevTask.percent) {
    return true;
  }
  if (nextValues.stage && nextValues.stage !== prevTask.stage) {
    return true;
  }
  return false;
}

function resolveTaskIdentity(safeSessionId, rawTaskId) {
  if (rawTaskId === undefined || rawTaskId === null) {
    return {
      taskKey: "__implicit__",
      taskId: safeSessionId,
      defaultTitle: safeSessionId,
    };
  }
  const explicit = String(rawTaskId).trim();
  return {
    taskKey: `id:${explicit}`,
    taskId: `${safeSessionId}:${explicit}`,
    defaultTitle: sliceCodePoints(explicit, 80),
  };
}

/**
 * Insert or update a task inside a session atomically under a cross-process session lock.
 * Enforces bounded sample history (`maxSamples`, default 32).
 * @param {string} sessionId
 * @param {{
 *   percent: number,
 *   eta_minutes?: number,
 *   stage?: string,
 *   status?: string,
 *   task_id?: string,
 *   title?: string,
 *   agent?: string,
 *   cwd?: string | null,
 *   threadId?: string | null,
 *   runId?: string | null
 * }} input
 * @param {{ homeDir?: string, nowMs?: number, maxSamples?: number }} [options]
 * @returns {{ session: object, task: object }}
 */
export function upsertTaskProgress(sessionId, input, options = {}) {
  const nowMs = isValidDateMs(options.nowMs) ? options.nowMs : Date.now();
  const nowIso = toIso(nowMs);
  const maxSamples =
    typeof options.maxSamples === "number" && options.maxSamples > 0
      ? Math.floor(options.maxSamples)
      : MAX_SAMPLES;

  const { sessionsDir, safeSessionId } = getSessionFilePath(
    sessionId,
    options.homeDir,
  );
  const releaseLock = acquireSessionLock(sessionsDir, safeSessionId);

  try {
    const existingSession = readSession(safeSessionId, options);
    const { taskKey, taskId, defaultTitle } = resolveTaskIdentity(
      safeSessionId,
      input.task_id,
    );

    const existingTasks =
      existingSession &&
      existingSession.tasks &&
      typeof existingSession.tasks === "object" &&
      !Array.isArray(existingSession.tasks)
        ? existingSession.tasks
        : {};

    const prevTaskRaw = existingTasks[taskKey] ?? null;
    const isRestartFromTerminal =
      prevTaskRaw &&
      TERMINAL_STATUSES.has(prevTaskRaw.status) &&
      input.status !== "done" &&
      input.percent < 100;
    const prevTask = isRestartFromTerminal ? null : prevTaskRaw;

    const status =
      input.status ?? (input.percent === 100 ? "done" : "working");
    const stage =
      typeof input.stage === "string" && input.stage.trim().length > 0
        ? sliceCodePoints(input.stage.trim(), 48)
        : prevTask?.stage ?? null;
    const title =
      typeof input.title === "string" && input.title.trim().length > 0
        ? sliceCodePoints(input.title.trim(), 80)
        : prevTask?.title ?? defaultTitle;
    const etaMinutes =
      typeof input.eta_minutes === "number" && Number.isFinite(input.eta_minutes)
        ? input.eta_minutes
        : null;

    const prevPeak =
      typeof prevTask?.peakPercent === "number"
        ? prevTask.peakPercent
        : input.percent;
    const peakPercent = Math.max(prevPeak, input.percent);
    const scopeExpanded =
      !TERMINAL_STATUSES.has(status) &&
      (Boolean(prevTask?.scopeExpanded) || input.percent < prevPeak);

    const sample = {
      timestamp: nowIso,
      percent: input.percent,
      etaMinutes,
      stage,
      status,
    };

    const prevSamples = Array.isArray(prevTask?.samples) ? prevTask.samples : [];
    const nextSamples = [...prevSamples, sample].slice(-maxSamples);

    const progressed = didProgressOrTransition(prevTask, {
      percent: input.percent,
      stage,
      status,
    });

    const lastProgressAt = progressed
      ? nowIso
      : prevTask?.lastProgressAt ?? nowIso;

    const taskRecord = {
      id: taskId,
      taskKey,
      title,
      status,
      percent: input.percent,
      peakPercent,
      scopeExpanded,
      stage,
      etaMinutes,
      startedAt: prevTask?.startedAt ?? nowIso,
      updatedAt: nowIso,
      lastProgressAt,
      runId:
        input.runId !== undefined
          ? input.runId
          : prevTask?.runId ?? existingSession?.runId ?? null,
      samples: nextSamples,
    };

    const nextSession = {
      schemaVersion: 1,
      sessionId: safeSessionId,
      agent: input.agent ?? existingSession?.agent ?? "mcp",
      cwd: input.cwd !== undefined ? input.cwd : existingSession?.cwd ?? null,
      threadId:
        input.threadId !== undefined
          ? input.threadId
          : existingSession?.threadId ?? null,
      runId:
        input.runId !== undefined ? input.runId : existingSession?.runId ?? null,
      pid: existingSession?.pid ?? process.pid,
      createdAt: existingSession?.createdAt ?? nowIso,
      updatedAt: nowIso,
      tasks: {
        ...existingTasks,
        [taskKey]: taskRecord,
      },
    };

    const saved = writeSession(nextSession, options);
    return { session: saved, task: saved.tasks[taskKey] };
  } finally {
    releaseLock();
  }
}

/**
 * List all valid regular session files from disk.
 * @param {{ homeDir?: string }} [options]
 * @returns {object[]}
 */
export function listSessions(options = {}) {
  const sessionsDir = resolveSessionsDir(options.homeDir);
  let entries;
  try {
    entries = readdirSync(sessionsDir, { withFileTypes: true });
  } catch (err) {
    if (err && err.code === "ENOENT") {
      return [];
    }
    return [];
  }

  const sessions = [];
  for (const entry of entries) {
    if (!entry.isFile()) continue;
    if (
      !entry.name.endsWith(".json") ||
      entry.name.startsWith(".tmp-") ||
      entry.name.startsWith(".lock-")
    ) {
      continue;
    }
    const filePath = join(sessionsDir, entry.name);
    try {
      const st = lstatSync(filePath);
      if (st.isSymbolicLink() || !st.isFile()) continue;
      const raw = readFileSync(filePath, "utf8");
      const parsed = JSON.parse(raw);
      if (parsed && typeof parsed === "object" && !Array.isArray(parsed)) {
        sessions.push(parsed);
      }
    } catch {
      // Skip corrupt or transient unreadable files during listing.
    }
  }
  return sessions;
}

/**
 * Prune completed or stale session files from disk.
 * @param {{
 *   homeDir?: string,
 *   nowMs?: number,
 *   completedAfterMs?: number,
 *   staleAfterMs?: number
 * }} [options]
 * @returns {{ removed: string[], kept: string[] }}
 */
export function pruneSessions(options = {}) {
  const nowMs = isValidDateMs(options.nowMs) ? options.nowMs : Date.now();
  const completedAfterMs =
    typeof options.completedAfterMs === "number"
      ? options.completedAfterMs
      : DEFAULT_COMPLETED_PRUNE_MS;
  const staleAfterMs =
    typeof options.staleAfterMs === "number"
      ? options.staleAfterMs
      : DEFAULT_STALE_PRUNE_MS;

  const sessionsDir = resolveSessionsDir(options.homeDir);
  let entries;
  try {
    entries = readdirSync(sessionsDir, { withFileTypes: true });
  } catch (err) {
    if (err && err.code === "ENOENT") {
      return { removed: [], kept: [] };
    }
    return { removed: [], kept: [] };
  }

  const removed = [];
  const kept = [];

  for (const entry of entries) {
    if (!entry.isFile() || !entry.name.endsWith(".json")) continue;
    if (entry.name.startsWith(".tmp-") || entry.name.startsWith(".lock-")) {
      continue;
    }

    const filePath = join(sessionsDir, entry.name);
    let session = null;
    try {
      const st = lstatSync(filePath);
      if (st.isSymbolicLink() || !st.isFile()) continue;
      session = JSON.parse(readFileSync(filePath, "utf8"));
    } catch {
      continue;
    }

    const tasks =
      session?.tasks && typeof session.tasks === "object"
        ? Object.values(session.tasks)
        : [];
    const updatedMs = parseTimestampMs(session?.updatedAt, 0);
    const ageMs = Math.max(0, nowMs - updatedMs);

    const allTerminal =
      tasks.length > 0 &&
      tasks.every((task) => TERMINAL_STATUSES.has(task?.status));

    const shouldRemove =
      (allTerminal && ageMs >= completedAfterMs) || ageMs >= staleAfterMs;

    if (shouldRemove) {
      try {
        unlinkSync(filePath);
        removed.push(entry.name);
      } catch {
        kept.push(entry.name);
      }
    } else {
      kept.push(entry.name);
    }
  }

  return { removed, kept };
}
