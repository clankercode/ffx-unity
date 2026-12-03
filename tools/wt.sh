#!/usr/bin/env bash
# Lane worktrees: each lane works in its own git worktree on branch lane/<name>, so lanes never
# share a working tree (no half-done files breaking another lane's compile, no two lanes in one
# file). Machine-wide resources stay shared through the main tree (tools/shared.sh): the Unity
# lock, the reference pictures, the Cargo target and the native plug-ins.
#
#   tools/wt.sh new <lane> [base]   create ../ffx-unity-wt/<lane> on lane/<lane> from base (ffxu-dev)
#   tools/wt.sh sync <lane>         merge ffxu-dev into the lane's branch (in its worktree)
#   tools/wt.sh land <lane>         merge lane/<lane> into ffxu-dev (from the main tree; the lead runs it)
#   tools/wt.sh rm <lane>           remove the worktree (the branch stays until it has landed)
#   tools/wt.sh list
set -euo pipefail
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
# the main tree: the parent of the common .git directory, from any worktree
main=$(cd -- "$(git -C "$here" rev-parse --path-format=absolute --git-common-dir)/.." && pwd)
wt_root="$(dirname -- "$main")/$(basename -- "$main")-wt"
integration=ffxu-dev
usage() { sed -n '2,12p' "$0" | sed 's/^# \{0,1\}//' >&2; exit 2; }
lane_ok() { [[ $1 =~ ^[a-z0-9][a-z0-9-]{0,40}$ ]] || { printf 'Lane names: lowercase, digits, dashes.\n' >&2; exit 2; }; }

case ${1:-} in
    new)
        [[ $# -ge 2 && $# -le 3 ]] || usage
        lane=$2; base=${3:-$integration}; lane_ok "$lane"
        dir="$wt_root/$lane"
        [[ -e $dir ]] && { printf '%s exists.\n' "$dir" >&2; exit 1; }
        mkdir -p "$wt_root"
        if git -C "$main" show-ref --verify --quiet "refs/heads/lane/$lane"; then
            git -C "$main" worktree add "$dir" "lane/$lane"
        else
            git -C "$main" worktree add -b "lane/$lane" "$dir" "$base"
        fi
        # upstream/ is read-only for lanes: link the main tree's pinned checkouts (1.2 GB not copied)
        for sub in upstream/ffx-rust upstream/gd-ffx; do
            rmdir "$dir/$sub" 2>/dev/null || true
            [[ -e $dir/$sub ]] || ln -s "$main/$sub" "$dir/$sub"
        done
        # the native plug-ins are build outputs, not in git: copy the main tree's current ones
        rsync -a "$main/unity/FFXUnity/Assets/FFXU/Plugins/" "$dir/unity/FFXUnity/Assets/FFXU/Plugins/"
        printf 'Worktree: %s (branch lane/%s from %s)\n' "$dir" "$lane" "$base"
        ;;
    sync)
        [[ $# == 2 ]] || usage
        lane=$2; lane_ok "$lane"
        git -C "$wt_root/$lane" merge --no-edit "$integration"
        ;;
    land)
        [[ $# == 2 ]] || usage
        lane=$2; lane_ok "$lane"
        [[ $(git -C "$main" branch --show-current) == "$integration" ]] \
            || { printf 'The main tree must be on %s.\n' "$integration" >&2; exit 1; }
        if [[ -e $wt_root/$lane ]] && [[ -n $(git -C "$wt_root/$lane" status --porcelain --untracked-files=no) ]]; then
            printf 'lane/%s has uncommitted changes in its worktree; commit first.\n' "$lane" >&2; exit 1
        fi
        # merging touches only the files the lane changed; others' uncommitted files elsewhere stay
        git -C "$main" merge --no-edit --no-ff -m "land lane/$lane" "lane/$lane"
        ;;
    rm)
        [[ $# == 2 ]] || usage
        lane=$2; lane_ok "$lane"
        dir="$wt_root/$lane"
        for sub in upstream/ffx-rust upstream/gd-ffx; do [[ -L $dir/$sub ]] && rm "$dir/$sub"; done
        git -C "$main" worktree remove "$dir"
        if git -C "$main" merge-base --is-ancestor "lane/$lane" "$integration"; then
            git -C "$main" branch -d "lane/$lane"
        else
            printf 'lane/%s has not landed; branch kept.\n' "$lane" >&2
        fi
        ;;
    list) git -C "$main" worktree list ;;
    *) usage ;;
esac
