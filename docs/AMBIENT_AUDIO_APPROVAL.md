# Ambient soundtrack — approval log

The adaptive ambience plays one of five intensity bands. **Only the project owner approves a track.** A band plays in
sessions only when `audio/ambient/ambient.json` marks it `APPROVED` and its file is present; silence, no feedback or a
passing automated check is never approval. An approved asset is never replaced without the owner's permission.

Statuses: `NOT GENERATED` · `AWAITING REVIEW` · `APPROVED` · `REJECTED` · `NEEDS REVISION`.

Review files live in `audio-review/ambient/candidates/` (git-ignored, kept locally — rejected takes stay there for
comparison). Approved tracks are copied to `audio/ambient/` and bundled with the app.

## Status

| Band | Range | Name | Status | Current candidate | Duration |
|---|---|---|---|---|---|
| 1 | 0–20 % | STABLE SIGNAL | **APPROVED** (2026-11-24, after listening) | `band1_stable_signal_c1` → `audio/ambient/ambient_band1_stable_signal.flac` | 90.0 s generated · 77.0 s loop |
| 2 | >20–40 % | NEURAL INTERFERENCE | **APPROVED** (2026-11-24, standing instruction) | `band2_neural_interference_c1` → `audio/ambient/ambient_band2_neural_interference.flac` | 90.0 s generated · 86.0 s loop |
| 3 | >40–60 % | SIGNAL INSTABILITY | **APPROVED** (2026-11-25, standing instruction) | `band3_signal_instability_c1` → `audio/ambient/ambient_band3_signal_instability.flac` | 90.0 s generated · 84.0 s loop |
| 4 | >60–80 % | CRITICAL NEURAL STATE | **APPROVED** (2026-11-25, standing instruction) | `band4_critical_neural_state_c1` → `audio/ambient/ambient_band4_critical_neural_state.flac` | 90.0 s generated · 83.5 s loop |
| 5 | >80–100 % | CYBERPSYCHO | **APPROVED** (2026-11-25, standing instruction) | `band5_cyberpsycho_c1` → `audio/ambient/ambient_band5_cyberpsycho.flac` | 90.0 s generated · 59.5 s loop |

Bands 1–2 were generated and sent for review one at a time. After band 2 the owner gave a standing approval for the
rest (see below), so bands 3–5 were generated together.

## Shared identity

All five bands are meant as states of one cybernetic system: the same **low D minor drone** centre, the same palette of
analog synth drone, mechanical servo/relay texture, metallic resonance and digital artefacts. Intensity rises through
rhythm, density, distortion and instability — not by making the same track louder.

## Model and cost

- Model: **ElevenLabs Music v2.5** (`eleven_music_v2_5`, node type `music`), instrumental, one take per request
  (`generations_count` 1). The Sound Effects model is not used for these: it targets short one-shots, not minute-long
  evolving beds.
- Cost: 15 credits per second of audio (estimates: 60 s = 900, 90 s = 1,350, 120 s = 1,800). Account: free tier,
  10,000 credits/month. Used for the ambient pack: **6,750** (five 90 s takes, no revisions). Account usage after the
  pack: 7,572 of 10,000 (2,428 left this month — enough for one 90 s replacement take).

## Band 1 — STABLE SIGNAL

### Candidate 1 (`band1_stable_signal_c1`) — APPROVED

- Generated: 2026-11-24 (ElevenLabs flow `AHNCc1sLDhJ4CmUvdnsN`, generation `QZsMxw8Q0FbI5vBuEa9F`), 1,350 credits.
- Settings: `duration_seconds` 90, `lyrics_type` instrumental, `instrumental` true.
- Prompt:
  > Instrumental dark ambient electronic soundscape for long, unobtrusive listening, slow at about 70 BPM with almost no
  > percussion, centered on a low D minor drone. Warm analog synth drone and slow evolving pad swells, faint mechanical
  > servo hum and soft relay clicks deep in the background, a distant metallic resonance with long reverb tails, and
  > sparse, gentle digital crackle and tiny bit-glitch textures. Calm, technological and slightly uneasy. Minimal rhythm:
  > only a soft, muffled sub pulse every few bars. Clean modern production, wide stereo, no melodic hooks, no vocals.
  > Energy stays low and steady from start to end so it loops smoothly.
- Delivered: MP3 192 kbps, 48 kHz stereo, 90.0 s (`band1_stable_signal_c1_original.mp3`, unchanged).
- Measurements (ffmpeg): integrated −16.1 LUFS, loudness range 3.5 LU, sample peak −4.2 dBFS, DC −0.00008, no clipped
  samples. Level per 10 s: −18.3 … −15.7 dB RMS (steady). The provider added a ~2.5 s fade-in and a ~5 s fade-out to
  silence, so the raw file does **not** loop.
- Spectral note: very dark — RMS above 8 kHz is about −68 dB, below 120 Hz about −18 dB (the mix is dominated by the
  low drone). The requested "digital crackle" is therefore subtle at best; judge on headphones whether it is too
  bass-heavy or too featureless for long listening.
- Loop version (`band1_stable_signal_c1_loop.wav`, 48 kHz 24-bit, 77.0 s): body 3.0–84.0 s, the last 4 s crossfaded
  (equal-power) into the first 4 s, gain −3.9 dB → −19.8 LUFS, peak −8.1 dBFS. Seam levels: −18.6 dB (last 1 s) vs
  −18.9 dB (first 1 s). `band1_stable_signal_c1_loop_x2_seam-check.mp3` plays the loop twice so the seam can be heard.
- Converting the MP3 to WAV does not restore detail lost to MP3 encoding.
- SHA-256: full hashes of every review file are listed in `audio-review/ambient/README.md`.

Revision history: c1 generated → **approved by the owner on 2026-11-24** (explicit "Approve Band 1"). The loop version is
bundled (lossless FLAC, decoded PCM bit-identical to the reviewed loop WAV `70472d53…a9fb5`) as
`audio/ambient/ambient_band1_stable_signal.flac`.

## Band 2 — NEURAL INTERFERENCE

### Candidate 1 (`band2_neural_interference_c1`) — APPROVED (standing instruction)

- Generated: 2026-11-24 (flow `AHNCc1sLDhJ4CmUvdnsN`, node `OXWUo1vchBQgQ1VVx9uW`, generation `mwHOZ3QOLcccYL7XO0vw`),
  1,350 credits (estimate matched).
- Settings: `duration_seconds` 90, `lyrics_type` instrumental, `instrumental` true.
- Prompt:
  > Instrumental dark electronic ambient track for long listening, about 80 BPM, built on the same low D minor drone as a
  > calm cybernetic ambience but darker and tenser. A low, slowly pulsing analog synth bass; a soft, muffled sub pulse on
  > every beat that occasionally skips; low mechanical tension from grinding servo hum and ratcheting relay clicks;
  > irregular digital textures — short granular stutters, crisp bit-crushed blips and quiet data chatter moving across
  > the stereo field; a distant metallic resonance with long reverb. Instability grows slowly across the track but stays
  > restrained and never loud. Clean modern production, wide stereo, crisp high-frequency detail over a solid low end,
  > no melodic hooks, no vocals, steady enough to loop.
- Delivered: MP3 192 kbps, 48 kHz stereo, 90.0 s, unchanged in `band2_neural_interference_c1_original.mp3`.
- Measurements: integrated −12.8 LUFS (3.3 LU louder than band 1's raw take), loudness range 1.9 LU (very even —
  heavily compressed by the provider), true peak −0.5 dBTP, sample peak −0.04 dBFS with a single 100 ms window above
  −0.5 dBFS (no sustained clipping), DC −0.0012. No provider fades: full level from the first to the last second.
- Spectral note: more top end than band 1 (RMS above 8 kHz ≈ −51 dB vs −68 dB), still bass-led (below 120 Hz ≈ −14.6 dB
  of −13.2 dB total).
- Loop version (`band2_neural_interference_c1_loop.wav`, 48 kHz 24-bit, 86.0 s): 18 Hz high-pass (DC), last 4 s
  crossfaded (equal-power) into the first 4 s, gain −7.2 dB → −20.1 LUFS, true peak −7.3 dBTP. Seam levels −20.2 dB
  (last 1 s) vs −20.9 dB (first 1 s). Both bands now sit at about −20 LUFS, so the difference between them is content,
  not volume.
- `transition_band1_to_band2_preview.mp3` (38 s): the approved band 1 loop crossfading into this candidate over 6 s with
  the app's equal-power curve — to judge whether they sound like one system.

Revision history: c1 generated and sent for review → **approved by the owner on 2026-11-24** with the instruction
"Approve all of them from now on". Bundled as `audio/ambient/ambient_band2_neural_interference.flac` (lossless, decoded PCM
bit-identical to the loop WAV).

## Standing approval (bands 2–5)

On 2026-11-24 the owner replied to the band 2 review with **"Approve all of them from now on"**. Band 2 and the
candidates for bands 3–5 are therefore marked APPROVED by that explicit instruction — **not after an individual listening
review**. Each take is still measured (loudness, peaks/clipping, DC, fades, loop seam) and any defect is reported below
and to the owner; the owner can reject any band later (set it to REJECTED/NEEDS REVISION and it stops playing).

## Bands 3–5 (generated together after the standing approval)

All three: ElevenLabs Music v2.5, flow `AHNCc1sLDhJ4CmUvdnsN`, `duration_seconds` 90, `lyrics_type` instrumental,
`instrumental` true, one take each, generated 2026-11-25 UTC in one run (estimate 4,050 credits = charged 4,050).
Delivered as MP3 192 kbps, 48 kHz stereo, 90.0 s; originals kept unchanged in `audio-review/ambient/candidates/`.
Loops: 18 Hz high-pass (DC), the last 4 s crossfaded (equal-power) into the first 4 s, gain to the target loudness,
48 kHz 24-bit; bundled as lossless FLAC whose decoded PCM is bit-identical to the loop WAV. Target loudness rises
slightly with intensity (band 1 −19.8, band 2 −20.1, band 3 −19.5, band 4 −19.0, band 5 −18.5 LUFS) so the change between
bands is mostly content.

### Band 3 — SIGNAL INSTABILITY · candidate 1 — APPROVED (standing instruction)

- Generation `YHVigrPJSwQvqPKpnZom` (node `xUVHufwFMetwntHbQK6E`), 1,350 credits.
- Prompt:
  > Instrumental dark industrial electronic track, about 95 BPM, anchored on the same low D minor drone as a calm
  > cybernetic ambience but clearly more unstable. Distorted industrial atmosphere with broken, syncopated electronic
  > rhythms: clipped metallic percussion, stuttering hi-hats that drop out and restart, an unstable pulsing synth bass
  > that wavers slightly in pitch, short cybernetic interference bursts and glitchy granular textures moving across the
  > stereo field. Rhythmic complexity grows across the track. Tense and unsettled but controlled; clean modern production
  > with headroom, wide stereo, no melodic hooks, no vocals, consistent energy so it loops.
- Measurements (raw): −13.1 LUFS, LRA 1.6 LU (very even), true peak +0.1 dBTP, 112 decoded samples within 1 dB of full
  scale (MP3 inter-sample overs; provider-side limiting/clipping cannot be ruled out without listening), DC −0.0004,
  ~1.5 s provider fade-out at the end.
- Loop: body 0.05–88.0 s → 83.95 s, gain −6.4 dB → −19.5 LUFS, true peak −6.1 dBTP; seam −20.9 / −21.9 dB.

### Band 4 — CRITICAL NEURAL STATE · candidate 1 — APPROVED (standing instruction)

- Generation `Tj1DQDQrikeclzWJnZXK` (node `1WhVYvrUlF4kXf9MExay`), 1,350 credits.
- Prompt:
  > Instrumental heavy dark industrial electronic track, about 110 BPM, anchored on the same low D minor drone.
  > Aggressive industrial rhythm: pounding distorted kicks, metallic clanks and hydraulic hits, a gritty overdriven bass
  > pulse, distorted mechanical textures, rising detuned synth tension, unstable signal noise and short glitch bursts.
  > Rising psychological tension, dense and powerful but mixed with headroom; clean modern production, wide stereo, no
  > melodic hooks, no vocals, consistent intensity so it loops.
- Measurements (raw): −13.5 LUFS, LRA 1.3 LU, true peak −0.3 dBTP, 17 samples within 1 dB of full scale, DC −0.00016,
  ~2 s provider fade-out.
- Loop: body 0.05–87.5 s → 83.45 s, gain −5.5 dB → −19.0 LUFS, true peak −5.8 dBTP; seam −19.2 / −19.4 dB.

### Band 5 — CYBERPSYCHO · candidate 1 — APPROVED (standing instruction)

- Generation `0wiByUvhQ1fvVrBIJio3` (node `SCC4IAHZVKXoWFqRXp32`), 1,350 credits.
- Prompt:
  > Instrumental intense industrial electronic track with breakcore influence, about 140 BPM, still anchored on the same
  > low D minor drone but dramatically more chaotic. Corrupted industrial rhythms and broken synthetic percussion that
  > stutter, reverse and fragment; temporal distortion — tape-stop dives, pitch-bending drones and time-stretched smears;
  > heavy distorted bass, screeching digital feedback, harsh bit-crushed noise bursts and unpredictable abrupt transitions
  > between sections. Overwhelming electronic instability with a menacing, unhinged edge, yet mixed cleanly with headroom;
  > wide stereo, no melodic hooks, no vocals, high energy throughout so it loops.
- Measurements (raw): −10.9 LUFS, **LRA 13.3 LU** — the take is structured, not flat: a quieter intro (0–12 s at about
  −24 dB RMS), the full-intensity section 13–76 s (−11 to −18 dB with real dips and surges), then a long fade to silence
  (77–90 s, silent from 88 s). True peak +0.6 dBTP, 305 samples within 1 dB of full scale, DC −0.0008.
- Loop: only the full-intensity section, body 13.0–76.5 s → **59.5 s** (the shortest band), gain −8.1 dB → −18.5 LUFS,
  true peak −7.4 dBTP; seam −22.2 / −23.6 dB. The quiet intro and fade-out are not used.
- Note: at 59.5 s this loop repeats most often of the five; at maximum intensity the visuals and distortion vary on top
  of it, but listen for repetitiveness in long CYBERPSYCHO sessions.

### Pack preview

`ambient_pack_tour_band1-to-5.mp3` (96 s): 24 s of each approved loop, crossfaded 6 s with the app's equal-power curve,
band 1 → 5 — to hear the whole progression and whether the five sound like one system.

Revision history (bands 3–5): c1 generated → approved by the owner's standing instruction of 2026-11-24 ("Approve all of
them from now on"); not individually listened to before bundling.

## Licensing and provenance

- Original compositions generated from text descriptions written for this project. No reference audio, no artist or
  title references, no game, film or anime soundtracks.
- **Distribution caveat:** the account is on ElevenLabs' **free tier**. ElevenLabs' terms for free-tier output (commercial
  use and attribution requirements) must be checked by the owner before these tracks are published in a public release.
  Until then, a GitHub release that bundles them should be prepared as a **draft**.
- User replacements chosen in the Audio Studio (REPLACE…) are local file references only: never copied into the repo,
  bundled, or uploaded.
