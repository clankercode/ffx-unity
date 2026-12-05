# Lane B49 `target-axes`: the mouse aim follows the game's target axes (Left/Right vs Up/Down)

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, player runs
only through `tools/xleft.sh`, commit messages without attribution lines).

## Why

The owner, 2026-12-05 20:58: "in some battles, what l/r vs u/d do when targeting is flipped. sometimes l/r change
between party/enemy, and sometimes between members of the targeted side. The unity menu doesn't seem to be aware of
this logic though so sometimes mousing over the enemy to target will change it to target your party instead, etc."

## What FFXU does now (read it first)

- **`Runtime/UI/Battle/AimWalk.cs`** (lane B28, landed 5c23cd7) walks the game's target cursor to the battler under
  the mouse (a body, a turn row, a target mark, a row of the target list) by tapping **Left/Right only**, reading the
  cursor back after each tap, turning back once at the side's end, and confirming on arrival. Its comment says "Up and
  Down swap the side in its target window"; `BattleMenuView.cs` (about lines 273 and 298) says the same. That is true
  in some battles only: in others the game's target window has the axes the other way (Left/Right swap the side, Up/Down
  walk it), so a hover on a fiend taps a key that jumps to the party.
- **`BattleMenuView.WalkAim`** feeds it `s.Menus.BattleTarget` (`Character`, `Count`, `Side`, `Mask`) each frame and
  taps with `GameHost.TapUpdates`. It doesn't notice when a tap changed the side.
- Lane B28's self-check (`BattleUiSelfTest.cs`) and the walk check (`BattleWalkCheck.cs`) ran in battles where the
  axes are the common way.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Find the game's rule.** Where the game decides which keys walk the side and which swap it (ffx-rust,
   `upstream/ffx-rust/`, read-only: the battle target window's input handling, `docs/formats/battle.md`,
   `symbols/ffx.sym`). It may depend on the battle's camera or formation (the party on the left or at the bottom), on
   the command, or on a flag in the battle's data. Read it live: add what's needed to the snapshot's `BattleTarget`
   (for example a `SideKeys` field: which pair swaps the side), with a native test.
2. **Walk with the right keys.** `AimWalk` takes the pair that walks the side from the snapshot; when the wanted battler
   is on the other side, it first taps the side-swap key once, reads back, then walks. If a tap ever changes the side
   unexpectedly, it stops and re-plans instead of walking on. EditMode tests for both axis layouts, the side swap and
   the unexpected-swap stop.
3. **The rest of the menu.** Fix the comments and anything else that assumes the common layout: the target list's
   rows, the target marks' clicks, the whole-side confirm, the battle tabs (B28), and the pad/keyboard hints if they
   name the keys.
4. **Check it live.** Find battles with each layout (developer saves and `--battle=G,F,N`; say which). In each: hover
   and click every fiend and every party member, with single-target and whole-side commands (Attack, a Potion, an
   all-target spell or item if one is there). Nothing jumps to the wrong side; every click confirms the one clicked.
   Extend `BattleWalkCheck` or `BattleUiSelfTest` so a battle with the flipped layout is in the self-check. The owner's
   saves 46 and 51 (`.scratch/owner-2026-12-05/tassels-46/`, `valefor-garuda-51/`, read-only: copy, `--loadpack` the
   copy, delete the copies after) may reach battles with either layout; say which they are if you use them.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1.
- `--selftest-overdrive --battle=6,0,0 --devsave=7` and the battle UI self-check still pass.
- Gates: `tools/unity.sh check`; `tools/unity.sh test` (EditMode, 0 failed); native tests and clippy if native
  changed, and the plug-in's export count in the report.

## Files you own

- `Runtime/UI/Battle/AimWalk.cs`, the aim parts of `BattleMenuView.cs` (`Aim`, `WalkAim`, the target list and marks'
  clicks), the snapshot's `BattleTarget` reading (native and interop) for the axis rule, `BattleWalkCheck.cs`, tests.
- Other lanes now: sensor (B48: the target line and help box in `BattleMenuView.cs`; coordinate through the lead if you
  both need the same lines), ctb-portraits review (`BattlePortraits.cs`, `PortraitFraming.cs`), tutorial-text
  (`MessageView.cs`, `message_text.rs`), always-1x (`Runtime/Effects/`), third-person-view (`Runtime/Cameras/`,
  `GameInput.cs`), resume-control (`MovieView.cs`), sword-tassels (`StateView3D.cs`, `ClothView.cs`), upscalers, the
  shadows review, foliage, the Kiro sphere-grid job. Don't edit their files.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Commit on `lane/target-axes`, then message the lead "ready target-axes <sha>" with: the game's rule and where it's
read, the battles used for each layout, the live results (hovers and clicks per battle), the checks with their numbers,
and anything left.
