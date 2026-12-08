# eta-bar macOS Companion (`macos/`)

Native macOS SwiftUI + AppKit companion (`v0.2.0`) implementing the **Obsidian Ceramic** specification in [../docs/DESIGN.md](../docs/DESIGN.md) against the `schemaVersion: 1` contract in [../docs/ARCHITECTURE.md](../docs/ARCHITECTURE.md).

## Requirements

- macOS 14+ (Sonoma or newer)
- Swift 6 toolchain
- Node.js `>=22.5.0` (`>=22.12.0` recommended for strictly read-only T3 Code `statev2.sqlite` reconciliation)

## Build, Install & Package

Run these commands from the repository root:

```bash
# Run unit & placement/i18n tests
swift test --package-path macos

# Build signed app bundle with bundled core/
./macos/scripts/build-app.sh

# Build and install directly to /Applications/eta-bar.app
./macos/scripts/build-app.sh --install

# Build distributable .dmg + .sha256 in macos/dist/
./macos/scripts/package-dmg.sh
```

## Run from Source

```bash
# Live mode (discovers bundled core/src/cli.mjs, PATH eta-bar, ETA_BAR_CLI, or sibling ../core)
swift run --package-path macos EtaBarApp

# Deterministic visual showcase without live agents
swift run --package-path macos EtaBarApp --demo

# Specific preview scenarios: default | compact-alert | done-notice | failed-notice | idle | notch
swift run --package-path macos EtaBarApp --demo-scenario notch

# Preview a custom schemaVersion: 1 JSON file (auto-reloads on modification)
swift run --package-path macos EtaBarApp --snapshot-file /tmp/sample-snapshot.json

# Render 2x QA verification PNGs (HUD + Notch + EN/ZH Settings) without launching a window
swift run --package-path macos EtaBarApp --render-qa /tmp/eta-bar-qa
```

## Highlights

- **Placement Modes:** Draggable non-activating Floating Ceramic HUD (`Floating Window`) or top-edge `Notch Wing Dock`, plus Collapse to Compact Pill and Idle Auto-Hide / Resting Pill.
- **Native 3-Tab Settings (`596×600`):** General (Launch at Login via `SMAppService`, Show in Dock, live `Follow System / English / 简体中文` switcher, Stall threshold `1–30 min`, Notice duration, Click target), Appearance (layout/pinning/Spaces, Reset Position, non-destructive Demo Preview), and Integrations (read-only CLI/T3 diagnostics + one-click Claude Code, Codex CLI, Cursor, and JSON snippet copy).
- **Architecture:**
  - `Sources/EtaBarCore/` — `schemaVersion: 1` models, urgency ordering, host read-sync, multi-hour ETA & stall formatting, screen placement math, CLI discovery, `SnapshotWatchClient`, and `AppLocalization`.
  - `Sources/EtaBarUI/` — Obsidian Ceramic SwiftUI views, non-activating `NSPanel` HUD/Notch controllers, `SettingsView`, `LoginItemManager`, `IntegrationDiagnostics`, and offscreen `QARenderer`.
  - `Sources/EtaBarApp/` — Menu bar controller, app delegate, and lifecycle management.
  - `Tests/EtaBarTests/` — Swift Testing suite covering models, urgency sorting, localization, login item error formatting, and demo isolation.
