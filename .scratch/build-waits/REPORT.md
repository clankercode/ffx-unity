ready 6b51f7a2a

# B303 build-waits

Built:
- `native/ffx-unity-core/build.rs` no longer watches this checkout's unused `.git/index`; it resolves upstream HEAD, refs and packed-refs with `git rev-parse --git-path`, skipping absent paths. Worktrees no longer rerun the script on every build.
- `tools/native.sh test` compiles and copies test executables under the shared target lock, compiles/runs doctests, releases the lock, then runs the copies with Cargo's target order, package working directory, arguments, environment and result output. Doctest output is replayed after the unit tests; failure exit codes and summaries are preserved. Documentation and routing tests are included.

Checks and proof:
- `bash tools/tests/test_native_test_routing.sh`: PASS (lock free in the test binary, cwd/args, no `Executable` lines, exact `Running` spacing, exit codes, `--no-fail-fast` summary). `bash -n` and Python syntax checks pass. shellcheck is not installed.
- Private-target worktree builds: the first compiled `ffx-unity-core`; the unchanged second finished in 0.30 s without compiling it (`logs/private-build-3.log`, `private-build-4.log`). A `.git`-directory clone (main-tree layout) likewise compiled once, then finished in 0.35 s without compiling it (`main-layout-1.log`, `main-layout-2.log`). The git fixture showed no unchanged-build rerun in either layout; an upstream commit recompiled and updated the embedded commit in both.
- `tools/native.sh test`: 26 result lines, 676 passed, 0 failed, 4 ignored, `native test: 0 game-gated tests skipped (game folder present)`. This matches release 162's baseline. The final log has no `Executable` lines, one `Finished`, and the three `Doc-tests` sections (`logs/final-full-test.log`).
- `tools/native.sh test linux -p ffx-unity-core sensor`: exit 0 (`logs/filtered-sensor-final.log`).
- `tools/native.sh clippy`: exit 0, 8.49 s in the timing run. It started after the copied full-test binaries began and finished while the full test was still running; the full test ended 263 s later (`logs/final-clippy*`). B288's before figures were a 266 s clippy target wait (7.7 s work) and a 402 s test target wait.
- `tools/xleft.sh clean --all` and `tools/xleft.sh --host x-boss clean --all`: both exit 0.

Known not to work: none. Left in `.scratch/build-waits`: STATE.md, this report and the cited logs; temporary build/clone directories and test data were removed. Next: land the branch.
