# Performance

## Design

- One Direct3D 11 device shared by all monitors; one instanced draw call per monitor per frame.
- No vertex buffers; quads come from a dynamic structured buffer that grows but never shrinks.
- Effects do not allocate per frame (pre-built layouts, struct quads, allocation-free hashing).
  Stats/performance snapshots are only re-allocated when values change noticeably.
- Frame pacing with a high-resolution waitable timer; the wait wakes early for window messages and
  commands. FPS cap 15–144 (default 60).
- **Idle = no frames.** With nothing on screen the render thread presents a final transparent frame and
  then only wakes 10× per second to schedule. With no session or preview, the render thread exits and
  no overlay windows exist.
- Render scale (50–100%) shrinks the back buffers; DirectComposition scales them up.
- Adaptive quality: when the CPU frame cost exceeds 80% of the frame budget for 1.5 s, quality drops
  by 15% (min 35%), reducing spawn density, simultaneous budget and per-effect element counts; it
  recovers by 5% after 6 s of headroom. The quality preset caps it (Low 55%, Balanced 85%, High 100%).
- Shader bytecode is cached on disk by content hash.
- The in-app monitor renders 480×270 at 30 FPS only while the Effects page is visible.

## Measured (development machine)

RTX 2070 SUPER, 1920×1080 @ 96 DPI, single monitor, Debug build, `tools/Cyberpsychosis.OverlaySmoke`
with all six effects active at 90% strength:

| Metric | Value |
|---|---|
| Overlay frame rate (60 cap) | 58.5–58.7 FPS |
| CPU time per frame (update + render + present) | 0.36–0.38 ms |
| Process CPU while rendering | 0.37% of all cores |
| Quads per frame | 43–69 |
| Stop → all overlay windows destroyed | 36 ms |

Same machine, `--effects` with the seven Phase 3 effects previewed at once (RGB desync, block corruption,
window fragmentation, ghost frames, HUD corruption, border instability, warning storm):

| Metric | Value |
|---|---|
| Overlay frame rate (60 cap) | 58.5 FPS |
| CPU time per frame | 0.40 ms |
| Process CPU while rendering | 0.19% of all cores |
| Quads per frame | ~550 (HUD text is one quad per glyph) |
| Stop → all overlay windows destroyed | 35 ms |

Window tracking adds one `EnumWindows` pass about every 250 ms while a session runs (≤ 24 windows kept,
one small array allocated per capture); it is skipped while paused or idle.

Not yet measured: multi-monitor, high-DPI, WARP fallback, long-session memory profile, GPU utilisation
(no GPU counter integration yet). See docs/MANUAL-TESTS.md for the procedures.

## Tuning tips

- Lower the FPS cap to 30 on laptops; effects are designed to read well at 30 FPS.
- Lower render scale if the GPU is weak or on 4K displays.
- Keep adaptive quality on.
