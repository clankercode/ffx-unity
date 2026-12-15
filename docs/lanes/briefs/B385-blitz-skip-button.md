# B385 blitz-skip-button: no "Skip cutscene" button on the blitzball half-time screen (and the class)

Owner report (2026-12-15, in chat): "'skip cutscene' button comes up in blitzball intermission screen."

## What is known

- The button (`Runtime/UI/SkipCutsceneButton.cs`, B344 cutscene-skip-fast and earlier) shows when
  `SkipCutsceneButton.InEngineCutscene` is true, which needs `CutsceneSkip.CanStartInEngine`
  (`Runtime/UI/CutsceneSkip.cs` ~l.285): no player control, not in battle, not paused, not the title, not a blocking
  menu or choice, and `Map != BlitzMatchMap` (62, the match pool).
- The blitz half-time screen is room 212 (`bltz0201`) and the team menus are room 347 (`bltz0200`); see
  `native/ffx-unity-core/src/blitz.rs` and B154/B180 in `docs/lanes/BACKLOG.md`. Neither is ruled out, and the player
  has no field control there, so the screen reads as a cutscene.
- The skip itself (`CutsceneSkip`) has a `StopReason.Blitzball` for room 62 only.

## Do

1. Rule out every blitzball screen that is not a cutscene: the match (62), half-time (212), the team menus (347), and
   any other blitz menu room (pre-match, results, league/tournament tables, the Luca tutorial screens that have their
   own skip). Use one named set (e.g. `CutsceneSkip.BlitzRooms`) read by both the button and the chord skip, not
   scattered map checks. Keep real blitz cutscenes (the story scenes around Luca's match) skippable.
2. Fix the class: census the other minigame and menu screens with no player control where the button could show
   wrongly (chocobo races, lightning dodging, the butterfly hunt, Cactuar statues, the airship NavMap `hiku21`, the
   Remiem races, sphere grid / name entry / save screens, shops). Use the room lists FFXU already has (B170/B177
   minigames-1x, B355 airship, `docs/rooms-3d-census.md`) and say for each whether the button can show there today.
   Rule out those that are not cutscenes in the same named set.
3. Tests that fail first: `SkipCutsceneButtonTests` / `CutsceneSkipTests` for 212 and 347 (no button, no chord skip),
   one test per room set member, and a blitz story cutscene room that still shows the button.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "CutsceneSkip|SkipCutscene|SkipFmv|Blitz|Minigame"`.
- Live (no pictures needed): with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-skip-button`, developer save 24 (the
  blitz recipe; `BlitzSelfTest` reaches half-time), log the button's visibility each second through the first half,
  half-time and the team menus; say what the log shows. Developer saves only.

## Not this lane

- The skip's own behaviour in real cutscenes; the Skip FMV and tutorial buttons.
