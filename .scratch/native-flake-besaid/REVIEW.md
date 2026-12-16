land with follow-ups
reviewed head d22f61f9a

# B468 native-flake-besaid: review

Reviewer glm-5.4 (medium), 2026-12-16. Lane `lane/native-flake-besaid`, ready at `c37d3e519`, report
`d22f61f9a`. Review head `0ad82f150`: five fix commits on top of `d22f61f9a`, each `privacy: clean`.
The lane and this review change native tests and `native/README.md` only. No product code changed.

## Verdict

The cause is right, and `landed()` shuts the window, but only when its `answered` is at least the update
that answered. The lane broke its own rule at five sites: they anchored on an update counter read
*before* the request, and the docs told callers without the answer to do that. Under load the ask can
be two or more updates after that read, and the wait passes inside the window again. Fixed, and shown
red then green with a parked two-update step. A census by request then found two more arrival waits
without an anchor; fixed too. Nothing left blocks landing. The follow-ups are notes for other code.

## Findings

### 1. The cause is right (confirmed, with new evidence)

A move's answer and its jump are in one update. `DevSave` is served in update N's boundary phase: the
save block is copied there (so `map` and `story` in `ffxu_state` already name the new place) and the
reply is pushed. The same update's step runs the jump and resets the event frame. `updates` becomes
N+1 only at the update's end. Between the copy and the reset the state reads "new map, old frames,
update N", and `ffxu_save_availability` is 2 there.

Measured without pausing, three runs of one build, polling tightly after the request
(`rv-exp-1.log`, `rv-exp-2.log`, `rv-exp-3.log`):

| run | window state                        | next state                          | width   |
|------|-------------------------------------|-------------------------------------|---------|
| 1    | `updates 63, event_frame 55, map 70` | `updates 63, event_frame 0, map 70` | 0.49 ms |
| 2    | `updates 63, event_frame 55, map 70` | `updates 63, event_frame 0, map 70` | 0.57 ms |
| 3    | `updates 63, event_frame 55, map 70` | `updates 63, event_frame 0, map 70` | 0.38 ms |

The old wait (`map == 0x46 && event_frame > 30`) was met inside that window in all three runs, and
the counter did not move across it. So the report's "the next update, the jump (0.5 s), resets the
event frame" is one update off: the window is not "one update early", it is the answering update
itself. The conclusion is unchanged.

A 15 ms poll meets a window that narrow in roughly one run of 30 by chance. That fits the
implementer's 15 clean pre-fix runs (`repro-tried.txt`) and release 214's one failure. The forced
repro (`red-1.log`: window `map 0x46 frame 55 updates 63 avail 2`, then `Besaid did not pack a save:
-1`) is the same window held open at the boundary.

### 2. Five sites anchored on a read from before the request (important; fixed)

`landed(s, map, answered, frames)` is right only if `answered` is at least N. A counter read R taken
before the request gives `R + 1`, and N can be `R + 2` or more when the test thread is late between
the read and the request. Then the window (`updates = N`, new map, old frames) passes the wait again.

Sites at `d22f61f9a`: the library's failed-write load, and after developer save 7 in `save_guard`,
`battle_cameras`, `battle_view` and `fast_paths_verify`. The lane's own big test also stepped two
updates between such a read and the request, to show the hazard, but read its anchor after the
request.

Shown red, then green, in the parked big test (it holds the answering update open at its start):

- Anchor read before the step, as those sites read it: window `map 70, updates 65, event_frame 57`,
  `asked at 63`. The new assertion (a pre-request read must not pass there) fails:
  `test result: FAILED. 0 passed; 1 failed; 0 ignored; 0 measured; 914 filtered out; finished in
  3.59s` (`rv-red-prerequest.log`).
- Anchor read after the request: `the window: updates 65, asked at 65, read at 63`,
  `test result: ok. 2 passed; 0 failed; 0 ignored; 0 measured; 913 filtered out; finished in 65.93s`
  (`rv-green-labeled.log`).

### 3. The docs described two updates and recommended the unsafe read (important; fixed)

At `d22f61f9a`, `landed`'s doc and the README said "the update that resets the event frame runs
after it", and `landed`'s doc told a caller without the answer to "pass the `updates` read before the
request, plus one". Both wrong: one update does both, and that read is the hazard in finding 2. The
four devsave sites' comments said the same and read their counter before the request. All rewritten.
The stepped test (`fast_paths_battle_ab`) keeps its read before the request and now says why that is
safe there: the game is parked, so no update runs between the read and the request.

### 4. Two arrival waits without an anchor (minor; fixed)

The prompt's grep (`event_frame`, `map ==`) misses waits keyed on other save-block fields, and so did
my first pass. A census by request (every developer save, load and map jump in `native/`) found:

- `ap_share`, developer save 11: waits on `story > 100`, the event frame and the game's save rule.
  `story` is the save block's, like `map`: it names the new place in the answering update. Only the
  save rule kept this wait shut in the window.
- `save_guard`, "the map after a load": uses `in_besaid`, whose anchor was read after the developer
  save's request three moves earlier. The autosave wait in front of it hid that.

Both now take their anchor from a read after their own request (with the load's reply, for the load).
`ap_share`: `test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in
17.94s`; `save_guard`: `test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out;
finished in 5.29s` (`rv-class2.log`). No red run for these two: the fault needs a late ask, which the
parked step of finding 2 shows for the same predicate form.

Every other wait after a move request in `native/` is one of these, and none can pass in the window:

- settles 30 or more updates after a counter read taken after the request or with the reply:
  `actor_status_tint`, `fast_paths_verify` (its other three saves), `fast_paths_common::devsave`,
  `load_stalls_census`;
- waits on data of its own (`char_rename`), on a reply, a guard event, a file, or the game's own state
  (`ffxu_save_availability`, `ffxu_save_screen`, `in_battle`);
- the parked test (`fast_paths_battle_ab`), above.
- `wait_until`: no hits in `native/`.

### 5. A hung wait said neither which wait nor why (minor; fixed)

The library's `wait_for` printed the whole state (kilobytes of JSON) under no name. The lane's arrival
waits now go through `wait_to`, which takes the wait's name and fails with `map`, `updates`,
`event_frame` and the stop reason.

### 6. `landed` depends on the state's read order (note; documented)

`ffxu_state` reads `updates` first, then the map and the event frame (`state::snapshot`), each on its
own. A read torn across the answering update therefore reports an older update with newer frames,
which `landed` refuses. Read the other way round, a test thread descheduled inside the state read
could land in the window. Now in `landed`'s doc and the README.

### Checked and right

- **`landed()` closes the window for every caller** at the review head, given an anchor of at least N.
  In the window `updates` is N, so `updates > answered` is false. Once `updates > N`, the event frame
  is the new scene's, so `event_frame > frames` means the new scene has run more than `frames`
  updates. Anchors: read with the answer (the library's load, title-round and room-17 waits), or right
  after the request plus one (the four devsave tests, `ap_share`), or before the request while parked
  (`fast_paths_battle_ab`, where no update runs in between).
- **No new way to hang.** Every `landed` wait needs `updates` to advance. It stops only while parked:
  the one parked caller steps by hand with a cap (`step_until`: 4000 updates for its developer save,
  3000 for its battle; over the cap it fails and names the wait), and the big test lifts its park
  (`ffxu_set_paused(g, 0)`, return checked) before its landed wait. A stopped game fails every wait
  at once.
- **Every wait is bounded, and the arrival waits are named.** Library `wait_for` and `wait_to`:
  45 s. The arrival waits of `save_guard`, `battle_cameras`, `battle_view` and `ap_share`: 60 s; the
  other waits of those files: 5 to 120 s (a save pack 30 s). `fast_paths_verify` and
  `fast_paths_common`: 120 s. A stopped game or a timeout fails `wait_for` and `wait_to` with the
  state, and with the wait's name where the caller gave one (`wait_to`: the four arrival fields and
  the stop reason). `fast_paths_common::wait` returns false and its callers check that. The
  library's other `wait_for` calls have no name and print the whole state, as before the lane.

## Fixes (each its own commit)

- `784dbb918`: read the update counter after the request at the five sites (finding 2). The big
  test asserts that a pre-request read passes in the window while the other two anchors do not;
  it fails first (`rv-red-prerequest.log`).
- `567791de0`: `landed`'s doc, the README rule and the site comments: one update answers and
  resets; never anchor on a pre-request read (finding 3). `landed`'s unit test gains the two
  anchor cases.
- `5ec4f842d`: `wait_to`, named arrival waits in the library test (finding 5); lane comments
  wrapped to 100 columns.
- `11a02bf0a`: anchors for `ap_share` and `save_guard`'s load (finding 4).
- `0ad82f150`: the state's read order, in `landed`'s doc and the README (finding 6).

## Checks

Clippy and both full runs: review head `0ad82f150`, tree clean, one job at a time under `nice -n 15`,
`FFX_NO_STEAM=1` (exported by `tools/native.sh`; by `lib-run.sh` for the single-test runs). The
single-test runs of findings 2 and 4 were made while their fix was being written, not on the review
head; the full runs cover the final state.

`tools/native.sh clippy` (`rv-clippy.log`; paths shortened to `native/`): no warning,
`end 2026-12-16T21:02:12+11:00 exit=0`.

```
    Checking ffx-import v0.1.0 (ffx-import)
   Compiling ffx-unity-core v0.1.0 (ffx-unity-core)
    Checking ffx-state-cs v0.1.0 (ffx-state-cs)
    Finished `dev` profile [optimized + debuginfo] target(s) in 10.46s
```

Full `tools/native.sh test`, twice (`rv-full-1.log`, `rv-full-2.log`), one after the other, each waited
on its PID. Both on `0ad82f150` with a clean `native/` (`head` and `dirty 0` in each log): 27 result
lines, 1013 passed, 0 failed, 4 ignored, exit 0.

- Run 1: `start 2026-12-16T21:02:58+11:00`, `end 2026-12-16T21:09:49+11:00 exit=0`.
- Run 2: `start 2026-12-16T21:12:34+11:00`, `end 2026-12-16T21:18:46+11:00 exit=0`.

Every result line of both runs, as libtest printed it (`1` is run 1, `2` is run 2). The label is the
test binary. `fast_paths_battle_ab` prints four: three nested libtest runs, then its own.

```
ffx_import lib     1 test result: ok. 72 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 7.33s
                   2 test result: ok. 72 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 7.32s
ffx_import main    1 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
                   2 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
setup_check        1 test result: ok. 4 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.04s
                   2 test result: ok. 4 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.03s
ffx_state_cs lib   1 test result: ok. 2 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
                   2 test result: ok. 2 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
ffx_state_cs main  1 test result: ok. 0 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
                   2 test result: ok. 0 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
ffx_unity_core lib 1 test result: ok. 913 passed; 0 failed; 2 ignored; 0 measured; 0 filtered out; finished in 65.57s
                   2 test result: ok. 913 passed; 0 failed; 2 ignored; 0 measured; 0 filtered out; finished in 65.76s
actor_status_tint  1 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 13.10s
                   2 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 13.03s
ap_share           1 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 18.14s
                   2 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 17.78s
battle_cameras     1 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 21.31s
                   2 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 21.27s
battle_view        1 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 8.85s
                   2 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 8.67s
char_rename        1 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 1.93s
                   2 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 1.91s
fast_paths_battle_ab1 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 11.05s
                   2 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 12.14s
fast_paths_battle_ab1 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 11.06s
                   2 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 11.94s
fast_paths_battle_ab1 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 14.63s
                   2 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 16.08s
fast_paths_battle_ab1 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 36.78s
                   2 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 40.21s
fast_paths_census  1 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
                   2 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
fast_paths_planted 1 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 43.49s
                   2 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 43.38s
fast_paths_verify  1 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 142.55s
                   2 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 142.55s
fire_catalogue     1 test result: ok. 2 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.87s
                   2 test result: ok. 2 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.91s
float_calls        1 test result: ok. 4 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.06s
                   2 test result: ok. 4 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.07s
load_stalls_census 1 test result: ok. 0 passed; 0 failed; 1 ignored; 0 measured; 0 filtered out; finished in 0.00s
                   2 test result: ok. 0 passed; 0 failed; 1 ignored; 0 measured; 0 filtered out; finished in 0.00s
motion_blend_snapshot1 test result: ok. 2 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.31s
                   2 test result: ok. 2 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.32s
save_guard         1 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 5.27s
                   2 test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 5.34s
world_skip_audit   1 test result: ok. 0 passed; 0 failed; 1 ignored; 0 measured; 0 filtered out; finished in 0.00s
                   2 test result: ok. 0 passed; 0 failed; 1 ignored; 0 measured; 0 filtered out; finished in 0.00s
ffx_import doc     1 test result: ok. 0 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
                   2 test result: ok. 0 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
ffx_state_cs doc   1 test result: ok. 0 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
                   2 test result: ok. 0 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
ffx_unity_core doc 1 test result: ok. 0 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
                   2 test result: ok. 0 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
```

Not run: Unity checks (no C# or ABI change). Host: 32 cores, shared with other work. Load average
(1 / 5 / 15 min) 4.3 / 5.7 / 9.1 when run 2 began, 17.2 / 11.7 / 10.3 when it ended; not read during
run 1.

## Follow-ups (not fixed here)

1. **`map` and `story` lead the scene.** `ffxu_state`'s `map` is the save block's (`SAVE_DATA`): after a
   developer save or a load it names the new place in the answering update, before the jump. A front end
   that keys a room change on `map` shows the new map up to one update early. Worth a line in the C#
   side's notes; nothing observed broken.
2. **The C# self-tests' arrival waits were not audited.** This review covers `native/`. A quick look
   finds they wait on `MapChange`, `SceneLoading`, `Level` and `Decoded` signals, and the startup
   developer save (`GameHost.cs:371`) only logs its reply.
3. **The rule assumes the jump runs in the answering update's step.** Measured for a developer save;
   for load packs and the map jump, taken from the request path, which queues the same jump. If a move
   ever deferred its jump by more than about 30 updates, "new map and 31 frames" could pass in the old
   scene. Save packs are protected by the availability wait; the battles in `battle_cameras`,
   `battle_view` and `fast_paths_verify` would not be.
4. **`load_stalls_census.rs:164`** reads its counter before the request while its comment says after.
   Harmless there (hundreds of updates); the comment could say so.
5. **Save statics in `abi/saves.rs` are process-wide.** By design (one game per process; a second
   `ffxu_start` fails), so parallel test binaries in one process would share them. Not a bug today.
6. **Keep `release.sh`'s rerun-once rule.** This flake should not return, but the headless test's
   pacing checks still need a quiet host (`native/README.md`).

## Not verified

- That the flake is gone over many runs: two full runs here, plus six runs of the big test (three
  with a temporary probe for the table in finding 1) and one each of `ap_share` and `save_guard`.
  Not a long soak.
- Release 214's own timing log was not re-read for this report; the window's width above is from
  this review's runs.

## Left in `.scratch/native-flake-besaid`

The lane's own files (`PROMPT.md`, `REPORT.md`, `red-1.log`, `repro-tried.txt`,
`final-results.txt`, `final-build.log`, `final-clippy.log`, `final.sh`, `full-native.sh`, `lib-run.sh`,
`loop-lib.sh`, `burn-wrap.sh`), the lead's `REVIEW-PROMPT.md`, and from this review (the folder is
11 MB): this file, `rv-build-run.sh`, `rv-exp-1..3.log` and `rv-exp-runs.txt` (the natural window),
`rv-red-prerequest.log`, `rv-green-after-request.log`, `rv-green-labeled.log`, `rv-class2.log`,
`rv-clippy.log`, `rv-full-1.log`, `rv-full-2.log`, `rv-full-1-results.txt` and `rv-full-2-results.txt`
(the result lines with their binaries). Deleted: the copied test binaries (`rv-bin/`, 284 MB), my
build logs, commit-message drafts and wrapper outputs, and the tests' run folders in this worktree
(`.scratch/native`, `.scratch/b8`).
