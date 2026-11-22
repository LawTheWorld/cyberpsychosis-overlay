# CYBERPSYCHOSIS

A Windows desktop visual experience that makes your desktop (and borderless-windowed games) look like
a cybernetic visual system breaking down: RGB desynchronisation, decoder-style block corruption, windows
that fragment and leave ghost frames, malfunctioning fictional HUDs and coordinated breakdown events.

**It is a non-destructive visual overlay.** Everything you see is drawn by this app into transparent,
click-through, topmost windows. It never moves, resizes, reads or modifies other applications, files,
settings or input. Stop it (or kill it) and every trace disappears instantly.

> Inspired by the *idea* of cyberpsychosis in the cyberpunk genre. All visuals, shaders, names and the
> icon are original. No game assets are used.

## Status

Early development (v0.1). See [ROADMAP.md](ROADMAP.md) for what is done and what is next.

Working today:

- Themed WPF control panel: Dashboard (with the four presets, Start/Stop, Pause/Resume, Emergency Stop),
  Effects Library, Instability (incl. the anomaly director), Profiles, Appearance & Displays, Performance,
  Settings (Audio is a placeholder page; there is no audio yet).
- Direct3D 11 + DirectComposition overlay on every enabled monitor, per-monitor DPI aware, click-through.
- Thirteen effects, each with enable, strength, frequency, duration, cooldown, opacity, speed, colours,
  effect-specific settings, preview and reset — all applied live. Phase 3 core glitches:
  RGB Desynchronization (C1), Digital Block Corruption (C2), Window Fragmentation (A2), Ghost Frames (C3),
  HUD Corruption (D1), Window Border Instability (A3), Neural Warning Storm (D2); plus Digital Noise,
  Horizontal Data Tearing, Scanline Disruption, Corrupted Grid, Red Neural Pulse, Peripheral Interference.
  All are synthetic overlay drawings — no screen pixels are sampled or shifted.
- Window awareness: visible window *bounds* (never contents) are read ~4×/s while effects run, so window
  effects attach to real windows; a borderless-fullscreen foreground window switches them to whole-display
  "game mode".
- Anomaly director: five staged event templates (Signal Storm, Window Desync, Neural Collapse, Optical
  Breakdown, Critical Overload) with focus targeting, sudden stabilisation, recovery periods, complexity
  tiers and CYBERPSYCHO breakdown pacing.
- In-app animated monitor that renders the selected effect with the same engine and shader, offscreen.
- Master intensity (scales strengths proportionally) and master frequency.
- Instability 0–100 with Manual / Progressive / Randomized modes; weighted scheduler with cooldowns,
  repetition avoidance, simultaneous-effect budget.
- Exactly four official presets — **LOW, MEDIUM, HIGH, CYBERPSYCHO** (see [PRESETS.md](PRESETS.md)) —
  plus six creative profiles (Neural Breakdown, Sandevistan Overdrive, Optical Failure, Ghost Protocol,
  Blackout Protocol, Unstable Chrome) and a blank Custom template, and unlimited custom profiles (new, save,
  save as, duplicate, rename, delete, export, import, reset, startup profile, auto-save). Built-ins are read-only;
  edits are kept as a modified working copy or saved as a custom profile. Effects never start automatically.
- **Timeline Studio**: design intensity over time (e.g. 100 → 70 → 100 %) with master and per-effect curves,
  Sandevistan, episode, audio-cue and recovery events; saved with the profile. See docs/TIMELINE.md.
- **Audio Studio**: original synthesised sounds (no samples) synchronised with the visuals — off by default,
  per-category and per-effect volume, quiet mode, previews, import of clips you have the rights to. Never changes
  Windows volume; emergency stop silences instantly. See docs/AUDIO.md.
- Pause/Resume (dashboard, tray, global hotkey **Ctrl+Alt+Shift+F10**) hides effects instantly and
  freezes the session; resume continues it.
- Emergency stop hotkey (default **Ctrl+Alt+Shift+F12**, with automatic fallbacks), tray menu with
  EMERGENCY STOP, always-visible STOP button, session time limit, photosensitivity limits.
- Settings persist as local JSON; import/export; reset.

Not yet: the rest of the effect library (pixel dissolve, data smearing, signal loss, …), automatic
desktop/game profile switching rules, capture-based distortion (Phase 7), audio (Phase 8). Multi-monitor,
mixed DPI and real games beyond a quick borderless check are not verified.

## Requirements

- Windows 10 (1803+) or Windows 11, x64
- A Direct3D 11 (feature level 11.0) GPU. Without one it falls back to the WARP software renderer.
- To build: .NET 10 SDK

No administrator rights are needed to run.

## Build, test, run

```powershell
dotnet build Cyberpsychosis.slnx
dotnet test tests/Cyberpsychosis.Tests
dotnet run --project src/Cyberpsychosis.App
```

Self-contained release build (no .NET install needed on the target machine):

```powershell
dotnet publish src/Cyberpsychosis.App -c Release -r win-x64 --self-contained true -o publish/win-x64
```

### QA tools

```powershell
# Real overlay smoke test: renders every effect, verifies click-through via the system hit test,
# measures cost and checks that stopping removes every overlay window. Draws on screen for ~5 s.
dotnet run --project tools/Cyberpsychosis.OverlaySmoke -- --seconds 5 --shot overlay.png

# GUI self-test: drives the real view-models and checks every control reaches the engine.
Cyberpsychosis.exe --selftest selftest.txt

# Render every page of the UI to PNG from an off-screen window (does not start the overlay).
Cyberpsychosis.exe --render-pages .\pages
```

Set `CYBERPSYCHOSIS_HOME` to a folder to keep test runs away from your real settings.

## Using it

1. Launch CYBERPSYCHOSIS. Effects are **off** until you press **START EFFECTS**.
2. Choose a profile (Profiles) or tune effects individually (Effects Library). Press **PREVIEW** on any
   card to see it immediately, or **WATCH** to loop it in the in-app monitor only.
3. Stop any time: the **STOP** button in the title bar, **STOP EFFECTS**, the tray menu, or the
   emergency hotkey from any application.

Closing the window keeps the app in the tray (configurable). Exit from the tray menu.

## Data & privacy

Settings, profiles, logs and the shader cache live in `%APPDATA%\Cyberpsychosis`. Nothing is sent
anywhere and no screen content is captured. See [SAFETY.md](SAFETY.md).

## Documentation

- [ARCHITECTURE.md](ARCHITECTURE.md) — projects, threads, rendering pipeline, Windows constraints
- [EFFECTS.md](EFFECTS.md) — every effect, the event templates and how to add an effect
- [PRESETS.md](PRESETS.md) — the four official presets and CYBERPSYCHO pacing
- [SAFETY.md](SAFETY.md) — non-destructive guarantees and photosensitivity policy
- [PERFORMANCE.md](PERFORMANCE.md) — budgets, measurements, tuning
- [ROADMAP.md](ROADMAP.md) — phases and status
- [docs/MANUAL-TESTS.md](docs/MANUAL-TESTS.md) — manual visual / multi-monitor / DPI test procedures
