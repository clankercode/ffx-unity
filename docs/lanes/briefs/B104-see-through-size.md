# Lane B104 `see-through-size`: the third-person see-through covers about half the view

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- lane B41's see-through: `Runtime/Shaders/SeeThrough.hlsl` (the cone, the 4x4 screen-door), its C# twin
  `ThirdPersonView.SeeThroughKeep` and the constants at `Runtime/Cameras/ThirdPersonView.cs:34` (`SeeKeep`,
  `SeeEdge`, `SeeRadiusHeights` 0.6, `SeeMarginHeights`), `Runtime/Cameras/SeeThroughFade.cs` (the globals per
  camera), the "Scenery in the way" row in `CameraModes.cs`, and `Tests/EditMode/ThirdPersonViewTests.cs` (the
  test that keeps the shader and the C# the same arithmetic).

Write in English. One commit per step (or more).

## The request (owner, 2026-12-06)

> "3rd person mode has like a see through thing where it makes stuff in front kinda dither away. The effect is fine
> but it's too small. Like it should work over like 1/2 the visible area not like 10%"

Today the fade is a world-space cone, 0.6 leader heights wide at the leader and a quarter of that at the camera, so
on screen it is a small patch around the leader (about a tenth of the view).

## What to do

1. Size the fade by what it covers **on screen**: scenery nearer the camera than the leader (less the margin that
   keeps the leader whole) fades inside a soft-edged region centred on the leader that covers about half the view
   by default (for example an ellipse with the view's aspect, or a cone from the eye whose angle is a share of the
   field of view, so it stays the same on-screen size at any zoom and field of view). Keep the look: the same 4x4
   screen-door, the same `SeeKeep`, a soft edge.
2. Keep the ground whole: the floor the leader stands on and walks toward must not dither away (for example keep
   upward-facing surfaces near or below the leader's feet, or the walk mesh's floor). Show it in the pictures.
3. A setting under the "Scenery in the way" row: "See-through size: Small / Half the view / Large" (about 20% /
   50% / 75% of the view), default "Half the view". Game mode and every other camera stay untouched (radius 0).
4. Keep the shader and `ThirdPersonView.SeeThroughKeep` the same arithmetic (the existing drift test).

## Checks

- EditMode tests: the on-screen share for each setting (a point at the region's edge on screen keeps ~1, the
  centre `SeeKeep`), the same share at two zooms and two fields of view, the floor kept, the leader kept.
- Pictures before and after, third person, both looks: Besaid village (huts and palms in front), Kilika's
  residential area (map 46, houses in front), one indoor room; one for each size setting in one of them.
- `tools/unity.sh check`, `tools/unity.sh test EditMode ThirdPersonViewTests` plus any new test class (RULES: test
  only what you touched). No sweep (Game mode does not change), no clip, no review round.

## When done

Write `.scratch/see-through-size/REPORT.md` in the worktree, first line `ready <sha>`: the rule, the pictures, the
test totals. Commit it with `git add -f` as the last commit, and stop.
