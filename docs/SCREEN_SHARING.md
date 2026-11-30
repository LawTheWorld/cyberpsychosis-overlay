# Sharing effects in Discord

## Investigation

CYBERPSYCHOSIS creates one unowned topmost Win32 popup per enabled monitor. Direct3D 11 renders into a premultiplied-alpha DirectComposition swap chain. Layered, transparent and no-activate styles let input reach the underlying windows. Game-window capture can therefore omit effects even when they are visible locally. A borderless game participates in desktop composition. Exclusive fullscreen can bypass it, and the default gaming settings yield to fullscreen.

Live Screen uses Windows Graphics Capture (WGC) and GPU-only history. This path has no DXGI Desktop Duplication backend. Before opening a session the existing renderer sets and reads back global display affinity on every overlay. A live per-effect override can request this even with Custom Image selected globally. Compatible external display captures honor the same exclusion. Without live capture, the existing renderer normally leaves overlays eligible for capture. These facts explain two reproducible mechanisms. The original report does not identify the share target, affinity or Discord backend. GPU acceleration, frame timing and a Discord defect have no supporting evidence in that report.

Windows display affinity applies to the window across compatible capturers. Newer WGC display sessions separately support a window exclusion list. Availability depends on the actual session and Windows update. The app can filter its own monitor capture without controlling what Discord captures. A picker item can show content from elsewhere on the desktop, so the sharing path is restricted to the automatic per-monitor source.

## Enabling and checking sharing

1. In **Settings → Display → Streaming**, enable **Show Effects in Screen Shares**. The preference defaults off and persists across visual profiles.
2. For Live Screen, open **Effects → Global frame source**, choose **Live Screen** and allow capture. If you previously picked a source, choose **Use displays**. Each overlay then samples only its own display. Custom Image and Procedural also work. Check Advanced per-effect overrides if the status still shows Live Screen protection.
3. Start effects or preview **Frame Multiplication**. Under **Streaming**, the counts come from Windows affinity readback on the running overlays. **Eligible** means a compatible capturer may include the window. **Excluded** means Windows reports window-wide exclusion. **Other or unknown** includes a failed readback. An idle app has no active overlay to inspect.
4. In Discord select the **entire display** receiving effects. A viewer on another client must confirm what Discord actually transmits. The setting itself never opens Discord, selects a share target or starts a stream.

## Compatibility

| Scenario | Expected behavior |
| --- | --- |
| Entire display, automatic Live Screen | Each internal display session must accept and return every overlay window ID before global exclusion can be lifted. If any session lacks the API or verification fails, Live Screen continues with global exclusion on all overlays. |
| Entire display, Custom Image or Procedural only | Already eligible under the original behavior, including with the setting off. A live override activates the Live Screen rules. A chosen image becomes visible wherever effects draw it. |
| Application or game window | A capture restricted to that window omits our separate popup. CYBERPSYCHOSIS cannot request that Discord add it. Discord uses several capture methods. |
| Borderless game | Use an entire-display share and enable effects on that display. Visibility depends on the compositor, the game, fullscreen-yield detection and Discord's backend. |
| Exclusive fullscreen | Unsupported for reliable overlay sharing. Use borderless if available. |

The app retains global exclusion for picked sources, including picked displays, to avoid copying another window or monitor into a shared overlay. Switching sharing policies discards old GPU histories and creates new overlay surfaces. A device or monitor rebuild rechecks the new window handles. There is no capture-timing trick, second desktop capture, CPU readback or injection.

If a Windows update lacks per-session filtering, use Custom Image or Procedural with **Apply to all** if you want to remove live overrides. This is an explicit source choice. The sharing switch never rewrites your settings or grants capture consent.

## Manual viewer verification

The approved local check on Windows build 26200 with one 1920×1080 display verified the transition from one globally excluded overlay to one eligible overlay with session-filter readback. Live Screen continued supplying GPU frames during previews of Frame Multiplication, Recursive Window Echo, Frame Dislocation and Temporal Stutter. Switching to Procedural released the capture, and Emergency Stop removed the overlay in 17 ms. The check sampled counters and affinity. Remote pixels, physical multi-monitor changes, real device removal and game compatibility still require separate observation.

Use a nonprivate test scene and a known image. Launch the QA build with an isolated `CYBERPSYCHOSIS_HOME`. Note the Windows build, Discord version, game display mode, selected monitor, source, affinity counts and viewer result. No recording is needed.

1. Start local effects on the test monitor. Check click-through and locate the configured Emergency Stop. Open Discord, join a call, select that entire display and have a friend or second client watch.
2. With Live Screen and **Use displays**, compare sharing off and on against the same clearly identifiable Frame Multiplication preview. Check both the viewer and the local image for repeated feedback. Repeat with Recursive Window Echo, Frame Dislocation and Temporal Stutter over moving test content.
3. Repeat with a recognizable Custom Image and no live overrides. Try an application-window share of the test app, then switch back to the entire display. Repeat with a borderless game. Record exclusive fullscreen separately if tested.
4. With multiple monitors, use different test scenes on each. Confirm each overlay samples its own display, toggle an enabled monitor, and check the counts and viewer again. Select a picked source and verify that global exclusion returns before that source appears.
5. Toggle the setting during a preview, revoke Live Screen consent, and switch sources. Check for stale frames. Exercise Emergency Stop, restart a preview, then exit. Confirm effects disappear locally and remotely. End the Discord share explicitly.

[Windows display affinity](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity) · [WGC display-session exclusion](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.idisplaygraphicscapturesession.setwindowexclusionlist) · [Windows capture sample maintainer on runtime availability](https://github.com/robmikh/Win32CaptureSample/issues/106) · [Discord share targets](https://support.discord.com/hc/en-us/articles/360040816151-Go-Live-and-Screen-Share) · [Discord window capture methods](https://support.discord.com/hc/en-us/articles/9410427556375)
