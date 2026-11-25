# Ambient soundtrack candidates — for review (not bundled)

Generated candidates for the adaptive ambience. The audio files live in `candidates/` (git-ignored, kept locally; rejected
takes are kept for comparison). Nothing here is used by the app until the owner approves it — see
`docs/AMBIENT_AUDIO_APPROVAL.md` for status, prompts, measurements and licensing.

| File | What it is | SHA-256 |
|---|---|---|
| `candidates/band1_stable_signal_c1_original.mp3` | Provider output, unchanged (MP3 192 kbps, 48 kHz, 90 s) | `91e3292f23c1b4c0bf76794e4e32167c603a71f962e936d69eb78547b6894daf` |
| `candidates/band1_stable_signal_c1_loop.wav` | Seamless loop (48 kHz/24-bit, 77 s, −19.8 LUFS) — APPROVED | `70472d531d6c45003d5b0a1ec776f15ae9828691d61850afb49c23792c9a9fb5` |
| `candidates/band1_stable_signal_c1_loop_x2_seam-check.mp3` | The loop played twice, to hear the loop point | `d29fd76b7a6b866df4cd30be345d6eaac2a0db02a9cb8eec14fe7eeb6a3feec6` |
| `candidates/band2_neural_interference_c1_original.mp3` | Provider output, unchanged (MP3 192 kbps, 48 kHz, 90 s) | `752585c9335aec0db6d918d45ea5b091e59ef7f8f632525c043bef676d8fff89` |
| `candidates/band2_neural_interference_c1_loop.wav` | Seamless loop (48 kHz/24-bit, 86 s, −20.1 LUFS) — APPROVED | `ed9650279136576112cf65e30e36797bc8c7a0610cb77fa758457f9788c37c63` |
| `candidates/band2_neural_interference_c1_loop_x2_seam-check.mp3` | Loop played twice (loop point) | `8fe3233b016a163f0b406ee3dd92e57116975ad80c004fac7e8fba452a8ccac1` |
| `candidates/transition_band1_to_band2_preview.mp3` | Approved band 1 → band 2 candidate, 6 s equal-power crossfade | `66e20bc59cd088e520c3bf3c32fbde719d0e2cfe58a0edfc94b937242bad4c86` |
| `candidates/band3_signal_instability_c1_original.mp3` | Provider output, unchanged | `e8406c42953c3c46ca4dafc149393a989cea815870c64191c119217700acb016` |
| `candidates/band3_signal_instability_c1_loop.wav` | Loop (83.95 s, −19.5 LUFS) — APPROVED | `f4af31c6953e7ee1e8452c8075a9ce9c833cf56442964e93c90b5fd34fc370ff` |
| `candidates/band3_signal_instability_c1_loop_x2_seam-check.mp3` | Loop played twice | `7498232c571cf575dff2b5970cec50438159f305f6e351fe812d5ba5f22e1364` |
| `candidates/band4_critical_neural_state_c1_original.mp3` | Provider output, unchanged | `7798610477225382408b8eb20af2c1ca65e1dfdacb26eb54ccb7c4893c081377` |
| `candidates/band4_critical_neural_state_c1_loop.wav` | Loop (83.45 s, −19.0 LUFS) — APPROVED | `3088367bc273861f2f44c4bb7fc38414b55d6fc0c847ecc91534027798c355cc` |
| `candidates/band4_critical_neural_state_c1_loop_x2_seam-check.mp3` | Loop played twice | `4639b9565d94799fcba81cba09ac3e82676d22bf119e68ced2af00461847ad62` |
| `candidates/band5_cyberpsycho_c1_original.mp3` | Provider output, unchanged | `8c63392a87e44390e61842a320f96f09b3d0f9b633ade65fdaa58da97d8b57ff` |
| `candidates/band5_cyberpsycho_c1_loop.wav` | Loop of the 13.0–76.5 s core (59.5 s, −18.5 LUFS) — APPROVED | `981cc83b80421fa7a3fc2b00b04b21957144782527977abcc3d8aa1309786133` |
| `candidates/band5_cyberpsycho_c1_loop_x2_seam-check.mp3` | Loop played twice | `791218b8010846ab6db19d49fdcdf91e8aba36c7d38f974673a637e2209cb920` |
| `candidates/ambient_pack_tour_band1-to-5.mp3` | 24 s of each band, 6 s app-style crossfades, 1 → 5 | `f2463e4eadaafe8292e3afde3ac1228464524f56e4e4ebb92fa8f73da14c9735` |

Bundled (lossless FLAC, decoded PCM bit-identical to the loop WAVs above):

| File | SHA-256 |
|---|---|
| `audio/ambient/ambient_band1_stable_signal.flac` | `ab55578afed292daa20b703a16ca44fab25e6ae24ccd36e4b35e95e05b9fae09` |
| `audio/ambient/ambient_band2_neural_interference.flac` | `87530200dfd2fa94143def768fc520586ed0c4078681dbb89d03b5b2aa8a4832` |
| `audio/ambient/ambient_band3_signal_instability.flac` | `a87a3b598cd62848a1d2d7f599752138881f512f9842a5d679615b58d6e60e4f` |
| `audio/ambient/ambient_band4_critical_neural_state.flac` | `9550a0d6cbc145942f2127438ef03070581ede2dedbce931dbfb441f2fb6bc6b` |
| `audio/ambient/ambient_band5_cyberpsycho.flac` | `196060c75df5c2f2a5c9ccfd8361b026affc00fae75497e6b6bf57594024d5bc` |

Loop processing (ffmpeg): trim the provider fades (band 5: keep only the 13.0–76.5 s core) → 18 Hz high-pass (bands 2–5)
→ crossfade the last 4 s into the first 4 s (quarter-sine, equal power) → gain to the band's loudness target → 48 kHz
24-bit PCM → lossless FLAC for the app. Per-band trims and gains are in the approval log.
