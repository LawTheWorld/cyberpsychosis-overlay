# Audio

Off by default, with global settings, conservative volume (20 %), limiter at −1 dBFS. CYBERPSYCHOSIS never changes the
Windows or device volume and never opens a device in exclusive mode.

## Listening review

1. Open Audio, enable audio, select Hybrid, load a local playlist and select a familiar song. Press Start Effects to check session-linked playback, or use Preview Takeover to audition off-session. Start with music at 70%, ambience at 35% and distortion frequency at 60%.
2. Choose Dynamic mixing focus. Select Cinematic and press Preview Takeover. Listen for a smooth fade to the song, then the return of the ambience. The song position should keep advancing.
3. Repeat with Glitch Cut and Total Breakdown. Listen for the short stutter in Glitch Cut and the deeper level changes in Total Breakdown. Check for clicks at the transitions and confirm the saved sliders stay fixed.
4. Use Stop Preview mid-transition. Try Preview Breakdown at 0%, 25% and 100% dominance shift. Switch profiles during playback and check that the song clock advances. Pause and resume the session, then stop it. Advanced settings include an option to keep music playing independently.
5. Under Advanced, preview individual processors. During a visual session, compare low and high frequency at the same strength, then compare strength levels at the same frequency. Report the track time, style and settings for anything too subtle, harsh or abrupt.

## Architecture

| Piece | Where | Role |
|---|---|---|
| DSP + sound pack | `src/Cyberpsychosis.Audio/Dsp.cs`, `SoundBank.cs` | Oscillators, seeded noise, state-variable filters, FM, bit-crushing, saturation, delay, small reverb. 12 cue families × 2–8 variations rendered at start-up on a background thread (~0.5 s, ~10 MB). Mono 48 kHz float, DC-removed, faded, normalised (cues −3 dBFS peak, loops −6, atmosphere −20). |
| Mixer | `Mixer.cs` | Pulled by the device callback; lock-free command queue; up to 24 voices (cap configurable), priority-based stealing, per-category gain, 30 ms master ramp, 80 ms pause fade, soft-knee compressor + tanh ceiling (output never above −1 dBFS), allocation-free. |
| Front end | `AudioEngine.cs` | Settings, quiet mode, category/effect volume, per-cue cooldown, 6 sounds/s per category (bursts dropped, never queued), variation choice (never the same asset twice in a row), ±6 % pitch / level variation, imported-clip resolution, Sandevistan loop handles, atmosphere (session only). |
| Library pack | `SampleLibrary.cs`, `WavReader.cs`, `audio/library/` | The **LIBRARY** pack: 40 families / 135 WAVs (48 kHz, 16/24/32-bit PCM or float, mono or stereo averaged to mono) listed in `pack.json`, loaded at start-up next to the synthesised pack. Missing/broken files are logged and skipped; with no library the app falls back to ORIGINAL. Processing and provenance: `audio/library/README.md`. |
| Cue map | `AudioCueMap.cs` | Per pack (`CueSet`): effect id → cue, Sandevistan/episode/event/recovery/atmosphere cues, and an alias table that maps original-pack ids stored in timeline/episode audio lanes to library cues. Scanlines are deliberately silent. |
| Engine sync | `IAudioEventSink` in `EffectEngine.cs` | Called on the render thread at the exact moment of: effect spawn/preview (with a small stereo spread), episode start/end, director event start, stabilisation/recovery, Sandevistan phase change, timeline audio cue. |
| Device | `App/Services/AudioService.cs` (NAudio.Wasapi 2.2.1, MIT) | Shared-mode WASAPI, 40 ms latency, default render device. Opened only while audio is enabled and a session or preview can sound; released after 10 s idle. Default-device changes and device errors reopen the stream; repeated failures disable output with a status message. |
| Imported clips | `App/Services/AudioLibrary.cs` | User clips (WAV/MP3/FLAC/AIFF/M4A, ≤ 30 s, ≤ 50 MB) copied to `%APPDATA%\Cyberpsychosis\audio` with `index.json` provenance (original path, date, duration, rights confirmation). Decoded once to mono 48 kHz, loud clips turned down to −3 dBFS. Missing/undecodable → the generated sound. Never uploaded. |

Lifecycle: Start → device opens, atmosphere may start; Pause → 80 ms fade, voices frozen, triggers ignored;
Resume → continues; Stop → 40 ms fade; **Emergency stop → the next audio block is silent** (called first, before
the overlay teardown); profile change → player and audio preferences retained.

## Adaptive audio (modes, ambience, music, distortion)

| Piece | Where | Role |
|---|---|---|
| Modes + bus levels | `Core/Model/AudioModeSettings.cs` (global) | EFFECTS ONLY (default, also for migrated profiles) / ADAPTIVE AMBIENCE / CUSTOM MUSIC / HYBRID / MUTED; music, ambience, effect-sound volumes; ducking; episode lift. |
| Mixer buses | `Mixer.cs` | Effects voices × effects gain + music bus + ambience bus (each an `IBusSource` rendered per 2048-frame chunk). Envelope-follower ducking (10 ms attack, 400 ms release, up to −12 dB). A bus at zero gain is not rendered, so a paused song does not advance. Kill silences and resets every bus. |
| Streaming | `Streaming/StreamDeck.cs` | Decoder → background feeder thread → 1 s lock-free ring → audio thread. Load/seek/unload are acknowledged by the audio thread (no stale audio after a seek). |
| Decoding | `App/Services/FileAudioDecoder.cs` | WAV (NAudio), OGG (NVorbis), AIFF, everything else via Media Foundation (MP3, FLAC, AAC/M4A, WMA). Resampled to 48 kHz stereo on the feeder thread. Files opened read-only. |
| Ambience | `Processing/Buses.cs`, `AmbientCatalog.cs` | `AmbientBandSelector` (five bands, hysteresis on the nearest boundary + hold time), `AmbientBandMixer` (equal-power / S-curve / linear crossfades). Only APPROVED tracks in `audio/ambient/ambient.json` (or a user replacement) are played. Intensity = `EffectEngine.LiveIntensity`: the timeline master curve while it drives the master, else the instability level. |
| Distortion | `Processing/MusicProcessor.cs` | Granular time/pitch engine (64 ms Hann grains, sample-exact at 1×, coherent tape slowdown, WSOLA-aligned pitch-preserving stretch, Hermite interpolation), stutter (2.5 ms edge ramps), bitcrush, dropout (4 ms gate smoothing), stereo desync/sweep, saturation + filter sweep (level-compensated), echo. Attack/hold/release envelopes; `RecoverAll` = coordinated temporal recovery. |
| Coordinator | `Processing/AudioCoordinator.cs` | Visual source → processors (defaults + user mappings), priorities, time/pitch single owner, concurrency cap, cooldown, staged episode breakdowns, ambience lift. |
| Music player | `App/Services/MusicPlayer.cs`, `Core/Music/Playlist.cs` | Playlists of file references in `%APPDATA%\Cyberpsychosis\playlists`; shuffle/repeat queue; missing files skipped; music never starts on its own (`ResumeOnStartup` off). |

Lifecycle additions: Pause freezes every bus and recovers distortion; Stop fades the ambience out and recovers
distortion and holds music at its position unless independent playback is enabled; **Emergency stop silences effects, ambience and music in the
next block and unloads the song.** Output device and buffer are machine settings (`Audio.Output`); a chosen
device that disappears falls back to the Windows default.

## Cue map

Pack selection: Audio Studio → SOUND PACK (global; new installs default to LIBRARY, existing installs keep their
value). The library mapping follows the coverage check in `docs/AUDIO_ASSET_MANIFEST.md`; the table below is the
ORIGINAL pack.

| Cue (family) | Variations | Played for |
|---|---|---|
| sandevistan-activate / -loop / -deactivate | 5 / 3 / 4 | Sandevistan phases (hotkey, timeline, preview) |
| glitch-burst | 8 | block corruption, fragmentation, noise, tearing, frame collapse, pixel bleeding |
| neural-interference | 6 | episode onsets (complexity 1–2), peripheral, ghost signals, neural intrusion |
| breakdown | 4 | heavy episode onsets (complexity ≥ 3) |
| cyberware-warning | 6 | HUD corruption, warning storm, phantom diagnostics, director event onsets |
| temporal-desync | 6 | RGB desync, ghost frames, reality desync, temporal echo, false window echo |
| signal-corruption | 5 | signal decay, data rot |
| optical-recovery | 4 | stabilisation, episode end, optical recalibration, timeline recovery |
| electronic-pulse | 6 | border instability, corrupted grid, neural pulse, chromatic shockwave |
| atmosphere | 2 | optional background bed, only during a session |

Every family's recipe is shown in the Audio Studio and in `SoundBank.Recipes`.

## Licensing / provenance

The ORIGINAL pack is synthesised from code in this repository. The LIBRARY pack was generated for this project from
original text descriptions with ElevenLabs Sound Effects v3 (no references to existing works, no third-party
recordings); prompts, generation ids and credits per file are in `audio/library/manifest.json`. Imported clips are the user's responsibility; the app requires an explicit confirmation
that the user has the right to use the recording and stores that with the clip.

## Testing

```powershell
dotnet test tests/Cyberpsychosis.Tests                                  # 380 tests incl. assets, mixer, limiter, engine, sync
src/Cyberpsychosis.App/bin/Debug/net10.0-windows10.0.22621.0/Cyberpsychosis.exe --audio-check audio.txt      # opens the device, streams SILENCE 1.5 s
src/Cyberpsychosis.App/bin/Debug/net10.0-windows10.0.22621.0/Cyberpsychosis.exe --export-sounds .\sounds      # every variation as WAV + levels.csv
```

Automated: every asset finite/DC-free/no clicky ends/headroom/not silent, loops seamless, deterministic,
variations distinct; limiter ≤ −1 dBFS with 24 full-scale voices at 2× gain; voice cap and stealing; kill → next
block silent; pause fade and resume; category mute; allocation-free mixing; cooldowns and rate limits; quiet mode;
imported clip + missing-clip fallback; atmosphere only during sessions; settings round-trip/sanitising; the engine
emits each audio moment (spawn, preview, episode start/end, director event, stabilisation, Sandevistan phases,
timeline cue). GUI self-test: 8 audio checks (no sound is played).

**Not verified by a person yet:** how the sounds actually sound (timbre, loudness balance between families, how
they sit with the visuals), behaviour while a game is running, device hot-plug, Bluetooth latency. Development
measurement only: `--audio-check` passed on the dev machine's Realtek speakers (shared mode, 48 kHz float).
