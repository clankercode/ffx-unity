land with follow-ups
reviewed head b2fbc73c94ed14fa052cb2a06756e4048028a18c

Review of lane B552 remiem-door-emblems at bd904617e plus the review-prompt commit (head
5edfd2399). One code fix followed the lead's request (follow-up 1 below): the pull's steps
share is capped at a tenth of a percent of the distance (b2fbc73c9); follow-up 2 landed with
it. Everything else is accepted behaviour with a follow-up or a documentation/test note. The
lit door is whole in both looks on OpenGL Core and on Vulkan; the `off` stills reproduce the
owner's clipped emblems.

## 1. The rule: what it reaches, and the worst case

`EffectOverlay.IsOverlay(look)` is `Test == LessEqual && !Write`, taken from
`EffectDrawView.LookOf` (ShaderFlags table, testAlways on 0x800/depth-clear/noise/screen
filter, writeDepth on 0x40/ground-special/depth-clear/screen-filter). Through that table the
pulled families are the ordinary depth-tested, no-depth-write effect draws: field and battle
effects in both looks (Remastered only replaces the events it takes; untaken classic draws
still run and are pulled in both looks). The unpulled families are the right ones:

- depth-writing draws (0x48, 0x248, 0x40 and kin): surfaces of their own, not moved;
- not depth-tested draws (0x808 and kin, CompareFunction.Always): in no tie, not moved;
- depth clears and screen effects (0x40000000, 0x20000000, 0x08000000, 0x10000000, 0x10000):
  Forms 6/7/9/10 never reach the pull branch in the shader, and they write depth or test
  Always, so no pull uniforms either;
- ground effects B354: the ground-special pass (Form 5, flags 0x80000000) writes depth, so it
  is not an overlay; the Z-clear forms are Forms 6/7 and are excluded above;
- decals are map objects, not Classic/Effect draws, so they are not pulled at all;
- fire, water and pyreflies: their Remastered replacements have their own shaders/runtimes
  (PyreSmoke, FireReplacement, FallingWater) and are not pulled; the classic draws they did
  not take are Classic/Effect draws and are pulled like any other overlay.

Forms 6/7/9/10 are excluded in the shader regardless of uniforms, which is correct: those
forms are clip-space or forced-far-plane, not world-space cards.

Cost per family: the pull is a per-vertex share along the view ray, so a pulled card cannot
move on screen; outside the tie it can only show through an occluder that lies within the
pull distance in front of it. Worst case at the game's planes (near clamp 0.5..100, default
1; far 65536, wide 131072, clamped <=200000; pull = max(16 steps of a 24-bit buffer, 0.05
world units), step = d*d/(2^23*|P[2][3]|), |P[2][3]| ~ 1):

- d=0.5: 0.05 (10%); d=1: 0.05 (5%); d=8: 0.05 (0.625%); d=27: 0.05 (0.185%);
  d=56: 0.05 (0.089%); d=128: 0.05 (0.039%); d=180: 0.062 (0.034%);
  d=300: 0.172 (0.057%); d=1000: 1.91 (0.19%); d=5000: 47.7 (0.95%);
  d=20000: 763 (3.8%); d=65536: 8192 (12.5%).
- With near=0.5 (own modes) the steps term doubles (180 -> 0.124, 1000 -> 3.81).
- The floor dominates below ~160 units; beyond that the pull grows with d squared.

So a character or thin wall within 0.05 units in front of an overlay close up can be drawn
through, and at 1000 units anything within ~1.9 units in front can. In practice overlays are
laid on the surface they belong to, and the alternatives (a ragged depth tie) are worse; the
risk is accepted, but the unbounded growth past 1000 units was a follow-up (below), now fixed:
the steps share is capped at 0.1% of the distance (`EffectOverlay.MaxShare`, mirrored in the
shader as `_OverlayPullCap`, applied to the steps term only). The cap binds where
16*d/(2^23*|P[2][3]|) exceeds 0.1%, i.e. past ~524 units in game modes (|P[2][3]| ~ 1) or ~262
in own modes (|P[2][3]| ~ 0.5):
- capped: d=1000: 1.0 (0.1%, was 1.91); d=5000: 5.0 (0.1%, was 47.7);
  d=20000: 20 (0.1%, was 763); d=65536: 65.5 (0.1%, was 8192);
- unchanged up close: the 0.05 floor still dominates below ~160 units, and the door case
  (180 units, 0.062 units, 0.034%; own modes 0.068%) sits well under the cap, so the pull
  there is identical. The cap is ~3x the door's share: the tie noise to beat is a fixed
  handful of steps at any distance, so at far range the capped pull still wins the tie by
  orders of magnitude in steps while no longer drawing through anything far in front.

Real-occluder test: I ran near-8 and behind-Tidus poses (save 104, GL) shipped vs
`always`. Tidus ended up out of frame in both, so this is not the character-in-front case;
what it does show is ship == always pixel-for-pixel (0 px of 1,881,471 in all four
near8/behindtidus stills, both looks), i.e. at 8 units the shipped pull already wins
everything the no-depth-test picture shows, and nothing pokes through the door frame in
frame. The character-within-0.05-units case remains an analytic bound, not a live capture.

Reversed-Z (Vulkan) vs OpenGL: the pull is applied in world space toward
`_WorldSpaceCameraPos` before projection, so it is correct under both conventions; on
Vulkan's float depth the 24-bit step count overpulls by orders of magnitude, which is
harmless (REPORT notes thousands of steps). Pass scope: Classic/Effect is drawn only by the
main-camera GeometryPasses (PassMain/PassDtt/PassAfterPost in EffectRenderPasses); no
shadow-caster, depth-normal, SSAO or reflection pass renders this shader, so the pull
affects only the main colour pass. The RWTT top-down snapshot draws map renderers, not
Classic/Effect.

## 2. The tests, and the planted regressions

Planted on EffectOverlay.cs, filter `EffectOverlay` (10 tests), each plant reverted with
`git checkout` after its run:

- Quanta 16 -> 160 (10x steps): 9 passed / 1 failed. Only
  `ThePullBeatsTheNoiseOfACoplanarSurface` fails (share bound and the 0.062-at-180 assert).
  `TheCardsMaterialCarriesThePull` passes, as it must: it compares the material against the
  constants themselves, so it checks C# wiring, not the size of the pull.
- Floor 0.05 -> 0.5 (10x): 9/1, only `ThePullBeatsTheNoiseOfACoplanarSurface` fails.
- Floor 0.05 -> 0 (floor removed): 7/3. `ALitCardLaidOnADoorIsDrawnNearer` (both flag cases)
  fails on FloorFor == 0, and `ThePullBeatsTheNoiseOfACoplanarSurface` fails on the
  close-range pull.

So the close-range bound the lane fixed (floor applies close up, share bound only from 128
units) still catches an oversized pull, and the floor's existence is pinned by two tests.

`TheShaderPullsTheVertexByAShareOfItsDistance` is text-only: it regex-matches the shader
source (p23 read, the max(steps, floor/dist) share, the steps formula, the CBUFFER line).
It passes under all three numeric plants above, which is expected: it guards the shape of
the shader math, not the constants. `TheCardsMaterialCarriesThePull` is behavioural for the
C# side (real Shader.Find + Material + ApplyMaterialState + GetFloat) but, per the Quanta
plant, it cannot catch a wrong constant. The numeric size is guarded only by
`ThePullBeatsTheNoiseOfACoplanarSurface`, which is enough; it now bounds the pull out to
the 65536 far plane as well (follow-ups 1-2, fix b2fbc73c9).

Cap plant (after the fix): `MaxShare` 0.001 -> 1 (uncapped constant) and the shader's
`min(steps, _OverlayPullCap)` line removed, filter `EffectOverlay` (10 tests): 8 passed /
2 failed — `ThePullBeatsTheNoiseOfACoplanarSurface` (the extended far bound) and
`TheShaderPullsTheVertexByAShareOfItsDistance` (the cap line gone). Plant reverted exactly
(backup copies restored; the tree diff is the cap fix only).

## 3. Cost

No per-frame C# work or allocation when nothing changed. `ApplyMaterialState` runs only at
material creation (materials cached by texture/Look/linear in EffectDrawView); the pull
uniforms are set there and never touched per frame. `DepthDump` is one static-bool check per
GeometryPass when off. The shader branch costs per-vertex math only on pulled draws (the
three uniforms are zero for every other draw, which takes the unchanged path). One
inefficiency, creation-time only and not per-frame: `EffectOverlay.Mode` re-scans
`Environment.GetCommandLineArgs()` and re-parses on every call, and ApplyMaterialState asks
several times (PullFor, ScaleFor, FloorFor, TestFor, WriteFor). Harmless at material
creation; cache the parse if this ever moves per-frame.

## 4. ViewShotSelfTest.cs and CameraModes.cs

ViewShotSelfTest (744 lines) is a product self-test, properly gated: `Wanted` requires
`BuildFlavor.IsDev` and the `--selftest-view-shot=DIR` flag; installed via
RuntimeInitializeOnLoadMethod(AfterSceneLoad); quits via SelfTestExit.Quit; off by default
with no cost when off. It is general-purpose (jump/walk/pose/probe/depth), not a lane hack;
the B552-specific bits (--view-depth-cards, --fx-overlay-pull) are documented dev aids in
docs/dev-tools.md. CameraModes.cs gained only `SetFreeFovForTest`, whose sole caller is the
self-test; normal play sees no change.

## 5. The Vulkan 14,742 px note

Not reproduced, and not the pull. Review Vulkan runs (2574x1347, x-left): shipped vs
`always` at near27 Classic differ by 0 px (both >0 and >8 thresholds); near27 Remastered
0 px; near56 0 px both looks; owner 18 px >8 (611 >0) Remastered and 5 px >8 (457 >0)
Classic of 3,467,178. GL shows the same pattern (owner 8/5 px >8, near56/near27 0 px). The
REPORT's 14,742 px at 27 units Classic on Vulkan did not occur in either review run, so
there is no evidence it was caused by the pull; most likely run-to-run variation or an
earlier build state. No action.

## Checks (fix b2fbc73c9)

- `tools/unity.sh check`: ok (FFXU compile ok).
- `python3 -I tools/check-test-filter.py --base ffxu-dev "EffectOverlay|EffectDraw|ClassicEffect"`:
  ok, then `tools/unity.sh test EditMode "EffectOverlay|EffectDraw|ClassicEffect"`:
  total 17, passed 17, failed 0, skipped 0 (result XML).
- Uncapped plant: 8 passed / 2 failed under `EffectOverlay` (above), plant reverted.
- Live (x-left GL, developer save 104, owner pose, run folders cleaned afterwards): all
  three emblems whole in both looks with the cap; ship-vs-`always` 8 px (Remastered) /
  4 px (Classic) >8 of 1,881,471; capped ship vs the pre-cap ship still: 7 px / 4 px >8 —
  the door picture is unchanged. Stills viewed by me (.scratch/remiem-door-emblems/review/stills/cap-gl-*).

## Checks (original review, at 5edfd2399)

- `tools/unity.sh check`: ok (FFXU compile ok).
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: ok, then
  `tools/unity.sh test EditMode "<filter>"` with filter
  `EffectOverlay|EffectDraw|GroundEffects|Fire|Pyre|Water|ClassicEffect|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`:
  total 384, passed 384, failed 0, skipped 0 (result XML).
- Live (x-left, developer save 104, FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-remiem-door-emblems,
  run folders cleaned afterwards):
  - GL ship/always/off: owner/near56/near27 x both looks, all emblems whole when shipped;
    `off` reproduces the clipping (owner Remastered top emblem in two fragments, lower-right
    a fragment; near27 blank door). Ship-vs-`always`: owner 8 px (Remastered) / 5 px
    (Classic) >8 of 1,881,471; near56 and near27 0 px. Off-vs-ship: owner 28,328 px
    (Remastered), near56 394,078 px, near27 131,690 px.
  - Vulkan ship/always at 2574x1347: numbers in section 5.
  - Occluder poses near8/behindtidus: ship == always, 0 px (section 1).
  - Sweep `7 15 27`: 3/3 self-checks PASS, 3 exact map/update/checkpoint matches, means
    9.263 / 6.891 / 6.681.
- Every still above was viewed by me; copies live in
  .scratch/remiem-door-emblems/review/stills/.

## Follow-ups

- ~~Cap the pull's share at large distances (or bound it in the test past 1000 units)~~:
  done in b2fbc73c9 (0.1% cap on the steps share, mirrored in shader and constants; far
  pull now 65.5 units at the 65536 far plane instead of 8192).
- ~~Extend `ThePullBeatsTheNoiseOfACoplanarSurface` past 1000 units~~: done in b2fbc73c9
  (bounds to 65536 units; fails against the uncapped plant).
- A live capture with a real occluder within the pull distance of an overlay (character
  0.05 units in front of a lit card) would retire the analytic bound; the near-8 run above
  did not frame Tidus.

Owner check: the lit door at 2574x1347.
