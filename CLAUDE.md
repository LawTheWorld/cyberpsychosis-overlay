# CLAUDE.md — CYBERPSYCHOSIS

Windows-only, non-destructive cyberpunk visual overlay. C# / .NET 10, WPF control panel (MVVM),
Win32 click-through overlay windows, Direct3D 11 + DirectComposition via Vortice.Windows 3.8.3.

## Absolute rules

- **Never** touch other processes, windows, input, files, display/system settings, or the network.
  All "corruption" is drawn by us. See SAFETY.md. The only registry write is the opt-in HKCU Run value.
- Every quad goes through `EffectRenderContext.Add` — never bypass it (it enforces the photosensitivity caps).
- Large-area effects must override `IsLargeArea` so they take a `FlashGuard` token and get slow fades.
- Emergency stop must always work: keep `GlobalHotkeyService` on its own thread; keep `OverlayManager.Stop` bounded.
- Do not document unfinished features as done. Update ROADMAP.md / EFFECTS.md when something lands.
- No copyrighted game assets, names of real UI, or ripped audio.

## Commands

```powershell
dotnet build Cyberpsychosis.slnx
dotnet test tests/Cyberpsychosis.Tests
dotnet run --project src/Cyberpsychosis.App
dotnet run --project tools/Cyberpsychosis.OverlaySmoke -- --seconds 5 --shot overlay.png   # draws on screen
src/Cyberpsychosis.App/bin/Debug/net10.0-windows/Cyberpsychosis.exe --selftest out.txt     # GUI → engine checks
src/Cyberpsychosis.App/bin/Debug/net10.0-windows/Cyberpsychosis.exe --render-pages .\pages # off-screen UI PNGs
```

Use `$env:CYBERPSYCHOSIS_HOME` to isolate test data from the real `%APPDATA%\Cyberpsychosis`.

## Layout

- `Core` (no Windows deps): settings model + store, profiles, instability, FlashGuard, Log, `QuadInstance`.
- `Effects` (no Windows deps): `EffectDefinition`/`EffectInstance`, `EffectEngine` (scheduler), library, presets.
- `Platform.Windows`: overlay window, monitors, hotkey thread, startup registration, frame timer.
- `Rendering`: `GraphicsDevice`, `CompositionSurface`, `OffscreenTarget`, shader compile/cache. Shader lives in `/shaders/overlay.hlsl` (embedded).
- `Overlay`: `OverlayManager` render thread, `PerformanceMonitor`.
- `App`: `ApplicationHost`, tray, view-models (`ViewModels/`), views (`MainWindow.xaml`, `Views/Pages.xaml` DataTemplates), theme (`Themes/Theme.xaml`), QA tools.

## Conventions

- Effects: see EFFECTS.md "Adding an effect". GUI controls are generated from `ParameterDescriptor`s —
  adding an effect needs no GUI code. Register in `EffectRegistry.CreateDefault()`.
- Keep `ShaderMode` (C#) and the HLSL `switch` in sync. Avoid HLSL reserved words (`line`, `point`, …).
- Settings changes from the UI: mutate `host.Settings`, then `host.OnExperienceChanged()` (profile data)
  or `host.OnGlobalChanged()` (machine settings). Both publish a new `EngineConfig` immediately and debounce-save.
- No per-frame allocations in effects or the render loop.
- File editing on this machine: use the Edit/Write tools. Windows PowerShell 5.1 `Get-Content`/`Set-Content`
  reads BOM-less UTF-8 as ANSI and corrupts non-ASCII glyphs (■ · — →) used in the XAML.

## Testing notes

- Unit tests cover Core + Effects; the generic `SafetyRenderTests` run every registered effect.
- Visual checks: `--render-pages` (UI) and the OverlaySmoke screenshot (overlay). On-screen tests draw over
  whatever the user is doing — keep them short.
- Not yet verified: multi-monitor, mixed DPI, real device removal, WARP, long sessions.

## Status

Phases 1–2 done, 3/5/6 partial. Next: window tracker (Phase 4), HUD text renderer, event orchestration. See ROADMAP.md.
