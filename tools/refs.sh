#!/usr/bin/env bash
# Regenerate local-only gd-ffx reference captures, checks and measurements.
set -euo pipefail
usage() { printf 'Usage: %s [SAVE [classic|remastered]]\n' "${0##*/}"; }
if [[ $# == 1 && $1 == --help ]]; then usage; exit 0; fi
if [[ $# -gt 2 || ( $# -gt 0 && ! $1 =~ ^([1-9]|[1-9][0-9]|10[0-9]|110)$ ) ||
      ( $# == 2 && $2 != classic && $2 != remastered ) ]]; then
    usage >&2; exit 2
fi
save=${1:-all}
paths=(classic remastered)
[[ "$save" == all ]] || paths=("${2:-classic}")
root=$(cd "$(dirname "$0")/.." && pwd)
# shellcheck source=tools/shared.sh
. "$root/tools/shared.sh"
scratch="$shared/.scratch"   # the oracle's pictures and its gd-ffx copy are the main tree's, for every worktree
ref="$scratch/refs/gd-ffx"
copy="$scratch/gd-ffx"
state="$scratch/gd-ffx-state"
if [[ -z "${FFX_GAME_DIR:-}" ]]; then
    FFX_GAME_DIR=$("$root/tools/find-game.sh") || {
        printf 'refs: set FFX_GAME_DIR to your Steam game folder\n' >&2; exit 2;
    }
fi
FFX_GAME_DIR=$(realpath -e -- "$FFX_GAME_DIR")
export FFX_GAME_DIR
[[ -f "$FFX_GAME_DIR/FFX.exe" && -f "$FFX_GAME_DIR/data/FFX_Data.vbf" ]] || {
    printf 'refs: FFX_GAME_DIR must contain FFX.exe and data/FFX_Data.vbf\n' >&2; exit 2;
}
# The game sandbox only makes these three trees writable. Reject overlap.
for dir in "$copy" "$state" "$ref"; do
    dir=$(realpath -m -- "$dir")
    if [[ "$FFX_GAME_DIR/" == "$dir/"* || "$dir/" == "$FFX_GAME_DIR/"* ]]; then
        printf 'refs: the game folder overlaps a writable scratch tree\n' >&2; exit 2
    fi
done
for cmd in bwrap xvfb-run python3 flock /usr/bin/time; do command -v "$cmd" >/dev/null; done
mkdir -p "$ref" "$state" "$copy"
exec 9>"$scratch/gd-ffx.lock"
flock 9
cap=("$root/tools/capped.sh" nice -n 10)
version=4.7.2-stable
package="Godot_v${version}_mono_linux_x86_64"
binary="Godot_v${version}_mono_linux.x86_64"
export GODOT="$HOME/tools/$package/godot"
if [[ ! -x "$GODOT" ]]; then
    mkdir -p "$HOME/tools"
    install_tmp=$(mktemp -d "$HOME/tools/.godot-install.XXXXXXXX")
    trap 'rm -rf -- "$install_tmp"' EXIT
    mkdir "$install_tmp/download" "$install_tmp/extract"
    base="https://github.com/godotengine/godot/releases/download/$version"
    for file in SHA512-SUMS.txt "$package.zip"; do
        curl -fsSL --retry 2 "$base/$file" -o "$install_tmp/download/$file"
    done
    (cd "$install_tmp/download" && grep -F "  $package.zip" SHA512-SUMS.txt | sha512sum --check)
    unzip -q "$install_tmp/download/$package.zip" -d "$install_tmp/extract"
    ln -s "$binary" "$install_tmp/extract/$package/godot"
    mv -T "$install_tmp/extract/$package" "$HOME/tools/$package"
    rm -rf -- "$install_tmp"
    trap - EXIT
fi
godot_version=$("$GODOT" --version)
[[ "$godot_version" == 4.7.2.stable.mono.* ]] || { printf 'refs: unexpected Godot version: %s\n' "$godot_version" >&2; exit 2; }
for sdk in 10 9 11; do
    DOTNET_ROOT="$HOME/tools/dotnet-sdk-$sdk"
    [[ ! -x "$DOTNET_ROOT/dotnet" ]] || break
done
[[ -x "$DOTNET_ROOT/dotnet" ]] || { printf 'refs: install a .NET SDK (9, 10 or 11) under $HOME/tools\n' >&2; exit 2; }
export DOTNET_ROOT PATH="$DOTNET_ROOT:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1
export CARGO_BUILD_JOBS=6 CARGO_TARGET_DIR="$root/.build/gd-ffx-target" FFX_GD_FEATURES=none
frontend="$root/upstream/gd-ffx"
core="$root/upstream/ffx-rust"
gd_rev=$(git -C "$frontend" rev-parse HEAD)
rust_rev=$(git -C "$core" rev-parse HEAD)
core_status=$(git -C "$core" status --porcelain --untracked-files=all)
if [[ -n "$core_status" ]]; then
    printf 'refs: pinned ffx-rust checkout is dirty; cannot record reliable provenance\n' >&2
    exit 2
fi
# Use only the tracked frontend source. Cache builds in external target directories.
if [[ $(<"$copy/.refs-revision") != "$gd_rev" ]] 2>/dev/null; then
    if [[ -f "$copy/.refs-revision" ]]; then rm -rf -- "$copy/godot" "$copy/rust" "$copy/tools"; fi
    git -C "$frontend" archive "$gd_rev" | tar -x -C "$copy"
    printf '%s\n' "$gd_rev" >"$copy/.refs-revision"
fi
cd "$copy"
if FFX_RUST_DIR="$core" "${cap[@]}" tools/build-extension.sh >"$ref/build-pinned.log" 2>&1; then
    core_source=pinned_with_locked_dependencies
else
    printf 'refs: pinned build failed; see build-pinned.log; trying the locked Git dependency\n' >&2
    git -C "$frontend" show "$gd_rev:rust/Cargo.lock" >rust/Cargo.lock
    env -u FFX_RUST_DIR "${cap[@]}" tools/build-extension.sh linux build --locked >"$ref/build-locked.log" 2>&1
    core_source=locked_git
fi
locked_rust_rev=$( (grep -oE 'git\+https://github.com/yutamago/ffx-rust\?branch=main#[0-9a-f]{40}' rust/Cargo.lock || [[ $? == 1 ]]) | sort -u | cut -d'#' -f2)
if [[ "$core_source" == locked_git ]]; then
    [[ "$locked_rust_rev" =~ ^[0-9a-f]{40}$ ]] || {
        printf 'refs: expected one ffx-rust Git revision in the fallback lockfile\n' >&2; exit 2;
    }
    rust_rev=$locked_rust_rev
fi
ln -sfn "$CARGO_TARGET_DIR/release" rust/target/release
# The entire driver runs inside the project's cap. In the copy only, replace
# gd-ffx's nested systemd cap with per-child peak RSS recording.
printf '#!/usr/bin/env bash\nexec /usr/bin/time -f "refs: peak RSS %%M KiB" "$@"\n' >tools/capped.sh
chmod +x tools/capped.sh
mkdir -p "$state"/{data,cache,config,runtime,tmp,baseline,documents}
chmod 700 "$state/runtime"
# Clear the caller's game/desktop overrides. The game and Steam prefixes are
# mounted read-only; the private temporary filesystem also hides host X sockets.
unset FFX_CLASSIC FFX_SWEEP_ARGS FFX_SWEEP_PICTURES BENCH_PROGRAM BENCH_RENDER BENCH_DOTNET_ARGS
sandbox=("${cap[@]}" env -u DISPLAY -u WAYLAND_DISPLAY -u DBUS_SESSION_BUS_ADDRESS
    -u PULSE_SERVER -u PIPEWIRE_REMOTE -u XAUTHORITY FFX_NO_STEAM=1
    XDG_DATA_HOME="$state/data" XDG_CACHE_HOME="$state/cache" XDG_CONFIG_HOME="$state/config"
    XDG_RUNTIME_DIR="$state/runtime" TMPDIR="$state/tmp" DOTNET_CLI_HOME="$state"
    FFX_SWEEP_BASELINE="$state/baseline" LC_ALL=C.UTF-8 LIBGL_ALWAYS_SOFTWARE=1
    bwrap --unshare-net --ro-bind / / --proc /proc --dev /dev --tmpfs /tmp
    --bind "$copy" "$copy" --bind "$state" "$state" --bind "$ref" "$ref" --)
(cd godot && "${cap[@]}" dotnet build) >"$ref/dotnet.log" 2>&1
"${sandbox[@]}" "$GODOT" --headless --editor --quit --path godot >"$ref/import.log" 2>&1

status=0
checks() {
    local stage name status=0
    mkdir -p "$ref"/{checks,bench}
    check() {
        local name=$1 docs result=0
        shift
        docs=$(mktemp -d "$state/documents/${name:-startup}.XXXXXXXX")
        "${sandbox[@]}" /usr/bin/time -f 'refs: peak RSS %M KiB' timeout 240 \
            "$GODOT" --headless --audio-driver Dummy --path godot -- "--selftest${name:+-$name}" \
            --documents="$docs" "$@" >"$ref/checks/${name:-startup}.log" 2>&1 || result=$?
        rm -rf -- "$docs"
        printf 'refs: exit %d\n' "$result" >>"$ref/checks/${name:-startup}.log"
        [[ $result == 0 ]] && grep -q '^ffx selftest: PASS' "$ref/checks/${name:-startup}.log" || status=1
    }
    check ''
    check besaid --devsave=7
    check battle --devsave=7 --battle=3,0,0
    check menu --devsave=7
    check ux --devsave=7
    for name in saves mods launcher materialize; do check "$name" --no-game; done
    check audio --devsave=7
    stage=$(mktemp -d "$ref/.ux.XXXXXXXX")
    "${sandbox[@]}" tools/ux-shots.sh "$stage" >"$stage/screens.log" 2>&1 || status=1
    for name in ux battle besaid save load; do
        grep -q '^ffx selftest: PASS' "$stage/$name.log" || status=1
    done
    rm -rf -- "$ref/ux"
    mv -- "$stage" "$ref/ux"
    python3 -I "$root/tools/refs-manifest.py" "$ref" ux "$gd_rev" "$rust_rev" "$locked_rust_rev" "$core_source" "$godot_version"
    "${sandbox[@]}" env BENCH_KEEP=1 BENCH_DOTNET_ARGS=--no-restore BENCH_OUT="$ref/bench" tools/bench.sh \
        besaid besaid-walk lchb battle battle-cloth -- --render-path=classic >"$ref/bench/summary.log" 2>&1 || status=1
    return "$status"
}
sweep() {
    local path=$1 dest stage n f log suffix sweep_status=0
    local -a numbers
    dest="$ref/$path"
    mkdir -p "$dest" || return
    stage=$(mktemp -d "$ref/.sweep.XXXXXXXX") || return
    if ! "${sandbox[@]}" env FFX_SWEEP_ARGS="--render-path=$path" \
        tools/sweep-devsaves.sh --pictures "$save" "$stage" >"$stage/sweep.log" 2>&1; then
        sweep_status=1
    fi
    # Only update the requested save(s); the upstream driver empties its output directory.
    if [[ "$save" == all ]]; then mapfile -t numbers < <(seq 1 110); else numbers=("$save"); fi
    for n in "${numbers[@]}"; do
        for suffix in .png -map.png .log; do
            f="devsave-$n$suffix"
            if [[ -f "$stage/$f" ]]; then
                mv -f -- "$stage/$f" "$dest/$f" || return
            else
                rm -f -- "$dest/$f" || return
            fi
        done
        if [[ ! -f "$dest/devsave-$n.png" || ! -f "$dest/devsave-$n-map.png" ]] ||
            ! grep -q '^ffx selftest: PASS' "$dest/devsave-$n.log"; then sweep_status=1; fi
    done
    log=sweep.log
    [[ "$save" == all ]] || log="sweep-devsave-$save.log"
    mv -f -- "$stage/sweep.log" "$dest/$log" || return
    rm -rf -- "$stage" || return
    python3 -I "$root/tools/refs-manifest.py" "$ref" "$path" "$gd_rev" "$rust_rev" "$locked_rust_rev" "$core_source" "$godot_version" "${numbers[@]}" || sweep_status=1
    return "$sweep_status"
}
# Keep the captures sequential: gd-ffx shares the classic importer cache.
# Start the checks and measurements in parallel; they have a separate cache.
if [[ "$save" == all ]]; then
    (sandbox=("${sandbox[@]:0:${#sandbox[@]}-1}" --setenv XDG_DATA_HOME "$state/check-data" --)
     checks) &
    checks_pid=$!
fi
for path in "${paths[@]}"; do sweep "$path" || status=1; done
if [[ "$save" == all ]]; then wait "$checks_pid" || status=1; fi
printf 'refs: output in %s\n' "$ref"
exit "$status"
