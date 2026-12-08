# eta-bar for Windows

Native Windows WPF (`.NET 8`) companion HUD and System Tray (`v0.2.0`) following the `Direction A · Obsidian Ceramic` visual specification ([../docs/DESIGN.md](../docs/DESIGN.md)) and `schemaVersion: 1` snapshot contract ([../docs/ARCHITECTURE.md](../docs/ARCHITECTURE.md)).

## Requirements

- Windows 10 or Windows 11 (x64)
- `.NET 8` SDK (`net8.0-windows`) when building from source or running tests
- Node.js `>=22.5.0` (`>=22.12.0` recommended for strictly read-only T3 Code `statev2.sqlite` reconciliation)

## Projects & Packaging Scripts

- `src/EtaBar.Core`: Cross-platform `.NET 8` library containing `schemaVersion: 1` JSON contracts, urgency-first task ordering, host read-sync filtering, downward-Y `PerMonitorV2` screen geometry, CLI discovery, async NDJSON watch streaming, T3 thread deep-link focus resolution, demo fixtures, and bilingual EN/简体中文 `AppLocalization`.
- `src/EtaBar.App`: Native WPF + System Tray companion (`PerMonitorV2` manifest, `WS_EX_NOACTIVATE` / `WM_MOUSEACTIVATE` non-activating HUD, magnetic edge snapping, smart screen-edge expansion anchoring, 3-tab Obsidian Ceramic Settings window, `StartupManager`, `IntegrationDiagnostics`, `Assets\AppIcon.ico`, and offscreen `QARenderer`).
- `tests/EtaBar.Tests`: xUnit + STA WPF test suite covering snapshot decoding, urgency ordering, read-sync, downward-Y geometry, CLI/T3 diagnostics, localization, shell quoting, and live snapshot Settings stability.
- `scripts/package-windows.ps1`: Publishes a self-contained portable ZIP (`eta-bar-<version>-win-x64.zip` + `.sha256`) with bundled `core/` and user-space install scripts.
- `scripts/Install-EtaBar.ps1` / `scripts/Uninstall-EtaBar.ps1`: Installs to `%LOCALAPPDATA%\Programs\eta-bar` with a Start Menu shortcut (or cleanly uninstalls).

## Build, Test & Package

```powershell
# Build & run all unit + STA WPF tests
dotnet test windows\EtaBar.sln -c Release

# Build portable self-contained release ZIP + SHA-256 into windows\dist\
pwsh -File windows\scripts\package-windows.ps1

# Install from an extracted release folder into %LOCALAPPDATA%\Programs\eta-bar and launch
pwsh -ExecutionPolicy Bypass -File .\Install-EtaBar.ps1 -Launch

# Run deterministic demo showcase from source
dotnet run --project windows\src\EtaBar.App -- --demo

# Render 2x (192 DPI) QA PNG screenshots (HUD + EN/ZH Settings) without opening windows
dotnet run --project windows\src\EtaBar.App -c Release -- --render-qa .\qa-out
```

## CLI Flags

- `--demo`: Load deterministic showcase fixtures instead of spawning the CLI.
- `--demo-scenario <default|compact-alert|done-notice|failed-notice|idle>`: Select demo scenario.
- `--snapshot-file <path>`: Load a local `schemaVersion: 1` JSON snapshot file.
- `--cli-path <path>`: Explicit path to `eta-bar` executable, `.cmd`/`.bat` wrapper, or `cli.mjs`.
- `--interval-ms <ms>`: Watch poll interval in milliseconds (minimum `250`, default `1000`).
- `--compact`: Start collapsed as the `268×40` Compact Pill.
- `--render-qa <dir>`: Render offscreen `192 DPI` PNG verification images and exit.
