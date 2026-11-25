# UI 2.0 — Feature inventory and parity checklist

This is the baseline for the UI 2.0 redesign. Every user-facing feature and control in the current WPF control
panel is listed with its binding, scope and proposed home in UI 2.0. The redesign is complete only when every row
is ticked **and** still works. Nothing may be removed because it complicates the UI. Advanced items move behind
Advanced Mode or into an inspector, but they stay reachable.

## Audit baseline (2026-11-25)

| Item | Verified state |
|---|---|
| Branch / worktree | `feature/v0.11-global-audio` in the main checkout. Other worktrees: `cyberpsychosis-effects` (`feature/advanced-effects-sandevistan`) and `cyberpsychosis-expansion` (`feature/expansion`). Leave them alone. |
| Working tree | Clean apart from an untracked `.agents/` folder (project skills, not ours to commit). Local branch is 1 commit ahead of `origin`. |
| HEAD | `137dba0` "Ship the twelve verified ElevenLabs expansion recordings as default library cues". **Verified:** it adds 12 `audio/library/sfx_*.wav` files (data-rain-burst, edge-leakage, frame-multiplication, ghost-cascade, neural-pulse-rupture, phantom-focus, recursive-window-echo, retinal-scan-failure, signal-inversion, tearing-rift, time-skip, vertical-slice-conveyor), plus `pack.json`, `manifest.json`, `AudioCueMap`, `publish.ps1`, `SoundLibraryTests` and notices. |
| Version | `0.11.0-beta.2` (`Directory.Build.props`) |
| Build | `dotnet build Cyberpsychosis.slnx`: 0 errors, 1 pre-existing warning (WFO0003 in OverlaySmoke). |
| Tests | `dotnet test tests/Cyberpsychosis.Tests`: **705 passed, 0 failed**. This matches the reported history. The 390 executable checks (`--selftest` / `--release-check`) were **not** re-run in this audit. |
| Registered effects | **48** (13 core, 35 advanced, including Sandevistan, Frame Multiplication and the 11 region-signal effects X24–X34). |
| Built-in profiles | 4 official (LOW, MEDIUM, HIGH, CYBERPSYCHO) and 7 creative (Neural Breakdown, Sandevistan Overdrive, Optical Failure, Ghost Protocol, Blackout Protocol, Unstable Chrome, Custom). |
| Director events | 5 (Signal Storm L1, Window Desync L1, Neural Collapse L2, Optical Breakdown L3, Critical Overload L4). |
| Skills | `cyberpsychosis-design` (project) and `frontend-design` are both available. |

### UI 2.0 progress

| Phase | State | Commit |
|---|---|---|
| Inventory | done | `85b1afd` |
| Design system | done | `3923aeb` |
| Navigation shell (six sections, tabs, status bar) | done | `92c96c9` |
| Dashboard | done | `86ab220` |
| Effects library | done | `6219ada` |
| Profiles | done | `d55b1c9` |
| Audio studio | done | `97e0ced` |
| Studio + Settings (eight categories, profile episode scheduling) | done | `64ee65e` |
| Microinteractions, compact sidebar | done | `9f7564a` |
| Docs, version 0.12.0-beta.1 | done | release commit |

### Scope legend

| Code | Meaning | Storage | Change call |
|---|---|---|---|
| **P** | Visual profile | `Settings.Experience.*` | `host.OnExperienceChanged()` (marks the profile modified) |
| **A** | Global audio | `Settings.Audio.*` | `host.OnAudioChanged()`. Never touched by profile operations. |
| **G** | Global machine setting | `Settings.Global.*` | `host.OnGlobalChanged()` |
| **L** | Shared library | `Settings.CustomEpisodes`, playlists and clips on disk | — |
| **R** | Runtime command or read-out | not persisted | — |

Tier: **S** = visible in Simple Mode today, **A** = Advanced Mode only.

---

## 1. Current UI architecture

- **Shell (`MainWindow.xaml`).** Custom chrome. The title bar holds the logo, version, a status pill (LINK
  ACTIVE/IDLE), **■ STOP** (shown while active), the emergency hotkey text and the window buttons. A 236 px left rail
  holds the Advanced Settings toggle, a six-section list and START/STOP EFFECTS, with the overlay state below them.
  Content area: page title and subtitle, a WrapPanel of **sub-page buttons** (Advanced only) and one outer
  `ScrollViewer`. That scroller is disabled for Profiles to avoid nested scrolling.
- **Navigation (`MainViewModel`).** 13 destinations in 6 sections:
  - Dashboard
  - Effects
  - Profiles
  - Studio: Timeline, Episode Studio, Sandevistan, Instability
  - Audio
  - Settings: Settings, Graphics Quality, Performance, Gaming Mode, Displays & Look

  Simple Mode shows the 6 roots. Advanced Mode adds the 7 sub-pages, reached through the sub-page buttons. Ctrl+1…9
  jump to the n-th *visible* destination. `Navigate(key)` to a hidden page **switches Advanced Mode on**.
- **Pages.** DataTemplates in `Views/Pages.xaml` (2016 lines) bound to `PageViewModel` subclasses in `ViewModels/`.
  `PageViewModel.IsAdvanced` / `IsSimple` drive visibility. `OnModeChanged`, `OnNavigatedTo` and `Refresh` are
  called by a 250 ms dispatcher timer for the current page.
- **Theme (`Themes/Theme.xaml`, 61 keys).**
  - Colours `C.*` / `B.*`: Void, Bg, Surface, Line, LineBright, Crimson (+Dim/Deep/Glow), Cyan (+Dim), Text
    (+Muted/Faint), Amber.
  - Fonts `F.Display` / `F.Ui` / `F.Mono`.
  - Text `T.Base`, `PageTitle`, `Section`, `Label`, `Body`, `Mono`, `Readout`.
  - `Panel` and `Panel.Hot` (ChamferBorder).
  - Buttons `Btn`, `Btn.Primary`, `Btn.Cyan`, `Btn.Ghost`, `Btn.Chrome` (+Close).
  - `NavItem`, `Chip`, `Switch`, slider parts, `ComboToggle`, `ListItem`, `ScrollThumb`, `FocusRing`.
  - Page-local styles: `Btn.Engage`, `ChipItem`, `Tile`, `Btn.Preset`. The shell defines `NavListItem`.
- **Custom controls (`Controls/`).**
  - `ChamferBorder`: cut-corner panel.
  - `SliderRow`: label, slider, value, hint.
  - `SegmentMeter`.
  - `HotkeyBox`.
  - `FileDrop`: drag-and-drop command.
  - `AudioColumns`: a two-column panel that stacks below 854 px.
  - `TimelineCanvas`: keyframe and lane editor.
  - Converters.
- **GUI-level verification.** The unit-test project references Core, Effects and Audio only, not the WPF App. GUI
  checks live in `--selftest` (`Services/QaTools.cs`, 121 `Check(...)` calls) and `--render-pages` (off-screen PNGs
  of every page). Today's navigation assertion is "six primary sections, thirteen destinations".

---

## 2. Feature inventory

Each row gives: the feature; the current page › control; the setting or command; the scope; the tier; and the
**proposed UI 2.0 location**. ☐ = parity not yet verified in UI 2.0.

### 2.1 Shell, global commands and safety

| ☐ | Feature | Current › control | Setting / command | Scope | Tier | UI 2.0 location |
|---|---|---|---|---|---|---|
| ☐ | Start / stop effects | Rail › START/STOP EFFECTS; Dashboard › big engage button | `MainViewModel.ToggleSession` / `DashboardViewModel.ToggleSession` → `host.ToggleEffects()` | R | S | Dashboard primary control. Compact Start/Stop in the shell status bar on every page. |
| ☐ | Stop (persistent) | Title bar › ■ STOP (while active) | `StopCommand` → `host.StopEffects()` | R | S | Shell status bar, every page |
| ☐ | Emergency stop | Dashboard › EMERGENCY STOP | `EmergencyStopCommand` → `host.EmergencyStop("dashboard")` (off the UI thread) | R | S | Dashboard, plus a shell status-bar button. **Never hidden.** |
| ☐ | Emergency hotkey read-out | Title bar text | `host.ActiveHotkey` | G | S | Shell status bar |
| ☐ | Emergency hotkey (thread) | — | `GlobalHotkeyService`, own thread | G | — | Unchanged. Not a UI concern. |
| ☐ | Pause / resume | Dashboard › PAUSE/RESUME (+ hotkey hint) | `TogglePauseCommand` → `host.TogglePause()` | R | S | Dashboard. Also the shell status bar while active. |
| ☐ | Session status | Title bar pill LINK ACTIVE/IDLE; rail overlay state | `IsActive`, `StatusText`, `OverlayText` | R | S | Shell status bar: state, profile, timer |
| ☐ | Advanced Settings toggle | Rail › checkbox + mode text | `Global.General.AdvancedMode` (persisted) | G | S | Shell: a Simple/Advanced segmented switch in the header, plus Settings › General |
| ☐ | Page shortcuts | Ctrl+1…9 | `NavigateIndexCommand` | R | S | Ctrl+1…6 = the six sections (stable in both modes) |
| ☐ | Window chrome | Min / max / close, drag, resize | `MainWindow.xaml.cs` | R | S | Unchanged |
| ☐ | Close to tray behaviour | Close button | `Global.General.CloseToTray` | G | S | Unchanged |
| ☐ | Tray menu | Open Control Panel, Start/Stop, Pause, EMERGENCY STOP, Exit | `TrayIconService` | R | — | Unchanged |
| ☐ | High-intensity confirmation | Dialog on applying a high-intensity profile | `BuiltInPresets.IsHighIntensity` + `Dialogs.Confirm` | R | S | Kept on every apply path (Dashboard, Profiles) |
| ☐ | Migration notification | One-time notification after a schema-5 migration | `host.ReportAudioMigration()` | R | — | Unchanged |
| ☐ | Reduced motion of the GUI itself | Logo glitch animation | `MainViewModel.ReducedMotion` → `Global.Safety.ReducedMotion` | G | — | All UI 2.0 microinteractions honour it |

### 2.2 Dashboard (`DashboardViewModel`)

| ☑ | Feature | Current › control | Setting / command | Scope | Tier | UI 2.0 location |
|---|---|---|---|---|---|---|
| ☑ | Cyberpsychosis level read-out | Level number, tier, mode text, segment meter, tier scale | `CurrentLevel*`, `TierText`, `ModeText` | R | S | Dashboard › status hero |
| ☑ | Official preset cards (4) | INTENSITY PRESETS › 4 cards (tier, summary, description, ■ ACTIVE) | `ApplyPresetCommand` → `host.ApplyProfile` | P | S | Dashboard › profile selector strip (official tiers), plus the full list on Profiles |
| ☑ | Quick profile picker (all profiles) | QUICK CONTROLS › PROFILE combo | `SelectedProfileName` → `host.ApplyProfile` (confirms high intensity) | P | S | Dashboard › profile selector (grouped: official / creative / custom) |
| ☑ | Master intensity ("Effect strength") | Slider 0–100 | `Experience.MasterIntensity` | P | S | Dashboard › primary area |
| ☑ | Visual quality | Slider 0–100 | `Global.Performance.VisualQuality` | G | S | Dashboard › primary area. Canonical home: Settings › Performance. |
| ☑ | Master frequency | Slider 0–200 (Advanced) | `Experience.MasterFrequency` | P | A | Dashboard › advanced row. Canonical: Studio › Instability. |
| ☑ | Manual instability level | Slider (Advanced, manual mode only) | `Experience.Instability.Level` | P | A | Dashboard › advanced row |
| ☑ | Audio on/off | "Sound effects" checkbox (**mislabelled:** it switches *all* audio) | `Audio.Enabled` | A | S | Dashboard › audio card, labelled "Audio" |
| ☑ | Master volume | VOLUME slider | `Audio.MasterVolume` | A | S | Dashboard › audio card |
| ☑ | Session duration | Duration chips, custom box, remaining, RESTART TIMER | `SessionDurationViewModel` → `Global.Safety.SessionLimitMinutes`, `host.RestartSessionTimer()` | G | S | Dashboard › secondary area. Canonical: Settings › Session. |
| ☑ | Enabled / total effects | Tile (Advanced) | `EnabledEffects` / `TotalEffects` | R | A | Dashboard › status area (Simple too: a single line) |
| ☑ | Active effect count + names | Tile, readout | `ActiveEffects`, `ActiveEffectNames` | R | A | Dashboard › status area (Simple: count + names) |
| ☑ | Session time, anomalies spawned | Tile, readout | `SessionTime`, `TotalSpawns` | R | A | Dashboard › status area |
| ☑ | Overlay FPS, CPU/frame, quality tier | Tiles | `Fps`, `FrameMs`, `Quality` | R | A | Dashboard › status area (FPS also in Simple) |
| ☑ | System readout | Active profile (modified), overlay status, GPU, safety/session limit, event/pacing, context | `ProfileText`, `OverlayStatus`, `Adapter`, `SessionLimitText`, `EventText`, `PhaseText`, `ContextText` | R | A | Dashboard › status area, Advanced section |
| ☑ | Simple-mode hint | Text pointing to Advanced Settings | — | — | S | Replaced by the shell mode switch and contextual "More in Advanced" links |
| ☑ | **New (requested)** | Audio mode, current song + play/pause/next, Sandevistan status + engage + automatic toggle, audio engine status | Bound to the Audio and Sandevistan pages' own view-models (`Dashboard.Attach`) | A/P/R | S | Dashboard › Audio and Sandevistan cards, Live status |

### 2.3 Effects library (`EffectsViewModel`, `EffectCardViewModel`, `ParameterViewModel`)

| ☐ | Feature | Current › control | Setting / command | Scope | Tier | UI 2.0 location |
|---|---|---|---|---|---|---|
| ☐ | Search | Text box | `Search` (filters `View`) | R | S | Effects › toolbar |
| ☐ | Category filter | Chip list (All plus the 6 `EffectCategory` values, with counts) | `Categories` / `SelectedCategory` | R | S | Effects › category rail using the new 6 groups (see §3.1). The old engine categories are kept as metadata. |
| ☐ | Enabled count | "N OF M ENABLED" | `CountsText` | R | S | Effects › toolbar |
| ☐ | Empty-result message | Text | `EmptyMessage` | R | S | Effects › list |
| ☐ | In-app monitor | 480×270 live render, title, error, LIVE badge | `EffectMonitorService` (`MonitorBitmap`, `MonitorTitle`, `MonitorError`) | R | S | Effects › right-hand detail/preview pane |
| ☐ | Preview display picker | Combo | `PreviewMonitors` / `SelectedPreviewMonitor` → `Global.Display.PreviewMonitor` (via `OnGlobalChanged`) | G | S | Effects › preview pane |
| ☐ | Stop all previews | Button | `StopPreviewCommand` → `host.StopPreview()` | R | S | Effects › toolbar |
| ☐ | Enable all / Disable all / Reset all | Buttons | `EnableAll`, `DisableAll`, `ResetAll` | P | S | Effects › toolbar overflow (Reset all asks for confirmation) |
| ☐ | Effect card ×48 | Code badge, name, category · tags (screen-wide, min instability), description, effective-strength text | `EffectCardViewModel` | P | S | Effects › dense row (name, group, enable, strength, preview) + detail pane |
| ☐ | Enable per effect | Card checkbox | `Experience.Effects[id].Enabled` | P | S | Row toggle |
| ☐ | Basic parameters | `BasicParameters` (slider / choice / colour) | `EffectSettings` values | P | S | Detail pane. Strength is also inline on the row. |
| ☐ | Advanced parameters | "ADVANCED SETTINGS" expander | `AdvancedParameters` | P | S (expander) | Detail pane › Advanced section (Advanced Mode) |
| ☐ | Colour parameters | Swatch, hex box, palette popup | `ParameterViewModel.Hex`, `PickColorCommand` | P | S | Detail pane |
| ☐ | Preview on desktop | ▶ PREVIEW | `PreviewCommand` → `host.Preview(id)` | R | S | Row and detail pane, as **one toggle** (Preview ↔ Stop) |
| ☐ | Stop preview | ■ STOP PREVIEW | `StopPreviewCommand` | R | S | Merged into the toggle above |
| ☐ | Previewing indicator | ● PREVIEWING | `IsPreviewing` | R | S | Row state indicator |
| ☐ | Watch in monitor | ◉ WATCH | `WatchCommand` → in-app monitor only | R | S | Detail pane (selecting a row watches it) |
| ☐ | Reset one effect | RESET | `ResetCommand` | P | S | Detail pane |
| ☐ | Expanded state | Expander | `IsExpanded` | R | S | Detail pane |
| ☐ | Colour language (palettes ×7) | Displays & Look › palette buttons | `DisplaysViewModel.ApplyPaletteCommand`. **Writes every effect's colours in the profile.** | P | A | Effects › toolbar › "Colour palette" menu (it edits the profile, so it belongs with effects, not Settings) |
| — | **New (requested)** | Enabled/Disabled filter, favourites | Favourites need one additive global field (`Global.General.FavoriteEffects`, a list of ids) | G | S | Effects › toolbar filters |

**All 48 effect ids must stay registered and visible.** Parameter counts are listed in §3.1.

### 2.4 Profiles (`ProfilesViewModel`, `ProfileItem`)

| ☐ | Feature | Current › control | Setting / command | Scope | Tier | UI 2.0 location |
|---|---|---|---|---|---|---|
| ☐ | Grouped profile library | Virtualised ListBox grouped Official / Creative / Custom (name, badge, ● ACTIVE, ◆ STARTUP, ▲ HIGH INTENSITY, description, summary, origin) | `View` (grouped `Items`) | P | S | Profiles › three clear sections. Technical summary only in the detail pane. |
| ☐ | Mouse-wheel scroll + scrollbar | ListBox owns scrolling; outer scroller disabled for this page | `MainWindow` style trigger | — | S | Keep a single scroll owner per page (§4) |
| ☐ | Load / apply | LOAD PROFILE | `ApplyCommand` (confirms high intensity and discarding unsaved built-in edits) | P | S | Profiles › selected card › primary "Use profile" |
| ☐ | Active profile state | Name + state text (saved / modified / auto-saving / not saved) | `ActiveName`, `ActiveState` | P | S | Profiles › header card. Also the shell status bar ("modified" dot). |
| ☐ | Save | SAVE (custom only) | `SaveCommand` → `host.SaveActiveProfile()` | P | S | Profiles › active card |
| ☐ | Reset to defaults/saved | RESET | `ResetCommand` → `host.ResetActiveProfile()` | P | S | Profiles › active card |
| ☐ | Auto-save custom profiles | Checkbox | `Global.General.AutoSaveCustomProfiles` | G | S | Profiles › active card |
| ☐ | Name box | Text box (shared by Save As / New / Duplicate / Rename) | `NewName` | R | S | Replaced by name prompts in a dialog per action (same commands) |
| ☐ | Save As | SAVE AS | `SaveAsCommand` → `host.SaveActiveProfileAs` | P | S | Profiles › "Save as new…" |
| ☐ | New blank | NEW (BLANK) | `NewCommand` → `host.NewProfile(name, false)` | P | S | Profiles › **Create Profile** (prominent): "Blank" option |
| ☐ | New from current | NEW FROM CURRENT | `NewFromCurrentCommand` | P | S | Profiles › Create Profile: "From current settings" option |
| ☐ | Duplicate | DUPLICATE | `DuplicateCommand` → `Profiles.Duplicate` | P | S | Profile card menu |
| ☐ | Rename (custom) | RENAME | `RenameCommand` → `Profiles.Rename` + `host.OnProfileRenamed` | P | S | Profile card menu |
| ☐ | Delete (custom) | DELETE (confirm) | `DeleteCommand` → `Profiles.Delete` + `host.OnProfileDeleted` | P | S | Profile card menu |
| ☐ | Import | IMPORT PROFILE… | `ImportCommand` → `Profiles.Import` | P | S | Profiles › header actions |
| ☐ | Export | EXPORT… | `ExportCommand` → `Profiles.Export` | P | S | Profile card menu |
| ☐ | Startup profile | SET/CLEAR STARTUP PROFILE; LAUNCH text | `StartupCommand` → `host.SetStartupProfile`; `Global.General.StartupProfile` | G | S | Profile card menu, plus Settings › General read-out |
| ☐ | Built-in restriction hint | Text | `CustomOnlyHint` | R | S | Disabled menu items with tooltips |
| ☐ | Status / load errors | Text | `Status`, `LoadErrorsText` | R | S | Inline status bar + warning banner |
| ☐ | Profile schema migrations | — | `ProfileManager` schema 4, backups | P | — | Unchanged (no UI change) |
| ☐ | **Audio isolation** | — | `AppSettings.ApplyVisualProfile` never touches `Settings.Audio` | A | — | Must stay true. Tested in GlobalAudioSettingsTests and `--selftest`. |

### 2.5 Studio — Timeline (`TimelineViewModel`, profile-scoped `Experience.Timeline`)

| ☐ | Feature | Current › control | Setting / command | Scope | Tier | UI 2.0 location |
|---|---|---|---|---|---|---|
| ☐ | Transport | ▶ PLAY (Ctrl+Space), ❚❚ PAUSE, ■ STOP, ↺ RESTART | `Play/Pause/Stop/RestartCommand` | R | S | Studio › Timeline tab › transport bar |
| ☐ | Playhead, state, source, last event | Read-outs | `PlayheadText`, `StateText`, `SourceText`, `LastEventText` | R | S | Transport bar |
| ☐ | Effective intensity | Readout + meter | `IntensityText`, `IntensityValue` | R | S | Transport bar |
| ☐ | Add track (type + effect) | Combos + + ADD TRACK | `TrackKinds`, `NewTrackKind`, `EffectOptions`, `NewTrackEffect`, `AddTrackCommand` | P | S | Timeline toolbar |
| ☐ | Remove track | REMOVE TRACK | `RemoveTrackCommand` | P | S | Track header context |
| ☐ | Undo / redo | Buttons, Ctrl+Z / Ctrl+Y | `Undo/RedoCommand` | P | S | Toolbar |
| ☐ | Copy / paste / duplicate / delete | Buttons, Ctrl+C/V/D, Delete | `Copy/Paste/Duplicate/DeleteCommand` | P | S | Toolbar (icon group) |
| ☐ | Zoom − / + / Fit, Ctrl+wheel | Buttons | `ZoomOut/ZoomIn/FitCommand` | R | S | Toolbar |
| ☐ | Snap grid | Combo | `SnapOptions`, `SnapSeconds` | R | S | Toolbar |
| ☐ | Duration | Slider 5–600 s | `Duration` | P | S | Toolbar |
| ☐ | Load example / Clear | Buttons | `LoadExample/ClearCommand` | P | S | Toolbar overflow |
| ☐ | Graphical editor | `TimelineCanvas` (click add, drag, multi-select, ruler seek, arrow nudge, Esc) | `Timeline`, `Revision`, `PixelsPerSecond`, `ScrollSeconds` | P | S | Timeline tab, full width |
| ☐ | Horizontal scroll | ScrollBar | `ScrollSeconds`, `ScrollMaximum`, `VisibleSeconds` | R | S | Under the canvas |
| ☐ | Inspector: time, value, transition, duration, cue strength/count/chance/all displays, target | SliderRows / combos | `Sel*`, `InterpolationModes`, `TargetOptions` | P | S | Contextual inspector panel (shows only fields for the selection) |
| ☐ | Playback: auto-play with effects, loop, speed | Checkbox / slider | `Enabled`, `Loop`, `Speed` | P | S | Timeline tab › playback panel |
| ☐ | Manual override (not saved) | Checkbox | `ManualOverride` | R | S | Playback panel |
| ☐ | Intensity mapping ×6 | Sliders: strength, frequency, coverage, max simultaneous, episode severity, episode probability | `Map*` | P | S | Inspector › "Intensity mapping" (Advanced) |
| ☐ | Precedence note | Text | `PrecedenceText` | R | S | Inspector footnote |

### 2.6 Studio — Episodes (`EpisodeEditorViewModel`, library `Settings.CustomEpisodes`)

| ☐ | Feature | Current › control | Setting / command | Scope | Tier | UI 2.0 location |
|---|---|---|---|---|---|---|
| ☐ | Episode library list | ListBox (name, summary) | `Episodes`, `Selected` | L | A | Studio › Episodes tab › left list |
| ☐ | New (template) / Blank / Duplicate / Delete / Import / Export | Buttons | `New`, `NewBlank`, `Duplicate`, `Delete`, `Import`, `Export` commands | L | A | Episode list header and menu |
| ☐ | Copy a built-in | Combo + COPY AS EDITABLE | `BuiltIns`, `TemplateBuiltIn`, `FromBuiltInCommand` | L | A | "New ▾" menu › from built-in |
| ☐ | Preview / stabilise / loop preview | ▶ PREVIEW (Ctrl+P), ■ STABILISE, LOOP PREVIEW | `Preview`, `StopPreview`, `LoopPreview` | R | A | Episodes tab › transport bar |
| ☐ | Preview state | Text | `PreviewStateText` | R | A | Transport bar |
| ☐ | Name, length, recovery | TextBox + sliders | `EpName`, `EpLength`, `EpRecovery` | L | A | Inspector › Episode |
| ☐ | Scheduling: include, complexity, min instability, weight | Checkbox + sliders | `EpScheduled`, `EpComplexity`, `EpMinInstability`, `EpWeight` | L | A | Inspector › Scheduling |
| ☐ | Lane toolbar | Add/remove lane, undo/redo, copy/paste/duplicate/delete, zoom, fit, snap | matching commands | L | A | Episodes toolbar (same component as Timeline) |
| ☐ | Episode canvas + scroll | `TimelineCanvas`, ScrollBar | `Timeline`, `ScrollSeconds` | L | A | Episodes tab |
| ☐ | Inspector: time, value, transition, duration, strength, count, chance, jitter, all displays, alternative effect, audio cue | Sliders / combos | `Sel*`, `SelAlternative`, `ClearAlternativeCommand`, `AudioCues`, `SelAudio` | L | A | Contextual inspector |
| ☐ | **Profile episode scheduling** | **No GUI today** (pre-existing gap) | `Experience.Episodes.{Enabled, Frequency, Intensity, MaxComplexity, MinRecoverySeconds}` | P | — | **Add:** Studio › Episodes › "This profile" panel. Today only presets set these, and the profile summary shows EPISODES ON/OFF. |

### 2.7 Studio — Sandevistan (`SandevistanViewModel` + `SandevistanAutoViewModel` partial)

| ☐ | Feature | Current › control | Setting / command | Scope | Tier | UI 2.0 location |
|---|---|---|---|---|---|---|
| ☐ | Engage / end now | ◆ ENGAGE, END NOW | `Engage`, `EndNow` → `host.DeactivateSandevistan` | R | A | Studio › Sandevistan tab header. The Dashboard shows status and Engage. |
| ☐ | Preview audio (toggle) | Button ▶ Preview Audio ↔ ■ Stop Preview | `PreviewAudioCommand`, `AudioPreviewLabel` (`PreviewKey == "sv-cue"`) | R | A | Tab header |
| ☐ | Preview visual | PREVIEW VISUAL | `PreviewVisualCommand` | R | A | Tab header |
| ☐ | Phase, time, time-scale, source, level meter | Read-outs | `PhaseText`, `TimeText`, `TimeScaleText`, `SourceText`, `LevelValue` | R | A | Tab header (+ Dashboard status) |
| ☐ | Card warning (effect disabled) | Text | `CardStateText` | R | A | Tab banner |
| ☐ | Timing & look | The Sandevistan effect card (13 parameters) | `Card` (EffectCardViewModel) | P | A | Tab › "Timing & look" panel |
| ☐ | Sandevistan on | Checkbox | the card's `Enabled` | P | A | Tab › Activation |
| ☐ | Automatic activation | Checkbox | `Experience.SandevistanAuto.Enabled` (AutoEnabled) | P | A | Tab › Activation (and the Dashboard read-out) |
| ☐ | Frequency | Combo | `Frequency` | P | A | Tab › Activation |
| ☐ | Auto status | Text | `AutoStatusText` | R | A | Tab › Activation |
| ☐ | Activation mode | Combo + description | `ActivationMode`, `ModeDescription` | P | A | Activation › Advanced |
| ☐ | Min gap / max gap / probability / duration / per session | Sliders | `MinCooldown`, `MaxCooldown`, `Probability`, `AutoDuration`, `MaxPerSession` | P | A | Activation › Advanced |
| ☐ | Allow during episodes / timelines | Checkboxes | `DuringEpisodes`, `DuringTimelines` | P | A | Activation › Advanced |
| ☐ | Custom band weights ×5 | Sliders (Custom frequency only) | `Weight1..5` | P | A | Activation › Advanced |
| ☐ | Test activation | Button | `TestActivationCommand` | R | A | Activation |
| ☐ | Sandevistan hotkey | Enabled, HotkeyBox, APPLY, toggle ends early | `Global.Sandevistan.{HotkeyEnabled, Hotkey, ToggleEndsEarly}` → `host.OnSandevistanSettingsChanged()` | G | A | **Settings › Hotkeys** (with emergency and pause). The tab shows the active hotkey with a link. |

### 2.8 Studio — Instability and director events (`InstabilityViewModel`, profile)

| ☐ | Feature | Current › control | Setting / command | Scope | Tier | UI 2.0 location |
|---|---|---|---|---|---|---|
| ☐ | Operating mode | MANUAL / PROGRESSIVE / RANDOMIZED radio chips | `Instability.Mode` | P | A | Studio › Automation tab |
| ☐ | Manual level + tier | Slider | `Instability.Level` | P | A | Automation |
| ☐ | Progressive start / max / minutes | Sliders | `ProgressiveStart/Max/Minutes` | P | A | Automation |
| ☐ | Random min / max / change interval | Sliders | `RandomMin/Max/ChangeSeconds` | P | A | Automation |
| ☐ | Master frequency, max simultaneous, global cooldown, transition smoothing | Sliders | `MasterFrequency`, `MaxSimultaneousEffects`, `GlobalCooldownSeconds`, `Instability.TransitionSeconds` | P | A | Automation › Scheduling |
| ☐ | Density summary, live level + meter | Read-outs | `Summary`, `LiveText`, `LiveNormalized` | R | A | Automation |
| ☐ | Coordinated events on/off, pacing | Checkboxes | `Events.Enabled`, `Events.Pacing` | P | A | Automation › Director events |
| ☐ | Event frequency / intensity / complexity / coverage | Sliders + allowed-templates text | `Events.Frequency/Intensity/Complexity`, `Coverage` | P | A | Automation › Director events |
| ☐ | Trigger event now ×5 | Template buttons + status | `TriggerEventCommand` → `host.TriggerEvent` | R | A | Automation › Director events |
| ☐ | Live event / pacing | Text | `LiveEventText` | R | A | Automation |

### 2.9 Audio (`AudioViewModel`, `AudioStudioViewModels`, `MusicPlayerViewModel`; all scope **A** except clips/playlists **L**)

| ☐ | Feature | Current › control | Setting / command | Tier | UI 2.0 location |
|---|---|---|---|---|---|
| ☐ | "GLOBAL AUDIO SETTINGS" banner | Header text | — | S | Audio › page header banner (persistent) |
| ☐ | Audio on/off | Checkbox | `Audio.Enabled` | S | Audio › Overview |
| ☐ | Master volume | Slider | `Audio.MasterVolume` | S | Audio › Overview (and Dashboard) |
| ☐ | Output peak meter, status, voices | Meter + text | `PeakValue`, `StatusText`, `VoicesText` | S | Audio › Overview |
| ☐ | Audio mode | Combo + description | `Modes` / `SelectedMode` → `Audio.Mode` | S | Audio › Overview |
| ☐ | Music on / Ambient on | Checkboxes (compose the mode) | `MusicOn`, `AmbientOn` | S | Audio › Overview |
| ☐ | Live music level ("NOW x %") | Text | `LiveMusicLevel` | S | Audio › Music |
| ☐ | Music volume, ambience volume | Sliders | `Mix.MusicVolume`, `Mix.AmbientVolume` | S | Audio › Music / Ambience |
| ☐ | Effect sounds volume (SFX) | Slider (A) | `Mix.EffectsVolume` | A→S | Audio › Overview (the brief asks for an SFX volume; showing it in Simple is visibility only) |
| ☐ | Ducking, episode lift | Sliders (A) | `Mix.Ducking`, `Mix.EpisodeBoostDb` | A | Audio › Advanced › Mixing |
| ☐ | Live intensity + ambient band + profile read-outs | Text + meter | `IntensityText`, `IntensityValue`, `BandText`, `ProfileText` | A | Audio › Ambience |
| ☐ | Distortion on/off, strength, frequency | Checkbox + sliders | `Distortion.Enabled/Strength/Frequency` | S | Audio › Reactive |
| ☐ | Reactive volume on/off, strength | Checkbox + slider (A) | `Reactive.Enabled/Strength` | A→S | Audio › Reactive |
| ☐ | Audio dominance shift | Slider | `Dominance.Shift` (`MixShift`) | S | Audio › Reactive |
| ☐ | Breakdown mixing style (focus) | Combo | `Dominance.Focus` | S | Audio › Takeover |
| ☐ | Takeover on/off | Checkbox (A) | `Takeover.Enabled` | A→S | Audio › Takeover |
| ☐ | Takeover style (Cinematic / Glitch Cut / Total Breakdown) | Combo | `Takeover.Style` | S | Audio › Takeover (three selectable cards) |
| ☐ | Preview takeover / preview breakdown (toggle) | Buttons, labels via `LabelFor` | `PreviewTakeoverCommand`, `PreviewBreakdownCommand` | S | Audio › Takeover (one toggle per style) |
| ☐ | Preview progress / state | Bar + text | `PreviewPercent`, `PreviewState` | S | Audio › shared preview strip |
| ☐ | Status text | Text | `Status` | S | Audio › status line |
| ☐ | Breakdown mix envelopes ×9 + curve | Expander: duck depth, ambient boost, music out/in, ambient out/in, hold, min music, max ambient, recovery curve | `Dominance.*` | A | Audio › Advanced › Takeover envelopes |
| ☐ | Event mixing override | Combo event + focus + "Use global focus" | `MixEvent`, `EventFocus`, `ClearMixOverrideCommand` → `Dominance.Overrides` | A | Audio › Advanced › Takeover envelopes |
| ☐ | Automation settings | Keep music after stop, SV time dilation, trigger on major episodes / top band, require music, distort during style, min level, max lift, fluctuation, SV music/ambient/transition, episode complexity, style processors/fluctuation/pitch, reaction curve, distortion chance, takeover frequency, fade out/spotlight/fade in, style strength, duck attack/release, reaction frequency, duck depth, takeover cooldown | `Player.KeepPlayingAfterSession`, `Sandevistan.*`, `Takeover.*` (+ per-style `For(style)`), `Reactive.*`, `Distortion.Probability` | A | Audio › Advanced, split into **Takeover**, **Reactive volume**, **Sandevistan audio** and **Session** groups |
| ☐ | DSP live / coordinator read-out, RESET LEVELS | Text + button | `DistortionLive`, `CoordinatorText`, `ResetLevelsCommand` | A | Audio › Advanced › Diagnostics |
| ☐ | Category volumes + preview (toggle) | Rows | `Categories` (CategoryRow.Volume, Preview) | A | Audio › Advanced › Effect sounds |
| ☐ | Per-effect volume ×48 | Rows | `EffectVolumes` (Volume, Preview) | A | Audio › Advanced › Effect sounds (searchable, virtualised) |
| ☐ | Sound candidate review | Expander per effect: candidate, approval, choose/replace, preview candidate, approve, use default, sound enabled, frequency, moment | `EffectVolumeRow.*` | A | Effect sounds › row detail |
| ☐ | Custom music player | Playlist name, mode hint, now playing, state, time, seek, ⏮ ▶/❚❚ ■ ⏭, shuffle, repeat | `Music.*` | S | Audio › Music |
| ☐ | Track list + drag-and-drop import | ListBox (number, title, flag MISSING/◆, duration), FileDrop | `Tracks`, `SelectedTrack`, `ImportDroppedCommand` | S | Audio › Music |
| ☐ | Import songs / folder, preview song (toggle), play selected, remove, clear | Buttons | `Import`, `ImportFolder`, `PreviewSong`, `PlaySelected`, `Remove`, `Clear` | S | Audio › Music |
| ☐ | Playlists: new, save as, load, delete | Text box + combo + buttons | `NewPlaylistName`, `SavedPlaylists`, `SelectedPlaylist`, commands | S (L) | Audio › Music › Playlists |
| ☐ | Player error, file-reference notice | Text | `Error` | S | Audio › Music |
| ☐ | Ambient pack read-out | Text | `AmbientPackText` | S | Audio › Ambience |
| ☐ | Ambient bands ×5 | Rows: title, range, soundtrack, duration, live flag, level, loop, preview (toggle), replace…, use bundled | `AmbientBands` (AmbientBandRow) | S/A | Audio › Ambience › Soundtrack library |
| ☐ | Crossfade, hysteresis, hold, transition curve, glitch transitions | Sliders / combo / checkbox (A) | `Ambient.*` | A | Ambience › Advanced |
| ☐ | Music / ambience meters | Text meters | `MusicMeter`, `AmbientMeter` | S | Overview meters |
| ☐ | Ambient distortion amount | Slider | `Distortion.AmbientAmount` | A | Reactive › Advanced |
| ☐ | DSP processors (per kind on/off + preview) | Rows | `Processors` (ProcessorRow) | A | Advanced › DSP processors |
| ☐ | Time dilation mode, slowdown, transition, recovery, max effect time, pitch limit, stutter length/repeats/density, bit depth, downsample, dropout, stereo delay, drive, max simultaneous, event cooldown | Sliders / combo | `Distortion.*` | A | Advanced › DSP processors |
| ☐ | Effect → audio mappings (first, second, reaction) + RESET MAPPINGS | Rows | `Mappings` (MappingRow), `ResetMappingsCommand` | A | Advanced › Mappings |
| ☐ | Output device + refresh + buffer | Combo, button, slider | `Devices`, `SelectedDevice`, `BufferMs` → `Audio.Output` | A | **Settings › Audio devices** (Audio › Advanced links there) |
| ☐ | Engine & sound pack: quiet mode, atmosphere, max voices, cue cooldown, variation, sound pack | Expander (A) | `QuietMode`, `Atmosphere`, `MaxVoices`, `CooldownMs`, `Variation`, `SelectedSoundPack` | A | Advanced › Engine |
| ☐ | Cues list (name, info, recipe, source, preview toggle) | Rows | `Cues` (CueRow) | A | Advanced › Cues |
| ☐ | Imported clips: list, import, preview, delete, library problems | List + buttons | `Clips`, `SelectedClip`, `Import`, `PreviewClip`, `DeleteClip`, `LibraryProblems` (L) | A | Advanced › Your clips |
| ☐ | Simple-mode explanation text | Text | — | S | Replaced by "More in Advanced" links |
| ☐ | **Single preview at a time** | — | `AudioService.PreviewKey` (one active preview) | — | Keep. Every preview button is a toggle. |
| ☐ | **Music continuity on profile change** | — | No player re-init on profile switch | — | Keep. Checked by the existing selftest. |

### 2.10 Settings (current Settings, Graphics, Performance, Gaming, Displays pages)

| ☐ | Feature | Current › control | Setting / command | Scope | Tier | UI 2.0 location |
|---|---|---|---|---|---|---|
| ☐ | Launch at sign-in | Checkbox (HKCU Run) | `host.SetLaunchAtStartup` | G | S | Settings › General |
| ☐ | Close to tray, start minimised, tray notifications | Checkboxes | `Global.General.*` | G | S | Settings › General |
| ☐ | Simple/Advanced mode | Rail checkbox | `Global.General.AdvancedMode` | G | S | Settings › General (+ shell switch) |
| ☐ | Emergency hotkey | Active read-out, HotkeyBox, APPLY, DEFAULT, status | `CandidateHotkey`, `ApplyHotkey`, `RestoreDefaultHotkey` | G | S | Settings › Hotkeys |
| ☐ | Pause hotkey | Same set (A) | `CandidatePauseHotkey`, `ApplyPauseHotkey` | G | A | Settings › Hotkeys (Simple too: it is a safety control) |
| ☐ | Session duration | Duration control | `SessionDurationViewModel` | G | S | Settings › Session |
| ☐ | Reduced motion | Checkbox (Settings and Performance) | `Global.Safety.ReducedMotion` | G | S | Settings › Session & safety (one place) |
| ☐ | Allow screen-wide effects | Checkbox (A) | `Global.Safety.AllowScreenWideEffects` | G | A | Settings › Session & safety (**Simple too**: it is a safety switch) |
| ☐ | Large-area opacity cap, large onsets/second | Sliders (A) | `Global.Safety.MaxLargeAreaOpacity`, `MaxFlashesPerSecond` | G | A | Settings › Session & safety › Advanced |
| ☐ | Always-enforced safety text | Text | — | — | S | Settings › Session & safety |
| ☐ | Displays receiving effects | Monitor list (enable each), REFRESH | `Global.Display.DisabledMonitors` | G | A | Settings › Display |
| ☐ | Window awareness | Checkbox (Displays and Gaming) | `Global.Display.TrackWindows` | G | A | Settings › Display (one place) ✔ |
| ☐ | Graphics tier buttons ×5 | PERFORMANCE / BALANCED / HIGH / ULTRA / CINEMATIC | `SetQualityCommand` | G | A | Settings › Performance |
| ☐ | Visual quality slider + tier + resolved text | Slider | `Global.Performance.VisualQuality` | G | A | Settings › Performance |
| ☐ | Resolved rendering meters ×5, fine layers, live quality | Meters / text | `Meter*`, `FineLayersText`, `LiveQuality` | R | A | Settings › Performance |
| ☐ | Adaptive quality | Checkbox | `Performance.AutoQuality` | G | A | Settings › Performance |
| ☐ | Advanced graphics: override, render scale, AA, shader quality, particle detail, temporal, dither | Expander | `Performance.{AdvancedGraphics, RenderScale, AntiAliasing, ShaderQuality, ParticleDetail, TemporalQuality, Dither}` | G | A | Settings › Performance › Advanced |
| ☐ | FPS presets 30/60/120 + FPS cap slider | Buttons + slider | `Performance.FpsCap` | G | A | Settings › Performance |
| ☐ | Live metrics: FPS, CPU/frame, effective quality, quads, adapter, GPU-usage note | Read-outs | `PerformanceViewModel.*` | R | A | Settings › Performance › Live metrics |
| ☐ | Gaming: status, detection, overlay-paused, APPLY RECOMMENDED | Header | `RulesText`, `DetectionText`, `OverlayText`, `ApplyRecommendedCommand` (writes `Global.Gaming` + `TrackWindows` only) | G | A | Settings › Display › Game mode |
| ☐ | Gaming rules: auto-switch, intensity scale, frequency scale, block screen-wide, override FPS + cap, quiet audio | Checkboxes / sliders | `Global.Gaming.*` | G | A | Settings › Display › Game mode |
| ☐ | Yield to exclusive fullscreen | Checkbox | `Gaming.YieldToExclusiveFullscreen` | G | A | Settings › Display › Game mode |
| ☐ | Export / import settings | Buttons | `ExportSettings`, `ImportSettings` → `host.ExportSettings` / `ImportSettings` | G | A | Settings › Advanced › Data |
| ☐ | Reset all effects / reset everything | Buttons (confirm) | `ResetAllEffects`, `ResetEverything` | P/G | A | Settings › Advanced › Data |
| ☐ | Open data folder + path | Button + text | `OpenDataFolder`, `DataFolder` | G | A | Settings › Advanced › Data |
| ☐ | Legacy profile audio adoption | Combo + USE LEGACY AUDIO | `LegacyAudioNames`, `AdoptAudioCommand` → `host.AdoptLegacyAudio` | A | A | Settings › Advanced › Data |
| ☐ | Migration report | OPEN MIGRATION REPORT | `OpenMigrationReportCommand` | R | A | Settings › Advanced › Data |
| ☐ | Privacy statement | Text | — | — | S | Settings › About |
| ☐ | Diagnostics: copy, log file, recent log | Button + text | `CopyDiagnostics`, `LogFile`, `RecentLog` | R | A | Settings › About |
| — | **New (requested)** | Version, build, licences | `MainViewModel.VersionText`, THIRD-PARTY-NOTICES | R | S | Settings › About |

### 2.11 Keyboard and command-line surface (no UI change, must keep working)

- **Keyboard.**
  - Shell: Ctrl+1…9.
  - Timeline: Ctrl+Space, Ctrl+Z, Ctrl+Y, Ctrl+C, Ctrl+V, Ctrl+D, Delete, arrows (Shift ×10), Esc, Alt-drag
    ignores snap, Ctrl+wheel zooms.
  - Episodes: Ctrl+P and the same edit keys.
  - Custom session duration: Enter applies it.
- **Global hotkeys.** Emergency stop (with fallbacks), pause/resume, Sandevistan.
- **CLI.** `--selftest`, `--render-pages`, `--audio-check`, `--export-sounds`, `--release-check`. These depend on
  `MainViewModel` (`Sections`, `Nav`, `SelectedNav`, `NavigateIndex`) and page view-model types. Update the
  assertions alongside the navigation changes. Never weaken them.

---

## 3. Decisions for the redesign

### 3.1 Effects library groups (UI-only mapping)

The brief asks for six groups that differ from the engine's `EffectCategory` enum. The enum stays unchanged (it is
metadata used by tests and docs). UI 2.0 adds a **display-group mapping** by effect id. Any id the mapping does not
know falls into **Other**, so a future effect can never be hidden. Code and parameter counts are from the live
registry.

| Group | Effects (code · parameters) |
|---|---|
| **Frame Manipulation** (11) | window-fragmentation A2·11, border-instability A3·10, data-tearing A4·11, frame-collapse X4·10, false-window-echo X11·11, frame-dislocation X20·11, frame-multiplication X23·15, recursive-window-echo X24·9, vertical-slice-conveyor X25·9, edge-leakage X31·10, tearing-rift X32·9 |
| **Temporal Distortion** (8) | ghost-frames C3·11, sandevistan S1·13, reality-desync X1·11, temporal-echo X6·12, digital-afterburn X21·10, temporal-stutter X15·11, ghost-cascade X26·9, time-skip X33·9 |
| **Optical Corruption** (7) | rgb-desync C1·11, chromatic-shockwave X2·11, pixel-bleeding X5·11, optical-recalibration X10·10, reality-shatter X16·11, optical-overload X14·11, signal-inversion X28·9 |
| **Neural / HUD** (11) | hud-corruption D1·10, warning-storm D2·10, neural-pulse B5·9, phantom-diagnostics X8·11, neural-intrusion X12·10, neural-fracture X13·11, cyberware-feedback X17·11, perception-collapse X22·10, retinal-scan-failure X27·9, neural-pulse-rupture X30·9, phantom-focus X34·9 |
| **Digital Interference** (11) | block-corruption C2·12, digital-noise B1·11, scanlines B2·11, corrupted-grid B4·10, peripheral B8·10, signal-decay X3·10, data-rot X7·10, ghost-signals X9·11, signal-cascade X18·10, neural-static-storm X19·10, data-rain-burst X29·9 |
| **Other** (0) | fallback for unmapped ids; hidden while empty |

Total 48 = registry count. A test must assert that every registered id appears in exactly one group.

### 3.2 Duplicate controls: one canonical home, optional shortcuts

| Setting | Today | Canonical UI 2.0 home | Shortcut kept |
|---|---|---|---|
| Visual quality | Dashboard, Graphics Quality | Settings › Performance | Dashboard (requested) |
| Session duration | Dashboard, Settings | Settings › Session | Dashboard (requested) |
| Master volume, audio on | Dashboard, Audio | Audio › Overview | Dashboard (requested) |
| Master frequency | Dashboard (A), Instability | Studio › Automation | Dashboard advanced row |
| Reduced motion | Performance, Settings | Settings › Session & safety | — |
| Window tracking | Displays, Gaming | Settings › Display | — |
| Output device | Audio (A) | Settings › Audio devices | Link from Audio › Advanced |
| Sandevistan hotkey | Sandevistan | Settings › Hotkeys | Read-out on Studio › Sandevistan |

Shortcuts bind to the **same** view-model property, so the values cannot drift apart.

### 3.3 Navigation rules

- Six destinations: Dashboard, Effects, Profiles, Studio, Audio, Settings. Sub-areas become in-page **tabs**:
  - Studio: Timeline, Episodes, Sandevistan, Automation
  - Settings: General, Display, Performance, Session, Hotkeys, Audio devices, Advanced, About
  - Audio: sections
- Ctrl+1…6 map to the six sections in both modes.
- Simple Mode hides advanced *tabs and fields*, not destinations. A hidden tab shows a short "Advanced" placeholder
  with a button to switch modes. Navigation never flips the mode silently (today `Navigate()` does).
- Mode selection persists in `Global.General.AdvancedMode`. Switching only changes visibility.
- Essential safety controls are visible in both modes: emergency stop, pause, stop, session duration, emergency and
  pause hotkeys, reduced motion and the screen-wide switch.

### 3.4 Scroll ownership

Each page has exactly one vertical scroll owner. Lists with their own scrolling (profiles, effects, tracks,
per-effect volumes) fill a star-sized row and virtualise. The page shell does not wrap them in a second
`ScrollViewer`. Nested scrollers that must exist forward the mouse wheel to their parent at their scroll limits.

### 3.5 Schema impact

UI 2.0 is a frontend change. The only planned additive setting is `Global.General.FavoriteEffects` (a list of
effect ids, default empty, camelCase JSON) and possibly a remembered Studio/Settings tab. Exposing
`Experience.Episodes` needs no schema change. Profile JSON is unchanged.

### 3.6 Testing approach

The unit-test project cannot host WPF. Planned coverage:

- **Pure logic in unit tests.** The effect-group mapping, the filter predicate (search, group, enabled, favourite),
  the navigation model, and Simple/Advanced visibility sets. Move this logic into WPF-free classes, or add a
  `net10.0-windows` App test project.
- **Live view-model wiring in `--selftest` checks.**
  - Navigation, mode switching without value changes
  - Profile switching keeps every audio value, the playlist, the song and the player object
  - Preview toggles and the single-preview rule
  - Emergency stop
  - Persistence round-trip
- **Layout in `--render-pages`.** Render at several window sizes and DPI scales, then inspect visually. This runs
  off-screen and needs no desktop capture.

---

## 4. Layout and UX issues found in the audit

1. **Effects library.**
   - 48 fixed-width (500 px) cards in a non-virtualised `WrapPanel`, inside the page `ScrollViewer`.
   - A new user must scroll through many tall cards. The monitor (fixed 482×272) pushes the list down.
   - Preview and Stop Preview are separate buttons, not a toggle.
2. **Dashboard.**
   - Fixed 380 px engage column.
   - Preset cards in a one-row `UniformGrid` truncate descriptions at narrow widths.
   - The "Sound effects" label actually switches all audio.
   - Audio mode, song and Sandevistan status are missing.
3. **Navigation.**
   - Sub-pages appear as an unlabelled wrap of buttons under the title.
   - Navigating to a hidden page switches Advanced Mode on.
   - Ctrl+n targets shift between modes.
4. **Profiles.**
   - One shared NAME box drives four different actions.
   - The library card shows a long technical summary line.
   - "Create Profile" is not prominent.
5. **Studio.**
   - Timeline, Episodes, Sandevistan and Instability are separate pages.
   - The Episode Studio has a fixed 260 px library column.
   - Every inspector field is always laid out.
6. **Audio.** The page is very long. In Advanced Mode, about 60 controls sit in a two-column flow with nested
   expanders, and the order mixes Simple and Advanced concerns.
7. **Settings.** Five separate pages. Some pages use `MaxWidth=980` and leave large empty areas on wide windows.
8. **Gap.** Profile episode scheduling (`Experience.Episodes`) has no GUI.
9. **Text.** Almost all labels are uppercase mono, which hurts readability. The brief asks for mixed case and a
   clear type scale.

---

## 5. Parity sign-off (UI 2.0, v0.12.0-beta.1)

Verified with `dotnet test` (720 tests), `--selftest` (416 checks in an isolated data folder) and off-screen
`--render-pages` (every destination in Simple and Advanced Mode, every Audio section, Dashboard and Audio at minimum
size at 100/125/150 %, profile-list wheel scrolling at two widths × three scales). Not verified on screen: hover
states, a live session, real 125–200 % DPI hardware, high contrast.

| Area | Verified by | Result |
|---|---|---|
| All 48 effects listed once, enable + inline strength + preview toggle + all parameters (Advanced) | `EffectLibraryGroupTests` + selftest (cards, groups, filters, favourites, monitor) + render | ☑ |
| 4 presets, 7 creative, custom profiles: use, save, save as, create ×2, duplicate, rename, delete, import, export, load at launch | selftest (existing profile checks drive the same commands) | ☑ |
| Profile switch leaves all audio untouched; song not restarted | selftest release-critical check (unchanged) + dashboard volume isolation check | ☑ |
| Timeline: edit, playback, loop, speed, mapping, persistence | selftest + TimelineTests | ☑ |
| Episodes: library CRUD, preview, scheduling, **profile scheduling (new)** | selftest + EpisodeStudioTests | ☑ |
| Sandevistan: engage, end, previews, auto settings, hotkey | selftest + Sandevistan tests | ☑ |
| Audio: master, mode, player, playlists, ambience, distortion, reactive, takeover ×3, preview toggles (single preview) | selftest + audio tests; sections render | ☑ |
| Session duration, graphics quality, performance, game mode, displays, safety caps, hotkeys, data, diagnostics | selftest (eight Settings categories, embedding) + render | ☑ |
| Emergency stop from Dashboard, status bar, tray, hotkey | same `EmergencyStop` path; selftest + existing tests | ☑ |
| Simple/Advanced: visibility only, persisted, never flipped by navigation, safety controls visible in both | selftest (placeholder, mode toggle keeps settings) | ☑ |
| Layout: small / medium / maximised; 100/125/150 %; one scroll owner per page | render-pages + profile scroll report | ☑ (off-screen) |
