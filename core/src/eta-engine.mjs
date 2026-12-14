import { isValidDateMs, sanitizeDisplayText } from "./store.mjs";

export const DEFAULT_STALL_THRESHOLD_MS = 180_000;
export const DEFAULT_ATTENTION_WINDOW_MS = 300_000;
export const MAX_EXTRAPOLATED_MINUTES = 1440;

const TERMINAL_STATUSES = new Set(["done", "failed", "interrupted"]);
const WAITING_STATUSES = new Set(["waiting_user", "waiting_background"]);

const COARSE_BANDS = [
  { maxExclusive: 1, label: "<1m", minMinutes: 0, maxMinutes: 1 },
  { maxExclusive: 3, label: "~1-3m", minMinutes: 1, maxMinutes: 3 },
  { maxExclusive: 6, label: "~3-6m", minMinutes: 3, maxMinutes: 6 },
  { maxExclusive: 10, label: "~6-10m", minMinutes: 6, maxMinutes: 10 },
  { maxExclusive: 20, label: "~10-20m", minMinutes: 10, maxMinutes: 20 },
  { maxExclusive: 40, label: "~20-40m", minMinutes: 20, maxMinutes: 40 },
  { maxExclusive: 60, label: "~40-60m", minMinutes: 40, maxMinutes: 60 },
  { maxExclusive: 120, label: "~1-2h", minMinutes: 60, maxMinutes: 120 },
  { maxExclusive: 240, label: "~2-4h", minMinutes: 120, maxMinutes: 240 },
  { maxExclusive: 480, label: "~4-8h", minMinutes: 240, maxMinutes: 480 },
  { maxExclusive: 720, label: "~8-12h", minMinutes: 480, maxMinutes: 720 },
  { maxExclusive: Infinity, label: "~12h+", minMinutes: 720, maxMinutes: null },
];

/**
 * Map a continuous minute estimate to an honest coarse ETA band.
 * @param {number} minutes
 * @returns {{ label: string, minMinutes: number, maxMinutes: number | null }}
 */
export function snapMinutesToBand(minutes) {
  const safeMinutes = Math.max(0, Number.isFinite(minutes) ? minutes : 0);
  for (const band of COARSE_BANDS) {
    if (safeMinutes < band.maxExclusive) {
      return {
        label: band.label,
        minMinutes: band.minMinutes,
        maxMinutes: band.maxMinutes,
      };
    }
  }
  return { label: "~12h+", minMinutes: 720, maxMinutes: null };
}

function parseMs(value, fallback = null) {
  if (isValidDateMs(value)) {
    return value;
  }
  if (typeof value === "string") {
    const parsed = Date.parse(value);
    if (isValidDateMs(parsed)) {
      return parsed;
    }
  }
  return fallback;
}

function toSafeIso(ms, fallbackMs) {
  const safeMs = isValidDateMs(ms) ? ms : fallbackMs;
  return new Date(safeMs).toISOString();
}

function clamp(value, min, max) {
  return Math.min(max, Math.max(min, value));
}

function subagentUrgencyRank(sub) {
  switch (sub?.status) {
    case "waiting_user":
      return 0;
    case "working":
      return 1;
    case "waiting_background":
      return 2;
    case "failed":
    case "interrupted":
      return 3;
    case "done":
      return 4;
    default:
      return 5;
  }
}

function normalizeSamples(rawSamples) {
  if (!Array.isArray(rawSamples)) return [];
  const normalized = [];
  for (const sample of rawSamples) {
    if (!sample || typeof sample !== "object") continue;
    const ts = parseMs(sample.timestamp ?? sample.updatedAt, null);
    if (ts === null) continue;
    normalized.push({
      timestampMs: ts,
      percent:
        typeof sample.percent === "number" && Number.isFinite(sample.percent)
          ? clamp(sample.percent, 0, 100)
          : null,
      etaMinutes:
        typeof sample.etaMinutes === "number" &&
        Number.isFinite(sample.etaMinutes) &&
        sample.etaMinutes >= 0
          ? sample.etaMinutes
          : typeof sample.eta_minutes === "number" &&
              Number.isFinite(sample.eta_minutes) &&
              sample.eta_minutes >= 0
            ? sample.eta_minutes
            : null,
      stage:
        typeof sample.stage === "string"
          ? sanitizeDisplayText(sample.stage, 48) || null
          : null,
      status: typeof sample.status === "string" ? sample.status : "working",
    });
  }
  normalized.sort((a, b) => a.timestampMs - b.timestampMs);
  return normalized;
}

/**
 * Inspect sample history for scope expansion (`percent` dropping below an earlier peak).
 * @param {Array<{ percent: number | null }>} samples
 * @param {boolean} [persistedFlag]
 * @returns {boolean}
 */
export function detectScopeExpansion(samples, persistedFlag = false) {
  if (persistedFlag) return true;
  let peak = -1;
  for (const sample of samples) {
    if (typeof sample.percent !== "number") continue;
    if (sample.percent < peak) {
      return true;
    }
    if (sample.percent > peak) {
      peak = sample.percent;
    }
  }
  return false;
}

/**
 * Compute the timestamp of the last forward progress (or active stage/scope transition).
 * Identical repeated heartbeats do not advance this timestamp.
 * @param {Array<{ timestampMs: number, percent: number | null, stage: string | null, status: string }>} samples
 * @param {number | null} explicitLastProgressMs
 * @param {number} fallbackMs
 * @returns {number}
 */
function resolveLastProgressMs(samples, explicitLastProgressMs, fallbackMs) {
  if (samples.length === 0) {
    return explicitLastProgressMs ?? fallbackMs;
  }

  let lastProgressMs = samples[0].timestampMs;
  let allSameSinceFirst = true;

  for (let i = 1; i < samples.length; i += 1) {
    const prev = samples[i - 1];
    const curr = samples[i];
    const statusChanged = curr.status !== prev.status;
    const percentChanged =
      curr.percent !== null &&
      prev.percent !== null &&
      curr.percent !== prev.percent;
    const stageChanged = Boolean(curr.stage) && curr.stage !== prev.stage;

    if (statusChanged || percentChanged || stageChanged) {
      lastProgressMs = curr.timestampMs;
      allSameSinceFirst = false;
    }
  }

  if (
    allSameSinceFirst &&
    explicitLastProgressMs !== null &&
    explicitLastProgressMs < samples[0].timestampMs
  ) {
    return explicitLastProgressMs;
  }

  return lastProgressMs;
}

/**
 * Extrapolate remaining minutes from monotonic post-expansion percent samples.
 * @param {Array<{ timestampMs: number, percent: number | null }>} samples
 * @param {number} currentPercent
 * @returns {{ minutes: number, deltaPercent: number } | null}
 */
function computeVelocityMinutes(samples, currentPercent) {
  if (samples.length < 2 || currentPercent <= 0 || currentPercent >= 100) {
    return null;
  }

  // Start segment after the latest scope drop so pre-expansion rate does not bias forward ETA.
  let segmentStartIdx = 0;
  for (let i = 1; i < samples.length; i += 1) {
    const prevP = samples[i - 1].percent;
    const currP = samples[i].percent;
    if (prevP !== null && currP !== null && currP < prevP) {
      segmentStartIdx = i;
    }
  }

  const first = samples[segmentStartIdx];
  let latest = null;
  for (let i = samples.length - 1; i > segmentStartIdx; i -= 1) {
    if (samples[i].percent !== null) {
      latest = samples[i];
      break;
    }
  }

  if (!first || !latest || first.percent === null || latest.percent === null) {
    return null;
  }

  const deltaPercent = latest.percent - first.percent;
  const deltaMinutes = (latest.timestampMs - first.timestampMs) / 60_000;
  if (deltaPercent <= 0 || deltaMinutes < 0.05) {
    return null;
  }

  const ratePerMinute = deltaPercent / deltaMinutes;
  if (!Number.isFinite(ratePerMinute) || ratePerMinute <= 0) {
    return null;
  }

  const remainingPercent = Math.max(0, 100 - currentPercent);
  const rawMinutes = remainingPercent / ratePerMinute;
  return {
    minutes: clamp(rawMinutes, 0.2, MAX_EXTRAPOLATED_MINUTES),
    deltaPercent,
  };
}

/**
 * Compute percent and percentSource from MCP input or planSteps fallback.
 * @param {number | null} explicitPercent
 * @param {Array<{ status: string }>} planSteps
 * @param {string} status
 * @returns {{ percent: number | null, percentSource: "mcp" | "plan" | "none" }}
 */
function resolvePercent(explicitPercent, planSteps, status) {
  if (typeof explicitPercent === "number" && Number.isFinite(explicitPercent)) {
    return {
      percent: Math.round(clamp(explicitPercent, 0, 100)),
      percentSource: "mcp",
    };
  }

  if (Array.isArray(planSteps) && planSteps.length > 0) {
    const completed = planSteps.filter(
      (step) => step?.status === "completed" || step?.status === "done",
    ).length;
    return {
      percent: Math.round((completed / planSteps.length) * 100),
      percentSource: "plan",
    };
  }

  if (status === "done") {
    return { percent: 100, percentSource: "none" };
  }

  return { percent: null, percentSource: "none" };
}

/**
 * Estimate remaining minutes from planSteps durations or elapsed ratio when no MCP velocity exists.
 * @param {Array<{ status: string, durationMs?: number | null }>} planSteps
 * @param {number | null} percent
 * @param {number} elapsedMs
 * @returns {number | null}
 */
function computePlanOrElapsedFallbackMinutes(planSteps, percent, elapsedMs) {
  if (Array.isArray(planSteps) && planSteps.length > 0) {
    const completedSteps = planSteps.filter(
      (step) => step?.status === "completed" || step?.status === "done",
    );
    const remainingCount = planSteps.length - completedSteps.length;
    if (remainingCount <= 0) return 0.25;

    const timedDurations = completedSteps
      .map((s) => s.durationMs)
      .filter((d) => typeof d === "number" && Number.isFinite(d) && d > 0);
    if (timedDurations.length > 0) {
      const avgMs =
        timedDurations.reduce((sum, d) => sum + d, 0) / timedDurations.length;
      const timedEstimateMs = avgMs * remainingCount;
      const elapsedFloorMs =
        elapsedMs > 0
          ? elapsedMs * (remainingCount / (completedSteps.length + 1))
          : 0;
      return clamp(
        Math.max(timedEstimateMs, elapsedFloorMs) / 60_000,
        0.25,
        MAX_EXTRAPOLATED_MINUTES,
      );
    }
  }

  if (
    typeof percent === "number" &&
    percent > 0 &&
    percent < 100 &&
    elapsedMs >= 15_000
  ) {
    const elapsedMin = elapsedMs / 60_000;
    return clamp(
      elapsedMin * ((100 - percent) / percent),
      0.25,
      MAX_EXTRAPOLATED_MINUTES,
    );
  }

  return null;
}

/**
 * Evaluate rough ETA, coarse band, scope expansion, stall state, and attention state for a task.
 * Pure and deterministic given `options.nowMs`.
 *
 * @param {object} task
 * @param {{
 *   nowMs?: number,
 *   stallThresholdMs?: number,
 *   attentionWindowMs?: number
 * }} [options]
 * @returns {object}
 */
export function evaluateTaskEta(task, options = {}) {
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

  const status = typeof task.status === "string" ? task.status : "working";
  const samples = normalizeSamples(task.samples);
  const planSteps = Array.isArray(task.planSteps) ? task.planSteps : [];
  const subagents = Array.isArray(task.subagents) ? task.subagents : [];

  const startedMs =
    parseMs(task.startedAt, null) ??
    samples[0]?.timestampMs ??
    parseMs(task.updatedAt, nowMs);
  const updatedMs =
    parseMs(task.updatedAt, null) ??
    samples[samples.length - 1]?.timestampMs ??
    startedMs;
  const elapsedMs = Math.max(0, nowMs - startedMs);

  const explicitPercent =
    typeof task.percent === "number" && Number.isFinite(task.percent)
      ? task.percent
      : samples.length > 0
        ? samples[samples.length - 1].percent
        : null;

  const { percent, percentSource } = resolvePercent(
    explicitPercent,
    planSteps,
    status,
  );

  const isTerminal = TERMINAL_STATUSES.has(status);
  const scopeExpanded =
    !isTerminal && detectScopeExpansion(samples, Boolean(task.scopeExpanded));

  const explicitLastProgressMs = parseMs(task.lastProgressAt, null);
  const lastProgressMs = resolveLastProgressMs(
    samples,
    explicitLastProgressMs,
    updatedMs,
  );

  const rawStalledForMs =
    status === "working" ? Math.max(0, nowMs - lastProgressMs) : 0;
  const stalled =
    status === "working" && rawStalledForMs >= stallThresholdMs;
  const stalledForMs = status === "working" ? rawStalledForMs : 0;

  const seenByUser =
    typeof task.seenByUser === "boolean" ? task.seenByUser : null;

  let needsAttention = false;
  if (status === "waiting_user" || stalled) {
    needsAttention = true;
  } else if (isTerminal) {
    if (seenByUser === true) {
      needsAttention = false;
    } else if (seenByUser === false) {
      needsAttention = true;
    } else {
      needsAttention =
        !task.acknowledged &&
        Math.max(0, nowMs - updatedMs) <= attentionWindowMs;
    }
  }

  let eta;

  if (isTerminal) {
    eta = {
      label: "done",
      minMinutes: null,
      maxMinutes: null,
      confidence: "indeterminate",
      scopeExpanded: false,
    };
  } else if (WAITING_STATUSES.has(status)) {
    eta = {
      label: "waiting",
      minMinutes: null,
      maxMinutes: null,
      confidence: "indeterminate",
      scopeExpanded,
    };
  } else if (stalled) {
    eta = {
      label: "stalled",
      minMinutes: null,
      maxMinutes: null,
      confidence: "stalled",
      scopeExpanded,
    };
  } else {
    // Active working task: combine decayed explicit eta_minutes and velocity extrapolation.
    let explicitMinutes = null;
    let explicitReportedAtMs = updatedMs;

    if (
      typeof task.etaMinutes === "number" &&
      Number.isFinite(task.etaMinutes) &&
      task.etaMinutes >= 0
    ) {
      explicitMinutes = task.etaMinutes;
    } else if (
      typeof task.eta_minutes === "number" &&
      Number.isFinite(task.eta_minutes) &&
      task.eta_minutes >= 0
    ) {
      explicitMinutes = task.eta_minutes;
    } else {
      for (let i = samples.length - 1; i >= 0; i -= 1) {
        if (samples[i].etaMinutes !== null) {
          explicitMinutes = samples[i].etaMinutes;
          explicitReportedAtMs = samples[i].timestampMs;
          break;
        }
      }
    }

    let decayedExplicit = null;
    if (explicitMinutes !== null) {
      if (explicitMinutes === 0) {
        decayedExplicit = percent === 100 ? 0 : 0.5;
      } else {
        const elapsedSinceReportMin = Math.max(
          0,
          (nowMs - explicitReportedAtMs) / 60_000,
        );
        decayedExplicit = Math.max(
          explicitMinutes * 0.25,
          explicitMinutes - elapsedSinceReportMin * 0.75,
        );
      }
    }

    const velocity =
      percentSource === "mcp" && percent !== null
        ? computeVelocityMinutes(samples, percent)
        : null;

    let combinedMinutes = null;
    let confidence = "indeterminate";

    if (decayedExplicit !== null && velocity !== null) {
      combinedMinutes = 0.6 * decayedExplicit + 0.4 * velocity.minutes;
      confidence = "medium";
    } else if (decayedExplicit !== null) {
      combinedMinutes = decayedExplicit;
      confidence = "medium";
    } else if (velocity !== null) {
      combinedMinutes = velocity.minutes;
      confidence = velocity.deltaPercent >= 5 ? "medium" : "low";
    } else if (percent === 100) {
      combinedMinutes = 0.25;
      confidence = "low";
    } else {
      const fallbackMinutes = computePlanOrElapsedFallbackMinutes(
        planSteps,
        percent,
        elapsedMs,
      );
      if (fallbackMinutes !== null) {
        combinedMinutes = fallbackMinutes;
        confidence = "low";
      }
    }

    if (combinedMinutes !== null) {
      const band = snapMinutesToBand(combinedMinutes);
      eta = {
        label: band.label,
        minMinutes: band.minMinutes,
        maxMinutes: band.maxMinutes,
        confidence,
        scopeExpanded,
      };
    } else {
      eta = {
        label: "estimating",
        minMinutes: null,
        maxMinutes: null,
        confidence: "indeterminate",
        scopeExpanded,
      };
    }
  }

  const cleanTitle =
    sanitizeDisplayText(task.title ?? task.id ?? "Untitled task", 80) ||
    sanitizeDisplayText(task.id ?? "", 80) ||
    "Untitled task";
  const cleanStage =
    typeof task.stage === "string" ? sanitizeDisplayText(task.stage, 48) : "";
  const cleanPlanSteps = planSteps.map((step) =>
    step && typeof step === "object"
      ? {
          ...step,
          text: sanitizeDisplayText(step.text ?? "", 120),
        }
      : step,
  );
  const cleanSubagents = subagents
    .filter((sub) => sub && typeof sub === "object")
    .map((sub) => ({
      ...sub,
      title:
        sanitizeDisplayText(sub.title ?? sub.id ?? "", 80) ||
        sanitizeDisplayText(sub.id ?? "", 80),
      agent: sanitizeDisplayText(sub.agent ?? "subagent", 48) || "subagent",
    }))
    .sort((a, b) => {
      const rankDiff = subagentUrgencyRank(a) - subagentUrgencyRank(b);
      if (rankDiff !== 0) return rankDiff;
      const aMs = parseMs(a.updatedAt ?? a.startedAt, 0);
      const bMs = parseMs(b.updatedAt ?? b.startedAt, 0);
      if (aMs !== bMs) return bMs - aMs;
      return String(a.id ?? "").localeCompare(String(b.id ?? ""));
    });

  return {
    id: String(task.id ?? "unknown"),
    source: task.source ?? "mcp",
    title: cleanTitle,
    agent: sanitizeDisplayText(task.agent ?? "mcp", 48) || "mcp",
    status,
    percent,
    percentSource,
    stage: cleanStage.length > 0 ? cleanStage : null,
    eta,
    stalled,
    stalledForMs,
    elapsedMs,
    startedAt: toSafeIso(startedMs, nowMs),
    updatedAt: toSafeIso(updatedMs, nowMs),
    needsAttention,
    seenByUser,
    subagents: cleanSubagents,
    planSteps: cleanPlanSteps,
    cwd: task.cwd ?? null,
    threadId: task.threadId ?? null,
  };
}
