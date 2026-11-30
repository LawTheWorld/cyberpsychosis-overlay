# Showing effects in Discord and other screen shares

## Quick start

1. **Settings → Display → Streaming → Show Effects in Discord / Screen Shares**: on.
2. Start effects.
3. In Discord, **Share Your Screen → Screens → your entire display**. People watching see the effects.

Sharing a single game or application window (Discord's **Applications** tab, the usual **Go Live** on a game) cannot
include the effects: that capture contains only the chosen window, and the effects are drawn in separate
click-through windows above it. For window shares, turn on **Stream View** (Advanced Mode, same panel) and share the
window **CYBERPSYCHOSIS Stream View** instead.

**Test Streaming Compatibility** (same panel) reports each verification level separately (see below). It reads
counters from the running overlay; it never reads your screen.

## Why the first attempt "did not work"

Investigation on 2026-11-29 (Windows 11 build 26200, one 1920×1080 display, RTX 2070 SUPER):

1. **The build that was tested did not contain the feature.** The app that ran the Discord test started at 21:50
   from `src/Cyberpsychosis.App/bin/Debug` (built 2026-11-25). Commit `865125e` (22:13) was built only into
   `artifacts/share-qa/app`, and the single-instance lock would have handed any second launch to the old copy. The
   old build has no streaming switch, and with Live Screen, the default frame source, it always applies
   `WDA_EXCLUDEFROMCAPTURE` to the overlays. Every capturer, Discord included, then omits them. The control phase of the
   capture probe reproduces exactly that: 0 % of the marker in DXGI Desktop Duplication, WGC and GDI captures.
2. **Window shares can never include the overlay.** Discord's application capture (Windows Graphics Capture of one
   window on Windows 11, or its game hook) contains only that window. No window style, affinity or z-order change
   fixes this, which is why Stream View exists.
3. The mechanism in `865125e` itself is sound: with the switch on, every internal Live Screen session installs and
   reads back a WGC exclusion list for the overlays, and only then is window-wide exclusion lifted. Verified below.

Ruled out by measurement: layered/transparent window styles, DirectComposition presentation, topmost z-order and
hardware acceleration. An eligible overlay appears in all three display-capture APIs Discord and OBS use.

## How it works

| Mode | What changes |
| --- | --- |
| Switch off, Live Screen in use | Overlays carry `WDA_EXCLUDEFROMCAPTURE` (no self-capture). No share or screenshot shows them. |
| Switch off, Custom Image / Procedural only | No capture runs; overlays stay eligible (unchanged behaviour). |
| Switch on (entire screen) | Each automatic Live Screen display session must accept **and read back** every overlay handle in its WGC exclusion list (`IDisplayGraphicsCaptureSession.SetWindowExclusionList`). Only then is window-wide exclusion removed. If any session cannot verify, overlays stay excluded and the status/test says so. A picked capture source keeps window-wide exclusion. |
| Stream View (Advanced) | As above, plus a normal window (title **CYBERPSYCHOSIS Stream View**, taskbar button, close box) on its own message thread. Each frame: the newest capture of the chosen display, which filters out the overlays **and the Stream View itself**, is copied GPU-to-GPU into the window's flip-model swap chain, and the same effect quads the overlay draws are composited on top. |

Stream View details:
- Opens behind other windows, without taking focus, while effects run. It can stay covered by your game; window capture
  still receives frames. It must not be **minimised** (Windows delivers no frames for minimised windows; the status
  says so).
- It is never topmost and never click-through. Moving or resizing it does not block the renderer or Emergency Stop.
- It survives overlay rebuilds (render-scale changes, policy changes, device recovery), so a running Discord share is
  not interrupted. Emergency Stop, Stop Effects and app exit close it within the bounded stop.
- Closing it turns Stream View off (the switch for entire-screen shares stays on).
- It needs the Live Screen capture permission (asked when you turn it on) and **Use displays** rather than a picked
  source. If Windows cannot verify that the sessions filter the Stream View out, it shows effects on black instead
  of the desktop, so there is never a hall-of-mirrors feedback loop.
- Cost: one extra full-display draw per frame on the GPU. No CPU readback. It runs at the FPS cap while open.
- A capture kept only for the Stream View is never fed to effects that use Procedural or Custom Image.

Nothing injects into Discord or games, starts a share, or changes Windows capture settings. Protected content stays
protected.

## Verification levels

| Level | Meaning | How it is checked |
| --- | --- | --- |
| 1. Visible locally | Overlay running and drawing | Test button (overlay counters) |
| 2. Capture-eligible | Windows reports affinity 0 on every overlay | Test button (`GetWindowDisplayAffinity` readback) |
| 3. In a captured frame | An independent capturer receives the effects | Capture probe (below), owner-approved |
| 4. Remote viewer | A Discord viewer sees the effects | Only a real second client or viewer |

Level 4 is never reported as passed by the app.

### Capture probe (level 3)

```powershell
dotnet run --project tools/Cyberpsychosis.CaptureProbe -- --out probe.txt
```

On screen for about 40 s; **owner approval required**. It draws a static magenta square through the normal effect
pipeline (safety caps apply), then a **separate process** captures like Discord/OBS do: DXGI Desktop Duplication,
Windows Graphics Capture of the display with no exclusion list, GDI `BitBlt` with `CAPTUREBLT`, and WGC capture of the
Stream View window, first covered by an opaque test window and then on top of it. Only a few small rectangles are
copied to the CPU, compared and discarded. Nothing is saved. It uses an isolated `CYBERPSYCHOSIS_HOME`.

Result on 2026-11-29 (build 26200, one display): **18/18 passed.**
- A (Live Screen, switch off, control): marker 0.000 in DDA, WGC, GDI, so the probe does detect hiding.
- B (Live Screen, switch on): sessions verified, 1/1 overlays eligible, marker **1.000** in DDA, WGC and GDI.
- C (Procedural, switch off): marker 1.000 in DDA and WGC.
- D (Stream View): opened, filtered, desktop frames flowing. Covered: window capture has the effects (1.000) and the
  live desktop (test colour 1.000). Visible on top: effects 1.000 and, at its own position, what is behind it
  (1.000), so no self-capture. Overlays stayed eligible.
- E: stop removed overlays and the Stream View in 90 ms.

`--live-check` re-run the same day: 13/13 (Live Screen frame effects sampled the screen 694 times with session
filters verified; Emergency Stop 35 ms).

## Remote Discord test (level 4)

Use a non-private test scene. You need a second Discord account on another device (phone or laptop) or a friend.

1. Start CYBERPSYCHOSIS (a build from this commit or later; the title bar shows the version). Settings → Display →
   Streaming: turn on **Show Effects in Discord / Screen Shares**. Click **Test Streaming Compatibility** after
   starting effects: levels 1 and 2 should say PASS.
2. Start effects (any preset). Join a voice channel; **Share Your Screen → Screens → Screen 1**. Ask the viewer to
   watch for the glitches. Record PASS/FAIL.
3. Window share: in Advanced Mode, turn on **Stream View** (allow capture if asked). Stop sharing, then **Share Your
   Screen → Applications → CYBERPSYCHOSIS Stream View**. The viewer should see your desktop with the effects. Put a
   game or window on top of the Stream View and confirm the stream keeps updating.
4. Press Emergency Stop (Ctrl+Alt+Shift+F12): effects disappear locally and for the viewer; the Stream View closes
   and Discord's window share ends. End the share.

Note for each step: Windows build, Discord version, share type, frame source, test result and what the viewer saw.

## Not yet verified

Remote Discord viewing (level 4); multiple monitors and mixed DPI (code paths pick the chosen display per target);
real device removal with the Stream View open; Discord's legacy (non-WGC) application capture; borderless games
covering the Stream View for long sessions; exclusive fullscreen (unsupported for the overlay; the Stream View may
still show effects over the desktop copy, if Windows can capture the game at all).

[Windows display affinity](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity) ·
[WGC display-session exclusion](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.idisplaygraphicscapturesession.setwindowexclusionlist) ·
[Discord share targets](https://support.discord.com/hc/en-us/articles/360040816151-Go-Live-and-Screen-Share) ·
[Discord application capture methods](https://support.discord.com/hc/en-us/articles/9410427556375--Windows-Capturing-Application-Window-for-Screen-Share-and-Go-Live)
