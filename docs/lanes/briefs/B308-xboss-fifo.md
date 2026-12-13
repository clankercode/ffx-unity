# B308 xboss-fifo: first come, first served for the x-boss player hold

## Why

While ffx-multiplayer HOLDS x-boss, `tools/xleft.sh` lets only one FFXU player run there at a time (lines ~213-229
of `tools/xleft.sh`, inside the remote script). Waiters poll `flock -n -x 7` on `~/.ffxu-mp-hold.lock` every 10 s,
so whichever waiter polls first after a release wins, not the one that waited longest. Release 164's walk check waited
about 30 minutes behind lane players that arrived after it (BACKLOG, "x-boss hold starves the release").

## Do

1. **A FIFO ticket queue for the hold.** Under a HOLDS, a waiter takes a numbered ticket (for example a file per
   waiter in `~/.ffxu-mp-hold.q/` named by a monotonic number taken under a short `flock` on a counter file, holding
   the waiter's PID). The lowest *live* ticket (its PID still running) is next; it then takes the exclusive lock as
   today. A ticket whose PID is gone is skipped and removed. A ticket is removed when its player exits, also on
   signals (trap), and stale tickets never block the queue.
2. **Release players first.** A waiter started by `tools/release.sh` goes ahead of lane players (a priority class
   in the ticket name, e.g. `0-<n>` for release, `1-<n>` for others, or an environment variable release.sh sets,
   such as `FFXU_XBOSS_PRIORITY=release`). Among equal priority, first come first served.
3. **No change outside a HOLDS.** Without a HOLDS, players take the shared lock exactly as now; players already
   running when a hold starts are still waited for (the exclusive lock does this today; keep it).
4. **Waiting message** names the position: `ffx-multiplayer holds x-boss: one FFXU player at a time; you are 3rd in
   line (next: <holder note>)`.
5. **Docs:** the hold paragraph in `docs/dev-tools.md` (or wherever xleft.sh's x-boss hold is described).

## Tests

A new `tools/tests/test_xboss_hold_queue.sh` on scratch files only (a temp dir as `$HOME` for the lock and queue,
and a temp queue file standing in for ffx-multiplayer's `HOLDS`/`RELEASED` lines). Extract the hold logic into a
function or small script that can run locally against those paths (it currently lives in a heredoc sent to the box;
keep the remote behaviour identical). Cases:
- three waiters arrive A, B, C while one player holds; they get the lock in order A, B, C;
- a release waiter arriving after two lane waiters goes first;
- a waiter killed while queued (its PID gone) doesn't block the next one;
- a `RELEASED` line ends the wait for everyone (they fall back to the shared lock);
- no HOLDS: no ticket is taken, the shared lock is used.
Each case must fail against today's polling code where it applies (order and priority), so note the mutation you ran.

## Checks

- `bash tools/tests/test_xboss_hold_queue.sh`; `bash -n tools/xleft.sh tools/release.sh`; `shellcheck` on the
  changed scripts if installed.
- One real run: `tools/xleft.sh --host x-boss run --headless --fresh --timeout 120 -- --smoke --devsave=7` with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/xboss-fifo` (sync a player first: `tools/xleft.sh --host x-boss sync
  <a built player's linux64>`; use `/data/progress/ffxu/164-message-pages/linux64`). It must PASS with or without a
  HOLDS line present. **Never edit ffx-multiplayer's real queue file** (`/data/ff33-wt/notes/mp-common/...`): it is
  read-only to us. Test the HOLDS path only with the scratch queue file.

## Report

`.scratch/xboss-fifo/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; what changed, the tests and the mutation,
the real run. Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first.
- Work only in `/data/projects/ffx-unity-wt/xboss-fifo`. Never edit the main tree, never push, never run
  `tools/wt.sh land`. A release may be running from the main tree: don't touch `.build/`, `.scratch/release-*` or the
  main tree's locks.
- Players only through `tools/xleft.sh`; developer saves only; clean both boxes after
  (`--host x-left clean --all`, then `--host x-boss`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started. Long jobs in the background, wait on the
  PID. Never end your turn to wait.
- Before each commit: `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
