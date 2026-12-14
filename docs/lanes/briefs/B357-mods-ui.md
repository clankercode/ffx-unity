# B357 mods-ui: a nicer Settings › Mods page, and button groups for choices across Settings

Owner request 2026-12-15 00:0x (verbatim intent):
- "for Mods menu, let's spruce that interface up. each of the plugins should have a nice checkbox with collapsible
  settings underneath. if settings open and plugin disabled, show a warning too. all adding/removing/expanding/
  collapsing should be animated to keep things pleasant and smooth."
- "with enum choices, like boss bars > hp visibility ([ show all hp | only with sensor/scan ]), we should use a button
  group / list instead so all of the options are visible. then the selected one is indicated." Other examples to
  move from `< value >` to `[ value1 ] [ value2 ] ...`: on|off, 'lead + row'|peers, the overkill banner theme
  ('crimson radiance', ...), and so on.
- "the enum list to button group is something I want to do elsewhere in the menu too so it's much nicer and users
  can see all the options without toggling through them."

## What is known

- Settings is `Runtime/UI/OptionsPanel.cs`. Rows are made by `Choice(...)` (a `pc-setting` button showing
  `‹ value ›`, a click on the left third steps back) and, since B318, `ChoiceRow(...)` →
  `Runtime/UI/PcMenuChoiceRow.cs`: one button per choice, the chosen one marked, Left/Right/pad/wheel pick the
  neighbour, wraps onto a second line when narrow, no allocation once built, `LayoutReport` self-check
  (`Tests/EditMode/OptionsButtonRowTests.cs`). Styles: `Runtime/UI/Resources/pc-menu.uss` (`pc-choice-*`).
  Only "Game speed" uses it now.
- The Mods page: `OptionsPanel.BuildModsPage` (about line 1684) draws `ModsPage.Rows` (`Runtime/UI/ModsPage.cs`)
  as flat `Choice` rows; `Runtime/Modding/ModRuntime.cs` `PublishPage` (about line 1540) makes one row per mod
  (On/Off/Error, files), an indented "<mod> settings" row that expands to `"    " + label` rows (API 14 declared
  settings: `ModSettingDef` in `Runtime/Modding/ModHudModel.cs`, kinds Bool / Choice / Int, with Choices and
  ChoiceLabels; `FormatModSetting` / `StepModSetting` in ModHost). Every expand or toggle rebuilds the whole page
  (`ModsPage.Version`). Bundled mods with settings: `StreamingAssets/mods/boss-bars` (hp visibility, layout
  lead + row | peers, overkill banner theme, ...), others under `StreamingAssets/mods/`.
- Other lanes touching the same files land soon (B350 menu-chrome: pc-menu.uss; B349: ModRuntime; B356 esc-music
  adds an Audio row). Merge `ffxu-dev` before you start and again before you finish.

## Do

### Slice 1: the Mods page
1. One card per mod: a checkbox (on/off; error state shown on the card with its last error), the mod's name and
   version, a one-line description if `mod.toml` has one, and a disclosure arrow when it has settings. Clicking the
   checkbox toggles the mod; clicking the name/arrow opens or closes its settings under it.
2. Settings open while the mod is off: a warning line in the open panel ("This mod is off; these settings apply when
   it is on."), styled as a warning, appearing/disappearing animated.
3. Animations: expanding/collapsing a panel (height + fade, ~150-200 ms, eased), a card or setting row appearing or
   going away (a mod added/removed by reload, a mod's settings appearing when it starts), the checkbox tick, the
   warning. No full-page rebuild on toggle/expand: update the existing elements in place so nothing jumps and the
   cursor stays put; rebuild only when the set of mods changes, and animate the difference. Respect pausing: the
   animations run on unscaled time while the game is paused under the menu.
4. Keyboard and pad: Up/Down walk cards and open settings rows in order; Confirm on a card toggles it; Right/Left
   (or a second key, e.g. the existing X/expand binding) opens/closes its settings; focus never lands inside a
   closed panel. Mouse wheel scroll keeps working; the focused row stays in view while a panel animates open.

### Slice 2: button groups everywhere they fit (the class)
5. Mod settings: Choice and Bool kinds draw as button groups (`PcMenuChoiceRow`; Bool = [ Off ] [ On ] in that
   order, or the mod's labels). Int stays a stepper (or a slider if it reads better). Long choice lists keep the
   wrap to a second line; never truncate a label.
6. The rest of Settings: move every `Choice(...)` row whose values are a short fixed set (on/off and enums: e.g.
   Pause while minimized, Pyreflies, Foliage, Shadows, Ambient occlusion, Water, Anti-aliasing, Upscaler, Music speed,
   KO'd fighters, AP share, Sensor, Subtitle background, Autosave indicator, ...) to `ChoiceRow`. Keep as steppers
   only rows that are actions ("Open", "Reload"), numbers/sliders, or lists too long to show (say over 6 choices or
   too wide even on two lines at 1280x720); list the ones you kept and why in the report. Command-line overrides,
   greyed (disabled) rows, `visible:` rows and the Look row must keep working exactly as before.
7. Make it the rule: a short note in `docs/lanes/RULES.md` (or the UI section of the docs) that new Settings enums
   use `ChoiceRow`, and in `docs/modding.md` that mod Choice/Bool settings show as button groups.
8. Selected state: clear at a glance in both looks and both themes (fill + text colour, not colour alone); hover and
   the keyboard cursor distinct from "selected"; the change animates (the mark slides or fades, ~120 ms).

## Tests that fail first

- EditMode: the Mods page builds one card per mod with a checkbox; toggle and expand change the elements in place
  (same element instances, no `ModsPage.Version` rebuild); warning shown iff panel open and mod off; navigation
  order with panels open/closed; mod Choice/Bool settings are `PcMenuChoiceRow`s; each migrated Settings row is a
  button row and reads/writes the same setting (a table test over the rows); command-line override still locks;
  `LayoutReport` has no label narrower than its text at 1280x720 and 1920x1080 for every page.
- Keep `OptionsButtonRowTests` and the Modding/Options suites green.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Options|PcMenu|Mods|Modding|BossBars|ButtonRow|Settings"`.
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mods-ui`, developer saves only): pictures of every Settings
  page and the Mods page (cards closed, boss-bars open, a mod off with settings open showing the warning, an error
  mod), at 16:9 1920x1080 and 21:9, both looks; a 60 fps clip of expand, collapse, toggle and a reload that adds a
  mod; keyboard-only and pad walk of the Mods page. Look at every picture and the clip yourself.
- Menu-open cost: the `menu-open` release check stays within its gates; opening Settings and the Mods page adds
  no per-frame allocation once open.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mods-ui tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

`.scratch/mods-ui/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; what changed per slice; the rows migrated and
the ones kept as steppers (why); tests (fail before / pass after); pictures and the clip paths; menu-open numbers; an
owner-check line. Commit it last with `git add -f`.
