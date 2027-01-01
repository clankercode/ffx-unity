#!/usr/bin/env bash
# Unit tests for tools/native.sh's test argument routing, FFX_GAME_DIR handling, skip summary,
# exit-code propagation, private test-binary copies (run with the shared target lock released)
# and test working directories. Runs a copy of tools/native.sh in an isolated temp checkout with
# stubbed shared/capped/find-game/ffx-rust-source/cargo so no build lock or real Cargo is used.
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT

export FFXU_MIN_AVAIL_MB=0   # stubs need no memory: never wait for this machine's
fake="$tmp/repo"
bin="$tmp/bin"
game="$tmp/game"
mkdir -p \
    "$fake/tools" \
    "$fake/native/ffx-unity-core/tests/dir_suite" \
    "$fake/native/ffx-import/tests" \
    "$fake/native/ffx-state-cs/tests" \
    "$fake/native/ffxu-cli/tests" \
    "$fake/native/include" \
    "$bin" \
    "$game/data"

# Fake game folder (read-only placeholder files)
: > "$game/FFX.exe"
: > "$game/data/FFX_Data.vbf"

# Fake integration test files
: > "$fake/native/ffx-unity-core/tests/ap_share.rs"
: > "$fake/native/ffx-unity-core/tests/save_guard.rs"
: > "$fake/native/ffx-unity-core/tests/dir_suite/main.rs"
: > "$fake/native/ffx-unity-core/tests/dup_target.rs"
: > "$fake/native/ffx-import/tests/setup_check.rs"
: > "$fake/native/ffx-import/tests/dup_target.rs"
: > "$fake/native/ffx-state-cs/tests/state_gen.rs"
: > "$fake/native/ffxu-cli/tests/cli_only.rs"

cp "$repo/tools/native.sh" "$repo/tools/mem-guard.sh" "$fake/tools/"
chmod +x "$fake/tools/native.sh"
cp "$repo/native/test_runner.py" "$fake/native/test_runner.py"

cat > "$fake/tools/shared.sh" <<'EOF'
shared="$root"
build_lock_exit() {
    printf 'build_lock_exit\n' >> "$STUB_EVENTS"
}
take_build_lock() {
    printf 'take_build_lock\n' >> "$STUB_EVENTS"
    trap build_lock_exit EXIT
}
EOF

cat > "$fake/tools/capped.sh" <<'EOF'
#!/usr/bin/env bash
exec "$@"
EOF
chmod +x "$fake/tools/capped.sh"

cat > "$fake/tools/ffx-rust-source.sh" <<'EOF'
#!/usr/bin/env bash
printf '%s\n' "$STUB_TMP/ffx-rust"
EOF
chmod +x "$fake/tools/ffx-rust-source.sh"

cat > "$fake/tools/find-game.sh" <<'EOF'
#!/usr/bin/env bash
printf 'find-game\n' >> "$STUB_EVENTS"
if [[ -n "${STUB_FIND_GAME:-}" ]]; then
    printf '%s\n' "$STUB_FIND_GAME"
    exit 0
fi
exit 1
EOF
chmod +x "$fake/tools/find-game.sh"

cat > "$bin/nice" <<'EOF'
#!/usr/bin/env bash
shift 2
exec "$@"
EOF
chmod +x "$bin/nice"

cat > "$bin/cargo" <<'EOF'
#!/usr/bin/env bash
printf 'cargo' >> "$STUB_CARGO_ARGS"
for a in "$@"; do
    printf ' %s' "$a" >> "$STUB_CARGO_ARGS"
done
printf '\n' >> "$STUB_CARGO_ARGS"
printf '%s\n' "${FFX_GAME_DIR-<UNSET>}" > "$STUB_GAME_SEEN"
printf '%s\n' "${FFXU_TEST_SKIPS-<UNSET>}" > "$STUB_SKIPS_PATH"
if [[ -n "${STUB_WRITE_SKIPS:-}" && -n "${FFXU_TEST_SKIPS:-}" ]]; then
    printf '%b' "$STUB_WRITE_SKIPS" >> "$FFXU_TEST_SKIPS"
fi
if [[ " $* " == *" --message-format=json "* ]]; then
    if [[ -n "${STUB_BIN_ONLY:-}" ]]; then
        printf '{"reason":"compiler-artifact","package_id":"path+file://%s/repo/native/ffxu-cli#0.1.0","manifest_path":"%s/repo/native/ffxu-cli/Cargo.toml","target":{"kind":["bin"],"name":"ffxu","src_path":"%s/repo/native/ffxu-cli/src/main.rs","test":true,"doctest":false},"profile":{"test":true},"executable":"%s"}\n' \
            "$STUB_TMP" "$STUB_TMP" "$STUB_TMP" "$STUB_TMP/fake-test-bin"
    elif [[ -n "${STUB_BENCH_TARGET:-}" ]]; then
        printf '{"reason":"compiler-artifact","package_id":"path+file://%s/repo/native/ffx-unity-core#0.1.0","manifest_path":"%s/repo/native/ffx-unity-core/Cargo.toml","target":{"kind":["bench"],"name":"mybench","src_path":"%s/repo/native/ffx-unity-core/benches/mybench.rs","test":false,"doctest":false},"profile":{"test":true},"executable":"%s"}\n' \
            "$STUB_TMP" "$STUB_TMP" "$STUB_TMP" "$STUB_TMP/fake-test-bin"
    else
        if [[ -n "${STUB_TWO_TESTS:-}" && -n "${STUB_REVERSE_JSON:-}" ]]; then
            printf '{"reason":"compiler-artifact","package_id":"path+file://%s/repo/native/ffx-unity-core#0.1.0","manifest_path":"%s/repo/native/ffx-unity-core/Cargo.toml","target":{"kind":["test"],"name":"two","src_path":"%s/repo/native/ffx-unity-core/tests/two.rs","test":true,"doctest":false},"profile":{"test":true},"executable":"%s"}\n' \
                "$STUB_TMP" "$STUB_TMP" "$STUB_TMP" "$STUB_TMP/fake-test-bin2"
        fi
        printf '{"reason":"compiler-artifact","package_id":"path+file://%s/repo/native/ffx-unity-core#0.1.0","manifest_path":"%s/repo/native/ffx-unity-core/Cargo.toml","target":{"kind":["lib"],"name":"fake","src_path":"%s/repo/native/ffx-unity-core/src/lib.rs","test":true,"doctest":true},"profile":{"test":true},"executable":"%s"}\n' \
            "$STUB_TMP" "$STUB_TMP" "$STUB_TMP" "$STUB_TMP/fake-test-bin"
        if [[ -n "${STUB_TWO_TESTS:-}" && -z "${STUB_REVERSE_JSON:-}" ]]; then
            printf '{"reason":"compiler-artifact","package_id":"path+file://%s/repo/native/ffx-unity-core#0.1.0","manifest_path":"%s/repo/native/ffx-unity-core/Cargo.toml","target":{"kind":["test"],"name":"two","src_path":"%s/repo/native/ffx-unity-core/tests/two.rs","test":true,"doctest":false},"profile":{"test":true},"executable":"%s"}\n' \
                "$STUB_TMP" "$STUB_TMP" "$STUB_TMP" "$STUB_TMP/fake-test-bin2"
        fi
    fi
elif [[ " $* " == *" --no-run "* ]]; then
    if [[ -n "${STUB_COMPILE_ERR:-}" ]]; then
        printf '%s\n' "$STUB_COMPILE_ERR" >&2
        exit "${STUB_CARGO_EXIT:-101}"
    fi
    cat > "$STUB_TMP/fake-test-bin" <<'EOS'
#!/usr/bin/env bash
printf '%s\n' "$@" > "$STUB_TEST_ARGS_OUT"
pwd > "$STUB_TEST_CWD_OUT"
printf '%s\n' "${CARGO_MANIFEST_DIR-<UNSET>}" > "$STUB_TEST_MANIFEST_OUT"
if [[ -n "${STUB_BIN_WRITE_SKIPS:-}" && -n "${FFXU_TEST_SKIPS:-}" ]]; then
    printf '%b' "$STUB_BIN_WRITE_SKIPS" >> "$FFXU_TEST_SKIPS"
fi
printf '%s\n' "$(basename "$0")" >> "$STUB_RUN_ORDER"
if flock -n "$CARGO_TARGET_DIR/.ffxu-target.lock" -c true; then
    printf 'unlocked\n' > "$STUB_TARGET_UNLOCKED"
else
    printf 'locked\n' > "$STUB_TARGET_UNLOCKED"
fi
printf 'running 0 tests\n\ntest result: ok. 0 passed; 0 failed; 0 ignored\n'
exit "${STUB_TEST_EXIT:-0}"
EOS
    chmod +x "$STUB_TMP/fake-test-bin"
    cp "$STUB_TMP/fake-test-bin" "$STUB_TMP/fake-test-bin2"
    if [[ -n "${STUB_ANSI:-}" ]]; then
        printf '\033[1m\033[92m  Executable\033[0m unittests src/lib.rs (%s)\n' "$STUB_TMP/fake-test-bin" >&2
    elif [[ " $* " != *" -q "* && " $* " != *" --quiet "* ]]; then
        printf '  Executable unittests src/lib.rs (%s)\n' "$STUB_TMP/fake-test-bin" >&2
        if [[ -n "${STUB_TWO_TESTS:-}" ]]; then
            printf '  Executable tests/two.rs (%s)\n' "$STUB_TMP/fake-test-bin2" >&2
        fi
    fi
else
    if [[ -n "${STUB_ANSI:-}" ]]; then
        printf '\033[1m\033[92m    Finished\033[0m `release` profile in 0.01s\n' >&2
    fi
    printf '   Doc-tests fake\n\nrunning 0 tests\n\ntest result: ok. 0 passed; 0 failed; 0 ignored\n'
fi
exit "${STUB_CARGO_EXIT:-0}"
EOF
chmod +x "$bin/cargo"

export STUB_TMP="$tmp"
export STUB_EVENTS="$tmp/events"
export STUB_CARGO_ARGS="$tmp/cargo.args"
export STUB_GAME_SEEN="$tmp/game.seen"
export STUB_SKIPS_PATH="$tmp/skips.path"
export STUB_TEST_ARGS_OUT="$tmp/test.args"
export STUB_TEST_CWD_OUT="$tmp/test.cwd"
export STUB_TEST_MANIFEST_OUT="$tmp/test.manifest"
export STUB_TARGET_UNLOCKED="$tmp/target.unlocked"
export STUB_RUN_ORDER="$tmp/run.order"

run_native() {
    : > "$STUB_EVENTS"
    : > "$STUB_CARGO_ARGS"
    : > "$STUB_GAME_SEEN"
    : > "$STUB_SKIPS_PATH"
    : > "$STUB_TEST_ARGS_OUT"
    : > "$STUB_TEST_CWD_OUT"
    : > "$STUB_TEST_MANIFEST_OUT"
    : > "$STUB_TARGET_UNLOCKED"
    : > "$STUB_RUN_ORDER"
    status=0
    PATH="$bin:$PATH" "$fake/tools/native.sh" "$@" > "$tmp/out" 2> "$tmp/err" || status=$?
    out=$(cat "$tmp/out")
    err=$(cat "$tmp/err")
    cargo_args=$(sed -n '1p' "$STUB_CARGO_ARGS")
    all_cargo_args=$(cat "$STUB_CARGO_ARGS")
    events=$(cat "$STUB_EVENTS")
}

# 1. Default crate list with auto-discovered game dir.
unset FFX_GAME_DIR || true
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test
[[ $status -eq 0 ]] || { echo "case 1: status=$status err=$err"; exit 1; }
[[ "$cargo_args" == "cargo test -j 4 --release -p ffx-unity-core -p ffx-import -p ffx-state-cs --no-run" ]] || {
    echo "case 1: bad cargo args: $cargo_args"; exit 1;
}
[[ "$(cat "$STUB_GAME_SEEN")" == "$game" ]] || { echo "case 1: wrong FFX_GAME_DIR"; exit 1; }
[[ "$(cat "$STUB_TARGET_UNLOCKED")" == unlocked ]] || {
    echo "case 1: test binary ran while the shared target lock was still held"; exit 1;
}
[[ "$(cat "$STUB_TEST_CWD_OUT")" == "$fake/native/ffx-unity-core" ]] || {
    echo "case 1: wrong test working directory: $(cat "$STUB_TEST_CWD_OUT")"; exit 1;
}
[[ "$(cat "$STUB_TEST_MANIFEST_OUT")" == "$fake/native/ffx-unity-core" ]] || {
    echo "case 1: wrong CARGO_MANIFEST_DIR in test binary: $(cat "$STUB_TEST_MANIFEST_OUT")"; exit 1;
}
[[ "$out" != *"Executable unittests"* && "$err" != *"Executable unittests"* && "$err" == *"     Running unittests src/lib.rs"* ]] || {
    echo "case 1: cargo's Executable lines were not replaced by Running on stderr: out=$out err=$err"; exit 1;
}
[[ "$out" == *"native test: 0 game-gated tests skipped (game folder present)"* ]] || {
    echo "case 1: bad summary: $out"; exit 1;
}

# 2. Explicit package flags (-p, --package, --package=, -p<crate>, --workspace, --all) pass through untouched.
for flag_case in \
    "-p ffx-import" \
    "--package ffx-import" \
    "--package=ffx-import" \
    "-pffx-import" \
    "--workspace" \
    "--all"
do
    read -r -a args <<< "$flag_case"
    STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test "${args[@]}"
    [[ $status -eq 0 ]] || { echo "case 2 ($flag_case): status=$status err=$err"; exit 1; }
    [[ "$cargo_args" == "cargo test -j 4 --release $flag_case --no-run" ]] || {
        echo "case 2 ($flag_case): bad cargo args: $cargo_args"; exit 1;
    }
done

# 3. Unqualified --test NAME routes to the single owning crate (file and dir/main.rs, with/without linux).
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test --test setup_check
[[ $status -eq 0 && "$cargo_args" == "cargo test -j 4 --release -p ffx-import --test setup_check --no-run" ]] || {
    echo "case 3a: status=$status args=$cargo_args err=$err"; exit 1;
}
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test linux --test=state_gen -- --nocapture
[[ $status -eq 0 && "$cargo_args" == "cargo test -j 4 --release -p ffx-state-cs --test=state_gen --no-run -- --nocapture" ]] || {
    echo "case 3b: status=$status args=$cargo_args err=$err"; exit 1;
}
[[ "$(cat "$STUB_TEST_ARGS_OUT")" == "--nocapture" ]] || {
    echo "case 3b: test binary got wrong args: $(cat "$STUB_TEST_ARGS_OUT")"; exit 1;
}
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test --test dir_suite
[[ $status -eq 0 && "$cargo_args" == "cargo test -j 4 --release -p ffx-unity-core --test dir_suite --no-run" ]] || {
    echo "case 3c: status=$status args=$cargo_args err=$err"; exit 1;
}
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test --test ap_share --test save_guard
[[ $status -eq 0 && "$cargo_args" == "cargo test -j 4 --release -p ffx-unity-core --test ap_share --test save_guard --no-run" ]] || {
    echo "case 3d: status=$status args=$cargo_args err=$err"; exit 1;
}

# 4. --test NAME owned by NO default crate fails loudly BEFORE taking the build lock.
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test --test nonexistent_suite
[[ $status -eq 2 ]] || { echo "case 4a: expected exit 2, got $status"; exit 1; }
[[ "$err" == *"no default crate"* && "$err" == *"nonexistent_suite"* ]] || { echo "case 4a: bad err: $err"; exit 1; }
[[ "$events" != *"take_build_lock"* ]] || { echo "case 4a: took build lock"; exit 1; }

# Non-default crate (ffxu-cli) also fails clearly and suggests -p <crate>.
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test --test cli_only
[[ $status -eq 2 && "$err" == *"pass -p <crate>"* && "$events" != *"take_build_lock"* ]] || {
    echo "case 4b: status=$status err=$err events=$events"; exit 1;
}

# 5. --test NAME owned by TWO crates fails loudly BEFORE taking the build lock; explicit -p resolves it.
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test --test dup_target
[[ $status -eq 2 ]] || { echo "case 5a: expected exit 2, got $status"; exit 1; }
[[ "$err" == *"owned by multiple crates"* && "$err" == *"ffx-unity-core"* && "$err" == *"ffx-import"* ]] || {
    echo "case 5a: bad err: $err"; exit 1;
}
[[ "$events" != *"take_build_lock"* ]] || { echo "case 5a: took build lock"; exit 1; }

STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test -p ffx-import --test dup_target
[[ $status -eq 0 && "$cargo_args" == "cargo test -j 4 --release -p ffx-import --test dup_target --no-run" ]] || {
    echo "case 5b: status=$status args=$cargo_args err=$err"; exit 1;
}

# 6. Multiple --test targets spanning different crates fail clearly before locking.
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test --test setup_check --test ap_share
[[ $status -eq 2 && "$err" == *"span multiple crates"* && "$events" != *"take_build_lock"* ]] || {
    echo "case 6: status=$status err=$err events=$events"; exit 1;
}

# 7. Edge cases: missing/empty/path-traversal --test, flag-like target name, and -- passthrough.
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test --test
[[ $status -eq 2 && "$err" == *"requires a test target name"* && "$events" != *"take_build_lock"* ]] || {
    echo "case 7a: status=$status err=$err"; exit 1;
}
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test --test=
[[ $status -eq 2 && "$err" == *"invalid --test target name"* && "$events" != *"take_build_lock"* ]] || {
    echo "case 7b: status=$status err=$err"; exit 1;
}
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test --test ../tests/ap_share
[[ $status -eq 2 && "$err" == *"invalid --test target name"* && "$events" != *"take_build_lock"* ]] || {
    echo "case 7c: status=$status err=$err"; exit 1;
}
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test --test --workspace
[[ $status -eq 2 && "$err" == *"no default crate"* && "$events" != *"take_build_lock"* ]] || {
    echo "case 7d: status=$status err=$err"; exit 1;
}
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test -- --test nonexistent_after_sep
[[ $status -eq 0 && "$cargo_args" == "cargo test -j 4 --release -p ffx-unity-core -p ffx-import -p ffx-state-cs --no-run -- --test nonexistent_after_sep" ]] || {
    echo "case 7e: status=$status args=$cargo_args err=$err"; exit 1;
}

# 8. FFX_GAME_DIR="" opts out of find-game.sh and summarizes unique skips; configured missing fails at once.
FFX_GAME_DIR="" STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="t::b\nt::a\nt::a\n" STUB_CARGO_EXIT=0 run_native test
[[ $status -eq 0 ]] || { echo "case 8a: status=$status err=$err"; exit 1; }
[[ "$events" != *"find-game"* ]] || { echo "case 8a: unexpectedly called find-game.sh"; exit 1; }
[[ "$(cat "$STUB_GAME_SEEN")" == "<UNSET>" ]] || { echo "case 8a: FFX_GAME_DIR should be unset"; exit 1; }
[[ "$out" == *"native test: 2 game-gated tests skipped: no game folder"* ]] || { echo "case 8a: bad summary: $out"; exit 1; }
[[ ! -e "$(cat "$STUB_SKIPS_PATH")" ]] || { echo "case 8a: skips file leaked"; exit 1; }

FFX_GAME_DIR="$tmp/missing-game" STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test
[[ $status -eq 1 && "$err" == *"configured FFX_GAME_DIR is missing"* && "$events" != *"take_build_lock"* ]] || {
    echo "case 8b: status=$status err=$err events=$events"; exit 1;
}

# 9. Failing cargo test exit code is never hidden by the skip summary, and EXIT cleanup still runs build_lock_exit.
FFX_GAME_DIR="" STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="t::one\n" STUB_CARGO_EXIT=101 run_native test
[[ $status -eq 101 ]] || { echo "case 9: expected 101, got $status"; exit 1; }
[[ "$out" == *"native test: 1 game-gated tests skipped: no game folder"* ]] || {
    echo "case 9: summary missing on failure: $out"; exit 1;
}
[[ "$events" == *"build_lock_exit"* ]] || { echo "case 9: build_lock_exit was clobbered: $events"; exit 1; }
[[ ! -e "$(cat "$STUB_SKIPS_PATH")" ]] || { echo "case 9: skips file leaked"; exit 1; }

# 9b. A test-binary failure after the target lock is released keeps its exit code and the skip summary.
FFX_GAME_DIR="" STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="t::one\n" STUB_CARGO_EXIT=0 STUB_TEST_EXIT=101 \
    run_native test -p ffx-unity-core --lib
[[ $status -eq 101 ]] || { echo "case 9b: expected 101, got $status"; exit 1; }
[[ "$(cat "$STUB_TARGET_UNLOCKED")" == unlocked ]] || { echo "case 9b: target stayed locked"; exit 1; }
[[ "$out" == *"native test: 1 game-gated tests skipped: no game folder"* ]] || {
    echo "case 9b: summary missing on test failure: $out"; exit 1;
}
[[ "$err" == *"error: test failed, to rerun pass \`-p ffx-unity-core --lib\`"* ]] || {
    echo "case 9b: missing cargo-style failure line: $err"; exit 1;
}
[[ "$events" == *"build_lock_exit"* ]] || { echo "case 9b: build_lock_exit was clobbered"; exit 1; }

# 9c. --no-fail-fast runs every copied target and prints Cargo's per-target errors and summary.
FFX_GAME_DIR="" STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 STUB_TEST_EXIT=101 \
    STUB_TWO_TESTS=1 run_native test --no-fail-fast
[[ $status -eq 101 ]] || { echo "case 9c: expected 101, got $status"; exit 1; }
[[ "$err" == *"error: test failed, to rerun pass \`-p ffx-unity-core --lib\`"* ]] || {
    echo "case 9c: missing lib failure line: $err"; exit 1;
}
[[ "$err" == *"error: test failed, to rerun pass \`-p ffx-unity-core --test two\`"* ]] || {
    echo "case 9c: missing integration failure line: $err"; exit 1;
}
[[ "$err" == *"error: 2 targets failed:"* ]] || { echo "case 9c: missing summary: $err"; exit 1; }

# 10. Verify EXIT trap removes the skip file even if native.sh aborts before reaching its trailing rm -f.
rm -f "$fake/tools/native.sh"
sed 's/rm -f -- "\$skips"/:/' "$repo/tools/native.sh" > "$fake/tools/native.sh"
chmod +x "$fake/tools/native.sh"
FFX_GAME_DIR="" STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="t::trap\n" STUB_CARGO_EXIT=0 run_native test
[[ $status -eq 0 ]] || { echo "case 10: status=$status err=$err"; exit 1; }
[[ "$events" == *"build_lock_exit"* ]] || { echo "case 10: build_lock_exit did not run: $events"; exit 1; }
[[ ! -e "$(cat "$STUB_SKIPS_PATH")" ]] || { echo "case 10: EXIT trap did not clean up skips file"; exit 1; }

# 11. clippy lints the same default crates (--all-targets -- -D warnings) in one call under the build lock.
cp "$repo/tools/native.sh" "$repo/tools/mem-guard.sh" "$fake/tools/"
chmod +x "$fake/tools/native.sh"
STUB_CARGO_EXIT=0 run_native clippy
[[ $status -eq 0 ]] || { echo "case 11: status=$status err=$err"; exit 1; }
[[ "$cargo_args" == "cargo clippy -j 4 -p ffx-unity-core -p ffx-import -p ffx-state-cs --all-targets -- -D warnings" ]] || {
    echo "case 11: bad cargo args: $cargo_args"; exit 1;
}
[[ "$events" == *"take_build_lock"* && "$events" == *"build_lock_exit"* ]] || {
    echo "case 11: build lock not taken/released: $events"; exit 1;
}

# 12. Bin-only crate (no library target / doctest=false) does NOT invoke `cargo test --doc`.
STUB_BIN_ONLY=1 FFX_GAME_DIR="" STUB_CARGO_EXIT=0 run_native test -p ffxu-cli
[[ $status -eq 0 ]] || { echo "case 12: status=$status err=$err"; exit 1; }
[[ "$all_cargo_args" != *" --doc"* ]] || { echo "case 12: unexpectedly ran --doc for bin-only crate: $all_cargo_args"; exit 1; }

# 12b. A positional TESTNAME filter before `--` skips `--doc`, matching Cargo.
FFX_GAME_DIR="" STUB_CARGO_EXIT=0 run_native test -p ffx-unity-core sensor
[[ $status -eq 0 ]] || { echo "case 12b: status=$status err=$err"; exit 1; }
[[ "$all_cargo_args" != *" --doc"* ]] || { echo "case 12b: unexpectedly ran --doc for positional filter: $all_cargo_args"; exit 1; }
[[ "$(cat "$STUB_TEST_ARGS_OUT")" == "sensor" ]] || { echo "case 12b: filter not forwarded: $(cat "$STUB_TEST_ARGS_OUT")"; exit 1; }

# 13. -q / --quiet suppresses Running lines, forwards --quiet to libtest, and keeps deterministic order.
STUB_TWO_TESTS=1 STUB_REVERSE_JSON=1 FFX_GAME_DIR="" STUB_CARGO_EXIT=0 run_native test -q
[[ $status -eq 0 ]] || { echo "case 13: status=$status err=$err"; exit 1; }
[[ "$err" != *"Running "* && "$out" != *"Running "* ]] || { echo "case 13: -q still printed Running: out=$out err=$err"; exit 1; }
[[ "$(cat "$STUB_TEST_ARGS_OUT")" == "--quiet" ]] || { echo "case 13: test binary did not get --quiet: $(cat "$STUB_TEST_ARGS_OUT")"; exit 1; }
[[ "$(tr '\n' ',' < "$STUB_RUN_ORDER")" == "fake-test-bin,fake-test-bin2," ]] || {
    echo "case 13: -q lost deterministic lib-before-test order: $(cat "$STUB_RUN_ORDER")"; exit 1;
}

# 14. ANSI-colored Executable and Finished lines are still stripped and turned into clean Running lines.
STUB_ANSI=1 FFX_GAME_DIR="" STUB_CARGO_EXIT=0 run_native test --color=always
[[ $status -eq 0 ]] || { echo "case 14: status=$status err=$err"; exit 1; }
[[ "$err" != *"Executable"* && "$err" == *"     Running unittests src/lib.rs"* ]] || {
    echo "case 14: ANSI Executable not replaced: err=$err"; exit 1;
}
[[ "$out" != *"Finished"* ]] || { echo "case 14: ANSI Finished leaked from doc.log: out=$out"; exit 1; }

# 15. User --message-format is stripped before adding --message-format=json in the JSON query step.
FFX_GAME_DIR="" STUB_CARGO_EXIT=0 run_native test --message-format=short -p ffx-unity-core --lib
[[ $status -eq 0 ]] || { echo "case 15a: status=$status err=$err"; exit 1; }
json_line=$(sed -n '2p' "$STUB_CARGO_ARGS")
[[ "$json_line" != *"--message-format=short"* && "$json_line" == *"--message-format=json"* ]] || {
    echo "case 15a: bad json cargo args: $json_line"; exit 1;
}
FFX_GAME_DIR="" STUB_CARGO_EXIT=0 run_native test --message-format short -p ffx-unity-core --lib
[[ $status -eq 0 ]] || { echo "case 15b: status=$status err=$err"; exit 1; }
json_line=$(sed -n '2p' "$STUB_CARGO_ARGS")
[[ "$json_line" != *"--message-format short"* && "$json_line" == *"--message-format=json"* ]] || {
    echo "case 15b: bad json cargo args: $json_line"; exit 1;
}

# 16. Bench/example test targets (target.test=false, profile.test=true) are still selected and run.
STUB_BENCH_TARGET=1 FFX_GAME_DIR="" STUB_CARGO_EXIT=0 run_native test --all-targets
[[ $status -eq 0 ]] || { echo "case 16: status=$status err=$err"; exit 1; }
[[ "$(cat "$STUB_RUN_ORDER")" == "fake-test-bin" ]] || {
    echo "case 16: bench target with target.test=false was skipped: $(cat "$STUB_RUN_ORDER")"; exit 1;
}

# 17. Compile error prints Cargo diagnostics to stderr, exits non-zero, cleans up temp dir and locks.
compile_tmp="$tmp/compile-err-tmp"
mkdir -p "$compile_tmp"
TMPDIR="$compile_tmp" STUB_COMPILE_ERR="error[E0425]: cannot find value \`missing\`" STUB_CARGO_EXIT=101 \
    FFX_GAME_DIR="" run_native test -p ffx-unity-core --lib
[[ $status -eq 101 ]] || { echo "case 17: expected 101, got $status"; exit 1; }
[[ "$err" == *"error[E0425]: cannot find value"* ]] || { echo "case 17: compile error missing on stderr: err=$err out=$out"; exit 1; }
[[ "$events" == *"build_lock_exit"* ]] || { echo "case 17: build lock not released"; exit 1; }
[[ -z "$(ls -A "$compile_tmp")" ]] || { echo "case 17: temp dir leaked: $(ls -A "$compile_tmp")"; exit 1; }

# 18. Copied test binary itself inherits FFXU_TEST_SKIPS and its writes appear in the final skip summary.
FFX_GAME_DIR="" STUB_BIN_WRITE_SKIPS="bin::skip_a\nbin::skip_b\nbin::skip_a\n" STUB_CARGO_EXIT=0 \
    run_native test -p ffx-unity-core --lib
[[ $status -eq 0 ]] || { echo "case 18: status=$status err=$err"; exit 1; }
[[ "$out" == *"  skipped (no game): bin::skip_a"* && "$out" == *"native test: 2 game-gated tests skipped: no game folder"* ]] || {
    echo "case 18: test binary skips not summarized: $out"; exit 1;
}

printf 'native.sh test routing: PASS\n'
