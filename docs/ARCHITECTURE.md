# eta-bar Architecture (`schemaVersion: 1`)

`eta-bar` cleanly separates **progress capture & estimation (`core/`)** from **native desktop presentation (`macos/`)** via a strict, versioned JSON snapshot contract.

## 1. Design Principles

- **Push over scraping**: Agents push rough progress directly via a single standard MCP tool (`report_progress`). There is no fragile vendor transcript parsing or undocumented internal RPC polling.
- **Coarse honesty**: Estimates embrace uncertainty (coarse minute bands, backward adjustments when scope expands, and stall detection) rather than pretending precision.
- **Zero-write enrichment**: Optional local adapters (such as T3 Code `statev2.sqlite`) open databases strictly read-only and read only lifecycle/structural metadata.
- **Zero telemetry**: All state stays locally on disk. No accounts, no analytics, no outbound network requests.

## 2. Local State Store

- **State root**: `$ETA_BAR_HOME` if set, otherwise `~/.eta-bar`.
- **Session files**: `<ETA_BAR_HOME>/state/sessions/<sessionId>.json`.
- **Atomic writes**: Every update writes to a sibling temporary file and atomically renames it into place so concurrent readers never observe partial JSON.
- **Minimum history**: Each session retains a small bounded tail of recent progress samples (timestamps, `percent`, `eta_minutes`, `stage`) to compute progress velocity, detect stalls, and spot scope expansion (`percent` decreasing).

## 3. MCP Tool Contract (`report_progress`)

`eta-bar mcp` exposes a standard stdio JSON-RPC 2.0 MCP server with a single tool: `report_progress`.

### Input Schema

| Field | Type | Required | Constraints / Semantics |
| --- | --- | --- | --- |
| `percent` | `integer` | Yes | `0..100`. Agent's rough estimate of current request completion. Lower it if scope turns out larger. |
| `eta_minutes` | `number` | No | `>= 0`. Rough estimated minutes remaining for this task. |
| `stage` | `string` | No | Max 48 chars. Brief phrase describing the current step (e.g. `"Fixing unit tests"`). |
| `status` | `string` | No | One of `"working"`, `"waiting_user"`, `"waiting_background"`, `"done"`. Defaults to `"working"` (or `"done"` when `percent === 100`). |
| `task_id` | `string` | No | Optional identifier to disambiguate concurrent tasks sharing one MCP process. |
| `title` | `string` | No | Max 80 chars. Optional human-readable task title. |

### Tool Response

Returns minimal plain text `"eta-bar:ok"` to minimize context-window overhead.

## 4. Unified Snapshot Contract (`eta-bar snapshot`)

Frontends invoke `eta-bar snapshot --json` (or stream updates via `eta-bar watch`) and consume `schemaVersion: 1`:

```json
{
  "schemaVersion": 1,
  "generatedAt": "2026-12-06T08:00:00.000Z",
  "tasks": [
    {
      "id": "task-123",
      "source": "merged",
      "title": "auth-refactor",
      "agent": "antigravity",
      "status": "working",
      "percent": 55,
      "percentSource": "mcp",
      "stage": "Running test suite",
      "eta": {
        "label": "~3-6m",
        "minMinutes": 3,
        "maxMinutes": 6,
        "confidence": "medium",
        "scopeExpanded": false
      },
      "stalled": false,
      "stalledForMs": 0,
      "elapsedMs": 142000,
      "startedAt": "2026-12-06T07:57:38.000Z",
      "updatedAt": "2026-12-06T07:59:50.000Z",
      "needsAttention": false,
      "seenByUser": null,
      "subagents": [],
      "planSteps": [],
      "cwd": null,
      "threadId": null
    }
  ]
}
```

### Field Reference

- `source`: `"mcp" | "t3" | "merged"`
- `status`: `"working" | "waiting_user" | "waiting_background" | "done" | "failed" | "interrupted"`
- `percent`: `number | null` (`0..100`)
- `percentSource`: `"mcp" | "plan" | "none"`
- `eta`:
  - `label`: Human-ready string (`"<1m"`, `"~1-3m"`, `"~3-6m"`, `"~6-10m"`, `"~10-20m"`, `"~20-40m"`, `"~40-60m"`, `"~1-2h"`, `"~2-4h"`, `"~4-8h"`, `"~8-12h"`, `"~12h+"`, `"stalled"`, `"estimating"`, `"waiting"`, or `"done"`).
  - `minMinutes`, `maxMinutes`: `number | null`
  - `confidence`: `"low" | "medium" | "stalled" | "indeterminate"`
  - `scopeExpanded`: `boolean` — `true` if `percent` dropped compared to an earlier peak in the same active task.
- `stalled`: `boolean` — `true` when an active `"working"` task shows no forward progress beyond the configured threshold (default `180000` ms).
- `stalledForMs`: `number`
- `elapsedMs`: `number`
- `needsAttention`: `boolean` — `true` when a task actively requires user action (`status === "waiting_user"` or `stalled === true`) or reached an **unviewed** terminal state (`done` / `failed` / `interrupted` while `seenByUser !== true`). Automatically clears to `false` once the host app confirms the user viewed or resolved it.
- `seenByUser`: `boolean | null` — Read-sync truth derived strictly from host metadata without requiring a second manual dismiss in `eta-bar`:
  - `true` when the host confirms the user already visited or settled the thread after its latest completion (`lastVisitedAt >= completedAt`, `latest_user_message_at >= completedAt`, `settledAt != null`, or `archivedAt != null`).
  - `false` when the host confirms the terminal update is still unread (`lastVisitedAt < completedAt` or missing).
  - `null` when no host read-state exists (standalone MCP-only sessions, which use short auto-expiring completion notices rather than sticky unread badges).
- **Compact Priority Ordering (Urgency-First)**: When UI surfaces a single representative task (such as a collapsed floating pill), it MUST select by urgency rather than naive top-of-list order:
  1. `waiting_user` (approval or input blocked)
  2. `stalled` (active work frozen past threshold)
  3. Unviewed `failed` / `interrupted` (`seenByUser !== true`)
  4. Active `working` (preferring `scopeExpanded` or soonest ETA)
  5. Unviewed `done` (`seenByUser === false` only; already-viewed completions are omitted)
- `subagents`: Array of `SubagentSnapshot` (`{ id, title, agent, status, percent, etaLabel, startedAt, updatedAt }`).
- `planSteps`: Array of `PlanStepSnapshot` (`{ id, text, status, durationMs }`).

## 5. Optional Read-Only T3 Code Projection Adapter

When T3 Code is installed on the machine, `core/` automatically enhances MCP telemetry with T3's orchestration state:

- **Discovery**: Checks `$T3_DATA_DIR/statev2.sqlite` first, then `~/.t3/userdata/statev2.sqlite`. If the file or `node:sqlite` is unavailable, or if schema expectations do not match, the adapter degrades cleanly to `[]`.
- **Read-only guarantee**: Opens the database with `readOnly: true` / `?mode=ro` and executes zero mutations.
- **Metadata-only tables read**:
  - `orchestration_v2_projection_threads` (primary T3 v2 thread table; structural metadata only: `thread_id`, `title`, `created_at`, `updated_at`, `archived_at`, `deleted_at`, and structural `payload_json` keys `worktreePath`, `lastVisitedAt`, `settledAt`, `lineage.parentThreadId`)
  - `projection_threads` (optional legacy/supplemental thread table: `thread_id`, `title`, `worktree_path`, `pending_approval_count`, `pending_user_input_count`, `settled_at`, `latest_user_message_at`, `updated_at`)
  - `orchestration_v2_projection_runs` (`status`: `running`, `completed`, `failed`, `interrupted`, `cancelled`, `rolled_back`, `provider`, `provider_instance_id`, `requested_at`, `completed_at`)
  - `orchestration_v2_projection_subagents` (`subagent_id`, `thread_id`, `run_id`, `provider`, `child_thread_id`, `status`, `started_at`, `completed_at`)
  - `orchestration_v2_projection_plans` (`kind = 'todo_list'`, `status`, `payload_json.steps` with `{ id, text, status, durationMs? }`)
  - `orchestration_v2_projection_runtime_requests` (`kind`, `status`, `resolved_at`)
- **Child-thread deduplication**: Delegated/subagent child threads (`child_thread_id` in `orchestration_v2_projection_subagents` or `lineage.parentThreadId`) are nested under their parent thread's `subagents[]` rather than duplicated as separate top-level tasks.
- **Single-action read sync**: Because `lastVisitedAt`, `pending_approval_count`, `pending_user_input_count`, and `resolved_at` update inside the host workspace whenever the user views a thread or resolves an approval, `eta-bar` extinguishes red dots and completion indicators automatically with zero duplicate "mark as read" clicks.
- **Privacy guarantee**: Never reads prompt text, message transcripts, or environment secrets.
