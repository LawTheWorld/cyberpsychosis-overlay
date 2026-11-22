# Playback and mixing engineering checklist

## Runtime
- One shared scheduled event clock; map visuals to audio onset with measured latency and adjustable offset if necessary.
- Rate-limit same-category sounds; cap polyphony; deterministic variation for tests but fresh seeds for user sessions.
- Smooth per-category gain ramps; master limiter; short fades on pause/stop; immediate emergency stop.
- Audio device enumeration and hotplug handling without crash. Never force exclusive output access.
- Prefer streaming for long ambience; preload compact transients only as memory permits.
- No blocking file IO or resampling on audio callback; no unbounded per-sample allocations.

## QA
- Automated tests: clip bounds, silence/mute behavior, queued events cancelled, limiter never exceeds target output range, asset missing fallback, persistence and cue mapping, seeded variation, no voice leak.
- Manual: listen on speakers and headphones at low safe volume, single cue then worst-case overlapping episode, device disconnect and reconnect, app pause/resume, game in borderless, CPU/GPU load.
- Measure true peak or sample peak where feasible and document mastering assumptions. Do not invent a LUFS target as universal; validate content and playback level.
- Record any imported third-party asset path/license/provenance and handle files missing after restart.
