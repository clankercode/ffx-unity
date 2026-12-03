# Lane B4 `game-ui`: the game's screens in Unity (UI Toolkit)

Read, in order: `docs/lanes/RULES.md` (follow it throughout), `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`
(sections 2a, 8, 9), `docs/porting-godot-to-unity.md`, `docs/superpowers/plans/2026-12-03-phase-b-unity-runtime.md`
(B4), and `unity/FFXUnity/Assets/FFXU/Interop/README.md`. Write in English.

## Goal

Every screen the game shows during play is drawn by FFXU's own UI in Unity, driven by the game's state and sending
the game's inputs: the game stays the authority (its values, its cursor, its callbacks), the UI is ours. The owner
wants FFXU's own UI layer (design 2a), so gd-ffx's views (`upstream/gd-ffx/godot/src`) are **the reference for what
each screen shows and how it talks to the game**, not code to copy line by line: build each screen cleanly in UI
Toolkit, check its behaviour against gd-ffx's.

## Scope

- **Foundation** (`Assets/FFXU/Runtime/UI/`): one runtime `UIDocument` and `PanelSettings` for the game UI (a scale
  mode that keeps the layout right from 1280x720 to 4K and on 16:10), a USS theme (`ffxu.uss`: panels, type scale,
  colours, focus and hover states, a restrained modern look with clear contrast; the game's own font from the player's
  archive where gd-ffx uses it, otherwise an open-licensed font committed with its licence), shared controls (menu list
  with cursor, panel, gauge, number pop). Mouse, touch and keyboard/pad all work on every control from the start
  (design 8.4): hover and click/tap choose and confirm by sending the same game input the pad would.
- **Screens**, each against gd-ffx's view of the same name (`Ui.cs`, `MenuList.cs`, `MessageView.cs`,
  `FieldMenuView.cs`, `BattleHudView.cs`, `BattleMenuView.cs`, `BattleEndView.cs`, `SaveLoadView.cs`, `PauseView.cs`,
  `OptionsPanel.cs`, `BoosterView.cs`, `OpeningView.cs`, `FlashScreens.cs`, `SphereGridView.cs`): messages and
  choices, the field menu and its sub-screens, the battle HUD (HP/MP, turn order, damage numbers), the battle command
  and target menus, the battle's end, save and load, pause, options, boosters, the opening and the Flash screens'
  replacements (using `ffxu_flash_*` and `ffxu_esc_*`), and the classic sphere grid view (the rebuild is a later
  milestone). Text decoded with the game's charset through the library (`ffxu_decode_text`, `ffxu_loc_text_utf8`).
- **Self-checks** with gd-ffx's names and log lines (gd-ffx's `docs/running.md`): `--selftest-menu --devsave=7`,
  `--selftest-battle --devsave=7 --battle=3,0,0`, `--selftest-ux --devsave=7`, and `--ux-shots=DIR` (offscreen
  pictures of each screen, as gd-ffx's `tools/ux-shots.sh`).
- **The intro and logos** (design 9 and 2a): logos always skipped; "skip the intro" defaults on in development builds
  (`Debug.isDebugBuild` or a define) and off in release, a setting in options.

## What you build on

B1: `GameHost.Instance.Game` (typed calls) and `.View` (snapshots: menus, messages, battlers, the cursor state),
`GameInput` (send game inputs through it, not around it), `Paths`. B2's world draws under the UI. Other lanes run at
the same time: B5 (`dev-tools`: debug overlay, F3, bench, sweep) and C0 (`game-readers`, in `game/`). Keep to
`Runtime/UI/`, `Runtime/SelfTests/` (your checks) and your tests.

## Gate

- HEAD `check` and `test` green (`FFXU_UNITY_SOURCE=head`); EditMode tests for layout logic and text decoding.
- The Linux player under Xvfb (always under `timeout`): `--selftest-menu`, `--selftest-battle`, `--selftest-ux` pass;
  `--ux-shots` writes a picture of each screen. Compare each with the reference oracle's
  `.scratch/refs/gd-ffx/ux/*.png` by content (the same text, values, cursor, layout zones), not pixels: our look is
  meant to differ. Put the pairs side by side in `.scratch/b4/compare/` and describe the differences in the report.
- Mouse and touch: a PlayMode or player test that clicks a menu entry and sees the game's cursor move and the
  choice taken.
- Privacy clean; nothing of the game in git.

Commit on `ffxu-dev`, path-scoped, `lane(game-ui): ...`. Report at most 400 words.
