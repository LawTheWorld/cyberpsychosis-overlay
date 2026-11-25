# Changelog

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
