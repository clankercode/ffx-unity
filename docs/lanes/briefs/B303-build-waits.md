# B303 build-waits: stop the needless native rebuild in worktrees, and free the Cargo lock during tests

Two causes of long native waits, both measured by B288 `sensor-forward-test` (write-up with numbers in the main
tree's `.scratch/build-waits/sensor-forward-test.md`; read it first).

## 1. `build.rs` reruns on every build in a worktree

`native/ffx-unity-core/build.rs` has `println!("cargo::rerun-if-changed=../../.git/index");`. In a worktree `.git` is
a file (`gitdir: …/.git/worktrees/<lane>`), so that path never exists, and Cargo reruns the build script every time.
It rewrites `ffx_symbols.tsv` (pulled in by `include_str!`) and recompiles ffx-unity-core (~47 s). B288 showed that
writing the file only when it changes does not help: the missing watched path alone forces the rerun.

- Watch the real index: resolve it with `git rev-parse --git-path index` (works in the main tree and in worktrees),
  or drop the line if nothing needs it (say which and why). Check the same for the `upstream/ffx-rust/.git/HEAD` and
  `refs` lines (the upstream copies in worktrees are clones: are those paths real there?).
- Proof: in a worktree, `tools/native.sh build` twice with nothing changed; the second must not recompile
  ffx-unity-core (`CARGO_LOG=cargo::core::compiler::fingerprint=info` or `-v` shows why). Same in the main tree.
  The embedded commit/symbols must still update when the commit changes (show it).

## 2. `tools/native.sh test` holds the shared target lock for the whole test run

`native.sh` takes `$CARGO_TARGET_DIR/.ffxu-target.lock` and keeps it while the tests run (~6 min of a ~7 min run),
so every other checkout's clippy/build waits (B288: 266 s and 402 s). Release it once compiling is done:

- build the test executables under the lock (`cargo test --no-run --message-format=json` gives their paths), copy
  them out of the shared target to a private folder (another checkout's build overwrites them there), release the
  lock, then run the copies with the same arguments, filters and environment `native.sh test` uses today (including
  any `--test` target, `-- <filter>`, and the tests' working directory and data paths).
- Exit codes, output and the pass/fail summary lines stay as they are (release.sh and post-land scripts read them).
- Proof: two checkouts at once: one `native.sh test`, the other `native.sh clippy` started a minute later; the clippy
  no longer waits for the tests to finish. Show the timings before/after in the report.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test` (full) passes as before, same counts; a filtered run
  (`tools/native.sh test linux -p ffx-unity-core sensor`) works; `tools/release.sh`'s native steps unchanged
  (read the script; don't run a release).
- `bash -n` and shellcheck (if present) on changed scripts. Update `docs/dev-tools.md` where it describes the lock.

## Report

`.scratch/build-waits/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; each change, its proof and timings.
Commit it with `git add -f` last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started. Long jobs in the background; wait on PIDs.
- Don't delete or clean the shared Cargo target. No Unity players or pictures needed.
- Before each commit: `git add`, `python3 -I tools/check-privacy.py`, commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
