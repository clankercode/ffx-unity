#!/usr/bin/env bash
# Build and test the native Unity plugin under the shared resource cap.
set -euo pipefail
repo="$(cd -- "$(dirname -- "$0")/.." && pwd)"
FFXU_LOCK_COMMAND="$0 $*"
# one Cargo target and one ffx-rust source path for every worktree (tools/wt.sh): the same source
# path keeps the shared target's cache valid (14 GB not rebuilt per lane); Cargo locks the target
root=$repo
# shellcheck source=tools/shared.sh
. "$repo/tools/shared.sh"   # $shared and take_build_lock
export CARGO_TARGET_DIR="${CARGO_TARGET_DIR:-$shared/.build/cargo-target}"
export FFX_NO_STEAM=1
cap=("$repo/tools/capped.sh" nice -n 15)
command="${1:-}"
platform="${2:-linux}"
if [[ "$command" == test ]]; then
    shift || true
    if [[ "${1:-}" == linux || "${1:-}" == windows ]]; then
        platform="$1"
        shift
    else
        platform=linux
    fi
    test_args=("$@")
fi
target=x86_64-pc-windows-msvc
case "$platform" in
    linux) unity_os=Linux; plugin=libffx_unity_core.so; artifact="$CARGO_TARGET_DIR/release/$plugin" ;;
    windows) unity_os=Windows; plugin=ffx_unity_core.dll; artifact="$CARGO_TARGET_DIR/$target/release/$plugin" ;;
    *) printf 'Unknown platform: %s\n' "$platform" >&2; exit 2 ;;
esac
own="$repo/.build/native/$platform/$plugin"   # this checkout's own copy of the plug-in it built last
# cargo is a heavy build: one at a time on the machine, with Unity builds too (install-unity only copies a file)
# Cargo's fingerprint for a workspace member is the same in every checkout (it hashes the path relative to the
# workspace), and freshness is by file times. So with one shared target, a checkout whose files are older than
# another checkout's last build gets that build's library and test binary as "fresh" (2026-12-05: progress build
# 025 shipped battle-menus' unlanded plug-in, and its native tests ran baaj-models' test binary). When the last
# build came from another checkout, mark this checkout's crates newer, so Cargo rebuilds them from this source
# (only our crates; the shared ffx-rust copy is the same everywhere and stays cached).
own_crates_newest() {
    local stamp="$CARGO_TARGET_DIR/.ffxu-last-checkout"
    if [[ "$(cat "$stamp" 2>/dev/null)" != "$repo" ]]; then
        find "$repo/native/ffx-unity-core" "$repo/native/ffx-import" "$repo/native/ffx-state-cs" \
             "$repo/native/ffxu-cli" "$repo/native/include" -type f -exec touch -- {} +
        mkdir -p "$CARGO_TARGET_DIR"
        printf '%s\n' "$repo" > "$stamp"
        printf 'native: the shared Cargo target was last built from another checkout; rebuilding this one'"'"'s crates\n' >&2
    fi
}
default_crates=(ffx-unity-core ffx-import ffx-state-cs)
default_pkg_args=()
for crate in "${default_crates[@]}"; do
    default_pkg_args+=(-p "$crate")
done
if [[ "$command" == test ]]; then
    # Game-gated tests (the editors' round trips, the archive readers, the headless boot, ffx-import)
    # run only with the game; without FFX_GAME_DIR they returned early and passed unseen in lanes and
    # releases (B134/B138/B232). Resolve/validate game dir and test routing before taking the build
    # lock so a misconfigured folder or unknown/ambiguous --test target fails at once.
    if [[ -n "${FFX_GAME_DIR:-}" ]]; then
        if [[ ! -f "$FFX_GAME_DIR/FFX.exe" || ! -f "$FFX_GAME_DIR/data/FFX_Data.vbf" ]]; then
            printf 'native test: configured FFX_GAME_DIR is missing FFX.exe or data/FFX_Data.vbf\n' >&2
            exit 1
        fi
        export FFX_GAME_DIR
    elif [[ -z ${FFX_GAME_DIR+x} ]]; then
        if game="$("$repo/tools/find-game.sh" 2>/dev/null)"; then
            export FFX_GAME_DIR="$game"
        fi
    else
        # FFX_GAME_DIR="" (set, empty): explicitly run without a game folder.
        unset FFX_GAME_DIR
    fi

    # Extra arguments after the optional platform go to cargo test (B205:
    # `tools/native.sh test linux --test fast_paths_census`). Default runs default_crates
    # (ffx-unity-core, ffx-import, ffx-state-cs); an explicit -p/--package/--workspace/--all
    # is passed through, and an unqualified --test NAME targets the single default crate that
    # owns tests/NAME.rs (or tests/NAME/main.rs), failing loudly if zero or multiple crates own it.
    has_pkg=0
    test_targets=()
    for ((i = 0; i < ${#test_args[@]}; i++)); do
        case "${test_args[i]}" in
            --) break ;;
            -p|--package)
                has_pkg=1
                (( ++i ))
                ;;
            -p?*|--package=*|--workspace|--all)
                has_pkg=1
                ;;
            --test)
                if (( i + 1 >= ${#test_args[@]} )); then
                    printf 'native test: --test requires a test target name\n' >&2
                    exit 2
                fi
                test_targets+=("${test_args[i + 1]}")
                (( ++i ))
                ;;
            --test=*)
                test_targets+=("${test_args[i]#--test=}")
                ;;
        esac
    done
    pkg_args=()
    if (( ! has_pkg )); then
        if (( ${#test_targets[@]} > 0 )); then
            routed_crate=""
            for target_name in "${test_targets[@]}"; do
                if [[ -z "$target_name" || "$target_name" == */* ]]; then
                    printf "native test: invalid --test target name '%s'\n" "$target_name" >&2
                    exit 2
                fi
                owners=()
                for crate in "${default_crates[@]}"; do
                    if [[ -f "$repo/native/$crate/tests/$target_name.rs" || -f "$repo/native/$crate/tests/$target_name/main.rs" ]]; then
                        owners+=("$crate")
                    fi
                done
                if (( ${#owners[@]} == 0 )); then
                    printf "native test: no default crate (%s) owns --test '%s'; pass -p <crate> if it lives elsewhere\n" \
                        "${default_crates[*]}" "$target_name" >&2
                    exit 2
                elif (( ${#owners[@]} > 1 )); then
                    printf "native test: --test '%s' is owned by multiple crates (%s); pass -p <crate>\n" \
                        "$target_name" "${owners[*]}" >&2
                    exit 2
                fi
                if [[ -z "$routed_crate" ]]; then
                    routed_crate="${owners[0]}"
                elif [[ "$routed_crate" != "${owners[0]}" ]]; then
                    printf 'native test: --test targets span multiple crates (%s, %s); run them separately or pass -p <crate>\n' \
                        "$routed_crate" "${owners[0]}" >&2
                    exit 2
                fi
            done
            pkg_args=(-p "$routed_crate")
        else
            pkg_args=("${default_pkg_args[@]}")
        fi
    fi
fi
case "$command" in
    build|test|clippy)
        FFX_RUST_DIR="$("$repo/tools/ffx-rust-source.sh" --write-config)"
        export FFX_RUST_DIR
        take_build_lock
        # Cargo locks the shared target only while it compiles; a test run then executes (and re-executes) the
        # built files for minutes. A second checkout's build in that window replaced a test binary and an rlib
        # under release 123 twice (2026-12-10). Hold the target for the whole build/clippy/test run.
        mkdir -p "$CARGO_TARGET_DIR"
        exec 8> "$CARGO_TARGET_DIR/.ffxu-target.lock"
        if ! flock -n 8; then
            printf 'native: waiting for the shared Cargo target (another checkout is building or testing)\n' >&2
            flock 8
        fi
        own_crates_newest
        ;;
esac
cd "$repo/native"
case "$command" in
    build)
        if [[ "$platform" == linux ]]; then
            "${cap[@]}" cargo build -j "${CARGO_BUILD_JOBS:-4}" --release -p ffx-unity-core
        else
            export PATH="$FFX_RUST_DIR/tools/shims:$PATH"
            eval "$("$FFX_RUST_DIR/tools/xwin-env.sh" "$target")"
            "${cap[@]}" cargo xwin build -j "${CARGO_BUILD_JOBS:-4}" --release -p ffx-unity-core --target "$target"
        fi
        # The Cargo target is shared by every worktree, so its plug-in is whichever checkout built last. Copy this
        # checkout's build out while the build lock is held; install-unity installs only that copy (2026-12-04: a lane
        # installed another lane's library and lost an test-box run).
        install -Dm755 -- "$artifact" "$own"
        git -C "$repo" rev-parse --short HEAD > "$own.rev"
        printf 'Built %s (this checkout'"'"'s copy: %s)\n' "$artifact" "$own"
        ;;
    test)
        skips="$(mktemp "${TMPDIR:-/tmp}/ffxu-native-skips.XXXXXX")"
        _native_test_cleanup() {
            rm -f -- "${skips:-}"
            build_lock_exit
        }
        trap _native_test_cleanup EXIT
        export FFXU_TEST_SKIPS="$skips"
        status=0
        "${cap[@]}" cargo test -j "${CARGO_BUILD_JOBS:-4}" --release "${pkg_args[@]}" "${test_args[@]}" || status=$?
        skipped="$(grep . "$skips" 2>/dev/null | sort -u | grep -c . || true)"
        if [[ "$skipped" -gt 0 ]]; then
            grep . "$skips" | sort -u | sed 's/^/  skipped (no game): /'
            printf 'native test: %s game-gated tests skipped: no game folder\n' "$skipped"
        elif [[ -n "${FFX_GAME_DIR:-}" ]]; then
            printf 'native test: 0 game-gated tests skipped (game folder present)\n'
        else
            printf 'native test: 0 game-gated tests skipped: no game folder\n'
        fi
        rm -f -- "$skips"
        exit "$status"
        ;;
    clippy) "${cap[@]}" cargo clippy -j "${CARGO_BUILD_JOBS:-4}" "${default_pkg_args[@]}" --all-targets -- -D warnings ;;
    install-unity)
        if [[ ! -f "$own" ]]; then
            printf 'No plug-in built in this checkout (%s): run tools/native.sh build %s first.\n' "$own" "$platform" >&2
            exit 1
        fi
        dest="$repo/unity/FFXUnity/Assets/FFXU/Plugins/$unity_os/x86_64"
        install -Dm755 -- "$own" "$dest/$plugin"
        printf 'Installed %s, built at %s\n' "$dest/$plugin" "$(cat "$own.rev" 2>/dev/null || echo '?')"
        ;;
    *) printf 'Usage: tools/native.sh {build [linux|windows]|test [linux [cargo test args]]|clippy|install-unity [linux|windows]}\n' >&2; exit 2 ;;
esac
