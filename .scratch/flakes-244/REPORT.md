ready 712e406e0

# B543 flakes-244: report

## Built
- **LeastBytes judge** (`Tests/EditMode/Allocations.cs`): automatic collections are held off while a measurement is
  open, and a window a collection ran in is asked again, not judged. Cause: the editor's counter is process-wide; the
  per-thread `GC.Alloc` sampler let another thread's single counts through beside a collection. The hostile test
  makes one uncounted call first: run alone in a cold editor, it counted its own first window (97776 B).
- **Save-editor self-tests**: a half-built read is "not yet" (asked again within a bound; the FAIL line says why), and
  `SelfTestSteps` ends with a FAIL line on a throw, a run-out of time, an end without a verdict, a throwing fail
  callback or an inactive host. Seven converted, `SaveEditorSelfTestRules` guards them, two RULES bullets. Release
  244's hang: a one-byte growth of the `abilities:0` answer gave an empty object; Unity stopped the
  coroutine silently.
- **Reload leak test**: `Garbage.AliveAfter` collects a bounded number of rounds with a 20 ms breath.

## Checks
- `tools/unity.sh check` OK; `check-test-filter` ok; quickcsc OK.
- Brief's filter on 712e406e0 (ffxu-dev ec6664d88 merged): 648 tests, 647 passed, 0 failed, 1 skipped.
- Live on x-left (player 487e015de): release's save-editor check PASS; a 3 s limit gives a FAIL line in 3.6 s, exit 1.

## Red rates
- Hostile test, its own shape: before 7/150 at low load, 7/2000 at the machine's load; after 0/3999 at load 17-21,
  0/999 under 12 burners (95% bound 0.06%), 0/3000 with the collector held the whole run.
- Reload test 100/100 and 40/40 under burn; plate test not reproduced (0/350), passed under burn twice.

## Not solved
- A harsher loop (one thread allocating 17 s, 62 collections) still turns a round red when two single counts land in
  consecutive windows: 1/20000 and 1/40000; the judge cannot tell them from one object per call.
- An explicit `GC.Collect()` under the hold is unverified.
- 131 other Runtime self-tests still start their own coroutine.

## Next lane
- Dev-tool candidates (kept here by `wt.sh rm`): `quickcsc.py` (Unity's Roslyn on the Bee response files; caught a
  compile error before an editor run), `burn.sh` + `diag-run2.sh` (burn loops by exact PID, only while the run's
  editor is up).
- `ModWindows.cs` still says the assembly has no InternalsVisibleTo for the EditMode tests.
- Evidence: `shape.out`, `final*.out`, `gate-3.out`, `diag/`, the 16:38 and 16:39 logs in `.scratch/xleft/`, and
  `.scratch/release-245-checked.md`, `release-245-try2.log`.
