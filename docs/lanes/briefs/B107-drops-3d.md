# Lane B107 `drops-3d`: the battle's spoils as 3D models on the results screen

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- the results screen: `Runtime/UI/BattleEndView.cs` (the Items and "Equipment won" columns, the gear exchange,
  `ResultsModel`), `Runtime/UI/ResultsBackdropCapture.cs` and `PcMenuBackdrop` (lane B50's glass);
- the loading screen's showcase, which already turns a model slowly: `Runtime/Setup/LoadingView.cs` (the model's
  renderers under a camera of its own, the portrait lights, `TurnSeconds`), `ShowcaseMemory` in
  `Runtime/Setup/LoadingModel.cs` (weapons by owner and name);
- the battle portraits (lane B37 ctb-portraits, lane B87 portrait-outline): models drawn to a render texture inside
  the UI;
- lane B80 gear-compare (`GearCompareModel.cs`): how a piece of gear is named and compared.

Write in English. One commit per step (or more).

## The idea (owner, 2026-12-06)

> "one cool thing to do would be to show like the items that were dropped, show the 3D models for them."

On the results screen, beside or within the spoils columns, the things the battle gave show as small 3D models that
turn slowly, lit like the loading screen's showcase and the battle portraits.

## What to do

1. **Survey first (report it before building):** which spoils have a model in the game's data?
   - Weapons won: the character's weapon model (the loading screen already finds and turns weapons).
   - Armour won, items (Potions, spheres, key items): find out whether the game has any model for them (field item
     models, menu models, the treasure-chest pickups, cutscene props). If there is none, propose what to show
     instead and say which you recommend (e.g. the weapon alone and items as icons; a generic sphere/bottle model
     drawn by FFXU; nothing), with a picture of each.
2. **Build it for what has a model**, Remastered look first:
   - Models turn slowly in their own small views, never covering a number or a name. Up to the column's rows; a
     long list scrolls or shows the first few.
   - Load models off the main thread or ahead (the results screen's first frame must not stall; measure it).
   - Classic: the game's look. Ask in the report whether Classic shows them too; default off in Classic.
     *(Update, lane B121 `spoils-classic`, owner 2026-12-06 22:05: 3D spoils now default on in Classic too, the
     Settings row is unlocked in Classic, and item rows show the game's own 2D item icons.)*
   - A setting (Settings › Interface or Display, "3D spoils", on by default in Remastered and, from B121, Classic).
   - The gear exchange (gear full) still works as now.
3. Clean up every render texture, camera and model when the screen closes (no leak across 20 battles).

## Saves

Developer saves only (devsave 7 battles: `--battle=8,0,4`, `--battle=3,0,0`). Find a battle that drops a weapon (a
developer save, or a dev helper that grants a drop if one exists; say what you used).

## Checks

- EditMode tests for the spoil-to-model mapping and the layout (no overlap with text at 16:9, 21:9 and 4:3).
- Live on x-left: pictures of the results screen with an item drop and a weapon drop in both looks at 16:9 and 4:3;
  a 60 fps clip of the screen opening; cost with the models on and off (main-thread work, render thread, GPU, mean
  and p95/p99), and the first frame's time; 20 battles in a row with no growth in memory or render textures.
- `tools/unity.sh check`, `tools/unity.sh test EditMode <your filter>`.

## When done

Write `.scratch/drops-3d/REPORT.md` in the worktree, first line `ready <sha>`: the survey (what has a model, what
does not, the options with pictures), what was built, the pictures and clip, the cost, the EditMode totals, and the
questions for the owner. Commit it with `git add -f` as the last commit, and stop. A review follows (RULES).
