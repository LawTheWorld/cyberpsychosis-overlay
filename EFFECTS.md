# Effects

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
| B1 | **Digital Noise** — clusters of corrupted signal blocks that flicker, hop sideways in quantised steps and dissolve, with thin chromatic bars | Digital Interference | no | 0 | cluster size, noise grain |
| A4 | **Horizontal Data Tearing** — thin displaced strips inside a horizontal band, each with a dark shadow and separated red/cyan copies | Screen Distortion | no | 0 | strips, displacement |
| B2 | **Scanline Disruption** — faint scrolling scanlines plus slowly rolling soft interference bands with a bright tracking line | Digital Interference | yes | 0 | line spacing, interference bands |
| B4 | **Corrupted Grid** — calibration grid with dropped segments, corner brackets, ruler ticks and a scanning sweep | Digital Interference | no (large-area if big) | 15 | cell size, coverage |
| B5 | **Red Neural Pulse** — a soft red wave sweeping across a display, or an expanding ring | Neural Hallucinations | yes | 10 | style (sweep / ring / random) |
| B8 | **Peripheral Interference** — noise at the display edges that creeps in and recedes | Digital Interference | yes | 5 | edge depth, noise grain |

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
two floats, scanline dim). Factories in `Effects/Drawing/Quads.cs`; composite helpers in `Shapes.cs`
(outlines drawn as thin strips so they are not dimmed by the large-area cap), text in `HudText.cs`.
