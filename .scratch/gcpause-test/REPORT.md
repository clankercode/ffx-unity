ready 255066703

## What changed

- `GcPauseWatch.Step(long stallTicks, int collectionCountNow, ref State s)` (`Runtime/Debug/GcPauseWatch.cs`,
  `f37db4f59`): the spinner's rules as a pure function of one turn. A stall under 0.2 ms is `Ignored` and the count is
  not looked at; a long stall whose count is unchanged is an `OtherStall`; one whose count rose is a `Pause`
  (counted, its time and the longest kept).
- `Loop()` measures a turn and calls `Count(stall, GC.CollectionCount(0))`, which runs `Step` on the spinner's memory
  and brings the counters `Read()` gives up to it. The player counts as before: same floor, same rules, the count is
  still read only after a long stall, the counters are published in the same order.
- Two seams for tests: `NoSpinnerForTests` (`Start` resets the counters and starts no thread) and `Count`.
- Tests rewritten (`edd1edb5b`, skip wording `32b2f5237`): 7 drive `Step` with made-up numbers (no sleep, no
  spinner); 1 smoke test keeps the real thread. `255066703` merges `ffxu-dev` at `c1af1aafc`; nothing of this
  lane's changed there.

## Each test against a broken `Step`

9 broken `Step`s and 3 breaks outside it, one `tools/unity.sh test EditMode GcPauseWatch` each
(`mutants/summary.txt`; `mutants/apply.py` has each break; the file was put back after every run, `RESTORED OK`).

| test | pins | broken `Step`s it fails against (of 9) |
|---|---|---|
| `ACollectionIsSeen` | a long stall with a new count: 1 pause, its time, the longest; the count is remembered | 5 |
| `AShortStallIsIgnoredAndItsCollectionIsSeenByTheNextLongStall` | under 0.2 ms counts nothing; 0.2 ms exactly counts, and sees the collection | 6 |
| `AStallWithoutANewCollectionIsAnotherStall` | an other stall is counted, no time kept; a later collection is still seen | 5 |
| `TheLongestStaysWithinTheTotalOverManyTurns` | 20 runs of 2,000 turns against counters kept by the rules | 9 |
| `ReadGivesWhatWasCountedInMs` | `Count` then `Read()`: pauses, ms, longest (not the latest), other stalls | 9 |
| `StartingAgainWhileItRunsKeepsTheCount` | `Start` while running changes nothing | 7 |
| `StopThenStartCountsAgain` | a restart gives zeros and a forgotten count | 7 |
| `TheSpinnerSeesACollectionItRunsThrough` (smoke, `Timing`) | the real thread: `Start` waits for the first count; the collect is seen | 1 (`total-not-kept`) |

The 9 breaks: never counts a collection (the flake's own symptom, 0 pauses); a short stall counts; an other stall is
dropped; a short stall swallows the count; a collection forgets the count; the longest isn't kept; the longest is the
latest; the total isn't kept; the two verdicts are swapped. Each rule test fails against `never-counts` and against
5 to 9 of the 9 (`mutants/MATRIX.md`). The smoke test is skipped, not failed, against a `Step` that counts no
collection: by design it never fails on a spinner that saw nothing. It fails where it should: `total-not-kept` (a
pause with no time) and `start-does-not-wait` (outside `Step`: `Start` no longer waits for the first count, release
141's flake). Also outside `Step`: `restart-keeps-the-counters` fails `StopThenStartCountsAgain`;
`restart-keeps-the-memory` fails it and `StartingAgainWhileItRunsKeepsTheCount`.

## 20 runs under load

**20/20.** `.scratch/gcpause-test/load20.sh 20` started 20 busy loops (nice 10, PIDs in `load20/load.pids`), ran
`tools/unity.sh test EditMode GcPauseWatch` 20 times, then stopped the loops by those PIDs
(`load-off: stopped 20, still running 0`; none is left). Every run: exit 0, `total="8" passed="8" failed="0"
skipped="0"`, 38 to 114 s. Load average on 32 cores: 35 to 44 during the runs (progress build 174's native tests,
EditMode and player builds ran at the same time), so above 30, where other projects' live tests pause, for about 18
minutes. The spinner was not starved once at that load.

That a starved spinner can't fail a run was shown separately: with `never-counts` and only the smoke test selected,
the run is `total="1" passed="0" failed="0" skipped="1"`, exit 0 (`skip-only/results.txt`).

## `Timing` and release.sh

`tools/release.sh` excludes no category: it runs `tools/unity.sh test` (the whole EditMode suite, no filter), and
nothing under `tools/` reads a category. So the smoke test runs in every release and can only pass or be skipped
(`Assert.Ignore`, counted under skipped). Its reason says what was seen and what it can mean, a busy box or a broken
`Step`.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` before the first commit, and again on the merged tree.
- `tools/unity.sh test EditMode "GcPauseWatch|AllocCounter|BenchProbe"`: 13/13, 8 here and 5 unchanged.
- `python3 -I tools/check-privacy.py`: clean before each commit.
- Not run: the full EditMode suite, a player build, the sweep (no player path changes behaviour), IL2CPP.

## Follow-ups

- `BACKLOG.md`'s B215 flake note (releases 141, 164, 169, 173) could get a "done by B327" line; not mine to edit.
- `Read()` publishes a pause's count before its time: for a few ns a reader can see 1 stop with 0.00 ms
  (`HairPrepCost`'s line). Left as it was to keep the player's behaviour; publishing the time first would close it.
- `Start()` joins a stopped spinner before a restart; under starvation that waits for its next turn (as before).
- Whether other timing-dependent tests should take `[Category("Timing")]` is a convention for RULES or dev-tools.md.

## Left in `.scratch/gcpause-test/` (2.9 MB)

`REPORT.md`; the scripts (`load-on.sh`, `load-off.sh`, `load20.sh`, `mutate.sh`, `final.sh`, `commit.sh`,
`mutants/*.py`), so the runs can be repeated; the evidence: `check-*.log`, `baseline-1.*`, `mutants/`,
`mutants-after-wording/`, `skip-only/`, `load20/`. The worktree's `unity/FFXUnity/Library` (2.3 GB) is left for
whoever checks the lane next.
