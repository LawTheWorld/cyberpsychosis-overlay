# Changelog

## Unreleased

- **Why Discord still showed no effects:** the copy of the app used for the Discord test was a 2026-11-25 build
  without the sharing switch; with Live Screen it hides the overlays from every capturer. A Discord *application /
  game-window* share also can never contain the separate overlay windows.
- **Stream View** (Settings → Display → Streaming, Advanced): a normal window, "CYBERPSYCHOSIS Stream View", that
  shows the chosen display with the effects on top, for Discord application-window shares. GPU-only, filtered out of
  its own capture (no feedback loop), opens behind other windows, survives overlay rebuilds, closes with Stop and
  Emergency Stop.
- **Streaming status** and **Test Streaming Compatibility** report four separate levels: visible locally,
  capture-eligible, present in a captured frame, remote viewer. The app never marks the remote level as passed.
- `tools/Cyberpsychosis.CaptureProbe`: owner-approved level-3 check in a separate process (DXGI Desktop Duplication,
  Windows Graphics Capture, GDI, Stream View window). 18/18 on build 26200.
- Settings → Display → Streaming adds **Show Effects in Screen Shares** and reports the Windows
  capture affinity of active overlays. Compatible entire-display shares can include Live Screen
  effects on systems with WGC display-session exclusion. A picked source or an unavailable filter
  keeps Live Screen under global exclusion. [Compatibility and viewer checks](docs/SCREEN_SHARING.md)

## v0.13.0-beta.2 — Global frame source, Live Screen by default

### Changed
- **Live Screen is the preferred frame source** for new installs and new frame-source configurations. Nothing is
  captured at launch: the first time you start effects or a frame-effect preview from the app window, the existing
  permission dialog asks first. If you cancel (or Windows cannot capture), frame effects show procedural imagery and
  the Effects page says why, with **Allow live screen capture…** and the Custom image / Procedural choices next to it.
  Hotkey starts never pop the dialog over a game.
- **Upgrades keep your choice.** A saved Procedural, Custom image or Live screen selection, your image path and image
  settings stay exactly as they were; only settings files without a frame source get the new preference.
- **One Global Frame Source panel** at the top of the Effects inspector replaces the copy that every frame effect's card
  used to show. It controls all 10 frame effects at once and is a global setting: LOW, MEDIUM, HIGH, CYBERPSYCHO,
  Full Spectrum and custom profiles never change it.

### Added
- **Choose Global Image…**: Windows file picker (PNG, JPG/JPEG, BMP, WebP with the Windows codec) → the file is
  validated before anything changes → preview → Custom image becomes the global source for every frame effect. Only
  the path is saved; the file is never changed, copied, uploaded or packaged.
- **Apply to All Frame Effects**: every compatible effect (Frame Multiplication, Recursive Window Echo, Vertical Slice
  Conveyor, Signal Inversion, Edge Leakage, Tearing Rift, Time Skip, Phantom Focus, Temporal Stutter, Frame
  Dislocation) follows the global source. If some effects have their own source, the confirmation lists them first.
  Procedural-only effects (HUD graphics and the rest) are never touched.
- **Per-effect overrides** (Advanced Mode, in the effect's inspector): Use global source (default) / Live screen /
  Custom image / Procedural, with an OVERRIDE badge and **Use global** to return to inheritance. Overrides are stored
  with the global frame source, not in the visual profile. The renderer can show the live screen and the global image
  in the same frame, so overrides can mix sources.
- Advanced Mode "Source settings": the override list, global image fit / fill / stretch, preserve aspect, crop, zoom,
  opacity and background, plus capture source, source region, capture rate and frame history.

### Notes
- Settings schema 6. The old per-effect "Frame source: Procedural" parameter of the active profile becomes a global
  override on first launch (the pre-upgrade settings are backed up as before). Saved profile files keep the old value,
  which is no longer read.
- Effects opt in with `EffectMetadata.UsesFrameSource`; quads carry their source in `Params.W` (2 procedural,
  3 custom image, 4 live screen). See EFFECTS.md.
- Verified offscreen: 776 unit tests, `--selftest` 433/433 (including the GPU custom-image check), stills of the image
  and screen shader paths, and the Effects page in Simple and Advanced Mode. Live capture itself was not re-run
  on screen for this change (it needs the owner's approval); the capture code is unchanged apart from running next
  to the image source.

## v0.13.0-beta.1 — Frame sources and every effect on by default

### Changed
- **Every effect is eligible by default.** Fresh installs and Reset everything start on the new **Full Spectrum**
  creative profile: MEDIUM's strength, frequency, timing and concurrency with all 48 effects enabled. Enabled is
  eligibility; the scheduler still decides how often and how many appear. The four official presets and existing
  profiles are unchanged, and effects you disabled stay disabled.
- **Frame-based effects no longer force the purple procedural skyline.** Frame Multiplication, Recursive Window Echo,
  Vertical Slice Conveyor, Signal Inversion, Edge Leakage, Tearing Rift, Time Skip and Phantom Focus sample a shared
  **frame source**; Temporal Stutter and Frame Dislocation add source-content copies when it is not procedural.
- **Frame Multiplication** keeps its diagonal chain (each copy slightly down and right) and adds a Random direction,
  copy fade, per-copy temporal lag and a per-effect "Procedural" override. Every copy shows the same source region.

### Added
- **Frame source** (Effects › inspector, shared by all frame effects; a global setting that profiles and audio never
  change): **Live screen**, **Custom image** or **Procedural**.
  - Custom image: PNG, JPG/JPEG, WebP (with the Windows codec) or BMP from anywhere; transparency kept; Fit / Fill /
    Stretch, maintain aspect, crop, zoom, opacity, background, reset. Only the path is saved; the file is never
    changed. Missing, renamed or damaged files are reported and effects use procedural imagery meanwhile. Also shown
    in the in-app monitor.
  - Live screen: explicit permission first; Windows Graphics Capture of each display (the screen under each effect, or
    a fixed region) or a window/display chosen in the Windows picker; capture rate 5–60 fps; 1–4 frames of GPU history
    for temporal delay; overlays excluded from capture (refused if exclusion fails); frames never leave GPU memory.
- RenderStill `--image` and `--screen-backdrop` for offscreen stills of the frame-source paths.

### Fixed
- The render context no longer clamps `Color2.W` for frame modes (it is the source rectangle's height there).

### Notes
- Windows projects now target `net10.0-windows10.0.22621.0` (Windows SDK projection for Windows Graphics Capture);
  minimum Windows 10 1809, live capture needs 1903, overlay exclusion 2004.
- **Live screen capture was verified on a real desktop** (owner-approved `--live-check`, one 1920×1080 display, a
  game running): 351 captured frames in 16 s at native resolution, all frame copies sampled the live screen, the
  overlay stayed excluded, ~2.7 ms CPU per overlay frame, capture released on switching source, emergency stop in
  60 ms, nothing written to disk. Multi-monitor and the window picker are not verified yet.
- New `--live-check <file>` QA command (isolated `CYBERPSYCHOSIS_HOME` only; draws on screen ~20 s, so run it only
  with approval). It verifies capture through renderer counters, never pixels.
- The frame-source shader path was trimmed (fit/zoom computed once per pixel; Phantom Focus loops instead of
  unrolling). A cold shader cache still compiles for 30–50 s on a loaded machine (it was already ~28 s before this
  release); the app warms the cache in the background at launch.

## v0.12.0-beta.1 — UI 2.0

A redesigned control panel: the same features, organised so a new user can choose a profile and start effects from
one page, while every advanced control stays one switch away.

### Changed
- **Navigation**: six sections — Dashboard, Effects, Profiles, Studio, Audio, Settings — with in-page tabs. Ctrl+1…6
  open sections in either mode and a section reopens its last tab. A status bar on every page shows the session
  state, active profile, auto-stop or remaining time, overlay FPS and audio, with Pause, Stop and an always-visible
  Emergency stop.
- **Simple / Advanced Mode**: a segmented switch in the sidebar. Simple Mode no longer hides destinations or flips
  the mode when you navigate; Advanced-only tabs (Episodes, Automation, Settings › Advanced) show an explanation
  and a switch. The choice is remembered and never resets settings.
- **Dashboard**: session control (START/STOP, Pause, Emergency stop, live level), visual profile (official preset
  tiles, any-profile picker, intensity, visual quality), session duration, a global audio card (mode, master
  volume, current song with play/pause and next) and a Sandevistan card (state, engage, automatic activation), plus
  live status. "Sound effects" is now "Audio on", which is what it always controlled.
- **Effects**: one virtualised list of all 48 effects grouped into Frame manipulation, Temporal distortion, Optical
  corruption, Neural / HUD and Digital interference, with search, an All / Enabled / Disabled / Favourites filter,
  favourites, inline strength and a Preview/Stop toggle. Selecting an effect loops it in the in-app monitor and opens
  the inspector (strength in Simple Mode, every parameter in Advanced Mode). Colour palettes moved here.
- **Profiles**: Official presets, Creative profiles and Your profiles as clear sections; Create profile and Blank
  profile up front; a details pane with Use this profile, Duplicate, Export, Rename, Delete and Load at launch;
  names are asked for in a prompt instead of a shared text box.
- **Audio studio**: a persistent GLOBAL AUDIO SETTINGS header with audio on and master volume, then Overview,
  Music, Ambience, Reactive & takeover and (Advanced) Advanced sections. Effect sounds volume is visible in Simple Mode.
- **Studio**: Timeline, Episodes, Sandevistan and Automation tabs with plain-language labels.
- **Settings**: General, Display (with game mode), Performance (with graphics quality), Session (duration and safety
  limits), Hotkeys (emergency stop, pause, Sandevistan), Audio devices, Advanced (data, reset, legacy audio) and About
  (version, privacy, diagnostics).
- **Design system**: charcoal surfaces, restrained crimson and muted cyan, sentence-case labels, a consistent type
  scale, editable slider values (type a number, Enter applies, Esc reverts), status badges, a page fade and a brief
  "Saved" confirmation — all without motion when reduced motion is on.

### Added
- Profile episode scheduling (on/off, frequency, intensity, complexity, recovery) in Studio › Episodes; it had no
  GUI before.
- Favourite effects (a global UI preference).

### Notes
- All settings, profiles and effect ids are unchanged; the only new setting is the favourites list.
- Visual review used off-screen renders of every page at full and minimum size, 100/125/150 % scaling. Hover states,
  live sessions and real high-DPI hardware were not reviewed on screen.

## Unreleased (before UI 2.0)

- Added twelve frame, optical and signal effects with per-monitor previews, advanced controls and profile automation. Frame Multiplication uses the generated-content fallback on this branch.
- All twelve expansion effects now use their approved ElevenLabs recordings in the default Library pack. Advanced Audio Studio supports per-effect enable, volume, Preview/Stop Preview, replacement, frequency and animation timing.
- New global settings select Hybrid and the machine's Default playlist. The master audio switch still starts off. Saved audio modes and named playlists take precedence.

## v0.11.0-beta.2 — Session playback and breakdown mixing

Start Effects plays the selected song in music-enabled modes. Pause holds the position, and Stop Effects holds music unless independent playback is enabled. Audio previews share one cancellable transport. Dynamic mixing can bring the ambience forward during major breakdowns and restore the saved mix. Profiles now has independent scrollable library and details panes.

## v0.11.0-beta.1 — Global audio

Visual profile changes retain the player, playlist and mix. Frequency sets the chance and minimum spacing of visual distortion events. Strength sets processor depth. Music and ambience gain envelopes recover after episodes, Sandevistan and the three takeover styles. Audio now has a takeover preview and separate saved and live music levels.


## v0.10.0-beta.1 — Adaptive audio

The desktop now sounds like one malfunctioning cybernetic system: the visuals, an intensity-following ambient
soundtrack, your own music and the Sandevistan interact.

### Added
- **Audio modes** — EFFECTS ONLY, ADAPTIVE AMBIENCE, CUSTOM MUSIC, HYBRID, MUTED — switchable live in the Audio Studio.
  Independent MUSIC / AMBIENCE / EFFECT SOUNDS volumes under the master, ducking of the ambience under loud music,
  a temporary ambience lift during cyberpsychosis episodes, one limiter (≤ −1 dBFS) for everything.
- **Adaptive ambient soundtrack** — five original bands (STABLE SIGNAL 0–20 %, NEURAL INTERFERENCE, SIGNAL
  INSTABILITY, CRITICAL NEURAL STATE, CYBERPSYCHO >80 %) that follow the live intensity (timeline curve, presets,
  manual, progressive, randomized). Crossfades with selectable length and curve, boundary hysteresis and a hold time
  so hovering at a threshold never flips the track, optional glitch transitions, per-band level/loop, PREVIEW without
  starting the overlay, and REPLACE with a file of your own. Only owner-approved tracks are bundled
  (docs/AMBIENT_AUDIO_APPROVAL.md).
- **Custom music player** — MP3, WAV, FLAC, OGG, M4A/AAC, WMA, AIFF; import files, folders or drag-and-drop;
  playlists (new, save as, load, delete; last playlist and song remembered), play/pause/stop/previous/next, seek,
  shuffle, repeat track/playlist, remove, clear. Songs are only referenced: never modified, copied or uploaded; moved
  files are marked MISSING and skipped. Music never starts on its own.
- **Real-time music distortion**, reversible and synced to the visuals: time dilation (tape slowdown or
  pitch-preserving stretch), pitch drop/rise/sweep/micro-instability, glitch stutter, bitcrush, signal dropout, stereo
  desync and sweep, digital distortion with filter modulation, temporal echo, and a coordinated temporal recovery.
  Configurable effect-to-audio mappings (e.g. Frame Collapse → stutter + dropout, Signal Decay → bitcrush, Sandevistan
  → time dilation, episodes → staged breakdown), priorities (Sandevistan > episodes > director events > effects),
  concurrency cap and cooldown. Previews per processor.
- **Automatic Sandevistan** — activation modes MANUAL / AUTOMATIC / HYBRID / DISABLED per profile; frequency
  RARE / NORMAL / FREQUENT / CUSTOM (per intensity band); minimum/maximum gaps, probability, duration, per-session limit,
  permission during episodes and timelines; TEST ACTIVATION. Never while paused or stopped, never restarts a running
  engagement; timeline keyframes and episodes take precedence. Manual, automatic, timeline and episode activations share
  one lifecycle — visual, sound cues, music time dilation and recovery.
- Output device and buffer selection (shared mode only).

### Changed
- Official presets: MEDIUM, HIGH and CYBERPSYCHO allow automatic Sandevistan (HYBRID; rare / normal / frequent).
  LOW stays MANUAL. Saved profiles keep MANUAL until changed.
- Settings schema 4 / profile format 3. Existing settings and profiles migrate automatically and keep their behaviour
  (EFFECTS ONLY audio, MANUAL Sandevistan).
- Timeline and episode Sandevistan events no longer end an engagement that is already running (they used to toggle it
  off when "hotkey ends early" was on).
- The Sandevistan effect description no longer claims it "never triggers on its own".

### Fixed
- 24-bit WAV files written as WAVE_FORMAT_EXTENSIBLE (most 24-bit WAVs) could not be decoded for streaming.

### Dependencies
- NAudio.Vorbis 1.5.0 and NVorbis 0.10.4 (MIT) for OGG Vorbis.

### Known limitations
- Not yet verified by ear on real material: distortion character on a range of songs, ducking balance, long sessions
  with music, device hot-plug during playback. Ambient bands 2–5 were approved by the owner's standing instruction,
  not after individual listening.
- The ambient tracks were generated on an ElevenLabs free-tier account; check ElevenLabs' terms for free-tier output
  before redistributing them commercially.

## v0.9.0-beta.1

First public beta. See `docs/releases/v0.9.0-beta.1.md`.
