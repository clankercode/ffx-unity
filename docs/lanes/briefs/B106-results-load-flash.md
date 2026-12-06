# Lane B106 `results-load-flash`: no loading screen at the end of a battle

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- the loading screen: `Runtime/Setup/LoadingScreen.cs` (`LateUpdate`: `waiting` is "the game's room is a map and
  is not the room drawn", `StateView3D.MapLevel != snapshot.World.Level`), `Runtime/Setup/LoadingView.cs` (`Tick`,
  `Delay` 0.5 s, `Fade` 0.25 s), `Runtime/Setup/LoadingModel.cs`;
- the room view: `Runtime/StateView3D.cs` (`MapLevel`, `PrepareIncoming`, `UpdateMap`, the battle flag
  `s.World.Battle`), `Runtime/MapPrefetch.cs`;
- the results screen: `Runtime/UI/BattleEndView.cs`, `Runtime/UI/ResultsBackdropCapture.cs` (lane B50) and
  `Runtime/UI/Battle/ResultsGlassSelfTest.cs`;
- lane B95 `load-hold` (`lane/load-hold`, under review, likely to land first): it adds `RoomLoadHold.cs`, changes
  `StateView3D` room changes and `MapPrefetch`, and touches `LoadingScreen.cs`. Merge `ffxu-dev` again when it lands
  and build on it.

Write in English. One commit per step (or more).

## The bug (owner, 2026-12-06)

> "after a battle, when the battle end screen shows, it sometimes shows the loading screen like kind of flash up for
> a tick. The black one with the item that rotates slowly. Anyway, it probably shouldn't show the loading screen at
> all at that point."

The loading screen is for a real wait between rooms. At the end of a battle (the results screen, then back to the
field) it must never show, not even for one frame, in either look and at any game speed.

## What to do

1. **Find the cause with evidence.** Log, per frame around a battle's end: `snapshot.World.Level`, `World.Battle`,
   `World.MapChange`, `World.SceneLoading`, `StateView3D.MapLevel`, the screen's `waiting`, `Shown`, the view's
   alpha, and the results state. Candidates, not conclusions: the battle's level is not a `/map/` level and the
   field's map is re-read on the way back, so `waiting` is true for longer than `Delay`; the game reloads the field
   room after the results (a real room change to the same map) and the reload takes over 0.5 s; the results screen
   hides the world so the wait counts while nothing is visible; the 0.5 s delay is measured in real time, so a slow
   frame (the results capture, a GC) pushes it over.
2. **Fix it at the cause.** The screen shows only when the player would otherwise look at a frozen or empty world
   between two rooms. Returning from a battle to the same field room is not that: the results screen covers it, and
   the field comes back behind it. If the field really needs reloading after a battle, the results screen (or its
   fade) covers the wait instead. Keep the loading screen for real room changes (a door, a warp, a load).
3. Check the other ways a battle ends: a win with the results screen, a flee (no results), a game over, a battle that
   ends in a cutscene or a room change (a story battle), and Always 1× on and off at ×2 and ×4.

## Saves

Developer saves only (devsave 7 has battles: `--battle=8,0,4`, `--battle=3,0,0`; lane B92's dev "Win this battle"
helps if it has landed). No owner save is needed for this one.

## Checks

- An EditMode test for the rule that decides `waiting` (a battle's end back to the same room never waits; a real
  room change still does).
- Live on x-left: ten battle ends in a row (at ×1 and ×4) with a per-frame log, the loading screen's shown frames
  counted before (the flash, with numbers) and after (zero); a 60 fps clip of one battle end before and after; and
  one real room change that still shows the screen when it is slow (e.g. Besaid village to the beach, cold).
- `tools/unity.sh check`, `tools/unity.sh test EditMode <your filter>`. The full suite only if you change
  `StateView3D` or shared code (say).

## When done

Write `.scratch/results-load-flash/REPORT.md` in the worktree, first line `ready <sha>`: the cause (with numbers),
the fix, the counts and clips, the EditMode totals. Commit it with `git add -f` as the last commit, and stop. A review
follows (RULES).
