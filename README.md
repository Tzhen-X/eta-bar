# eta-bar

English | [简体中文](README.zh-CN.md)

**Progress bars and honest coarse ETAs for AI coding agents.**

> Even a rough estimate that over- or under-shoots beats staring blindly at `Thinking…`.

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![macOS 14+](https://img.shields.io/badge/macOS-14%2B%20SwiftUI-111827.svg)](macos/README.md)
[![Windows 10/11](https://img.shields.io/badge/Windows-10%2F11%20WPF%20(.NET%208)-111827.svg)](windows/README.md)
[![Node.js >=22.5](https://img.shields.io/badge/Node.js-%3E%3D22.5%20(22.12%2B%20for%20SQLite)-10b981.svg)](core/package.json)

`eta-bar` is a minimalist native desktop HUD for macOS and Windows focused on one question: **"How far along is my coding agent, and roughly how much longer will it take?"**

It renders an **Obsidian Ceramic** floating panel (plus a Compact Urgency Pill, Resting Pill, and macOS Notch Wing Dock) right next to your IDE or orchestrator without stealing keyboard focus.

<p align="center">
  <img src="docs/assets/macos-floating-hud.png" alt="eta-bar macOS Obsidian Ceramic Floating HUD" width="46%" />
  &nbsp;&nbsp;
  <img src="docs/assets/windows-floating-hud.png" alt="eta-bar Windows Obsidian Ceramic Floating HUD" width="46%" />
</p>

<p align="center">
  <em>Left: macOS SwiftUI HUD & Compact Pills · Right: Windows WPF (.NET 8) HUD & Compact Pills</em>
</p>

---

## Philosophy & Explicit Non-Goals

Software tasks expand unexpectedly when tests fail or edge cases surface. Exact countdown timers lie, so `eta-bar` uses **honest coarse time bands**:

`<1m` · `~1-3m` · `~3-6m` · `~6-10m` · `~10-20m` · `~20-40m` · `~40-60m` · `~1-2h` · `~2-4h` · `~4-8h` · `~8-12h` · `~12h+`

- **Scope expansion stays visible:** If an agent revises progress downward after discovering extra work, a faint ghost peak marker shows the previous high-water mark instead of pretending progress stayed monotonic.
- **Early stall detection:** Active tasks with zero forward progress past your configured threshold (1–60 minutes, default `3m`) switch cleanly to amber (`Stalled 4m`, `Stalled 1h`, `Stalled 2h15m`).
- **Strictly scoped (Non-Goals):** `eta-bar` intentionally **does not** include API quota/rate-limit rings, token/billing counters, context-window meters, or chat/diff transcripts.
- **Strict compliance boundary:** Never reads third-party OAuth tokens, browser cookies, OS keychains, or undocumented private vendor RPCs.

---

## Key Features

- **Dual Native Apps (`v0.2.0`):**
  - **macOS (`macos/`):** SwiftUI + AppKit borderless non-activating floating HUD, optional Notch Wing Dock, monochrome menu bar item, Dock visibility toggle, and native `SMAppService` Launch at Login.
  - **Windows (`windows/`):** `.NET 8` WPF `PerMonitorV2` DPI-aware non-activating floating HUD (`WS_EX_NOACTIVATE`), magnetic edge snapping, smart screen-edge expansion anchoring, System Tray controller, and HKCU Launch at Sign-in.
- **Obsidian Ceramic 3-Tab Settings & Bilingual UI (`Follow System` / `English` / `简体中文`):**
  - Switch language live across the HUD, tray/menu bar, and Settings window.
  - Configure stall threshold (`1–30 min` presets, `1–60 min` supported), standalone notice linger time (`3–10 sec`), floating style, idle behavior (`Auto-Hide` vs. `Resting Pill`), click target (`Auto`, `Desktop App`, `Local Web`), and non-destructive **Demo Preview**.
  - Built-in **Integrations** tab with live Core CLI / T3 projection diagnostics and one-click MCP setup snippet copying for **Claude Code**, **Codex CLI**, **Cursor**, and **Generic Stdio JSON**.
- **Two Clean Integration Channels:**
  1. **Standard MCP Push (`report_progress`):** Works with any MCP-capable coding agent via zero-dependency stdio JSON-RPC (`eta-bar mcp`).
  2. **Optional Read-Only T3 Code Projection:** Reads `statev2.sqlite` strictly read-only (`?mode=ro`) to reconcile active runs, subagent trees, checklist steps, waiting approvals/inputs, and host read state so dismissing or visiting a thread in the host clears the HUD badge automatically.

<p align="center">
  <img src="docs/assets/macos-settings-en.png" alt="eta-bar macOS 3-Tab Settings" width="88%" />
</p>

<p align="center">
  <img src="docs/assets/windows-settings-en.png" alt="eta-bar Windows 3-Tab Settings" width="88%" />
</p>

---

## Quick Start

### 1. macOS (macOS 14+)

**From source (builds standalone `/Applications/eta-bar.app` with bundled `core/`):**

```bash
git clone https://github.com/Tzhen-X/eta-bar.git
cd eta-bar
./macos/scripts/build-app.sh --install
open /Applications/eta-bar.app
```

Or build a distributable `.dmg` + `.sha256`:

```bash
./macos/scripts/package-dmg.sh
```

> **Note on unsigned macOS builds:** Release `.dmg` builds are ad-hoc signed (`codesign --sign -`). If macOS Gatekeeper warns on first launch from a downloaded `.dmg`, drag `eta-bar.app` into `/Applications` and run:
> ```bash
> xattr -dr com.apple.quarantine /Applications/eta-bar.app
> ```
> **Node.js note:** macOS and Windows bundles embed `core/src/cli.mjs` and require Node.js `>=22.5.0` (Node.js `>=22.12.0` recommended for strictly read-only `node:sqlite` projection support).

### 2. Windows (Windows 10 / 11, x64)

**Build portable ZIP (`EtaBar.exe` + bundled `core/` + user-space installer, requires `.NET 8 SDK` & `Node.js >=22.5.0`):**

```powershell
git clone https://github.com/Tzhen-X/eta-bar.git
cd eta-bar
pwsh -File .\windows\scripts\package-windows.ps1
```

Extract the generated `windows\dist\eta-bar-0.2.0-win-x64.zip` and either run `EtaBar.exe` directly or install to `%LOCALAPPDATA%\Programs\eta-bar` with a Start Menu shortcut:

```powershell
pwsh -ExecutionPolicy Bypass -File .\Install-EtaBar.ps1 -Launch
```

To run from source during development:

```powershell
dotnet test windows\EtaBar.sln -c Release
dotnet run --project windows\src\EtaBar.App -- --demo
```

> **Note on Windows SmartScreen:** Release executables are currently unsigned. If Windows Defender SmartScreen prompts on first run, click **More info -> Run anyway** or build locally from source.

### 3. Connect Any MCP Coding Agent

Open **Settings -> Integrations** in `eta-bar` to copy an exact, auto-detected command/JSON snippet for your environment, or configure `report_progress` manually:

**Claude Code CLI:**

```bash
claude mcp add --transport stdio eta-bar -- node /path/to/eta-bar/core/src/cli.mjs mcp
```

**Codex CLI (`~/.codex/config.toml`):**

```toml
[mcp_servers.eta-bar]
command = "node"
args = ["/path/to/eta-bar/core/src/cli.mjs", "mcp"]
```

**Cursor (`~/.cursor/mcp.json`) / Generic MCP JSON:**

```json
{
  "mcpServers": {
    "eta-bar": {
      "command": "node",
      "args": ["/path/to/eta-bar/core/src/cli.mjs", "mcp"]
    }
  }
}
```

Or run the CLI directly from the repository root:

```bash
node core/src/cli.mjs snapshot --json
node core/src/cli.mjs watch --interval-ms 1000
```

---

## Repository Layout

```text
eta-bar/
├── core/                         # Zero-dependency Node.js (>=22.5) MCP server, ETA/stall engine & CLI
│   ├── src/                      # cli.mjs, mcp-server.mjs, eta-engine.mjs, snapshot.mjs, store.mjs, t3-adapter.mjs
│   └── test/                     # node:test unit, CLI, SQLite adapter & open-source hygiene suites
├── macos/                        # Native macOS 14+ Swift 6 SwiftUI + AppKit companion
│   ├── Sources/                  # EtaBarCore, EtaBarUI, EtaBarApp
│   ├── Tests/EtaBarTests/        # Swift Testing suite
│   └── scripts/                  # generate-icon.py, build-app.sh, package-dmg.sh
├── windows/                      # Native Windows .NET 8 WPF + System Tray companion
│   ├── src/                      # EtaBar.Core, EtaBar.App (with Obsidian Ceramic AppIcon.ico)
│   ├── tests/EtaBar.Tests/       # xUnit + STA WPF test suite
│   └── scripts/                  # package-windows.ps1, Install-EtaBar.ps1, Uninstall-EtaBar.ps1
├── docs/
│   ├── ARCHITECTURE.md           # schemaVersion: 1 contract shared between core/ and native UIs
│   ├── DESIGN.md                 # Obsidian Ceramic visual specification & tokens
│   ├── assets/                   # 2x macOS & Windows screenshots
│   └── concepts/                 # Early visual exploration concepts
├── CONTRIBUTING.md               # Development setup, open-source purity rules & review checklist
└── LICENSE                       # MIT License
```

---

## Contributing & License

Contributions that align with `eta-bar`'s focused scope are welcome. Please read [CONTRIBUTING.md](CONTRIBUTING.md) and [AGENTS.md](AGENTS.md) before opening a pull request.

Released under the [MIT License](LICENSE).
