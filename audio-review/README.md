# Audio trials — for review (not integrated)

Three original trial sounds for the new CYBERPSYCHOSIS sound library. **Nothing here is used by the app**: the existing
synthesised pack is unchanged, and no previous sound was replaced or deleted. Generate the rest of the library only
after the sonic direction is approved (see `docs/AUDIO_ASSET_MANIFEST.md`).

## Files

| Trial | Manifest ID | Belongs to (visual) | Converted WAV | Level-matched copy | Original |
|---|---|---|---|---|---|
| 1 FRAME COLLAPSE | DC-03 | X4 Frame Collapse, A2 Window Fragmentation | `trial1_frame_collapse.wav` | `level-matched/trial1_frame_collapse_peak-3dB.wav` | `original/trial1_frame_collapse.mp3` |
| 2 NEURAL OVERLOAD | NI-01 | X13 Neural Fracture (heavy), Neural Collapse episodes | `trial2_neural_overload.wav` | `level-matched/trial2_neural_overload_peak-3dB.wav` | `original/trial2_neural_overload.mp3` |
| 3 OPTICAL RECOVERY | RC-01 | Stabilisation, X10 Optical Recalibration, episode end | `trial3_optical_recovery.wav` | `level-matched/trial3_optical_recovery_peak-3dB.wav` | `original/trial3_optical_recovery.mp3` |

Listen to the **level-matched** copies to compare character fairly (the raw outputs differ by ~16 dB in peak level).

ElevenLabs flow (all three nodes, regenerable there): https://elevenlabs.io/app/flows/CuMwzCcnKjyrUuyCJ8g8

## Generation

- Model: **ElevenLabs Sound Effects v3** (`eleven_text_to_sound_v3`), node type `sfx`, one candidate per trial
  (`generations_count` 1), `prompt_influence` 0.6, loop off. Generated 2026-11-22 (UTC 2026-11-23 01:18).
- Credits: estimate 112 for all three; actually charged **19** (6 + 9 + 4) — account usage went from 25 to 44 of
  10,000 (free tier).

| Trial | Requested duration | Prompt |
|---|---|---|
| 1 | 1.8 s | Sharp digital fracture crack, rapid cascade of small metallic electronic fragments clattering, one heavy controlled low thud, abrupt dead stop, short clean decay, non-musical |
| 2 | 2.6 s | Rising electronic tension whine with unstable metallic resonance, irregular tightly gated electrical crackle, powerful distorted collapse, brief decaying feedback ring, non-musical |
| 3 | 1.2 s | Short electronic interference burst, precise mechanical lens calibration clicks, one clean crisp sync click, brief soft decay, non-musical |

Prompts follow the model guide: one sound per prompt, concrete sound words, no visual/cinematic words, no references to
existing works.

## Conversion (honest)

The provider returned **MP3, 128 kbps, 44.1 kHz, stereo**. The originals are kept unchanged in `original/`.
`*.wav` = `ffmpeg -i in.mp3 -af aresample=48000:resampler=soxr:precision=28 -c:a pcm_s24le` → 48 kHz, 24-bit PCM,
stereo. No EQ, trimming, normalisation or other processing. **Converting does not restore fidelity lost to MP3
encoding** — the WAVs only match the delivery format of the manifest. `level-matched/` copies apply gain only
(−0.8 dB, +13.4 dB, +14.9 dB) to a −3 dBFS sample peak.

## Measurements (converted WAVs)

| Trial | Length | Sample peak | Integrated loudness | Onset (leading silence) |
|---|---|---|---|---|
| 1 | 1.76 s | −2.2 dBFS | −19.0 LUFS | ≈ 0.42 s |
| 2 | 2.56 s | −16.4 dBFS | −32.0 LUFS | ≈ 0.15 s |
| 3 | 1.20 s | −17.9 dBFS | −43.0 LUFS | ≈ 0.35 s (main clicks at 0.41 s and 0.49 s) |

## What the spectrograms show (structure only — not a listening judgement)

- **Trial 1:** broadband impact with strong low end at 0.42 s, about eight distinct cascading transients up to 1.1 s,
  fast decay ending ≈ 1.3 s. Structurally close to the brief (fracture → cascade → low impact → quick stop).
- **Trial 2:** sustained buzz with resonant bands around 1–4 kHz at a nearly constant level, ending in a hard cut at
  2.27 s. It does **not** show the requested rising tension or a distinct distorted collapse — likely a miss on the
  brief's arc; a second take or a layered build (rise, interference, collapse as separate generations) may be needed.
- **Trial 3:** faint noise, then two sharp clicks (0.41 s, 0.49 s) and a short decay. The calibration/sync clicks are
  present; the "interference" portion is barely audible. Quiet and minimal.

All three have leading silence that would be trimmed before integration so the sound lands on the visual onset.

**Not verified:** how they actually sound (timbre, fit with the visuals, loudness balance) — that needs your
listening review. I have not listened to them.

## Outcome

Approved by the user on 2026-11-22. The full library was then generated; these three files are the v01 variation
of DC-03, NI-01 and RC-01 in `audio/library/` (see `audio/library/README.md`).
