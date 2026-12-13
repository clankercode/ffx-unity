land
reviewed head f1b6f302a

# B303 build-waits independent review

Reviewed Kiro's `ready 6b51f7a2a` on `lane/build-waits`, merged `ffxu-dev` (`6fd468007` bringing in B288 `sensor-forward-test`, and `f1b6f302a` bringing in B291 `capture-helper` with zero overlap on B303 files), fixed eight defects/gaps found during review (`506cbea5d`, `f6dc71beb`, `30151b11e`, `88fffb600`), and verified all six review requirements end-to-end.

## Findings and fixes

1. **Bin-only packages failed with exit 101 (`-p ffxu-cli`).** `tools/native.sh` ran `cargo test --doc` whenever no target flag was passed, so `tools/native.sh test -p ffxu-cli` failed with `error: no library targets found in package ffxu-cli`. Fixed in `506cbea5d`: `native/test_runner.py prepare` computes `has_doctests` from selected packages' `compiler-artifact` records, and `tools/native.sh` checks `test_runner.py has-doctests` before running `--doc`.
2. **Positional test filters needlessly ran `--doc`.** Cargo skips doctests whenever a positional `TESTNAME` filter appears before `--` (unless `--doc` is explicit), whereas Kiro's `native.sh` ran `--doc` on `tools/native.sh test linux -p ffx-unity-core sensor`, adding a spurious `Doc-tests` section and holding `.ffxu-target.lock` longer. Fixed in `30151b11e`: `parse_test_invocation` sets `test_has_filter=1` for positional filters before `--`.
3. **`-q` / `--quiet` printed raw `Running <path>` lines and lost Cargo target order.** `cargo test --no-run -q` suppresses `Executable` lines, so `test_runner.py` fell back to JSON compile order and still printed `Running` lines (real `cargo test -q` suppresses them). Fixed in `506cbea5d`: `FFXU_NATIVE_QUIET=1` suppresses `Running` lines and `_fallback_sort_key` preserves Cargo's `(package, kind, target)` order.
4. **ANSI color escapes (`--color=always` / `CARGO_TERM_COLOR=always`) broke `Executable` and `Finished` filtering.** Plain `sed` and regex matching failed on ANSI-wrapped status verbs. Fixed in `506cbea5d`: `test_runner.py` strips ANSI CSI escapes when matching `Executable` and `Finished` lines via `filter-log`, while keeping color on all other lines.
5. **User `--message-format` collided with `--message-format=json`.** Fixed in `506cbea5d`: `json_args` strips user `--message-format` flags before `--`.
6. **Bench/example test targets (`--all-targets`, `--benches`, `--examples`) were dropped.** Cargo sets `target.test=false` on bench/example targets even when `profile.test=true` and `executable` is present. Fixed in `506cbea5d`: select by `profile.test` + `executable`.
7. **Stream routing, workspace rerun lines, Cargo flags, and Ctrl-C traceback.** `build.log` (including compile errors) and `Running` lines went to stdout instead of stderr; failure rerun lines omitted `-p <pkg>`; `--unit-graph` and `--lockfile-path` were missing in `parse_test_invocation`; Ctrl-C (`SIGINT`) dumped a Python `KeyboardInterrupt` traceback. Fixed in `506cbea5d` and `30151b11e` (compile errors and `Running` lines on stderr, `-p <pkg>` in rerun/summary lines, clean `SIGINT` re-signal with no traceback).
8. **`build.rs` watched absent `.ffxu-patched-ready` in unpatched builds.** Watching a nonexistent path forces Cargo to rerun `build.rs` on every build. Fixed in `f6dc71beb`: emit `cargo::rerun-if-changed` for `.ffxu-patched-ready` only when it exists.
9. **Routing test coverage.** Expanded `tools/tests/test_native_test_routing.sh` (`506cbea5d`, `30151b11e`, `88fffb600`) to test bin-only crates, positional filters, `-q`, ANSI colors, `--message-format`, bench targets, compile errors on stderr + temp cleanup, `CARGO_MANIFEST_DIR` inside test binaries, and `FFXU_TEST_SKIPS` writes from copied binaries.

## Verification

### 1. Same tests, same results
- **Real workspace `-- --list` before (`ffxu-dev` at `22e02489c`) vs after (`88fffb600`):** 679/679 listed tests matched 1-for-1 in exact order across all 20 executable targets (`ffx-import`: lib/bin/1 integration, `ffx-state-cs`: lib/bin, `ffx-unity-core`: lib/14 integration) + 3 `Doc-tests` sections (`review/list-before.out` vs `review/list-after.out`, `review/headers-before.txt` vs `review/headers-after.txt`).
- **Full `tools/native.sh test` (`review/full-test.log`, on `88fffb600`):**
  - Exit 0; **679/679** listed tests executed (`missing={}`, `extra={}` vs `ffxu-dev`'s `-- --list`).
  - **26** `test result:` lines (20 targets + 3 doctests + 3 `fast_paths_battle_ab` child spawns), **678 passed, 0 failed, 4 ignored**, `native test: 0 game-gated tests skipped (game folder present)`.
  - Difference vs release 162's 676/0/4: +2 unit tests from B288 `sensor-forward-test` merged from `ffxu-dev` (`sensor::tests::read_forwards_the_always_sensor_setting`, `sensor::tests::always_sensor_setting_guard_puts_the_setting_back`).
  - 0 `Executable` lines, 1 `Finished` line (`57.26 s` compile, `356 s` unlocked test execution, `437 s` build-slot hold).
- **Flag parity on real workspace:**
  - `tools/native.sh test -p ffxu-cli`: exit 0, 5 passed (`review/ffxu-cli.log`).
  - `tools/native.sh test linux -p ffx-unity-core sensor`: exit 0, 16 passed / 568 filtered out across 15 targets, no spurious `Doc-tests` (`review/sensor.log`).
  - `tools/native.sh test -p ffx-unity-core sensor::tests::read_forwards_the_always_sensor_setting -- --exact`: exit 0, 1 passed / 583 filtered out (`review/exact.log`).
  - `-- --ignored --list` (4 ignored tests) and `-- --include-ignored --list` (679 tests): exact 1-for-1 match (`review/ign-*.out`, `review/incign-*.out`).
  - `-q -p ffx-state-cs`: byte-identical stdout and empty stderr vs `ffxu-dev` (`review/q-*.out`, `review/q-*.err`).
  - `--test setup_check`: exit 0, 4 passed (`review/setup-check.log`).
  - `FFX_GAME_DIR="" --test ap_share`: exit 0, `native test: 1 game-gated tests skipped: no game folder` (`review/ap-share-nogame.log`).
- **Planted failing test (scratch commit `e7a3d6f07` in `ffx-state-cs`, then dropped):**
  - Fail-fast: before rc=101, after rc=101; both stop after `src/lib.rs`, skip `src/main.rs` and `Doc-tests`, and print `error: test failed, to rerun pass \`-p ffx-state-cs --lib\`` + skip summary (`review/fail-before-ff.log`, `review/fail-after-ff.log`).
  - `--no-fail-fast`: before rc=101, after rc=101; both run `src/lib.rs` (FAIL), `src/main.rs` (OK), `Doc-tests ffx_state_cs` (OK), and print `error: 1 target failed:\n    \`-p ffx-state-cs --lib\`` (`review/fail-before-nff.log`, `review/fail-after-nff.log`).
- **Isolated real-Cargo before/after suite:** 15/15 scenarios matched byte-for-byte (`default full`, `-p ffxu-cli`, positional filter, `--exact`, post-`--` filter, `--ignored`, `--include-ignored`, `-q`, `--test`, `--all-targets` incl. bench, `--color=always`, `--message-format=short`, fail-fast, `--no-fail-fast`, compile error), plus failing doctests and paths with spaces.

### 2. Output contract
- `tools/release.sh` (lines 234–245): invokes `tools/native.sh build|install-unity|clippy|test >> "$log" 2>&1 || fail ...`; `tools/shared.sh` `native_key()` hashes `native docs/upstream upstream/ffx-rust tools/native.sh tools/ffx-rust-source.sh` (automatically includes `native/test_runner.py`). `tools/release.sh --dry-run 999 test-check` succeeded.
- Main tree `.scratch/postland-*.sh` (read-only audit of all 88 scripts, 134 `native.sh` calls): all check exit codes; `test result:`, `     Running `, `   Doc-tests `, and `native test: N game-gated tests skipped...` match `ffxu-dev`. (One intentional detail: `   Doc-tests ` is replayed from combined `doc.log` on stdout rather than stderr so headers stay interleaved above each crate's doctest results; combined `2>&1` logs are identical.)

### 3. Race safety after lock release
- Grepped all 4 native crates (`ffx-unity-core`, `ffx-import`, `ffx-state-cs`, `ffxu-cli`) and `upstream/ffx-rust/crates/`:
  - Zero `CARGO_BIN_EXE_*` uses, zero runtime `OUT_DIR` reads (`atel_view.rs` uses compile-time `include_str!`), zero `dlopen`/`libloading` in FFXU tests, zero `target/` fixtures.
  - `ldd` across all 76 Cargo 1.100 test binaries under `release/build/` (and 19 under `release/deps/`): zero dynamic dependencies on `cargo-target` or any `ffx` library (only `linux-vdso`, `libgcc_s`, `libm`, `libc`, `ld-linux`).
  - `fast_paths_battle_ab.rs` calls `std::env::current_exe()`, which resolves to the private copy under `$work/bin/`, so its 3 child processes also run the private copy.
  - `scene_thunks.rs` reads `FFX_RUST_DIR`, which is the immutable content-addressed `.build/ffx-rust-patched/<rev>-<hash>` copy.
  - All `env!("CARGO_MANIFEST_DIR")` paths point to this checkout's directory, and `test_runner.py` sets both `cwd` and `CARGO_MANIFEST_DIR` to each package's directory.

### 4. `build.rs`
- Worktree back-to-back builds (`CARGO_LOG=cargo::core::compiler::fingerprint=info tools/native.sh build linux`):
  - Build 1 (`review-build-1.log`): 91.75 s (22.73 s compile after another-checkout touch).
  - Build 2 (`review-build-2.log`): 0.23 s total (`Finished release profile [optimized] target(s) in 0.07s`), zero `ffx-unity-core` recompile.
- Real `build.rs` probed in both `main-tree+submodule-link` (`.git` dir + submodule link file, symbolic `refs/heads/main`) and `worktree+detached-clone` (`.git` file + cloned detached `upstream/ffx-rust`), both unpatched and patched: 0 absent watched paths, 0 unchanged reruns, and both `FFX_RUST_COMMIT` and `ffx_symbols.tsv` updated on a new upstream commit and symbol-table edit.

### 5. Clean-up and failure paths
- Private copy dir (`$work`, 799.0 MiB for all 20 binaries, 0.18 s copy to `/tmp`) and `$skips` are removed by `_native_test_cleanup` on success, test failure, compile error, Ctrl-C (`SIGINT`, clean `-2` with no Python traceback), and `SIGTERM`; build and target locks are always released.
- Compile error prints Cargo diagnostics to stderr and exits 101.
- `native/test_runner.py` runs under `python3 -W error -I` with zero warnings and stdlib-only imports (`json`, `os`, `pathlib`, `re`, `shutil`, `signal`, `subprocess`, `sys`).

### 6. Concurrency proof and checks
- **Real-workspace concurrency + race-safety proof during full `tools/native.sh test`:**
  - `03:40:57`: `build-waits` `tools/native.sh test` acquired build slot 3; finished compiling at `03:42:17` (`57.26 s`) and released `.ffxu-target.lock`.
  - `03:42:45`: `flock -n /data/projects/ffx-unity/.build/cargo-target/.ffxu-target.lock -c true` returned `UNLOCKED` while `build-waits` tests were running (`5/26` done).
  - `03:43:21` (64 s after tests began, with **293 s** of tests still remaining until `03:48:14`): another checkout (`cloister-shiva`, `tools/native.sh test`) acquired `.ffxu-target.lock` immediately (0 s target wait) and rebuilt `ffx-unity-core`/`ffx-import`/`ffx-state-cs` in the shared Cargo target (`.ffxu-last-checkout` switched to `/data/projects/ffx-unity-wt/cloister-shiva`) while `build-waits`'s copied tests kept running and passed **678/0/4**. (Our simultaneous main-tree `clippy` launch was queued behind pre-B303 `cloister-shiva`'s target lock, not `build-waits`.)
- **Controlled two-checkout real-Cargo `test` + `clippy` concurrency proof (shared `CARGO_TARGET_DIR` + `.ffxu-target.lock`):**
  - Checkout A `tools/native.sh test` compiled in `0.30 s` and ran a `6 s` test; Checkout B `tools/native.sh clippy` started `1 s` into the test and finished in `0.11 s` (exit 0, zero target-lock wait) with `4.90 s` of Checkout A's test still remaining (exit 0).
- **Checks summary:**
  - `bash -n tools/native.sh`: pass (after final merge `f1b6f302a`).
  - `bash tools/tests/test_native_test_routing.sh`: PASS (18 test groups, after `f1b6f302a`).
  - `bash tools/tests/test_build_locks.sh`: PASS.
  - `python3 -I tools/check-privacy.py`: clean (after `f1b6f302a`).
  - `tools/native.sh clippy`: exit 0 (`7.55 s` Cargo check; `35.87 s` incl. target wait; `review/clippy.log`).
  - `tools/native.sh test`: exit 0, `678/0/4`, `0` skipped (`437 s`; `review/full-test.log`).
  - `tools/native.sh test linux -p ffx-unity-core sensor`: exit 0, `16 passed / 568 filtered out` (`review/sensor.log`).

## Follow-ups
- None blocking. Optional future polish:
  - When both a unit test and a doctest fail under `--no-fail-fast`, Cargo prints one combined `error: 2 targets failed:` whereas `native.sh` prints one summary from `doc.log` and one from `test_runner.py`.
  - If a future native crate adds a dynamically linked `dylib` test dependency or `CARGO_BIN_EXE_*` test, `test_runner.py prepare` would need to copy those dependencies alongside the test binaries (none exist today).

## Left in `.scratch/build-waits/`
- Tracked: `REPORT.md`, `REVIEW-PROMPT.md`, `STATE.md`, `REVIEW.md`.
- Untracked evidence kept: Kiro's `logs/` + `main-layout-*`, plus cited review logs (`review-build-1.log`, `review-build-2.log`, `review/*.log`, `review/*.out`, `review/*.err`, `review/headers-*.txt`).
