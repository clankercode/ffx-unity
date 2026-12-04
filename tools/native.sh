#!/usr/bin/env bash
# Build and test the native Unity plugin under the shared resource cap.
set -euo pipefail
repo="$(cd -- "$(dirname -- "$0")/.." && pwd)"
# one Cargo target and one ffx-rust source path for every worktree (tools/wt.sh): the same source
# path keeps the shared target's cache valid (14 GB not rebuilt per lane); Cargo locks the target
root=$repo
# shellcheck source=tools/shared.sh
. "$repo/tools/shared.sh"   # $shared and take_build_lock
export FFX_RUST_DIR="${FFX_RUST_DIR:-$shared/upstream/ffx-rust}"
export CARGO_TARGET_DIR="${CARGO_TARGET_DIR:-$shared/.build/cargo-target}"
export FFX_NO_STEAM=1
cd "$repo/native"
cap=("$repo/tools/capped.sh" nice -n 15)
command="${1:-}"
platform="${2:-linux}"
target=x86_64-pc-windows-msvc
case "$platform" in
    linux) unity_os=Linux; plugin=libffx_unity_core.so; artifact="$CARGO_TARGET_DIR/release/$plugin" ;;
    windows) unity_os=Windows; plugin=ffx_unity_core.dll; artifact="$CARGO_TARGET_DIR/$target/release/$plugin" ;;
    *) printf 'Unknown platform: %s\n' "$platform" >&2; exit 2 ;;
esac
# cargo is a heavy build: one at a time on the machine, with Unity builds too (install-unity only copies a file)
case "$command" in build|test|clippy) take_build_lock ;; esac
case "$command" in
    build)
        if [[ "$platform" == linux ]]; then
            "${cap[@]}" cargo build -j "${CARGO_BUILD_JOBS:-4}" --release -p ffx-unity-core
        else
            export PATH="$FFX_RUST_DIR/tools/shims:$PATH"
            eval "$("$FFX_RUST_DIR/tools/xwin-env.sh" "$target")"
            "${cap[@]}" cargo xwin build -j "${CARGO_BUILD_JOBS:-4}" --release -p ffx-unity-core --target "$target"
        fi
        printf 'Built %s\n' "$artifact"
        ;;
    test) "${cap[@]}" cargo test -j "${CARGO_BUILD_JOBS:-4}" --release -p ffx-unity-core ;;
    clippy) "${cap[@]}" cargo clippy -j "${CARGO_BUILD_JOBS:-4}" -p ffx-unity-core --all-targets -- -D warnings ;;
    install-unity)
        dest="$repo/unity/FFXUnity/Assets/FFXU/Plugins/$unity_os/x86_64"
        install -Dm755 -- "$artifact" "$dest/$plugin"
        ;;
    *) printf 'Usage: tools/native.sh {build [linux|windows]|test|clippy|install-unity [linux|windows]}\n' >&2; exit 2 ;;
esac
