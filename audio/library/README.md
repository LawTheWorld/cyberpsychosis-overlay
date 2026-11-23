# CYBERPSYCHOSIS sound library v1

Original sound effects generated for this project from text descriptions with **ElevenLabs Sound Effects v3**
(`eleven_text_to_sound_v3`, prompt influence 0.6), one generation per variation. Used by the app as the **LIBRARY**
sound pack (Audio Studio → SOUND PACK). The design brief, IDs and mapping are in `docs/AUDIO_ASSET_MANIFEST.md`.

| File | What |
|---|---|
| `*.wav` | Runtime files: 48 kHz, 24-bit PCM; stereo for wide cues, mono for point cues (the app plays them as mono). |
| `pack.json` | Families loaded by the app: cue id, manifest ID, mixer category, loop flag, prompt, variation files. |
| `manifest.json` | Provenance per file: source MP3, ElevenLabs generation id, credits, length, channels, peak target. |
| `spec.json` | The generation spec: prompt, duration, variation count, category per manifest ID. |
| `original/*.mp3` | The provider's files, unchanged (MP3 128 kbps, 44.1 kHz). |

## Generation

- 2026-11-22, ElevenLabs flow `HHXxeR2W0KUFqSBltykS` (45 nodes, one per manifest ID). 139 takes, **778 credits**
  (free tier; account 44 → 822 of 10,000). The three approved trials (19 credits, `audio-review/`) are the v01 of
  DC-03, NI-01 and RC-01.
- Variations: 1–4 per ID (4 is the provider's maximum per run; IDs specified with 6 have 4).

## Processing (honest)

Per file, scripted (Python + ffmpeg): soxr resample to 48 kHz; 20 Hz DC high-pass; leading silence trimmed to the
onset (−40 dB re peak) minus 5 ms; trailing silence trimmed (−60 dB re peak) plus 20 ms; a maximum length for very
short cues (ticks, clicks); 3 ms fade-in and 20–30 ms fade-out; peak normalisation to the manifest's level (−3 dBFS
default, −2 heavy events, −9 quiet/low cues, −12 very low cues, −8 Sandevistan loop, −20/−22 ambience). Loops: no
trim/fades; a 40 ms equal-power crossfade at the seam (MP3 encoder padding breaks the provider's seamless loop).
**Converting from MP3 does not restore fidelity.** No EQ, compression or layering.

## Not wired yet (generated, previewable in the Audio Studio)

SV-04 denied / SV-05 recharged (no cooldown hooks), RC-02 recovery hold, RC-03 re-register, EP-03 perception crush
steps, HD-04 readout glitch (need per-step hooks), AM-02 instability bed, OD-04 scanline hum (silent by design), and
the UI sounds UI-01..05 (files only; not loaded — the control panel has no sound hooks).

## Not verified

Nobody has listened to the whole library in context yet: loudness balance between cues, fit with each visual, and
how the stereo-to-mono fold sounds. The structure was checked only by measurement (length, peak, loop seam).
