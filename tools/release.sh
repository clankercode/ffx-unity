#!/usr/bin/env bash
# A progress build (Linux), replacing the per-build copies of .scratch/release-NNN.sh and publish-NNN.sh.
#
#   tools/release.sh [--dry-run] NNN SLUG            build and check this checkout's HEAD
#   tools/release.sh --publish [--dry-run] NNN SLUG  copy the checked build to the progress folder
#
# The build: native (Linux build, install, clippy, tests), the EditMode tests and the Linux player from HEAD
# (FFXU_UNITY_SOURCE=head), then the smoke checks on the test boxes through tools/xleft.sh. Each step is logged in
# .scratch/release-NNN.log ("== HH:MM:SS step"), and a table of step times ends it. The player is built into
# .build/release-NNN/linux64; the commit goes to .scratch/release-NNN-commit, and a passing build leaves
# .scratch/release-NNN.ok, which --publish requires. Each smoke check's output and player log are kept in
# .scratch/release-NNN/.
#
# --publish writes PROGRESS/NNN-SLUG/ (PROGRESS: FFXU_PROGRESS_ROOT, default /data/progress/ffxu):
#   README.md   .scratch/release-NNN-README.md (the lead's text) with COMMIT, CHECKED_BLOCK (from
#               .scratch/release-NNN-checked.md) and CHECKS_OPEN (the open items of docs/lanes/OWNER-CHECKS.md at
#               the build's commit) filled in
#   CHANGES.md  .scratch/progress-CHANGES.md, its first "commit `COMMIT`" filled in (in place too)
#   ffx.sh      the newest previous build's launcher in PROGRESS (or FFXU_RELEASE_FFX_SH)
#   linux64/    the player, without *_BurstDebugInformation_DoNotShip and .scratch
#
# Environment: FFXU_RELEASE_BOX_DIR is the run folder on the boxes (default /data/shared/ffxu-runs/release-NNN).
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
# shellcheck source=tools/shared.sh
. "$root/tools/shared.sh"
usage() { sed -n '2,22p' "$0" | sed 's/^# \{0,1\}//' >&2; exit 2; }

mode=build dry=0
args=()
while [[ $# -gt 0 ]]; do
    case $1 in
        --publish) mode=publish ;;
        --dry-run) dry=1 ;;
        -h|--help) usage ;;
        --*) printf 'Unknown option: %s\n' "$1" >&2; usage ;;
        *) args+=("$1") ;;
    esac
    shift
done
[[ ${#args[@]} == 2 ]] || usage
n=${args[0]} slug=${args[1]#"${args[0]}"-}
[[ $n =~ ^[0-9]{3}$ ]] || { printf 'NNN is three digits (got %s)\n' "$n" >&2; exit 2; }
[[ $slug =~ ^[a-z0-9][a-z0-9-]*$ ]] || { printf 'SLUG is lower-case words joined by - (got %s)\n' "$slug" >&2; exit 2; }

cd "$root"
scratch=$root/.scratch
log=$scratch/release-$n.log
keep=$scratch/release-$n                      # each smoke check's output and player log
player=$root/.build/release-$n
box=${FFXU_RELEASE_BOX_DIR:-/data/shared/ffxu-runs/release-$n}
progress=${FFXU_PROGRESS_ROOT:-/data/progress/ffxu}
dest=$progress/$n-$slug

# ---------------------------------------------------------------------------------------------------------- publish
if [[ $mode == publish ]]; then
    commit=$(cat "$scratch/release-$n-commit" 2>/dev/null || true)
    ok=$(cat "$scratch/release-$n.ok" 2>/dev/null || true)
    ffx_sh=${FFXU_RELEASE_FFX_SH:-}
    if [[ -z $ffx_sh ]]; then
        ffx_sh=$(find "$progress" -mindepth 2 -maxdepth 2 -name ffx.sh -not -path "$dest/*" 2>/dev/null | sort | tail -1)
    fi
    missing=()
    [[ -n $commit ]] || missing+=("$scratch/release-$n-commit (run the build first)")
    [[ -n $ok && $ok == "$commit" ]] || missing+=("$scratch/release-$n.ok for commit ${commit:-?} (the build didn't pass)")
    [[ -x $player/linux64/FFXUnity.x86_64 ]] || missing+=("$player/linux64/FFXUnity.x86_64")
    for f in "$scratch/release-$n-README.md" "$scratch/release-$n-checked.md" "$scratch/progress-CHANGES.md"; do
        [[ -f $f ]] || missing+=("$f")
    done
    [[ -n $ffx_sh && -f $ffx_sh ]] || missing+=("ffx.sh (no earlier build in $progress has one; set FFXU_RELEASE_FFX_SH)")
    [[ -e $dest ]] && missing+=("$dest must not exist yet")
    if [[ $dry == 1 ]]; then
        printf 'publish %s from commit %s\n  to      %s\n  player  %s/linux64 (no *DoNotShip, no .scratch)\n  ffx.sh  %s\n' \
            "$n-$slug" "${commit:-?}" "$dest" "$player" "${ffx_sh:-?}"
        for m in "${missing[@]}"; do printf '  missing: %s\n' "$m"; done
        exit 0
    fi
    if [[ ${#missing[@]} -gt 0 ]]; then
        for m in "${missing[@]}"; do printf 'publish: missing %s\n' "$m" >&2; done
        exit 1
    fi
    mkdir -p "$dest"
    rsync -a --exclude '*_BurstDebugInformation_DoNotShip' --exclude '.scratch' "$player/linux64/" "$dest/linux64/"
    cp -- "$ffx_sh" "$dest/ffx.sh"
    python3 -I - "$n" "$commit" "$dest" "$scratch" <<'PY'
import pathlib, re, subprocess, sys
n, commit, dest, scratch = sys.argv[1:5]
scratch = pathlib.Path(scratch)
checks = subprocess.run(['git', 'show', commit + ':docs/lanes/OWNER-CHECKS.md'], capture_output=True, text=True, check=True).stdout
open_checks = len(re.findall(r'^\d+\. \*\*', checks.split('## Done')[0], re.M))
checked = (scratch / f'release-{n}-checked.md').read_text().rstrip()
readme = (scratch / f'release-{n}-README.md').read_text()
readme = readme.replace('COMMIT', commit).replace('CHECKED_BLOCK', checked).replace('CHECKS_OPEN', str(open_checks))
for word in ('COMMIT', 'CHECKED_BLOCK', 'CHECKS_OPEN'):
    assert word not in readme, f'README still has {word}'
pathlib.Path(dest, 'README.md').write_text(readme)
changes_file = scratch / 'progress-CHANGES.md'
changes = changes_file.read_text().replace('commit `COMMIT`', f'commit `{commit}`', 1)
assert 'COMMIT' not in changes, 'CHANGES.md still has COMMIT'
changes_file.write_text(changes)
pathlib.Path(dest, 'CHANGES.md').write_text(changes)
print(f'README: {open_checks} owner checks open')
PY
    ls -la "$dest"; du -sh "$dest"
    if (cd "$dest" && find . \( -name '*DoNotShip*' -o -path '*/.scratch*' \) -print -quit) | grep -q .; then
        printf 'publish: %s has DoNotShip or .scratch files\n' "$dest" >&2; exit 1
    fi
    exit 0
fi

# ------------------------------------------------------------------------------------------------------------ build
commit=$(git rev-parse --short HEAD)
# the smoke checks: name, host, the player's arguments
checks=(
    "smoke|x-left|--selftest-devsave --devsave=7 --assume-focus"
    "cameras|x-left|--selftest-ops-cameras --devsave=7 --assume-focus"
    "walk|x-left|--selftest-resume-control --devsave=7 --assume-focus"
    "overdrive|x-left|--selftest-overdrive --battle=6,0,0 --devsave=7 --language=en --assume-focus"
)

if [[ $dry == 1 ]]; then
    printf 'release %s-%s from %s (HEAD %s)\n' "$n" "$slug" "$root" "$commit"
    printf '  native:   build linux, install, clippy, tests\n'
    printf '  EditMode: run\n'
    printf '  player:   %s/linux64 (FFXU_UNITY_SOURCE=head)\n' "$player"
    for c in "${checks[@]}"; do
        IFS='|' read -r name host pargs <<<"$c"
        printf '  check %-9s on %-6s: %s\n' "$name" "$host" "$pargs"
    done
    printf '  box folder: %s\n  log: %s\n' "$box" "$log"
    exit 0
fi

mkdir -p "$scratch" "$keep"
: > "$log"
rm -f -- "$scratch/release-$n.ok"
printf '%s\n' "$commit" > "$scratch/release-$n-commit"
step() { printf '== %s %s\n' "$(date +%H:%M:%S)" "$*" | tee -a "$log"; }
times=() t0=0 tname="" start=$(date +%s)
begin() { tname=$1 t0=$(date +%s); step "$@"; }
end() { local s=$(( $(date +%s) - t0 )); times+=("$(printf '%-22s %2d:%02d' "$tname" $((s / 60)) $((s % 60)))"); }
summary() {
    local s=$(( $(date +%s) - start ))
    times+=("$(printf '%-22s %2d:%02d' total $((s / 60)) $((s % 60)))")
    printf '== step times\n' | tee -a "$log"
    printf '   %s\n' "${times[@]}" | tee -a "$log"
}
fail() { step "FAIL $*"; summary; exit 1; }
# the machine is shared: start a heavy step only with 8 GB available
waitmem() { while [[ $(free -g | awk '/^Mem:/{print $7}') -lt 8 ]]; do sleep 30; done; }
export CARGO_BUILD_JOBS=4

begin native build; waitmem
tools/native.sh build linux >> "$log" 2>&1 || fail native build
tools/native.sh install-unity linux >> "$log" 2>&1 || fail native install; end
begin native clippy; waitmem
tools/native.sh clippy >> "$log" 2>&1 || fail native clippy; end
begin native test; waitmem
tools/native.sh test >> "$log" 2>&1 || fail native test; end

export FFXU_UNITY_SOURCE=head FFXU_PLAYER_DIR=$player
begin unity check; waitmem
tools/unity.sh check >> "$log" 2>&1 || fail unity check; end
begin unity EditMode; waitmem
tools/unity.sh test >> "$log" 2>&1 || fail unity EditMode; end
begin unity linux64; waitmem
if ! tools/unity.sh build linux64 >> "$log" 2>&1; then
    # Unity's build tool sometimes fails once (2026-12-04)
    step "unity linux64 failed once; retrying"; sleep 20
    tools/unity.sh build linux64 >> "$log" 2>&1 || fail unity linux64
fi; end

export FFXU_XLEFT_DIR=$box
begin sync
tools/xleft.sh sync "$player/linux64" >> "$log" 2>&1 || fail sync; end
# one check: its output and its player log in $keep, its result lines in the release log
run_check() {
    local name=$1 host=$2 pargs=$3 out rc=0 plog
    out=$keep/$name.out
    # shellcheck disable=SC2086 # the arguments are words
    tools/xleft.sh --host "$host" run --headless --fresh --timeout 300 -- $pargs > "$out" 2>&1 || rc=$?
    plog=$(sed -n 's/^Log: //p' "$out" | tail -1)
    if [[ -n $plog && -f $plog ]]; then mv -- "$plog" "$keep/$name.log"; plog=$keep/$name.log; fi
    {
        printf -- '-- %s on %s: exit %s (%s)\n' "$name" "$host" "$rc" "${plog:-no log}"
        grep -a -E '^ffx selftest(: | ops-cameras: FAIL)|GPU during|Waiting' "$plog" "$out" 2>/dev/null | cut -c1-400 | head -20
    } >> "$log"
    return "$rc"
}
failed=()
for c in "${checks[@]}"; do
    IFS='|' read -r name host pargs <<<"$c"
    begin "check $name"
    run_check "$name" "$host" "$pargs" || failed+=("$name")
    end
done
for c in "${checks[@]}"; do
    IFS='|' read -r name host _ <<<"$c"
    printf '   %-9s %s\n' "$name" "$(grep -a -m1 -h '^ffx selftest: ' "$keep/$name.log" 2>/dev/null | cut -c1-160 || echo 'no result line')" | tee -a "$log"
done
[[ ${#failed[@]} == 0 ]] || fail "checks: ${failed[*]} (logs in $keep)"
tools/xleft.sh clean --all >> "$log" 2>&1 || true
printf '%s\n' "$commit" > "$scratch/release-$n.ok"
step "PASS $n-$slug from $commit"
summary
