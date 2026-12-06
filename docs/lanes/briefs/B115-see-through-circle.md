# Lane B115 `see-through-circle`: a smaller, round see-through sized by the leader

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- lane B104's brief `docs/lanes/briefs/B104-see-through-size.md` and its code: `Runtime/Shaders/SeeThrough.hlsl`,
  `ThirdPersonView.SeeThroughKeep` / `SeeScreenShare` / `SeeScreenRadius` / `MakeSeeThrough`
  (`Runtime/Cameras/ThirdPersonView.cs`), `Runtime/Cameras/SeeThroughFade.cs`, the "See-through size" row in
  `CameraModes.cs`, and `Tests/EditMode/ThirdPersonViewTests.cs` (the drift test that keeps the shader and the C#
  the same arithmetic).

Write in English. One commit per step (or more). Small lane: quick checks (RULES).

## The request (owner, 2026-12-06 22:05, on build 067's see-through)

> "Okay this is now too big. Changes to make: it should be a circle regardless of aspect ratio, 1/2 the screen is
> much too large. even the 'small' version is too large. The current 'small' version, when zoomed out at least,
> could be around the size of the new large verison. The normal version should be like calibrated to have like 6x
> the player's height as diameter. Something like that. Obviously a bit zoom dependent."

## What to do

1. **A circle on screen at every aspect ratio** (16:9, 21:9, 4:3, portrait windows): the region is round in pixels,
   not an ellipse that stretches with the view.
2. **Sized by the leader, in the world.** The default ("Normal") circle's diameter is about **6 leader heights**
   measured at the leader's distance from the camera (so it shrinks on screen as you zoom out and grows as you zoom
   in, as the owner expects: "a bit zoom dependent"). Clamp it on screen so it never covers more than the current
   Small does when zoomed out (B104's Small is 20% of the view: that's the new Large's upper limit) and never gets
   so small that a wall right in front of the leader stays opaque at the nearest zoom.
3. **Settings:** "See-through size: Small / Normal / Large", default Normal. Suggested: Small ≈ 4 heights, Normal ≈ 6,
   Large ≈ 9, all within the clamp. Rename the enum values and labels; an old settings file with "Half the view"
   reads as Normal, "Small" as Small, "Large" as Large.
4. Keep everything else from B104: the 4x4 screen door, `SeeKeep`, the soft edge, the floor kept, characters and
   cloth never fade, off (radius 0) in every other camera, and the shader and C# the same arithmetic.

## Checks

- EditMode: the circle is round at 16:9, 21:9 and 4:3 (a point at the same pixel distance left and up keeps the
  same); the diameter at the leader is 6 heights for Normal at zoom 1 and two other zooms (until the clamp); the clamp
  holds at max zoom; old setting names map over. `tools/unity.sh check`, `tools/unity.sh test EditMode
  ThirdPersonViewTests` (+ any new test class).
- Pictures, third person, Remastered, x-left windowed: Kilika residential (map 46, houses in front) and Besaid
  village, at zoom 1 and zoomed out (×3), each size; one at 21:9. Put them side by side with build 067's Half.

## When done

Write `.scratch/see-through-circle/REPORT.md` in the worktree, first line `ready <sha>`: the rule, the numbers, the
pictures, the test totals. Commit it with `git add -f` as the last commit, and stop.
