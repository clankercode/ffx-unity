# Review and fix B303 build-waits (high effort)

You own the independent review of lane B303 `build-waits`: the worktree `/data/projects/ffx-unity-wt/build-waits`
(branch `lane/build-waits`). The implementer (Kiro) reported `ready 6b51f7a2a`; its report is
`.scratch/build-waits/REPORT.md`; the brief is `docs/lanes/briefs/B303-build-waits.md`. The diff,
`git diff ffxu-dev...HEAD` (5 files, +489): `native/ffx-unity-core/build.rs`, `tools/native.sh` (test path rewritten),
new `native/test_runner.py`, `tools/tests/test_native_test_routing.sh`, `docs/dev-tools.md`.

This is shared build tooling every lane, release and post-land script uses. A silent change in what `native.sh test`
runs or prints is worse than the wait it removes.

## Do

1. **Same tests, same results.** The copied-binary path must run exactly the tests `cargo test` ran before: every
   package, every target kind (lib, bins, integration tests, doctests), the same filters, `--test`, `--exact`,
   `--ignored`/`--include-ignored`, `--no-fail-fast`, `-q`, and the same per-target working directory and env
   (`CARGO_MANIFEST_DIR`, `FFXU_TEST_SKIPS`, game-folder variables). Compare a full run's test names and counts
   before (ffxu-dev) and after; they must match one for one. Check the order and the exit code on failure (plant one
   failing test in a scratch commit, then drop it).
2. **Output contract.** `tools/release.sh` and the post-land scripts (`.scratch/postland-*.sh` in the main tree, read
   only) parse `test result:` lines, `Running` lines, the skip line and exit codes. Read what they grep and show
   that each still matches.
3. **Race safety after the lock is released.** Test binaries that open things in the shared target at run time
   (`env!("CARGO_BIN_EXE_*")`, `OUT_DIR` files, shared libraries/cdylibs, fixtures under `target/`) could be replaced
   by another checkout's build. Find every such use (grep the native crates) and say whether the copies are safe;
   fix any that aren't (copy the dependency too, or keep the lock for that target).
4. **build.rs.** Watched paths are real in both a worktree and the main tree; an absent path is never watched (that
   forces a rerun); the embedded commit/symbols still update on a commit (main tree and worktree). Reproduce the
   "second build does not recompile ffx-unity-core" proof yourself in this worktree.
5. **Clean-up and failure paths.** The private copy folder is removed on success, failure, Ctrl-C and a compile
   error; a compile error still prints Cargo's error and exits non-zero; the build lock and the target lock are
   always released. `test_runner.py` runs with `python3 -I`, no third-party imports.
6. **Concurrency proof.** Rerun the brief's proof yourself: one `native.sh test` (full) and, a minute later from the
   main tree or another checkout, a `native.sh clippy` that must not wait for the tests. Give timings.

## Checks

- `bash -n tools/native.sh`; `bash tools/tests/test_native_test_routing.sh`; `tools/native.sh clippy`;
  `tools/native.sh test` (full: counts equal to release 162's 676/0/4 or explain any difference);
  `tools/native.sh test linux -p ffx-unity-core sensor`.
- No Unity players or pictures are needed. Don't delete or clean the shared Cargo target.

## Finish

Write `.scratch/build-waits/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks with timings, follow-ups.

Commit it last (`git add -f`, `.scratch/` is ignored) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Commit each working step. Before each commit: `git add`, `python3 -I tools/check-privacy.py`, commit with no
  attribution. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
- `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
