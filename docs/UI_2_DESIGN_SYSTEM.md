# UI 2.0 design system

The WPF resources live in `src/Cyberpsychosis.App/Themes/Theme.xaml`. This page explains how to use them. The
direction is an original *cyberware diagnostic workstation*: deep black and charcoal surfaces, crimson for actions
and danger, muted cyan for live signal and selection, amber for caution and green for healthy states. Colour always
comes with a text or shape cue, never on its own. Corners are cut (`ChamferBorder`), never rounded. Glow is
reserved for the one active thing on screen.

## Tokens

| Purpose | Keys |
|---|---|
| Surfaces, darkest → lightest | `B.Void` · `B.Bg` · `B.Surface` · `B.Surface2` · `B.Surface3` |
| Lines | `B.Line` (dividers, card borders) · `B.LineBright` (control borders) |
| Text | `B.Text` · `B.TextMuted` (labels, body) · `B.TextFaint` (metadata) |
| Action / danger | `B.Crimson` · `B.CrimsonDim` · `B.CrimsonDeep` · `B.OnCrimson` (text on crimson) |
| Signal / selection | `B.Cyan` · `B.CyanDim` · `B.CyanDeep` |
| Caution / healthy | `B.Amber` · `B.AmberDeep` · `B.Success` |
| Focus ring | `B.Focus` (via `FocusRing`) |
| Spacing | 8 px grid (4 px for tight pairs). `S.CardPadding` is 20,18; `S.ControlHeight` is 32; `S.Chamfer` is 10. |

## Typography

| Style | Use |
|---|---|
| `T.PageTitle` / `T.Title` | One per page (shell header) |
| `T.Heading` | Section heading in a card. Mixed case. |
| `T.Subheading` | Group inside a card |
| `T.Section` / `T.Overline` | Small mono technical tag above a heading or read-out. Use sparingly. |
| `T.Label` | Control label |
| `T.Value` | Set or live value (mono, tabular digits) |
| `T.Body` · `T.Caption` | Explanations · secondary notes |
| `T.Meta` | IDs, codes, timestamps, shortcuts |
| `T.Readout` | Large numeric read-out |
| `T.Warning` · `T.Error` · `T.Success` | Status messages. Always state the next step. |
| `T.Icon` | Glyph from `F.Icon` (Segoe Fluent Icons, falling back to MDL2) |

Fonts: `F.Display` is Bahnschrift SemiCondensed (headings), `F.Ui` is Segoe UI Variable (text) and `F.Mono` is
Cascadia Mono (values). Write labels in sentence case. Uppercase is for short tags and the START/STOP control only.

## Components

| Component | Key | Notes |
|---|---|---|
| Card | `Panel` / `Card` | Default container |
| Primary card | `Panel.Hot` | The one card per page that holds the main state or action |
| Raised / inset card | `Card.Raised` · `Card.Inset` | Nested groups · wells, monitors, code |
| Banners | `Banner.Warning` · `Banner.Info` | |
| Buttons | `Btn` (default) · `Btn.Primary` · `Btn.Cyan` · `Btn.Ghost` · `Btn.Danger` · `Btn.Link` · `Btn.Icon` | Danger is only for emergency stop and destructive confirms. Icon buttons need a `ToolTip` and `AutomationProperties.Name`. |
| Audio transport | `Btn.Transport` · `Btn.TransportPrimary` | Round, with icon glyphs |
| Toggle | `CheckBox` (default style `Switch`) | Animated 120 ms knob |
| Chips / segmented | `Chip` (RadioButton) · `Segment` inside a `Segmented` Border | Filters · two-to-four exclusive options |
| Slider row | `c:SliderRow` | Label, slider and an **editable** value with its unit. Enter applies, Esc reverts. The value is clamped and snapped. |
| Search | `Input.Search` (TextBox; `Tag` = placeholder) | |
| Lists | `ListItem` (selectable card) · `RowItem` (dense row) | Virtualise long lists |
| Navigation | `NavRailItem` · `TabItem.Page` | Driven by `MainViewModel.Sections` / `SectionPages` |
| Status | `Badge` (+ `.Crimson` / `.Cyan` / `.Amber`) · `Dot` (+ `.Active` / `.Signal` / `.Warn` / `.Ok`) | Always pair them with text |
| Progress, scrollbars, combo, tooltip, menus, expander | default styles | The expander is used for inspector sections |
| Dialogs | `Services/Dialogs.cs` | `T.Heading` title; `Btn.Danger` for destructive confirms |

## Shell and navigation

- **Rail.** Six sections: Dashboard, Effects, Profiles, Studio, Audio, Settings. Ctrl+1…6 open them in both modes.
  Below the list sit the Simple/Advanced switch (visibility only, persisted) and START/STOP EFFECTS.
- **Header.** Page title and subtitle, then the section's tabs. Returning to a section reopens its last tab.
- **Simple Mode.** Navigation never hides a destination. Advanced-only tabs (Episodes, Automation, Performance, Game
  mode, Displays) carry an `ADV` tag and show an explanation with a "Switch to Advanced Mode" button. Navigation
  never flips the mode by itself.
- **Status bar** (every page): session state, active profile (+ modified), auto-stop or remaining time, overlay
  FPS, global audio state, Pause and Stop (while active) and **Emergency stop**, which is always visible.

## Motion

Ordinary transitions run 100–250 ms with easing. The only ornamental animation is the rare logo glitch, and it is
disabled with reduced motion, as is the status-dot pulse. Glitch visuals belong in previews and content, not on
controls.
