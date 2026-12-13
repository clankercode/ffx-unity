#!/usr/bin/env bash
# Unit tests for tools/native.sh's test argument routing, FFX_GAME_DIR handling, skip summary,
# exit-code propagation, private test-binary copies (run with the shared target lock released)
# and test working directories. Runs a copy of tools/native.sh in an isolated temp checkout with
# stubbed shared/capped/find-game/ffx-rust-source/cargo so no build lock or real Cargo is used.
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT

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

cp "$repo/tools/native.sh" "$fake/tools/native.sh"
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
    printf '{"reason":"compiler-artifact","manifest_path":"%s/repo/native/ffx-unity-core/Cargo.toml","target":{"kind":["lib"],"name":"fake","src_path":"%s/repo/native/ffx-unity-core/src/lib.rs","test":true},"profile":{"test":true},"executable":"%s"}\n' \
        "$STUB_TMP" "$STUB_TMP" "$STUB_TMP/fake-test-bin"
    if [[ -n "${STUB_TWO_TESTS:-}" ]]; then
        printf '{"reason":"compiler-artifact","manifest_path":"%s/repo/native/ffx-unity-core/Cargo.toml","target":{"kind":["test"],"name":"two","src_path":"%s/repo/native/ffx-unity-core/tests/two.rs","test":true},"profile":{"test":true},"executable":"%s"}\n' \
            "$STUB_TMP" "$STUB_TMP" "$STUB_TMP/fake-test-bin2"
    fi
elif [[ " $* " == *" --no-run "* ]]; then
    cat > "$STUB_TMP/fake-test-bin" <<'EOS'
#!/usr/bin/env bash
printf '%s\n' "$@" > "$STUB_TEST_ARGS_OUT"
pwd > "$STUB_TEST_CWD_OUT"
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
    printf '  Executable unittests src/lib.rs (%s)\n' "$STUB_TMP/fake-test-bin"
    if [[ -n "${STUB_TWO_TESTS:-}" ]]; then
        printf '  Executable tests/two.rs (%s)\n' "$STUB_TMP/fake-test-bin2"
    fi
else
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
export STUB_TARGET_UNLOCKED="$tmp/target.unlocked"

run_native() {
    : > "$STUB_EVENTS"
    : > "$STUB_CARGO_ARGS"
    : > "$STUB_GAME_SEEN"
    : > "$STUB_SKIPS_PATH"
    : > "$STUB_TEST_ARGS_OUT"
    : > "$STUB_TEST_CWD_OUT"
    : > "$STUB_TARGET_UNLOCKED"
    status=0
    PATH="$bin:$PATH" "$fake/tools/native.sh" "$@" > "$tmp/out" 2> "$tmp/err" || status=$?
    out=$(cat "$tmp/out")
    err=$(cat "$tmp/err")
    cargo_args=$(sed -n '1p' "$STUB_CARGO_ARGS")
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
[[ "$out" != *"Executable unittests"* && "$out" == *"     Running unittests src/lib.rs"* ]] || {
    echo "case 1: cargo's Executable lines were not replaced by Running: $out"; exit 1;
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
[[ "$err" == *"error: test failed, to rerun pass \`--lib\`"* ]] || {
    echo "case 9b: missing cargo-style failure line: $err"; exit 1;
}
[[ "$events" == *"build_lock_exit"* ]] || { echo "case 9b: build_lock_exit was clobbered"; exit 1; }

# 9c. --no-fail-fast runs every copied target and prints Cargo's per-target errors and summary.
FFX_GAME_DIR="" STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 STUB_TEST_EXIT=101 \
    STUB_TWO_TESTS=1 run_native test --no-fail-fast
[[ $status -eq 101 ]] || { echo "case 9c: expected 101, got $status"; exit 1; }
[[ "$err" == *"error: test failed, to rerun pass \`--lib\`"* ]] || {
    echo "case 9c: missing lib failure line: $err"; exit 1;
}
[[ "$err" == *"error: test failed, to rerun pass \`--test two\`"* ]] || {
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
cp "$repo/tools/native.sh" "$fake/tools/native.sh"
chmod +x "$fake/tools/native.sh"
STUB_CARGO_EXIT=0 run_native clippy
[[ $status -eq 0 ]] || { echo "case 11: status=$status err=$err"; exit 1; }
[[ "$cargo_args" == "cargo clippy -j 4 -p ffx-unity-core -p ffx-import -p ffx-state-cs --all-targets -- -D warnings" ]] || {
    echo "case 11: bad cargo args: $cargo_args"; exit 1;
}
[[ "$events" == *"take_build_lock"* && "$events" == *"build_lock_exit"* ]] || {
    echo "case 11: build lock not taken/released: $events"; exit 1;
}

printf 'native.sh test routing: PASS\n'
