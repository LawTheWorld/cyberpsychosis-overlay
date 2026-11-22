# Roadmap

Status legend: ✅ done and verified · 🟡 partial · ⬜ not started

## Phase 1 — Foundation ✅

- ✅ .NET 10 solution (Core, Effects, Platform.Windows, Rendering, Overlay, App, Tests, tools)
- ✅ WPF dashboard with MVVM (CommunityToolkit.Mvvm) and a custom cyberware theme
- ✅ Lifecycle: single instance, tray, close-to-tray, clean exit, `--minimized`
- ✅ JSON settings (atomic writes, sanitising, corrupt-file recovery), import/export/reset
- ✅ Logging to local files + in-app diagnostics
- ✅ Transparent click-through overlay (verified via system hit test: 0 violations)
- ✅ Emergency stop: global hotkey on its own thread with fallbacks, tray item, STOP buttons, process-kill escalation
- ✅ Safe cleanup: overlays exist only while needed; stop destroys windows (36 ms measured)

## Phase 2 — GPU rendering ✅

- ✅ Direct3D 11 device (hardware, WARP fallback) + DirectComposition premultiplied swap chains
- ✅ Render thread with timer-based pacing, idle mode, FPS cap, render scale
- ✅ Runtime HLSL compilation with disk cache
- ✅ Instanced quad pipeline with 8 procedural shader modes
- ✅ Multi-monitor coverage, per-monitor-v2 DPI, rebuild on display/DPI change
- ✅ Device-loss recovery (code path implemented; not yet exercised on real device removal)
- ✅ Offscreen target for the in-app monitor

## Phase 3 — Core effects 🟡

- ✅ Digital noise (B1), horizontal tearing illusion (A4 synthetic), scanline disruption (B2),
  corrupted grid (B4), red neural pulse (B5), peripheral interference (B8)
- ⬜ RGB channel separation (needs window bounds → Phase 4)
- ⬜ Corrupted window borders (Phase 4)
- ⬜ HUD diagnostic fragments / neural hallucination text (needs glyph atlas renderer)

## Session B branch — advanced effects + Sandevistan 🟡

Branch `feature/advanced-effects-sandevistan`, not merged. See docs/SESSION_B_PLAN.md and
docs/INTEGRATION_SESSION_B.md.

- ✅ Sandevistan state machine, visual (S1) and render-thread driver, with tests (unit level)
- ⬜ Sandevistan wiring in the host (hotkey, settings, emergency stop, pause) — Session A, per the integration guide
- ✅ Sandevistan effect slow-down applied to other effects (engine `TimeScale` hook, isolated commit)
- ✅ Advanced effects X1 Reality Desync, X2 Chromatic Shockwave, X3 Signal Decay, X4 Frame Collapse, X5 Pixel Bleeding, X6 Temporal Echo, X7 Data Rot, X8 Phantom Diagnostics, X9 Ghost Signals, X10 Optical Recalibration, X11 False Window Echo, X12 Neural Intrusion (tests pass; checked on screen 2026-11-22, single 1080p display)
- ✅ Cyberpsychosis episodes: six episodes, seeded scheduler, engine sink (host wiring pending — Session A)
- ✅ LOW/MEDIUM/HIGH/CYBERPSYCHO values for the new effects and episodes (one-line hook for A pending)
- ✅ Existing-effect improvements: A4 Data Tearing (fragments, shear, hard tears), B2 Scanline Disruption (corrupted segments, hold slips), B1 Digital Noise (shatter) — one commit each
- ✅ Trial merge with master 10b8e7e: builds, all tests pass; only EFFECTS.md/ROADMAP.md conflict

## Phase 4 — Window awareness ⬜

WindowTracker with documented APIs (EnumWindows, GetWindowRect/DwmGetWindowAttribute extended frame
bounds, IsWindowVisible, IsIconic, cloaked check, foreground window via WinEvent hooks
`EVENT_SYSTEM_FOREGROUND` / `EVENT_OBJECT_LOCATIONCHANGE` out-of-context). Bounds only, no contents.
Then: RGB separation, edge corruption, afterimages, fragmentation, border instability, pixel dissolve.

## Phase 5 — Anomaly director 🟡

- ✅ Instability 0–100, Manual/Progressive/Randomized, smoothing, tiers
- ✅ Weighted scheduler, per-effect + global cooldowns, repetition avoidance, simultaneous budget, minimum-instability gating
- ⬜ Coordinated multi-stage events (Neural Desync, Optical Breakdown, Critical Instability) with event cooldowns
- ⬜ Effect compatibility rules, density budgeting by area

## Phase 6 — Control panel polish 🟡

- ✅ Dashboard, Effects Library (search, categories, cards, advanced settings, preview, reset, in-app monitor),
  Instability, Profiles (full CRUD + import/export), Appearance (display selection, palettes), Performance, Settings
- ✅ GUI self-test (`--selftest`, 60 checks) and off-screen page rendering (`--render-pages`)
- ⬜ Per-effect preview on a selectable safe sub-region
- ⬜ GPU usage indicator (GPU engine performance counters)
- ⬜ Keyboard shortcuts inside the app, high-contrast theme check

## Phase 7 — Optional capture-based distortion ⬜

Windows.Graphics.Capture behind an explicit opt-in with the system picker; `WDA_EXCLUDEFROMCAPTURE` on
overlays to avoid recursion; frames stay in GPU memory; fallback to synthetic effects.

## Phase 8 — Audio and polish ⬜

Original synthesized sounds (off by default, rate-limited, silenced by stop), better curves, rare combinations.

## Phase 9 — Testing and release 🟡

- ✅ 64 automated unit tests (settings, profiles, instability, flash guard, engine scheduling, safety caps for every effect)
- ✅ Single-monitor overlay smoke test with performance numbers
- ⬜ Multi-monitor, mixed-DPI, resize, start/stop stress, device-loss, long-session memory tests
- ⬜ Signed self-contained release package
