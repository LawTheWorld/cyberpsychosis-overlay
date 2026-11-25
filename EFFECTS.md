# Effects

## Frame and signal effects

X23 **Frame Multiplication** repeats a generated skyline down and to the right by default. Each copy has the same source coordinates and seed. Its sample time can lag the preceding copy. In Advanced Settings, set scale to 100%, temporal delay and jitter to zero, and choose a direction to compare identical copies. Increase spacing to separate the images or decrease it to overlap them. Retract pulls the stack back together. Snap closes the stack near the end of its safety fade. Each instance submits at most 18 quads through the shared batch. This build has no Windows Graphics Capture source and samples no desktop pixels.

| Effect | Visible action |
| --- | --- |
| Recursive Window Echo | A generated scene nests inside successively smaller frames. |
| Vertical Slice Conveyor | Independent columns carry cropped portions of the same scene. |
| Ghost Cascade | Five staggered silhouettes shed pieces along a diagonal. |
| Retinal Scan Failure | A drifting scan crosses a segmented calibration ring and diagnostic marks. |
| Signal Inversion | Moving bands reverse the channels of a generated image. |
| Data Rain Burst | Uneven columns of fragmented glyphs fall in short packets. |
| Neural Pulse Rupture | A broken wave and ticks expand from the configured origin. |
| Edge Leakage | Short trails escape a tracked or synthetic region edge. |
| Tearing Rift | A jagged seam exposes displaced image fragments and a second branch. |
| Time Skip | Strips of the generated scene hold, jump and realign. |
| Phantom Focus | A local lens loses focus while chromatic edges and focus brackets drift. |

The Effects Library provides search, category filters, per-display preview and Stop Preview. The timeline and custom episode editor use the same registered IDs as the scheduler. Visual Quality controls rendering independently of the strength and frequency saved in the profile.

Every effect exposes, in the Effects Library: enable, **strength**, **frequency** (on the card), and
under *Advanced*: **duration**, **cooldown**, **opacity**, **speed**, **primary/secondary colour** and
effect-specific settings. All changes apply live. Effective strength = strength × master intensity;
disabled effects are always off.

Previews use the effect's configured strength (ignoring master intensity), run for one duration, and work
for disabled effects too.

## Implemented

All effects are **synthetic overlay drawings**. Nothing samples, copies or shifts real screen pixels; an
"RGB split" or "fragmented window" is drawn geometry placed over the screen. Window-aware effects use only
the *bounds* of visible windows (see ARCHITECTURE.md → Window tracking).

### Phase 3 core glitches

| Code | Effect | Category | Targets | Specific settings |
|---|---|---|---|---|
| C1 | **RGB Desynchronization** — red/cyan outline copies of a window snap apart at a set rate (with "almost aligned" stutter steps), plus chromatic fringe slices across it | Screen Distortion | window / region | displacement, fringe slices, snap rate |
| C2 | **Digital Block Corruption** — grid-aligned macroblock cluster that erupts, spreads and collapses: DCT-like basis patterns, mispredicted flat colour, smeared rows (new `CodecBlocks` shader mode) and displaced dark holes | Digital Interference | region (window 55%) | block size, clusters, smear, mutation rate |
| A2 | **Window Fragmentation** — a window appears cut into bands that jump sideways: dark gap where a band "left", bright leading edge and seams, decoder blocks along the cut | Window Glitches | window | bands, shift, jump rate |
| C3 | **Ghost Frames** — stuttering afterimage silhouettes (dashed outlines, title-bar ghost, brackets) trail the window, drop frames and snap back | Window Glitches | window | afterimages, trail offset, stutter |
| D1 | **HUD Corruption** — fictional diagnostic panel boots from a line, shows readouts/segment bars/hex dump/blinking warning, corrupts progressively (glyph substitution, bit flips, row displacement, split-channel ghost text) and collapses | HUD Corruption | inside a window corner / region | text size, corruption |
| A3 | **Window Border Instability** — jittering split-channel dashed outlines, noise strips hugging every edge, corner brackets and codec blocks crawling along the frame | Window Glitches | window | edge width, jitter |
| D2 | **Neural Warning Storm** — many short-lived fictional warning tags popping in/out instantly across the display | HUD Corruption | display | tags, text size |

HUD text uses an original 5×7 bitmap font (`Effects/Drawing/PixelFont.cs`, uppercase/digits/punctuation)
rendered by the `Glyph` shader mode; all strings are invented for this app.

### Baseline effects

| Code | Effect | Category | Screen-wide | Min. instability | Specific settings |
|---|---|---|---|---|---|
| B1 | **Digital Noise** — clusters of corrupted signal blocks that flicker, hop sideways in quantised steps and dissolve, with thin chromatic bars; blocks also shatter into scattered shards that snap back | Digital Interference | no | 0 | cluster size, noise grain, shatter |
| A4 | **Horizontal Data Tearing** (synthetic) — thin strips inside a horizontal band that break into separately displaced fragments, shear across the band and occasionally snap in hard tear frames, each with a dark shadow and asymmetric red/cyan copies | Screen Distortion | no | 0 | strips, displacement, fragmentation |
| B2 | **Scanline Disruption** — faint scrolling scanlines over a display plus slowly rolling soft interference bands with a bright tracking line, plus broken chroma-split scanline segments and thin hold slips (line corruption) | Digital Interference | yes | 0 | line spacing, interference bands, line corruption |
| B4 | **Corrupted Grid** — calibration grid with dropped segments, corner brackets, ruler ticks and a scanning sweep | Digital Interference | no (large-area if big) | 15 | cell size, coverage |
| B5 | **Red Neural Pulse** — a soft red wave sweeping across a display, or an expanding ring | Neural Hallucinations | yes | 10 | style (sweep / ring / random) |
| B8 | **Peripheral Interference** — noise at the display edges that creeps in and recedes | Digital Interference | yes | 5 | edge depth, noise grain |

### Sandevistan (manual)

| Code | Effect | Category | Screen-wide | Min. instability | Specific settings |
|---|---|---|---|---|---|
| S1 | **Sandevistan** — manual time-dilation visual: offset red/cyan activation shockwave, edge chroma, slow speed-lines and phantom brackets dragging red/cyan afterimages, optical desync slices, then a fast inward collapse. Never scheduled randomly (frequency fixed at 0); activated by its hotkey once the host wires it up (see docs/INTEGRATION_SESSION_B.md), previewable from its card | Screen Distortion | yes | — | activation, collapse, effect slow-down, afterimages, trail spread |

### Advanced effects (Session B, `Effects/Advanced/`)

| Code | Effect | Category | Screen-wide | Min. instability | Specific settings |
|---|---|---|---|---|---|
| X1 | **Reality Desync** — stacked bands of duplicated geometry accelerate sideways out of register with growing red/cyan separation and a dark vacancy behind them, then snap back with an overshoot and a registration-mark tick | Screen Distortion | no (large-area if big) | 10 | bands, displacement, drift time |
| X2 | **Chromatic Shockwave** — a pressure front races out from a point: red ring leading, cyan trailing, bright core between, dispersion widening with radius; echo fronts and chromatic shards ride the wave; contracting impact flare at the origin | Screen Distortion | yes (large-area) | 20 | echo fronts, dispersion, shards |
| X3 | **Signal Decay** — a region loses signal step by step: grey desaturation veil, dropout blocks growing coarser and denser, thickening snow, rolling hold lines and a fictional five-bar meter draining; a calibration plate at total loss, then the signal snaps back | Digital Interference | no (large-area if big) | 5 | region size, blockiness |
| X4 | **Frame Collapse** — a region breaks into tile frames that fold (width, then height) and get pulled into a focal point in a distance-staggered wave, leaving dark vacancies; they hold as jittering chips around a reticle, then unfold back with a slight overshoot | Screen Distortion | no (large-area if big) | 25 | tiles across, region size |
| X5 | **Pixel Bleeding** — a cluster of corrupted colour blocks leaks its colour as thin smears that drip down (or bleed sideways) at different speeds, fading along their length with bright droplet heads | Digital Interference | no | 5 | blocks, drip length, direction |
| X6 | **Temporal Echo** — HUD shards dash between waypoints in stuttering steps, each trailed by fading red/cyan copies of its own past positions (our elements redrawn at earlier times, never other apps' pixels) | Neural Hallucinations | no | 10 | shards, echoes, echo lag, stutter |
| X7 | **Data Rot** — corrupted cells spread slowly from one to three seeds with a ragged, glowing front; rotted cells turn dark with a shifting hex-digit-like segment texture, then the rot recedes and the cells heal | Digital Interference | no | 15 | cell size, spread |
| X8 | **Phantom Diagnostics** — fictional cyberware diagnostic panels scan in near the display edges (never the centre): scrambling title, three meters whose readings drift and spike, blinking status word. Invented wording only; text uses a private 3×5 font | HUD Corruption | no | 10 | panels, scramble, text size |
| X9 | **Ghost Signals** — faint dotted oscilloscope traces drift across the display, their amplitudes beating in and out against each other, over soft slowly rolling interference bands | Digital Interference | yes (large-area) | 0 | waveforms, amplitude, bands |
| X10 | **Optical Recalibration** — scattered, red/cyan-split corner brackets converge on a target with a damped wobble while a calibration line sweeps across then down, rulers tick and a focus ring pulls in to lock | HUD Corruption | no (large-area if big) | 0 | target size, misalignment |
| X11 | **False Window Echo** — invented window-sized outlines with a header line shed stuttering red/cyan ghost copies that slide out and snap back; the frames are made up by the effect, no real window is read or touched | Window Glitches | no | 10 | frames, echoes, spread |
| X12 | **Neural Intrusion** — circuit-like veins creep in from the display edges, turning at right angles and branching, with pads at bends, bright growing tips and signal pulses, then retract to the edges | Neural Hallucinations | no | 20 | tendrils, reach |

### M6 effects (`Effects/Advanced/`)

| Code | Effect | Category | Screen-wide | Min. instability | Specific settings |
|---|---|---|---|---|---|
| X13 | **Neural Fracture** — an impact splits a region with a Voronoi crack network that propagates outward cell by cell (coarse fractures, then a fine web ~120 ms behind), jittering red/cyan fringes while the front moves, synapse nodes that burst and pulse when the front reaches them | Neural Hallucinations | no (large-area if big) | 20 | region size, fracture density, synapse nodes |
| X14 | **Optical Overload** — a synthetic optic saturates: anamorphic red/cyan streaks with a soft glow, lens-ghost rings strung along the axis through the display centre, aperture brackets closing in quantised steps, a hot-pixel sensor core, an exposure gauge that climbs into the red, then the iris snaps shut | Screen Distortion | no (large-area) | 20 | streaks, lens ghosts, streak reach |
| X15 | **Temporal Stutter** — a window drops frames: frozen holds alternate with skip bursts where stroboscopic copies snap through a stuck position loop, a held slice slab freezes then jumps, dropped-frame ticks light up and a fictional timecode skips | Screen Distortion | no | 10 | strobe copies, skip distance, skip rate |
| X16 | **Reality Shatter** — a large region cracks like glass from an impact, then fragments (decoded-texture faces, chromatic edges, motion streaks) fly outward nearest-first leaving dark vacancies, hang jittering and implode back with an overshoot while the cracks heal | Screen Distortion | no (large-area) | 35 | region size, fragments, throw distance |
| X17 | **Cyberware Feedback** — a video-feedback tunnel: nested frames spiral inward and flow continuously, a howl waveform swells and a fictional gain readout climbs until the loop clips (slice bursts) and cuts out | HUD Corruption | no (large-area if big) | 15 | tunnel depth, size, spiral twist |
| X18 | **Signal Cascade** — corruption falls down a column band by band with accelerating delays (bright leading edge, torn slices, macroblocks), crashes at the bottom in noise and opposing streaks, then clears bottom-up | Digital Interference | no | 15 | bands, column width |
| X19 | **Neural Static Storm** — a gust front sweeps the display; static patches pop up densest near it, flicker and die; brief stair-stepped discharge arcs jump between nearby patches | Digital Interference | yes (large-area) | 30 | static patches, discharge arcs |
| X20 | **Frame Dislocation** — a window's frame comes apart: edges and corner pieces slide out of joint in jolts, the title band slips, the interior splits into vertically displaced columns (vertical tearing), then everything re-registers | Window Glitches | no (large-area if big) | 10 | columns, dislocation, jolt rate |
| X21 | **Digital Afterburn** — small shapes (frames, brackets, bars, fictional tags) flash for 60 ms and leave burned-in afterimages in the opposite channel that linger, drift, smear into streaks and decay | Neural Hallucinations | no | 10 | burn spots, smear length |
| X22 | **Perception Collapse** — tunnel vision: dim slabs crush in from the display edges in quantised jolts, their inner faces tearing, until a small window of perception survives around a reticle and a draining readout; then they release with an overshoot | Cyberpsychosis Episodes | yes (large-area) | 40 | surviving view, crush steps |

**Improved in M6** (same ids, settings unchanged): C1 RGB Desynchronization (per-pixel channel-split micro-slices
across the whole region, re-rolled on every snap), A4 Data Tearing (dense micro-tear field under the strips;
seam lines on hard tear frames), X1 Reality Desync (torn slice content moves with each band), X2 Chromatic
Shockwave (dark rarefaction ring behind the front and a decaying ripple train), X4 Frame Collapse (decoded image
chunks on moving tiles), X5 Pixel Bleeding (continuous gradient tails into the droplet heads), X6 Temporal Echo
(motion smear while shards dash).

**Graphics quality.** Element counts follow render detail (`ctx.Quality`) and afterimage/echo samples follow
temporal detail (`ctx.Temporal`) in every effect where a count is meaningful — new in M6 also for Ghost Frames,
Window Fragmentation, False Window Echo and Neural Intrusion. Fine secondary layers (fracture webs, slice fields
in Reality Desync, tile textures in Frame Collapse) are only drawn above medium detail. Shader-level fidelity
(supersampling, grain, dither, render scale) applies to every effect. Quality never changes strength, frequency,
coverage or how many effects run at once.

Card mapping (S1): strength = intensity, duration = engaged time, cooldown = recharge. State machine, driver and
settings: `Effects/Sandevistan/`, `Core/Sandevistan/`. Emergency stop ends it instantly.

### Targeting rules (`RegionTarget`)

1. An event's focus window or region, if the instance was spawned by the anomaly director.
2. The whole display when the foreground window is borderless-fullscreen on it (game mode).
3. A front-most window on the instance's display (foreground weighted ×3), followed if it moves.
4. Otherwise a synthetic region sized by the profile's **coverage**.

"Screen-wide" effects can be disabled globally (Settings → Safety). Every quad passes the large-area
opacity cap; instances that can cover large regions (block corruption / fragmentation on big windows)
take a flash-guard token and get the minimum large-area fade.

## Coordinated events (Cyberpsychosis Episodes)

The `AnomalyDirector` chains effects into staged sequences focused on one window/region, then forces a
**sudden stabilisation** (all running instances snap away) and a short recovery. Normal scheduling is
suspended while an event runs. Templates (`AnomalyDirector.Templates`):

| Event | Tier | Min. instability | Stages |
|---|---|---|---|
| SIGNAL STORM | 1 | 0 | noise → tearing → blocks → display-wide noise |
| WINDOW DESYNC | 1 | 0 | border instability → RGB desync → ghost frames → fragmentation |
| NEURAL COLLAPSE | 2 | 15 | RGB anomalies → tearing spreads → diagnostic HUD → blocks → fragmentation → ghosts |
| OPTICAL BREAKDOWN | 3 | 35 | scanlines → RGB → ghosts → heavy tearing → blocks → warning storm → fragmentation |
| CRITICAL OVERLOAD | 4 | 55 | neural pulse → warning storm → RGB → blocks → HUD → tearing → fragmentation → ghosts → grid → display-wide blocks |

Controls (Instability page): enable, frequency, intensity, complexity (highest tier), breakdown pacing,
screen coverage, and "trigger now" buttons. **Breakdown pacing** (CYBERPSYCHO) cycles
calm → escalating density → breakdown event → stabilised (nothing scheduled) → calm.
Stage spawns skip cooldowns but still obey the flash guard and a hard cap of max-simultaneous + 4 (≤ 16).

## Planned (see ROADMAP.md)

- Pixel dissolve, data smearing, optical desynchronization, signal loss, corrupted image slices,
  red/cyan afterimage, screen fragment shuffle, digital recovery (Phase 4 remainder).
- Capture-based distortion (Phase 7, opt-in only).

## Frame source

Effects that show apparent screen imagery take the global frame source (Live screen — the default preference —,
Custom image or Procedural; Effects › Global frame source): Frame Multiplication, Recursive Window Echo, Vertical Slice Conveyor, Signal
Inversion, Edge Leakage, Tearing Rift, Time Skip and Phantom Focus sample it in the shader; Temporal Stutter and
Frame Dislocation add source-content copies when the source is not Procedural. HUD-style effects (Retinal Scan
Failure, Data Rain Burst, Neural Pulse Rupture, Ghost Cascade, HUD Corruption…) keep drawing their own graphics.
**Apply to All Frame Effects** makes every one of them follow the global source. In Advanced Mode each can override
it (Use global source / Live screen / Custom image / Procedural); overrides live in `Global.FrameSource.Overrides`,
never in the visual profile.

To make a new effect use it: set `UsesFrameSource = true` in its metadata, put the screen rectangle the quad shows
in `Color2` (x, y, w, h), set `Params.W = FrameSourceParameter.ShaderFlag(ctx)` (2 procedural, 3 custom image,
4 live screen; the shader falls back to procedural when that source is not available), and call `FrameSource(...)`
in its shader mode; register the mode in `FrameSourceMath.Color2IsSourceRect`. Copies of the source can use
`FrameSourceParameter.Copy(...)`. No GUI code is needed: the inspector shows the source line automatically.

Frame Multiplication keeps its diagonal chain (each copy slightly down and right) by default and adds Random
direction, copy fade and per-copy temporal lag (live capture history).

## Library groups (UI 2.0)

The Effects page groups effects for browsing: Frame manipulation, Temporal distortion, Optical corruption,
Neural / HUD and Digital interference (`Effects/Library/EffectLibraryGroups.cs`). This is display only — the
engine's `EffectCategory` metadata is unchanged. A new effect lands in **Other** until it is added to the map, so it
is never hidden; `EffectLibraryGroupTests` fails if a registered effect is unmapped.

## Adding an effect

1. Create a class in `src/Cyberpsychosis.Effects/Library/` deriving from `EffectDefinition`.
2. Define `EffectMetadata`: unique `Id`, `Code`, name, description, category, flags, and the parameter
   list. Start with the standard factories (`StrengthParam`, `FrequencyParam`, `DurationParam`,
   `CooldownParam`, `OpacityParam`, `SpeedParam`, `ColorParam`) and add custom sliders/choices.
3. Implement a nested `EffectInstance`:
   - Pick random layout in the constructor using `Random` (seeded per instance).
   - Override `IsLargeArea` if any element can exceed 10% of a display.
   - For window-aware effects, pick a `RegionTarget` in the constructor and call `Current(ctx)` each frame.
   - In `Render(ctx)`, emit quads through `ctx.Add(Quads.…)`. Read live values from `ctx.Strength`,
     `ctx.Get("key")`, `ctx.Primary`/`Secondary`, `ctx.Time`. Respect `ctx.ReducedMotion`
     (no jitter/scrolling). Do not allocate per frame; use `Hash.F/S` for per-step randomness.
4. Register it in `EffectRegistry.CreateDefault()`.
5. Run the tests: the generic safety tests render every registered effect at max settings and verify the
   opacity caps, finite geometry, zero output at zero strength and reduced-motion output automatically.

The GUI card, preview, reset, presets normalisation and settings persistence pick the new effect up with
no further code.

### Shader modes

`ShaderMode` (C#) ↔ `overlay.hlsl`: Solid (feather), NoiseBlocks (cell, density, flicker Hz, secondary mix),
Scanlines (spacing, thickness, scroll), SoftBand (centre, half-width, axis, noise), Ring (radius, thickness,
noise), Grid (cell, line, dropout, flicker), EdgeNoise (edge depth, cell, density, flicker), Frame
(thickness, dash, dropout, flicker), CodecBlocks (cell, density, flicker, smear), Glyph (5×7 bitmap bits in
two floats, scanline dim), **Slices** (row px, density, max shift, flicker: a field of displaced channel-split
data slices with per-column texture, supersampled), **Shards** (cell px, crack px, reveal, fill: Voronoi cracks
with analytic one-device-pixel anti-aliasing, a jagged elliptical reveal front and tinted shard fills), **Streak**
(direction, head, chroma px, breakup: a tail building to a bright head with channel A leading, soft cross
profile). Slices/Shards/Streak put per-pixel detail into one quad, so dense, high-resolution glitches cost a few
quads instead of hundreds. Factories in `Effects/Drawing/Quads.cs`; composite helpers in `Shapes.cs`
(outlines drawn as thin strips so they are not dimmed by the large-area cap), text in `HudText.cs`.
