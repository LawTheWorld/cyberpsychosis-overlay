CYBERPSYCHOSIS — portable Windows build
=======================================

A non-destructive cyberpunk "neural interference" overlay for Windows 10/11 (x64). Every glitch is drawn in
transparent, click-through windows on top of your screen; nothing on your PC is modified.

START
  1. Keep this folder together: Cyberpsychosis.exe needs the "audio" folder next to it for the sound library
     and the adaptive ambient soundtrack.
  2. Double-click Cyberpsychosis.exe. Windows SmartScreen may warn because the build is not code-signed:
     choose "More info" -> "Run anyway" only if you downloaded it from the official GitHub release.
  3. Pick a preset (LOW, MEDIUM, HIGH, CYBERPSYCHO), set the session duration, press START EFFECTS.

STOP
  - STOP EFFECTS button, the tray icon menu, or the emergency stop hotkey Ctrl+Alt+Shift+F12 (works from any app).
  - Pause / resume: Ctrl+Alt+Shift+F10.

SETTINGS
  - Six sections: Dashboard, Effects, Profiles, Studio, Audio, Settings (Ctrl+1 ... Ctrl+6).
  - Simple Mode shows the essentials. Switch to Advanced (bottom of the sidebar) for every effect parameter,
    episode authoring, automation, detailed audio and diagnostics. Switching modes never resets anything.
  - Settings and profiles are saved in %APPDATA%\Cyberpsychosis. Effects never start by themselves.

AUDIO (off by default — AUDIO page)
  - Modes: EFFECTS ONLY, ADAPTIVE AMBIENCE (soundtrack follows the intensity), CUSTOM MUSIC, HYBRID, MUTED.
  - Your own music (MP3, WAV, FLAC, OGG, M4A/AAC, WMA, AIFF) is played from where it is stored: never modified,
    copied or uploaded. In Custom Music or Hybrid mode, Start Effects plays the selected song when audio
    is enabled and the master volume is above zero. Changing visual profiles keeps the song playing.
    The emergency stop silences everything immediately.
  - Music distortion follows the visual events (Sandevistan slows it down, glitches stutter or crush it).

PHOTOSENSITIVITY
  The app contains flickering and glitch visuals. It limits large-area flashes (max 3 per second, opacity caps)
  and offers Reduced motion under Settings, but do not use it if you are sensitive to flashing images.

UNINSTALL
  Delete this folder and %APPDATA%\Cyberpsychosis. If you enabled "Launch at Windows sign-in", turn it off first
  (or delete the "Cyberpsychosis" value under HKCU\Software\Microsoft\Windows\CurrentVersion\Run).

Third-party licenses: THIRD-PARTY-NOTICES.md
