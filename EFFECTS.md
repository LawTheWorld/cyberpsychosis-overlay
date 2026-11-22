# Effects

Every effect exposes, in the Effects Library: enable, **strength**, **frequency** (on the card), and
under *Advanced*: **duration**, **cooldown**, **opacity**, **speed**, **primary/secondary colour** and
effect-specific settings. All changes apply live. Effective strength = strength × master intensity;
disabled effects are always off.

Previews use the effect's configured strength (ignoring master intensity), run for one duration, and work
for disabled effects too.

## Implemented

| Code | Effect | Category | Screen-wide | Min. instability | Specific settings |
|---|---|---|---|---|---|
| B1 | **Digital Noise** — clusters of corrupted signal blocks that flicker, hop sideways in quantised steps and dissolve, with thin chromatic bars | Desktop Interference | no | 0; blocks also shatter into scattered shards that snap back (Session B) | cluster size, noise grain, shatter |
| A4 | **Horizontal Data Tearing** (synthetic) — thin strips inside a horizontal band that break into separately displaced fragments, shear across the band and occasionally snap in hard tear frames, each with a dark shadow and asymmetric red/cyan copies | Screen Distortion | no | 0 | strips, displacement, fragmentation |
| B2 | **Scanline Disruption** — faint scrolling scanlines over a display plus slowly rolling soft interference bands with a bright tracking line, plus broken chroma-split scanline segments and thin hold slips (line corruption) | Desktop Interference | yes | 0 | line spacing, interference bands, line corruption |
| B4 | **Corrupted Grid** — a calibration grid with dropped segments, corner brackets, ruler ticks and a scanning sweep | Desktop Interference | no (large-area if big) | 15 | cell size, coverage |
| B5 | **Red Neural Pulse** — a soft red wave sweeping across a display, or an expanding ring from a random point | Desktop Interference | yes | 10 | style (sweep / ring / random) |
| B8 | **Peripheral Interference** — noise concentrated at the display edges that creeps in and recedes, keeping the centre readable | Desktop Interference | yes | 5 | edge depth, noise grain |

### Sandevistan (manual)

| Code | Effect | Category | Screen-wide | Min. instability | Specific settings |
|---|---|---|---|---|---|
| S1 | **Sandevistan** — manual time-dilation visual: offset red/cyan activation shockwave, edge chroma, slow speed-lines and phantom brackets dragging red/cyan afterimages, optical desync slices, then a fast inward collapse. Never scheduled randomly (frequency fixed at 0); activated by its hotkey once the host wires it up (see docs/INTEGRATION_SESSION_B.md), previewable from its card | Screen Distortion | yes | — | activation, collapse, effect slow-down, afterimages, trail spread |

### Advanced effects (Session B, `Effects/Advanced/`)

| Code | Effect | Category | Screen-wide | Min. instability | Specific settings |
|---|---|---|---|---|---|
| X1 | **Reality Desync** — stacked bands of duplicated geometry accelerate sideways out of register with growing red/cyan separation and a dark vacancy behind them, then snap back with an overshoot and a registration-mark tick | Screen Distortion | no (large-area if big) | 10 | bands, displacement, drift time |
| X2 | **Chromatic Shockwave** — a pressure front races out from a point: red ring leading, cyan trailing, bright core between, dispersion widening with radius; echo fronts and chromatic shards ride the wave; contracting impact flare at the origin | Screen Distortion | yes (large-area) | 20 | echo fronts, dispersion, shards |
| X3 | **Signal Decay** — a region loses signal step by step: grey desaturation veil, dropout blocks growing coarser and denser, thickening snow, rolling hold lines and a fictional five-bar meter draining; a calibration plate at total loss, then the signal snaps back | Desktop Interference | no (large-area if big) | 5 | region size, blockiness |
| X4 | **Frame Collapse** — a region breaks into tile frames that fold (width, then height) and get pulled into a focal point in a distance-staggered wave, leaving dark vacancies; they hold as jittering chips around a reticle, then unfold back with a slight overshoot | Screen Distortion | no (large-area if big) | 25 | tiles across, region size |
| X5 | **Pixel Bleeding** — a cluster of corrupted colour blocks leaks its colour as thin smears that drip down (or bleed sideways) at different speeds, fading along their length with bright droplet heads | Desktop Interference | no | 5 | blocks, drip length, direction |
| X6 | **Temporal Echo** — HUD shards dash between waypoints in stuttering steps, each trailed by fading red/cyan copies of its own past positions (our elements redrawn at earlier times, never other apps' pixels) | Neural Hallucinations | no | 10 | shards, echoes, echo lag, stutter |
| X7 | **Data Rot** — corrupted cells spread slowly from one to three seeds with a ragged, glowing front; rotted cells turn dark with a shifting hex-digit-like segment texture, then the rot recedes and the cells heal | Desktop Interference | no | 15 | cell size, spread |
| X8 | **Phantom Diagnostics** — fictional cyberware diagnostic panels scan in near the display edges (never the centre): scrambling title, three meters whose readings drift and spike, blinking status word. Invented wording only; text uses a private 3×5 font until A's glyph renderer is merged | HUD Effects | no | 10 | panels, scramble, text size |
| X9 | **Ghost Signals** — faint dotted oscilloscope traces drift across the display, their amplitudes beating in and out against each other, over soft slowly rolling interference bands | Desktop Interference | yes (large-area) | 0 | waveforms, amplitude, bands |
| X10 | **Optical Recalibration** — scattered, red/cyan-split corner brackets converge on a target with a damped wobble while a calibration line sweeps across then down, rulers tick and a focus ring pulls in to lock | HUD Effects | no (large-area if big) | 0 | target size, misalignment |
| X11 | **False Window Echo** — invented window-sized outlines with a header line shed stuttering red/cyan ghost copies that slide out and snap back; the frames are made up by the effect, no real window is read or touched | Window Glitches | no | 10 | frames, echoes, spread |
| X12 | **Neural Intrusion** — circuit-like veins creep in from the display edges, turning at right angles and branching, with pads at bends, bright growing tips and signal pulses, then retract to the edges | Neural Hallucinations | no | 20 | tendrils, reach |

Card mapping (S1): strength = intensity, duration = engaged time, cooldown = recharge. State machine, driver and
settings: `Effects/Sandevistan/`, `Core/Sandevistan/`. Emergency stop ends it instantly.

"Screen-wide" effects can be disabled globally (Settings → Safety). All large elements are subject to the
large-area opacity cap and the onset limiter (see SAFETY.md).

## Planned (see ROADMAP.md)

- **Window Glitches** (Phase 4, needs the WindowTracker): RGB channel separation, edge corruption,
  afterimages, fragmentation, temporal ghosting, border instability, localized pixel dissolve —
  attached to real window bounds without touching the windows.
- **Neural Hallucinations / HUD** (Phase 3 remainder): fictional cyberware diagnostics with glitching
  typography, scrambling, loading indicators and corrupted progress bars (needs a glyph atlas).
- **Desktop Interference**: datamosh-style smearing (synthetic), screen desynchronization, digital rain.
- **Cyberpsychosis Events** (Phase 5): Neural Desync, Optical Breakdown, Critical Instability.
- **Capture-based distortion** (Phase 7, opt-in only).

## Adding an effect

1. Create a class in `src/Cyberpsychosis.Effects/Library/` deriving from `EffectDefinition`.
2. Define `EffectMetadata`: unique `Id`, `Code`, name, description, category, flags, and the parameter
   list. Start with the standard factories (`StrengthParam`, `FrequencyParam`, `DurationParam`,
   `CooldownParam`, `OpacityParam`, `SpeedParam`, `ColorParam`) and add custom sliders/choices.
3. Implement a nested `EffectInstance`:
   - Pick random layout in the constructor using `Random` (seeded per instance).
   - Override `IsLargeArea` if any element can exceed 10% of a display.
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
(thickness, dash, dropout, flicker). Factories in `Effects/Drawing/Quads.cs`.
