# CYBERPSYCHOSIS — Audio Asset Manifest

Status: **library v1 generated and integrated, 2026-11-22.** The three trials were approved; every ID below was then
generated (139 takes + 3 trials = 142 files) and ships in `audio/library/` as the **LIBRARY** sound pack (see
`audio/library/README.md` for processing, credits and what is not wired yet). The synthesised ORIGINAL pack
(`src/Cyberpsychosis.Audio/SoundBank.cs`) remains selectable in the Audio Studio. Variation counts were capped at 4 per
ID (provider limit per run); IDs marked 6 variations below have 4.

## Sonic direction

One coherent palette instead of 12 unrelated recipes:

- **Material:** engineered cybernetic hardware — servo/relay clicks, magnetic coil thumps, data-bus chatter, optical
  shutters, capacitor whine, controlled electrical discharge. Not 8-bit, not arcade, not laser guns, not pure white noise.
- **Shape:** sharp, deliberate transients; layered micro-detail; short, clean tails. Silence and stabilisation are part
  of the design (recoveries resolve, they do not fade into hiss).
- **Pitch:** no melodic or musical confirmation tones; resonances are inharmonic/metallic. Low end is a *controlled*
  sub impact (felt, not boomy) reserved for heavy events.
- **Families share DNA:** the same "neural carrier" resonance appears in Neural / Episodes / Sandevistan; the same
  "optical shutter" click appears in Optical / Recovery / HUD, so cues read as one system.
- **Originality:** generated from text descriptions (ElevenLabs Sound Effects) or synthesised; never copied from games,
  anime, films or sample libraries. No sound is "inspired by" a specific recording.

## Technical spec

| Item | Value |
|---|---|
| Delivery | WAV, 48 kHz, 24-bit PCM. Stereo for wide/spatial cues (shockwaves, storms, loops), mono for point cues (the mixer pans by on-screen position). |
| Source | ElevenLabs Sound Effects v3 (`eleven_text_to_sound_v3`) returns compressed audio; originals are kept next to the WAV and the conversion is documented. Converting does not add fidelity. |
| Loudness | One-shots peak-normalised to −3 dBFS (heavy events −2 dBFS), loops −8 dBFS, ambience −20 dBFS. The runtime limiter keeps the mix ≤ −1 dBFS regardless. |
| Edits | DC removal, 2–5 ms fade-in, tail fade to −60 dB, no clicks; loops crossfaded seamlessly and checked at the loop point. |
| Variations | Mostly 3–6 per cue; the engine never plays the same variation twice in a row and adds ±6 % pitch/level. |
| Naming | `sfx_<category>_<name>_vNN.wav` (e.g. `sfx_corrupt_frame_collapse_v02.wav`); loops end in `_loop`. |
| Provenance | `audio/manifest.json` per file: prompt, model, generation date, duration, credits, conversion steps. |

Priority: **P1** = heard constantly / core identity (needed for a convincing first release), **P2** = important but
less frequent, **P3** = polish or optional. "Exists" refers to the current synthesised pack; "replace" means the new
library should supersede it.

## 1. Sandevistan

| ID | Filename | Visual | Sonic character | Dur. | Loop | Var. | Pri. | Exists | Replace | Trigger timing | Volume behaviour |
|---|---|---|---|---|---|---|---|---|---|---|---|
| SV-01 | `sfx_sandevistan_engage_vNN.wav` | S1 activation shockwave | Sharp neural "spin-up": capacitor whine rising in under 300 ms, servo lock click, controlled sub thump on the shockwave | 1.0–1.4 s | no | 4 | P1 | yes (`sandevistan-activate`) | yes | Onset = activation pulse start | Sandevistan bus; never ducked |
| SV-02 | `sfx_sandevistan_active_loop.wav` | Engaged phase (slowed effects, afterimages) | Low time-stretched hum with slow granular shimmer and faint heartbeat-like pressure; very little high end | 4–6 s | yes | 3 | P1 | yes (`sandevistan-loop`) | yes | Starts at end of activation, crossfades out on collapse | −8 dBFS loop; ducks other categories −4 dB while engaged |
| SV-03 | `sfx_sandevistan_collapse_vNN.wav` | Fast inward collapse | Reverse-swell into a hard downward snap (relay clunk), short air-pressure release | 0.7–1.0 s | no | 4 | P1 | yes (`sandevistan-deactivate`) | yes | Synced to the snapback | Full |
| SV-04 | `sfx_sandevistan_denied_vNN.wav` | Activation while recharging | Short dry double-click, low "locked" servo — no beep | 0.2–0.3 s | no | 2 | P2 | no | — | On rejected activation (cooldown) | Quiet (−9 dB) |
| SV-05 | `sfx_sandevistan_recharged.wav` | Cooldown ends | Soft capacitor-charged tick | 0.3 s | no | 1 | P3 | no | — | Cooldown end (optional; off by default) | Very quiet |

## 2. Digital Corruption

| ID | Filename | Visual | Sonic character | Dur. | Loop | Var. | Pri. | Exists | Replace | Trigger timing | Volume behaviour |
|---|---|---|---|---|---|---|---|---|---|---|---|
| DC-01 | `sfx_corrupt_tear_vNN.wav` | A4 Data Tearing, C1 RGB Desync (snaps) | Fast ripping data-bus chatter, bright transient, 2–3 micro-stutters | 0.25–0.5 s | no | 6 | P1 | partial (`glitch-burst`) | yes | Spawn | Glitch bus; rate-limited 6/s |
| DC-02 | `sfx_corrupt_blocks_vNN.wav` | C2 Block Corruption, B1 Digital Noise | Crunchy quantised grain bursts, macroblock "clack" | 0.3–0.6 s | no | 6 | P1 | partial (`glitch-burst`) | yes | Spawn | Glitch bus |
| DC-03 | `sfx_corrupt_frame_collapse_vNN.wav` | X4 Frame Collapse, A2 Window Fragmentation | **TRIAL 1.** Sharp digital fracture, cascading mechanical fragments, controlled low impact, abrupt stabilisation | 1.5–2.0 s | no | 4 | P1 | partial (`glitch-burst`) | yes | Spawn (fracture aligned to the fold start) | Glitch bus, full |
| DC-04 | `sfx_corrupt_shatter_vNN.wav` | X16 Reality Shatter | Glassy-electronic crack, fragments scattering outward, implosion "re-seat" thunk | 2.0–2.6 s | no | 3 | P1 | partial (`breakdown`) | yes | Spawn; implosion ≈ 75 % | Heavy: −2 dBFS peak |
| DC-05 | `sfx_corrupt_bleed_vNN.wav` | X5 Pixel Bleeding | Viscous low-passed drip-like data smears, soft ticks | 1.0–1.5 s | no | 4 | P2 | partial (`glitch-burst`) | yes | Spawn | Quiet |
| DC-06 | `sfx_corrupt_rot_vNN.wav` | X7 Data Rot | Slow creeping crackle that thickens then recedes | 2–3 s | no | 3 | P2 | partial (`signal-corruption`) | yes | Spawn | Low |
| DC-07 | `sfx_corrupt_cascade_vNN.wav` | X18 Signal Cascade | Descending staccato of accelerating data hits ending in a crash | 1.4–1.8 s | no | 3 | P1 | partial (`signal-corruption`) | yes | Spawn; crash at ≈ 55 % | Full |
| DC-08 | `sfx_corrupt_dislocate_vNN.wav` | X20 Frame Dislocation | Mechanical frame-joint jolts (metal relay clacks), vertical "slide" scrapes, re-register snap | 1.0–1.4 s | no | 4 | P1 | partial (`glitch-burst`) | yes | Spawn | Full |
| DC-09 | `sfx_corrupt_stutter_vNN.wav` | X15 Temporal Stutter | Stuck-frame repeating ticks (3–5) and a skip "jump" | 0.5–1.0 s | no | 4 | P2 | partial (`temporal-desync`) | yes | Spawn | Normal |

## 3. Neural Interference

| ID | Filename | Visual | Sonic character | Dur. | Loop | Var. | Pri. | Exists | Replace | Trigger timing | Volume behaviour |
|---|---|---|---|---|---|---|---|---|---|---|---|
| NI-01 | `sfx_neural_overload_vNN.wav` | X13 Neural Fracture peak, NEURAL COLLAPSE episodes | **TRIAL 2.** Rising tension, unstable synthetic resonance, tight irregular interference, distorted collapse, brief feedback | 2–3 s | no | 4 | P1 | partial (`neural-interference`) | yes | Spawn / episode peak | Full |
| NI-02 | `sfx_neural_fracture_vNN.wav` | X13 Neural Fracture (impact + spreading cracks) | Electric crack impact then fine crackling propagating outward | 1.5–2.0 s | no | 4 | P1 | partial (`glitch-burst`) | yes | Spawn | Full |
| NI-03 | `sfx_neural_intrusion_vNN.wav` | X12 Neural Intrusion | Crawling tendril hum, branching ticks, retract whoosh | 3–5 s | no | 3 | P2 | partial (`neural-interference`) | yes | Spawn | Low |
| NI-04 | `sfx_neural_pulse_vNN.wav` | B5 Red Neural Pulse | Deep soft pressure pulse (felt, not heard) | 1.0–1.5 s | no | 4 | P2 | partial (`electronic-pulse`) | yes | Spawn | Low |
| NI-05 | `sfx_neural_peripheral_vNN.wav` | B8 Peripheral Interference, X9 Ghost Signals | Faint edge-of-hearing static whispers, panned wide | 2–4 s | no | 3 | P3 | partial (`neural-interference`) | yes | Spawn | Very low |
| NI-06 | `sfx_neural_static_storm_vNN.wav` | X19 Neural Static Storm | Wide sweeping static gust with sharp discharge zaps | 2.5–3.5 s | no | 3 | P1 | partial (`neural-interference`) | yes | Spawn | Wide stereo, normal |
| NI-07 | `sfx_neural_afterburn_vNN.wav` | X21 Digital Afterburn | Short bright "burn-in" sizzle that decays into a low ring | 1.0–2.0 s | no | 3 | P3 | partial (`temporal-desync`) | yes | Spawn (first flash) | Quiet |

## 4. Optical Distortion

| ID | Filename | Visual | Sonic character | Dur. | Loop | Var. | Pri. | Exists | Replace | Trigger timing | Volume behaviour |
|---|---|---|---|---|---|---|---|---|---|---|---|
| OD-01 | `sfx_optical_shockwave_vNN.wav` | X2 Chromatic Shockwave | Air-pressure "whomp" with a bright refractive sweep outward | 1.2–1.6 s | no | 4 | P1 | partial (`electronic-pulse`) | yes | Spawn | Wide stereo |
| OD-02 | `sfx_optical_overload_vNN.wav` | X14 Optical Overload | Lens servo strain rising to a saturated hiss, iris snap shut | 1.6–2.0 s | no | 3 | P1 | partial (`electronic-pulse`) | yes | Spawn; snap at ≈ 78 % | Full |
| OD-03 | `sfx_optical_desync_vNN.wav` | X1 Reality Desync, X6 Temporal Echo, X11 False Window Echo, C3 Ghost Frames | Offset doubled clicks drifting apart, slap-back | 0.4–1.0 s | no | 6 | P1 | partial (`temporal-desync`) | yes | Spawn | Normal |
| OD-04 | `sfx_optical_scanline_vNN.wav` | B2 Scanline Disruption | (Deliberately silent today.) Optional very faint roll hum | 2–4 s | no | 2 | P3 | no | — | Spawn (optional) | Very low; off by default |
| OD-05 | `sfx_optical_signal_decay_vNN.wav` | X3 Signal Decay | Filtered signal drowning in stepped dropouts, snap back to clean | 2.5–3.5 s | no | 3 | P2 | partial (`signal-corruption`) | yes | Spawn; snap at ≈ 90 % | Normal |

## 5. Cyberpsychosis Episodes

| ID | Filename | Visual | Sonic character | Dur. | Loop | Var. | Pri. | Exists | Replace | Trigger timing | Volume behaviour |
|---|---|---|---|---|---|---|---|---|---|---|---|
| EP-01 | `sfx_episode_onset_vNN.wav` | Episode start (complexity 1–2) | Neural carrier swelling in, unsettled | 1.0–1.5 s | no | 4 | P1 | yes (`neural-interference`) | yes | Episode start | Normal |
| EP-02 | `sfx_episode_breakdown_vNN.wav` | Episode start (complexity ≥ 3), X22 Perception Collapse, CRITICAL OVERLOAD | Descending resonance, crackling, heavy controlled impact | 2–3 s | no | 4 | P1 | yes (`breakdown`) | yes | Episode start / collapse | Heavy: −2 dBFS |
| EP-03 | `sfx_episode_perception_crush_vNN.wav` | X22 Perception Collapse slab jolts | Stepped hydraulic crushes (one per jolt), muffled interior | 0.3 s ×4–6 | no | 3 | P2 | no | — | Each crush step (needs per-step hook) | Normal |
| EP-04 | `sfx_episode_feedback_vNN.wav` | X17 Cyberware Feedback | Controlled feedback howl rising, clip, hard cut | 2.0–2.4 s | no | 3 | P2 | partial (`cyberware-warning`) | yes | Spawn; cut at ≈ 75 % | Limited high end; never piercing |
| EP-05 | `sfx_event_director_onset_vNN.wav` | Director events (SIGNAL STORM … CRITICAL OVERLOAD) | System alarm cluster without beeps: relay chatter + low warning tone | 0.8–1.2 s | no | 4 | P2 | yes (`cyberware-warning`) | yes | Event start | Normal |

## 6. Recovery

| ID | Filename | Visual | Sonic character | Dur. | Loop | Var. | Pri. | Exists | Replace | Trigger timing | Volume behaviour |
|---|---|---|---|---|---|---|---|---|---|---|---|
| RC-01 | `sfx_recovery_optical_sync_vNN.wav` | Stabilisation, X10 Optical Recalibration, episode end | **TRIAL 3.** Short interference, precise mechanical calibration, clean sync transient, brief decay | 1.0–1.5 s | no | 4 | P1 | yes (`optical-recovery`) | yes | Stabilisation / lock moment | Normal |
| RC-02 | `sfx_recovery_hold_vNN.wav` | Timeline/episode recovery hold | Settling servo whirr, air release, then silence | 1.0–2.0 s | no | 3 | P2 | partial (`optical-recovery`) | yes | Recovery start | Quiet |
| RC-03 | `sfx_recovery_reregister_vNN.wav` | Snap-back of desync/dislocation effects | Tight double-lock click | 0.15–0.3 s | no | 4 | P3 | no | — | Snap moment (needs per-effect hook) | Quiet |

## 7. HUD and Diagnostics

| ID | Filename | Visual | Sonic character | Dur. | Loop | Var. | Pri. | Exists | Replace | Trigger timing | Volume behaviour |
|---|---|---|---|---|---|---|---|---|---|---|---|
| HD-01 | `sfx_hud_panel_boot_vNN.wav` | D1 HUD Corruption, X8 Phantom Diagnostics | Panel power-on: shutter click, data tick stream | 0.6–1.0 s | no | 4 | P2 | partial (`cyberware-warning`) | yes | Spawn | Low |
| HD-02 | `sfx_hud_warning_tag_vNN.wav` | D2 Neural Warning Storm (tags) | Tiny dry mechanical tick, not a beep | 0.05–0.12 s | no | 6 | P2 | partial (`cyberware-warning`) | yes | Per tag pop (rate-limited) | Very low |
| HD-03 | `sfx_hud_border_vNN.wav` | A3 Border Instability, B4 Corrupted Grid | Electric frame buzz, short jitter | 0.5–1.0 s | no | 4 | P3 | partial (`electronic-pulse`) | yes | Spawn | Low |
| HD-04 | `sfx_hud_readout_glitch_vNN.wav` | Corrupted HUD readouts | Garbled data chirp, very short | 0.2–0.4 s | no | 4 | P3 | no | — | Corruption spike (needs hook) | Low |

## 8. Ambient Cyberware

| ID | Filename | Visual | Sonic character | Dur. | Loop | Var. | Pri. | Exists | Replace | Trigger timing | Volume behaviour |
|---|---|---|---|---|---|---|---|---|---|---|---|
| AM-01 | `sfx_ambient_cyberware_loop.wav` | Optional session bed | Barely-there implant hum, slow movement, no rhythm | 8–12 s | yes | 2 | P3 | yes (`atmosphere`) | yes | Session start (opt-in) | −20 dBFS; off by default; never forced in games |
| AM-02 | `sfx_ambient_instability_loop.wav` | Optional bed at instability ≥ 60 | Same bed with unstable interference | 8–12 s | yes | 1 | P3 | no | — | Instability crosses 60 (opt-in) | −22 dBFS |

## 9. Interface Sounds (app GUI — new, opt-in)

The control panel is silent today. If added, these play only for real actions, through the same limiter, off by default.

| ID | Filename | Visual | Sonic character | Dur. | Loop | Var. | Pri. | Exists | Replace | Trigger timing | Volume behaviour |
|---|---|---|---|---|---|---|---|---|---|---|---|
| UI-01 | `sfx_ui_start_effects.wav` | START EFFECTS | Systems-online relay chain, short | 0.6 s | no | 1 | P3 | no | — | Button press | Low |
| UI-02 | `sfx_ui_stop_effects.wav` | STOP / emergency stop (UI) | Clean power-down thunk — **never** delays the stop | 0.4 s | no | 1 | P3 | no | — | After the stop completes | Low |
| UI-03 | `sfx_ui_toggle_vNN.wav` | Toggles, tier buttons | Tiny tactile click | 0.05 s | no | 3 | P3 | no | — | Click | Very low |
| UI-04 | `sfx_ui_preview.wav` | Effect / episode PREVIEW | Short arming click | 0.15 s | no | 1 | P3 | no | — | Press | Low |
| UI-05 | `sfx_ui_error.wav` | Refused action (hotkey taken, import failed) | Dry low double-tick, non-alarming | 0.2 s | no | 1 | P3 | no | — | On error message | Low |

## Coverage check (every registered effect)

C1 → DC-01/OD-03 · C2 → DC-02 · A2 → DC-03 · C3 → OD-03 · D1 → HD-01 · A3 → HD-03 · D2 → HD-02 · B1 → DC-02 · A4 → DC-01 ·
B2 → OD-04 (silent by default) · B4 → HD-03 · B5 → NI-04 · B8 → NI-05 · S1 → SV-01/02/03 · X1 → OD-03 · X2 → OD-01 ·
X3 → OD-05 · X4 → DC-03 · X5 → DC-05 · X6 → OD-03 · X7 → DC-06 · X8 → HD-01 · X9 → NI-05 · X10 → RC-01 · X11 → OD-03 ·
X12 → NI-03 · X13 → NI-02 (+ NI-01 at heavy strength) · X14 → OD-02 · X15 → DC-09 · X16 → DC-04 · X17 → EP-04 ·
X18 → DC-07 · X19 → NI-06 · X20 → DC-08 · X21 → NI-07 · X22 → EP-02/EP-03. Episodes, director events, recovery holds,
Sandevistan phases and timeline/episode audio-cue lanes are covered by SV, EP and RC entries.

**Totals:** 45 sound IDs (an earlier count of 49 was wrong), 142 generated files. Integration work required beyond
importing files: a cue map from effect → new IDs (replacing the 12-family map), per-step hooks for EP-03/RC-03/HD-04,
loop crossfades for SV-02/AM-01, and per-category loudness review in context.

## Generation cost (actual)

Free tier, 10,000 credits / month. `estimate_only` over-estimated about 6×; actual charges were 2–5 credits per short
one-shot, 6–17 for 2–5 s sounds and 33 per 10 s loop. Trials 19 credits + library 778 credits = 797 (account 25 → 822).
The free plan starts about 12 generations per minute, so production ran in 13 batches.

## Trial sounds (approved; each is v01 of its ID in the library)

See `audio-review/README.md` for files, prompts, model, credits and conversion notes.

| Trial | Manifest ID | For | File |
|---|---|---|---|
| 1 FRAME COLLAPSE | DC-03 | X4 Frame Collapse, A2 Window Fragmentation | `audio-review/trial1_frame_collapse.*` |
| 2 NEURAL OVERLOAD | NI-01 | X13 Neural Fracture (heavy), Neural Collapse episodes | `audio-review/trial2_neural_overload.*` |
| 3 OPTICAL RECOVERY | RC-01 | stabilisation, X10 Optical Recalibration, episode end | `audio-review/trial3_optical_recovery.*` |
