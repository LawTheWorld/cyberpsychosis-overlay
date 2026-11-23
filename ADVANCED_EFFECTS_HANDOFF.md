# ADVANCED EFFECTS + SANDEVISTAN — Session B Handoff

You are **Session B**. You work **only** in this worktree:

- Worktree: a separate `cyberpsychosis-effects` worktree
- Branch: `feature/advanced-effects-sandevistan` (cut from `master` @ `4678433`, the initial baseline)

**Session A** (main app) works in the main checkout on `master`.
You may **read** files there for reference. You must **never write, build into, run git commands that
change state in, or delete anything in** Session A's folder. Never merge, rebase onto, or push to `master`
or `main`. The user approves all merges.

Read `CLAUDE.md`, `SAFETY.md`, `EFFECTS.md`, `ARCHITECTURE.md` and `ROADMAP.md` in this worktree first.
Every absolute rule in `CLAUDE.md` applies to you (non-destructive, all quads through
`EffectRenderContext.Add`, `IsLargeArea` + `FlashGuard` for large effects, emergency stop always works,
no per-frame allocations, no copyrighted assets/names, use Edit/Write tools rather than PowerShell
`Set-Content` for files with non-ASCII glyphs).

---

## 0. Critical context: Session A has uncommitted work you cannot see

This branch starts from the committed baseline. At hand-off time Session A had **uncommitted,
in-progress changes** to these files (they are NOT in your branch):

Modified in A:
```
shaders/overlay.hlsl
src/Cyberpsychosis.App/Services/ApplicationHost.cs
src/Cyberpsychosis.App/Services/QaTools.cs
src/Cyberpsychosis.Core/Effects/EffectSchema.cs
src/Cyberpsychosis.Core/Model/AppSettings.cs
src/Cyberpsychosis.Core/Rendering/Primitives.cs
src/Cyberpsychosis.Core/Settings/SettingsStore.cs
src/Cyberpsychosis.Effects/Drawing/Quads.cs
src/Cyberpsychosis.Effects/Engine/EffectBase.cs
src/Cyberpsychosis.Effects/Engine/EffectEngine.cs
src/Cyberpsychosis.Effects/Engine/EffectRegistry.cs
src/Cyberpsychosis.Effects/Engine/EngineConfig.cs
src/Cyberpsychosis.Effects/Library/CorruptedGridEffect.cs
src/Cyberpsychosis.Effects/Library/DigitalNoiseEffect.cs
src/Cyberpsychosis.Effects/Library/NeuralPulseEffect.cs
src/Cyberpsychosis.Effects/Library/PeripheralInterferenceEffect.cs
src/Cyberpsychosis.Effects/Library/ScanlineDisruptionEffect.cs
src/Cyberpsychosis.Effects/Presets/BuiltInPresets.cs
```
New (untracked) in A:
```
src/Cyberpsychosis.Core/Rendering/WindowSnapshot.cs
src/Cyberpsychosis.Effects/Drawing/{HudText,PixelFont,RegionTarget,Shapes}.cs
src/Cyberpsychosis.Effects/Engine/AnomalyDirector.cs
src/Cyberpsychosis.Effects/Library/{BlockCorruption,BorderInstability,GhostFrames,HudCorruption,
  RgbDesync,WarningStorm,WindowFragmentation}Effect.cs
```

Consequences — follow these:

1. **Do not re-implement what A is building.** A already has RGB desync, ghost frames, block corruption,
   HUD text / pixel font, window fragmentation, warning storm, border instability and an
   `AnomalyDirector`. Read them in A's folder (read-only) before designing anything overlapping.
   Your Reality Desync / Temporal Echo / Phantom Diagnostics etc. must be clearly *different* effects,
   or extensions designed to sit on top of A's versions after merge.
2. **Keep your diff in A's hot files minimal.** Prefer *new files*. For the files listed above, make only
   small, additive, well-isolated edits (e.g. one line in `EffectRegistry.CreateDefault()`, a new
   `ShaderMode` case appended at the end of the enum and HLSL `switch`). Never reformat or reorder them.
3. **"Improve existing effects" (§A) touches A's hot files.** Do it as late as possible, as separate,
   small commits per effect, so the user can cherry-pick or drop them. If an improvement needs heavy
   rewrites, implement it as a new variant/parameter in a new file instead and document it.
4. If at any point you need A's uncommitted primitives (e.g. `HudText`, `Shapes`), **stop and write the
   need into `docs/INTEGRATION_SESSION_B.md`** rather than copying A's files into this branch. Copying
   creates guaranteed merge conflicts. You may temporarily write a small private helper in your own new
   file and note that it should be replaced by A's version at merge time.

---

## 1. Scope (Session B owns)

Shader improvements, advanced visual effects, the Sandevistan system, Cyberpsychosis episode sequences,
effect-specific tests, and integration documentation.

**Not yours** (Session A): GUI layout/theme, settings persistence, profiles, gaming mode, overlay stability,
core architecture. Avoid editing `MainWindow.xaml`, `Views/Pages.xaml`, `Themes/Theme.xaml`,
`ViewModels/*`, `ApplicationHost.cs`, `SettingsStore.cs`, `AppSettings.cs`, `OverlayManager.cs`,
`GlobalHotkeyService.cs`. Where you need something from them, design an interface/adapter in your own
files and document how A should wire it up.

Prioritise **quality over quantity**. Five excellent effects beat twelve weak ones.

---

## 2. Requirements

### A. Improve existing effects
Make glitches faster, more aggressive, more fragmented, less predictable, more cinematic and convincing:
RGB separation, screen tearing, corrupted scanlines, pixel fragmentation, temporal ghosting, distortion
animation. Constraints: photosensitivity caps in `EffectRenderContext`/`FlashGuard` are non-negotiable —
"more aggressive" means sharper shapes, better timing, more fragmentation and variety, **not** brighter
full-screen flashes or higher flash rates. Respect `ReducedMotion`. See §0.3 for how to land these.

### B. Advanced effects (in priority order — do the top ones well first)
1. Reality Desync — offset duplicated geometry bands that drift out of register, then snap back.
2. Chromatic Shockwave — expanding red/cyan ring with aberration fringe (large-area: FlashGuard).
3. Signal Decay — region that progressively loses "signal": dropout blocks, desaturation tint, noise.
4. Frame Collapse — tiles that fold/shrink toward a point, then restore.
5. Pixel Bleeding — vertical/horizontal colour smears dripping from edges of drawn blocks.
6. Temporal Echo — trailing, fading copies of our own drawn elements (not of other apps' pixels).
7. Data Rot — slowly spreading corrupted-cell patches with hex-like texture.
8. Phantom Diagnostics — fake diagnostic panels (original wording, no real-UI names).
9. Ghost Signals — faint interfering waveforms/bands.
10. Optical Recalibration — focus/alignment brackets and calibration sweep.
11. False Window Echo — outline "ghost" frames offset from fake window rects (we draw them; never read or
    move real windows unless A's window tracker exposes rects through a documented, read-only interface).
12. Neural Intrusion — creeping vein/circuit pattern from the screen edges.

All effects: `EffectDefinition` + nested `EffectInstance`, registered in `EffectRegistry.CreateDefault()`,
parameters via `ParameterDescriptor` (so the GUI picks them up with no GUI code), quads via `ctx.Add`,
no per-frame allocations, deterministic per-instance `Random`, `Hash.F/S` for per-step randomness.
Update `EFFECTS.md` for every effect that actually lands; never document unfinished effects as done.

### C. Sandevistan system
A dedicated, manually-triggered "time-dilation" visual mode. Features:
- Manual activation; **configurable activation hotkey** (see integration note below).
- Activation duration; cooldown; configurable intensity; pause/resume.
- Rapid chromatic activation pulse (FlashGuard-gated, capped).
- Temporal afterimages and red/cyan motion trails — of **our own** overlay elements.
- Optical desynchronisation and temporal distortion visuals.
- Fast deactivation animation.
- Integration with existing effects (e.g. modulating strength/speed of active effects while engaged).

Hard rules:
- **Never** actually slow down Windows, games, timers or input. It is purely a visual overlay.
- **No screen/window capture** unless the user explicitly authorizes a capture mechanism. Until then,
  afterimages/trails are built only from geometry we draw. If you think capture is needed, write a
  proposal in `docs/INTEGRATION_SESSION_B.md` and stop on that item.
- Emergency stop must immediately end Sandevistan (no lingering deactivation animation on emergency stop).

Suggested shape (adapt as needed): a `SandevistanController` in `Cyberpsychosis.Effects` (no Windows deps)
with a pure state machine `Idle → Activating → Active → (Paused) → Deactivating → Cooldown → Idle`, driven
by an injected clock, exposing `RequestActivate()`, `Pause()`, `Resume()`, `EmergencyStop()`, and current
phase/progress. A `SandevistanSettings` record (hotkey descriptor, duration, cooldown, intensity, enabled).
Hotkey registration lives in A's `GlobalHotkeyService` — **do not edit it**; instead define an
`ISandevistanTrigger` / hotkey descriptor and document exactly how A should register and forward it.

### D. Cyberpsychosis episodes
Coordinated multi-effect sequences with randomized variation and recovery periods:
Total Desynchronization, Chrome Overload, Ghost Protocol, Neural Collapse, Terminal Psychosis,
Sandevistan Overdrive. Build a data-driven `EpisodeDefinition` (timeline of effect cues: effect id, start
offset, duration, strength curve) plus an `EpisodeScheduler` with seeded randomness, minimum recovery
time between episodes, and instant cancellation on emergency stop. Check A's `AnomalyDirector`
(read-only) first — episodes should compose with it, not compete; document the intended relationship.

### E. Presets
Keep exactly the four official presets: LOW, MEDIUM, HIGH, CYBERPSYCHO. Every new effect gets sensible
values for each. `BuiltInPresets.cs` is a hot file in A (§0.2): prefer a separate
`AdvancedPresetValues.cs` that A merges into the presets, or a minimal additive edit. Never overwrite or
migrate user profiles destructively; new settings must default safely when absent from saved JSON.

### F. GUI integration
New effects appear automatically via `ParameterDescriptor`s. For Sandevistan and episodes, **do not edit
shared GUI files**. Provide view-model-agnostic interfaces/adapters plus a precise wiring guide in
`docs/INTEGRATION_SESSION_B.md` (what A adds, where, and which settings keys).

### G. Tests (`tests/Cyberpsychosis.Tests`)
Add tests for: effect lifecycle, effect configuration, Sandevistan activation, duration and cooldown,
pause/resume, emergency stop (Sandevistan + episodes), preset integration (all four presets valid for new
effects), resource cleanup, episode scheduling (determinism with a seed, recovery periods), settings
compatibility (old JSON without new keys still loads). The generic `SafetyRenderTests` must keep passing
for every new effect. Run:

```powershell
dotnet build Cyberpsychosis.slnx
dotnet test tests/Cyberpsychosis.Tests
```

Report results exactly as they come out. On-screen checks (`OverlaySmoke`) draw over the user's desktop:
keep them short and only when useful. Use `$env:CYBERPSYCHOSIS_HOME` pointing at a scratch folder so you
never touch the real `%APPDATA%\Cyberpsychosis`.

---

## 3. Working method

1. Start by reading the docs and the current engine (`EffectEngine`, `EffectBase`, `EffectRenderContext`,
   `Quads`, `overlay.hlsl`, `SafetyRenderTests`) here, then A's new files read-only.
2. Write a short plan to `docs/SESSION_B_PLAN.md` and commit it.
3. Work incrementally: one feature per commit on `feature/advanced-effects-sandevistan`, build + tests
   green before each commit. Suggested order: Sandevistan state machine + tests → 3–4 top advanced effects
   → episode scheduler + tests → presets values → remaining effects → existing-effect improvements (§0.3).
4. Keep `docs/INTEGRATION_SESSION_B.md` current: every hot-file touch, every interface A must wire up,
   expected merge conflicts and how to resolve them.
5. Update `EFFECTS.md` / `ROADMAP.md` only for things that actually landed.
6. Never merge, never push to `main`/`master`, never touch Session A's folder. Commit on your branch only.
