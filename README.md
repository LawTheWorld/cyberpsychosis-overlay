# CYBERPSYCHOSIS

A Windows desktop visual experience that makes an otherwise normal desktop look like it is suffering
from cybernetic hallucinations: corrupted signal blocks, torn scanlines, calibration grids, red neural
pulses and interference creeping in from the edges.

**It is a non-destructive visual overlay.** Everything you see is drawn by this app into transparent,
click-through, topmost windows. It never moves, resizes, reads or modifies other applications, files,
settings or input. Stop it (or kill it) and every trace disappears instantly.

> Inspired by the *idea* of cyberpsychosis in the cyberpunk genre. All visuals, shaders, names and the
> icon are original. No game assets are used.

## Status

Early development (v0.1). See [ROADMAP.md](ROADMAP.md) for what is done and what is next.

Working today:

- Themed WPF control panel: Dashboard, Effects Library, Instability, Profiles, Appearance & Displays,
  Performance, Settings (Audio is a placeholder page; there is no audio yet).
- Direct3D 11 + DirectComposition overlay on every enabled monitor, per-monitor DPI aware, click-through.
- Six effects, each with enable, strength, frequency, duration, cooldown, opacity, speed, colours,
  effect-specific settings, preview and reset — all applied live:
  Digital Noise (B1), Horizontal Data Tearing (A4, synthetic), Scanline Disruption (B2),
  Corrupted Grid (B4), Red Neural Pulse (B5), Peripheral Interference (B8).
- In-app animated monitor that renders the selected effect with the same engine and shader, offscreen.
- Master intensity (scales strengths proportionally) and master frequency.
- Instability 0–100 with Manual / Progressive / Randomized modes; weighted scheduler with cooldowns,
  repetition avoidance, simultaneous-effect budget.
- Six built-in presets plus user profiles (save, update, duplicate, rename, delete, export, import).
- Emergency stop hotkey (default **Ctrl+Alt+Shift+F12**, with automatic fallbacks), tray menu with
  EMERGENCY STOP, always-visible STOP button, session time limit, photosensitivity limits.
- Settings persist as local JSON; import/export; reset.

Not yet: window-aware effects (Phase 4), HUD/neural text hallucinations (Phase 3 remainder),
coordinated multi-stage events (Phase 5), capture-based distortion (Phase 7), audio (Phase 8).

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
- [EFFECTS.md](EFFECTS.md) — every effect and how to add one
- [SAFETY.md](SAFETY.md) — non-destructive guarantees and photosensitivity policy
- [PERFORMANCE.md](PERFORMANCE.md) — budgets, measurements, tuning
- [ROADMAP.md](ROADMAP.md) — phases and status
- [docs/MANUAL-TESTS.md](docs/MANUAL-TESTS.md) — manual visual / multi-monitor / DPI test procedures
