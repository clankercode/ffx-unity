#!/usr/bin/env bash
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
project="$root/unity/FFXUnity"
scratch="$root/.scratch"
usage() {
    printf 'Usage: %s check|build win64|build linux64|test|test PlayMode|csproj|quickbuild|settings|configure-splash|open\n' "$0" >&2
    exit 2
}
editor() {
    flock --exclusive --no-fork "$scratch/unity.lock" "$root/tools/capped.sh" nice -n 10 unity "$@"
}
run_method() {
    local log="$scratch/unity-$1.log" status=0
    # A unique log avoids stale compiler diagnostics and keeps concurrent callers
    # from deleting the previous invocation's log while waiting for the lock.
    log=$(mktemp "$log.XXXXXXXX")
    printf 'Unity Editor log: %s\n' "$log"
    editor run "$project" --log-file "$log" --no-tail -- -nographics \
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
mkdir -p "$scratch"
case ${1:-} in
    check) [[ $# == 1 ]] || usage; run_method CompileAll 'compile ok' ;;
    build)
        [[ $# == 2 ]] || usage
        case $2 in
            win64) run_method BuildWindows64 'build win64: Succeeded' ;;
            linux64) run_method BuildLinux64 'build linux64: Succeeded' ;;
            *) usage ;;
        esac ;;
    test)
        mode=${2:-EditMode}
        [[ $# -le 2 && ( $mode == EditMode || $mode == PlayMode ) ]] || usage
        results=$(mktemp --suffix=.xml "$scratch/unity-$mode.XXXXXXXX")
        printf '%s results: %s\n' "$mode" "$results"
        editor test "$project" --mode "$mode" --output "$results" -- -nographics ;;
    csproj) [[ $# == 1 ]] || usage; run_method GenerateProjectFiles 'generated project files' ;;
    quickbuild)
        [[ $# == 1 ]] || usage
        command -v dotnet >/dev/null || { printf '.NET SDK is required on PATH.\n' >&2; exit 1; }
        for assembly in Api Gd Interop Runtime Editor Tests.EditMode Tests.PlayMode; do
            file="$project/FFXU.$assembly.csproj"
            [[ -f $file ]] || { printf 'Missing %s; run tools/unity.sh csproj.\n' "$file" >&2; exit 1; }
            "$root/tools/capped.sh" nice -n 10 dotnet build "$file" --nologo --verbosity quiet \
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
