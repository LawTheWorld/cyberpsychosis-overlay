# Manual test procedures

Automated tests cover settings, profiles, scheduling and safety caps. These procedures cover what needs
real hardware and eyes. Record date, build, GPU, display layout and results.

## 1. Click-through and focus (every release)

1. Start effects at a high instability (or press PREVIEW on several cards).
2. While effects are visible: click, drag, scroll and type in another app (browser, Explorer, a game in
   borderless mode). Every interaction must work exactly as without the overlay.
3. Alt+Tab: no CYBERPSYCHOSIS overlay entry appears; focus never jumps to the overlay.
4. The smoke tool reports `click-through hit-test violations: 0`.

## 2. Emergency stop

1. Start effects, focus another application.
2. Press Ctrl+Alt+Shift+F12 (or the configured hotkey). All effects vanish immediately; the tray turns grey.
3. Repeat with the tray → EMERGENCY STOP and with the title-bar ■ STOP button.
4. Register a different hotkey in Settings, confirm it works and the old one no longer does.
5. Kill the process from Task Manager while effects run: everything disappears instantly.

## 3. Multi-monitor / DPI

1. Two or more displays with different scale factors (e.g. 100% + 150%).
2. Start effects: each enabled display shows effects aligned to its edges (scanlines and edge noise reach
   every border, no offset or blur).
3. Disable one display in Appearance: it stops receiving effects within a second.
4. Change a display's scale or resolution, unplug/replug a monitor while running: overlays rebuild, no
   ghost windows remain (`overlay windows remaining: 0` after stop in the smoke tool).
5. Choose each display as the preview display; PREVIEW appears there.

## 4. Fullscreen and secure desktop

1. Start an exclusive-fullscreen D3D game: Dashboard shows "PAUSED — EXCLUSIVE FULLSCREEN APP"; effects resume after.
2. Trigger a UAC prompt: the secure desktop shows no effects; effects are still running after it closes.
3. Lock/unlock and sleep/resume the PC while effects run: no crash; effects continue or stop cleanly.

## 5. Photosensitivity review

1. Settings → Safety: set large-area cap to 50%, onsets to 3, run "CYBERPSYCHO" for 5 minutes.
   Confirm no full-screen flash, large effects fade in/out, flicker only in small regions.
2. Enable reduced motion: no hopping/jitter/scrolling; animations visibly slower and softer.

## 6. Performance

1. Run the smoke tool and a 30-minute "Cyberpsychosis" session; note FPS, CPU/frame, process CPU and
   memory (Task Manager) at start and end. Memory must stay flat.
2. With effects on but nothing visible, CPU should be near zero.
3. Set FPS cap 30 and render scale 50%; verify readouts change accordingly.

## 7. Settings persistence

1. Change several effect sliders, colours, master intensity and a safety option. Exit from the tray.
2. Relaunch: everything is as left. Export settings, reset everything, import: restored.
3. Save a profile, rename, duplicate, export, delete, import it back.

## 8. M6–M8 additions (not yet run by a person)

1. Overlay smoke of the new effects (draws on screen for a few seconds; emergency stop ready):
   `dotnet run --project tools/Cyberpsychosis.OverlaySmoke -- --seconds 5 --effects neural-fracture,reality-shatter,optical-overload,signal-cascade,perception-collapse --shot overlay.png`
   Check: anti-aliased cracks, no blocky pixelation at quality 100, click-through still works, stop clears instantly.
2. Episode Studio: NEW → drag keyframes/events with the mouse, undo/redo, PREVIEW, LOOP PREVIEW, STABILISE; delete an
   episode used by a timeline event (event is skipped and reported).
3. Game mode (Settings › Display, Advanced Mode): enable auto-switch, run a borderless-fullscreen game or video player, confirm RULES ACTIVE, lower
   intensity, no screen-wide effects, FPS cap override in Performance metrics, quiet audio; alt-tab back → released.
4. Sandevistan page: ENGAGE / END NOW / cooldown readout; change and apply the hotkey; disabled hotkey stays unregistered.
5. Graphics quality (Settings › Performance) at 125 / 150 / 200 % DPI: layout, meters, tier buttons.
