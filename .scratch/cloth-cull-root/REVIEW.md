review cloth-cull-root: land with follow-ups
673626ea

Reviewed `git diff ffxu-dev...HEAD` (6 files, C# only) at b4bffde0. ffxu-dev had not moved. No pictures opened.

## Findings

1. **Census was circular (fixed, 673626ea)** — `HdSleevesSelfTest.cs` `Census()`: after B218 it skipped a character
   whenever `SkipsOffScreen(slot, frame)` said so, i.e. the cull's own answer. A wrong cull (cloth culled on
   screen) would pass. Fix: each culled character is also tested by an independent in-view check
   (`CensusClearlyInView`/`ClearlyInside`: its raised root more than 3 units inside all 6 planes of the drawing
   camera, own frustum, not the cull's). A hit counts a `WrongCulls` frame, logs once, and fails
   "no character culled while clearly in the camera's view (0)". The 3-unit margin avoids false fails at the box
   edge (the original flake). Test: `ClothCullTests.TheIndependentInViewCheckSeesAWrongCullAndSparesTheEdge`.
2. Frame order: OK. `StepFallbacks` always calls `DecideOffScreen` before the loop that reads it; a frame that
   returns before it leaves `_offScreenFrame` stale and `SkipsOffScreen` answers false for other frames, so a stale
   decision never culls. A decision uses the drawn root and this frame's frustum, so cuts, first frames, F7 and
   held game (Free) follow the same path. Re-entry stretch in the lane's logs 1.41-1.47 (< 1.5).
3. `Enabled` rebuild: OK. `_builtWithFallback` is set when the list is rebuilt, so one rebuild per switch, none
   per frame; the list is cleared and refilled as on any update.
4. Cost/GC: OK by reading. `_offScreen` is a reused Dictionary (cleared per frame, no allocation after warm-up).
   With nothing on screen the lane measured cloth tick 0.001-0.002 ms.
5. Bind-pose diagnostic: only runs inside the self-test census (`!on` branch); zero cost in the player. Nit: it
   builds the `why` string per bind-pose surface per census frame (test-only, not fixed).

## Checks

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Cloth|ClothFallback|ClothView|ModelDetail|Hair|CameraModes|ClothCull"`: 87/87
  passed (lane had 86; +1 new).
- Live census (x-left, 3440x1440, devsave 44) on 673626ea: 3/3 PASS, no wrong culls.
- `tools/xleft.sh sweep 7 15 27`: 3/3 exact, mean RGB 9.260 / 6.895 / 6.681.

## Follow-ups

- The Third "bind pose (27)" failure (2 of ~55 runs) is still unexplained; the lane's diagnostic will name it
  if it recurs.
- Cost numbers were not re-measured (runtime code unchanged by this review).
