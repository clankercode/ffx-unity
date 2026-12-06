#!/usr/bin/env bash
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
project="$root/unity/FFXUnity"
scratch="$root/.scratch"
# shellcheck source=tools/shared.sh
. "$root/tools/shared.sh"   # $shared: the main tree (the machine-wide Unity lock lives there)
usage() {
    printf 'Usage: %s check|build win64|build linux64|test [EditMode|PlayMode [filter]]|csproj|quickbuild|settings|' "$0" >&2
    printf 'configure-splash|open\n' >&2
    printf '       FFXU_BACKEND=il2cpp %s build linux64   (an IL2CPP player; the project stays Mono)\n' "$0" >&2
    exit 2
}
editor() {
    # the script holds .scratch/unity.lock (fd 9) from before the mirror sync to the end
    "$root/tools/capped.sh" nice -n 15 unity "$@"
}
# With the Linux IL2CPP module installed (lane B78), the editor adds com.unity.toolchain.linux-x86_64-linux and
# com.unity.sdk.linux-x86_64 to Packages/manifest.json whenever it opens on the Linux target (its "automatic toolchain
# installation"), which rewrote every lane's manifest once the Hub was signed in. The project doesn't use them
# (FFXU_BACKEND=il2cpp builds without them): this environment variable is Unity's own switch for it.
export UNITY_DISABLE_LINUX_AUTO_TOOLCHAIN_INSTALLATION=1
# A batch editor starts a job worker per core whatever its CPU quota: about 30 runnable threads on this machine, which
# other projects' load gates count (2026-12-04, load 56). Batch runs need few: two by default.
jobs_args=(-job-worker-count "${FFXU_UNITY_JOB_WORKERS:-2}")
# The project folder may be open in someone's interactive editor (Unity refuses a
# second editor on one project). Then, or with FFXU_UNITY_MIRROR=1, editor runs use a
# mirror under .scratch/: the sources are copied in before each run (Library/ and the
# other caches stay with the mirror, so later runs are quick). Players and logs still
# land under .build/ and .scratch/. FFXU_UNITY_MIRROR=0 forces the live folder;
# FFXU_UNITY_SOURCE=head checks the committed HEAD instead of the working tree.
live_project_open() {
    local pid
    for pid in $(pgrep -f -- "-projectpath $project( |\$)" 2>/dev/null || true); do
        [[ -r /proc/$pid/cmdline ]] && return 0
    done
    return 1
}
use_mirror() {
    [[ ${FFXU_UNITY_SOURCE:-tree} == head ]] && return 0
    case ${FFXU_UNITY_MIRROR:-auto} in
        1) return 0 ;;
        0) return 1 ;;
        *) live_project_open ;;
    esac
}
sync_mirror() {
    local mirror="$scratch/unity-mirror/FFXUnity" source="$project" head=""
    mkdir -p "$mirror"
    # FFXU_UNITY_SOURCE=head: the committed project at HEAD, without anyone's uncommitted
    # files (lanes share one tree; another lane's half-done file can break the compile).
    # The native plug-ins are not in git: they come from the working tree either way.
    if [[ ${FFXU_UNITY_SOURCE:-tree} == head ]]; then
        head=$(mktemp -d "$scratch/unity-head.XXXXXXXX")
        git -C "$root" archive HEAD unity/FFXUnity | tar -x -C "$head"
        rsync -a --ignore-existing "$project/Assets/FFXU/Plugins/" "$head/unity/FFXUnity/Assets/FFXU/Plugins/"
        source="$head/unity/FFXUnity"
    fi
    rsync -a --delete \
        --exclude '/Library/' --exclude '/Temp/' --exclude '/Logs/' --exclude '/UserSettings/' \
        --exclude '/obj/' --exclude '*.csproj' --exclude '*.sln' --exclude '*.slnx' \
        "$source/" "$mirror/"
    [[ -n $head ]] && rm -rf "$head"
    printf 'Unity project is open elsewhere or a mirror was asked for: using %s\n' "$mirror" >&2
    project="$mirror"
}
# FFXU_BACKEND=il2cpp (lane B78). IL2CPP's Linux build compiles with Unity's pinned LLVM 15 and a glibc 2.35 sysroot,
# which Unity's packages com.unity.toolchain.linux-x86_64-linux and com.unity.sdk.linux-x86_64 unpack into its
# sysroot cache (~/.local/share/unity3d/cache/sysroots, or UNITY_SYSROOT_CACHE). The packages need a Hub sign-in and
# rewrite the manifest, so the project doesn't list them: Assets/FFXU/Editor/Il2CppHostToolchain.cs points the build
# at the payloads already in the cache (Unity's public Sysroot API; FFXU_IL2CPP_TOOLCHAIN, _LLVM, _SDK). They are
# there once a project on this machine has had the packages (a signed-in editor adds them); without them, stop here.
# This folder holds what that LLVM's ld.lld can't find on a newer distribution: libxml2.so.2 (Ubuntu 26.04 has
# libxml2.so.16; lld only links against it, it reads no XML when linking a player).
il2cpp_llvm=15.0.6_99c1b61e5651af630294cdd18fbd4d55900aad70f94c602c76b35989f0b571cf-1   # the packages' payload ids
il2cpp_sdk=2.35-134_667fbfcff5dbe4cfa16c1c12d90c48cb2796fa258b226528939b1e36ed5aac21-1  # (version 1.1.1)
il2cpp_host_toolchain() {
    local dir="$scratch/il2cpp-toolchain" libs xml
    local cache=${UNITY_SYSROOT_CACHE:-${XDG_DATA_HOME:-$HOME/.local/share}/unity3d/cache/sysroots}
    local llvm="$cache/llvm-linux-x64/$il2cpp_llvm" sdk="$cache/linux-x86_64/$il2cpp_sdk"
    if [[ ! -x $llvm/bin/clang++ || ! -x $llvm/bin/ld.lld || ! -d $sdk/x86_64-unity-linux-gnu/sysroot ]]; then
        printf 'IL2CPP: Unity'"'"'s LLVM and Linux sysroot are not in %s.\n' "$cache" >&2
        printf '  The packages com.unity.toolchain.linux-x86_64-linux and com.unity.sdk.linux-x86_64 1.1.1 put\n' >&2
        printf '  them there (a signed-in editor); see docs/dev-tools.md, "An IL2CPP player".\n' >&2
        exit 1
    fi
    rm -rf "$dir"; mkdir -p "$dir/lib"
    libs=$(ldconfig -p)   # read whole: a pipe into grep -q/awk exit breaks under pipefail (SIGPIPE)
    if ! grep -q 'libxml2\.so\.2 ' <<<"$libs"; then
        xml=$(awk '/libxml2\.so\.[0-9]+ .*x86-64/ {print $NF; exit}' <<<"$libs")
        [[ -n $xml ]] || { printf 'IL2CPP: no libxml2 on this machine (Unity'"'"'s ld.lld needs one).\n' >&2; exit 1; }
        ln -s "$xml" "$dir/lib/libxml2.so.2"
    fi
    export FFXU_IL2CPP_TOOLCHAIN=$dir FFXU_IL2CPP_LLVM=$llvm FFXU_IL2CPP_SDK=$sdk
    export LD_LIBRARY_PATH="$dir/lib${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
    printf 'IL2CPP toolchain: Unity'"'"'s LLVM %s and sysroot %s (from %s); compatibility libraries in %s\n' \
        "${il2cpp_llvm%%_*}" "${il2cpp_sdk%%_*}" "$cache" "$dir/lib"
}
run_method() {
    local log="$scratch/unity-$1.log" status=0
    # A unique log avoids stale compiler diagnostics and keeps concurrent callers
    # from deleting the previous invocation's log while waiting for the lock.
    log=$(mktemp "$log.XXXXXXXX")
    printf 'Unity Editor log: %s\n' "$log"
    editor run "$project" --log-file "$log" --no-tail -- -nographics "${jobs_args[@]}" \
        -executeMethod "FFXU.Editor.BuildChecks.$1" || status=$?
    grep -E 'FFXU (compile|build|generated|settings|graphics)|error CS[0-9]+' "$log" || true
    if grep -qE 'error CS[0-9]+' "$log"; then
        return 1
    fi
    if (( status != 0 )); then
        return "$status"
    fi
    if ! grep -qE "^FFXU $2" "$log"; then
        printf 'Unity exited without reporting completion; see %s\n' "$log" >&2
        return 1
    fi
}
mkdir -p "$scratch" "$shared/.scratch"
# One lock for the whole command: the mirror sync, the editor run, the build of the
# generated projects and the log checks. Lanes in the main tree share its mirror; without
# this, another lane's sync could replace the sources between this sync and this editor's
# start. The lock is the main tree's from every worktree too: one heavy Unity job at a
# time on the machine (each worktree has its own mirror and Library).
# The machine-wide build slot first (FFXU_BUILD_SLOTS, tools/shared.sh), then a Unity slot.
# One editor per checkout as well: two jobs must not sync this checkout's mirror at once.
take_build_lock
take_unity_lock
export FFXU_PLAYER_DIR="${FFXU_PLAYER_DIR:-$root/.build/player}"
# the .NET SDK for quickbuild: PATH, else ~/tools/dotnet-sdk-*
if ! command -v dotnet >/dev/null; then
    for sdk in "$HOME"/tools/dotnet-sdk-1[0-9]; do
        [[ -x $sdk/dotnet ]] && { export PATH="$sdk:$PATH" DOTNET_ROOT="$sdk"; break; }
    done
fi
# A passing EditMode run at HEAD leaves a stamp that a progress build may reuse (tools/release.sh, tools/shared.sh's
# editmode_key). Its key is taken before the sources are copied, and only when they are HEAD's: the committed project
# (FFXU_UNITY_SOURCE=head) or a working tree without changes under unity/FFXUnity.
stamp_key=""
if [[ ${1:-} == test && ${2:-EditMode} == EditMode ]] \
    && { [[ ${FFXU_UNITY_SOURCE:-tree} == head ]] || [[ -z $(git -C "$root" status --porcelain -- unity/FFXUnity) ]]; }; then
    stamp_key=$(editmode_key)
fi
case ${1:-} in
    check|build|test|csproj|settings|configure-splash|open)
        if use_mirror; then
            [[ ${1:-} == configure-splash ]] && { printf 'configure-splash edits settings: close the open editor first.\n' >&2; exit 1; }
            sync_mirror
        fi ;;
    quickbuild)
        # The project files are generated into the folder the editor ran in. Bring the
        # mirror's sources to this caller's tree (or HEAD) first: another lane's sync since
        # this caller's `csproj` would otherwise be what gets compiled (a false pass).
        if use_mirror; then sync_mirror; fi ;;
esac
case ${1:-} in
    check) [[ $# == 1 ]] || usage; run_method CompileAll 'compile ok' ;;
    build)
        [[ $# == 2 ]] || usage
        export FFXU_RELEASE="${FFXU_RELEASE:-0}"
        # FFXU_BACKEND=il2cpp (lane B78): this build only uses IL2CPP (BuildChecks.BackendForThisBuild); the project,
        # every other build and tools/release.sh stay on Mono. Linux only: the Windows IL2CPP module isn't installed.
        backend=${FFXU_BACKEND:-mono}
        case $backend in
            mono) ;;
            il2cpp) [[ $2 == linux64 ]] || { printf 'FFXU_BACKEND=il2cpp: linux64 only.\n' >&2; exit 2; } ;;
            *) printf 'FFXU_BACKEND=%s: use mono or il2cpp.\n' "$backend" >&2; exit 2 ;;
        esac
        export FFXU_BACKEND=$backend
        if [[ $backend == il2cpp ]]; then
            il2cpp_host_toolchain
            # The editor saves ProjectSettings.asset with the IL2CPP backend while it builds, and BackendForThisBuild
            # saves it again (Mono, with explicit IL2CPP fields) after: put the file back as it was, also when the
            # editor dies mid-build, so a live tree or a mirror never stays on IL2CPP for the next (Mono) build.
            settings_asset="$project/ProjectSettings/ProjectSettings.asset"
            cp -p -- "$settings_asset" "$scratch/il2cpp-ProjectSettings.asset"
            trap 'cp -p -- "$scratch/il2cpp-ProjectSettings.asset" "$settings_asset"' EXIT
        fi
        case $2 in
            win64) run_method BuildWindows64 'build win64: Succeeded' ;;
            linux64)
                run_method BuildLinux64 'build linux64: Succeeded'
                # IL2CPP leaves its generated C++ and symbols beside the player (hundreds of MB, not for shipping):
                # move them out of the player folder, so `tools/test-box.sh (not published) sync` copies only the player.
                for kept in "$FFXU_PLAYER_DIR"/linux64/*_BackUpThisFolder_ButDontShipItWithYourGame; do
                    [[ -d $kept ]] || continue
                    rm -rf "$FFXU_PLAYER_DIR/linux64-il2cpp-symbols"
                    mv "$kept" "$FFXU_PLAYER_DIR/linux64-il2cpp-symbols"
                    printf 'IL2CPP symbols and generated C++: %s\n' "$FFXU_PLAYER_DIR/linux64-il2cpp-symbols"
                done ;;
            *) usage ;;
        esac ;;
    test)
        mode=${2:-EditMode}
        # An optional third argument runs only the tests whose names match it (the CLI's --filter, e.g. a class name
        # `BattleUiTests` or `BattleUiTests|LiveLookTests`): what a small lane runs. A filtered run is never stamped.
        filter=${3:-}
        [[ $# -le 3 && ( $mode == EditMode || $mode == PlayMode ) ]] || usage
        filter_args=()
        if [[ -n $filter ]]; then filter_args=(--filter "$filter"); stamp_key=""; fi
        results=$(mktemp --suffix=.xml "$scratch/unity-$mode.XXXXXXXX")
        printf '%s results: %s\n' "$mode" "$results"
        # Unity sometimes writes its results and then hangs in shutdown, holding the machine-wide
        # lock (2026-12-04: nine minutes, every lane queued behind it). Once the results file
        # stops growing, give the editor FFXU_UNITY_EXIT_GRACE seconds (default 120) to exit,
        # then end it. Only the editor whose command line names this run's results file.
        (
            grace=${FFXU_UNITY_EXIT_GRACE:-120} size=-1 still=0
            ours() {  # the Unity editor processes whose command line names this run's results file
                local pid
                for pid in $(pgrep -x Unity || true); do
                    tr '\0' '\n' < "/proc/$pid/cmdline" 2>/dev/null | grep -qxF -- "$results" && printf '%s ' "$pid"
                done
            }
            while sleep 10; do
                pids=$(ours)
                now=$(stat -c %s -- "$results" 2>/dev/null || echo 0)
                if [[ $now -gt 0 && $now == "$size" ]]; then still=$((still + 10)); else still=0; fi
                size=$now
                if [[ $now -eq 0 ]] || ! grep -q '</test-run>' -- "$results" 2>/dev/null; then
                    [[ -z $pids && $now -gt 0 ]] && break
                    continue
                fi
                [[ -z $pids ]] && break
                if [[ $still -ge $grace ]]; then
                    printf 'tools/unity.sh: the editor wrote %s but has not exited after %ss; ending it (PID %s)\n' \
                        "$results" "$grace" "$pids" >&2
                    kill $pids 2>/dev/null || true; sleep 10
                    pids=$(ours)
                    [[ -n $pids ]] && kill -9 $pids 2>/dev/null || true
                    break
                fi
            done
        ) &
        watchdog=$!
        status=0
        editor test "$project" --mode "$mode" "${filter_args[@]}" --output "$results" -- -nographics "${jobs_args[@]}" \
            || status=$?
        kill "$watchdog" 2>/dev/null || true
        wait "$watchdog" 2>/dev/null || true
        # A finished run whose editor had to be ended still has its results: judge by the file.
        if [[ $status -ne 0 ]] && grep -q '</test-run>' -- "$results" 2>/dev/null; then
            failed=$(grep -o '<test-run [^>]*' -- "$results" | grep -o 'failed="[0-9]*"' | grep -o '[0-9]*' || echo 1)
            [[ ${failed:-1} == 0 ]] && status=0
        fi
        if [[ $status == 0 && -n $stamp_key ]] && grep -q '</test-run>' -- "$results" 2>/dev/null; then
            counts=$(grep -o '<test-run [^>]*' -- "$results" | grep -oE '(total|passed|failed|skipped)="[0-9]+"' | tr '\n' ' ')
            # the same inputs after the run as before it: HEAD didn't move (a landing), the plug-in wasn't replaced and,
            # for a working-tree run, nothing under unity/FFXUnity changed meanwhile
            if [[ $counts == *'failed="0"'* && $counts != *'total="0"'* && $(editmode_key) == "$stamp_key" ]] \
                && { [[ ${FFXU_UNITY_SOURCE:-tree} == head ]] || [[ -z $(git -C "$root" status --porcelain -- unity/FFXUnity) ]]; }; then
                mkdir -p "$proven"
                printf '%s %s %s\n' "$(git -C "$root" rev-parse --short HEAD)" "$results" "$counts" > "$proven/editmode-$stamp_key"
                printf 'EditMode passed at HEAD: stamp %s\n' "$proven/editmode-$stamp_key"
            fi
        fi
        exit "$status" ;;
    csproj) [[ $# == 1 ]] || usage; run_method GenerateProjectFiles 'generated project files' ;;
    quickbuild)
        [[ $# == 1 ]] || usage
        command -v dotnet >/dev/null || { printf '.NET SDK is required on PATH.\n' >&2; exit 1; }
        # (the lock taken at the top covers the loop: an editor run in the same folder
        # rewrites the project files and clears Temp/obj)
        for assembly in Api Gd Interop Runtime Editor Tests.EditMode Tests.PlayMode; do
            file="$project/FFXU.$assembly.csproj"
            [[ -f $file ]] || { printf 'Missing %s; run tools/unity.sh csproj.\n' "$file" >&2; exit 1; }
            "$root/tools/capped.sh" nice -n 15 dotnet build "$file" --nologo --verbosity quiet \
                --disable-build-servers -maxcpucount:1 -p:LangVersion=9.0
        done ;;
    settings) [[ $# == 1 ]] || usage; run_method PrintSettings 'settings:' ;;
    configure-splash) [[ $# == 1 ]] || usage; run_method ConfigureSplash 'settings:' ;;
    open)
        [[ $# == 1 ]] || usage
        # --wait keeps the lock until the Editor process actually exits.
        editor open "$project" --batchmode --wait --args=-nographics ;;
    *) usage ;;
esac
