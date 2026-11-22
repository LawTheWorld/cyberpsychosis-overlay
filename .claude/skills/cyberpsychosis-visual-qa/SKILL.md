---
name: cyberpsychosis-visual-qa
description: Plan and perform safe visual and performance QA for CYBERPSYCHOSIS overlay effects, WPF GUI, presets, timeline profiles, Sandevistan, borderless gaming, and audiovisual episodes. Use for rendering reviews, regression checks, or user playtest findings.
---

# CYBERPSYCHOSIS Visual QA

Quality assurance for a real Windows visual-overlay application. Automated tests are necessary but cannot prove the on-screen appearance of a shader.

## Start with evidence
1. Inspect renderer, effect registration, active presets, frame timing, settings migration, and current test baseline.
2. Read [test-matrix.md](references/test-matrix.md) and [review-rubric.md](references/review-rubric.md).
3. Determine which tests are unit/integration versus tests that draw over the user's desktop or capture screenshots.
4. **Ask explicit user permission before running any desktop overlay visual smoke test, screenshot, recording, or screen capture.** Never capture screen content silently.
5. Prefer approved deterministic synthetic test scenes to avoid displaying personal desktop content. Avoid testing over protected/anti-cheat games without checking compatibility.
6. Report observed result versus expected result separately, with reproduction steps, environment, timing, and evidence links/paths only when actually produced.

## Safety and quality gates
- Confirm emergency stop before full-screen effects. No privileged injection, real window modifications, bypasses, hidden capture, or system-setting changes.
- Tests must cover cold launch, return after crash, pause/resume, monitor unplug, DPI change, alt-tab, fullscreen compatibility fallback, 30/60 FPS modes.
- Check distinguishability of LOW, MEDIUM, HIGH, CYBERPSYCHO and custom 100→70→100 timeline changes.
- Evaluate effect authenticity, speed, variation, spatial complexity, density, recoveries, Sandevistan identity, and episode timing.
- Avoid recommending dangerous full-screen flashing; prioritize spatial displacement/geometry and conservative luminance changes.
- Benchmark frame times, memory, and GPU cost where measurable; no guessing game FPS from overlay metrics.

## Reporting
For each issue, record severity, reproduction settings, expected/observed behavior, user-visible impact, likely owning subsystem, evidence, and proposed small fix. Label all unverified claims. Re-run tests after fix, and request approval again for any new capture-intensive test if the original approval scope is unclear.
