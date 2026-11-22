---
name: cyberpsychosis-audio
description: Design, generate, mix, integrate, and test original cyberpunk audio for CYBERPSYCHOSIS, including Sandevistan cues, glitch bursts, episode timing, sample imports, loudness control, and .NET/WPF audio engine behavior.
---

# CYBERPSYCHOSIS Audio Design and Integration

Use for original sound creation, cue mapping, audio engine engineering, importing licensed clips, or auditing how audio feels alongside visual effects.

## Workflow
1. Inspect existing audio code and dependencies; assess NAudio or the maintained library already used instead of duplicating engines.
2. Read [sound-palette.md](references/sound-palette.md) and [audio-engine-qa.md](references/audio-engine-qa.md).
3. Build small, distinctive layered sound families, then evaluate them in their **actual visual context**. No generic unprocessed sine-wave beeps as final assets.
4. Sync audio to effect/episode timestamps from one shared monotonic clock; keep audio cues cancellable on pause/stop/emergency stop.
5. Expose functional volume, categories, per-effect cue mapping, variation seeds, preview and import controls in GUI; persist per profile.
6. Test voices, audio device changes, clipping, output latency, CPU/memory, and silent mode. Don't claim quality without listening tests.

## Copyright and privacy
- Create original assets, use properly licensed stock/samples, or let the user **manually import clips they have rights to use**.
- Do not download, extract, redistribute, or package anime/game soundtracks, dialogue, or effects without appropriate authorization. "Inspired by" does not authorize copying the recording.
- User-selected imported files stay local; do not upload or collect them.
- Track audio provenance/license metadata per file.

## Non-negotiables
- Sound off or quiet by default, with master limiter/headroom and independent mute.
- Never unexpectedly change Windows system/device volume.
- Cap concurrent voices, avoid repeated identical hits, and protect against rapid queued sound bursts.
- No forced background ambience, especially in games. Audio should support optional separate categories.
- Restore saved settings without auto-starting effects unless user opted in.

## Deliverable checklist
Describe cue map, source licensing, files, codec/sample rate, integration points, playback tests, and unverified auditory characteristics. Focus on real playable assets and working bindings, not speculative audio quality claims.
