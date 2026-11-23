# Episode Studio (custom audiovisual episodes)

An episode is a short, coordinated sequence of effects followed by a calm recovery. Six episodes are built in
(`Effects/Episodes/EpisodeLibrary.cs`); the **Episode Studio** page lets you author your own. Custom episodes are
stored in the settings file (`customEpisodes`), shared by every profile, and can be exported/imported as JSON.

## Tracks (lanes)

| Lane | Type | Effect when the episode runs |
|---|---|---|
| Effect cue (one lane per effect) | events | Spawns that effect at the event's exact time through the engine's stage path (flash guard, large-area cap, instance budget). Per event: **duration** (0 = the effect's own setting), **strength** 10–150 %, **count** 1–6 (±1 per run above 1), **chance** 0–100 %, **jitter** 0–2 s, **every display**, optional **alternative** effect (one of the two is picked per run). |
| Master intensity | keyframes 0–100 % | Scales every cue's strength at the moment it fires. Same transitions as the Timeline Studio (Instant, Linear, Smooth, Exponential, Stepped, Glitch). E.g. 100 → 70 → 100 → 40 → 100 at exact times. Without keyframes the cue strengths apply as set. |
| Effect automation (per effect) | keyframes 0–100 % | Additionally scales that effect's cues (0 % mutes them). |
| Sandevistan | events | Engages the Sandevistan (cooldown applies; skipped if cooling down or engaged). Duration = engaged time. |
| Audio cues | events | Plays a cue through the audio engine (only audible when audio is enabled). |
| Recovery | events + duration | Stabilises everything the episode spawned and skips its effect cues during the hold. |

Strength actually used = cue strength × master keyframe × automation × profile episode intensity × ±15 % per run,
then the effect's own strength × master intensity as always. Episode-level automation is sampled when a cue fires;
an instance keeps that strength for its lifetime.

## Properties

Name, **length** (1–120 s), **recovery** (2–60 s, ±20 % per run), **complexity** 1–4 and **minimum instability**
(profiles only schedule episodes within their limits), **weight**, and **include in random scheduling** (off = runs
only from PREVIEW, a Timeline Studio episode event or a manual trigger).

## Playback and scheduling

- **PREVIEW** (Ctrl+P) runs the episode now; it starts the effects session if it is off (an explicit action) and
  resumes a paused one. **STABILISE** ends it immediately; effects keep running. **LOOP PREVIEW** re-runs it after
  each run *and* its recovery (never stacks); it stops when you leave the page.
- Random scheduling: profiles with episodes enabled pick among built-in and scheduled custom episodes by weight.
- Timeline Studio: an *Episodes* event can target any custom episode (listed as "(CUSTOM)").
- Explicitly triggered episodes run even if the profile's random episodes are off. Pause cancels the running
  episode; emergency stop drops every pending cue at once.
- Never two at once: triggering while one runs stabilises the old one first; timeline episode events are skipped
  (and reported) while an episode, a director event or a recovery holds the screen. Editing an episode while it plays
  never re-fires or duplicates cues — the running copy keeps its own plan; the edit applies to the next run.

## Editing

Same canvas as the Timeline Studio: click a lane to add, drag to move, Ctrl/Shift multi-select, Delete, Ctrl+C/V,
Ctrl+D, arrows nudge, Ctrl+Z/Ctrl+Y (100 steps per episode), Ctrl+wheel zoom, snap 0–1 s. **NEW** starts from a
starter template (master 100 → 70 → 100 → 40 → 100, effect cues, a Sandevistan trigger, an audio cue and a recovery),
**BLANK** starts empty, **COPY AS EDITABLE** turns a built-in into an editable copy (the built-in stays unchanged).
Limits: 64 episodes, 32 lanes, 512 items per lane; corrupt or out-of-range data is repaired on load and import.

## Timeline Studio effect cues

Profile timelines gained the same **effect cue** lanes (exact-time spawns with strength, count, chance and
every-display). They respect recovery holds and the stage-path safety limits.

## Not verified yet

Automated tests cover compilation, keyframe scaling, automation, actions, recovery holds, library swaps during
playback, scheduling exclusion, persistence/sanitising, end-to-end engine runs and exact-time timeline cues. The page
was checked in off-screen renders; mouse editing of the episode canvas and a live on-screen preview have not been
watched by a person yet.
