# Presets

Frame Multiplication is off in LOW. MEDIUM, HIGH and CYBERPSYCHO use 7, 10 and 14 copies. MEDIUM also includes Ghost Cascade and Retinal Scan Failure. HIGH and CYBERPSYCHO enable the full expansion. Creative profiles select effects by theme. Every effect is eligible by default: a saved configuration that has never seen an effect gains it enabled when first normalized, while effects you disabled stay disabled. Fresh installs start on the **Full Spectrum** creative profile — MEDIUM's strength, frequency, timing and concurrency with all effects enabled. The four official presets keep their own effect selection.

CYBERPSYCHOSIS ships exactly four official intensity presets, defined in
`src/Cyberpsychosis.Effects/Presets/BuiltInPresets.cs`. They are read-only:

- Changing anything after applying a preset marks it **(modified)** in the working configuration; the
  factory definition is rebuilt from code every time and is never overwritten.
- *Save As* on the Profiles page stores your edits as a custom profile; *Reset* restores factory values.
- Settings files from earlier builds that referenced the old preset names (Stable Chrome, Neural
  Interference, Edgerunner, Cyberpsychosis, Critical Breakdown) are relabelled to the closest
  official preset on load, keeping the user's actual values. ("Custom" is no longer relabelled: it is now
  the blank creative template.)
- The tier table below predates the Session B merge: MEDIUM+ now also enable the advanced effects and
  episodes through `AdvancedPresetValues` (LOW keeps screen-wide effects and episodes off). The M6 effects
  X13–X22 follow the same rule: LOW enables only the localised ones at ~30 % (Temporal Stutter, Cyberware Feedback,
  Signal Cascade, Frame Dislocation, Digital Afterburn); MEDIUM enables all ten at ~45–50 %; HIGH ~60–70 %;
  CYBERPSYCHO 85–95 % with the largest sizes, counts and displacements.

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

## Creative profiles

Themed, read-only templates beside the four tiers (`Effects/Presets/CreativeProfiles.cs`). Each starts from a
blank experience and enables its own mix; they are not intensity steps.

| Profile | Idea | Instability | Events / episodes | Enabled effects |
|---|---|---|---|---|
| Neural Breakdown | escalation → sudden stabilisation | progressive 15 → 95 over 8 min | events tier 3 with breakdown pacing; episodes | neural pulse, neural intrusion, noise, tearing, RGB, HUD, blocks, signal decay, frame collapse, warning storm |
| Sandevistan Overdrive | high-speed optics | manual 60 | episodes (incl. Sandevistan Overdrive) | Sandevistan (hotkey), temporal echo, ghost frames, RGB, reality desync, shockwave, false window echo, tearing |
| Optical Failure | heavy distortion and desync | manual 75 | events tier 3; episodes | tearing, RGB, reality desync, frame collapse, fragmentation, scanlines, shockwave, recalibration, pixel bleeding |
| Ghost Protocol | quiet afterimages and phantoms | randomised 20–55 | episodes only | ghost frames, temporal echo, false window echo, ghost signals, phantom diagnostics, scanlines, peripheral (pale palette) |
| Blackout Protocol | signal loss, abrupt recovery | randomised 35–85 | events with pacing | signal decay, data rot, blocks, peripheral, scanlines, frame collapse, noise (dark palette) |
| Unstable Chrome | constant fluctuation | randomised 5–95, new target every 10 s | events tier 3; episodes | everything except Sandevistan |
| Custom | blank | manual 25 | off | none |

## Profile management (Profiles page)

- **Load** a profile (confirmation for high-intensity ones and before discarding unsaved built-in edits).
  Loading never starts effects.
- **Save** writes the working settings into the active *custom* profile; **Save As** stores them under a new
  name and makes it active; **New (blank)** starts from the Custom template; **New from current** copies the
  working settings; **Duplicate**, **Rename**, **Delete** (custom only), **Import**, **Export**.
- **Reset** discards unsaved edits: built-ins return to factory values, custom profiles to their saved file.
- **Auto-save** (default on): edits to an active custom profile are written ~0.6 s after you stop editing.
  Built-in profiles are never written.
- **Startup profile**: loaded at launch. Without one, the last session's settings (including unsaved edits)
  are restored. Effects never start automatically.
- Profiles store effect enable states, strengths, frequency, duration and all effect parameters (including
  the Sandevistan card), colours, master intensity/frequency, coverage, instability, events, episodes and
  audio preferences. Timeline data joins them in Milestone 4. Per-application behaviour is not implemented.
- Files: one versioned JSON per custom profile in `%APPDATA%\Cyberpsychosis\profiles` (schema 2; schema 1
  files load with defaults for new fields), written via temp file + atomic rename. Unreadable files are skipped,
  left untouched and listed on the page; non-profile JSON and files over 1 MB are rejected on import; up to 500
  custom profiles. A custom file whose name matches a built-in is renamed to "name (custom)" instead of being hidden.
