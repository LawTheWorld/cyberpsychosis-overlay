---
name: cyberpsychosis-design
description: Design and refine the CYBERPSYCHOSIS Windows WPF GUI, preset/profile studio, intensity timeline, effect preview, and cyberpunk visual system. Use when changing layouts, typography, colors, interactions, motion, settings, or visual consistency.
---

# CYBERPSYCHOSIS Design System

Use this skill when implementing or reviewing the actual CYBERPSYCHOSIS interface. This is a **native C# WPF application**; do not replace it with a web frontend to satisfy the design brief.

## Working method
1. Inspect existing WPF views, styles, control templates, view models, screenshots (if provided), and actual bindings before proposing changes. Preserve functioning workflows.
2. Read [visual-language.md](references/visual-language.md) for design tokens and component guidance. Read [timeline-interaction.md](references/timeline-interaction.md) for the profile/automation editor.
3. Present 1-2 targeted improvements and implement one coherent slice with real bindings, not decorative mock controls.
4. Check keyboard accessibility, focus states, scaling (100-200% DPI), dark contrast, tooltips, and reduced-motion behavior.
5. Verify builds and tests. A successful build does not prove visual polish: request permission for desktop screenshots/smoke tests, and never claim visual inspection happened if it did not.

## Non-negotiable interaction rules
- Every enabled control has a genuine, testable effect; disabled controls explain why.
- Preserve LOW, MEDIUM, HIGH, CYBERPSYCHO as immutable factory templates; custom profiles and overrides are separately saved.
- Show effective intensity and any profile/timeline automation controlling it. Manual override behavior must be explicit.
- Auto-save last edits safely; distinguish **settings restored** from **effects auto-started** (opt-in only).
- Pause/Stop/Emergency Stop are obvious, consistent, and available even if an editor is open.
- Never obscure actual Windows permissions with deceptive dialogs; all warnings are clearly fictional design elements.
- Never put brightness flashing ahead of spatial glitch fidelity; provide motion and luminance-reduction options.

## Deliverables
For each major UI change: affected screens, control-to-view-model binding map, persistence changes, test evidence, and remaining manual visual review. Keep UI changes isolated from renderer hot files where possible, especially if another Claude session is active.
