land with follow-ups
reviewed head 1e76cce84

# B555 cactuar-autosave: review (Opus, medium)

The lane was ready at 1f6524bb5. I reviewed 90a46588e plus my fixes, then merged ffxu-dev ec6664d88 (B546) cleanly. HEAD is 1e76cce84.

## Findings

1. **Fixed: the first desert show blocked the main thread on the cactuar's worker.**
   - `SetDesert` starts `FrameWorkers.Run(BuildPixels)` when a `bika*` room is entered.
   - The room-change autosave fires in that same moment, and `EnsureSheet` called `_desertPixels.Result` on the main thread.
   - The chocobo's worker has ~80 ms of start-up head start before any show can come. The cactuar's has none, so the first show in the desert waited for the whole ~800-line SDF paint.
   - A red test measured the stall at 400 ms, the full time the gated worker was held.
   - Now `EnsureSheet` returns while the task is not done. The quad keeps no texture, the fade-in starts at alpha 0, and the next tick uploads the sheet. A finished task costs one bool read.
2. **Test gap: the ±90° joint test (`CactuarElbowsAndKneesAreRightAnglesOnEveryFrame`) only checks the pose numbers fed in.**
   - It reads `JointTurnsForTest`, which checks the numbers, not what is drawn.
   - I added a seam, `DrawnLimbPointsForTest`, which reads the painter's own `LimbGeometry`: the same code `DrawLimb` draws from, after lean, squash and arm lift.
   - The new test asserts, for all 3 looks × 10 frames × 4 limbs:
     - the drawn joint angle is 90° ± 0.5°;
     - the joint and hand/foot pixels are inside the cell and inked (alpha > 200).
   - It passes. The lean rotates both segments, so the angles stay right.
   - The refactor is byte-identical: the harness's sheet sha256s are the same before and after for current, sprint, mochi and dash.
3. **Follow-up: copies that could drift from the chocobo.**
   - The sheet layout is shared: frame constants, `MipCount` and `FrameUv` come from `AutosaveChocoboSprite`, and one quad draws both sheets.
   - But `AutosaveCactuarSprite.CreateTexture` and `Blit` are copies of the chocobo's. They carry the texture contract: format, mips, trilinear, clamp, hideFlags.
   - A later change to the chocobo's texture setup would miss the cactuar.
   - The SDF helpers (SmoothMin, SmoothStep, Blend, Outlined) are also duplicated. Those are private drawing maths, so drifting there is harmless; I'm only flagging them.
   - Suggest one shared `CreateTexture(pixels, name)`. I left it alone because it is not a bug.
4. **Weak guard: the pixel test barely tells the new sprite from B526's.**
   - `CactuarSheetHasGreenAnimatedFramesWithDarkOutline` uses opaque, green and dark counts plus frame-to-frame diff.
   - Run through the harness on B526's old sprite, every count passes. Only frame 3's diff (938 < 1200) fails.
   - The new Look, Shipped and joint tests are what pin the new art.
5. **Checked and fine:**
   - **Brief.** It reads as a cactuar: green pickle body, three head tufts, dot eyes, "o" mouth. It runs with square-angled thin arms and legs that swap each step, not a sideways crab scuttle. It is chibi, and it is drawn in code with original SDF shapes.
   - **Indicator rules.**
     - It uses the same `AutosaveIndicatorClock`: 15 fps frames, 0.2 s fade, the same window.
     - The pixels are built once, on a worker.
     - Steady state does no per-frame work. ZeroGc is 0 B with the cactuar shown.
     - It scales with the UI, because it uses the same quad and SafeArea.
   - **Rooms.** `IsDesertRoom` is `StartsWith("bika")`, worked out only when the level path changes. Other rooms keep the chocobo.
   - **Look / Shipped.** Swapping looks is one line. Only `Shipped` is built at run time; other looks are built only in tests and the harness.
   - **Leaks.** Both textures are HideAndDontSave, and `Dispose` destroys `_sheet` and `_desertSheet`. A room change only swaps which texture the quad uses. Quit goes through OpeningView.Dispose.
   - **Edges and mips.** Content stays at x 27-126 and y 10-120 of each 160×128 cell: at least 7 px from the sides and 10 px from top and bottom. After the 4× mip shrink (mip 2) that is still at least one texel. The half-texel UV inset keeps frames apart, and the live corner crops show no bleed.

## Fixes (commits)
- ce4634228: test the drawn limbs' right angles. Adds the `DrawnLimbPointsForTest` / `LimbGeometry` seam; byte-identical sheets.
- 69f9ce0a2: red test `FirstDesertShowNeverWaitsForTheCactuarWorker` (failed: "Expected less than 200 But was 400"). Adds the `SetDesertPixelsForTest` and `WaitForDesertPixelsForTest` seams.
- 5886c4ff0: the first desert show never waits for the worker. The red test is now green, and the two existing desert tests wait for the worker first, as frames in the game would.
- 1e76cce84: merged ffxu-dev ec6664d88.

## Checks
- `tools/unity.sh check`: FFXU compile ok, exit 0.
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: ok. It selects AutosaveChocoboTests, the only class with lines added on this branch (+147 lines, 22 tests).
- `tools/unity.sh test EditMode "<filter>"`: **77/77 passed**, 0 failed, 0 skipped. The lane's baseline was 73/73; the review added 4 (3 drawn-joint cases + 1 worker test).
- Red/green for fix 1, on AutosaveChocoboTests alone:
  - red: 21/22;
  - after the fix, before the two old desert tests waited for the worker: 20/22;
  - final: 22/22.
- **Old code.** I put back ffxu-dev's AutosaveChocobo.cs and removed AutosaveCactuarSprite.cs, keeping the new tests. The test assembly does not compile: 39 CS errors (`Look`, `Shipped`, `BuildPixels(Look)`, `JointTurnsForTest`, `StepFrames`, the new seams). So every test in AutosaveChocoboTests goes red on the old code. By behaviour, the tests that also fail against B526's sprite are:
  - CactuarElbowsAndKnees… and DrawnElbowsAndKnees… (B526 has no 90° limbs);
  - CactuarSheetIsTheShippedLook… (no Look/Shipped);
  - FirstDesertShowNeverWaits… (B526 waited too).
  - The pixel test fails only on frame 3 (finding 4).
- **Real class.** The tests call the real `AutosaveCactuarSprite`, and the harness compiles the same .cs file. Nothing is a copy.
- **Live, x-left, Remastered** (the lane had run Classic only on x-boss):
  - recipe: `--selftest-autosave-chocobo=clip --devsave=82 --autosave-warp=137,0`, headless 1920×1080, player 1e76cce84.
  - result: `selftest: PASS (autosave-chocobo: clip ok: 149 frames (0 skipped) at 1920x1080 (Remastered))`; log-scan shows 0 exceptions.
  - The cactuar appears at frame 18-20 of the clip, the same frame as the lane's Classic clip. So the worker finished before the fade-in became visible, and the fix costs no visible frames.
  - Its box stays at x 1838-1866, y 1005-1039 for the whole show; it fades out by frame 130-132.
- `git diff --name-only ffxu-dev...HEAD`: 4 source files and 3 .scratch text files (the lane's PROMPT, REPORT and REVIEW-PROMPT). No pictures, frames, clips or dumps.
- Run folders: x-left `review-cactuar-autosave` removed (342 MB). I made no x-boss run.

## Pictures
- `clip/stills/sprite-4x-cycle.png`:
  - shows the run cycle at 4× on sand;
  - a green pickle-shaped chibi body with a dark outline and two-tone cel shading with a highlight;
  - two dot eyes with glints, a small "o" mouth and three tufts on top;
  - thin arms and legs bent at clear right angles, swapping each step;
  - a soft shadow and dust puffs under it.
  - The outline is closed, and nothing touches the cell edge.
- `clip/stills/corner-strip.png`: the real-size sprite in the bottom-right corner over sand. It still reads as a green cactuar with legs; at ~25 px the limbs show as small hooks.
- `clip/stills/full-090.png`: the whole 1920×1080 bika02 frame in Classic with Tidus mid-screen. The cactuar is small and tidy in the bottom-right corner, where the chocobo sits elsewhere.
- `clip/stills/sprite-4x-fade.png`: the fade-in in even steps from invisible to full. There is no full-opacity first frame.
- New (Remastered, x-left):
  - `review/stills/remastered-full-090.png`: Remastered bika02 with Tidus. The cactuar is in the corner and readable against the brighter Remastered sand.
  - `review/stills/remastered-corner-strip.png`: frames 0-148 at 2×. Blank until frame 20 (fade-in), then the same box and pose cycle; gone again by frame 148.
- No mip bleed between frames at either size.

## Implementer quality (Opus xhigh)
The work was strong.
- The design is clean: a Look enum with three real candidates and a one-line `Shipped`.
- It has a .NET design harness that compiles the real file, plus a gallery with flip, side-by-side and wipe.
- It kept to the chocobo's sheet layout, so one quad draws both.
- The art meets the brief.

The misses were both ones an xhigh lane should have caught:
- it copied the chocobo's "start the worker early" pattern without checking that the cactuar's worker has no head start;
- its ±90° test checked the pose numbers, not the drawn result, which was the point of the brief.

The lane also ran live in Classic only.

## Follow-ups
1. Share one `CreateTexture(pixels, name)` (format, mips, trilinear, clamp, hideFlags) between the chocobo and the cactuar.
2. Pin the art with a stronger pixel check against B526's frame counts, e.g. a hash of the shipped sheet or a minimum limb-ink count, so a silent revert goes red.
3. Optional: start the cactuar worker one room before the desert (in the room graph next to `bika*`) or at boot, so the sprite shows on the fade's very first frames. Today it shows from about frame 18 of the clip, the same as the chocobo, so this is cosmetic.

## Owner check
In a build:
1. Load into the Sanubia desert (any `bika*` room) and let an autosave fire, by changing rooms.
2. The bottom-right indicator should be a small green running cactuar, chibi, with right-angled arms and legs. It should not be the chocobo.
3. It should fade in smoothly, with no hitch on the room change, and fade out after about 3 s.
4. Leave the desert: the next autosave shows the chocobo again.
5. Check both looks (F7).
