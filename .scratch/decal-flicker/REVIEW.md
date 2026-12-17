land with follow-ups

# B503 decal-flicker, split round: review and fix (2026-12-17, glm-5.4, medium)

Lane `lane/decal-flicker`, implementer ready at `227a37d99`; reviewed tree `8667eea72` plus this file. `ffxu-dev` was
merged first (`790cc06af`, no conflicts, nothing to resolve). No player run and no picture was taken: the lead had
checked the owner-pose still and the confirm run. Every finding that needs a live run is under follow-ups.

File:line below are at `227a37d99` unless a commit is named. Paths are under `unity/FFXUnity/Assets/FFXU/`.

## Steps that failed, as the lead asked to be told

1. The red run for the isolation test (before any fix) failed at compile, exit 6: my new test file had lost
   `using FFXU.Runtime;` (`review-red-compilefail.log`). I fixed the test and ran the same step again before anything
   else: red as intended (`review-red.log`, `.scratch/unity-EditMode.ZXrQfzaM.xml`, 5 passed / 1 failed).
2. `tools/unity.sh check` failed, exit 1: one compile error, `CS1503` at `DecalFlickerSelfTest.cs:385`, in my own
   commit `b62fbc9e3` (a concatenated string is no `FormattableString`; `review-check-compilefail.log`). I did not
   run the tests. Fix `8667eea72`, then the same step again: `FFXU compile ok`, exit 0 (`review-check.log`, after
   about 20 minutes in the build lock).

## What I checked and found right

- **Production inertness.** Nothing in the game writes either hook. Every writer under `Assets` is the probe, the
  EditMode isolation or the order-bound test (`grep -rn "PinOrbitForTest\|TestHide" --include='*.cs'`). The probe
  starts only under `--selftest-decal-flicker` (`RuntimeInitializeOnLoadMethod`, `DecalFlickerSelfTest.cs:114-119`).
  Stop, quit and teardown destroy the component: `OnDestroy` now clears both hooks (was missing, F2).
- **Cost with the hooks off.** `EffectDrawView.Rendering.cs:527` is one static bool read per draw inside the existing
  `if`; `CameraModes.cs:675` and `:681` are two bool reads per Third frame. No LINQ, closure, string or exception.
  `DepthBufferStep` had no caller at all, so none per frame (F6).
- **The pin math.** Pinned branch (`CameraModes.cs:678-690` at HEAD): `at = wanted`, where `wanted` is
  `CameraMath.Orbit(_pivot, _yaw, pitch clamped to -10..70, h * ThirdBoomHeights * _zoom)`; `_boom = full`,
  `BoomPulledIn = 0`. The shared tail (`:706`) scales `at` by `min(_boom, full) / full` = 1, so the camera is put
  exactly on the posed orbit. Zero distance (`full <= 1e-4`): `LookRotation` of a zero vector warns, the same
  degenerate case the ordinary path has. NaN input gives NaN output and a warning, as before; the probe's own checks
  are written so a NaN fails them (`!(x <= tol)`). **Ordinary path unchanged:** against the merge base the else branch
  holds the same statements in the same order (`git diff ffxu-dev...HEAD -- Runtime/Cameras/CameraModes.cs`); what is
  new is the `if (!PinOrbitForTest)` gate and the branch.
- **`OwnModeNear` really is** the near plane FFXU's own camera modes draw with, and the floor under the game camera's
  own value: its only use is `NearFor` (`StateView3D.cs:348` at HEAD), which returns it when `gameCamera` is false,
  clamps the game's value into `[OwnModeNear, 100]`, and returns 1 when the game's value is unknown. The room graph's
  debug cameras set 0.4 themselves and never reach `NearFor`.
- **The census number.** Re-derived from the rows of `.scratch/decal-flicker/census-all.txt`: 224 room rows, 180 with
  ranked clusters, 25,832 clusters; `census-rooms.txt` has `omeg00 coplanar_pairs=12188`. The census itself was not
  re-run (224 GLB exports); its scripts are Python in ignored scratch, not in the diff (F6).
- **The disc is on the glyph's ray.** Rebuilt from the probe's own defaults (eye, rotation, bbox centre at viewport
  (0.391, 0.738), 31 units at fov 31°) the glyph point comes out at (-596.51, -301.38, 493.03) against the constant's
  (-596.09, -301.25, 493.08); through the 50° Third camera it lands at viewport (0.435, 0.642), the report's
  (0.43, 0.64). The alarm I raised first, that the disc was mirrored off the glyph, was wrong (F13 says why).
- **The lane's own fail-first evidence exists**: `verdict-fail-first.xml` (4 tests, 3 failed on the old verdict).

## Findings and fixes

**F1. `RealDataIsolation` reset neither hook** (`Tests/EditMode/RealDataIsolation.cs:168-231`).
`EffectDrawView.TestHide` is a static that every effect draw reads: left set by any test, every later test's effects
vanish. `PinOrbitForTest` lives on the `CameraModes` instance, which outlives a test. Red test first `11e405ad9`
(`ZZTestHideIsClearWhenTheNextTestStarts`: "Expected: False But was: True"), fix `a746e1104` (both reset in
`ResetRuntime`, `RealDataIsolation.cs:212-215`).

**F2. The hooks could stay set** (`Runtime/SelfTests/DecalFlickerSelfTest.cs`). `ThirdClip` set the pin at `:253` and
cleared it at `:368` on the normal path only: the four FAILs after the pin (`:259`, `:269`, `:276`, `:280`) and any
exception left `CameraModes.Third` on a frozen orbit. `TestHide` was set and cleared with nothing between but trust
(`:296-300`, `:461-464`): an exception, or the coroutine dying between the two lines, held back every effect draw for
the life of the process. The owner-mode solo-draw loop (`:510-513`) could leave other renderers disabled; the pulse
block (`:597`) always restored the look to Remastered and never on an exception. No `OnDestroy`. Fix `b62fbc9e3`:
`ThirdClip` is now a wrapper, `try { yield return ThirdClipPinned(modes); } finally { … }` (`:257-274`), both
`TestHide` probes sit in try/finally (`:355-362`, `:529-535`), the renderer, look and speed restores are in finally
blocks, and `OnDestroy` (`:167-173`) clears both hooks.

**F3. The third-mode contrast probe read its "hidden" frame before that frame rendered** (`:294-301`). After
`yield return null` (`:297`) the coroutine resumes in the next frame's update phase, before LateUpdate and rendering,
so the grab at `:299` read an older back buffer. A whole frame with 0 px changed is also what two reads of one image
look like, so "pixel-identical" (REPORT (6.3), (6.4)) proved nothing about what draws the glyph. Fix `b62fbc9e3`:
both frames are read after `WaitForEndOfFrame` (`:351-363`), and the log line says "inconclusive" when the hide
changed no pixel anywhere. Also: `TestHide` holds back the effect draw loop only. Always-at-×1 parts (active above
×1, so at the owner's ×2) are not hidden; the line now reports how many were live. Whether the hide reaches the
frames is unverified until a live run (follow-up 1).

**F4. The ordinary Third path computed one value for the pinned one** (`Runtime/Cameras/CameraModes.cs:677`,
overwritten at `:695`). Fix `348181137`: each branch computes its own.

**F5. The `OwnModeNear` comment was not true** (`Runtime/StateView3D.cs:343`: "The floor for every camera's near
plane"). Fix `9a0151816`: the wording under "What I checked and found right".

**F6. `DepthBufferStep` was dead production code** (`Runtime/StateView3D.cs:334-341`): no caller in the landed tree.
The census is not in the diff, and the self-test never called it; only the parked branch's tests do. REPORT (7)'s
table row ("called only by the census/self-test") and "Kept from this lane: the census tool" were wrong. Fix
`9a0151816` (deleted; it stays at `27f86f961`), docs `48ebfcf39`.

**F7. Third mode could PASS without the pin holding or the camera moving.** The pose loop (`:254-264`) measured
only the offset along the view direction and logged it (`:261`), never failed on it. The verify grab (`:275`) did not
wait for the frame. The viewport test (`:279`) let a NaN through (every comparison false). The rows had no pose
column (`:325`), and PASS needed only frame counts (`:330-352`). A pan that never turned the camera, a pin that let
go, or another camera drawing all passed. Fix `72f597d51`: a gate FAILs when the pinned camera is more than 0.25
units off the owner's eye (`:318-321`); every captured frame must have Third as the drawn mode, the same
`Camera.main`, and the camera within 0.25 units of the orbit the probe posed (`PinnedPoseVerdict`, `:1182`), computed
with the same `CameraMath.Orbit` the camera uses (`PosePinned`, `:804`); `pose_err` is a column of `third.tsv`; the
viewport test is NaN-safe.

**F8. PASS after FAIL.** A clip that FAILs before it registers an expected count (owner mode's "no cyan glyph" is
one) returned with `_expected` empty, so `ShortClipVerdict` was null and `Run()` went on (`:203-218`): `PASS (0
clips)` and a second quit with code 0. Found by reading, not reproduced live. Fix `b4f287aa3`: `if (_done) yield
break;` after the clips (`:232`), and a run that counted no clip FAILs (`NoClipVerdict`, `:1173`; boom mode excepted,
its rows are in `booms.tsv`).

**F9. Restore of speed and look.** `:198` and `:206` wrote a hard-coded ×1 back whatever the player ran at. Now the
speed the run had goes back, and only if the probe changed it (`b4f287aa3`); the look goes back to the one the run
had (`b62fbc9e3`, with F2).

**F10. `docs/dev-tools.md` documented 8 of the probe's 13 flags** (no `--flicker-rot`, `-fovy`, `-pan`, `-dolly`,
`-speed`), and not what third, owner and boom mode write. Fix `48ebfcf39`.

**F11. REPORT.md had dropped the round-5 sections it refers to** ("unchanged from round 5", and they were not in the
file). Restored as an appendix, `48ebfcf39`.

**F12. Claims stronger than the evidence** (REPORT.md `:3`, `:11`, `:37`, `:56`, `:64`, `:69`, `:77`):
- "No coplanar draw pair at the glyph" rested on the F3 probe, and the census lists 12,188 coplanar pairs in omeg00.
- "Under the owner's exact conditions": camera, pose, speed and API match; the game state does not. Every
  still-camera zero was taken after the one-shot settle fade, glyph dim (crop max g 44); the owner's frame has the
  glow on (g 96-192).
- "FovY 31°" with the Third camera: Third draws at 50° (`CameraModes.ThirdFov`). Owner mode is a third view, the game
  camera at the owner's eye, which is where 31° belongs.
- The solo-draw "0 glyph px" was taken after the fade too.
Wording corrected in REPORT.md and BACKLOG.md (`48ebfcf39`). The measurement itself is follow-up 3.

**F13. Unused constants with a wrong doc**: `GlyphVpX/Y/Dist` said the bbox centre was viewport (0.391, 0.263). 0.263
is the top-down reading of a capture whose rows count from the bottom (0.738); "measured 31 units" is OwnerMode's
no-collider fallback. Nothing reads them. Fix `0e7e267b2`.

**Tests.** `20f667f75` adds the rule tests for F7 and F8 and the wiring tests for F2 and F3
(`Tests/EditMode/DecalFlickerVerdictTests.cs`, 12 tests). F1 went red test, fix. For F2, F3, F7 and F8 the fix came
first and the tests after; the mutation run below is the red evidence: each guard removed, the tests that guard it
fail.

## Follow-ups

1. **Live run needed: the contrast probe's positive control.** Nobody has run the probe since F3. The third-mode line
   must come back either "inconclusive" or with a real whole-frame change; until then what draws the omeg00 glyph
   is open, and the parked branch `lane/decal-flicker-nearfor-coplanar` is neither confirmed nor ruled out.
2. **Live run needed: third mode on the landed tree.** The eye gate and the posed-orbit rule (F7) have no live
   evidence; the EditMode tests cover the rule functions and the wiring by source text only. If 0.25 units is too
   tight for the real boom, third mode will FAIL "N of M third-person frames were not drawn from the posed orbit",
   and that is a finding about the pin, not noise.
3. **Live run needed: the state the owner saw**, glyph glow on. The zeros in (6.1) are for a dim glyph.
4. Third mode has no brightness gate: it checks geometrically that the glyph point is in view and logs the crop's
   brightness, but cannot FAIL on "the crop shows no glyph". Owner mode has the cyan test. A gate calibrated from the
   logged disc glyph px would close it.
5. `TestHide` leaves always-at-×1 parts drawing. At ×2 one of them could still be in the "hidden" frame. Hiding them
   too needs a second hook.
6. An exception inside the probe's coroutines leaves no FAIL line (Unity logs it and drops the coroutine). The hooks
   and the restores are now safe, but the run then ends only by the runner's timeout. The B128 stall rule, or a log
   hook as `RoomAnimTest` has, would name it.
7. The census is not in the tree: Python in ignored scratch (`scripts/census-all.py`, `export-all.sh` with hard-coded
   paths), which `tools/wt.sh rm` keeps under `.scratch/landed/decal-flicker/`. If it is to be re-run, it belongs
   under `tools/`.
8. The disc's world distance is unverified: 31 units along the ray is exact for the still clip (the disc is on the
   glyph's ray) and approximate in size under pan and dolly.
9. The wiring tests pin source text (the wrapper, the try/finally shape). Renaming `ThirdClipPinned` or reformatting
   those lines turns them red for no reason. Deliberate, since the rules are wiring; noted so nobody hunts a bug.

## Checks

- Names: `python3 -I tools/check-test-filter.py "<filter>"` gives `check-test-filter: ok`; the one new class is
  `FFXU.Tests.EditMode.DecalFlickerVerdictTests`.
- `tools/unity.sh check`: failed once (step 2 above). Re-run on `8667eea72`: `FFXU compile ok`, exit 0
  (`review-check.log`).
- `tools/unity.sh test EditMode "<filter>"`: exit 0, `.scratch/unity-EditMode.35GCpBaK.xml`: 368 total, 364 passed,
  0 failed, 4 skipped (`EffectsWireTests.ScreenOverlayBlendsInGamma`, ignored before this review). In it
  `DecalFlickerVerdictTests` 12 of 12. Tree clean after the run, nothing to discard.
- Mutation run (extra, mine, nothing committed): `review/mutate.py` breaks seven guards in the probe's source at
  once, then `tools/unity.sh test EditMode "DecalFlickerVerdictTests"`: exit 8, `.scratch/unity-EditMode.eg7XydPi.xml`,
  3 passed, 9 failed, each on the guard it watches. The file was restored with `git checkout --` (tree clean).

  | guard removed | tests that go red |
  |---|---|
  | `PinnedPoseVerdict` returns null | `AThirdFrameOffThePosedOrbitFails` |
  | `NoClipVerdict` returns null | `ARunThatCountedNoClipFails` |
  | `if (_done) yield break;` gone | `ThePassLineFollowsTheFailCheckAndEveryVerdict` |
  | owner-mode `TestHide` cleared outside a finally | `EveryTestHideIsClearedInAFinally` |
  | third-mode hidden frame read with `yield return null` | `TheHiddenFrameIsReadAfterItRendered` |
  | the pin set a second time, outside the wrapper | `TheOrbitPinIsSetOnlyInsideTheClearingWrapper` |
  | `ShortClipVerdict` passes short clips again | `AOneFrameClipFails`, `AMissingClipFails`, `AShortBoomSweepFails` |

  Still green, as they should be: `FullClipsPass` and the order-bound pair. The isolation rule's red is the F1 run.
- `python3 -I tools/check-privacy.py` at this file's commit: clean.

## Implementer quality

The probe is a careful instrument: the verdict rule is a pure function with its own fail-first tests, the census is
real work, and the split left product drawing identical to `ffxu-dev`, with the fix attempts reverted cleanly and
parked behind a pointer. The weak spot is the edge of the verdict: hooks without finally, a PASS after a FAIL, a
contrast measurement read before its frame rendered, and report wording ahead of the evidence (fov, glow state,
"no draw pair"). I also committed one line that did not compile (step 2 above): compile before commit.
