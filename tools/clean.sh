#!/usr/bin/env bash
# Safe clean-up of leftovers in the main tree: progress-build staging, old Unity logs and stale player
# copies. The lead runs it after each progress build and after closing lanes (docs/lanes/RULES.md,
# "Cleaning up"). Lanes clean their own worktree; finished worktrees go with tools/wt.sh rm.
#
#   tools/clean.sh         list what would be removed, with sizes; nothing is deleted
#   tools/clean.sh --yes   remove it
#
# Removed, when older than FFXU_CLEAN_AGE_MIN minutes (default 360):
#   - Unity logs and test results in .scratch/ (tools/unity.sh writes a new one per run);
#   - unity-head.* temporary projects (left behind when tools/unity.sh is killed);
#   - player copies (a folder holding FFXUnity.x86_64) under .scratch/ and .build/, except
#     .build/player and the progress-build staging.
# Removed once published (FFXU_PROGRESS_DIR/NNN-*/ exists), except the newest: progress-build staging,
#   .build/release-NNN and .scratch/release-NNN-* folders.
# Removed when no checkout builds from it: old patched ffx-rust copies in .build/ffx-rust-patched/.
# Never removed: anything a running process uses (its program or working folder), .scratch/refs, the
#   Unity mirror and lock, gd-ffx state, the sweep's data, the Cargo targets, anything outside the repo.
# Listed only: worktrees with no unlanded commits and nothing uncommitted. Remove each with
#   tools/wt.sh rm <lane> once its lane is finished (its agent closed, its evidence no longer needed).
set -euo pipefail
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
main=$(cd -- "$(git -C "$here" rev-parse --path-format=absolute --git-common-dir)/.." && pwd)
wt_root="$(dirname -- "$main")/$(basename -- "$main")-wt"
age=${FFXU_CLEAN_AGE_MIN:-360}
[[ $age =~ ^[0-9]+$ ]] || { printf 'FFXU_CLEAN_AGE_MIN must be a number of minutes.\n' >&2; exit 2; }
apply=0
case ${1:-} in
    --yes) apply=1 ;;
    "") ;;
    *) sed -n '2,/^set -/p' "$0" | sed '$d' | sed 's/^# \{0,1\}//' >&2; exit 2 ;;
esac
cd "$main"

# the programs and working folders of running processes: nothing in use is removed
in_use=$(for p in /proc/[0-9]*; do readlink "$p/exe" "$p/cwd" 2>/dev/null || true; done | sort -u)
used() { awk -v d="$1" 'index($0, d "/") == 1 || $0 == d { found = 1 } END { exit !found }' <<<"$in_use"; }
protected() {
    case $1 in
        .scratch/refs | .scratch/refs/* | .scratch/unity-mirror* | .scratch/unity.lock | .scratch/gd-ffx* \
            | .scratch/b5/sweep-data* | .build/cargo-target* | .build/gd-ffx-target* \
            | .build/ffx-rust-patched* | .build/player) return 0 ;;
    esac
    return 1
}

freed=0
drop() { # <path relative to the main tree> <reason>
    local path=$1 why=$2 kb
    [[ -e $path ]] || return 0
    case $path in .scratch/?* | .build/?*) ;; *) printf 'refusing %s: not under .scratch/ or .build/\n' "$path" >&2; return 0 ;; esac
    [[ $path == *..* ]] && { printf 'refusing %s\n' "$path" >&2; return 0; }
    protected "$path" && return 0
    if used "$main/$path"; then printf '  in use, kept: %s\n' "$path"; return 0; fi
    kb=$(du -sk -- "$path" | cut -f1)
    freed=$((freed + kb))
    printf '%8s  %s  (%s)\n' "$(numfmt --to=iec $((kb * 1024)))" "$path" "$why"
    if (( apply )); then rm -rf -- "$path"; fi
    return 0
}

# Unity logs and test results: one summary line, not one per file
mapfile -d '' logs < <(find .scratch -maxdepth 1 -type f \( -name 'unity-*.log.*' -o -name 'unity-*.xml' \) \
    -mmin "+$age" -print0)
if (( ${#logs[@]} )); then
    kb=$(du -ck -- "${logs[@]}" | tail -1 | cut -f1)
    freed=$((freed + kb))
    printf '%8s  .scratch/unity-*.log.* and unity-*.xml  (%d Unity logs, over %d minutes old)\n' \
        "$(numfmt --to=iec $((kb * 1024)))" "${#logs[@]}" "$age"
    if (( apply )); then rm -f -- "${logs[@]}"; fi
fi

while IFS= read -r -d '' dir; do
    drop "${dir#./}" "temporary Unity project"
done < <(find .scratch -maxdepth 1 -type d -name 'unity-head.*' -mmin "+$age" -print0)

# patched ffx-rust copies (tools/ffx-rust-source.sh) that no checkout builds from: each patch change
# makes a new one (about 95 MB). Kept: the one the current patch list makes, any a checkout's
# native/.cargo/config.toml names, and any in use.
if [[ -d .build/ffx-rust-patched ]]; then
    wanted=$(
        { [[ -x tools/ffx-rust-source.sh ]] && FFX_RUST_DIR='' tools/ffx-rust-source.sh 2>/dev/null || true
          for cfg in native/.cargo/config.toml "$wt_root"/*/native/.cargo/config.toml; do
              [[ -f $cfg ]] && sed -n 's|.*path = "\([^"]*\)/crates/ffx-host".*|\1|p' "$cfg"
          done
        } | sed -n 's|.*/\.build/ffx-rust-patched/\([^/]*\)$|\1|p' | sort -u)
    while IFS= read -r -d '' dir; do
        name=${dir##*/}
        [[ $name == .tmp-* ]] && continue   # a copy being made right now (ffx-rust-source.sh's lock)
        grep -qxF -- "$name" <<<"$wanted" && continue
        used "$main/.build/ffx-rust-patched/$name" && continue
        path=".build/ffx-rust-patched/$name"
        kb=$(du -sk -- "$path" | cut -f1)
        freed=$((freed + kb))
        printf '%8s  %s  (patched ffx-rust copy no checkout builds from)\n' "$(numfmt --to=iec $((kb * 1024)))" "$path"
        if (( apply )); then rm -rf -- "$path"; fi
    done < <(find .build/ffx-rust-patched -mindepth 1 -maxdepth 1 -type d -print0)
fi

# player copies; the copy's change time (ctime), as rsync -a keeps the build's own mtime
while IFS= read -r -d '' exe; do
    dir=$(dirname -- "${exe#./}")
    case ${dir##*/} in linux64 | win64) dir=$(dirname -- "$dir") ;; esac
    case $dir in .scratch | .build | .build/player | .build/release-[0-9][0-9][0-9] | .scratch/release-*) continue ;; esac
    drop "$dir" "player copy, over $age minutes old"
done < <(find .scratch .build \( -path .build/cargo-target -o -path .build/gd-ffx-target -o -path .build/ffx-rust-patched \
    -o -path .scratch/unity-mirror -o -path .scratch/refs -o -path .scratch/b5/sweep-data \) -prune -o -name FFXUnity.x86_64 -cmin "+$age" -print0 2>/dev/null)

# progress-build staging, once published
if [[ -n ${FFXU_PROGRESS_DIR:-} && -d $FFXU_PROGRESS_DIR ]]; then
    newest=$(find .build -maxdepth 1 -type d -name 'release-[0-9][0-9][0-9]' -printf '%f\n' | sort | tail -1)
    newest=${newest#release-}
    while IFS= read -r -d '' dir; do
        dir=${dir#./}
        name=${dir##*/}
        n=${name#release-}
        n=${n:0:3}
        [[ $n =~ ^[0-9]{3}$ && $n != "$newest" ]] || continue
        compgen -G "$FFXU_PROGRESS_DIR/$n-*/" >/dev/null || continue
        drop "$dir" "progress build $n staging, published"
    done < <(find .build .scratch -maxdepth 1 -type d -name 'release-[0-9][0-9][0-9]*' -print0)
else
    printf '  progress-build staging skipped: set FFXU_PROGRESS_DIR to the published builds folder\n'
fi

printf '%8s  in total%s\n' "$(numfmt --to=iec $((freed * 1024)))" "$( (( apply )) && echo ' removed' || echo ' to remove (dry run; --yes removes it)')"

# worktrees: listed, never removed here
if [[ -d $wt_root ]]; then
    for dir in "$wt_root"/*/; do
        [[ -d $dir ]] || continue
        lane=$(basename -- "$dir")
        git -C "$main" rev-parse --verify --quiet "lane/$lane" >/dev/null || continue
        git -C "$main" merge-base --is-ancestor "lane/$lane" ffxu-dev || continue
        [[ -z $(git -C "$dir" status --porcelain --ignore-submodules=all) ]] || continue
        printf '%8s  worktree %s: nothing unlanded or uncommitted; tools/wt.sh rm %s once the lane is finished\n' \
            "$(du -sh -- "$dir" 2>/dev/null | cut -f1)" "$lane" "$lane"
    done
fi
