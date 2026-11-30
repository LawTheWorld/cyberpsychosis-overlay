# CLAUDE.md — CYBERPSYCHOSIS

Windows-only, non-destructive cyberpunk visual overlay. C# / .NET 10, WPF control panel (MVVM),
Win32 click-through overlay windows, Direct3D 11 + DirectComposition via Vortice.Windows 3.8.3.

## Absolute rules

- **Never** touch other processes, windows, input, files, display/system settings, or the network.
  All "corruption" is drawn by us. See SAFETY.md. The only registry write is the opt-in HKCU Run value.
- Every quad goes through `EffectRenderContext.Add` — never bypass it (it enforces the photosensitivity caps).
- Large-area effects must override `IsLargeArea` so they take a `FlashGuard` token and get slow fades.
- Emergency stop must always work: keep `GlobalHotkeyService` on its own thread; keep `OverlayManager.Stop` bounded.
- Do not document unfinished features as done. Update ROADMAP.md / EFFECTS.md / PRESETS.md when something lands.
- Exactly four official presets (LOW, MEDIUM, HIGH, CYBERPSYCHO). Event stages must go through
  `EffectEngine.SpawnStage` (flash guard + hard cap). Window tracking reads bounds only.
- No copyrighted game assets, names of real UI, or ripped audio.

## Commands

```powershell
dotnet build Cyberpsychosis.slnx
dotnet test tests/Cyberpsychosis.Tests
dotnet run --project src/Cyberpsychosis.App
dotnet run --project tools/Cyberpsychosis.OverlaySmoke -- --seconds 5 --shot overlay.png   # draws on screen; --effects id1,id2, --quality N, --timeline
dotnet run --project tools/Cyberpsychosis.RenderStill -- --out stills --quality 100 --effects id1  # off-screen PNGs, no desktop capture
dotnet run --project tools/Cyberpsychosis.CaptureProbe -- --out probe.txt   # ON SCREEN ~40 s, captures small regions; approval only
src/Cyberpsychosis.App/bin/Debug/net10.0-windows10.0.22621.0/Cyberpsychosis.exe --audio-check a.txt    # silent device check
src/Cyberpsychosis.App/bin/Debug/net10.0-windows10.0.22621.0/Cyberpsychosis.exe --export-sounds .\snd   # sound pack as WAV
src/Cyberpsychosis.App/bin/Debug/net10.0-windows10.0.22621.0/Cyberpsychosis.exe --selftest out.txt     # GUI → engine checks
src/Cyberpsychosis.App/bin/Debug/net10.0-windows10.0.22621.0/Cyberpsychosis.exe --render-pages .\pages # off-screen UI PNGs
src/Cyberpsychosis.App/bin/Debug/net10.0-windows10.0.22621.0/Cyberpsychosis.exe --live-check live.txt # ON SCREEN ~20 s, live capture; approval only
```

If the user's copy of the app is running from `bin\Debug`, the App build cannot overwrite the exe: build QA copies
with `dotnet build src/Cyberpsychosis.App -o <scratch dir>` instead of stopping their process.

Use `$env:CYBERPSYCHOSIS_HOME` to isolate test data from the real `%APPDATA%\Cyberpsychosis`; it also gets its
own single-instance lock, so QA runs work while the user's copy is open.

## Layout

- `Core` (no Windows deps): settings model + store, profiles, instability, FlashGuard, Log, `QuadInstance`.
- `Effects` (no Windows deps): `EffectDefinition`/`EffectInstance`, `EffectEngine` (scheduler, pause), `AnomalyDirector`
  (staged events, pacing), library, presets, drawing helpers (`Quads`, `Shapes`, `HudText`/`PixelFont`, `RegionTarget`).
- `Platform.Windows`: overlay window, monitors, hotkey threads (emergency + pause), `WindowTracker`, startup registration, frame timer.
- `Rendering`: `GraphicsDevice`, `CompositionSurface`, `OffscreenTarget`, shader compile/cache. Shader lives in `/shaders/overlay.hlsl` (embedded).
- `Overlay`: `OverlayManager` render thread, `PerformanceMonitor`.
- `App`: `ApplicationHost`, tray, view-models (`ViewModels/`), views (`MainWindow.xaml`, `Views/Pages.xaml` DataTemplates), theme (`Themes/Theme.xaml`), QA tools.

## Conventions

- Effects: see EFFECTS.md "Adding an effect". GUI controls are generated from `ParameterDescriptor`s —
  adding an effect needs no GUI code. Register in `EffectRegistry.CreateDefault()`.
- Keep `ShaderMode` (C#) and the HLSL `switch` in sync. Avoid HLSL reserved words (`line`, `point`, …).
- Settings changes from the UI: mutate `host.Settings`, then `host.OnExperienceChanged()` (profile data)
  or `host.OnAudioChanged()` for `Settings.Audio`. Use `host.OnGlobalChanged()` (machine settings). Visual and machine changes publish a new `EngineConfig`. Audio changes update the audio service and debounce-save without reinitialising the player.
- No per-frame allocations in effects or the render loop.
- Use `engine.EffectiveStrengthOf(cfg)` (timeline/per-effect aware), not `cfg.EffectiveStrength`, in engine code.
  Timeline edits go through `Settings.Experience.Timeline` + `OnExperienceChanged()`; the engine gets a clone.
- Audio: off by default; never change Windows/device volume; never exclusive mode. Two packs: ORIGINAL (synthesised in
  `Cyberpsychosis.Audio`) and LIBRARY (`audio/library/*.wav` + `pack.json`, ElevenLabs-generated from text, copied
  next to the exe). Cue ids per pack live in `AudioCueMap` (`CueSet`); library processing/provenance: `audio/library/README.md`.
  Never add ripped or third-party audio. Emergency stop must call `Audio.EmergencyStop()`.
- Adaptive audio: `AudioService` owns three mixer buses (effects voices, ambience, user music). Visual moments reach the
  music/ambience DSP only through `AudioCoordinator` (priorities, mappings, recovery). The ambience band comes from
  `EffectEngine.LiveIntensity` (single authoritative intensity) via `AmbientBandSelector`. Ambient tracks play only if
  `audio/ambient/ambient.json` marks them APPROVED — never change a status without the owner's explicit approval
  (docs/AMBIENT_AUDIO_APPROVAL.md). User music = file references only (`MusicPlayer`, `PlaylistStore`).
- Sandevistan activations from the engine (auto/timeline/episode) use `RequestActivate(allowToggle: false)`; the
  scheduler is `AutoSandevistanScheduler` (session running and unpaused only).
- Effect defaults: every effect is eligible (`DefaultEnabled` true). Fresh installs/Reset everything use the Full
  Spectrum creative profile (`CreativeProfiles.FreshInstall`); never change the official presets' selections for it.
- Frame source (`Global.FrameSource`, global, never profile/audio): LiveScreen (default preference) / CustomImage /
  Procedural, plus per-effect `Overrides` (no entry = inherit). Effects opt in with `EffectMetadata.UsesFrameSource`;
  the engine resolves `ResolvedEffectConfig.FrameSource`; quads carry `FrameSourceParameter.ShaderFlag` in Params.W
  (2/3/4), put their source rectangle in `Color2` (see `FrameSourceMath.Color2IsSourceRect`) and sample `FrameSource()`
  in the shader (live at t1, image at t2, both may be bound). The consent dialog appears only in interactive runs
  (`FrameSourceService.PromptForConsent`; never in QA modes, over games or from hotkeys). Live capture needs `LiveConsent`,
  runs only in `FrameSourceRuntime` on the render thread (GPU-only history), and is refused unless every overlay
  window is excluded from internal capture. Sharing may lift window-wide affinity only after every
  automatic display session verifies its exclusion list. Never read capture frames back to the CPU or save them.
- Screen sharing (docs/SCREEN_SHARING.md): `StreamingPlan`/`StreamingDiagnostics` in Core. The Stream View window is
  always on every display session's exclusion list and shows the desktop only when `StreamViewFiltered`; it lives on
  its own message thread (never the render thread) and survives overlay rebuilds. Never report the remote-viewer
  level as passed. Only the QA capture probe reads back small regions, in a separate process, with approval.
- Graphics quality is not intensity: effects scale element counts with `ctx.Quality` (render detail) and
  afterimage/echo samples with `ctx.Temporal`, never strength/frequency. Engine `Quality` is only the adaptive
  scheduling-density factor. Settings JSON is camelCase (write test JSON that way).
- File editing on this machine: use the Edit/Write tools. Windows PowerShell 5.1 `Get-Content`/`Set-Content`
  reads BOM-less UTF-8 as ANSI and corrupts non-ASCII glyphs (■ · — →) used in the XAML.

## Testing notes

- Unit tests cover Core + Effects; the generic `SafetyRenderTests` run every registered effect.
- Visual checks: `--render-pages` (UI) and the OverlaySmoke screenshot (overlay). On-screen tests draw over
  whatever the user is doing — keep them short.
- Live capture verified once on a single 1920×1080 display (`--live-check`). Not yet verified: multi-monitor capture,
  the window picker, mixed DPI, real device removal, WARP, long sessions, game compatibility and borderless-fullscreen
  detection against real games, window tracking edge cases (UWP, elevated windows).

## Release

- Version lives in `Directory.Build.props` (`0.13.0-beta.2`). Package: `./scripts/publish.ps1` → `artifacts/release`
  (single-file exe + `audio/` folder, zipped, SHA-256). Verify a package with `--selftest` and, with approval
  (draws on screen ~1.5 min), `--release-check` — both need `CYBERPSYCHOSIS_HOME` set.
- UI modes: `GlobalSettings.General.AdvancedMode` only changes visibility (`PageViewModel.IsAdvanced`,
  `MainViewModel.SimpleKeys`). Never reset or ignore hidden settings. Navigation never flips the mode: Advanced-only
  tabs show `AdvancedPlaceholderViewModel` in Simple Mode. Six sections + tabs; design tokens and components:
  docs/UI_2_DESIGN_SYSTEM.md.
- Session duration = `Safety.SessionLimitMinutes` (0 = unlimited) via `ApplicationHost.SessionDurationMinutes`;
  the engine counts `SessionTimerSeconds` (restartable), separate from `SessionSeconds` (instability).

## Status

Phases 1–3 done; 4 (window tracker done, rest of library pending), 5 (director done), 6, 9 partial. Next: remaining
effects (pixel dissolve, smearing, signal loss, …), desktop/game auto-switch rules, audio. See ROADMAP.md.
