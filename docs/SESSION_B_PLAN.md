# Session B plan — advanced effects + Sandevistan

Branch `feature/advanced-effects-sandevistan` (cut from `4678433`). Brief: `ADVANCED_EFFECTS_HANDOFF.md`.
Integration notes for Session A: `docs/INTEGRATION_SESSION_B.md` (kept current with every commit).

## Ground rules I am following

- New files first. Hot-file edits (files Session A has modified) are one-liners or small, isolated commits.
- No new `ShaderMode`s for now: A is adding `CodecBlocks = 8` and `Glyph = 9`, so any mode I add would
  collide numerically. Every effect here is built from the existing 8 modes. If a new mode becomes
  necessary it will be proposed in the integration doc with the number reserved *after* A's.
- Effect codes use new prefixes so they cannot collide with A's (A uses A2–A4, B1–B8, C1–C3, D1–D2):
  `S1` for the Sandevistan visual, `X1…X12` for the advanced effects.
- Registration: one line in `EffectRegistry.CreateDefault()` → `AdvancedEffects.RegisterAll(r)`;
  the list itself lives in my own file.
- Nothing captures the screen or reads windows. Trails/afterimages are made from geometry we draw.
- Nothing slows Windows, games, timers or input. "Time dilation" is purely visual.

## Order of work (one feature per commit, build + tests green each time)

1. **Plan + handoff** (this commit).
2. **Sandevistan core** — `Core/Sandevistan/SandevistanSettings.cs` (hotkey descriptor, persisted by A),
   `Effects/Sandevistan/`:
   - `SandevistanController`: pure, thread-safe (lock) state machine
     `Idle → Activating → Active ⇄ Paused → Deactivating → Cooldown → Idle`, injected clock
     (`ISandevistanClock`), `RequestActivate / RequestDeactivate / Pause / Resume / EmergencyStop`,
     snapshot for UI polling, visual level and time-scale outputs.
   - `SandevistanTiming`: duration, cooldown, intensity, activation/release time, time scale — read from
     the Sandevistan effect card's parameters so the GUI, presets and profile persistence work for free.
   - `SandevistanEffect` (`S1`): the visual, a normal `EffectDefinition` (frequency fixed at 0, so the
     scheduler never auto-spawns it). Chromatic activation shockwave (large-area → FlashGuard token),
     red/cyan afterimage trails of its own speed-lines and phantom brackets, optical desync slices, edge
     chroma, fast collapse on release. Runs a self-contained demo timeline when unbound (GUI preview).
   - `SandevistanDriver`: render-thread glue — spawns one visual per display through the engine (so the
     flash guard, opacity caps and `StopAll` apply), retries deferred onsets, and treats an instance
     that vanished (engine `StopAll`) as an emergency stop so it never respawns after a stop.
   - `ISandevistanControl` + `SandevistanHotkey` helpers (validation against the emergency hotkey).
   - Tests: activation, duration, cooldown, pause/resume, emergency stop, toggle, clamping, driver spawn
     and no-respawn-after-stop, flash-guard deferral on multiple displays.
3. **Advanced effects, top priority first** (each its own commit, registered via `AdvancedEffects`):
   X1 Reality Desync, X2 Chromatic Shockwave, X3 Signal Decay, X4 Frame Collapse, then X5 Pixel Bleeding,
   X6 Temporal Echo. Quality over count.
4. **Episodes** — `EpisodeDefinition` (timeline of cues: effect id, offset, duration, strength curve),
   `EpisodeScheduler` (seeded, recovery period, instant cancel), an `IEpisodeSink` so cues go through
   the engine today and through A's `AnomalyDirector`/`SpawnStage` after merge. Six episodes.
   Tests: determinism, recovery, cancellation.
5. **Preset values** — `AdvancedPresetValues.cs` with LOW / MEDIUM / HIGH / CYBERPSYCHO values for every
   new effect; a one-line hook for A's `BuiltInPresets`. Tests: all four presets valid for new effects;
   old JSON without new keys still loads.
6. **Engine time-scale hook** (small isolated hot-file commit): `EffectEngine.TimeScale` so engaged
   Sandevistan slows other effects' animation; optional render-history hook for echoes of other effects.
7. Remaining effects (X7–X12) as time allows; then §A existing-effect improvements, one small commit per
   effect so the user can cherry-pick.

## Docs

`EFFECTS.md` / `ROADMAP.md` only for what lands. `docs/INTEGRATION_SESSION_B.md`: every hot-file touch,
every interface A must wire, expected conflicts and resolutions.
