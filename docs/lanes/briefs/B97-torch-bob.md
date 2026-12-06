# Lane B97 `torch-bob`: Remastered torch flames hold still at ×2 and above

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- the Remastered fire: `Runtime/Look/Fire/` (`FireDetector.cs`, `FireReplacement.cs`, `FireRuntime.cs`,
  `FireLook.cs`; the log line `ffxu fire: ptkl01-fpN is a Remastered fire, the game's card hidden`), how each fire's
  base is placed (`Anchor`, `UpdateCampfireBounds`, `Base`/`Radius`/`Height`, the `Lerp(..., 0.03f)` smoothing);
- the game-speed and frame blending: lane B27 game-frames (update cursor, GPU effect blend above ×1), lane B43
  always-1x (`AlwaysAtOne.cs`), lane B36 smooth-3d, and the effects capture (lane B76): where an effect card's
  position comes from on frames between game updates.

Write in English. One commit per step (or more).

## The bug (owner, 2026-12-06)

> "in kilika ruined square and dock, there are a number of remastered flames in torches. they seem to like have a
> changing y position that isn't ideal (so they like bob up and down a bit at game speed 2x and above)"

Kilika's dock (map 43, `ptkl01`, 12 Remastered fires: fp5, fp8-fp18) and the Ruined Square (map 53). The torch is
fixed to the world; its flame must stay on it at every game speed.

## What to do

1. **Find the cause with evidence:** log one torch's fire base (world y) per frame at ×1, ×2 and ×4 (and with
   Always 1× on and off). Candidates, not conclusions: the base follows the game's card, whose quad moves (the game
   animates its flame card's size or offset each update, and the card's centre or bottom drifts); the base is taken
   from the card's bounds, which change with the flipbook frame; above ×1 the card is captured on update frames and
   blended between them, and the blend overshoots or snaps; the `Lerp(0.03)` smoothing runs per frame, not per
   time, so it lags differently at each speed and frame rate; the anchor is re-read from a card the game moves on
   its own update count.
2. **Fix it:** a fixed fire's base is fixed: take it once from the game's emitter (or the card's stable point, e.g.
   its bottom over several updates) and hold it, updating only if the game really moves the emitter (a carried
   torch, a moving object). Any smoothing is time-based, not per frame. The flame's own flicker stays.
3. Check other Remastered fires don't change: the opening campfire (Zanarkand), Besaid's braziers, Kilika's woods
   if any, and the battle fires.

## Saves

The owner's saves 71/72 (Kilika's dock) are at `/data/projects/ffx-unity/.scratch/owner-2026-12-06/kilika-71-72/`
(read-only; copy into your own run folder for `--loadpack=`, never write or commit them, delete your copies when
done). Developer saves for the other fires.

## Checks

- An EditMode test for the anchor rule (a card whose bounds change per frame gives a still base; a moved emitter
  moves it; smoothing is the same at 60 and 240 fps).
- Live on x-left: a 60 fps clip of two dock torches at ×1, ×2 and ×4, before and after, and the per-frame base-y
  numbers (max − min) before and after.
- `tools/unity.sh check`, `tools/unity.sh test`. No sweep unless you touch shared code outside `Runtime/Look/Fire/`
  (say).

## When done

Write `.scratch/torch-bob/REPORT.md` in the worktree, first line `ready <sha>`: the cause (with numbers), the fix,
the clips, the EditMode totals. Commit it with `git add -f` as the last commit, and stop. A review follows (RULES).
