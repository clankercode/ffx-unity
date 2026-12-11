#!/usr/bin/env bash
# Unit tests for tools/native.sh's test argument routing, FFX_GAME_DIR handling, skip summary,
# and exit-code propagation. Runs a copy of tools/native.sh in an isolated temp checkout with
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
exit "${STUB_CARGO_EXIT:-0}"
EOF
chmod +x "$bin/cargo"

export STUB_TMP="$tmp"
export STUB_EVENTS="$tmp/events"
export STUB_CARGO_ARGS="$tmp/cargo.args"
export STUB_GAME_SEEN="$tmp/game.seen"
export STUB_SKIPS_PATH="$tmp/skips.path"

run_native() {
    : > "$STUB_EVENTS"
    : > "$STUB_CARGO_ARGS"
    : > "$STUB_GAME_SEEN"
    : > "$STUB_SKIPS_PATH"
    status=0
    PATH="$bin:$PATH" "$fake/tools/native.sh" "$@" > "$tmp/out" 2> "$tmp/err" || status=$?
    out=$(cat "$tmp/out")
    err=$(cat "$tmp/err")
    cargo_args=$(cat "$STUB_CARGO_ARGS")
    events=$(cat "$STUB_EVENTS")
}

# 1. Default crate list with auto-discovered game dir.
unset FFX_GAME_DIR || true
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test
[[ $status -eq 0 ]] || { echo "case 1: status=$status err=$err"; exit 1; }
[[ "$cargo_args" == "cargo test -j 4 --release -p ffx-unity-core -p ffx-import -p ffx-state-cs" ]] || {
    echo "case 1: bad cargo args: $cargo_args"; exit 1;
}
[[ "$(cat "$STUB_GAME_SEEN")" == "$game" ]] || { echo "case 1: wrong FFX_GAME_DIR"; exit 1; }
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
    [[ "$cargo_args" == "cargo test -j 4 --release $flag_case" ]] || {
        echo "case 2 ($flag_case): bad cargo args: $cargo_args"; exit 1;
    }
done

# 3. Unqualified --test NAME routes to the single owning crate (file and dir/main.rs, with/without linux).
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test --test setup_check
[[ $status -eq 0 && "$cargo_args" == "cargo test -j 4 --release -p ffx-import --test setup_check" ]] || {
    echo "case 3a: status=$status args=$cargo_args err=$err"; exit 1;
}
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test linux --test=state_gen -- --nocapture
[[ $status -eq 0 && "$cargo_args" == "cargo test -j 4 --release -p ffx-state-cs --test=state_gen -- --nocapture" ]] || {
    echo "case 3b: status=$status args=$cargo_args err=$err"; exit 1;
}
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test --test dir_suite
[[ $status -eq 0 && "$cargo_args" == "cargo test -j 4 --release -p ffx-unity-core --test dir_suite" ]] || {
    echo "case 3c: status=$status args=$cargo_args err=$err"; exit 1;
}
STUB_FIND_GAME="$game" STUB_WRITE_SKIPS="" STUB_CARGO_EXIT=0 run_native test --test ap_share --test save_guard
[[ $status -eq 0 && "$cargo_args" == "cargo test -j 4 --release -p ffx-unity-core --test ap_share --test save_guard" ]] || {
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
[[ $status -eq 0 && "$cargo_args" == "cargo test -j 4 --release -p ffx-import --test dup_target" ]] || {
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
[[ $status -eq 0 && "$cargo_args" == "cargo test -j 4 --release -p ffx-unity-core -p ffx-import -p ffx-state-cs -- --test nonexistent_after_sep" ]] || {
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
