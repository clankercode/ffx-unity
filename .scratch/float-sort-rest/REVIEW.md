land with follow-ups
reviewed head e16797909

# Review of lane B315 float-sort-rest

The lane reported `75dbf6ca0`. The head above is that, merged with `ffxu-dev` twice (`9c422352e`, then `e16797909`: two
lane briefs, no code), plus four review commits. After the live checks `ffxu-dev` was merged once more (`530dede03`:
one lane brief, no code), so the branch tip is that merge and holds the same code as the head above:

| commit | what |
|---|---|
| `8b9b0e5cb` | FloatSort orders NaN as Mono's sorts do (a real difference, fixed) |
| `f4fe99f05` | the float-sort guard sees `this.x.Sort()` and `base.x.Sort()` |
| `6ddbd3741` | the cloth cost tests measure the code, not the box |
| `9434e6e4d` | the cut's cost limit leaves room for a starved box |

Evidence (logs, results, scratch probes) is in `.scratch/float-sort-rest/review/`, not in git.

## Findings

**1. NaN: the heap and Mono did not agree (fixed, `8b9b0e5cb`).** Mono's `Array.Sort(float[])` and `List<float>.Sort()`
order through `float.CompareTo`, which puts a NaN before every number. `FloatSort` compared with `<`, with which a NaN
is equal to everything, so the heap left a NaN where it happened to land. Measured in EditMode with a scratch probe:
NaN first in 2000 of 2000 arrays under Mono; with one NaN among nine values the heap put it at the median's index in
236 of 2000 arrays, Mono in 0 (`[3 NaN 1 NaN 2]` came out `[NaN 1 NaN 2 3]` from the heap, `[NaN NaN 1 2 3]` from
Mono; `[NaN 0]` came out `[0 NaN]`). The lane's report said "callers pass finite values" and left it; the answer below
says why it cannot matter in play, but a caller that reads a sorted position would have read a different one, so it is
fixed rather than argued. Both overloads now read the range once for a NaN and, with one found, use Mono's own sort.

**2. The guard did not see `this.x.Sort()` (fixed, `f4fe99f05`).** Its `List<float>.Sort()` rule began at a name with
no dot before it. No file under `Runtime/` uses the form today.

**3. The cloth cost limits measured the box (fixed, `6ddbd3741` and `9434e6e4d`).** See "The timing-test answer".

**4. The ten sites sort as before (no change).** Old and new sort the same range of the same buffer, ascending, with
the same index and length; nothing past the range is touched (tests `FireDetectorMedianIsWhatArraySortGave`,
`FloatSortSortsAnArrayAsArraySortDoes`, `FrameStatsPercentilesAreWhatArraySortGave`).

- `Look/Fire/FireDetector.cs`, `MedianInPlace` (and through it `FireRuntime`'s rolling medians):
  `Array.Sort(buf, 0, count)` becomes `FloatSort.Sort(buf, count)`; the first `count` values.
- `Effects/ClothFallback.cs`, `FitBody`: `proj.Sort(); perp.Sort();` become `FloatSort.Sort` on each; whole lists.
- `Look/ModelDetail/HighDetailClothRetarget.cs`: `Array.Sort(dists)` becomes `FloatSort.Sort(dists, dists.Length)`;
  whole.
- `FrameStats.cs`: `Array.Sort(_sorted, 0, Count)` becomes `FloatSort.Sort(_sorted, Count)`; the first `Count`.
- `Debug/FrameTimeRing.cs`: `Array.Sort(scratch, 0, n)` becomes `FloatSort.Sort(scratch, n)`; the first `n`.
- `Look/Flora/PathRelief.cs`: `Array.Sort(mags)` becomes `FloatSort.Sort(mags, n)`; whole (`mags` is `new float[n]`).
- `Look/Foliage/FoliageRules.cs`: `Array.Sort(keptLum)` becomes `FloatSort.Sort(keptLum, kept)`; whole
  (`new float[kept]`).
- `Look/ModelDetail/LoopSubdivider.cs`: `xs.Sort()` becomes `FloatSort.Sort(xs)`; whole.
- `UI/SphereGrid/SphereGridRegions.cs` (three sorts): `xs.Sort(); ys.Sort(); dists.Sort();` become `FloatSort.Sort`
  on each; whole.

They allocate nothing: `FireDetectorMedianAllocatesNothing`, `FrameStatsPercentilesAllocateNothing` (the two that can
run every frame) and the cloth tests' `0 B` checks pass; the others run at load, bake or report time. With a NaN in the
range `FloatSort` now allocates Mono's comparer, on broken input only.

**5. The exit hook is sound (no change).** See "The exit hook".

## The NaN / zero answer

**Does a caller read a NaN position?** Every site reads a median or a percentile, a position in the sorted range, so a
NaN in the range is read by all of them. One cannot get there in play:

- `FrameStats.Add` drops NaN, infinities and values ≤ 0 before the ring.
- `FireDetector`'s measure medians, `HighDetailClothRetarget`'s distances (the square root of a smallest squared
  distance: a NaN never wins a `<`), `PathRelief`'s magnitudes, `FoliageRules`' luminances and the sphere grid's medians
  are over positions, colours and grid data that the readers make finite.
- Only broken source data brings a NaN: a NaN body vertex (`ClothFallback.FitBody`), a NaN bone matrix
  (`LoopSubdivider`'s hand median), a NaN fire size (`FireRuntime`'s rolling medians), or a NaN frame time, which
  `FrameTimeRing`'s `<= 0` filter does not keep out (a bug report's percentiles would have shown NaN for one such
  sample among 240 under the heap).

**Does a caller read a zero's sign?** No. `-0` and `+0` compare equal in both sorts (`(-0f).CompareTo(0f)` is 0), so
which of them sits where is no sort's to say: Mono's own two sorts of one array give either. Every site takes the value
into arithmetic or a comparison, where the two are one number.

**Cost of the fix** (EditMode, Mono JIT, a scratch bench, least of nine rounds, two runs): the read for a NaN costs
0.009-0.027 µs at 24-64 values, at most 0.11 µs at 240 and 0.8-3.9 µs at 2048: 0-5% of a heap sort in each run. The
heap stays faster than the Mono sorts the sites had: 0.3 against 0.6 µs at 24, 6.2-6.6 against 10.0-10.4 at 240,
83-90 against 206 at 2048.

**Tests.** `FloatSortOrdersNaNAsMonoSortsDo` (a NaN inside the sorted range, arrays and lists: Mono's order bit for
bit; infinities and repeats without NaN or `-0`: the heap's own path, bit for bit) and
`FireDetectorMedianOfNaNIsWhatArraySortGave` (1000 rounds against `Array.Sort`). Both fail on the heap alone.

## The timing-test answer

The limits were fixed in ms (5 a frame, 25 a cut) against an idle box's 0.45 and 10.2-10.9 ms, so on a loaded box they
failed on the load: the limit measured the machine.

Now `LoadFreeTiming` (new, in the tests) runs each cost in five blocks, measures a fixed float loop (3.7 ms) just
before and just after each block, and keeps the block that cost least against the loop's faster reading. Each test holds
the ratio (the cost over the loop) to a few times what an idle box gives: 4x for a frame (0.125, limit 0.5), 5x for a
cut (2.8, limit 14.0).

- idle, whole box: frame 0.49-0.53 ms (ratio 0.13-0.14); cut 10.5-11.0 ms (ratio 2.8-2.9).
- editor kept to two cores: frame 0.72 ms (0.19); cut 15.7 ms (4.2).
- two cores shared with four busy loops: frame 3.34 ms, loop 11.9 ms (0.28, pass); cut 71.3 ms, loop 8.0 ms (8.9,
  pass).
- solver made 10x heavier (`Iterations` 6 to 60, `SettleSteps` 36 to 360): frame 3.74 ms (1.02, **fail**); cut
  106.7 ms (28.0, **fail**).

So a starved box passes where the old cut limit failed (71 ms against 25), and a real slowdown still fails: the same
mutation run also failed `PinsFollowTheSkinAndTheClothSwingsBackToRest`, because a 10x heavier solver behaves
differently, as it should. The mutation run was taken with the cut's limit at 11.2; 28.0 fails at 14.0 as well.

What it does not cancel: a job over worker threads is slowed by a starved box more than one thread is (the cut's ratio
rose 2.1x in the starved run, the loop 2.1x and the cut 4.5x), so the limits leave that room. A bound I first wrote
(the job's processor time over its wall time) did not hold and is gone from the code.

`LoadFreeTimingTests` covers the helper: the cheaper block is kept, and a slow reading of the loop alone does not count.

## The guard

- **It catches a new float sort.** A scratch copy `Runtime/Debug/ReviewGuardProbe.cs` with six Mono float sorts (a
  local array, a `var` array through `System.Array.Sort`, a list, a static field array, a static field list, and one
  of two fields declared in one statement) failed `EveryRuntimeFloatSortGoesThroughFloatSort` with exactly those six
  (`test-probe.xml`: "line 19: local", "27: made", "30: list", "36: Field", "37: FieldList", "38: Two"). Removed after
  the run.
- **No false failure** on int and double sorts, a float sort in a comment or in a string, or a sort through a name the
  file does not declare (the last is also its limit). `TheRuleSeesSortedFloatsAndNothingElse` samples all of these.
- **Allow-list:** four entries with exact counts. `Debug/BenchSamples.cs` (1) and `Look/Foliage/FoliageViews.cs` (1)
  and `Media/MovieView.cs` (1) are called only by self-tests (checked by grep); `Effects/FloatSort.cs` (2) is the NaN
  case this review added.
- **Census:** every other `.Sort(` under `Runtime/` outside the tests is over int, long or double, or has a comparer.

## The exit hook

- **At most once.** One production call: `EffectDrawView`'s static constructor, and `HookVerifyTotalAtEnd` returns at
  once when `_verifyEndHooked` is set. A static constructor runs once per domain; a second static touch adds nothing.
  Tests that call the hook twice get one handler (`TheEndTotalIsLoggedOnceWithTheRunsCounts`) and take theirs off in
  `SetUp` and `TearDown`, so none is left on `Application.quitting` after an EditMode run. Measured in a real editor
  domain: hooked twice, 1 handler.
- **Domain reload:** the handlers are held in a managed field (the tests read it by reflection), which a reload
  rebuilds together with `_verifyEndHooked`. The after-reload half was not run: the batch runner quits after its
  method.
- **Never without the flag.** `Verify` is `GameSettings.Flag("fx-verify")`; the three sweep logs below have no
  `ffx fx-verify:` line.
- **Safe with no view.** The handler reads static counters only.
- **One line per orderly exit.** One handler; `Application.quitting` is raised once, before the teardown. Live: exactly
  one `at the end of the run` line, nine lines after the PASS line.
- **Nothing to throw:** `Debug.Log` of a string of numbers.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (after the first merge, and at `9434e6e4d`, the last code change; the
  second merge added two briefs only).
- `tools/unity.sh test EditMode "FloatSort|...|HighDetailCloth|LoadFreeTiming"` (the prompt's filter plus the helper's
  tests): 310 tests, 309 passed, 0 failed, 1 skipped (`ClothFallbackTests.EveryPartyClothPartIsDriven`, an older skip).
  The two NaN tests fail on the heap alone; the two cost tests fail on the 10x mutation.
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`; `ffxu-build.txt` says commit `e1679790`, `dirty yes` (the
  editor's re-save of three `Settings` assets during the build; restored).
- `tools/xleft.sh --host x-left sync`: `x-left:/data/shared/ffxu-runs/float-sort-rest-review/player (e16797909)`.
- `tools/xleft.sh --host x-left run --headless --timeout 300 -- --selftest-effects-battle --devsave=7 --fx-verify
  --language=en --assume-focus`: exit 0, `ffx selftest effects: PASS`, one `ffx fx-verify:` line:
  `88 captures, 10 blended starts, 0 mismatches (last: 4 draws, 728 vertices) at the end of the run`.
- `tools/xleft.sh --host x-left sweep 7 15 27`: exit 0, `3/3 self-checks PASS; 3 compared; 3 exact map/update
  matches; 3/3 within 12/255` (mean RGB difference 9.142, 6.886, 6.681); saves 7, 15 and 27 each `checkpoint
  matched=True`. The three player logs have no `ffx fx-verify:` line (the flag was off).
- Cleaned: `--host x-left clean --all` removed `/data/shared/ffxu-runs/float-sort-rest-review` (373M);
  `--host x-boss clean` found nothing, in the review's folder and in the lane's own.
- All player runs went through `tools/xleft.sh --host x-left` with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/float-sort-rest-review`, developer saves only. No image was read.
- The starved run held two cores of this box for a minute: the editor and four busy loops were pinned to cores 30 and
  31 (the loops were stopped by their own PIDs when the run ended).

## Evidence (`.scratch/float-sort-rest/review/`)

`test-base.*` (the merged lane head, before the fixes), `test-probe.*` (the guard's red run and the NaN probe),
`test-red.*` and `test-mut10.*` (the NaN tests on the heap), `test-final3.*` (the last green run), `test-mut-final.*`
(the 10x mutation and the heap together), `test-2core.*` and `test-starved.*`, `check-3.log`, `build.log`,
`xleft-sync.log`, `live-selftest.log` and `live-selftest-player.log`, `live-sweep.log`, `sweep-report.md`.

## Follow-ups

1. The guard is lexical: a float collection reached through a name its file does not declare (`state.Xs.Sort()`) is not
   seen. None is missed today (the census above); a rule on types would be the real one.
2. `LoadFreeTiming`'s loop is one thread, so a starved box still raises a job's ratio (2.1x on the cut). A reference of
   the job's own shape (a small Burst job) would cancel that too. Other wall-clock limits could use the helper (the
   `ModdingTests` 109 against 100 ms flake seen after B84 and B70).
3. The editor's domain-reload half of the hook check was reasoned, not run.
