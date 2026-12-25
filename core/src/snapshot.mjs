import {
  DEFAULT_ATTENTION_WINDOW_MS,
  DEFAULT_STALL_THRESHOLD_MS,
  evaluateTaskEta,
} from "./eta-engine.mjs";
import {
  isValidDateMs,
  listExternalSnapshots,
  listSessions,
  sanitizeDisplayText,
  sanitizeId,
} from "./store.mjs";
import { readT3State } from "./t3-adapter.mjs";

export const DEFAULT_TERMINAL_RETENTION_MS = 15 * 60 * 1000;
export const DEFAULT_EXTERNAL_TTL_MS = 30_000;
export const MIN_EXTERNAL_TTL_MS = 5_000;
export const MAX_EXTERNAL_TTL_MS = 300_000;
export const MAX_EXTERNAL_FUTURE_SKEW_MS = 60_000;

const TERMINAL_STATUSES = new Set(["done", "failed", "interrupted"]);
const VALID_TASK_STATUSES = new Set([
  "working",
  "waiting_user",
  "waiting_background",
  "done",
  "failed",
  "interrupted",
]);
const VALID_TASK_SOURCES = new Set(["mcp", "t3", "merged", "unknown"]);
const VALID_PERCENT_SOURCES = new Set(["mcp", "plan", "none"]);
const VALID_ETA_CONFIDENCES = new Set([
  "low",
  "medium",
  "stalled",
  "indeterminate",
]);
const SAFE_ENV_ID_RE = /^[A-Za-z0-9._:@-]{1,128}$/;

function sanitizeEnvironmentId(value) {
  if (typeof value !== "string") return null;
  const trimmed = value.trim();
  return SAFE_ENV_ID_RE.test(trimmed) ? trimmed : null;
}

function sanitizeExternalSubagent(sub) {
  if (!sub || typeof sub !== "object" || Array.isArray(sub)) return null;
  const rawId = typeof sub.id === "string" ? sub.id.trim() : "";
  if (!rawId) return null;
  const status = VALID_TASK_STATUSES.has(sub.status) ? sub.status : "working";
  const percent =
    typeof sub.percent === "number" && Number.isFinite(sub.percent)
      ? Math.max(0, Math.min(100, Math.round(sub.percent)))
      : null;
  const etaLabel =
    typeof sub.etaLabel === "string"
      ? sanitizeDisplayText(sub.etaLabel, 32) || null
      : null;
  const startedAt =
    typeof sub.startedAt === "string" && isValidDateMs(Date.parse(sub.startedAt))
      ? sub.startedAt
      : null;
  const updatedAt =
    typeof sub.updatedAt === "string" && isValidDateMs(Date.parse(sub.updatedAt))
      ? sub.updatedAt
      : null;
  return {
    id: rawId.slice(0, 256),
    title:
      sanitizeDisplayText(sub.title ?? rawId, 80) ||
      sanitizeDisplayText(rawId, 80) ||
      "subagent",
    agent: sanitizeDisplayText(sub.agent ?? "subagent", 48) || "subagent",
    status,
    percent,
    etaLabel,
    startedAt,
    updatedAt,
  };
}

function sanitizeExternalPlanStep(step, index) {
  if (!step || typeof step !== "object" || Array.isArray(step)) return null;
  const id = String(step.id ?? index).slice(0, 128);
  const text = sanitizeDisplayText(step.text ?? "", 120);
  const status =
    typeof step.status === "string"
      ? sanitizeDisplayText(step.status, 32) || "pending"
      : "pending";
  const durationMs =
    typeof step.durationMs === "number" &&
    Number.isFinite(step.durationMs) &&
    step.durationMs >= 0
      ? step.durationMs
      : null;
  return { id, text, status, durationMs };
}

/**
 * Validate and normalize already-evaluated external snapshot envelopes without re-running `eta-engine`.
 * Uses remote-clock delta + local cache age so cross-machine clock skew never prematurely drops unread items.
 */
function importExternalTasks(envelopes, { nowMs, terminalRetentionMs }) {
  const imported = [];
  const seenIds = new Set();

  for (const entry of envelopes) {
    const payload = entry?.payload;
    if (!payload || typeof payload !== "object") continue;
    if (payload.schemaVersion !== 1 || !Array.isArray(payload.tasks)) continue;

    // Require a valid local-receipt `fetchedAt` (falling back to `generatedAt` only if absent).
    const fetchedRaw =
      typeof payload.fetchedAt === "string"
        ? payload.fetchedAt
        : payload.generatedAt;
    const fetchedMs =
      typeof fetchedRaw === "string" ? Date.parse(fetchedRaw) : Number.NaN;
    if (!isValidDateMs(fetchedMs)) continue;
    if (fetchedMs > nowMs + MAX_EXTERNAL_FUTURE_SKEW_MS) continue;

    const rawTtl =
      typeof payload.ttlMs === "number" && Number.isFinite(payload.ttlMs)
        ? payload.ttlMs
        : DEFAULT_EXTERNAL_TTL_MS;
    const ttlMs = Math.min(
      MAX_EXTERNAL_TTL_MS,
      Math.max(MIN_EXTERNAL_TTL_MS, rawTtl),
    );
    const cacheAgeMs = Math.max(0, nowMs - fetchedMs);
    if (cacheAgeMs > ttlMs) continue;

    const remoteGeneratedMs =
      typeof payload.generatedAt === "string" &&
      isValidDateMs(Date.parse(payload.generatedAt))
        ? Date.parse(payload.generatedAt)
        : fetchedMs;

    const safeSourceKey = sanitizeId(entry.sourceKey, "external");
    const envelopeEnvId = sanitizeEnvironmentId(payload.environmentId);
    const envelopeEnvLabel =
      typeof payload.environmentLabel === "string"
        ? sanitizeDisplayText(payload.environmentLabel, 32) || null
        : null;

    for (const rawTask of payload.tasks) {
      if (!rawTask || typeof rawTask !== "object" || Array.isArray(rawTask)) {
        continue;
      }
      const rawId = typeof rawTask.id === "string" ? rawTask.id.trim() : "";
      if (!rawId) continue;
      if (!VALID_TASK_STATUSES.has(rawTask.status)) continue;
      if (!rawTask.eta || typeof rawTask.eta !== "object") continue;

      const status = rawTask.status;
      const seenByUser =
        typeof rawTask.seenByUser === "boolean" ? rawTask.seenByUser : null;

      const remoteUpdatedMs =
        typeof rawTask.updatedAt === "string" &&
        isValidDateMs(Date.parse(rawTask.updatedAt))
          ? Date.parse(rawTask.updatedAt)
          : remoteGeneratedMs;
      const remoteStartedMs =
        typeof rawTask.startedAt === "string" &&
        isValidDateMs(Date.parse(rawTask.startedAt))
          ? Date.parse(rawTask.startedAt)
          : remoteUpdatedMs;

      // Clock-skew-safe retention: remote age at generation time + local cache elapsed time.
      const remoteAgeMs = Math.max(0, remoteGeneratedMs - remoteUpdatedMs);
      const effectiveAgeMs = remoteAgeMs + cacheAgeMs;
      if (TERMINAL_STATUSES.has(status)) {
        if (seenByUser === true) continue;
        if (effectiveAgeMs > terminalRetentionMs) continue;
      }

      const namespacedId = `ext:${safeSourceKey}:${rawId}`.slice(0, 256);
      if (seenIds.has(namespacedId)) continue;
      seenIds.add(namespacedId);

      const source = VALID_TASK_SOURCES.has(rawTask.source)
        ? rawTask.source
        : "t3";
      const percent =
        typeof rawTask.percent === "number" && Number.isFinite(rawTask.percent)
          ? Math.max(0, Math.min(100, Math.round(rawTask.percent)))
          : null;
      const percentSource = VALID_PERCENT_SOURCES.has(rawTask.percentSource)
        ? rawTask.percentSource
        : "none";

      const etaConfidence = VALID_ETA_CONFIDENCES.has(rawTask.eta.confidence)
        ? rawTask.eta.confidence
        : "indeterminate";
      const etaLabel =
        sanitizeDisplayText(rawTask.eta.label ?? "estimating", 32) ||
        "estimating";
      const etaMin =
        typeof rawTask.eta.minMinutes === "number" &&
        Number.isFinite(rawTask.eta.minMinutes) &&
        rawTask.eta.minMinutes >= 0
          ? rawTask.eta.minMinutes
          : null;
      const etaMax =
        typeof rawTask.eta.maxMinutes === "number" &&
        Number.isFinite(rawTask.eta.maxMinutes) &&
        rawTask.eta.maxMinutes >= 0
          ? rawTask.eta.maxMinutes
          : null;

      const baseStalledForMs =
        typeof rawTask.stalledForMs === "number" &&
        Number.isFinite(rawTask.stalledForMs) &&
        rawTask.stalledForMs >= 0
          ? rawTask.stalledForMs
          : 0;
      const baseElapsedMs =
        typeof rawTask.elapsedMs === "number" &&
        Number.isFinite(rawTask.elapsedMs) &&
        rawTask.elapsedMs >= 0
          ? rawTask.elapsedMs
          : Math.max(0, remoteGeneratedMs - remoteStartedMs);

      const isActive = !TERMINAL_STATUSES.has(status);
      const adjustedElapsedMs = isActive
        ? baseElapsedMs + cacheAgeMs
        : baseElapsedMs;
      const adjustedStalledForMs =
        status === "working" ? baseStalledForMs + cacheAgeMs : 0;

      // Express updatedAt/startedAt on local clock using skew-free age deltas so UI relative age matches.
      const normalizedUpdatedIso = new Date(
        Math.max(0, nowMs - effectiveAgeMs),
      ).toISOString();
      const normalizedStartedIso = new Date(
        Math.max(0, nowMs - adjustedElapsedMs),
      ).toISOString();

      const subagents = Array.isArray(rawTask.subagents)
        ? rawTask.subagents.map(sanitizeExternalSubagent).filter(Boolean)
        : [];
      const planSteps = Array.isArray(rawTask.planSteps)
        ? rawTask.planSteps
            .map((step, index) => sanitizeExternalPlanStep(step, index))
            .filter(Boolean)
        : [];

      const taskEnvId =
        sanitizeEnvironmentId(rawTask.environmentId) ?? envelopeEnvId;
      const taskEnvLabel =
        (typeof rawTask.environmentLabel === "string"
          ? sanitizeDisplayText(rawTask.environmentLabel, 32) || null
          : null) ?? envelopeEnvLabel;

      const cleanThreadId =
        typeof rawTask.threadId === "string" &&
        rawTask.threadId.trim().length > 0
          ? rawTask.threadId.trim().slice(0, 512)
          : null;

      imported.push({
        id: namespacedId,
        source,
        title:
          sanitizeDisplayText(rawTask.title ?? rawId, 80) ||
          sanitizeDisplayText(rawId, 80) ||
          "Untitled task",
        agent: sanitizeDisplayText(rawTask.agent ?? "t3", 48) || "t3",
        status,
        percent,
        percentSource,
        stage:
          typeof rawTask.stage === "string"
            ? sanitizeDisplayText(rawTask.stage, 48) || null
            : null,
        eta: {
          label: etaLabel,
          minMinutes: etaMin,
          maxMinutes: etaMax,
          confidence: etaConfidence,
          scopeExpanded: Boolean(rawTask.eta.scopeExpanded),
        },
        stalled: status === "working" && Boolean(rawTask.stalled),
        stalledForMs: adjustedStalledForMs,
        elapsedMs: adjustedElapsedMs,
        startedAt: normalizedStartedIso,
        updatedAt: normalizedUpdatedIso,
        needsAttention: Boolean(rawTask.needsAttention),
        seenByUser,
        subagents,
        planSteps,
        // Never leak remote filesystem paths into local directory-open fallbacks.
        cwd: null,
        threadId: cleanThreadId,
        environmentId: taskEnvId,
        environmentLabel: taskEnvLabel,
        isRemote: true,
      });
    }
  }

  return imported;
}

function parseMs(value, fallback = 0) {
  if (isValidDateMs(value)) return value;
  if (typeof value === "string") {
    const parsed = Date.parse(value);
    if (isValidDateMs(parsed)) return parsed;
  }
  return fallback;
}

function deriveT3Stage(t3) {
  if (Array.isArray(t3.planSteps) && t3.planSteps.length > 0) {
    const inProgress = t3.planSteps.find((s) => s.status === "in_progress");
    if (inProgress?.text) {
      return sanitizeDisplayText(inProgress.text, 48) || null;
    }
  }
  if (t3.status === "waiting_user") return "Waiting for user input";
  if (t3.status === "waiting_background") return "Waiting on subagents";
  if (t3.status === "done") return "Completed";
  if (t3.status === "failed") return "Failed";
  if (t3.status === "interrupted") return "Interrupted";
  return null;
}

/**
 * Determine whether an MCP task and a T3 thread projection belong to the same run lifecycle.
 * Prevents stale completed MCP tasks from shadowing newer active T3 runs on the same thread.
 */
function canMergeMcpWithT3(mcpTask, session, t3) {
  const mcpRunId = mcpTask.runId ?? session.runId ?? null;
  if (mcpRunId && t3.runId) {
    return mcpRunId === t3.runId;
  }

  const mcpStatus = mcpTask.status ?? "working";
  const mcpIsTerminal = TERMINAL_STATUSES.has(mcpStatus);
  const t3IsTerminal = TERMINAL_STATUSES.has(t3.status);

  const mcpStartedMs = parseMs(mcpTask.startedAt ?? session.createdAt, 0);
  const mcpUpdatedMs = parseMs(mcpTask.updatedAt ?? session.updatedAt, mcpStartedMs);
  const t3StartedMs = parseMs(t3.startedAt, 0);
  const t3EndedOrUpdatedMs = parseMs(t3.completedAt ?? t3.updatedAt, t3StartedMs);

  // An old terminal MCP task must not claim a newer T3 run on the same thread.
  if (
    mcpIsTerminal &&
    t3StartedMs > mcpUpdatedMs + (t3IsTerminal ? 2000 : 0)
  ) {
    return false;
  }

  // An older terminal T3 run must not merge into a newer MCP task (working or done).
  if (t3IsTerminal && mcpStartedMs > t3EndedOrUpdatedMs + 2000) {
    return false;
  }

  return true;
}

function findUniqueT3ByCwd(t3List, mcpTask, session, matchedThreadIds) {
  if (!session.cwd) return null;
  const candidates = t3List.filter(
    (item) =>
      item.cwd === session.cwd &&
      !matchedThreadIds.has(item.threadId) &&
      canMergeMcpWithT3(mcpTask, session, item),
  );
  if (candidates.length === 1) {
    return candidates[0];
  }
  return null;
}

function mergeMcpAndT3(mcpTask, session, t3) {
  const mcpStartedMs = parseMs(mcpTask.startedAt ?? session.createdAt, 0);
  const mcpUpdatedMs = parseMs(mcpTask.updatedAt ?? session.updatedAt, mcpStartedMs);
  const t3StartedMs = parseMs(t3.startedAt, 0);
  const t3CompletedOrUpdatedMs = parseMs(
    t3.completedAt ?? t3.updatedAt,
    t3StartedMs,
  );

  let status = mcpTask.status ?? "working";
  let percent = mcpTask.percent;
  let updatedAt = mcpTask.updatedAt;
  let stage = mcpTask.stage ?? null;

  const t3IsTerminal = TERMINAL_STATUSES.has(t3.status);
  const mcpIsTerminal = TERMINAL_STATUSES.has(status);
  const t3HasActiveSubagent =
    Array.isArray(t3.subagents) &&
    t3.subagents.some(
      (sub) =>
        sub?.status === "working" ||
        sub?.status === "waiting_user" ||
        sub?.status === "waiting_background",
    );
  const mcpRunId = mcpTask.runId ?? session.runId ?? null;
  const sameExplicitRun = Boolean(mcpRunId && t3.runId && mcpRunId === t3.runId);
  const t3OverridesOptimisticDone =
    status === "done" &&
    (t3.status === "failed" || t3.status === "interrupted");

  if (
    (!mcpIsTerminal || t3OverridesOptimisticDone) &&
    t3IsTerminal &&
    (sameExplicitRun || t3CompletedOrUpdatedMs >= mcpStartedMs - 2000)
  ) {
    status = t3.status;
    if (t3.status === "done") {
      percent = 100;
    }
    if (t3CompletedOrUpdatedMs > mcpUpdatedMs) {
      updatedAt = t3.completedAt ?? t3.updatedAt;
    }
    if (t3OverridesOptimisticDone || !stage) {
      stage = deriveT3Stage(t3) ?? stage;
    }
  } else if (
    (!mcpIsTerminal || t3HasActiveSubagent) &&
    t3.status === "waiting_user"
  ) {
    status = "waiting_user";
    if (mcpIsTerminal || !stage) {
      stage = deriveT3Stage(t3) ?? "Waiting for user input";
    }
    if (t3CompletedOrUpdatedMs > mcpUpdatedMs) {
      updatedAt = t3.updatedAt ?? updatedAt;
    }
  } else if (
    (status === "working" || (mcpIsTerminal && t3HasActiveSubagent)) &&
    t3.status === "waiting_background"
  ) {
    status = "waiting_background";
    if (mcpIsTerminal || !stage) {
      stage = deriveT3Stage(t3) ?? "Waiting on subagents";
    }
    if (t3CompletedOrUpdatedMs > mcpUpdatedMs) {
      updatedAt = t3.updatedAt ?? updatedAt;
    }
  }

  const startedAt =
    mcpTask.startedAt && t3.startedAt
      ? parseMs(mcpTask.startedAt) <= parseMs(t3.startedAt)
        ? mcpTask.startedAt
        : t3.startedAt
      : mcpTask.startedAt ?? t3.startedAt;

  return {
    id: mcpTask.id,
    source: "merged",
    title: mcpTask.title || t3.title || mcpTask.id,
    agent:
      session.agent && session.agent !== "mcp"
        ? session.agent
        : t3.agent || session.agent || "mcp",
    status,
    percent,
    etaMinutes: mcpTask.etaMinutes ?? null,
    scopeExpanded: Boolean(mcpTask.scopeExpanded),
    stage,
    startedAt,
    updatedAt,
    lastProgressAt: mcpTask.lastProgressAt ?? updatedAt,
    acknowledged: Boolean(mcpTask.acknowledged),
    seenByUser:
      TERMINAL_STATUSES.has(status) && typeof t3.seenByUser === "boolean"
        ? t3.seenByUser
        : null,
    samples: Array.isArray(mcpTask.samples) ? mcpTask.samples : [],
    subagents: Array.isArray(t3.subagents) ? t3.subagents : [],
    planSteps: Array.isArray(t3.planSteps) ? t3.planSteps : [],
    cwd: session.cwd ?? t3.cwd ?? null,
    threadId: t3.threadId,
  };
}

/**
 * Build a `schemaVersion: 1` snapshot merging MCP sessions and read-only T3 projections.
 *
 * @param {{
 *   homeDir?: string,
 *   dbPath?: string,
 *   dataDir?: string,
 *   nowMs?: number,
 *   stallThresholdMs?: number,
 *   attentionWindowMs?: number,
 *   terminalRetentionMs?: number
 * }} [options]
 * @returns {Promise<{ schemaVersion: 1, generatedAt: string, tasks: Array<object> }>}
 */
export async function buildSnapshot(options = {}) {
  const nowMs = isValidDateMs(options.nowMs) ? options.nowMs : Date.now();
  const stallThresholdMs =
    typeof options.stallThresholdMs === "number" &&
    options.stallThresholdMs > 0
      ? options.stallThresholdMs
      : DEFAULT_STALL_THRESHOLD_MS;
  const attentionWindowMs =
    typeof options.attentionWindowMs === "number" &&
    options.attentionWindowMs >= 0
      ? options.attentionWindowMs
      : DEFAULT_ATTENTION_WINDOW_MS;
  const terminalRetentionMs =
    typeof options.terminalRetentionMs === "number" &&
    options.terminalRetentionMs >= 0
      ? options.terminalRetentionMs
      : DEFAULT_TERMINAL_RETENTION_MS;

  const includeExternal = options.includeExternal !== false;
  const readT3StateFn = options.readT3State ?? readT3State;
  const listExternalSnapshotsFn =
    options.listExternalSnapshots ?? listExternalSnapshots;
  const [sessions, rawT3State, externalEnvelopes] = await Promise.all([
    Promise.resolve(listSessions({ homeDir: options.homeDir })),
    readT3StateFn({
      dbPath: options.dbPath,
      dataDir: options.dataDir,
      busyTimeoutMs: options.busyTimeoutMs,
    }),
    includeExternal
      ? Promise.resolve(
          listExternalSnapshotsFn({
            homeDir: options.homeDir,
            externalDir: options.externalDir,
          }),
        )
      : Promise.resolve([]),
  ]);

  let t3State = rawT3State;
  const t3StateCache = options.t3StateCache;
  if (t3StateCache && typeof t3StateCache === "object") {
    const maxStaleErrors =
      typeof t3StateCache.maxStaleErrors === "number" &&
      t3StateCache.maxStaleErrors >= 0
        ? t3StateCache.maxStaleErrors
        : 5;
    if (rawT3State?.transientError) {
      t3StateCache.consecutiveErrors =
        (t3StateCache.consecutiveErrors ?? 0) + 1;
      if (
        t3StateCache.lastGood &&
        t3StateCache.consecutiveErrors <= maxStaleErrors
      ) {
        t3State = t3StateCache.lastGood;
      }
    } else {
      t3StateCache.consecutiveErrors = 0;
      t3StateCache.lastGood = rawT3State;
    }
  }

  const t3Projections = t3State.projections ?? [];
  const suppressedThreadIds = t3State.suppressedThreadIds ?? new Set();
  const t3ByThreadId = new Map(
    t3Projections.map((item) => [item.threadId, item]),
  );
  const matchedThreadIds = new Set();
  const rawTasks = [];

  for (const session of sessions) {
    const taskMap =
      session?.tasks && typeof session.tasks === "object" ? session.tasks : {};
    for (const mcpTask of Object.values(taskMap)) {
      if (!mcpTask || typeof mcpTask !== "object") continue;

      const explicitThreadId = mcpTask.threadId ?? session.threadId ?? null;
      if (explicitThreadId && suppressedThreadIds.has(explicitThreadId)) {
        continue;
      }
      const candidateByThread = explicitThreadId
        ? t3ByThreadId.get(explicitThreadId) ?? null
        : null;

      let matchedT3 = null;
      if (
        candidateByThread &&
        !matchedThreadIds.has(candidateByThread.threadId) &&
        canMergeMcpWithT3(mcpTask, session, candidateByThread)
      ) {
        matchedT3 = candidateByThread;
      } else if (!explicitThreadId && session.cwd) {
        matchedT3 = findUniqueT3ByCwd(
          t3Projections,
          mcpTask,
          session,
          matchedThreadIds,
        );
      }

      if (matchedT3) {
        matchedThreadIds.add(matchedT3.threadId);
        rawTasks.push(mergeMcpAndT3(mcpTask, session, matchedT3));
      } else {
        rawTasks.push({
          id: mcpTask.id,
          source: "mcp",
          title: mcpTask.title ?? mcpTask.id,
          agent: session.agent ?? "mcp",
          status: mcpTask.status ?? "working",
          percent: mcpTask.percent ?? null,
          etaMinutes: mcpTask.etaMinutes ?? null,
          scopeExpanded: Boolean(mcpTask.scopeExpanded),
          stage: mcpTask.stage ?? null,
          startedAt: mcpTask.startedAt ?? session.createdAt,
          updatedAt: mcpTask.updatedAt ?? session.updatedAt,
          lastProgressAt: mcpTask.lastProgressAt ?? mcpTask.updatedAt,
          acknowledged: Boolean(mcpTask.acknowledged),
          seenByUser: null,
          samples: Array.isArray(mcpTask.samples) ? mcpTask.samples : [],
          subagents: [],
          planSteps: [],
          cwd: session.cwd ?? null,
          threadId: explicitThreadId,
        });
      }
    }
  }

  for (const t3 of t3Projections) {
    if (matchedThreadIds.has(t3.threadId)) continue;
    rawTasks.push({
      id: `t3-${t3.threadId}`,
      source: "t3",
      title: t3.title,
      agent: t3.agent,
      status: t3.status,
      percent: null,
      etaMinutes: null,
      scopeExpanded: false,
      stage: deriveT3Stage(t3),
      startedAt: t3.startedAt,
      updatedAt: t3.updatedAt,
      lastProgressAt: t3.updatedAt,
      acknowledged: false,
      seenByUser: typeof t3.seenByUser === "boolean" ? t3.seenByUser : null,
      samples: [],
      subagents: t3.subagents,
      planSteps: t3.planSteps,
      cwd: t3.cwd,
      threadId: t3.threadId,
    });
  }

  const evaluatedLocal = rawTasks
    .map((task) => {
      try {
        const result = evaluateTaskEta(task, {
          nowMs,
          stallThresholdMs,
          attentionWindowMs,
        });
        return {
          ...result,
          environmentId: null,
          environmentLabel: null,
          isRemote: false,
        };
      } catch {
        return null;
      }
    })
    .filter(Boolean)
    .filter((task) => {
      if (!TERMINAL_STATUSES.has(task.status)) return true;
      if (task.seenByUser === true) return false;
      const ageMs = Math.max(0, nowMs - parseMs(task.updatedAt, nowMs));
      return ageMs <= terminalRetentionMs;
    });

  const externalTasks = includeExternal
    ? importExternalTasks(externalEnvelopes, { nowMs, terminalRetentionMs })
    : [];

  const evaluated = [...evaluatedLocal, ...externalTasks];

  function urgencyRank(task) {
    if (task.status === "waiting_user") return 0;
    if (task.stalled === true) return 1;
    if (
      (task.status === "failed" || task.status === "interrupted") &&
      (task.seenByUser === false ||
        (task.seenByUser === null && task.needsAttention === true))
    ) {
      return 2;
    }
    if (task.status === "working") return 3;
    if (task.status === "waiting_background") return 4;
    if (task.status === "done" && task.seenByUser === false) return 5;
    if (
      task.status === "done" &&
      task.seenByUser === null &&
      task.needsAttention === true
    ) {
      return 6;
    }
    return 7;
  }

  evaluated.sort((a, b) => {
    const rankDiff = urgencyRank(a) - urgencyRank(b);
    if (rankDiff !== 0) return rankDiff;

    if (urgencyRank(a) === 3) {
      const aExpanded = a.eta?.scopeExpanded === true ? 1 : 0;
      const bExpanded = b.eta?.scopeExpanded === true ? 1 : 0;
      if (aExpanded !== bExpanded) return bExpanded - aExpanded;

      const aMin =
        typeof a.eta?.minMinutes === "number" &&
        Number.isFinite(a.eta.minMinutes)
          ? a.eta.minMinutes
          : null;
      const bMin =
        typeof b.eta?.minMinutes === "number" &&
        Number.isFinite(b.eta.minMinutes)
          ? b.eta.minMinutes
          : null;
      if (aMin !== null && bMin !== null && aMin !== bMin) {
        return aMin - bMin;
      }
      if (aMin !== null && bMin === null) return -1;
      if (aMin === null && bMin !== null) return 1;
    }

    const updatedDiff = parseMs(b.updatedAt) - parseMs(a.updatedAt);
    if (updatedDiff !== 0) return updatedDiff;
    return a.id.localeCompare(b.id);
  });

  const snapshot = {
    schemaVersion: 1,
    generatedAt: new Date(nowMs).toISOString(),
    tasks: evaluated,
  };

  if (options.includeMeta === true) {
    snapshot.meta = {
      t3Status:
        rawT3State?.t3Status ??
        (rawT3State?.transientError ? "transient_error" : "ok"),
      environmentId: sanitizeEnvironmentId(rawT3State?.environmentId),
    };
  }

  return snapshot;
}

/**
 * Format a compact human-readable summary of a snapshot.
 * @param {{ tasks: Array<object> }} snapshot
 * @returns {string}
 */
export function formatSnapshotSummary(snapshot) {
  if (!snapshot?.tasks || snapshot.tasks.length === 0) {
    return "eta-bar: no active tasks";
  }

  return snapshot.tasks
    .map((task) => {
      const status =
        sanitizeDisplayText(task.status ?? "working", 32) || "working";
      const pct = task.percent !== null ? `${task.percent}%` : "--%";
      const etaLabel =
        sanitizeDisplayText(task.eta?.label ?? "estimating", 32) ||
        "estimating";
      const attention = task.needsAttention ? " [!]" : "";
      const expanded = task.eta?.scopeExpanded ? " (scope+)" : "";
      const cleanStage = task.stage
        ? sanitizeDisplayText(task.stage, 48)
        : "";
      const stage = cleanStage ? ` - ${cleanStage}` : "";
      const cleanTitle =
        sanitizeDisplayText(task.title ?? task.id ?? "Untitled task", 80) ||
        "Untitled task";
      return `[${status}] ${pct} (${etaLabel}${expanded}) ${cleanTitle}${stage}${attention}`;
    })
    .join("\n");
}
