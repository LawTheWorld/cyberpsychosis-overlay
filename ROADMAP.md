# Roadmap

## UI 2.0 ✅ (v0.12.0-beta.1)

Six-section navigation with tabs and a persistent status bar, Simple/Advanced as visibility only, redesigned Dashboard,
grouped Effects library with inspector, Profiles sections and details pane, sectioned Audio studio, eight Settings
categories, profile episode scheduling UI, design system (docs/UI_2_DESIGN_SYSTEM.md). Parity checklist:
docs/UI_2_FEATURE_INVENTORY.md. Open: on-screen review of hover/live states, real 125–200 % DPI hardware, high-contrast theme.

## Frame and signal expansion

The twelve synthetic effects and global sound-candidate review controls are implemented. The generation metadata and hashes are in `audio-review/effect-candidates.json`. All twelve recordings are approved and integrated. Live multi-monitor testing and desktop-content reproduction remain open. Current visual evidence is from offscreen D3D rendering.

## v0.11 global audio

Schema 5 moves audio out of visual profiles. The player uses global playlist preferences. All three takeover styles and reactive volume now drive the music and ambience buses. The packaged player continued across all six profile switches and reopened the audio device during playback. The desktop release check passed on one 1080p display, including click-through and emergency stop. Human listening, mixed-DPI hardware and physical device removal remain open.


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

## Phase 3 — High-quality core glitches ✅ (rendering verified once on a real display; tuning continues)

- ✅ RGB Desynchronization (C1), Horizontal Tearing (A4), Digital Block Corruption (C2, `CodecBlocks`
  shader mode), Window Fragmentation (A2), Ghost Frames (C3), HUD Corruption (D1, original 5×7 pixel font
  + `Glyph` shader mode)
- ✅ Window Border Instability (A3), Neural Warning Storm (D2)
- ✅ Baseline: digital noise (B1), scanline disruption (B2), corrupted grid (B4), neural pulse (B5),
  peripheral interference (B8)
- ✅ Categories match the spec: Window Glitches, Screen Distortion, Digital Interference, Neural
  Hallucinations, Cyberpsychosis Episodes, HUD Corruption
- ✅ Four official presets LOW / MEDIUM / HIGH / CYBERPSYCHO (legacy preset names migrate automatically)
- ✅ Pause/Resume (engine freeze, dashboard, tray, global hotkey)

## Expansion (branch `feature/expansion`) 🟡

- ✅ Session A + B merged on this branch; Sandevistan, episodes and advanced presets wired into engine and host
  (Sandevistan hotkey Ctrl+Alt+Shift+F9; dedicated GUI page since M8)
- ✅ M1 Rendering fidelity: analytic edge AA, supersampled digital patterns, quality-dependent grain (fixes the
  4 px mosaic on waves/bands/rings), dithering, glyph scan accent per glyph row; off-screen still renderer
- ✅ M2 Graphics quality: Visual Quality 0–100 (5 tiers), Advanced Graphics overrides, stepped adaptive quality
  (rendering first, density last), schema 2 migration, effective tier in the UI
- ✅ M3 Profile studio: 6 creative profiles + blank Custom (separate from the 4 tiers), New/Save/Save As/Reset,
  startup profile, auto-save into custom profiles, versioned profile files, import validation, corrupt-file
  reporting, built-in name collision rescue
- ✅ M4 Timeline studio: master + per-effect curves (6 transition types), Sandevistan / episode / audio-cue /
  recovery events, per-dimension intensity mapping, play/pause/stop/restart/seek/loop/speed, manual override,
  graphical WPF editor (zoom, pan, snap, multi-select, copy/paste, duplicate section, undo/redo, inspector),
  saved per profile (docs/TIMELINE.md). Audio cues are silent until M5; mouse editing not yet hand-tested.
- ✅ M5 Audio engine: original synthesised sound pack (12 families, 60 variations), lock-free mixer with
  voice cap, category/effect volumes, cooldowns, rate limits, −1 dBFS limiter; shared-mode WASAPI (NAudio) with
  device-change recovery; synced to effects, episodes, director events, Sandevistan and timeline cues; pause /
  stop / emergency silence; imported clips with provenance; Audio Studio page (docs/AUDIO.md). Listening tests pending.
- ✅ M6 Advanced effects: 10 new effects X13–X22 (Neural Fracture, Optical Overload, Temporal Stutter, Reality
  Shatter, Cyberware Feedback, Signal Cascade, Neural Static Storm, Frame Dislocation, Digital Afterburn, Perception
  Collapse); 7 existing effects improved (C1, A4, X1, X2, X4, X5, X6); 3 new shader modes (Slices, Shards, Streak);
  quality scaling for 4 more effects; preset values for all four tiers, audio cue mapping, tests. Checked in
  off-screen stills only (RenderStill, synthetic backdrop) — not yet watched live on a desktop.
- ✅ M7 Episode Studio: custom audiovisual episodes (effect cue lanes with strength/count/chance/jitter/alternatives,
  master intensity keyframes, per-effect automation, Sandevistan triggers, audio cues, recovery holds), library
  CRUD + import/export + copy built-in, preview / loop preview / stabilise, random scheduling and timeline triggering,
  no duplicate scheduling; exact-time effect cue lanes in profile timelines (docs/EPISODES.md). Explicitly triggered
  episodes now run even when random episodes are off. Off-screen render + self-test only; mouse editing and live
  preview not yet watched by a person.
- ✅ M8 GUI: 13 pages in three groups (Control / Authoring / System) with Ctrl+1…9 shortcuts; new **Sandevistan**
  page (engage / end / preview, live phase, level, remaining and cooldown, hotkey enable + capture + apply,
  toggle-ends-early, the profile's Sandevistan card), **Gaming Mode** page + engine rules (auto-switch on a
  borderless-fullscreen foreground: intensity and frequency scaling, screen-wide suppression, FPS-cap override,
  forced quiet audio, exclusive-fullscreen yield toggle; off by default), **Graphics Quality** page split from
  Performance with resolved-value meters and fine-layer state; fixed segment meters that were always full (timeline
  effective intensity). Checked in off-screen page renders and the GUI self-test; not yet reviewed at 125–200 % DPI.
- ✅ Audio library v1: after the trials were approved, all 45 manifest sound IDs were generated with ElevenLabs Sound
  Effects v3 (139 takes + the 3 trials = 142 files, 778 + 19 credits), processed to 48 kHz/24-bit WAV (trim, fades, DC
  high-pass, peak targets, loop crossfades) in `audio/library/` with provenance (`manifest.json`) and the provider MP3s.
  Integrated as the **LIBRARY** sound pack (Audio Studio selector, default for new profiles; saved profiles keep their
  pack; falls back to ORIGINAL if the files are missing). Every effect, Sandevistan phase, episode, director event,
  recovery and the atmosphere bed has a library cue. 🟡 Not yet: listening review in context, per-step hooks
  (EP-03 perception crush, RC-03 re-register, HD-04 readout glitch), SV-04/05 cooldown cues, RC-02 recovery hold,
  AM-02 instability bed, OD-04 scanline hum and the UI sounds (UI-01..05 generated, not loaded). Stereo files play
  as mono (the mixer pans mono voices).
- ✅ Pre-release (v0.9.0-beta.1): **Simple Mode / Advanced Settings** (sidebar switch, UI visibility only; schema 3
  migration — new installs Simple, existing installs keep the full UI); navigation regrouped into CONTROL / STUDIO /
  AUDIO / SETTINGS; dashboard quick controls (profile, strength, visual quality, sound, volume). The fixed 2-hour
  auto-stop (`Safety.SessionLimitMinutes`) became a **session duration** picker (15/30/60/120/240 min, custom,
  unlimited) with remaining time and restart (separate timer, instability progression unaffected). Portable
  release package (`scripts/publish.ps1`), `--release-check` end-to-end test of the packaged exe (24/24 on the
  test PC), CI workflow (`.github/workflows/build.yml`, not yet run on GitHub). Fixed: restarting right after an
  auto-stop cancelled itself.
- 🟡 M9 QA + optimisation: 482 unit tests, GUI self-test 285/285, off-screen benchmark (`RenderStill --bench`: CYBERPSYCHO
  at quality 100 ≈ 0.05 ms CPU / ≈ 0.3 ms GPU per frame avg on an RTX 2070 SUPER, no frame > 8.3 ms over 60 s), soak
  test (9 simulated minutes, bounded, no accumulation), code review of M6–M8 (8 findings fixed: episode actions
  reserved in the plan, gaming FPS override kept on every overlay update, disabled Sandevistan hotkey no longer
  registered by APPLY, large-area flags for Data Tearing / Signal Cascade, cached episode library…). **Pending:**
  on-screen overlay smoke test of the new effects (draws on the desktop — needs approval), multi-monitor / mixed DPI,
  real device removal, 125–200 % DPI GUI review, hand-testing of canvas mouse editing.

## Adaptive audio (branch `feature/adaptive-audio`) 🟡

- ✅ Audio modes (Effects only / Adaptive ambience / Custom music / Hybrid / Muted), switchable live; three buses
  (effects, ambience, music) + master, independent volumes, music→ambience ducking, episode lift, one limiter.
- ✅ Adaptive ambience engine: five streamed bands chosen from the engine's authoritative intensity (timeline master
  curve when it drives the master, else instability), boundary hysteresis + hold, configurable crossfade length and
  curve, optional glitch transitions, per-band level/loop/replacement, preview without the overlay.
- ✅ Custom music player: MP3/WAV/FLAC/OGG/M4A/AAC/WMA/AIFF (Media Foundation + NVorbis), streamed off the UI and audio
  threads; import files/folders/drag-and-drop, playlists (new/save as/load/delete, last playlist + song persisted),
  shuffle, repeat track/playlist, seek, previous/next, remove/clear; missing files marked and skipped; file
  references only (never modified, copied or uploaded).
- ✅ Real-time music distortion (reversible, allocation-free): tape slowdown and WSOLA pitch-preserving stretch, pitch
  drop/rise/sweep/micro-instability, click-free stutter, bitcrush, fragmented dropout, stereo desync/sweep, saturation +
  filter modulation, echo; envelopes with coordinated temporal recovery.
- ✅ Audio coordinator: visual events → processors (configurable mappings), priorities Sandevistan > episodes > director
  events > effects, single owner for time/pitch, concurrency cap and cooldown; staged episode breakdowns.
- ✅ Automatic Sandevistan: Manual / Automatic / Hybrid / Disabled per profile, scheduler with min/max gaps, probability,
  intensity-band rates, per-session cap, episode/timeline permissions; explicit timeline/episode activations take
  precedence and never toggle an engagement off; same controller and audio lifecycle for every source.
- ✅ Audio Studio + Sandevistan page controls (Simple and Advanced), output device and buffer selection, schema 4 /
  profile v3 migration (existing profiles keep EFFECTS ONLY audio and MANUAL Sandevistan).
- ✅ Tests: 582 unit tests (79 new: band selection, streaming, crossfades, every processor incl. recovery, mixer buses,
  coordinator, scheduler, engine integration, migration, playlists); GUI self-test 310/310; `--audio-check` passed.
- ✅ Ambient soundtrack pack: five original bands (ElevenLabs Music v2.5), seamless loops at −20…−18.5 LUFS, bundled as
  lossless FLAC. Band 1 approved after listening; bands 2–5 approved by the owner's standing instruction (not
  individually listened to) — docs/AMBIENT_AUDIO_APPROVAL.md.
- ⬜ Not yet verified by listening: distortion character on real music, ducking balance, crossfades between real bands,
  long sessions with music, device hot-plug during playback.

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

## Phase 4 — Window awareness + remaining library 🟡

- ✅ WindowTracker (EnumWindows + DWM frame bounds/cloak, ~4 Hz polling while active, bounds only,
  own windows excluded); windows followed as they move; foreground classification incl. borderless
  fullscreen ("game mode" → whole-display targeting); toggle in Appearance
- ⬜ Remaining effects: pixel dissolve, data smearing, optical desynchronization, signal loss,
  corrupted image slices, red/cyan afterimage, screen fragment shuffle, digital recovery
- ⬜ Occlusion-aware targeting (currently prefers front-most windows only)
- ⬜ WinEvent hooks instead of polling (only if polling cost shows up in profiling)

## Phase 5 — Anomaly director 🟡

- ✅ Instability 0–100, Manual/Progressive/Randomized, smoothing, tiers
- ✅ Weighted scheduler, per-effect + global cooldowns, repetition avoidance, simultaneous budget, minimum-instability gating
- ✅ AnomalyDirector: 5 staged templates (Signal Storm, Window Desync, Neural Collapse, Optical Breakdown,
  Critical Overload), complexity tiers, focus window/region, event cooldowns, sudden stabilisation +
  recovery, normal scheduling suspended during events, manual trigger buttons
- ✅ CYBERPSYCHO breakdown pacing (calm → escalation → breakdown → stabilised, repeating)
- ⬜ Effect compatibility rules, density budgeting by area
- ⬜ User-editable event templates

## Phase 6 — Control panel polish 🟡

- ✅ Dashboard, Effects Library (search, categories, cards, advanced settings, preview, reset, in-app monitor),
  Instability, Profiles (full CRUD + import/export), Appearance (display selection, palettes), Performance, Settings
- ✅ GUI self-test (`--selftest`, 60 checks) and off-screen page rendering (`--render-pages`)
- ⬜ Per-effect preview on a selectable safe sub-region
- ⬜ GPU usage indicator (GPU engine performance counters)
- 🟡 Keyboard shortcuts inside the app (Ctrl+1…6 sections, Ctrl+P episode preview, timeline editing keys); high-contrast theme check pending
- ✅ UI 2.0 redesign (see the UI 2.0 section above)

## Phase 7 — Optional capture-based distortion 🟡 (v0.13.0-beta.1)

- ✅ Frame source for frame-based effects: Procedural / Custom image / Live screen, global setting, shared shader
  path (`FrameSource` in overlay.hlsl, reference math in `FrameSourceMath`).
- ✅ Global frame source (v0.13.0-beta.2): Live Screen preferred by default (capture still needs consent), one Global
  Frame Source panel, Choose Global Image, Apply to All Frame Effects, per-effect overrides (Advanced) stored globally,
  live screen and image bound together, schema-6 migration that keeps saved choices.
- ✅ Custom image: WIC decode (PNG/JPG/WebP/BMP, alpha kept), fit/fill/stretch, crop, zoom, opacity, background,
  missing/damaged-file handling, 4096 px bound; also shown in the in-app monitor.
- ✅ Live screen: explicit consent, Windows Graphics Capture per display or via the system picker, overlays excluded
  with `WDA_EXCLUDEFROMCAPTURE` (refused if exclusion fails), GPU-only frame history (1–4), capped capture rate,
  idle invalidation, device-loss release.
- ✅ Live capture verified on a real desktop with the owner's approval (`--live-check`, Windows 11 build 26200, one
  1920×1080 display, a game running at ~90 % CPU): 351 frames in 16 s at native resolution, every frame copy sampled
  the live screen, overlay excluded, released on source switch, emergency stop in 60 ms, nothing written to disk.
- ⬜ Not yet verified: multi-monitor capture, mixed DPI, the window picker path, protected content, and capture during
  exclusive-fullscreen games.
- ✅ Screen sharing: Show Effects in Screen Shares (verified per-session exclusion), Stream View window for
  application shares, Streaming status + Test Streaming Compatibility, capture probe (18/18 locally on build 26200).
- ⬜ Remote Discord viewer confirmation (entire screen and Stream View); multi-monitor Stream View.

## Phase 8 — Audio and polish ⬜

Original synthesized sounds (off by default, rate-limited, silenced by stop), better curves, rare combinations.

## Phase 9 — Testing and release 🟡

- ✅ 107 automated unit tests (settings, profiles, presets, instability, flash guard, engine scheduling, pause,
  anomaly director, window targeting, pixel font, safety caps for every effect)
- ✅ GUI self-test 103 checks; overlay smoke test of the seven new effects on one 1080p display
  (0 click-through violations, ~58 fps, 0.4 ms CPU/frame, teardown 35 ms)
- ✅ Single-monitor overlay smoke test with performance numbers
- ⬜ Multi-monitor, mixed-DPI, resize, start/stop stress, device-loss, long-session memory tests
- ⬜ Signed self-contained release package
