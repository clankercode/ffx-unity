# Lane B82 `host-wakes`: stop ffx-host waking every idle game thread on every signal (a carried patch)

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An Opus lane, high.

## Why

Minimized, FFXU uses about 0.88 of a core (lane B69; `docs/lanes/BACKLOG.md`, "Far less CPU and GPU while minimized").
About 33% of a core is the game's idle job threads (`game thread 0x1*`) being woken for nothing. The owner approved
fixing it on 2026-12-06 (the "native thread-wake fix"). The same waste runs while the window is shown: every frame
pays for it, so this is a frame-time lane as much as a minimized one.

## The cause (read it, then confirm it)

`upstream/ffx-rust/crates/ffx-host/src/sync.rs`, `Objects` holds every Win32 sync object behind one `Mutex<Inner>`
and one `Condvar changed`:
- `wait` (WaitForSingleObject / WaitForMultipleObjects, line ~471) sleeps on `changed` in slices of `SLICE = 50 ms`;
  `section_enter` likewise.
- Every `set_event`, `release_semaphore`, `release_mutex`, `section_leave`, `thread_done`, `kill`, `stop` and
  `thread_failed` calls `changed.notify_all()` (when something waits on that handle, by `Inner::awaited`).
- So one signal wakes **every** thread in any wait: each takes the mutex, re-checks its own handles, and sleeps again.
  The game's job workers (cloth, `JobSchedule_*`) wait on semaphores and events that other threads signal many times a
  frame.

Confirm with a profile on x-left, before changing anything:
- thread CPU from `/proc/<pid>/task/*/stat`, focused and minimized;
- `perf` or a counter of wake-ups per wait, from a scratch build: how many wake-ups find nothing ready.

## What to build

1. **Wake only the waiters a change can satisfy.** One way: a waiter registers what it waits on (handles; or the
   critical section's address) with its own `Condvar` (or a per-thread parker), and a signal notifies only the
   waiters registered on that handle. Section leaves notify only that section's waiters; `stop`, `kill` and
   `thread_failed` still wake everyone (they're rare). Keep:
   - the semantics exactly: auto-reset events wake one consumer per set; manual-reset wakes all; semaphore counts;
     mutex ownership and recursion; WaitAll; `WAIT_ABANDONED` if it exists; timeouts; the dead-wait detection for the
     main thread (`any_failed`, `DEAD_MIN_MS`); `blocked` and `section_holder` for the hang watchdog;
   - the existing tests in `sync.rs`, all passing unchanged.
   Pick the smallest change that does it; a different design is fine if it's simpler and you say why.
2. **Ship it as a carried patch**, `docs/upstream/ffx-host-targeted-wakes.patch`, listed in
   `docs/upstream/carried-patches.txt` after the existing three, with a write-up `docs/upstream/ffx-host-targeted-wakes.md`
   (cause, fix, numbers, how to drop it once upstream has an equivalent). `upstream/ffx-rust` itself stays untouched:
   the patch is applied by `tools/ffx-rust-source.sh` into `.build/ffx-rust-patched/` (`docs/upstream/README.md`,
   "How carried patches are applied"). Add the patch's row to the README's "Currently carried" table.
3. **Tests in the patch** (in `sync.rs`'s test module or a new test file in `ffx-host`): a signal on handle A doesn't
   wake a thread waiting only on B (count its wake-ups); auto-reset wakes exactly one of two waiters; WaitAll on two
   handles; a section leave wakes only that section's waiter; stop wakes everyone; timeouts still time out.

## Checks

- `export FFX_GAME_DIR="${FFX_GAME_DIR:-$(tools/find-game.sh)}"; tools/native.sh build linux && tools/native.sh
  install-unity linux && tools/native.sh test && tools/native.sh clippy` (all pass; clippy clean).
- ffx-rust's own tests for `ffx-host` against the patched copy: `cargo test -p ffx-host` in the patched directory.
- **The numbers**, on x-left, before and after, same commit otherwise:
  - minimized 60 s, windowed, real iconify, Save power: whole-process CPU and per thread (`game thread 0x1*`,
    `ffx-game`, Unity's threads), as B69 measured;
  - focused, Classic Besaid (save 7) `--exclusive` ≤300 s: main-thread work, render thread and GPU, mean and p95/p99
    (frame time is work, not the gap); the game's update time (`ffx-host`'s per-update cost) mean and p99.
- Game behaviour unchanged:
  - the sweep `tools/xleft.sh sweep 7 15 27` exact;
  - `--selftest-devsave --devsave=7`;
  - a battle (save 7 `--battle=8,0,4`);
  - a movie (the self-test the release runs or `--selftest-media`);
  - `--selftest-background`;
  - no hang-watchdog reports in any run's log.
- `tools/unity.sh check`, `tools/unity.sh test` (0 failed), `python3 -I tools/check-privacy.py`.

## Files you own

`docs/upstream/ffx-host-targeted-wakes.patch` and `.md`, `docs/upstream/carried-patches.txt` (one line),
`docs/upstream/README.md` (the table row), and `docs/performance.md` (a short section with the numbers). No C# change
is expected.

Other lanes now:
- B81 `min-pause` (pause while minimized, C# only): no shared files.
- B76 fx-capture-cost, B77 pose-cost, B78 il2cpp, B79 intro-pyreflies, B80 gear-compare, ops-help.

A new patch hash makes a new `.build/ffx-rust-patched/<rev>-<hash>` directory and a full ffx-rust rebuild for every
lane that merges this: keep the patch final before you say ready (one rebuild, not several).

Merge `ffxu-dev` before you start and again before you say ready. Developer saves only.

## When done

Write `.scratch/host-wakes/REPORT.md` in the worktree, first line `ready <sha>`:
- the profile before (wake-ups per wait, thread CPU);
- the design and why each semantic is kept;
- the tests;
- the before/after numbers, minimized and focused;
- the checks with their numbers;
- what's left.

Commit on `lane/host-wakes` (REPORT.md with `git add -f`; `.scratch` is ignored) as the last commit.
