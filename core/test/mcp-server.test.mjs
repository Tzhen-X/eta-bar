import assert from "node:assert/strict";
import { spawn } from "node:child_process";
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
import { createInterface } from "node:readline";
import { PassThrough, Writable } from "node:stream";
import test from "node:test";
import { fileURLToPath } from "node:url";
import {
  createMcpHandler,
  DEFAULT_PROTOCOL_VERSION,
  startMcpServer,
} from "../src/mcp-server.mjs";
import {
  MAX_SAMPLES,
  pruneSessions,
  readSession,
  sanitizeId,
  upsertTaskProgress,
} from "../src/store.mjs";

const __dirname = dirname(fileURLToPath(import.meta.url));
const CLI_PATH = resolve(__dirname, "../src/cli.mjs");

function startMcpProcess(envOverrides) {
  const child = spawn(process.execPath, [CLI_PATH, "mcp"], {
    env: { ...process.env, ...envOverrides },
    stdio: ["pipe", "pipe", "pipe"],
  });

  const rl = createInterface({ input: child.stdout, crlfDelay: Infinity });
  const pending = new Map();

  rl.on("line", (line) => {
    const msg = JSON.parse(line);
    const key = msg.id === null ? "__null__" : msg.id;
    const resolver = pending.get(key);
    if (resolver) {
      pending.delete(key);
      resolver(msg);
    }
  });

  const send = (payload) => {
    return new Promise((resolveResponse, reject) => {
      const hasId = payload.id !== undefined;
      if (hasId) {
        const key = payload.id === null ? "__null__" : payload.id;
        pending.set(key, resolveResponse);
      }
      child.stdin.write(`${JSON.stringify(payload)}\n`, (err) => {
        if (err) reject(err);
        else if (!hasId) resolveResponse(null);
      });
    });
  };

  const sendRaw = (rawLine) => {
    return new Promise((resolveResponse) => {
      pending.set("__null__", resolveResponse);
      child.stdin.write(`${rawLine}\n`);
    });
  };

  const close = async () => {
    rl.close();
    child.stdin.end();
    await new Promise((resolveExit) => {
      child.once("exit", resolveExit);
    });
  };

  return { child, send, sendRaw, close };
}

test("MCP stdio server completes handshake, negotiates supported protocolVersion, validates boundaries, and persists state", async () => {
  const homeDir = mkdtempSync(join(tmpdir(), "eta-bar-mcp-"));
  const sessionId = "session-test-1";
  const mcp = startMcpProcess({
    ETA_BAR_HOME: homeDir,
    ETA_BAR_SESSION_ID: sessionId,
  });

  try {
    const initUnsupported = await mcp.send({
      jsonrpc: "2.0",
      id: 1,
      method: "initialize",
      params: {
        protocolVersion: "unsupported",
        capabilities: {},
        clientInfo: { name: "test-agent", version: "1.0.0" },
      },
    });
    assert.equal(
      initUnsupported.result.protocolVersion,
      DEFAULT_PROTOCOL_VERSION,
    );
    assert.notEqual(initUnsupported.result.protocolVersion, "unsupported");

    const initSupported = await mcp.send({
      jsonrpc: "2.0",
      id: 2,
      method: "initialize",
      params: {
        protocolVersion: "2024-11-05",
        capabilities: {},
        clientInfo: { name: "test-agent", version: "1.0.0" },
      },
    });
    assert.equal(initSupported.result.serverInfo.name, "eta-bar");
    assert.equal(initSupported.result.protocolVersion, "2024-11-05");

    // Notification should emit no response.
    await mcp.send({
      jsonrpc: "2.0",
      method: "notifications/initialized",
    });

    const pingRes = await mcp.send({ jsonrpc: "2.0", id: 3, method: "ping" });
    assert.deepEqual(pingRes.result, {});

    const listRes = await mcp.send({
      jsonrpc: "2.0",
      id: 4,
      method: "tools/list",
    });
    assert.equal(listRes.result.tools.length, 1);
    const tool = listRes.result.tools[0];
    assert.equal(tool.name, "report_progress");
    assert.deepEqual(tool.inputSchema.required, ["percent"]);
    assert.equal(tool.inputSchema.properties.task_id.minLength, 1);
    assert.equal(tool.inputSchema.properties.stage.maxLength, 48);
    assert.equal(tool.inputSchema.properties.title.maxLength, 80);

    // 48 multi-byte emoji code points must be accepted cleanly
    const emojiStage48 = "🚀".repeat(48);
    const callEmoji = await mcp.send({
      jsonrpc: "2.0",
      id: 5,
      method: "tools/call",
      params: {
        name: "report_progress",
        arguments: {
          percent: 45,
          eta_minutes: 4,
          stage: emojiStage48,
          title: "auth-refactor",
        },
      },
    });
    assert.equal(callEmoji.result.isError, false);
    assert.deepEqual(callEmoji.result.content, [
      { type: "text", text: "eta-bar:ok" },
    ]);

    // Over-limit stage (49 chars) and title (81 chars) must be rejected, not truncated
    const tooLongStage = await mcp.send({
      jsonrpc: "2.0",
      id: 6,
      method: "tools/call",
      params: {
        name: "report_progress",
        arguments: { percent: 50, stage: "a".repeat(49) },
      },
    });
    assert.equal(tooLongStage.result.isError, true);

    const tooLongTitle = await mcp.send({
      jsonrpc: "2.0",
      id: 7,
      method: "tools/call",
      params: {
        name: "report_progress",
        arguments: { percent: 50, title: "t".repeat(81) },
      },
    });
    assert.equal(tooLongTitle.result.isError, true);

    // Distinct task_ids must never collide
    for (const [idx, tid] of [
      "review/a",
      "review_a",
      "default",
    ].entries()) {
      const res = await mcp.send({
        jsonrpc: "2.0",
        id: 10 + idx,
        method: "tools/call",
        params: {
          name: "report_progress",
          arguments: {
            task_id: tid,
            percent: 20 + idx,
            stage: `Stage ${tid}`,
          },
        },
      });
      assert.equal(res.result.isError, false);
    }

    // Invalid inputs
    const badPercent = await mcp.send({
      jsonrpc: "2.0",
      id: 20,
      method: "tools/call",
      params: {
        name: "report_progress",
        arguments: { percent: 150 },
      },
    });
    assert.equal(badPercent.result.isError, true);

    const badTaskId = await mcp.send({
      jsonrpc: "2.0",
      id: 21,
      method: "tools/call",
      params: {
        name: "report_progress",
        arguments: { percent: 50, task_id: "   " },
      },
    });
    assert.equal(badTaskId.result.isError, true);

    const unknownTool = await mcp.send({
      jsonrpc: "2.0",
      id: 22,
      method: "tools/call",
      params: { name: "nope", arguments: {} },
    });
    assert.equal(unknownTool.error.code, -32602);

    const parseErr = await mcp.sendRaw("{not valid json");
    assert.equal(parseErr.error.code, -32700);

    await mcp.close();

    const saved = readSession(sessionId, { homeDir });
    assert.equal(saved.schemaVersion, 1);
    assert.equal(saved.agent, "test-agent");
    // Implicit task + 3 explicit distinct task_ids = 4 separate tasks
    assert.equal(Object.keys(saved.tasks).length, 4);
    assert.equal(saved.tasks.__implicit__.stage, emojiStage48);
    assert.equal(saved.tasks["id:review/a"].percent, 20);
    assert.equal(saved.tasks["id:review_a"].percent, 21);
    assert.equal(saved.tasks["id:default"].percent, 22);
  } finally {
    rmSync(homeDir, { recursive: true, force: true });
  }
});

test("concurrent MCP processes sharing ETA_BAR_SESSION_ID preserve all task updates", async () => {
  const homeDir = mkdtempSync(join(tmpdir(), "eta-bar-concurrent-"));
  const sharedSession = "shared-concurrent-session";

  const procA = startMcpProcess({
    ETA_BAR_HOME: homeDir,
    ETA_BAR_SESSION_ID: sharedSession,
  });
  const procB = startMcpProcess({
    ETA_BAR_HOME: homeDir,
    ETA_BAR_SESSION_ID: sharedSession,
  });

  try {
    await Promise.all([
      procA.send({
        jsonrpc: "2.0",
        id: 1,
        method: "initialize",
        params: { protocolVersion: "2025-11-25", capabilities: {} },
      }),
      procB.send({
        jsonrpc: "2.0",
        id: 1,
        method: "initialize",
        params: { protocolVersion: "2025-11-25", capabilities: {} },
      }),
    ]);

    const calls = [];
    for (let i = 1; i <= 10; i += 1) {
      calls.push(
        procA.send({
          jsonrpc: "2.0",
          id: 100 + i,
          method: "tools/call",
          params: {
            name: "report_progress",
            arguments: { task_id: "worker-a", percent: i * 5, stage: `A-${i}` },
          },
        }),
      );
      calls.push(
        procB.send({
          jsonrpc: "2.0",
          id: 200 + i,
          method: "tools/call",
          params: {
            name: "report_progress",
            arguments: { task_id: "worker-b", percent: i * 5, stage: `B-${i}` },
          },
        }),
      );
    }
    const results = await Promise.all(calls);
    for (const res of results) {
      assert.equal(res.result.isError, false);
    }

    await Promise.all([procA.close(), procB.close()]);

    const saved = readSession(sharedSession, { homeDir });
    assert.ok(saved.tasks["id:worker-a"]);
    assert.ok(saved.tasks["id:worker-b"]);
    assert.equal(saved.tasks["id:worker-a"].percent, 50);
    assert.equal(saved.tasks["id:worker-b"].percent, 50);
  } finally {
    rmSync(homeDir, { recursive: true, force: true });
  }
});

test("store bounds sample history, sanitizes traversal IDs, rejects symlinks, and prunes stale/completed sessions", () => {
  const homeDir = mkdtempSync(join(tmpdir(), "eta-bar-store-"));
  try {
    assert.equal(sanitizeId("../../etc/passwd"), "____etc_passwd");
    assert.throws(() => sanitizeId("..."));
    assert.throws(() => sanitizeId("   "));

    const t0 = Date.parse("2026-12-06T08:00:00.000Z");
    for (let i = 0; i < MAX_SAMPLES + 10; i += 1) {
      upsertTaskProgress(
        "bounded-session",
        { percent: Math.min(99, i), stage: `Step ${i}` },
        { homeDir, nowMs: t0 + i * 1000 },
      );
    }

    const sessionPath = join(
      homeDir,
      "state",
      "sessions",
      "bounded-session.json",
    );
    const saved = JSON.parse(readFileSync(sessionPath, "utf8"));
    assert.equal(saved.tasks.__implicit__.samples.length, MAX_SAMPLES);
    assert.equal(saved.tasks.__implicit__.samples[0].stage, "Step 10");

    // Reject symlinked and corrupt session files explicitly
    const targetOutside = join(homeDir, "outside.json");
    writeFileSync(targetOutside, "{}", "utf8");
    let createdSymlink = false;
    try {
      symlinkSync(
        targetOutside,
        join(homeDir, "state", "sessions", "symlinked.json"),
      );
      createdSymlink = true;
    } catch (err) {
      if (err?.code !== "EPERM") throw err;
    }
    if (createdSymlink) {
      assert.throws(
        () => readSession("symlinked", { homeDir }),
        /symlink/i,
      );
    }

    mkdirSync(join(homeDir, "state", "sessions"), { recursive: true });
    writeFileSync(
      join(homeDir, "state", "sessions", "corrupt.json"),
      "{not-json",
      "utf8",
    );
    assert.throws(() => readSession("corrupt", { homeDir }));

    // Completed session eligible for prune after completedAfterMs
    upsertTaskProgress(
      "done-session",
      { percent: 100, status: "done" },
      { homeDir, nowMs: t0 },
    );
    upsertTaskProgress(
      "active-session",
      { percent: 25, status: "working" },
      { homeDir, nowMs: t0 + 5_000_000 },
    );

    const pruned = pruneSessions({
      homeDir,
      nowMs: t0 + 5_100_000,
      completedAfterMs: 60_000,
      staleAfterMs: 10_000_000,
    });
    assert.ok(pruned.removed.includes("done-session.json"));
    assert.ok(pruned.kept.includes("active-session.json"));
  } finally {
    rmSync(homeDir, { recursive: true, force: true });
  }
});

test("M1: bounded byte-chunked reader recovers from oversized lines and handles stdout drain backpressure", async () => {
  const homeDir = mkdtempSync(join(tmpdir(), "eta-bar-mcp-m1-"));
  const stdin = new PassThrough();
  const stdoutLines = [];
  let pendingLineBuf = "";
  let releaseDrain = null;
  let forceBackpressure = true;

  const stdout = new Writable({
    highWaterMark: 1,
    write(chunk, _enc, callback) {
      pendingLineBuf += chunk.toString("utf8");
      const parts = pendingLineBuf.split("\n");
      pendingLineBuf = parts.pop() ?? "";
      for (const part of parts) {
        if (part.trim()) stdoutLines.push(JSON.parse(part));
      }
      if (forceBackpressure) {
        releaseDrain = callback;
        return;
      }
      callback();
    },
  });

  const serverDone = startMcpServer({
    stdin,
    stdout,
    maxLineBytes: 120,
    homeDir,
    sessionId: "m1-test",
  });

  try {
    // 1. Valid request at/within limit while stdout applies backpressure
    const ping1 = JSON.stringify({ jsonrpc: "2.0", id: 1, method: "ping" });
    stdin.write(`${ping1}\n`);
    await new Promise((r) => setTimeout(r, 20));
    assert.equal(stdoutLines.length, 1);
    assert.equal(stdoutLines[0].id, 1);
    assert.ok(releaseDrain, "Expected slow Writable to hold callback for drain");

    // Release backpressure and allow normal writes
    forceBackpressure = false;
    const cb = releaseDrain;
    releaseDrain = null;
    cb();

    // 2. Oversized line split across multiple chunks without newline in first chunk
    stdin.write('{"jsonrpc":"2.0","id":2,"method":"ping","pad":"' + "x".repeat(90));
    stdin.write("y".repeat(200) + '"}\n');

    // 3. Subsequent valid request immediately after oversized line must succeed
    const ping3 = JSON.stringify({ jsonrpc: "2.0", id: 3, method: "ping" });
    stdin.write(`${ping3}\n`);
    stdin.end();

    await serverDone;

    assert.equal(stdoutLines.length, 3);
    assert.equal(stdoutLines[1].id, null);
    assert.equal(stdoutLines[1].error.code, -32600);
    assert.equal(stdoutLines[2].id, 3);
    assert.deepEqual(stdoutLines[2].result, {});
  } finally {
    rmSync(homeDir, { recursive: true, force: true });
  }
});

test("M2: strict JSON-RPC envelope & request ID validation rejects invalid IDs with zero state writes", async () => {
  const homeDir = mkdtempSync(join(tmpdir(), "eta-bar-mcp-m2-id-"));
  const sessionId = "m2-id-validation";
  const handler = createMcpHandler({ homeDir, sessionId });

  try {
    // Invalid IDs attempting report_progress must return -32600 with id: null and write NO state.
    for (const badId of [null, true, {}, [], 1.5, Number.MAX_SAFE_INTEGER + 1]) {
      const res = await handler({
        jsonrpc: "2.0",
        id: badId,
        method: "tools/call",
        params: {
          name: "report_progress",
          arguments: { percent: 50, stage: "Should not write" },
        },
      });
      assert.equal(res.id, null);
      assert.equal(res.error.code, -32600);
    }

    // Missing ID (notification) must return null and write NO state.
    const notif = await handler({
      jsonrpc: "2.0",
      method: "tools/call",
      params: {
        name: "report_progress",
        arguments: { percent: 50, stage: "Notification should not write" },
      },
    });
    assert.equal(notif, null);

    // Non-object / array / non-string method must return -32600 with id: null.
    assert.equal((await handler(["bad"])).error.code, -32600);
    assert.equal((await handler({ jsonrpc: "2.0", id: "ok", method: 123 })).error.code, -32600);

    // Confirm zero state writes occurred from all invalid requests & notification.
    assert.equal(readSession(sessionId, { homeDir }), null);

    // Valid string ID and integer ID (including 0) succeed and write state.
    const resZero = await handler({
      jsonrpc: "2.0",
      id: 0,
      method: "tools/call",
      params: { name: "report_progress", arguments: { percent: 25 } },
    });
    assert.equal(resZero.id, 0);
    assert.equal(resZero.result.isError, false);

    const resStr = await handler({
      jsonrpc: "2.0",
      id: "req-str-1",
      method: "tools/call",
      params: { name: "report_progress", arguments: { percent: 60 } },
    });
    assert.equal(resStr.id, "req-str-1");
    assert.equal(resStr.result.isError, false);

    const saved = readSession(sessionId, { homeDir });
    assert.equal(saved.tasks.__implicit__.percent, 60);
  } finally {
    rmSync(homeDir, { recursive: true, force: true });
  }
});

test("M2: env-derived defaults and clientInfo.name are bounded, sanitized, and drop poisoned values", async () => {
  const homeDir = mkdtempSync(join(tmpdir(), "eta-bar-mcp-m2-env-"));

  try {
    // 1. Poisoned env defaults (overlong IDs, control chars, poisoned cwd) must be dropped, not persisted.
    const mcpPoisoned = startMcpProcess({
      ETA_BAR_HOME: homeDir,
      ETA_BAR_SESSION_ID: "env-poisoned",
      ETA_BAR_AGENT: `\x1b[31m${"🚀".repeat(60)}\x1b[0m`,
      ETA_BAR_THREAD_ID: "t".repeat(129),
      T3_THREAD_ID: "fallback-ignored",
      ETA_BAR_RUN_ID: "run\nbad",
      ETA_BAR_CWD: "/tmp/bad\npath",
    });

    const initIgnored = await mcpPoisoned.send({
      jsonrpc: "2.0",
      id: 1,
      method: "initialize",
      params: { protocolVersion: "2025-11-25", capabilities: {} },
    });
    assert.equal(initIgnored.result.protocolVersion, "2025-11-25");

    const call1 = await mcpPoisoned.send({
      jsonrpc: "2.0",
      id: 2,
      method: "tools/call",
      params: { name: "report_progress", arguments: { percent: 40 } },
    });
    assert.equal(call1.result.isError, false);
    await mcpPoisoned.close();

    const savedPoisoned = readSession("env-poisoned", { homeDir });
    assert.equal(savedPoisoned.agent, "🚀".repeat(48));
    assert.equal(savedPoisoned.threadId, null);
    assert.equal(savedPoisoned.runId, null);
    assert.equal(savedPoisoned.cwd, null);

    // 2. Valid cwd with spaces, valid threadId/runId, and oversized clientInfo.name with control chars.
    const mcpValid = startMcpProcess({
      ETA_BAR_HOME: homeDir,
      ETA_BAR_SESSION_ID: "env-valid",
      ETA_BAR_AGENT: "",
      ETA_BAR_THREAD_ID: "thread-valid-123",
      ETA_BAR_RUN_ID: "run-valid-456",
      ETA_BAR_CWD: "/tmp/workspace with spaces/proj",
    });

    await mcpValid.send({
      jsonrpc: "2.0",
      id: 1,
      method: "initialize",
      params: {
        protocolVersion: "2025-11-25",
        capabilities: {},
        clientInfo: { name: `\x1b[32m${"🔥".repeat(55)}\n\x00` },
      },
    });
    await mcpValid.send({
      jsonrpc: "2.0",
      id: 2,
      method: "tools/call",
      params: { name: "report_progress", arguments: { percent: 80 } },
    });
    await mcpValid.close();

    const savedValid = readSession("env-valid", { homeDir });
    assert.equal(savedValid.agent, "🔥".repeat(48));
    assert.equal(savedValid.threadId, "thread-valid-123");
    assert.equal(savedValid.runId, "run-valid-456");
    assert.equal(savedValid.cwd, "/tmp/workspace with spaces/proj");

    // 3. Overlong ETA_BAR_CWD (>4096 cp) is dropped cleanly.
    const mcpLongCwd = startMcpProcess({
      ETA_BAR_HOME: homeDir,
      ETA_BAR_SESSION_ID: "env-long-cwd",
      ETA_BAR_CWD: "/".repeat(4097),
    });
    await mcpLongCwd.send({
      jsonrpc: "2.0",
      id: 1,
      method: "tools/call",
      params: { name: "report_progress", arguments: { percent: 10 } },
    });
    await mcpLongCwd.close();
    assert.equal(readSession("env-long-cwd", { homeDir }).cwd, null);
  } finally {
    rmSync(homeDir, { recursive: true, force: true });
  }
});
