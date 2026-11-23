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
- **Visual Quality (0–100)** is independent of intensity (`Core/Rendering/RenderQuality.cs`). It maps to
  real renderer parameters; it never changes strength, frequency, coverage or the simultaneous budget.

  | Tier | Slider | Render scale | AA taps | Edge AA | Grain | Dither | Detail / Temporal |
  |---|---|---|---|---|---|---|---|
  | PERFORMANCE | 0–24 | 70–85 % | 1 | off | 0–24 % | off | 55 % / 40 % → ~60 % / ~45 % |
  | BALANCED | 25–49 | 100 % | 4 | on | 25–49 % | off | rises smoothly |
  | HIGH | 50–74 | 100 % | 4 | on | 50–74 % | on | rises smoothly |
  | ULTRA | 75–94 | 100 % | 8 | on | 75–94 % | on | rises smoothly |
  | CINEMATIC | 95–100 | 100 % | 8 | on | 95–100 % | on | 100 % / 100 % |

  *AA taps* supersample only hard-edged digital patterns (noise blocks, grids, frames, codec blocks, glyphs);
  frame interiors are skipped. *Edge AA* expands every quad by one device pixel and computes analytic coverage.
  *Grain* sets the noise cell size of soft effects (4 px hash cells → ~1 px interpolated grain). *Detail* scales
  fragment/shard/particle counts, *Temporal* afterimage/echo samples. **Advanced Graphics** overrides each value.
- **Adaptive quality** keeps a pressure level 0–9: +1 after 1.5 s over 80 % of the frame budget, −1 after 6 s
  below 35 %. Levels remove fidelity in a fixed order — AA 8→4 (1), AA off (2), render scale ≤ 85 % (3),
  temporal ≤ 50 % (4), detail ≤ 60 % (5), grain/dither/scale ≤ 70 % (6) — and only levels 7–9 lower scheduling
  density (80/60/40 %). The UI shows the effective tier, the step and any density reduction.
- Render-scale changes recreate the swap chains (rare: adaptive steps are ≥ 1.5 s apart).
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

Same machine, 2026-11-22, after the fidelity overhaul: every registered effect (24) previewed at once,
`OverlaySmoke --seconds 4 --no-adaptive`:

| Quality | FPS (60 cap) | CPU / frame | Quads |
|---|---|---|---|
| 100 (CINEMATIC, 8× AA, dither) | 58.7 | 0.47 ms | ~1850 |
| 10 (PERFORMANCE, 1×, 77 % scale) | 58.6–58.7 | 0.44–0.47 ms | ~1650–1720 |

GPU time is not measured directly; at the cap FPS only shows the GPU is not the bottleneck on this card.
Weaker GPUs (integrated, 4K) are unverified — adaptive quality exists for them.

Window tracking adds one `EnumWindows` pass about every 250 ms while a session runs (≤ 24 windows kept,
one small array allocated per capture); it is skipped while paused or idle.

### M9 off-screen benchmark (2026-11-22, after M6–M8)

`dotnet run --project tools/Cyberpsychosis.RenderStill -c Release -- --bench 3600 --size 1920x1080 --quality 100`
— renders through the real shader pipeline into an offscreen texture (nothing on screen, no capture). GPU ms =
draw + copy + readback minus the readback of an empty frame (~2–3 ms), so it is an approximation that includes a
CPU/GPU sync; it is not a GPU timestamp query. RTX 2070 SUPER, 1080p, CINEMATIC (8× AA, dither, full detail):

| Scene (3600 frames = 60 s) | Quads avg / max | CPU ms avg / p95 / max | GPU ms avg / p95 / max | Frames > 8.3 ms |
|---|---|---|---|---|
| CYBERPSYCHO session, instability 100 (scheduler, director events, episodes) | 277 / 2477 | 0.05 / 0.14 / 7.0 | 0.33 / 1.47 / 4.3 | 0 |
| All 36 effects previewed at once (stress) | 269 / 3338 | 0.02 / 0.10 / 2.2 | 0.28 / 1.52 / 4.3 | 0 |

A 1200-frame run showed single 8–13 ms spikes in its first seconds (JIT / first use of a shader path); they did not
recur over 60 s. So 100 % CYBERPSYCHO at maximum visual quality fits easily in a 60 FPS budget on this card. The new
per-pixel modes (Slices, Shards, Streak) put detail into few quads; Shards costs 9 cell evaluations per covered pixel
and is the most expensive mode — a weaker GPU at 4K is the case to watch (adaptive quality drops the fine layers).

Long session (unit test `SoakTests`): 9 simulated minutes of CYBERPSYCHO on two displays with a looping timeline,
custom episode and effect cues — 606 spawns, 13 director events, 28 episodes, at most 11 instances and 2305 quads per
display, quad buffer never grew past its initial 8192, ~313 KB/min managed allocation (instances created by spawns;
rendering itself is allocation-free), emergency stop leaves 0 instances.

Not yet measured: on-screen frame pacing with the M6 effects (OverlaySmoke draws on the desktop — needs the
user's go-ahead), multi-monitor, high-DPI, WARP fallback, real-process memory over hours, GPU utilisation
(no GPU counter integration yet). See docs/MANUAL-TESTS.md for the procedures.

## Tuning tips

- Lower the FPS cap to 30 on laptops; effects are designed to read well at 30 FPS.
- Lower Visual Quality (or, in Advanced Graphics, AA and render scale) if the GPU is weak or on 4K displays.
- Keep adaptive quality on.
