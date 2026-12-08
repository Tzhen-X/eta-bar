# eta-bar Contributor & Agent Rules

## 1. Open-Source Purity

- This repository is designed to be published openly under MIT.
- **NEVER** commit personal usernames or home paths, private hostnames, credentials/tokens, or references to internal/private tooling or workspaces.
- Use environment variables (`$ETA_BAR_HOME`, `$T3_DATA_DIR`, `$HOME`) or generic placeholders (e.g., `auth-refactor`, `run-tests`) in code, tests, docs, and visual mockups.

## 2. Compliance Boundary

- **NEVER** read third-party OAuth tokens, cookies, or OS keychains.
- **NEVER** call undocumented internal vendor interfaces (such as Antigravity's local `language_server` RPC).
- All agent integration must rely solely on:
  - Standard MCP tool calls (`report_progress`), and
  - Documented or strictly read-only (`?mode=ro`) local projections (e.g., T3 Code `statev2.sqlite` structural metadata, without reading private prompt/message bodies).

## 3. Scope Discipline

- `eta-bar` solves **task progress bars, rough ETA, short current stage, and attention alerts**.
- **Do NOT** add quota/rate-limit monitors, API billing trackers, context-window meters, or full chat/diff views. Keep the UI and data model radically lean.

## 4. Architecture & Code Quality

- Keep `core/` zero-dependency ESM Node.js (`>=22.5.0`) honoring the `schemaVersion: 1` contract in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).
- Keep functions small, single-purpose, and deterministic where possible; cover state persistence, ETA math, MCP stdio JSON-RPC, and SQLite read-only parsing with automated `node --test` checks.

## 5. Visual Quality Bar

- UI work must follow `docs/DESIGN.md` once approved.
- Verify layout, states, and visual clarity via real rendered previews/screenshots before merging UI changes.
