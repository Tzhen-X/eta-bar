# Contributing to eta-bar

Thank you for helping improve `eta-bar`. Before opening a pull request, please review the repository boundaries in [AGENTS.md](AGENTS.md), [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), and [docs/DESIGN.md](docs/DESIGN.md).

## Core Guardrails

1. **Open-Source Purity:** Never commit personal usernames, home directory paths (`/Users/<name>`, `C:\Users\<name>`), private IPv4/Tailscale literals, API keys, or internal workspace names. Run the automated cleanliness check in `core/test/snapshot.test.mjs`.
2. **Compliance Boundary:** Never read third-party OAuth tokens, cookies, OS keychains, or undocumented internal vendor RPCs. All state sources must use the standard `report_progress` MCP server or strictly read-only (`?mode=ro`) local projections.
3. **Lean Product Scope:** Keep `eta-bar` strictly focused on progress bars, coarse ETA bands, short `stage` labels, subagent hierarchies, and lightweight attention notifications. Do not introduce quota rings, billing trackers, context meters, or transcript viewers.
4. **Shared `schemaVersion: 1` Contract:** Keep wire payloads under `core/` language-neutral (`"estimating"`, `"done"`, `"failed"`, `"waiting"`, `"stalled"`) and localize presentation text only in native frontends (`macos/` and `windows/`).

## Local Development & Verification

### 1. Core (`Node.js >= 22.5.0`, `>= 22.12.0` for SQLite projection tests)

```bash
cd core
npm test
```

### 2. macOS (`macOS 14+`, `Swift 6`, run from repository root)

```bash
swift test --package-path macos
./macos/scripts/build-app.sh --output-dir macos/dist
./macos/scripts/package-dmg.sh --output-dir macos/dist
```

Render offscreen Retina (`2x`) QA previews when modifying SwiftUI views:

```bash
swift run --package-path macos EtaBarApp --render-qa /tmp/eta-bar-qa
```

### 3. Windows (`.NET 8 SDK`, `Windows 10/11`)

```powershell
dotnet test windows\EtaBar.sln -c Release
pwsh -File windows\scripts\package-windows.ps1 -OutputDir windows\dist
```

Render offscreen `192 DPI` (`2x`) QA previews when modifying WPF views:

```powershell
dotnet run --project windows\src\EtaBar.App -c Release -- --render-qa .\qa-out
```

## Pull Request Checklist

- All relevant suites (`core`, `macos`, and/or `windows`) pass after your final edit.
- UI or visual changes follow `docs/DESIGN.md` and include inspected QA PNG screenshots.
- New or modified copy supports both English and Simplified Chinese where localized.
