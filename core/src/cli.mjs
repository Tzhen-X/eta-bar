#!/usr/bin/env node
import { realpathSync } from "node:fs";
import { fileURLToPath, pathToFileURL } from "node:url";
import { startMcpServer } from "./mcp-server.mjs";
import { buildSnapshot, formatSnapshotSummary } from "./snapshot.mjs";

const HELP_TEXT = `eta-bar <command> [options]

Commands:
  mcp                         Start stdio JSON-RPC 2.0 MCP server
  snapshot [--json]           Print current task snapshot
  watch [--interval-ms <n>]   Stream NDJSON snapshots on state changes

Options:
  --json                      Output schemaVersion: 1 JSON (snapshot)
  --include-meta              Include read-health meta object (snapshot --json)
  --no-external               Skip importing external snapshots (snapshot)
  --interval-ms <n>           Poll interval in ms (watch, default 1000)
  --stall-ms <n>              Stall threshold in ms (default 180000)
  -h, --help                  Show help
`;

function parseIntegerFlag(args, flagName) {
  const idx = args.indexOf(flagName);
  if (idx === -1) return undefined;
  const raw = args[idx + 1];
  const parsed = Number(raw);
  if (!Number.isInteger(parsed) || parsed <= 0) {
    throw new Error(`Invalid value for ${flagName}: ${String(raw)}`);
  }
  return parsed;
}

export function snapshotSignature(snapshot) {
  return JSON.stringify(
    snapshot.tasks.map((task) => ({
      id: task.id,
      source: task.source,
      title: task.title,
      agent: task.agent,
      status: task.status,
      percent: task.percent,
      percentSource: task.percentSource,
      stage: task.stage,
      eta: task.eta,
      stalled: task.stalled,
      seenByUser: task.seenByUser,
      needsAttention: task.needsAttention,
      subagents: task.subagents,
      planSteps: task.planSteps,
      updatedAt: task.updatedAt,
      cwd: task.cwd ?? null,
      threadId: task.threadId ?? null,
      environmentId: task.environmentId ?? null,
      environmentLabel: task.environmentLabel ?? null,
      isRemote: Boolean(task.isRemote),
    })),
  );
}

/**
 * Execute the eta-bar CLI with explicit argv.
 * @param {string[]} [argv]
 * @param {{
 *   stdout?: NodeJS.WritableStream,
 *   stderr?: NodeJS.WritableStream,
 *   buildSnapshot?: typeof buildSnapshot,
 *   signal?: AbortSignal
 * }} [io]
 * @returns {Promise<number>}
 */
export async function runCli(argv = process.argv.slice(2), io = {}) {
  const stdout = io.stdout ?? process.stdout;
  const stderr = io.stderr ?? process.stderr;
  const buildSnapshotFn = io.buildSnapshot ?? buildSnapshot;
  const [command, ...rest] = argv;

  if (!command || command === "-h" || command === "--help") {
    stdout.write(HELP_TEXT);
    return 0;
  }

  if (command === "mcp") {
    await startMcpServer();
    return 0;
  }

  if (command === "snapshot") {
    const asJson = rest.includes("--json");
    const includeMeta = rest.includes("--include-meta");
    const includeExternal = !rest.includes("--no-external");
    const stallThresholdMs = parseIntegerFlag(rest, "--stall-ms");
    const snapshot = await buildSnapshotFn({
      stallThresholdMs,
      includeMeta,
      includeExternal,
    });
    if (asJson) {
      stdout.write(`${JSON.stringify(snapshot, null, 2)}\n`);
    } else {
      stdout.write(`${formatSnapshotSummary(snapshot)}\n`);
    }
    return 0;
  }

  if (command === "watch") {
    const intervalMs = Math.max(
      100,
      parseIntegerFlag(rest, "--interval-ms") ?? 1000,
    );
    const stallThresholdMs = parseIntegerFlag(rest, "--stall-ms");

    let lastSig = null;
    let running = false;
    const t3StateCache = {
      lastGood: null,
      consecutiveErrors: 0,
      maxStaleErrors: 5,
    };

    const emitIfChanged = async () => {
      if (running) return;
      running = true;
      try {
        const snapshot = await buildSnapshotFn({
          stallThresholdMs,
          t3StateCache,
        });
        const sig = snapshotSignature(snapshot);
        if (sig !== lastSig) {
          lastSig = sig;
          stdout.write(`${JSON.stringify(snapshot)}\n`);
        }
      } catch (err) {
        stderr.write(
          `eta-bar watch error: ${err instanceof Error ? err.message : String(err)}\n`,
        );
      } finally {
        running = false;
      }
    };

    if (io.signal?.aborted) {
      return 0;
    }

    await emitIfChanged();

    return await new Promise((resolve) => {
      const timer = setInterval(() => {
        void emitIfChanged();
      }, intervalMs);

      const stop = () => {
        clearInterval(timer);
        process.off("SIGINT", stop);
        process.off("SIGTERM", stop);
        io.signal?.removeEventListener("abort", stop);
        resolve(0);
      };

      process.on("SIGINT", stop);
      process.on("SIGTERM", stop);
      io.signal?.addEventListener("abort", stop, { once: true });
    });
  }

  stderr.write(`Unknown command: ${command}\n\n${HELP_TEXT}`);
  return 1;
}

const isMain = (() => {
  if (!process.argv[1]) return false;
  try {
    return (
      realpathSync(process.argv[1]) ===
      realpathSync(fileURLToPath(import.meta.url))
    );
  } catch {
    return import.meta.url === pathToFileURL(process.argv[1]).href;
  }
})();

if (isMain) {
  runCli().then(
    (code) => {
      process.exitCode = code;
    },
    (err) => {
      process.stderr.write(
        `${err instanceof Error ? err.message : String(err)}\n`,
      );
      process.exitCode = 1;
    },
  );
}
