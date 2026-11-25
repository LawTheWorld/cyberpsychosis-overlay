# Third-party notices

The Windows release of CYBERPSYCHOSIS is a self-contained .NET application. It bundles the following components,
each under its own license:

| Component | Version | License | Project |
|---|---|---|---|
| .NET runtime and WPF (Microsoft) | 10.0 | MIT | https://github.com/dotnet/runtime, https://github.com/dotnet/wpf |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | https://github.com/CommunityToolkit/dotnet |
| NAudio.Core / NAudio.Wasapi | 2.2.1 | MIT | https://github.com/naudio/NAudio |
| NAudio.Vorbis | 1.5.0 | MIT | https://github.com/naudio/Vorbis |
| NVorbis (OGG Vorbis decoder) | 0.10.4 | MIT | https://github.com/NVorbis/NVorbis |
| Vortice.Windows (Direct3D11, DXGI, D3DCompiler, DirectComposition) and SharpGen.Runtime | 3.8.3 | MIT | https://github.com/amerkoleci/Vortice.Windows |
| Windows SDK .NET projection (Microsoft.Windows.SDK.NET) and C#/WinRT runtime (WinRT.Runtime), used for Windows Graphics Capture | 10.0.22621.57 | MIT | https://github.com/microsoft/CsWinRT |

The HLSL shader is compiled at run time with `d3dcompiler_47.dll`, which is part of Windows and is not
redistributed.

## Audio

- **ORIGINAL pack:** synthesised by CYBERPSYCHOSIS's own code at start-up (no samples).
- **LIBRARY pack** (`audio/library`): original sound effects generated for this project from text descriptions with
  ElevenLabs Sound Effects v3 (`eleven_text_to_sound_v3`). No third-party recordings, game, film or anime audio.
  Prompts and generation ids per file are listed in `audio/library/manifest.json` in the source repository.

- The twelve expansion effect recordings were generated with ElevenLabs Sound Effects (`eleven_text_to_sound_v2`).
  Their generation IDs, source hashes and packaged WAV hashes are in `audio/library/approved-effects.json`.
  Attribution: [elevenlabs.io](https://elevenlabs.io). This package assumes attributed, non-commercial use.
  Commercial distribution requires applicable rights covering the recordings at generation time.

- **Adaptive ambient soundtrack** (`audio/ambient`): original instrumental beds generated for this project with
  ElevenLabs Music v2.5 from text descriptions. Only owner-approved tracks are bundled; provenance, prompts and the
  free-tier licensing caveat are in `docs/AMBIENT_AUDIO_APPROVAL.md`.
- **Your own music** is played from where it is stored on your PC and is never bundled, copied or uploaded.

## Fonts

The interface uses fonts that ship with Windows (Bahnschrift, Cascadia Mono, Consolas, Segoe UI). No fonts are
bundled.
