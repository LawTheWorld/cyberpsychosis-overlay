# Profile studio and intensity timeline interactions

## Authoring model
Timeline keyframes use explicit `timeSeconds`, `value` in 0..100, `interpolation` (hold, linear, ease-in-out, stepped, glitch). Duration positive; keyframes sorted with deterministic ties. Multiple tracks: master intensity, per-effect strength, enable windows, Sandevistan, episodes, audio cues. Enforce validated maximums and reject invalid/corrupt imports.

## Editing contract
- Click track to add keyframe, drag horizontally to change time and vertically to change value. Provide exact numeric fields and undo/redo.
- Snap to configurable grid; zoom; pan; loop region; duplicate section; copy/paste keyframes.
- Playhead shows effective resolved intensity; preview without changing real desktop unless user explicitly starts overlay preview.
- Example 0s=100, 5s=70, 10s=100: ensure it produces actual engine updates, including frequency/density mapping, not opacity-only changes.
- Clarify precedence: emergency stop > pause > user manual override > active timeline > profile baseline. Expose this in UI.
- Autosave with debounce and atomic versioned JSON. Factory presets remain unchanged; save custom as separate IDs.
- Test looping boundaries, pause/resume clock, profile switching, Alt+Tab, missing effect IDs, default migration, and monotonic timeline time.
