land with follow-ups
reviewed head e1ae08a71

Independent review of B327 gcpause-test (glm-5.4, medium): the lane as delivered at 255066703, `ffxu-dev` merged
twice as it moved (e1f9f1e0b at 3d70d2f2b, e515a2bd5 at e1ae08a71), two test-only fixes (0caa5b737, 9ea777816).
No image opened. No player run: the player did not change.

## The player: no behaviour changed

`GcPauseWatch.cs` at `ffxu-dev` against HEAD, `Loop()` line by line:

- Floor: `minStall = Frequency / 5000` at each spinner start became `MinStallTicks = Frequency / 5000`, once at type
  init. The same number.
- First count: a thread-local `collections` became `_state.Collections`, read at the same place (after the test delay,
  before `_ready.Set()`). Only the spinner reads it.
- `if (stall < floor) continue;` is as it was, so `GC.CollectionCount(0)` is still read only after a long stall, now
  as `Count`'s argument.
- Rules: count equal, an other stall, the count not remembered; count changed, a pause: count remembered,
  `Pauses++`, `PauseTicks += stall`, the longest kept when greater. The old CAS loop on `_longestTicks` is a plain
  compare on the one writer's state.
- Publish order: `_pauses`, `_pauseTicks`, `_longestTicks`, then `_otherStalls`, as `Read()` saw before.
- `Start()`, `Stop()`, `Read()`: as before, plus `_state = default;` and the test seam `if (NoSpinnerForTests)
  return;`. The two callers (`FoliageRuntime.BeginGcWatch`, `HairPrepCost.WatchGc`) are untouched.

What differs beyond wording: a long stall now publishes four counters with `Interlocked.Exchange` (an other stall was
one `Increment`, a pause three or four locked operations). That is on the Lowest-priority spinner only, at most 5,000
times a second, in dev builds with the watch on. `Step` and `Count` allocate nothing; nothing was added per frame.

## The tests against broken `Step`s

My runs, one `tools/unity.sh test EditMode GcPauseWatch` each (`review/apply.py`: the implementer's 12 mutants and one
of mine outside `Step`; the file restored and compared after each):

| broken | as delivered | after the fixes |
|---|---|---|
| `short-stall-swallows-the-count` | 3 of 7 Step tests fail | not rerun |
| `verdicts-swapped` | 7 of 7 fail; the smoke test **passed** | 8 of 8 fail |
| `never-counts` | 7 of 7 fail; the smoke test skipped | 8 of 8 fail |
| `floor-is-2ms` (mine) | not run: no test named the number | 4 of 9 fail: the new test and three with 1 ms stalls |

The `never-counts` line's "as delivered" is the implementer's run (`skip-only/`); I did not repeat it before my fix.

Not every Step test fails on every broken `Step`, and it should not (a test of long stalls says nothing about a short
one). What holds, in the implementer's `mutants/MATRIX.md` (re-read) and in the two I ran: each of the 9 broken `Step`s
fails the suite, by 3 to 8 tests, and each Step test fails on at least 5 of the 9.

## The smoke test

When it does not skip, it asserts: `Start` came back between 150 ms and 2 s (it waited for the spinner's first
count); a collection was counted after the collect began; its time is over 0; the longest is within the total and
under 5 s.

1. **Fixed, 0caa5b737: it skipped where it could fail.** It skipped whenever no pause was counted, even when the
   spinner had taken long-stall turns after the collect. Against `verdicts-swapped` it passed in my run, on an other
   stall from before the collect that such a `Step` counts as a pause. With the rules right, the first long-stall
   turn after a collection sees its count. It now skips only when the wait saw no long-stall turn after the collect,
   and fails otherwise. Two readings keep a busy box from failing it: pauses counted before the collect are the
   baseline (in 2 of 198 probe repetitions the spinner had published its pause before the test thread's first
   reading after the collect), and other stalls counted by the end of the collect are left out (the collector stops
   the spinner about 8 ms after it is asked to, and the spinner had a stall of its own in that time in 2 of 198).
   Without the second reading this fix would fail about once in 5,000 runs at that hour's load (7 to 12).
2. **Not fixed here, a player change: the spinner has a gap, and it is what the old test tripped on.** A turn is
   timed from one clock reading to the next. Between a turn's second reading and the next turn's first nothing is
   timed, and the collector stops the spinner wherever it is. A temporary run (100 forced collects with the
   spinner's turns counted; the counter and its test are removed again and the tree checked clean): with the loop as
   it is, 98 seen and 2 missed, the spinner turning 800,000 times in the 702 ms after the collect without one stall
   of 0.2 ms; with each turn timed from the previous turn's last reading, 100 of 100 seen. The collect lasts 260 to
   300 ms. Release 173's failure (one in about 33 releases since 141's fix, at load 12 to 14) fits this rate better
   than a spinner left unscheduled for 2 s. B327's skip covers it, so no release fails on it.

`tools/release.sh` runs `tools/unity.sh test` with no filter (line 254), so no category is excluded, as the report
says.

## Runs

`tools/unity.sh test EditMode "GcPauseWatch|AllocCounter|BenchProbe"`, the machine as it was, no load of mine
(load 2 to 12 on 32 cores):

- As delivered (da82cafd2): 6 runs, 13/13 each, 0 skipped, 0 failed. 26 to 387 s; one waited 5.5 min behind another
  lane's player build.
- With the fixes (9ea777816): 6 runs, 14/14 each, 0 skipped, 0 failed. 26 to 120 s.
- Merged head (e1ae08a71): 1 run, 14/14, 0 skipped, 0 failed.
- `tools/unity.sh check`: `FFXU compile ok`, exit 0, on 9ea777816 and on e1ae08a71. `tools/check-privacy.py` clean
  before each commit.

## Follow-ups

1. Time each turn of `Loop` from the previous turn's last clock reading: two lines, a player change (2 in 100 pauses
   more counted). Shown 100 of 100. After it a skip of the smoke test means only "not scheduled".
2. A skip still hides a watch that stays silent: a `Loop` that never calls `Count` or times its turn wrongly, a
   `Count` that publishes nothing. And no test pins the spinner's first count: a `Loop` that forgot it would count
   one false pause at each start, which only a busy box would show.
3. `BACKLOG.md`'s B215 flake note (releases 141, 164, 169, 173) can get its "done by B327" line, with the cause of
   173 as in finding 2.
4. The implementer's, which stand: `Read()` publishes a pause's count before its time; `Start()` joins a stopped
   spinner without a timeout; whether other timing tests take `[Category("Timing")]` is a convention for RULES.

## Left in `.scratch/gcpause-test/` (4.8 MB)

The implementer's files as they left them (and their 36 result files under `.scratch/`). Mine: `review-runs.sh`;
`review/` (the mutation script, the stage scripts, the check logs, the commit messages); `review-asis/`,
`review-fixed/` and `review-merged/` (the 13 runs, logs and results); `review-mutants-before/`, `-after/`,
`-floor/`; `hole-probe/` (the patch, its test, `gap.txt`, `tiled.txt`). The worktree's `Library` (2.3 GB) is left
for whoever lands the lane.
