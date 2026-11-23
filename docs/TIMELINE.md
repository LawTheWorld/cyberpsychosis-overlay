# Timeline Studio

Automates intensity over time. A timeline belongs to a profile (`ExperienceSettings.Timeline`) and is saved,
duplicated, exported and imported with it.

## Tracks

| Track | Type | What it does |
|---|---|---|
| Master intensity | curve 0–100 % | Replaces the profile's master intensity while the timeline plays (unless *manual override* is on). |
| Effect strength (per effect) | curve 0–100 % | Multiplies one effect's strength; 0 % silences it. |
| Sandevistan | events | Engages the Sandevistan (same controller as the hotkey; cooldown applies). Optional duration ends it early. Skipped (and reported) if it is cooling down or already engaged. |
| Episodes | events | Starts a Cyberpsychosis episode. Skipped if an episode or director event is running or a recovery period holds. |
| Audio cues | events | Fires a cue id for the audio engine (audible when audio is enabled). |
| Recovery | events + duration | Stabilises everything and holds the screen calm (no scheduling, events or episodes) for the duration (default 4 s). |
| Effect cues (per effect) | events | Spawns that effect at the exact time (strength, count, chance, every display; duration 0 = the effect's setting). Uses the stage path (flash guard, budget); skipped during recovery. |

## Transitions (set on the keyframe where the segment starts)

Instant (hold, then jump) · Linear · Smooth (ease in-out) · Exponential (slow start) · Stepped (4 steps) ·
Glitch (deterministic random jumps around the path, settling on the next keyframe). After the last keyframe the
value holds; a looping timeline then jumps to the start (add a keyframe at the end for a smooth wrap). The editor
draws the curve with the same function the engine evaluates (`TimelineMath.Evaluate`).

## Intensity mapping

The master curve value *m* drives each dimension through its own response curve, blended by a per-profile weight
(0 = ignore the timeline, 1 = follow fully):

| Dimension | Response at full weight | Notes |
|---|---|---|
| Strength | master = *m* | effective strength = configured × master × per-effect curve |
| Frequency | 0.15 + 0.85·*m*^1.2 | also stretches the global cooldown, which is what limits the spawn rate |
| Coverage | 0.45 + 0.55·*m* | region sizes |
| Max simultaneous | 0.35 + 0.65·*m* | |
| Episode severity | 0.4 + 0.6·*m* | episode intensity |
| Episode probability | *m*^1.5 | episode frequency |

So 40 % means weaker, rarer, smaller effects with fewer at once — not every number × 0.4. Rendering quality is
never affected.

## Playback and precedence

Emergency stop › pause › manual override › timeline › profile baseline.

- PLAY starts effects if they are off (explicit action) and plays from the current position (from 0 when stopped).
  *Play automatically* starts the timeline from 0 whenever a session starts.
- Pause (app or timeline) freezes the timeline clock. STOP returns to the profile baseline; effects keep running.
- Loop or play once (then the baseline takes over); speed 25–400 %; seek by clicking or dragging the ruler
  (events between are not fired; events exactly at the target fire).
- Each event fires once per pass, including events at 0 s and at the end, across loop boundaries.
- Loading another profile restarts its timeline from 0 (or stops it if that profile has none enabled).
- Emergency stop / Stop all: timeline stopped and reset, pending Sandevistan release cancelled.

## Editing

Click a lane to add a keyframe/event; drag to move (curves: time and value); Ctrl/Shift-click to multi-select;
Delete; Ctrl+C / Ctrl+V (paste at the playhead into the selected curve track); Ctrl+D duplicates the selected
section right after itself; Ctrl+A selects a track's keyframes; arrows nudge (Shift = coarse); Ctrl+Z / Ctrl+Y
undo/redo (100 steps; cleared when another profile is loaded); Ctrl+wheel zooms, wheel or middle-drag pans;
snap grid 0–5 s (Alt while dragging ignores it); header "M" mutes a track. The inspector edits exact time, value,
transition, duration and target. Shortening the duration moves later items onto the new end (nothing is deleted).
Limits: 3600 s, 32 tracks, 512 items per track; corrupt or out-of-range data is repaired on load.
