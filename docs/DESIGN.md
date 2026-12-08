# eta-bar Visual Design Specification — Obsidian Ceramic Floating HUD

> **Status**: Approved visual direction (`Direction A · Obsidian Ceramic`)
> **Primary Visual Anchor**: [concept-a-floating-hud.png](concepts/concept-a-floating-hud.png) (Floating HUD — Default)
> **Secondary Mode Anchor**: [concept-a-notch-ceramic.png](concepts/concept-a-notch-ceramic.png) (Optional Top Notch / Edge Dock)
> **Data Contract**: [ARCHITECTURE.md](ARCHITECTURE.md) (`schemaVersion: 1`)
> **Target Platform**: Native macOS SwiftUI (`NSPanel` floating overlay, macOS 14+)

---

## 1. Visual Theme & Atmosphere

**Obsidian Ceramic** treats `eta-bar` as a quiet, Apple-industrial-grade instrument that parks effortlessly right beside the user's active coding workspace — keeping task progress and coarse ETAs inside peripheral vision without forcing repeated glances up to the top bezel.

- **Primary Form Factor (Default)**: A borderless, draggable, always-on-top **Floating Ceramic HUD** (`NSPanel` with `.floating` level and `.nonactivatingPanel` style) that sits cleanly beside an editor, terminal, or AI workspace window and remembers its user-parked position per display arrangement.
- **Secondary Form Factor (Optional Setting)**: **Top Notch / Screen-Edge Dock** (`Placement: Floating Window (Default) | Top Notch / Edge`), sharing identical color tokens, typography, and progress components for users who prefer bezel-anchored zero-footprint docking.
- **Mood**: Quiet, hardware-native, low-noise, disciplined. Zero bloated window chrome (no heavy macOS titlebar or permanent traffic lights); only a subtle top grab bar and a single collapse dash (`—`).
- **Control-Sense Principle**: Every pixel serves four questions — *visible* (what is running right now), *actionable* (jump straight to a blocked approval), *reversible* (collapse to a slim pill or hide when idle without losing position), and *predictable* (honest coarse time bands, visible scope expansion, early stall flags).
- **Scope Discipline**: Displays only task title, progress bar, coarse ETA band (`<1m`, `~1-3m`, `~3-6m`, `~6-10m`, `~10-20m`, `~20-40m`, `~40-60m`, `~1-2h`, `~2-4h`, `~4-8h`, `~8-12h`, `~12h+`), brief current `stage`, subagent progress bars, and lightweight attention alerts. Never displays quota rings, billing counters, context-window meters, or chat transcripts.

---

## 2. Color Palette & Roles

Core semantic tokens remain locked across both Floating HUD and optional Notch modes. All primary text meets WCAG AA (`>= 4.5:1`) against the obsidian ceramic surface regardless of underlying wallpaper or light/dark apps.

| Token Name | Hex / Alpha | SwiftUI Role & Usage |
| --- | --- | --- |
| `surface.hud` | `#07080A` | Primary floating ceramic window surface (`96%` opacity with subtle dark behind-window material). |
| `surface.bezel` | `#000000` | Compact collapsed pill, attention banner well, and optional top-notch wings. |
| `border.specular` | `#FFFFFF` @ `13%` | `1pt` crisp outer rim highlight on the floating window and compact pill (`10%` when idle). |
| `divider.hairline` | `#FFFFFF` @ `9%` | `1pt` horizontal separator between task blocks; `#FFFFFF` @ `14%` for subagent `└` branch guides. |
| `ink.primary` | `#F8FAFC` | Task titles, bold tabular ETA readouts (`~3-6m`), primary action button labels. |
| `ink.secondary` | `#94A3B8` | Brief `stage` subtitle (`Running unit tests`), percentages (`55%`), timestamps (`12s ago`), scope caption. |
| `accent.progress` | `#2F7CF6` | Primary active status dot & progress bar fill (sapphire cobalt). Subagent bars use `#5395FF`. |
| `accent.attention` | `#F5A524` | Warm signal amber for `waiting_user` banner border (`72%`), live dot, and `stalled` diagonal bar hatch / label. |
| `accent.badge` | `#FF453A` | Crisp macOS system-red top-right attention badge dot / count (`waiting_user`, `stalled`, or unviewed completions). Automatically clears via host read sync. |
| `accent.done` | `#34D399` | Calm emerald border (`42%`) and status label for newly completed (`done`) unviewed notices. |
| `accent.failed` | `#FB7185` | Muted coral-rose border (`55%`) and status label for `failed` / `interrupted` notices. |
| `track.base` | `#FFFFFF` @ `13%` | Unfilled progress track (`16%` inside the compact collapsed pill hairline). |
| `marker.peak` | `#E2E8F0` @ `72%` | Vertical dashed/solid high-water peak tick shown when `eta.scopeExpanded === true`. |

---

## 3. Typography Rules

`eta-bar` uses only the native macOS San Francisco family (`SF Pro Display` / `SF Pro Text`) with mandatory `.monospacedDigit()` on every ETA band, percentage, and elapsed duration so digits never shift horizontally as values update.

| Role | Font Family | Size | Weight | Line Height | Tracking | Modifiers |
| --- | --- | --- | --- | --- | --- | --- |
| HUD Task Title | SF Pro Display | `13.5pt` | Semibold (600) | `17pt` | `-0.01em` | Single line, tail truncation |
| HUD ETA Hero | SF Pro Display | `13.5pt` | Semibold (600) | `17pt` | `-0.01em` | `.monospacedDigit()`, right-aligned |
| Compact Pill Title & ETA | SF Pro Text | `12.5pt` | Semibold (600) | `15pt` | `-0.01em` | `.monospacedDigit()` on ETA |
| Stage Subtitle | SF Pro Text | `11.5pt` | Regular (400) | `15pt` | `0` | Single line, max 48 chars |
| Subagent Name & % | SF Pro Text | `11.5pt` | Regular (400) | `15pt` | `0` | `.monospacedDigit()` on `%` |
| Anomaly Caption | SF Pro Text | `11.5pt` | Medium (500) | `15pt` | `0` | `.monospacedDigit()`, sentence case |
| Action Button (`Open`) | SF Pro Text | `11.5pt` | Medium (500) | `14pt` | `0` | Sentence case, no arrow glyphs |

### Typographic Guardrails
- Always use sentence case (`Running unit tests`, `Needs shell approval`, `Scope expanded`). Never use ALL-CAPS tracked eyebrows.
- Never use monospace fonts for prose labels; keep tabular alignment strictly on numerals and ETA bands.
- Never style a single word inside a title differently (no italic/color-split emphasis tells).

---

## 4. Component Stylings & Snapshot Bindings

Every visual state maps directly to `eta-bar snapshot --json` (`schemaVersion: 1`).

### 4.1 Floating Window Chrome (Minimal Drag Handle)
- **Top Bar (`height: 22pt`)**: No system titlebar, no window title text, no permanent red/yellow/green traffic lights.
  - Center: subtle `32pt × 3.5pt` rounded drag capsule (`#FFFFFF @ 22%`, brightening to `38%` on hover/drag). The entire header and non-interactive background areas allow smooth dragging (`isMovableByWindowBackground = true`).
  - Right: crisp single `—` collapse glyph (`12pt`, `#94A3B8`, hover `#F8FAFC`) to toggle between **Expanded Stack** and **Compact Pill**.
  - Context menu (right-click anywhere on header): `Collapse / Expand`, `Pin on Top`, `Idle Behavior (Auto-hide / Dim Pill)`, `Placement (Floating Window / Top Notch)`, `Quit`.

### 4.2 Expanded Floating HUD (`width: 320pt`, Default Active View)
- **Container**: `width: 320pt` (resizable vertically up to `maxHeight: 420pt` with silent native scroll beyond 4 concurrent tasks), `padding: 0 12pt 12pt`, `cornerRadius: 16pt` (`ContinuousRoundedRectangle`), fill `#07080A`, border `1pt #FFFFFF @ 13%`.
- **Priority Ordering (Urgency-First)**: `waiting_user` (pinned top banner) → `stalled` (frozen progress needing eyes) → unviewed `failed` / `interrupted` → active `working` (most recently updated first) → `waiting_background` → unviewed `done` (`seenByUser === false` only). Sessions already viewed in the host workspace (`seenByUser === true`) drop out automatically and never require manual dismissal.
- **Task Row Anatomy**:
  1. **Header Line**: `7pt` status dot (`#2F7CF6` active, `#F5A524` stalled/waiting) + `title` (`13.5pt` semibold) on left; bold tabular `eta.label` (`~3-6m`, `<1m`, `estimating`) on right.
  2. **Stage Line**: indented `14pt` to align cleanly with title text — `stage` (`11.5pt`, `#94A3B8`) on left; numeric `percent%` (`11.5pt`, `#94A3B8` tabular, omitted when `percent === null`) on right.
  3. **Progress Track**: `5pt` height rounded pill (`track.base`) aligned to the title column, filled to `percent%` with `#2F7CF6` (or calm low-contrast indeterminate sweep when `percent === null`).
  4. **Subagent Branch** (`subagents.length > 0`):
     - Indented beneath the bar with subtle `└` branch marks (`#FFFFFF @ 20%`).
     - Each subagent displays `title`, a slim `3.5pt` sapphire-light bar (`#5395FF`), and right-aligned `percent%` or `etaLabel`.
  5. **Divider**: `1pt` horizontal hairline (`#FFFFFF @ 9%`) with `10pt` vertical margin between tasks.

### 4.3 Compact Floating Pill (`width: 268pt`, `height: 40pt`)
- Activated by clicking `—` on the expanded window (or double-clicking the grab handle), ideal when the user wants minimal footprint beside a crowded workspace.
- **Urgency-First Representative Selection (Mandatory)**: The compact pill MUST display the single **most attention-demanding session**, never blindly the topmost normal working task:
  1. `waiting_user` (approval / input needed — shows amber dot + `Needs approval`)
  2. `stalled` (frozen progress — shows amber dot + diagonal hatch bar + `Stalled Xm`)
  3. Unviewed `failed` / `interrupted` (`seenByUser !== true`)
  4. Active `working` (normal progress — sapphire bar + coarse `~Xm` ETA)
  5. Unviewed `done` (`seenByUser === false` only)
- **Top-Right Red Attention Badge (`#FF453A`)**: Whenever one or more sessions require attention (`waiting_user`, `stalled`, or unviewed `done`/`failed`), display a crisp macOS-native top-right red dot (`8pt`, or compact `16pt` pill with tabular count when `attentionCount >= 1`, `border: 1.5pt solid #07080A` cutout ring) anchored at the upper-right corner of the floating pill (and optionally on the collapsed menu bar icon).
- **Zero Double-Dismiss Guarantee**: The red badge and unviewed `done` indicator are strictly derived from live host read-state (`lastVisitedAt`, `pending_approval_count`, `pending_user_input_count`, `resolved_at`, `settledAt`). Opening the thread or approving the request inside the host workspace automatically clears the dot in `eta-bar` within ~1 second — the user NEVER has to click a second "Dismiss" or "Mark Read" button in `eta-bar`.
- **Layout**: Single horizontal obsidian pill (`cornerRadius: 12pt`, fill `#07080A`, `1pt` specular rim `#FFFFFF @ 13%`):
  - Left: `7pt` status dot (`#F5A524` for waiting/stalled, `#2F7CF6` for active) + selected highest-urgency `title` stacked over its `3pt` progress/stalled hairline.
  - Right: bold tabular `eta.label` / `Stalled 4m` / `Approval` + compact `+N` badge (`10.5pt`, `#94A3B8`, background `#FFFFFF @ 10%`) when `activeCount > 1`.
- Clicking the pill expands cleanly back into the `320pt` Floating HUD (anchored to the nearest screen edge so it never overflows off-screen).

### 4.4 Attention States (`waiting_user`, `done`, `failed`)
- **Waiting User (`status == "waiting_user"`)**:
  - **In Expanded HUD**: Pins as an elevated amber-rimmed banner right at the top of the card (`background: linear-gradient` tint `#F5A524 @ 9%` over `#060708`, `1pt` border `#F5A524 @ 72%`, `cornerRadius: 12pt`, `padding: 9pt 11pt`): `8pt` amber glow dot + `title` + short reason (`Needs shell approval`) + `Open` capsule button (`#FFFFFF @ 12%`, border `#FFFFFF @ 18%`). Never steals keyboard focus.
  - **When Collapsed or Hidden (Idle)**: Gently expands a single non-modal `5.0s` floating alert banner at the parked position (paused while hovered); after `5.0s` it settles back to the Compact Pill with a persistent amber dot until cleared.
- **Just Done / Failed (`done` / `failed`)**:
  - **Host-synced threads (e.g., T3 Code with `lastVisitedAt`)**: Shown ONLY while `seenByUser === false` (user has not yet opened the thread after completion), contributing to the top-right red badge (`#FF453A`). The instant the user visits or settles the thread in the host app (`lastVisitedAt >= completedAt`), it disappears automatically with zero manual dismiss click.
  - **Standalone MCP-only tasks (`seenByUser === null`)**: Displays a quiet emerald-rimmed (`#34D399 @ 42%`) or rose-rimmed (`#FB7185 @ 55%`) single-line notice (`Done · lint-api · 12s ago`) that auto-expires after `5.0s` without leaving a sticky red badge.

### 4.5 Honest Anomaly States (`scopeExpanded` & `stalled`)
- **Scope Expanded (`eta.scopeExpanded === true`)**:
  - Keeps calm sapphire `#2F7CF6` fill at the new lower percentage (never alarm red — scope growth is normal).
  - Draws a crisp `1.5pt × 11pt` vertical peak marker (`#E2E8F0 @ 72%`) at the prior high-water mark (`68%`), with subtitle `Scope expanded · ~6-10m`.
- **Stalled (`stalled === true`)**:
  - Status dot turns `#F5A524`; bar switches to a static `45°` diagonal amber hatch (`#F5A524 @ 75%` / `22%`, `4pt` stride); right readout displays `Stalled 4m` in `#F5A524`. No frantic flashing.

### 4.6 Idle State (No Active Tasks & No Pending Attention)
Configurable in context menu, defaulting to **Auto-hide**:
1. **Auto-hide (Default)**: After the last task finishes and its `5.0s` done notice clears, the floating window fades cleanly to `opacity: 0` (order-out) and reappears automatically at the exact parked coordinates as soon as a new task starts. Accessible anytime via the macOS menu bar icon.
2. **Quiet Resting Pill (Optional)**: Collapses to a tiny `108pt × 28pt` translucent obsidian pill (`opacity: 0.48`, brightening to `1.0` on hover) showing `eta-bar · Idle` so the parked anchor stays gently visible.

### 4.7 Optional Secondary Mode — Top Notch / Edge Dock
When the user switches `Placement → Top Notch / Edge`, the same SwiftUI task rows render inside the notch-fused wing bar (`height: max(notchHeight, 32pt)`, `#000000`) with click-to-expand `344pt` popover tray (see [concept-a-notch-ceramic.png](concepts/concept-a-notch-ceramic.png)).

---

## 5. Layout Principles

- **Base Scale**: `4pt` spatial rhythm (`4 / 8 / 10 / 12 / 14 / 16pt`).
- **Floating Widths**: `320pt` expanded, `268pt` compact pill, `108pt` optional resting pill.
- **Zero Horizontal Scroll**: Task titles and `stage` captions truncate cleanly with tail ellipsis; ETAs and percentages are right-aligned tabular columns with `fixedSize()`.
- **Smart Anchoring**: When toggling between Compact Pill and Expanded HUD, grow downward if parked in the top half of the screen, or grow upward if parked in the bottom half of the screen, and clamp inside `NSScreen.visibleFrame` with a `12pt` safety inset.

---

## 6. Depth & Elevation

| Layer | Surface | Rim / Stroke | Shadow |
| --- | --- | --- | --- |
| **L1 · Floating Ceramic HUD** | `#07080A` (`96%`) | `1pt` `#FFFFFF @ 13%` | `0 18pt 40pt rgba(0,0,0,0.58)` |
| **L1b · Compact Floating Pill** | `#07080A` (`96%`) | `1pt` `#FFFFFF @ 13%` | `0 12pt 26pt rgba(0,0,0,0.52)` |
| **L2 · Pinned Approval Banner** | `#060708` + `#F5A524 @ 9%` wash | `1pt` `#F5A524 @ 72%` | Inset subtle amber ring `rgba(245,165,36,0.16)` |

---

## 7. Do's and Don'ts

### Do
- Remember the user's dragged `(x, y)` coordinates per display configuration (`UserDefaults`) and offer gentle `12pt` magnetic snapping to screen edges.
- Keep `NSPanel` strictly non-activating (`.nonactivatingPanel`) so dragging, expanding, or receiving a `waiting_user` alert never steals keyboard focus from the user's code editor or terminal.
- Use crisp spring morph transitions (`response: 0.26, dampingFraction: 0.86`) when collapsing/expanding, and obey `accessibilityReduceMotion` (switch to `0.15s` fade).
- Respect `accessibilityDifferentiateWithoutColor`: always pair amber states with explicit text (`Needs approval`, `Stalled 4m`), never color alone.

### Don't
- **Never** add quota rings, context-window meters, token counters, API billing stats, or chat/diff views.
- **Never** display heavy macOS titlebars or permanent red/yellow/green traffic-light buttons on the floating HUD.
- **Never** fake smooth countdowns (`03:41 → 03:40`) or hide `scopeExpanded` regressions.
- **Never** add "user idle / time wasted" guilt countdown timers — `eta-bar` measures agent execution, never rushes human thinking.
- **Never** require a second manual "Dismiss" or "Mark as Read" click after the user already viewed or resolved the session in the host workspace.
- **Never** surface a routine working task in the Compact Pill while a `waiting_user` or `stalled` task is sitting unseen underneath it.
- **Never** lock the user into a single fixed screen edge when Floating Window mode is active.
- **Never** commit personal usernames, absolute home paths, or private tool references in code, docs, or tests.

---

## 8. Multi-Display, Spaces & Fullscreen Behavior

- **Floating Mode**: Configure `NSPanel`:
  - `styleMask = [.borderless, .nonactivatingPanel]`
  - `level = .floating` (stays gently above regular editor windows without obscuring system alerts)
  - `collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]` (follows across Spaces and remains visible alongside fullscreen workspaces; user can optionally disable `Join All Spaces` in menu)
  - `isMovableByWindowBackground = true`
- **Multi-Monitor Persistence**: Store normalized window origin relative to the display's `visibleFrame` keyed by display UUID; if an external display disconnects, clamp cleanly onto the active main screen's right edge (`maxX - 336pt`, `maxY - 84pt`).
- **Menu Bar Companion Icon**: Always provide a tiny monochrome menu bar item (`NSStatusItem`) so the user can summon, toggle compact/expanded, switch Floating vs Top Notch mode, or quit even when the floating HUD is auto-hidden during idle.

---

## 9. Agent Prompt Guide (SwiftUI Implementation Contract)

Use this concise contract when building the native macOS SwiftUI client (`macos/`):

```text
Implement the native macOS SwiftUI companion for `eta-bar` following
docs/DESIGN.md ("Obsidian Ceramic Floating HUD") and
docs/concepts/concept-a-floating-hud.png (with optional Top Notch mode per
docs/concepts/concept-a-notch-ceramic.png).

Primary form factor (default):
- Borderless, draggable, always-on-top floating NSPanel (.floating level,
  .nonactivatingPanel, isMovableByWindowBackground = true) that users can park
  anywhere beside their coding workspace and never steals keyboard focus.
- Persist parked position per display; clamp cleanly inside visibleFrame on
  resize or monitor disconnect.
- Minimal top grab bar (32x3.5pt capsule + single `—` collapse toggle; zero
  system titlebar chrome). Right-click menu + NSStatusItem menu bar icon.
- Expanded mode: 320pt wide ceramic card (#07080A, 16pt continuous radius,
  1pt #FFFFFF@13% rim). Compact mode: 268x40pt horizontal floating pill
  selecting the single HIGHEST-URGENCY task (`waiting_user` > `stalled` >
  unviewed `failed` > `working` > unviewed `done`), never naive top-of-list,
  plus a crisp macOS top-right red attention badge (#FF453A) showing unread /
  blocked count.
- Single-action global read sync: strictly derive unread/attention badges from
  live host metadata (`lastVisitedAt >= completedAt`, `pending_approval_count`,
  `pending_user_input_count`, `resolved_at`, `settledAt`). Viewing or resolving
  a session in the host workspace MUST automatically clear its badge in
  `eta-bar` with zero duplicate dismiss clicks.
- Secondary optional mode in settings: Top Notch / Screen-Edge Dock sharing
  the exact same task views and tokens.

Core visual tokens:
- HUD surface: #07080A (96%); bezel/well: #000000; rim: #FFFFFF@13% (1pt)
- Divider: #FFFFFF@9%; primary ink: #F8FAFC; secondary ink: #94A3B8
- Active dot & progress bar: #2F7CF6 (subagent bars: #5395FF)
- Waiting-user & stalled: #F5A524 (banner border 72%, 45deg stall hatch 75%/22%)
- Done notice: #34D399 (42% border); failed notice: #FB7185 (55% border)
- Scope-expanded peak marker: 1.5x11pt vertical tick in #E2E8F0@72%
- Typography: SF Pro Display / Text, sentence case, .monospacedDigit() on all
  ETAs, percentages, and stall durations.

Snapshot bindings (`eta-bar snapshot --json`, schemaVersion: 1):
- Idle: auto-hide (default, reappears at parked coords on new task) or quiet
  resting pill (optional).
- Active: multi-task stack ordered waiting_user -> working -> stalled -> done,
  with indented `└` subagent mini-bars.
- Attention: pinned top amber banner with `Open` button when waiting_user;
  5s non-modal drop when collapsed/hidden; 5s emerald/rose notice on done/failed.
- Anomalies: calm sapphire backtrack + peak tick for `eta.scopeExpanded`;
  static diagonal amber hatch + `Stalled Xm` for `stalled`.

Hard constraints:
- Zero quota rings, zero context-window meters, zero billing stats, zero chat
  views, and zero personal paths/names anywhere in code or previews.
```
