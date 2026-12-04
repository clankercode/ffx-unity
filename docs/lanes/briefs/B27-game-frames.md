# Lane B27 `game-frames`: smooth motion and every effect frame at high game speed

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner, 2026-12-04:
- "the faster the speed, the fewer frames of the texture are drawn, so it gets more framier" (battle effects).
- Developer save 15, into the water, then the cutscene with the fish-men: moving 3D objects animate in steps at
  speed too, and that cutscene has texture glitches.

The showcase goal needs a smooth picture at every speed the player can pick, at 60 fps and above.

## What exists today

- **Characters and map objects are blended** between the two newest game updates. `GameStateView.Alpha`
  (`Runtime/GameStateView.cs:126`) is the age of the newest update over the update interval. `StateView3D`
  blends map object poses with it (`UpdateObjects`, `Runtime/StateView3D.cs` ~650-668), and characters' bones
  (`GameBonePose`, ~1000). The camera is blended too (`GameStateView.cs` ~287-291).
- **Effects are drawn from the newest decoded game update only.** `EffectDrawView` (`Runtime/Effects/EffectDrawView.cs`)
  holds one frame of draws (`Frame.Update`, :107). Texture animation (UV scroll, frame flips: `_morphs` in
  `StateView3D`, the effect texture frames in `EffectDrawView`) steps once per game update.
- **At ×N with the fps limit at 60**, N game updates run between two drawn frames. Only the newest is drawn, so
  N-1 texture frames are never seen, and any motion that isn't blended moves in N-update steps.

## What to do (in this order)

1. **Measure first.** On x-left, with developer save 15 (the underwater cutscene) and save 7's battle, at ×1, ×2
   and ×4, with the fps limit at 60 and 120:
   - count the game updates between drawn frames;
   - for each kind of moving thing (characters, map objects, effects' positions, effects' texture frames, UV
     scrolls, the camera), find out whether it moves smoothly or in steps. Use a short 60 fps clip and frame-to-frame
     differences on a crop, not just numbers.
   - Name the causes with evidence before changing anything. It may be more than one: things without a previous
     pose to blend from, effects with no blending at all, texture animation tied to the game update.
2. **Fix what steps,** in order of how visible it is:
   - **Texture animation:** a texture's frame and UV scroll should follow the game's time at the drawn moment, so
     at ×2/60 fps and ×4/120 fps every texture frame is shown (owner: "at x2 and 60 fps every game frame should
     still be drawn").
   - **Effect geometry:** blend between the two newest decoded effect frames where draws can be matched (same
     owner or slot), or draw the matching update; at ×1 nothing may change.
   - **Objects that still step:** whatever step 1 found.
3. **The underwater cutscene's texture glitches** (save 15): look at them, say what they are, and fix them if
   they're in this lane's area. Otherwise write a BACKLOG entry with what you found.

## Checks

- At ×1 nothing changes: a 3-save sweep (saves 7, 15, 27) matches its checkpoints exactly, within the usual
  picture tolerance.
- Before/after clips at 60 fps, real speed, ×2 and ×4, of the battle effect and the save 15 cutscene, side by side.
- A frame-step measure that shows the fix: for example, the share of drawn frames where a texture's frame or an
  object's position didn't change while it should have.
- Cost: one exclusive run, at most 300 s. Budget: at most 0.3 ms per frame extra at ×4.
- EditMode tests for the time and blend logic.

## Files you own

`Runtime/Effects/EffectDrawView.cs`, `Runtime/GameStateView.cs` (only the timing you add), the texture animation
parts of `Runtime/StateView3D.cs`, new files under `Runtime/Effects/`, and tests. Talk to the lead before changing
native code; if you do, add a native test.
