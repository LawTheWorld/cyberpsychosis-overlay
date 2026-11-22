# Visual language and component contract

## Direction
Original *cybernetic diagnostic workstation* rather than a reproduction of copyrighted Cyberpunk game UI. Premium, readable, dark, angular, dense only where data merits it. Use restrained accent lighting, crisp typography and strong information hierarchy.

## Initial token palette (tune after real screenshot review)
- Surface/base `#0B0D12`; surface/raised `#151A22`; surface/hover `#202734`.
- Primary text `#EEF1F5`; secondary `#ADB8C9`; muted `#8190A4`.
- Crimson primary `#EA4B57`; crimson subdued `#8E2E3A`.
- Cyan signal `#59D9E6`; amber caution `#F3B75B`; success `#7BC7A7`.
- Borders `#2C3645`; focus outline `#92E9F0`.
- Never communicate state by hue alone; pair color with text/icons.

## Layout defaults
- 8px baseline spacing grid; typical gaps 8/16/24, large panel 32.
- Navigation rail 200-240 logical px on desktop, collapsible at constrained widths.
- Large primary actions with generous hit targets; group related sliders under a single labelled panel.
- Display numbers using tabular numerals where possible. Pair every slider with editable numeric value, units, and sane step size.
- Avoid excessive blur, glowing around all text, giant all-caps paragraphs, tiny diagnostics for real controls.

## Reusable components
- `EffectCard`: identity, enabled state, current strength, preview, advanced panel, last-played status.
- `PresetCard`: factory/custom indicator, description, automation summary, modified marker.
- `IntensityMeter`: current value and source (manual/profile/timeline/episode).
- `TimelineTrack`: labeled lane, visible keyframes, time ruler, selected keyframe inspector.
- `AudioCueRow`: source (generated/imported), cue, volume, latency, preview/mute.
- `StatusStrip`: renderer FPS, capture consent status, active voices, overlay mode, and emergency-stop hint.

## Motion policy
UI animation 100-250 ms for ordinary transitions, mostly easing rather than gimmicks. Use glitch animations in **previews/content**, not on every UI element. Keyboard interaction stays functional under load. Reduced motion replaces ornamental animations with subtle state changes.

## Accessibility and validation
WCAG-like contrast discipline; no relying on red vs cyan alone. Proper AutomationProperties.Name for controls, logical tab order, clear focus rectangles, screen reader descriptions for the timeline, keyboard commands for add/remove/move keyframes, non-tiny handles, 125/150/200% DPI review. Error messages should state actionable next steps.
