land with follow-ups

# B560 cactuar-cute: review (glm-5.4, medium)

Reviewed `lane/cactuar-cute` after merging `ffxu-dev` (9bf5ea083). No behaviour bug found. Three small fixes, none of
which changes a pixel: one test, two comments, one evidence script path.

## Indicator rules: kept

- **Sheet, clock, fade.** `FrameWidth`, `FrameHeight`, `FrameCount`, `SheetWidth`, `SheetHeight` are still aliases of the
  chocobo's constants (`AutosaveCactuarSprite.cs:22-26`); `AutosaveChocobo.cs` is not in the diff, so the 15 fps clock,
  the 0.2 s fades and the 3-mip trilinear upload are B555's. `Shipped = Look.Button` (`:49`); the game calls only
  `BuildPixels()` (`AutosaveChocobo.cs:798`, `:954`), which draws `Shipped` (`:52`).
- **Worker, no Unity API off the main thread.** The painter uses `Mathf`, `Vector2/3`, `Color`, `Color32` and arrays
  only; B560's new calls (`Mathf.Asin` in `RibsAt`, the joint blend) are the same kind. Each build makes its own `Style`
  and `Painter`; the only statics are `Looks` (4 ints) and the `LightDir` vector. `CreateTexture` stays on the main thread.
- **Zero per-frame work.** Nothing in the diff is on a tick path. `ZeroGcPerFrameWhileTheCactuarIsShown` and
  `FirstDesertShowNeverWaitsForTheCactuarWorker` pass unchanged.
- **Cost when unused.** No look is drawn at start-up and no sheet is built for a look other than the shipped one:
  `StyleFor` builds one style per call and only `BuildPixels(Look)` (tests) asks for another.
- **Scales with UI.** The quad is still sized by `ffxu-autosave.uss`.

## Drawing maths: checked numerically

`.scratch/cactuar-cute/review-harness/run.sh 9bf5ea083 ffxu-dev` compiles the painter of both revisions outside Unity
(stub `UnityEngine` maths, three counting probes in a copy) and builds every look of each:

| revision, look | non-finite | out-of-cell writes | colour into `Blend` | coverage | value into `ToByte` | build (worker, this box) |
| --- | --- | --- | --- | --- | --- | --- |
| HEAD Sprint | 0 | 0 | 0.030..1.000 | 0..1 | 0..1 | 66.6 ms |
| HEAD Button (ships) | 0 | 0 | 0.030..1.000 | 0..1 | 0..1 | 72.8 ms |
| HEAD Plush | 0 | 0 | 0.030..1.000 | 0..1 | 0..1 | 69.9 ms |
| HEAD Haniwa | 0 | 0 | 0.030..1.000 | 0..1 | 0..1 | 77.9 ms |
| ffxu-dev Sprint (B555's shipped sheet) | 0 | 0 | 0.030..1.000 | 0..1 | 0..1 | (old.txt) |

- No NaN or infinity reaches the compositor or the bytes; no write lands outside a cell; `ToByte` never had to clamp.
  Every pixel loop is bounded by `Max(0, …)` / `Min(W - 1, …)`.
- **The sheet is always drawn at 160x128** and minified by mips, so nothing divides by a display size: "tiny size" is not
  an input. The nearest ink is 7 px from every cell edge on every look (the test needs 3).
- **Joint blend** (`:771`): `w = SmoothStep(0.5 + (d1 - d2) / 3)` of two continuous distances, so the normal is continuous
  where B555 had a hard `d1 <= d2` switch. The lerped vector cannot be zero-length: for a right-angle joint
  `n1 . n2 = z1 * z2 >= 0`, and `Normalize` (`:912`, which has no zero guard) is therefore safe. A unit normal keeps
  `Tone` in range.
- **Blush factor above 1** (`:637`): Button reaches 1.079 and Plush 1.115 (`Blush * BlushColor.a`). `Color.Lerp` clamps
  its factor, so the centre simply saturates at the blush colour; the table above shows no colour over 1. No action.
- B555's shipped Sprint sheet and HEAD's Sprint differ at 1020 px in 10 frames, all in the limbs (x 42..121, y 15..87):
  the joint blend, as the report says. Any two HEAD looks differ at 46,000 px or more.

## Tests

- The three sheet tests moved from `[TestCase(0..2)]` to `[TestCaseSource]` over `Looks`. Thresholds are unchanged and
  every look has headroom: opaque 4747..5314 (needs > 3500), green 2974..3359 (> 2000), dark 1220..1575 (> 900),
  changed px 2264..5955 (> 1200), edge 0.
- The shipped look's cell size and frame count were already asserted (`CactuarSheetHasGreenAnimatedFramesWithDarkOutline`,
  `CactuarSheetIsTheShippedLookAsAMippedTrilinearTexture`). What was not: that `Looks` covers the enum. REPORT.md says a
  new look "needs no new test case", but it does need a `Looks` entry, and a look missing there would have had no sheet
  test at all. Fixed in d9d44b300: `CactuarLooksCoverTheEnumAndTheGameDrawsOnlyTheShippedOne`
  (`AutosaveChocoboTests.cs:423`) holds `Looks` to the enum, checks `Shipped` is in it, that `BuildPixels()` equals the
  shipped look's sheet and no other look's, and that width, height and frame count equal the chocobo's.

## Runs (local editor, `FFXU_UNITY_HOST` unset)

- `python3 -I tools/check-test-filter.py "AutosaveChocobo|Autosave|AllocationWindowsRuleTests|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard"`:
  ok, selects `AutosaveChocoboTests`.
- `tools/unity.sh check`: `FFXU compile ok` (editor fallback: "Quick compile unavailable (no project-file stamp)").
- `tools/unity.sh test EditMode "<that filter>"`: 81 passed, 0 failed, 0 skipped, 14 classes
  (`.scratch/unity-EditMode.YUkJg4nB.xml`); `AutosaveChocoboTests` 26 of 26, including the new test and the 0 B/frame
  and no-wait tests. Logs: `.scratch/cactuar-cute/logs/review-{run,check,test}.log`.
- `python3 -I tools/check-privacy.py`: clean before each commit.
- Not run: player runs (not needed here); the x-left editor; no image was read (the lead judged the look).

## Fixes

- d9d44b300: the look-coverage test above.
- b6070661b: the painter's section comment still listed "speed lines" above `DrawShadow` (B560 removed them) and the file
  header and class summary described only B555's Sprint; both now say B560 ships Button and why the other looks exist.
  `.scratch/cactuar-cute/live-clip.sh:5` began with a hard-coded worktree path (RULES 4); it now cds from its own
  location. The two `.scratch/cactuar-cute/*.sh` scripts are referenced by no game code (`git grep`).

## Follow-ups

1. **Lead, on landing.** `docs/lanes/BACKLOG.md` (the B555 entry) and `docs/lanes/OWNER-CHECKS.md` (check 499) still say
   the desert shows the Sprint design. B560 ships Button; an owner check for the cuter look belongs beside 499.
2. **Gallery index.** `ffxu/galleries.html` lists `cactuar-autosave` and not `cactuar-cute` (0 mentions).
3. **Optional, next time the body is tuned.** `SdBody` and `HalfWidth` divide by `h = BodyHeight - BottomRadius -
   TopRadius` (`:486-503`): Button's `h` is 4 (Plush 7, Haniwa 15, Sprint 22.5). A ball style (`h` = 0) would be NaN
   everywhere; the sheet tests would go red, so nothing ships, but a floor on `h` would make it a style error, not a
   blank sheet.
4. **Optional, art.** The wrist and ankle still switch hard between the hand's sphere normal and the forearm's cylinder
   normal (`:767`), as in B555. B560 blended only the elbow and knee; the same blend would finish the set.
5. `Looks` (`:44`) is a mutable array that only tests read. Harmless; a read-only wrapper would make that a rule.
