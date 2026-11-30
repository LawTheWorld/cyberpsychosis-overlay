# Architecture

## Audio ownership

`AppSettings.Audio` owns mix, DSP, player preferences, output, automation and ambient track references. Visual profile application replaces only the experience. `AudioService` sends visual events to `AudioCoordinator`, which stages DSP commands and computes two runtime gain envelopes. Its 20 Hz control loop passes these gains to the mixer, where sample-level smoothing precedes the output limiter. Manual and timeline Sandevistan take precedence over a takeover. Automatic Sandevistan can resume when the takeover ends.


## Solution layout

```
Cyberpsychosis.slnx
src/
  Cyberpsychosis.Core              net10.0   settings model, JSON store, profiles, instability, safety, logging, render primitives
  Cyberpsychosis.Effects           net10.0   effect definitions, effect engine/scheduler, built-in presets (no Windows/GPU deps)
  Cyberpsychosis.Platform.Windows  win       Win32 interop: overlay window, monitors/DPI, hotkey thread, startup opt-in, frame timer
  Cyberpsychosis.Rendering         win       Direct3D 11 device, DirectComposition swap chains, HLSL compile + cache, offscreen target
  Cyberpsychosis.Overlay           win       OverlayManager (render thread, multi-monitor, device-loss recovery), PerformanceMonitor
  Cyberpsychosis.App               win/WPF   ApplicationHost, tray, MVVM view-models, themed views, QA tools
shaders/overlay.hlsl                         the single overlay shader (embedded into Rendering)
tests/Cyberpsychosis.Tests                   xUnit tests for Core + Effects (no GPU needed)
tools/Cyberpsychosis.OverlaySmoke            real-overlay smoke test
tools/make-icon.ps1                          regenerates assets/cyberpsychosis.ico (procedural, original)
```

Effects never touch Windows or the GPU: they emit `QuadInstance` records through an
`EffectRenderContext`. That keeps them unit-testable and lets the same code drive the screen overlay
and the in-app monitor.

## Mapping to the requested components

| Requested component | Implementation |
|---|---|
| ApplicationHost | `App/Services/ApplicationHost.cs` (+ `App.xaml.cs` for single instance, tray, startup flags) |
| OverlayManager | `Overlay/OverlayManager.cs` |
| GraphicsRenderer | `Rendering/GraphicsDevice.cs`, `CompositionSurface.cs`, `OffscreenTarget.cs`, `ShaderCompiler.cs` |
| EffectManager | `Effects/Engine/EffectEngine.cs` (registry, instances, weighted scheduler, pause, stage spawns) |
| AnomalyDirector | `Effects/Engine/AnomalyDirector.cs` (event templates, focus, stabilisation/recovery, breakdown pacing) |
| InstabilityController | `Core/Instability/InstabilityController.cs` |
| WindowTracker | `Platform.Windows/WindowTracker.cs` → `Core/Rendering/WindowSnapshot.cs`; targeting in `Effects/Drawing/RegionTarget.cs` |
| Live Screen | FrameSourceRuntime manages Windows Graphics Capture sessions and GPU history on the render thread. |
| ProfileManager | `Core/Profiles/ProfileManager.cs`, presets in `Effects/Presets/BuiltInPresets.cs` |
| AudioManager | not yet (Phase 8) |
| PerformanceMonitor | `Overlay/PerformanceMonitor.cs` |
| ControlPanel | `App/MainWindow.xaml`, `App/Views/Pages.xaml`, `App/ViewModels/*` |
| SafetyController | `ApplicationHost.EmergencyStop` + `GlobalHotkeyService` + `Core/Safety/FlashGuard.cs` + `EffectRenderContext.Add` caps |

## Threads

| Thread | Owns | Notes |
|---|---|---|
| UI (WPF dispatcher) | view-models, settings object, tray icon | Publishes immutable `EngineConfig` snapshots and enqueues `EngineCommand`s. |
| `Cyberpsychosis.Render` | overlay windows, D3D device, swap chains, `EffectEngine` updates | Exists only while effects or a preview run. Exits by itself after ~2.5 s idle. |
| `Cyberpsychosis.Hotkey.Emergency` | `RegisterHotKey` + its message loop | Independent, so the emergency stop works if UI or render thread stall. |
| `Cyberpsychosis.Hotkey.Pause` | pause/resume hotkey | Separate thread; marshals the toggle to the UI thread. Optional (no fallbacks). |
| `Cyberpsychosis.Monitor` | private engine + offscreen D3D target | Runs only while the Effects page is visible. |

Cross-thread communication is limited to: `EffectEngine.Publish` (volatile swap of an immutable config),
`EffectEngine.Enqueue` (concurrent queue), and read-only stats/performance snapshots (immutable records).

## Window tracking

`WindowTracker.Capture()` runs on the render thread about four times a second, only while a session is
running (not paused) or a preview is active. It uses `EnumWindows`, `IsWindowVisible`, `IsIconic`,
`GetWindowThreadProcessId` (to skip our own windows), window styles (skip tool/child/click-through
windows), `DwmGetWindowAttribute` (cloaked state and extended frame bounds), `GetClassName` (skip
shell/desktop windows) and `GetForegroundWindow`. It records bounds, z-order and foreground/maximised flags
for up to 24 windows — no titles, process names or contents — and publishes an immutable `WindowSnapshot`
via `EffectEngine.SetWindows`. A captionless, non-resizable foreground window covering its monitor marks
the context **BorderlessFullscreen** ("game mode"): region-targeting effects then cover that display.
Limitation: windows lower in the z-order can be partly hidden; targeting prefers front-most windows but
does not compute occlusion. Settings → Appearance can turn tracking off.

## Overlay technique

Each enabled monitor gets one popup window:

```
WS_POPUP
WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOREDIRECTIONBITMAP
SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA)
WM_NCHITTEST -> HTTRANSPARENT, WM_MOUSEACTIVATE -> MA_NOACTIVATE
```

- `WS_EX_LAYERED | WS_EX_TRANSPARENT` makes the system hit test skip the window, so all mouse input
  reaches the windows underneath. Verified at runtime with `WindowFromPoint` (logged) and by the smoke test.
- `WS_EX_NOREDIRECTIONBITMAP`: the window has no GDI surface; its content is a DirectComposition visual
  whose content is a `CreateSwapChainForComposition` swap chain (`B8G8R8A8`, flip-sequential,
  **premultiplied alpha**). DWM composes it with per-pixel transparency.
- `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`: never takes focus, never appears in Alt+Tab or the taskbar.
- The render thread is per-monitor-v2 DPI aware, so windows and swap chains are sized in physical pixels.
- Topmost order is re-asserted every 2 s without activation. Other topmost windows can still appear above.
- `WM_DISPLAYCHANGE` / `WM_DPICHANGED` trigger a rebuild of all windows and swap chains.

### Known Windows constraints

- The secure desktop (UAC, Ctrl+Alt+Del, lock screen) is a different desktop: the overlay cannot and
  does not attempt to appear there.
- Exclusive-fullscreen Direct3D apps bypass DWM composition. The overlay detects this
  (`SHQueryUserNotificationState`) and stops drawing until it ends. It never tries to inject into games.
  Borderless-windowed games are normal windows, so the overlay draws over them.
- Live Screen first sets and verifies `WDA_EXCLUDEFROMCAPTURE` on every overlay. In the opt-in
  sharing mode, automatic monitor sessions install and read back a WGC exclusion list before
  capture starts. Global affinity can be lifted only after every session confirms every overlay.
  Policy changes, display rebuilds and device recovery dispose the old sessions and surfaces.
  The optional Stream View (`StreamViewWindow` on its own message thread, `WindowSurface` flip swap chain) is always
  on that list; the render loop copies the filtered display frame into it (`ScreenCapture.CopyLatestTo`) and draws
  the same quad batch on top. `StreamingPlan`/`StreamingDiagnostics` (Core) hold the policy and the four
  verification levels. See [screen sharing and viewer verification](docs/SCREEN_SHARING.md).

## Rendering pipeline

One draw call per monitor per frame:

1. `EffectEngine.Render(surface, batch)` → each instance emits `QuadInstance`s (80 bytes: rect, two
   colours, 8 params incl. mode, seed, additive factor, animation time).
2. `GraphicsDevice.Draw` copies the batch into a dynamic structured buffer (`Map(WriteDiscard)`),
   binds it as an SRV and issues `DrawInstanced(4, n)` with a triangle strip generated from
   `SV_VertexID` — there is no vertex buffer or input layout.
3. `overlay.hlsl` picks a procedural pattern per instance: solid/feathered, noise blocks, scanlines,
   soft band, ring, grid, edge noise, dashed frame. Output is premultiplied; the additive factor lowers
   output alpha so colour adds light instead of covering.
4. `Present(0)` on the composition swap chain. Frame pacing uses a high-resolution waitable timer.

When no effect is active the thread renders one final transparent frame and then stops presenting.

Shaders are compiled at runtime with the system `d3dcompiler_47.dll` and cached by content hash in
`%APPDATA%\Cyberpsychosis\shadercache`.

Device loss (`DXGI_ERROR_DEVICE_REMOVED/RESET`) tears down and recreates the device and every swap chain.
More than three losses in a minute stops the overlay safely (state `Faulted`, user notified).

## Effect engine

- `EffectRegistry` lists definitions; the GUI and presets are generated from their `EffectMetadata`
  (parameters are data: slider/colour/choice descriptors with ranges and defaults).
- `EngineConfig.Build(settings)` resolves every effect into an immutable `ResolvedEffectConfig`
  (effective strength = configured × master, 0 when disabled). Instances read the *current* config
  each frame, so every GUI change is visible immediately, including on running instances.
- Scheduler per update: Poisson probability from `frequency/min × master frequency × density(instability) × adaptive density factor`,
  filtered by enable state, minimum instability, per-effect cooldown, global cooldown, simultaneous budget,
  one screen-wide instance per type, and a 0.4× penalty for the two most recent effects; one weighted pick per tick.
- Previews bypass scheduling, use the configured strength, and are queued (not dropped) when the
  photosensitivity guard defers a large-area onset.

## Settings

`AppSettings` = `ExperienceSettings` (what profiles store) + `GlobalSettings` (performance, safety,
hotkey, displays, general). JSON via System.Text.Json, written atomically (temp + rename), sanitised and
clamped on load; an unreadable file is backed up as `settings.json.corrupt-*` and replaced by defaults.

## Rendering fidelity and quality (expansion, 2026-11)

- `RenderQuality` (Core) resolves Visual Quality / Advanced Graphics / adaptive level into: render scale, AA taps,
  grain, dither, edge AA, render detail, temporal detail and a scheduling density factor (1 unless adaptive
  quality reached its last resort). `OverlayOptions.Quality` carries the request; the render loop applies the
  adaptive level each frame and rebuilds swap chains when the effective render scale changes.
- `FrameConstants` (48 bytes) passes PixelScale, AaSamples, Grain, Dither, EdgeAa and FrameIndex to the shader.
- Engine: `Quality` = scheduling density factor; `Detail` / `TemporalDetail` = render detail passed to effects as
  `ctx.Quality` / `ctx.Temporal` and `SpawnContext.Quality` / `TemporalDetail`. Effects must scale counts with
  these, never strength.
- Shader: quads are expanded by one device pixel with analytic edge coverage; hard-edged patterns
  (modes 1, 5, 7, 8, 9) are supersampled; smooth modes use quality-dependent grain; optional dithering.
  Pixelation is now explicit: block/codec/glyph modes keep their cells (deliberate), smooth modes never
  quantise to coarse cells above PERFORMANCE.
- `tools/Cyberpsychosis.RenderStill` renders effects off-screen (same pipeline, synthetic backdrop, fixed seed)
  to PNG plus a 4× nearest-neighbour crop — visual QA without drawing on or capturing the desktop.

## Sandevistan and episodes wiring

- `EffectEngine` owns the `EpisodeScheduler` and drives an attached `SandevistanController`
  (`AttachSandevistan`) through `SandevistanDriver` at the end of every `Update`.
- Episodes and director events never overlap (director runs only while episodes are idle; the episode sink is
  not ready during director events/recovery). Pause cancels a running episode; StopAll drops pending cues.
- Custom episodes (Episode Studio, docs/EPISODES.md): `AppSettings.CustomEpisodes` (Core) are compiled on the UI thread by
  `CustomEpisodeCompiler` into `EpisodeDefinition`s with `EpisodeExtras` (master keyframes, per-effect automation,
  Sandevistan/audio/recovery actions) and published in `EngineConfig.EpisodeLibrary`; the engine swaps the scheduler's
  library on the render thread when the reference changes. A running episode keeps its pre-built plan.
- Director stabilisation never cancels the manual Sandevistan visual.
- Host: Sandevistan hotkey (default Ctrl+Alt+Shift+F9, never equal to a safety hotkey), pause/resume/emergency
  forwarding, `TriggerEpisode`.

## Timeline (Milestone 4)

- Model: `Core/Timeline` (`IntensityTimeline`, tracks, keyframes, events, `IntensityMapping`, `TimelineMath`,
  `TimelineEditing`). Stored in `ExperienceSettings.Timeline`; published to the render thread as a sanitised clone
  inside `EngineConfig`, so UI edits never race the engine.
- Clock: `Effects/Timeline/TimelinePlayer`, owned by `EffectEngine`, advanced only while the session runs unpaused.
- Engine: `ResolveModulation()` each frame → effective master (manual override › timeline › profile), per-effect
  multipliers, frequency/coverage/max-simultaneous factors, modulated episode settings (scratch object, no
  allocation). `EffectiveStrengthOf(cfg)` replaces `cfg.EffectiveStrength` for scheduling, spawning, stage gating,
  the episode sink and rendering. Event actions run through an internal `ITimelineSink`; conflicts are skipped and
  reported in `EngineStats.LastTimelineEvent`. `AudioCue` event for the audio engine.
- UI: `Controls/TimelineCanvas` (custom `FrameworkElement`, `ITimelineEditorHost`) + `TimelineViewModel`
  (undo/redo snapshots, inspector, transport; 30 Hz playhead polling of `EffectEngine.LivePlayhead`).

## Audio (Milestone 5)

New project `Cyberpsychosis.Audio` (net10.0, no Windows deps: DSP, sound pack, mixer, front end, cue map) and
`App/Services/AudioService` + `AudioLibrary` (NAudio.Wasapi output, device notifications, imported clips). The
engine reports audio moments through `IAudioEventSink` on the render thread; the sink only enqueues mixer
commands. Details: docs/AUDIO.md.
