# Presets

CYBERPSYCHOSIS ships exactly four official intensity presets, defined in
`src/Cyberpsychosis.Effects/Presets/BuiltInPresets.cs`. They are read-only:

- Changing anything after applying a preset marks it **(modified)** in the working configuration; the
  factory definition is rebuilt from code every time and is never overwritten.
- *Save current as…* on the Profiles page stores your edits as a user profile.
- Re-applying the preset restores its factory values.
- Settings files from earlier builds that referenced the old preset names (Stable Chrome, Neural
  Interference, Edgerunner, Cyberpsychosis, Critical Breakdown, Custom) are relabelled to the closest
  official preset on load, keeping the user's actual values.

Every preset obeys the same photosensitivity limits (large-area opacity cap, ≤ 3 large onsets per second,
minimum large-area fades). CYBERPSYCHO asks for confirmation before it is applied.

## What changes between tiers

| | LOW | MEDIUM | HIGH | CYBERPSYCHO |
|---|---|---|---|---|
| Purpose | subtle background interference | noticeable recurring instability | severe, frequent interference | directed cinematic breakdown |
| Master intensity | 20% | 48% | 78% | 100% |
| Master frequency | 60% | 100% | 140% | 190% |
| Max simultaneous effects | 2 | 4 | 7 | 12 |
| Global cooldown | 2.5 s | 1.5 s | 0.8 s | 0.35 s |
| Screen coverage | 25% | 45% | 70% | 100% |
| Instability | manual 10 | manual 30 | randomised 45–70 | progressive 70 → 100 over 10 min |
| Events / min | 0.15 | 0.5 | 1.0 | 2.0 |
| Event complexity (tiers) | 1 | 2 | 3 | 4 |
| Event intensity | 60% | 80% | 100% | 130% |
| Breakdown pacing | — | — | — | yes |
| Enabled effects | 6 (no screen-wide) | 13 | 13 | 13 |

Per-effect values also scale ("shader intensity" and "corruption density"): RGB displacement
8 → default 18 → 30 → 52 px, fringe slices 4 → 9 → 14 → 22, block size 10 → 16 → 20 → 24 px with
4 → 9 → 14 → 22 clusters, fragmentation shift 48 → 80 → 140 px, ghost afterimages 4 → 5 → 7,
HUD corruption 30% → 50% → 70% → 90%, and burst durations lengthen with the tier. **Neural warning
frequency** rises from rare HUD fragments (HUD 0.5/min, no warning storm) to HUD 5/min plus warning
storms 3/min with 26 tags.

## CYBERPSYCHO pacing

With breakdown pacing on, the anomaly director cycles:

1. **Calm** (3–7 s): normal scheduling at 35% density.
2. **Escalating** (5–11 s): density ramps from 60% to 200%.
3. **Breakdown**: the most complex permitted event runs (e.g. CRITICAL OVERLOAD), with normal
   scheduling suspended so the event reads as one directed sequence.
4. **Stabilised** (1.5–4 s): everything snaps away and nothing new is scheduled.
5. Back to calm — the next breakdown arrives unpredictably.

Emergency stop, Stop and Pause work at every point of the cycle.
