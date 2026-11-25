# CYBERPSYCHOSIS

A Windows desktop experience that makes your screen look like a cybernetic visual system breaking down: RGB
desynchronisation, decoder-style block corruption, fracturing glass, windows that fragment and leave ghost
frames, malfunctioning fictional HUDs, a "Sandevistan" time-slow effect and coordinated breakdown episodes —
with optional original sound design.

In **Effects Library**, search for **Frame Multiplication** to preview a chain of repeated generated frames. Open Advanced Settings to change its direction, copy count, delay and recovery.

In **Audio Studio → Advanced Settings → Per-effect volume**, expand **Sound candidate and timing** to audition, approve, replace or disable a candidate. The review folder is `sound-review` under the app's data directory. Place the MP3s there alongside `effect-candidates.json` from `audio-review` to match them by filename and checksum, or choose a local file manually. Local approval makes the clip available for that effect on this PC. The sound pack and personal music files are managed separately.

**It is a non-destructive visual overlay.** Everything is drawn by this app into transparent, click-through,
topmost windows. It never moves, resizes, reads or modifies other applications, files, settings or input.
Stop it (or close it) and every trace disappears instantly.

> Inspired by the *idea* of cyberpsychosis in the cyberpunk genre. All visuals, shaders, sounds, names and the
> icon are original. No game, film or anime assets are used.

![Dashboard in Simple Mode](docs/images/dashboard-simple.png)

## Status

**v0.11.0-beta.2 release candidate.** Audio settings apply to all visual profiles. The Audio page includes reactive volume and previews for Cinematic, Glitch Cut and Total Breakdown. See [the listening walkthrough](docs/AUDIO.md#listening-review).

**v0.10.0-beta.1 — adaptive audio draft.** Adds adaptive audio: an intensity-following ambient soundtrack, your own music with
real-time distortion synced to the visuals, a Hybrid mix, and automatic Sandevistan activation. Tested on Windows 11
with one 1080p display; see [Known limitations](#known-limitations). History: [CHANGELOG.md](CHANGELOG.md),
plans: [ROADMAP.md](ROADMAP.md).

## Features

- **36 effects** (Effects page): RGB desync, block corruption, data tearing, chromatic shockwave, neural fracture,
  reality shatter, signal cascade, perception collapse, temporal echo/stutter and more. Each has strength,
  frequency, duration, cooldown, opacity, speed and colours, with live preview. See [EFFECTS.md](EFFECTS.md).
- **Four official presets** — LOW, MEDIUM, HIGH, CYBERPSYCHO ([PRESETS.md](PRESETS.md)) — plus creative profiles
  (Neural Breakdown, Sandevistan Overdrive, Optical Failure, Ghost Protocol, Blackout Protocol, Unstable Chrome…)
  and unlimited custom profiles (save, duplicate, rename, export, import).
- **Simple Mode / Advanced Settings.** New users see one dashboard: preset, profile, effect strength, visual
  quality, session duration, sound on/off and volume. The **ADVANCED SETTINGS** switch reveals every page and
  control. Switching only changes what is shown — nothing is reset.
- **Configurable session duration**: 15 min, 30 min, 1 h, 2 h (default), 4 h, custom (1 min–24 h) or unlimited,
  with remaining time, pause and restart.
- **Studio** (Advanced): Intensity Timeline (keyframed master and per-effect intensity, e.g. 100 → 70 → 100 → 40 %),
  Episode Studio (author your own audiovisual episodes), Sandevistan (hotkey-triggered time slow), Instability
  (manual / progressive / randomized), anomaly director with staged events.
- **Audio** (off by default): two sound packs — LIBRARY (original sounds generated for this project) and ORIGINAL
  (synthesised in code) — synchronised with the visuals, quiet mode, per-category/effect volume, own clips.
  Never changes the Windows or device volume.
- **Graphics**: Direct3D 11 + DirectComposition, per-monitor DPI aware, visual quality slider, adaptive quality,
  FPS cap; Gaming Mode lowers intensity while a borderless-fullscreen game is in front.
- **Safety**: emergency stop hotkey that works from any application, pause hotkey, photosensitivity limits that
  cannot be turned off (see [Privacy and safety](#privacy-and-safety)).

![Episode Studio (Advanced Settings)](docs/images/episode-studio.png)

## System requirements

- Windows 10 (version 1803 or later) or Windows 11, **x64**
- A Direct3D 11 GPU (feature level 11.0). Without one it falls back to the slower WARP software renderer.
- About 250 MB of free disk space; no administrator rights; no .NET installation needed (self-contained).

## Installation

1. Download the Windows x64 ZIP for the published version from the [Releases](../../releases) page.
2. Optional: verify it — `Get-FileHash .\CYBERPSYCHOSIS-v0.9.0-beta.1-win-x64.zip -Algorithm SHA256` must match
   the published `.sha256`.
3. Extract the ZIP anywhere (e.g. `Documents\CYBERPSYCHOSIS`). Keep the `audio` folder next to
   `Cyberpsychosis.exe` — without it the app uses the synthesised sound pack and has no ambient soundtrack.
4. Run `Cyberpsychosis.exe`. The build is **not code-signed**, so Windows SmartScreen may show "Windows protected
   your PC": choose **More info → Run anyway** only if the file came from this repository's release.

The first launch compiles the overlay shader in the background (a few seconds); later launches use a cache.

**Uninstall:** delete the folder and `%APPDATA%\Cyberpsychosis`. If you turned on *Launch at Windows sign-in*, turn
it off first.

## Using it

1. Choose a preset (LOW → CYBERPSYCHO) or any profile in the PROFILE list.
2. Adjust **EFFECT STRENGTH** (how strong effects look) and **VISUAL QUALITY** (rendering detail; lower it on slow
   PCs — it never changes intensity).
3. Pick a **SESSION DURATION**.
4. Press **START EFFECTS**. Effects never start by themselves — not even at Windows sign-in.
5. **PAUSE** hides everything instantly and freezes the session (and its timer); **RESUME** continues.
6. Stop with **STOP EFFECTS**, the **■ STOP** button in the title bar, the tray icon, or the emergency hotkey.

| Hotkey (default, changeable in Settings) | Action |
|---|---|
| **Ctrl + Alt + Shift + F12** | **Emergency stop** — removes every overlay window and silences audio, from any app |
| Ctrl + Alt + Shift + F10 | Pause / resume |
| Ctrl + Alt + Shift + F9 | Sandevistan (when enabled) |
| Ctrl + 1…9 (in the app) | Jump to a page |

Closing the window keeps the app in the tray (configurable); exit from the tray menu.

### Presets

| Preset | What it feels like |
|---|---|
| LOW | Subtle background interference: small, rare glitches; the desktop stays mostly normal. |
| MEDIUM | Noticeable recurring instability: RGB splits, localised bursts, small coordinated events. |
| HIGH | Severe, frequent interference: strong displacement, large block artifacts, multiple simultaneous effects. |
| CYBERPSYCHO | The signature breakdown: directed pacing — instability, escalation, full coordinated collapse, sudden stabilisation, repeat. Asks for confirmation. |

Presets are read-only templates; your edits are kept as a modified copy or saved as a custom profile.

### Session duration

The duration is the **total running time** of a session; paused time is not counted. Changing it during a session
keeps the time already run (choosing a duration shorter than that stops effects at once, through the normal safe
stop). **RESTART TIMER** gives the full duration again without stopping. **UNLIMITED** disables only the
auto-stop — emergency stop, pause, photosensitivity limits and resource limits keep working. The choice is saved.

### Simple Mode and Advanced Settings

| Simple Mode (default for new installs) | Advanced Settings |
|---|---|
| Dashboard, Profiles, Audio, Settings | + Effects, Intensity Timeline, Episode Studio, Sandevistan, Instability, Graphics Quality, Performance, Gaming Mode, Displays & Look |
| Essential controls on each page | Every control: per-effect settings, frequency, cooldowns, timelines, mixer, hotkeys, data, diagnostics |

Hidden settings keep their values and keep working. Settings files from earlier builds open in Advanced Settings so
nothing you used disappears.

## Troubleshooting

| Problem | Try |
|---|---|
| SmartScreen blocks the app | Unsigned beta build: More info → Run anyway (only for the official release). |
| Nothing appears after START | Check the dashboard readout (Advanced Settings): overlay state and GPU. Exclusive-fullscreen games hide overlays by design; use borderless windowed. |
| Effects are too strong / too frequent | Lower EFFECT STRENGTH, choose LOW, or enable Reduced motion in Settings. |
| Stutters | Lower VISUAL QUALITY or the FPS cap (Performance). |
| No sound | Sound is off by default: turn on *Sound effects*. The app uses the default Windows output device. |
| "Sound library not found" | Keep the `audio` folder next to the exe. |
| Hotkey does not work | Another app owns it; pick another in Settings (the app shows which one is active). |
| Reset everything | Settings → Advanced Settings → DATA → RESET EVERYTHING, or delete `%APPDATA%\Cyberpsychosis`. |

Logs: `%APPDATA%\Cyberpsychosis\logs`.

## Known limitations

- Tested on Windows 11 with a single 1920×1080 display at 100 % DPI and an NVIDIA RTX 2070 SUPER. Multi-monitor,
  mixed DPI (125–200 %), Windows 10, other GPUs, WARP, laptops/battery and long sessions are **not yet verified**.
- Not code-signed (SmartScreen warning).
- Exclusive-fullscreen games cannot be overlaid (by design); borderless windowed works. Gaming-mode detection has
  not been tested against a wide range of real games.
- Sound plays in mono with stereo panning; a few library sounds have no in-app trigger yet (marked PREVIEW ONLY).
- No automatic updates; download new versions from Releases.

## Privacy and safety

- **Nothing leaves your PC**: no telemetry, no network access, no analytics. The app does not capture or read your
  screen or other applications' contents; window tracking reads only window *positions and sizes*.
- **Non-destructive**: no other process, window, file, input or system setting is touched. The only registry write
  is the opt-in *Launch at Windows sign-in* value (`HKCU\…\Run`). Settings, profiles, logs and the shader cache are
  local files in `%APPDATA%\Cyberpsychosis`.
- **Photosensitivity**: the app contains flickering glitch imagery. Large-area flashes are capped at 3 per second
  (WCAG general flash threshold), large elements have opacity caps and minimum fade times, and there are no
  full-screen flashes. Reduced motion is available. If you are sensitive to flashing images, do not use it.

Details: [SAFETY.md](SAFETY.md).

## Building from source

Requires the .NET 10 SDK on Windows.

```powershell
dotnet build Cyberpsychosis.slnx
dotnet test tests/Cyberpsychosis.Tests
dotnet run --project src/Cyberpsychosis.App
./scripts/publish.ps1          # portable release ZIP + SHA-256 in artifacts/release
```

QA tools (set `CYBERPSYCHOSIS_HOME` to an empty folder to keep test data separate):

```powershell
Cyberpsychosis.exe --selftest selftest.txt          # drives the real view-models, no overlay
Cyberpsychosis.exe --render-pages .\pages           # off-screen PNGs of every page (both modes)
Cyberpsychosis.exe --release-check release.txt      # ~1.5 min ON SCREEN: overlay, audio, duration, emergency stop
dotnet run --project tools/Cyberpsychosis.OverlaySmoke -- --seconds 5   # draws every effect on screen
```

Documentation: [ARCHITECTURE.md](ARCHITECTURE.md) · [EFFECTS.md](EFFECTS.md) · [PRESETS.md](PRESETS.md) ·
[SAFETY.md](SAFETY.md) · [PERFORMANCE.md](PERFORMANCE.md) · [docs/AUDIO.md](docs/AUDIO.md) ·
[docs/TIMELINE.md](docs/TIMELINE.md) · [docs/EPISODES.md](docs/EPISODES.md) · [docs/MANUAL-TESTS.md](docs/MANUAL-TESTS.md)

## License

No license has been chosen yet; until one is added, all rights are reserved by the author. Bundled third-party
components and their licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
