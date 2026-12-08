import { randomUUID } from "node:crypto";
import {
  countCodePoints,
  sanitizeDisplayText,
  sanitizeId,
  upsertTaskProgress,
} from "./store.mjs";

export const DEFAULT_MAX_LINE_BYTES = 262_144;

const HAS_CONTROL_CHARS_RE = /[\x00-\x1f\x7f-\x9f]/;
const HAS_NUL_CR_LF_RE = /[\x00\r\n]/;

const ALLOWED_STATUSES = new Set([
  "working",
  "waiting_user",
  "waiting_background",
  "done",
]);

export const SUPPORTED_PROTOCOL_VERSIONS = new Set([
  "2025-11-25",
  "2025-06-18",
  "2025-03-26",
  "2024-11-05",
]);
export const DEFAULT_PROTOCOL_VERSION = "2025-11-25";

export const REPORT_PROGRESS_TOOL = {
  name: "report_progress",
  description:
    "Report rough task completion percentage, optional remaining minutes, current short stage, and status to eta-bar.",
  inputSchema: {
    type: "object",
    required: ["percent"],
    additionalProperties: false,
    properties: {
      percent: {
        type: "integer",
        minimum: 0,
        maximum: 100,
        description:
          "Rough completion estimate (0..100). Lower it if scope turns out larger.",
      },
      eta_minutes: {
        type: "number",
        minimum: 0,
        description: "Rough estimated minutes remaining for this task.",
      },
      stage: {
        type: "string",
        maxLength: 48,
        description:
          "Brief phrase describing the current step (max 48 chars).",
      },
      status: {
        type: "string",
        enum: ["working", "waiting_user", "waiting_background", "done"],
        description:
          "Task status. Defaults to 'working' (or 'done' when percent === 100).",
      },
      task_id: {
        type: "string",
        minLength: 1,
        maxLength: 128,
        description:
          "Optional identifier to disambiguate concurrent tasks sharing one MCP process.",
      },
      title: {
        type: "string",
        maxLength: 80,
        description: "Optional human-readable task title (max 80 chars).",
      },
    },
  },
};

/**
 * Validate `report_progress` arguments against docs/ARCHITECTURE.md and published inputSchema.
 * Uses Unicode code point length so multi-byte characters match JSON Schema semantics.
 * @param {unknown} rawArgs
 * @returns {{ ok: true, value: object } | { ok: false, error: string }}
 */
export function validateReportProgressArgs(rawArgs) {
  if (!rawArgs || typeof rawArgs !== "object" || Array.isArray(rawArgs)) {
    return { ok: false, error: "Arguments must be a JSON object." };
  }

  const allowedKeys = new Set([
    "percent",
    "eta_minutes",
    "stage",
    "status",
    "task_id",
    "title",
  ]);
  for (const key of Object.keys(rawArgs)) {
    if (!allowedKeys.has(key)) {
      return { ok: false, error: `Unknown argument: ${key}` };
    }
  }

  const { percent, eta_minutes, stage, status, task_id, title } = rawArgs;

  if (!Number.isInteger(percent) || percent < 0 || percent > 100) {
    return {
      ok: false,
      error: "`percent` is required and must be an integer between 0 and 100.",
    };
  }

  if (
    eta_minutes !== undefined &&
    (typeof eta_minutes !== "number" ||
      !Number.isFinite(eta_minutes) ||
      eta_minutes < 0)
  ) {
    return {
      ok: false,
      error: "`eta_minutes` must be a non-negative finite number.",
    };
  }

  let normalizedStage;
  if (stage !== undefined) {
    if (typeof stage !== "string") {
      return { ok: false, error: "`stage` must be a string." };
    }
    normalizedStage = stage.trim();
    if (countCodePoints(normalizedStage) > 48) {
      return {
        ok: false,
        error: "`stage` must be at most 48 characters.",
      };
    }
  }

  let normalizedTitle;
  if (title !== undefined) {
    if (typeof title !== "string") {
      return { ok: false, error: "`title` must be a string." };
    }
    normalizedTitle = title.trim();
    if (countCodePoints(normalizedTitle) > 80) {
      return {
        ok: false,
        error: "`title` must be at most 80 characters.",
      };
    }
  }

  let normalizedTaskId;
  if (task_id !== undefined) {
    if (typeof task_id !== "string") {
      return { ok: false, error: "`task_id` must be a string." };
    }
    normalizedTaskId = task_id.trim();
    const len = countCodePoints(normalizedTaskId);
    if (len < 1 || len > 128) {
      return {
        ok: false,
        error: "`task_id` must be between 1 and 128 characters.",
      };
    }
  }

  if (status !== undefined && !ALLOWED_STATUSES.has(status)) {
    return {
      ok: false,
      error:
        "`status` must be one of: working, waiting_user, waiting_background, done.",
    };
  }

  const resolvedStatus = status ?? (percent === 100 ? "done" : "working");

  return {
    ok: true,
    value: {
      percent,
      eta_minutes,
      stage: normalizedStage,
      status: resolvedStatus,
      task_id: normalizedTaskId,
      title: normalizedTitle,
    },
  };
}

function isPlainObject(value) {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    return false;
  }
  const proto = Object.getPrototypeOf(value);
  return proto === Object.prototype || proto === null;
}

function isValidRequestId(id) {
  if (typeof id === "string") return true;
  if (typeof id === "number") return Number.isSafeInteger(id);
  return false;
}

function sanitizeAgentName(raw) {
  if (typeof raw !== "string") return null;
  const cleaned = sanitizeDisplayText(raw, 48);
  return cleaned.length > 0 ? cleaned : null;
}

function sanitizeEnvIdentity(raw) {
  if (typeof raw !== "string") return null;
  if (HAS_CONTROL_CHARS_RE.test(raw)) return null;
  const trimmed = raw.trim();
  if (!trimmed || countCodePoints(trimmed) > 128) return null;
  return trimmed;
}

function sanitizeEnvCwd(raw) {
  if (typeof raw !== "string") return null;
  if (HAS_NUL_CR_LF_RE.test(raw)) return null;
  const trimmed = raw.trim();
  if (!trimmed || countCodePoints(trimmed) > 4096) return null;
  return trimmed;
}

function defaultSessionId() {
  const envId = sanitizeEnvIdentity(process.env.ETA_BAR_SESSION_ID);
  if (envId) {
    try {
      sanitizeId(envId);
      return envId;
    } catch {
      // Fall through to generated session id if env value is unsafe.
    }
  }
  return `mcp-${process.pid}-${randomUUID().slice(0, 8)}`;
}

function defaultAgentName() {
  return sanitizeAgentName(process.env.ETA_BAR_AGENT);
}

function defaultThreadId() {
  return sanitizeEnvIdentity(
    process.env.ETA_BAR_THREAD_ID ?? process.env.T3_THREAD_ID ?? null,
  );
}

function defaultRunId() {
  return sanitizeEnvIdentity(
    process.env.ETA_BAR_RUN_ID ?? process.env.T3_RUN_ID ?? null,
  );
}

function defaultCwd() {
  const envCwd = process.env.ETA_BAR_CWD;
  if (typeof envCwd === "string" && envCwd.trim().length > 0) {
    return sanitizeEnvCwd(envCwd);
  }
  return sanitizeEnvCwd(process.cwd());
}

/**
 * Create a JSON-RPC 2.0 MCP message handler bound to a persistent session.
 * @param {{
 *   sessionId?: string,
 *   homeDir?: string,
 *   agent?: string | null,
 *   cwd?: string | null,
 *   threadId?: string | null,
 *   runId?: string | null,
 *   nowFn?: () => number
 * }} [options]
 */
export function createMcpHandler(options = {}) {
  const sessionId = options.sessionId ?? defaultSessionId();
  let agent = sanitizeAgentName(options.agent) ?? defaultAgentName() ?? "mcp";
  const cwd = options.cwd !== undefined ? options.cwd : defaultCwd();
  const threadId =
    options.threadId !== undefined ? options.threadId : defaultThreadId();
  const runId = options.runId !== undefined ? options.runId : defaultRunId();
  const homeDir = options.homeDir;
  const nowFn = options.nowFn ?? (() => Date.now());

  return async function handleMessage(msg) {
    if (!isPlainObject(msg) || msg.jsonrpc !== "2.0") {
      return {
        jsonrpc: "2.0",
        id: isPlainObject(msg) && isValidRequestId(msg.id) ? msg.id : null,
        error: { code: -32600, message: "Invalid Request" },
      };
    }

    const hasId = Object.hasOwn(msg, "id") && msg.id !== undefined;
    if (hasId && !isValidRequestId(msg.id)) {
      return {
        jsonrpc: "2.0",
        id: null,
        error: { code: -32600, message: "Invalid Request" },
      };
    }

    const method = msg.method;
    if (typeof method !== "string" || method.length === 0) {
      return {
        jsonrpc: "2.0",
        id: hasId ? msg.id : null,
        error: { code: -32600, message: "Invalid Request" },
      };
    }

    // Notifications (no id) never return a JSON-RPC response.
    if (!hasId) {
      return null;
    }

    if (method === "initialize") {
      const clientName = msg.params?.clientInfo?.name;
      if (
        !sanitizeAgentName(options.agent) &&
        !defaultAgentName() &&
        typeof clientName === "string"
      ) {
        const sanitizedClient = sanitizeAgentName(clientName);
        if (sanitizedClient) {
          agent = sanitizedClient;
        }
      }
      const requestedVersion =
        typeof msg.params?.protocolVersion === "string"
          ? msg.params.protocolVersion.trim()
          : "";
      const negotiatedVersion = SUPPORTED_PROTOCOL_VERSIONS.has(
        requestedVersion,
      )
        ? requestedVersion
        : DEFAULT_PROTOCOL_VERSION;

      return {
        jsonrpc: "2.0",
        id: msg.id,
        result: {
          protocolVersion: negotiatedVersion,
          capabilities: {
            tools: { listChanged: false },
          },
          serverInfo: {
            name: "eta-bar",
            version: "0.2.0",
          },
        },
      };
    }

    if (method === "ping") {
      return {
        jsonrpc: "2.0",
        id: msg.id,
        result: {},
      };
    }

    if (method === "tools/list") {
      return {
        jsonrpc: "2.0",
        id: msg.id,
        result: {
          tools: [REPORT_PROGRESS_TOOL],
        },
      };
    }

    if (method === "tools/call") {
      const toolName = msg.params?.name;
      if (toolName !== "report_progress") {
        return {
          jsonrpc: "2.0",
          id: msg.id,
          error: {
            code: -32602,
            message: `Unknown tool: ${String(toolName)}`,
          },
        };
      }

      const validation = validateReportProgressArgs(msg.params?.arguments);
      if (!validation.ok) {
        return {
          jsonrpc: "2.0",
          id: msg.id,
          result: {
            content: [{ type: "text", text: `eta-bar:error ${validation.error}` }],
            isError: true,
          },
        };
      }

      upsertTaskProgress(
        sessionId,
        {
          ...validation.value,
          agent,
          cwd,
          threadId,
          runId,
        },
        {
          homeDir,
          nowMs: nowFn(),
        },
      );

      return {
        jsonrpc: "2.0",
        id: msg.id,
        result: {
          content: [{ type: "text", text: "eta-bar:ok" }],
          isError: false,
        },
      };
    }

    return {
      jsonrpc: "2.0",
      id: msg.id,
      error: {
        code: -32601,
        message: `Method not found: ${method}`,
      },
    };
  };
}

function waitForDrain(stream) {
  if (!stream.writable || stream.destroyed || stream.writableEnded) {
    return Promise.resolve();
  }
  return new Promise((resolve) => {
    const cleanup = () => {
      stream.off("drain", onDone);
      stream.off("close", onDone);
      stream.off("error", onDone);
      stream.off("finish", onDone);
    };
    const onDone = () => {
      cleanup();
      resolve();
    };
    stream.once("drain", onDone);
    stream.once("close", onDone);
    stream.once("error", onDone);
    stream.once("finish", onDone);
  });
}

/**
 * Start the stdio JSON-RPC 2.0 MCP server loop with bounded byte-chunked framing.
 * @param {{
 *   stdin?: NodeJS.ReadableStream,
 *   stdout?: NodeJS.WritableStream,
 *   maxLineBytes?: number,
 *   sessionId?: string,
 *   homeDir?: string,
 *   agent?: string | null,
 *   cwd?: string | null,
 *   threadId?: string | null,
 *   runId?: string | null,
 *   nowFn?: () => number
 * }} [options]
 * @returns {Promise<void>}
 */
export function startMcpServer(options = {}) {
  const input = options.stdin ?? process.stdin;
  const output = options.stdout ?? process.stdout;
  const maxLineBytes =
    Number.isInteger(options.maxLineBytes) && options.maxLineBytes > 0
      ? options.maxLineBytes
      : DEFAULT_MAX_LINE_BYTES;
  const handleMessage = createMcpHandler(options);

  const incomingChunks = [];
  let lineChunks = [];
  let currentLineBytes = 0;
  let discardingOversized = false;
  let ended = false;
  let processing = false;
  let settled = false;

  const writeResponse = async (response) => {
    if (!response) return;
    if (output.destroyed || output.writableEnded || !output.writable) return;
    const serialized = `${JSON.stringify(response)}\n`;
    if (!output.write(serialized)) {
      await waitForDrain(output);
    }
  };

  const dispatchLine = async (rawBuffer) => {
    const trimmed = rawBuffer.toString("utf8").trim();
    if (!trimmed) return;

    let parsed;
    try {
      parsed = JSON.parse(trimmed);
    } catch {
      await writeResponse({
        jsonrpc: "2.0",
        id: null,
        error: { code: -32700, message: "Parse error" },
      });
      return;
    }

    try {
      const response = await handleMessage(parsed);
      await writeResponse(response);
    } catch (err) {
      if (
        isPlainObject(parsed) &&
        Object.hasOwn(parsed, "id") &&
        parsed.id !== undefined
      ) {
        await writeResponse({
          jsonrpc: "2.0",
          id: isValidRequestId(parsed.id) ? parsed.id : null,
          error: {
            code: -32603,
            message:
              err instanceof Error ? err.message : "Internal server error",
          },
        });
      }
    }
  };

  const emitOversizedError = () =>
    writeResponse({
      jsonrpc: "2.0",
      id: null,
      error: { code: -32600, message: "Request exceeds maximum line size" },
    });

  return new Promise((resolve) => {
    const finish = () => {
      if (settled) return;
      settled = true;
      input.off("data", onData);
      input.off("end", onEnd);
      input.off("close", onEnd);
      input.off("error", onEnd);
      resolve();
    };

    const drainLoop = async () => {
      if (processing) return;
      processing = true;
      try {
        while (incomingChunks.length > 0) {
          const chunk = incomingChunks[0];
          let offset = 0;

          while (offset < chunk.length) {
            const nlIdx = chunk.indexOf(0x0a, offset);

            if (discardingOversized) {
              if (nlIdx === -1) {
                offset = chunk.length;
              } else {
                discardingOversized = false;
                offset = nlIdx + 1;
              }
              continue;
            }

            const segmentEnd = nlIdx === -1 ? chunk.length : nlIdx;
            const segmentLen = segmentEnd - offset;

            if (currentLineBytes + segmentLen > maxLineBytes) {
              lineChunks = [];
              currentLineBytes = 0;
              discardingOversized = nlIdx === -1;
              offset = nlIdx === -1 ? chunk.length : nlIdx + 1;
              await emitOversizedError();
              continue;
            }

            if (nlIdx !== -1) {
              const tail = chunk.subarray(offset, segmentEnd);
              const fullLine =
                lineChunks.length === 0
                  ? tail
                  : Buffer.concat(
                      [...lineChunks, tail],
                      currentLineBytes + segmentLen,
                    );
              lineChunks = [];
              currentLineBytes = 0;
              offset = nlIdx + 1;
              await dispatchLine(fullLine);
            } else {
              if (segmentLen > 0) {
                // Copy carried segment so the full chunk buffer can be GC'd promptly.
                lineChunks.push(Buffer.from(chunk.subarray(offset, segmentEnd)));
                currentLineBytes += segmentLen;
              }
              offset = chunk.length;
            }
          }

          incomingChunks.shift();
        }

        if (ended) {
          if (!discardingOversized && currentLineBytes > 0) {
            const trailing =
              lineChunks.length === 1
                ? lineChunks[0]
                : Buffer.concat(lineChunks, currentLineBytes);
            lineChunks = [];
            currentLineBytes = 0;
            await dispatchLine(trailing);
          }
          finish();
        }
      } finally {
        processing = false;
        if (!settled && !ended && incomingChunks.length === 0) {
          input.resume?.();
        } else if (!settled && (incomingChunks.length > 0 || ended)) {
          void drainLoop();
        }
      }
    };

    const onData = (rawChunk) => {
      const buf = Buffer.isBuffer(rawChunk)
        ? rawChunk
        : Buffer.from(String(rawChunk), "utf8");
      if (buf.length === 0) return;
      incomingChunks.push(buf);
      input.pause?.();
      void drainLoop();
    };

    const onEnd = () => {
      ended = true;
      if (!processing) {
        void drainLoop();
      }
    };

    input.on("data", onData);
    input.on("end", onEnd);
    input.on("close", onEnd);
    input.on("error", onEnd);
  });
}
