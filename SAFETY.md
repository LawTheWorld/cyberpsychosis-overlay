# Safety

## Non-destructive guarantees

CYBERPSYCHOSIS only ever draws into its own windows. By design and by implementation it does **not**:

- read, edit or delete files other than its own settings, profiles, logs and shader cache;
- move, resize, focus, minimise, close, hide or otherwise change other applications' windows;
- read other applications' contents — with one opt-in exception: **Live screen** frame source (below), which uses
  Windows Graphics Capture only after you allow it;
- inject code, hook input, install drivers/services/scheduled tasks, or change display, wallpaper,
  audio-device, registry-policy or security settings;
- imitate real Windows dialogs (all diagnostics text is fictional and stylised);
- send any data over the network (there is no networking code).

The only registry write is the **opt-in** "Launch at Windows sign-in" value under
`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, written when you enable it and removed when you
disable it. Imports and resets never enable it.

Overlay windows are click-through (`WS_EX_LAYERED | WS_EX_TRANSPARENT`, `HTTRANSPARENT`), never
activate (`WS_EX_NOACTIVATE`), and exist only while effects or a preview run. If the process exits,
crashes or is killed, Windows destroys the windows immediately; nothing persists.

The overlay cannot appear on the secure desktop (UAC, lock screen) and steps aside for exclusive
fullscreen Direct3D apps and presentation mode.

## Stopping

| Mechanism | Where | Notes |
|---|---|---|
| Emergency hotkey | anywhere | Default Ctrl+Alt+Shift+F12. Fallbacks if taken: …+F11, …+End, …+Pause. Configurable in Settings. Runs on its own thread. |
| Tray → EMERGENCY STOP | tray icon | Same path as the hotkey. |
| Emergency stop button | status bar (every page) and Dashboard | Same path as the hotkey; always visible. |
| Stop | status bar (visible on every page while active) | |
| STOP EFFECTS | Dashboard and sidebar | |
| Session duration (auto-stop) | Dashboard / Settings › Session | Default 2 h; 15 min–4 h presets, custom 1 min–24 h, or unlimited. Counts running time only (pauses excluded). Unlimited disables only the auto-stop: emergency stop, pause, flash/opacity caps and resource limits stay active. |
| Exit | tray menu, or closing the window with "close to tray" off | Stops and saves first. |

Emergency stop removes all instances and destroys every overlay window. If the render thread does not
exit within 1.5 s, the process terminates itself so the OS removes the windows.

A UI exception triggers the same stop as a precaution. Render errors are retried; repeated device loss or
repeated frame failures stop the overlay and notify you.

## Photosensitivity policy

This app intentionally simulates visual instability, so limits are enforced centrally in
`EffectRenderContext.Add` (effects cannot bypass them) and in the engine:

- **No full-screen flashes.** Any element covering more than 10% of a display is a *large-area element*.
- **Opacity cap for large-area elements**, default 30% (adjustable 5–50%).
- **Hard per-element ceiling** of 95% opacity.
- **Onset limiter** (`FlashGuard`): at most N large-area effects may *begin* within any sliding second;
  default 2, user range 0–3, hard-capped at 3 (WCAG 2.3.1 general flash threshold).
- **Minimum fades**: large-area instances fade in and out over at least 0.25 s (most use 0.6–1.2 s).
- **Flicker only at small scale**: fast flicker is limited to small noise cells, thin bars and strips;
  large patterns scroll or drift instead of blinking.
- **Strength gate**: an effect at 0% effective strength renders nothing.
- **Reduced motion**: removes jitter, hopping and scrolling, halves animation speed, lowers opacity by 30%
  and slows flicker. Defaults to on when Windows "Animation effects" is off.
- **Screen-wide switch**: one toggle disables all display-covering effects.
- High-intensity presets require confirmation before they are applied.

These limits are tested automatically for every registered effect at maximum settings
(`SafetyRenderTests`).

## Privacy

No telemetry, no analytics, no network. Logs contain app events only (no window titles, no screen content).

## Frame source (Live screen and Custom image)

Frame-based effects (Frame Multiplication, Recursive Window Echo, Time Skip, …) show one global **frame source**
(Effects › Global frame source): the **Live screen** (the preferred default), a **Custom image** you choose, or
**Procedural** imagery. In Advanced Mode an effect can override it.

- **Live screen is opt-in even though it is the default preference.** A preference captures nothing: capture starts
  only after you allow it in the permission dialog (shown when you select Live screen, press Allow, or first start
  effects from the app window). Nothing is captured at launch, and the dialog never appears over a game or after a
  hotkey start. If you decline, frame effects show procedural imagery and the panel says why.
  "Turn off live capture permission" revokes it. Capture uses the supported Windows Graphics
  Capture API (per display, or a window/display you pick in the Windows picker). Protected content stays protected;
  Windows may draw a border around captured content.
- **Capture runs only while effects or a preview are drawn**, at a capped rate (5–60 fps), into a small ring of
  GPU textures (1–4 frames per source). Frames are copied GPU-to-GPU: there is no CPU readback, and nothing is
  saved, recorded or uploaded. After an idle stretch the history is discarded so stale pixels never appear.
- **No self-capture.** Every overlay window is excluded from capture (`WDA_EXCLUDEFROMCAPTURE`, Windows 10 2004+)
  before capture starts; if any window cannot be excluded, Live screen is refused and effects use procedural
  imagery. With **Show Effects in Screen Shares** enabled, automatic display capture can switch to
  per-session exclusion once every session confirms its full list. Compatible display shares and
  recordings can then include the overlay. A picked source keeps global exclusion.
- **Stream View** (opt-in, Advanced) is an ordinary window that mirrors one display plus the effects for
  application-window shares. It uses the same consent and GPU-only capture as Live Screen, runs while effects run,
  is always on its own sessions' exclusion list (no feedback loop; without a verified list it shows effects on black),
  never becomes topmost or click-through, and closes with Stop, Emergency Stop and exit. It never starts a share.
- **Custom image**: only the file's location is saved. The file is read, never modified, copied or uploaded; a moved,
  renamed, damaged or deleted file is reported and effects fall back to procedural imagery until you choose again.
  Images are limited to 4096 px per side in GPU memory.
- The frame source and per-effect overrides are global settings: profile switches and audio changes never alter them. All photosensitivity
  limits apply to frame copies exactly as to every other quad.
"Copy diagnostics" copies version, OS, GPU name, display layout and recent log lines to the clipboard
only when you press it.

## Window awareness and pause

- Window tracking is read-only: positions/sizes of visible top-level windows via documented APIs, no
  titles, process names, contents, memory or input. Nothing is sent to other windows. It can be disabled
  (Settings → Appearance) and runs only while effects are running.
- Pause hides every effect immediately (the render thread draws nothing, then idles) and keeps the
  session state; Stop and Emergency Stop always clear a paused session as well. The pause hotkey uses
  `RegisterHotKey` like the emergency stop and never intercepts other keys.
- Coordinated events cannot bypass the photosensitivity rules: stage spawns go through the same
  flash guard, opacity caps and a hard instance cap. After each event the screen is forced stable.

## Audio

Off by default; conservative default volume; a limiter keeps output at or below −1 dBFS. The app never changes the
Windows or device volume and never takes exclusive access to a device. Bursts are rate-limited and dropped, never
queued. Pause fades out, Stop fades in 40 ms, the emergency stop silences the next audio block. Background
atmosphere only plays during a session and only when enabled. Imported clips stay on the PC.
