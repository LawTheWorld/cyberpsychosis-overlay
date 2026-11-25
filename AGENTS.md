# CYBERPSYCHOSIS project guidance

- Read CODEX_HANDOFF.md before continuing development. Follow CLAUDE.md, SAFETY.md and the architecture notes. Check the current diff against the handoff before repeating work.
- Stay on the current development branch. Preserve uncommitted changes and leave unrelated Git worktrees alone.
- Keep audio in Settings.Audio, independent of visual profiles. Audio controls call OnAudioChanged(). Keep personal music as local file references and never commit or package it.
- Preserve the independent emergency hotkey, bounded overlay stop and immediate audio silence. Keep all effects within the rendering safety caps.
- Run the relevant tests after changes. Use a scratch CYBERPSYCHOSIS_HOME for app QA and leave the owner's running copy alone.
- Request approval before desktop overlays, screen capture, recording or intrusive release checks. Obtain permission before merging or publishing a public GitHub release.

## Autonomous Development & Approval Policy

This policy applies to every development session in this repository. For assigned work, inspect the current implementation, choose an approach consistent with the architecture, implement it, run the relevant builds and tests, fix regressions, commit completed changes and report the result. Resolve minor ambiguities using project conventions and document consequential defaults.

Proceed independently with routine file reads and edits, XAML changes, refactoring, formatting, documentation, test creation, builds, debugging, log inspection, static analysis and ordinary local Git commits. Restore already-declared dependencies using approved tools. Push to the existing authorized feature branch when the current task requests a push.

Obtain specific authorization for destructive data or history changes, discarding or overwriting unrelated work, force-pushing, merging into main, changing visibility, publishing a public release, transferring private files or credentials, spending money, modifying security controls, or operating outside the authorized workspace. Preserve unrelated branches and worktrees. The desktop testing approvals above still apply.

Investigate blockers, try safe alternatives and continue independent work. Request input only when the remaining decision or permission genuinely requires the owner, explaining the action and its consequence. Respect the active sandbox and approval configuration. For a CLI session in this repository, use `codex --approve-for-me` to keep workspace-write sandboxing and automatic approval review. The desktop managed workspace already uses these protections.
