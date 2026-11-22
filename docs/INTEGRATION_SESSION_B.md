# Integrating Session B (advanced effects + Sandevistan)

Branch: `feature/advanced-effects-sandevistan`. This file lists every shared ("hot") file Session B
touched, every interface Session A has to wire up, and the merge conflicts to expect. It is updated with
every commit on the branch.

## 1. Hot-file touches

| File | Change | Expected conflict | Resolution |
|---|---|---|---|
| `src/Cyberpsychosis.Effects/Engine/EffectRegistry.cs` | one line at the end of `CreateDefault()`: `Advanced.AdvancedEffects.RegisterAll(r);` | none expected (A's additions are at the top of the method) | keep both A's registrations and this line |
| `src/Cyberpsychosis.Effects/Engine/EffectEngine.cs` (commit "Add engine TimeScale hook…", isolated) | (a) 3 lines after `Quality`: `TimeScale` property (0.1..1) + backing field; (b) the `inst.Advance(...)` line in `Update` multiplies by `(inst is ITimeScaleExempt ? 1 : _timeScale)` | likely a small conflict: A added `if (Paused && !inst.IsPreview) continue;` two lines above the `Advance` line | take A's version of the loop and re-apply only the `* (inst is ITimeScaleExempt ? 1 : _timeScale)` factor on the `Advance` line; keep the property. If A prefers, drop this commit: Sandevistan still works, other effects just don't slow down |

Apart from the two rows above no shared file is modified. No `ShaderMode` was added (A's `CodecBlocks = 8` / `Glyph = 9` are
untouched); every Session B effect uses the existing modes 0–7.

New files only:

```
src/Cyberpsychosis.Core/Sandevistan/SandevistanSettings.cs
src/Cyberpsychosis.Effects/Advanced/AdvancedEffects.cs        (registration list)
src/Cyberpsychosis.Effects/Advanced/AdvancedDraw.cs           (private helpers; may delegate to A's Shapes after merge)
src/Cyberpsychosis.Effects/Advanced/RealityDesyncEffect.cs    X1
src/Cyberpsychosis.Effects/Advanced/ChromaticShockwaveEffect.cs X2
src/Cyberpsychosis.Effects/Advanced/SignalDecayEffect.cs      X3
src/Cyberpsychosis.Effects/Advanced/FrameCollapseEffect.cs    X4
src/Cyberpsychosis.Effects/Advanced/PixelBleedingEffect.cs    X5
src/Cyberpsychosis.Effects/Advanced/TemporalEchoEffect.cs     X6
src/Cyberpsychosis.Effects/Advanced/DataRotEffect.cs          X7
src/Cyberpsychosis.Effects/Advanced/PhantomDiagnosticsEffect.cs X8
src/Cyberpsychosis.Effects/Advanced/MiniGlyphs.cs             (temporary 3x5 font for X8; replace with A's PixelFont/HudText)
tests/Cyberpsychosis.Tests/AdvancedEffectTests.cs
src/Cyberpsychosis.Core/Episodes/EpisodeSettings.cs
src/Cyberpsychosis.Effects/Episodes/{EpisodeDefinition,EpisodeLibrary,EpisodeScheduler,EngineEpisodeSink}.cs
src/Cyberpsychosis.Effects/Presets/AdvancedPresetValues.cs
src/Cyberpsychosis.Effects/Engine/TimeScaleExempt.cs           (marker interface for the TimeScale hook)
tests/Cyberpsychosis.Tests/{EpisodeTests,AdvancedPresetTests}.cs
src/Cyberpsychosis.Effects/Sandevistan/SandevistanController.cs
src/Cyberpsychosis.Effects/Sandevistan/SandevistanEffect.cs
src/Cyberpsychosis.Effects/Sandevistan/SandevistanDriver.cs
tests/Cyberpsychosis.Tests/SandevistanTests.cs
docs/SESSION_B_PLAN.md, docs/INTEGRATION_SESSION_B.md
```

Effect codes: `S1` (Sandevistan), `X1…X12` (advanced effects) — no overlap with A's A/B/C/D codes.

## 2. Sandevistan — what A wires up

### Pieces

| Type | Thread | Role |
|---|---|---|
| `SandevistanController` (`ISandevistanControl`) | any (locked) | State machine `Idle → Activating → Active ⇄ Paused → Deactivating → Cooldown → Idle`. Wall clock by default (`StopwatchClock`), so cooldown keeps counting while the render thread is idle. |
| `SandevistanDriver` | render thread | Feeds card timing to the controller, spawns one `S1` visual per display through `EffectEngine.Spawn` (flash guard + caps apply), retries deferred onsets, emergency-stops the controller if the engine removes the visual outright. |
| `SandevistanEffect` (`S1`) | render thread | The visual. Normal effect card: **Intensity** (= strength), **Engaged time** (= duration), **Cooldown**, Opacity, Speed, colours, Activation, Collapse, Effect slow-down, Afterimages, Trail spread. Frequency is fixed at 0 (never scheduled). Preview button works (plays a demo timeline). |
| `SandevistanSettings` (Core) | UI | Machine-level: `HotkeyEnabled`, `Hotkey` (default **Ctrl+Alt+Shift+F9**), `ToggleEndsEarly`. `Sanitize(emergency, pause)` guarantees it never equals a safety hotkey. |

Timing/intensity/colours live in the effect card, so profiles, presets, persistence and the GUI need no
new code for them.

### Steps for `ApplicationHost` (A's file — A edits it)

1. **Settings**: add to `GlobalSettings` (A's `AppSettings.cs`):
   `public SandevistanSettings Sandevistan { get; set; } = new();`
   In `SettingsStore` sanitising: `s.Global.Sandevistan = (s.Global.Sandevistan ?? new()).Sanitize(s.Global.EmergencyHotkey, s.Global.PauseHotkey);`
   Old JSON without the key loads defaults (tested: `SandevistanSettingsTests.Json_WithoutSandevistanKeys_LoadsDefaults`).
2. **Controller**: one per app, created next to the engine:
   `Sandevistan = new SandevistanController { ToggleEndsEarly = Settings.Global.Sandevistan.ToggleEndsEarly };`
   Expose it to view-models as `ISandevistanControl` (activate / pause / resume / snapshot for a status
   readout; poll `Snapshot` at ~10 Hz — it is a struct, allocation-free).
3. **Driver**: on the render thread, created with the overlay's engine and registry:
   `var sv = new SandevistanDriver(host.Sandevistan, engine, registry);` and in the render loop
   **right after** `engine.Update(dt, surfaces)`: `sv.Update(surfaces);`
   (`OverlayManager` is A's file. Only the overlay engine needs a driver; the in-app monitor engine does not.)
4. **Hotkey**: a third `GlobalHotkeyService("Sandevistan")` like the pause hotkey, registered with
   `allowFallbacks: false` and only when `HotkeyEnabled`:
   ```csharp
   _sandevistanHotkey.Pressed += () => _ui.BeginInvoke(ActivateSandevistan);
   void ActivateSandevistan()
   {
       var r = Sandevistan.RequestActivate();          // thread-safe
       if (r == SandevistanRequestResult.Activated) EnsureOverlayRunning(); // same path a preview uses
   }
   ```
   If registration fails, log a warning and keep activation available in the UI/tray (same policy as pause).
5. **Emergency stop**: in `EmergencyStop()` call `Sandevistan.EmergencyStop()` alongside
   `EngineCommandKind.StopAll`. (Even if this is forgotten, the driver sees the visual removed by
   `StopAll` and emergency-stops the controller; it never respawns.) Emergency stop is instant: no
   collapse animation, no cooldown.
6. **App pause**: in `PauseEffects()` call `Sandevistan.Pause()`; in `ResumeEffects()` call
   `Sandevistan.Resume()`. A pause longer than 300 s ends the engagement.
7. **Session stop / card disabled / screen-wide switch off**: nothing to do — the engine cancels the
   visual and the driver ends the engagement (with cooldown, without a second collapse).

### Interactions to keep in mind after merge

- **AnomalyDirector `Stabilize()`** cancels every non-preview instance. That would end Sandevistan early
  whenever an event stabilises. Suggested one-line fix in A's `EffectEngine.Stabilize`:
  `if (!i.IsPreview && i.Id != Sandevistan.SandevistanEffect.Id) i.Cancel();`
- `EffectEngine.Spawn` sets the global cooldown when the visual spawns, so random effects pause for
  `GlobalCooldown` seconds at activation. Harmless; noted for completeness.
- **Master intensity** multiplies the Sandevistan intensity like every effect; at master 0 nothing draws.
- **Effect slow-down** (`timeScale`): the driver sets `EffectEngine.TimeScale` from `Snapshot.TimeScale`;
  other effects animate slower while engaged (lifetimes unchanged); S1 is exempt (`ITimeScaleExempt`).
- Suggested future schema addition (A's `EffectSchema.cs`): `EffectMetadata.ManualOnly` so the GUI can
  hide the frequency slider for `S1` instead of showing a 0–0 slider.

## 3. Advanced effects — merge notes

- X1–X12 need nothing from A: they register through `AdvancedEffects`, get GUI cards from their
  `ParameterDescriptor`s and pass the generic `SafetyRenderTests`.
- **Presets**: per-tier values for S1 and X1–X12 live in `Effects/Presets/AdvancedPresetValues.cs`. In A's
  `BuiltInPresets.Make(...)`, right after `tweak(e);` (before A's clamp loop), add:
  ```csharp
  AdvancedPresetValues.Apply(name, e);                       // Session B effects for LOW/MEDIUM/HIGH/CYBERPSYCHO
  e.Episodes = AdvancedPresetValues.EpisodesFor(name);       // once ExperienceSettings.Episodes exists
  ```
  Without the hook the new effects appear in all four presets with their defaults (enabled; S1 never
  auto-spawns). `Apply` only touches Session B's effects, never user profiles. Tested: values already in
  range, tiers escalate, LOW has no shockwave and no episodes, safety caps hold at every tier, and old
  settings JSON without any Session B keys loads with defaults.
- **A's preset test** `SixPresets_…` in this branch still expects the old six names; it is A's test and
  will be replaced by A's four-preset version at merge (no conflict from this branch: tests untouched).
- **AnomalyDirector**: X-effects are not referenced by A's templates. Episodes (plan step 4) will compose
  with the director through an `IEpisodeSink` that maps onto A's `SpawnStage` after merge.
- **X8 text**: `MiniGlyphs` draws each glyph as solid runs (~6 quads/glyph, up to ~1000 quads for 3 panels). After merge, switch `PhantomDiagnosticsEffect` to A's glyph mode (`Quads.Glyph` + `PixelFont`, one quad per glyph) and delete `MiniGlyphs.cs`; the panel layout code stays.
- After merge, effects that pick a region could prefer `SpawnContext.Focus` (A's addition) when set.
  Not done here because `Focus` does not exist on this branch.

## 4. Cyberpsychosis episodes — what A wires up

Files: `Core/Episodes/EpisodeSettings.cs`, `Effects/Episodes/{EpisodeDefinition,EpisodeLibrary,EpisodeScheduler,EngineEpisodeSink}.cs`,
tests in `EpisodeTests.cs`.

- **Model**: `EpisodeDefinition` = timeline of `EpisodeCue`s (time, effect-id alternatives, duration,
  strength, count, chance, jitter, target) + a `StrengthCurve` sampled when each cue fires + length +
  recovery. Six built-ins in `EpisodeLibrary`: Total Desynchronization, Chrome Overload, Ghost Protocol,
  Neural Collapse, Terminal Psychosis, Sandevistan Overdrive. Cues list A's effects first where they fit
  (`rgb-desync`, `ghost-frames`, `block-corruption`, `warning-storm`); they resolve automatically after merge.
- **Scheduler**: `EpisodeScheduler(rng)`; per render tick while a session runs:
  `episodes.Update(engine.Now, dt, settings.Experience.Episodes, engine.InstabilityLevel, config.MasterFrequency, surfaces, sink)`.
  Seeded, allocation-free, minimum recovery between episodes, `Trigger(id, …)` for previews,
  `Cancel(...)`, and `EmergencyStop()` (drops pending cues instantly; call it next to `StopAll`).
- **Settings**: add to `ExperienceSettings` (A's file): `public EpisodeSettings Episodes { get; set; } = new();`
  (clone it in `Clone()`), sanitise with `.Sanitize()` in `SettingsStore.SanitizeExperience`. Old JSON without
  the key loads `Enabled = false` (tested). GUI: Enabled, Frequency 0–3/min, Intensity 20–150%,
  Max complexity 1–4, Min recovery 2–120 s — a small group next to A's event settings.
- **Sink / relationship to `AnomalyDirector`**: episodes and A's events must not overlap. After merge,
  replace `EngineEpisodeSink` with an adapter over A's engine:
  - `Ready` → `engine.SessionActive && !engine.Paused && engine.Director.ActiveEvent is null && !engine.Director.Recovering(engine.Now)`
  - `Spawn(id, surface, scale, duration)` → `engine.SpawnStage(id, surface, scale, duration, null, null) is not null`
    (this restores per-cue strength and duration, which this branch's engine cannot apply)
  - `Stabilize()` → cancel the instances returned by `SpawnStage` (or A's `Stabilize`, excluding Sandevistan).
  And in A's `Schedule` / director: also hold off while `episodes.Active is not null || episodes.PhaseAt(now) == Recovering`.
  Recommended: run either A's director events or episodes per profile, not both at high frequency; the
  presets (step 5) set episode values with that in mind.
- **Sandevistan Overdrive** spawns the `S1` visual as an ordinary (unattached) instance: it plays the
  demo timeline and does **not** engage the manual controller or its cooldown.

## 5. Capture

No capture of any kind is used. Afterimages/trails are past positions of geometry the effect itself
draws (computed analytically, no history buffers of other content).
