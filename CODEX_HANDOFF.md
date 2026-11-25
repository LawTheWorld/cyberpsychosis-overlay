# CODEX HANDOFF — CYBERPSYCHOSIS v0.11.0

**Read this file, then `CLAUDE.md`, `SAFETY.md` and `ARCHITECTURE.md`, before you change anything.**
`CLAUDE.md` has the project's absolute rules (non-destructive overlay, photosensitivity caps, the emergency stop,
exactly four official presets, no ripped or third-party assets). Those rules apply to you too.

The owner's full v0.11 brief came in as a pasted spec. Its parts are summarised under "Remaining work" below.
The owner's priorities, in order:
1. Audio settings must be global. Switching visual profiles must never reset or overwrite them.
2. Custom music must audibly react to the visuals (distortion and volume).
3. The CYBERPSYCHO Music Takeover, in three styles.
4. Two MP3s from the owner's Downloads folder (needs owner verification).
5. A GUI redesign with Simple and Advanced modes.
6. Tests, the release build and a push to a feature branch.

---

## 1. Repository state at handoff

- Branch: **`feature/v0.11-global-audio`**, created locally from `feature/adaptive-audio` at `ad35139`. All work so
  far is in one WIP commit, **`90d7180`**. It has **not been pushed**. Before pushing, split it into focused commits
  (for example with a soft reset) or keep it and add focused commits on top.
- An open PR (LawTheWorld/cyberpsychosis#1, `feature/adaptive-audio` → `main`) holds v0.10.0-beta.1. A draft
  prerelease `v0.10.0-beta.1` also exists. Don't merge or alter either one. Plan the v0.11 PR as a
  **stacked PR with base `feature/adaptive-audio`**, or explain to the owner why you chose otherwise.
- `dotnet build Cyberpsychosis.slnx` **succeeds**.
- `dotnet test tests/Cyberpsychosis.Tests` gives **590 passed, 4 failed**. All 4 failures are expected and need a
  test update (see §3.1).
- The owner's own copy of the app is running from `src/Cyberpsychosis.App/bin/Debug`. Build QA copies with
  `dotnet build src/Cyberpsychosis.App -o <scratch dir>`, and always set `$env:CYBERPSYCHOSIS_HOME` to a scratch
  folder for `--selftest` and other QA runs. Never stop the owner's process.
- File editing: Windows PowerShell 5.1 `Get-Content`/`Set-Content` corrupts the non-ASCII glyphs (■ · — →). Use
  proper UTF-8 tooling.

Changed or new files:
```
M src/Cyberpsychosis.Core/Model/AppSettings.cs           (root Audio, legacy fields, ApplyVisualProfile)
M src/Cyberpsychosis.Core/Model/AudioModeSettings.cs     (new settings classes, new DistortionKinds, defaults)
M src/Cyberpsychosis.Core/Settings/SettingsStore.cs      (schema-5 migration + backups + AudioMigration)
M src/Cyberpsychosis.Core/Profiles/ProfileManager.cs     (profile schema 4)
M src/Cyberpsychosis.Audio/Processing/MusicProcessor.cs  (envelope value/amount fix + 3 new processors)
M src/Cyberpsychosis.Audio/Processing/AudioCoordinator.cs (rewritten: priorities, frequency, volume lanes, takeover)
? src/Cyberpsychosis.Audio/Processing/VolumeLane.cs      (new: runtime gain modifier envelopes)
M src/Cyberpsychosis.Audio/Mixer.cs                      (MusicModifier / AmbientModifier, smoothed)
M src/Cyberpsychosis.Audio/AudioEngine.cs                (type rename only)
M src/Cyberpsychosis.App/Services/ApplicationHost.cs     (OnAudioChanged, migration report, adopt legacy audio)
M src/Cyberpsychosis.App/Services/AudioService.cs        (type rename only — NOT YET WIRED, see §3.2)
M src/Cyberpsychosis.App/Services/QaTools.cs, ReleaseCheck.cs
M src/Cyberpsychosis.App/ViewModels/AudioViewModel.cs, AudioStudioViewModels.cs, PageViewModels.cs
M tests/... (AdaptiveAudioTests, AudioTests, ProfileStudioTests, SoundLibraryTests)
? tests/Cyberpsychosis.Tests/GlobalAudioSettingsTests.cs (new, 12 tests, all passing)
```

---

## 2. What is DONE

### M1 — Global audio settings (done and tested; please review)

**Root cause found:** audio lived in `ExperienceSettings.Audio`, the visual profile, so `ApplicationHost.ApplyProfile`
replaced it on every switch. Built-in presets default to `EffectsOnly`, so switching profiles also paused the music
through `Player.PauseForMode()`. There was a second bug: the `SettingsReplaced` event re-ran
`Audio.Player.Initialize(...)`, and with "resume on startup" that called `Play()`, so **the song restarted on every
profile switch**.

**New layout (settings schema 5):**
- `AppSettings.Audio : GlobalAudioSettings`. The class was renamed from `AudioSettings`. It is the one global audio
  domain and now also owns:
  - `Output` (moved from `Global.AudioOutput`)
  - `Player` (moved from `Global.Music`)
  - `AmbientTracks` (moved from `Global.AmbientTracks`)
  - new `Reactive : ReactiveMusicSettings`
  - new `Takeover : MusicTakeoverSettings`, with three per-style `TakeoverStyleSettings`: `Cinematic`, `GlitchCut`,
    `TotalBreakdown`
  - new `Sandevistan : SandevistanAudioSettings`
  - `MusicOn` / `AmbientOn` (JSON-ignored). These are derived from `Mode` through `AudioModes.Compose`, so there is
    one source of truth for the Simple-mode switches.
- `ExperienceSettings.LegacyAudio` is the old JSON `"audio"` section. It is read for migration only, dropped by
  `Clone()`, never written, and never applied. `GlobalSettings.Legacy{AudioOutput,Music,AmbientTracks}` work the same
  way.
- `AppSettings.ApplyVisualProfile(name, experience)` changes the visual profile only. The host's `ApplyProfile` and
  startup profile both use it.
- `ApplicationHost.OnAudioChanged()` is the call every audio control now uses. It applies audio and debounce-saves.
  It does **not** mark the profile modified and does not republish the engine config.
  - `PublishConfig()` no longer re-applies audio. The one exception is when the `Settings.Audio` object was replaced
    (import or reset), which `SyncAudioObject()` detects by reference. Only that case re-initialises the player once.
  - The `SettingsReplaced → Player.Initialize` hook was removed.
- **Migration** (`SettingsStore.MigrateAudio`):
  - Before migrating a schema below 5, the store copies `settings.json` to
    `backups/settings-schema{N}-{stamp}.json` and copies the profile folder to `backups/profiles-schema{N}-{stamp}/`.
  - The active experience's audio becomes the global audio. That is the owner's most recent audio state.
  - Stored values win over the new defaults.
  - `ApplicationHost.ReportAudioMigration()` writes `backups/audio-migration-*.txt`, listing custom profiles whose old
    audio differed (`AudioMigration.Differences`), and shows a one-time notification.
  - `ApplicationHost.LegacyAudioProfiles()` and `AdoptLegacyAudio(name)` exist so the owner can adopt a profile's old
    audio. **There is no UI for these yet** (add it under Advanced, Settings → Data).
- New defaults (new installs only; migrated users keep their values): music 0.75, ambience 0.30, effects 0.55.
- `--selftest` gained a release-critical check: LOW → HIGH → CYBERPSYCHO → MEDIUM through the real host must keep
  music 70 %, ambience 35 %, distortion frequency 60 %, HYBRID mode and the same player-prefs object. It **passed**
  in a run before the M2 changes. Re-run it after §3.2.

### M2 — Reactive music (partly done: DSP and coordinator written, not wired)

**Why distortion seemed inactive:**
1. Audio reset to `EffectsOnly` on profile switch. This is fixed by M1.
2. **None of the 13 core library effects had a distortion mapping.** Only the advanced effects did, so typical
   LOW/MEDIUM sessions never distorted the music. Every effect now has a default mapping
   (`AudioCoordinator.DefaultMappings`).
3. In `MusicProcessor`, one envelope value served as both intensity and wet mix, so mid strengths were roughly
   squared. `Env` now has a separate `Value` (the 0..1 ramp, used as the wet mix) and `Amount` (the depth). See the
   class comment.
4. Effect sounds at 1.0 masked the processing. The new default is 0.55.

**New processors:** `FilterSweep`, `DigitalTransient` and `VolumeInstability` (appended to `DistortionKind`; the
`Shape` table in the coordinator was extended).

**Distortion Frequency:** new fields `MusicDistortionSettings.Frequency` (Simple mode) and `.Probability`
(Advanced).
- `EffectiveChance` = 0.12 + 0.88·f, times the probability.
- `EffectiveCooldown` = max(min cooldown, 10 − 9.2·f) seconds.
- A failed roll does not start the cooldown. `MaxConcurrent` and `MaxEffectSeconds` still cap everything, so 100 % is
  frequent but never continuous.

**Coordinator rewrite** (`AudioCoordinator.cs`):
- New priority order: `Effect(1) < Event(2) < Sandevistan(3, automatic) < Episode(4) < Takeover(5) < Explicit(6,
  manual/timeline Sandevistan) < Preview(7)`.
  - Emergency → `Reset()`: everything back to exactly 1 immediately.
  - Stop and pause → `RecoverAll()`: smooth release.
- `VolumeLane` (new) holds runtime gain envelopes for the music and the ambience:
  - attack → hold → release with a `RecoveryCurve`, plus an optional wobble and lift
  - floor and ceiling bounds
  - lower-priority requests are dropped while a higher one holds
  - a higher request starts and releases the lower ones with a smooth hand-over
  - fixed capacity, no allocation
- Outputs: `Coordinator.MusicGain` and `Coordinator.AmbientGain`, updated in `Tick()`.
- Reactive volume (`ReactiveMusicSettings`): `DefaultReactions` maps effects to `Dip`, `SuddenDip` or `Instability`.
  Episodes get a `Breakdown` (a gradual dip with a sudden recovery), director events get a `Dip`, and Sandevistan
  gets level transitions from `SandevistanAudioSettings`. Reactive volume has its own frequency and cooldown.
- Constructor: `AudioCoordinator(clock, music, ambient, Func<double>? random = null)`. Inject a deterministic random
  in tests.
- New API:
  - `ApplyAutomation(reactive, takeover, sandevistan)`
  - `OnSandevistanEngaged(bool explicitUser)`
  - `OnCyberpsychoBand()`
  - `PreviewTakeover(style?)`, `CancelTakeover()`, `PreviewReaction(reaction)`
  - `MusicPlaying` (set it every tick)
  - `Phase`, `ActiveTakeoverStyle`
  - `EffectEvents`, `ReactiveEvents`, `Takeovers` (counters)
  - `ReactionFor(id)`

**Mixer:**
- `Mixer.MusicModifier` (0..1.5) and `Mixer.AmbientModifier` (0..1) multiply the slider gains through a one-pole
  filter of about 30 ms.
- The music bus keeps rendering at any modifier value, so the song never pauses or restarts.
- `Kill` resets both modifiers to 1.
- `MusicModifierApplied` and `AmbientModifierApplied` expose the smoothed values for meters and tests.

### M3 — Takeover sequencing (written inside the coordinator, untested)

`TryStartTakeoverLocked` and `ScheduleTakeoverLocked` implement the three styles: the ambient lane fades out over
`FadeOutSeconds`, holds for `SpotlightSeconds`, then fades back in over `FadeInSeconds`. Each style also has its own
music-lane shape and staged distortions, limited by `MaxConcurrent` per style.

Rules already coded:
- HYBRID mode only.
- Needs `MusicPlaying` unless `RequireMusic` is off. The takeover is cancelled, and the ambience returns, if the
  song stops mid-takeover.
- Never two takeovers at once.
- Frequency and cooldown apply, except for previews.
- An explicit Sandevistan cancels a takeover. An automatic Sandevistan waits for the takeover to end, then
  re-engages.
- The takeover replaces the episode's own staged breakdown.
- Mode changes and disabling the takeover cancel it smoothly.

Triggers:
- an episode with complexity ≥ `MinEpisodeComplexity` (default 3)
- `OnCyberpsychoBand()` (intensity > 80 %)
- preview

---

## 3. Remaining work, in this order

### 3.1 Fix the 4 failing tests (start here)

These tests are in `tests/Cyberpsychosis.Tests/AdaptiveAudioTests.cs`, class `AudioCoordinatorTests`:
- In `Create(...)`, pass `random: () => 0.0` and set `s.Frequency = 1` by default. That restores the old
  deterministic 1.2 s cooldown.
- `UnmappedEffect_...`: `scanlines` is now mapped. Use an unknown id, for example `"not-an-effect"`.
- Check `Concurrency_IsCapped` and `CustomMapping_OverridesTheDefault` with the new rolls.
- Also call `c.ApplyAutomation(new() { Enabled = false }, new() { Enabled = false }, new())` where a test must stay
  free of reactive or takeover side effects.

### 3.2 Wire the coordinator into `AudioService` (src/Cyberpsychosis.App/Services/AudioService.cs)

- `Apply(GlobalAudioSettings s)`: also call `Coordinator.ApplyAutomation(s.Reactive, s.Takeover, s.Sandevistan)`.
- `ControlTick()`:
  - Set `Coordinator.MusicPlaying = Player.IsPlaying && s.Mode.HasMusic()` before `Coordinator.Tick()`.
  - After the tick, set `mixer.MusicModifier = Coordinator.MusicGain` and
    `mixer.AmbientModifier = Coordinator.AmbientGain`.
  - When `Selector.Band` changes to 4 during a session, call `Coordinator.OnCyberpsychoBand()`.
  - Optionally skip the ambient band-change glitch while a takeover is active.
- Sandevistan source: the engine knows it (`_svSource` / `_svClaimSource` in
  `EffectEngine.EmitAudioTransitions`, enum `SandevistanSource { None, Manual, Automatic, Timeline, Episode }`).
  - Add a default interface method to `IAudioEventSink`:
    `void SandevistanPhaseChanged(SandevistanPhase phase, SandevistanSource source) => SandevistanPhaseChanged(phase);`
  - The engine should call the two-argument overload. `AudioService` implements it with
    `Coordinator.OnSandevistanEngaged(explicitUser: source is Manual or Timeline)`.
  - This keeps the existing test fakes compiling.
- Add `PreviewTakeover(TakeoverStyle?)` and `PreviewReaction(...)` pass-throughs that check `_settings.Enabled`, like
  `PreviewDistortion`.
- `Pause()`, `SessionStopped()` and `EmergencyStop()` already call `RecoverAll` or `Reset`. Confirm that the mixer
  modifiers return to 1: Reset sets the gains to 1, and the next tick copies them to the mixer. On emergency, also set
  the mixer modifiers to 1 directly.
- The control tick is 20 Hz on a timer thread. Do not allocate per tick.

### 3.3 Tests to add (owner's list in §12 of the brief, plus additional requirement §6)

Use `ManualAudioClock` and a deterministic random.
- Frequency: more effect events at f=1 than at f=0.2 for the same effect stream; none at f=0; cooldown floor respected.
- Strength: `MusicProcessor` output deviation from the input grows with depth (render a sine through it).
- `VolumeLane`: dip → recovery to exactly 1; never below the floor; priority drop and hand-over; held + `ReleaseTag`;
  continuity (no step larger than X between 50 ms samples).
- Reactive volume: user music 0.80 with an effective dip to about 0.45 recovers to 1.0, and the saved
  `Mix.MusicVolume` stays 0.80.
- Takeover, each of the 3 styles:
  - ambient gain reaches 0 in the spotlight and returns to 1 after `TotalSeconds`
  - the music gain is never 0
  - no takeover without music (`RequireMusic`)
  - no takeover outside HYBRID mode
  - cooldown and frequency respected
  - no overlapping takeovers
  - pause, stop and emergency cancel it
  - per-style values persist through JSON
- Sandevistan: an automatic engagement during a takeover waits, then re-engages; an explicit engagement cancels the
  takeover.
- Mixer: music is more prominent than ambience at the defaults (render equal-level inputs, compare bus peaks); no
  clipping with every bus at full plus distortion (`|out| ≤ AudioFormat.Ceiling`); a modifier of 0 still advances the
  music input (song continuity).
- Long-session stability: thousands of simulated ticks and events; no growth in the staged list or lanes; gains
  finite.
- Missing or imported MP3 playback: see the existing `MusicPlayer` and playlist tests.

### 3.4 GUI (M5/M6). Use the project skill `.claude/skills/cyberpsychosis-design` if your tooling can read it

- Pages: `src/Cyberpsychosis.App/Views/Pages.xaml` (about 1900 lines of DataTemplates), `MainWindow.xaml`,
  `Themes/Theme.xaml`.
- View-models: `ViewModels/*`. Navigation keys and Simple mode: `MainViewModel.SimpleKeys`,
  `PageViewModel.IsAdvanced`. The current navigation has 13 pages.
- Owner's target navigation: Dashboard, Effects, Profiles, Studio (timeline + episodes), Audio, Settings.
  - Merge closely related pages instead of keeping separate ones.
  - Fix uneven columns, empty areas, oversized cards and resize behaviour. Use Grid star sizing and
    `UniformGrid`/`WrapPanel` where it fits.
  - Check at 100/125/150 % DPI and at small window sizes with `--render-pages`.
- Audio page header: **"GLOBAL AUDIO SETTINGS — These settings apply to every visual profile."** Show the effective
  live level ("MUSIC 80 % · NOW 45 %") separately from the saved slider.
- Simple-mode audio controls:
  - Audio Mode
  - Music On/Off (`MusicOn`) and Ambient On/Off (`AmbientOn`)
  - Music volume and ambience volume
  - Music Distortion On/Off, Strength, Frequency (`DistortionFrequency` already exists in the view-model)
  - Reactive Music Volume on/off and strength
  - Takeover On/Off, Takeover Style (three options), Preview Takeover
  - Tooltips, and no DSP jargon
- Advanced (expanders):
  - per-processor switches (rows already include the 3 new kinds)
  - mappings, plus reactive per-effect reactions (`Reactive.Reactions`)
  - ducking and envelopes (`DuckDepth`, `AttackSeconds`, `ReleaseSeconds`, `MinLevel`, `MaxLift`, `Curve`,
    `FluctuationStrength`)
  - pitch range, time-stretch mode, crossfade curves
  - probabilities and cooldowns (`Distortion.Probability`, `CooldownSeconds`, `Takeover.Frequency`,
    `CooldownSeconds`, `MinEpisodeComplexity`, `TriggerOnMajorEpisodes`, `TriggerOnCyberpsychoBand`, `RequireMusic`)
  - per-style takeover timings and depths (edit `Takeover.For(style)`; style values persist independently)
  - `MaxConcurrent`
  - Sandevistan audio (`TimeDilation`, `MusicLevel`, `AmbientLevel`, `TransitionSeconds`)
  - output device and buffer
  - adopt legacy profile audio and open the migration report
- Remove the profile-scoped "Sandevistan auto" shortcut from the Audio page (it edits the profile). Keep it on the
  Sandevistan page.
- Every audio control must call `Host.OnAudioChanged()`, never `OnExperienceChanged()`.
- Advanced mode only changes visibility. Never reset hidden values.
- After the GUI work, update the self-test navigation check (`"navigation: 13 pages"` in `QaTools.cs`) and the
  `--render-pages` outputs.

### 3.5 M4 — The two MP3s in Downloads (needs the owner's verification first)

- Look in `$env:USERPROFILE\Downloads`, and check the registry key
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders` value
  `{374DE290-123F-4565-9164-39C4925E467B}` in case Downloads is redirected.
- List the recent `*.mp3` files with name, size, modified time, duration, sample rate and tags. NAudio
  `MediaFoundationReader` or `Mp3FileReader` work, as does `TagLib` if present (don't add a dependency for this alone).
- **Show the candidates to the owner and wait for confirmation.** Don't assume the two newest files are the right
  ones.
- After confirmation, add them as **file references** to a local playlist through the app's `PlaylistStore` under
  `CYBERPSYCHOSIS_HOME`/`%APPDATA%`, preserving their order.
  - Never copy, convert, modify, upload or commit them, or bundle them in a release.
  - Don't invent titles.
- The shipped app already has Import Music (file, folder, drag-and-drop) in the music player.

### 3.6 Docs, version and release (M8)

- Bump `Directory.Build.props` from `0.10.0-beta.1` to **`0.11.0-beta.1`**.
- Update `CHANGELOG.md`, `ROADMAP.md`, `ARCHITECTURE.md` (the settings domains, the coordinator and priorities, and
  the volume lanes), `CLAUDE.md` (settings rules: `Settings.Audio` and `OnAudioChanged`), `README.md`, and
  `docs/` audio notes. Don't document unfinished features as done.
- Run `./scripts/publish.ps1` to produce `artifacts/release` (single-file exe, `audio/`, zip, SHA-256).
  - Verify the shader and the APPROVED ambient tracks are included.
  - Verify no user music, user settings or temporary files are included.
  - Never change the ambient `ambient.json` approval status without the owner's approval.
- Test the **published** exe with `--selftest`, with `CYBERPSYCHOSIS_HOME` set.
- Test migration by copying a v0.10 `settings.json` into a scratch `CYBERPSYCHOSIS_HOME`, launching, and checking the
  backups and the report.
- `--release-check` draws on screen for about 1.5 minutes. **Ask the owner first.**
- No real listening review has been done. Don't claim the mix "sounds good" because tests pass. Ask the owner to
  listen, or render offline WAVs (`--export-sounds` style) for review.

### 3.7 Git and GitHub (the owner authorised commit and push to a feature branch)

- Make focused commits, for example:
  1. settings / global audio + migration + tests
  2. DSP + coordinator + mixer
  3. takeover
  4. GUI
  5. docs / release
- End each commit message with the attribution line your tooling requires.
- Before pushing:
  - check `git status` and the remote
  - scan for secrets
  - make sure no MP3s, user settings or temporary files are staged
  - run the full test suite and the release build
- `git push -u origin feature/v0.11-global-audio`. No force-push, no merge into `main`, no change to repository
  visibility.
- Open a **draft** PR stacked on `feature/adaptive-audio`, or base it on `main` with a note that it includes #1.
- Prepare a **draft** prerelease `v0.11.0-beta.1` with the zip and its SHA-256. Do not publish it publicly without the
  owner's confirmation.
- Report back to the owner:
  - branch, commits, URLs
  - tests passed
  - build output
  - known limitations: multi-monitor, mixed DPI, real device removal, game compatibility not verified
  - pending approvals: the MP3 identities, the listening review, `--release-check`, publishing the release

---

## 4. Design notes and pitfalls

- **Never** let a visual-profile operation (apply, reset, save, import a profile, startup profile) read or write
  `Settings.Audio`. `ImportSettings` and `ResetEverything` replace the whole settings object, and that is the only
  path that re-initialises the player (`SyncAudioObject`).
- Runtime automation must not mutate settings. Everything temporary goes through `VolumeLane`, the mixer modifiers or
  `MusicProcessor` envelopes.
- Keep the takeover non-destructive: never seek, restart or pause the song. The music bus keeps rendering even when
  its modifier is low.
- `AudioCoordinator.OnEffect` runs on the **render thread**. Keep it allocation-free apart from enqueuing commands.
- Keep the `Shape` table in sync with `DistortionKind` (indexed by kind). The same goes for `ProcessorRow` entries in
  `AudioStudioViewModels.BuildAdaptiveRows` and for `MappingRow` entries. The new core effects still need mapping rows
  in the Advanced UI.
- Audio stays off by default. Never touch Windows or device volume, never use exclusive mode, and the emergency stop
  must still call `Audio.EmergencyStop()`.
- Settings JSON is camelCase.
