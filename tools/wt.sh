#!/usr/bin/env bash
# Lane worktrees: each lane works in its own git worktree on branch lane/<name>, so lanes never
# share a working tree (no half-done files breaking another lane's compile, no two lanes in one
# file). Machine-wide resources stay shared through the main tree (tools/shared.sh): the Unity
# lock, the reference pictures, the Cargo target and the native plug-ins.
#
#   tools/wt.sh new <lane> [base]   create ../ffx-unity-wt/<lane> on lane/<lane> from base (ffxu-dev)
#   tools/wt.sh sync <lane>         merge ffxu-dev into the lane's branch (in its worktree)
#   tools/wt.sh land <lane> [commit] merge lane/<lane> (or one of its commits) into ffxu-dev (the lead runs it)
#   tools/wt.sh rm <lane>           keep .scratch/<lane>/ in .scratch/landed/<lane>/ (text also to the ticket log), remove the worktree
#                                   (the branch stays until it has landed)
#   tools/wt.sh list
set -euo pipefail
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
# the main tree: the parent of the common .git directory, from any worktree
main=$(cd -- "$(git -C "$here" rev-parse --path-format=absolute --git-common-dir)/.." && pwd)
wt_root="$(dirname -- "$main")/$(basename -- "$main")-wt"
integration=ffxu-dev
usage() { sed -n '2,/^set -/p' "$0" | sed '$d' | sed 's/^# \{0,1\}//' >&2; exit 2; }
lane_ok() { [[ $1 =~ ^[a-z0-9][a-z0-9-]{0,40}$ ]] || { printf 'Lane names: lowercase, digits, dashes.\n' >&2; exit 2; }; }

# A new lane's first check should not import the whole project. Seed the ignored Library and, when they are
# demonstrably current for the same sources, the generated project files from the main tree's mirror. Both are
# copy-on-write on XFS (a 3 GB Library costs almost no space or time), so this stays per-worktree.
seed_warm_library() {
    [[ ${FFXU_WT_SEED_LIBRARY:-1} == 1 ]] || return 0
    local src="$main/.scratch/unity-mirror/FFXUnity/Library" dst="$dir/unity/FFXUnity/Library"
    [[ -d $src ]] || { printf 'Warm Library: no main-tree mirror Library yet; the first check will import.\n'; return 0; }
    if [[ -f $main/.scratch/unity.lock ]]; then
        exec 7>"$main/.scratch/unity.lock"
        if ! flock --shared --nonblock 7; then
            printf 'Warm Library: the main-tree Unity job is using its mirror; skipped.\n'
            exec 7>&-; return 0
        fi
    fi
    # Copy beside it and rename when complete, so a copy cut short (killed, disk full) never leaves a partial Library.
    if mkdir -p -- "$dir/.scratch" && cp -a --reflink=auto "$src" "$dir/.scratch/library-seed.$$" && mv -T -- "$dir/.scratch/library-seed.$$" "$dst"; then
        printf 'Warm Library: seeded from the main-tree mirror (copy-on-write).\n'
    else
        rm -rf -- "$dir/.scratch/library-seed.$$"
        printf 'Warm Library: copy failed; the first check will import.\n' >&2
    fi
    exec 7>&- 2>/dev/null || true
}
seed_project_files() {
    [[ ${FFXU_WT_SEED_LIBRARY:-1} == 1 ]] || return 0
    local src="$main/.scratch/unity-mirror/FFXUnity" key state dstkey
    [[ -f $src/FFXUnity.sln && -f $src/FFXU.Runtime.csproj ]] || return 0
    key=$(printf '%s' "$src" | sha256sum | cut -c1-20)
    state="$main/.scratch/project-state/$key.csproj.state"
    [[ -f $state ]] || return 0
    dstkey=$(printf '%s' "$dir/unity/FFXUnity" | sha256sum | cut -c1-20)
    mkdir -p -- "$dir/.scratch/project-state"
    if ! cp -a "$src"/*.csproj "$src/FFXUnity.sln" "$dir/unity/FFXUnity/" \
        || ! sed "1s|^project .*|project $dir/unity/FFXUnity|" "$state" > "$dir/.scratch/project-state/$dstkey.csproj.state"; then
        rm -f -- "$dir/unity/FFXUnity"/*.csproj "$dir/unity/FFXUnity/FFXUnity.sln" "$dir/.scratch/project-state/$dstkey.csproj.state"
        printf 'Warm project files: copy failed; the first check will use the editor.\n' >&2
        return 0
    fi
    # The copied stamp is trusted only if this lane's own source, asmdefs and generated project set match it.
    if ( export FFXU_UNITY_LIB_ONLY=1
         . "$dir/tools/unity.sh"
         scratch="$dir/.scratch"
         shared="$main"
         project="$dir/unity/FFXUnity"
         project_files_current ); then
        printf 'Warm project files: the first check can use dotnet without an editor.\n'
    else
        rm -f -- "$dir/unity/FFXUnity"/*.csproj "$dir/unity/FFXUnity/FFXUnity.sln" "$dir/.scratch/project-state/$dstkey.csproj.state"
        printf 'Warm project files: the main mirror generated set is stale for this lane; the first check uses the editor.\n'
    fi
}

# Before a worktree goes, keep the lane's own run folder (.scratch/<lane>/: prompt, report, review, logs,
# pictures) in the main tree's .scratch/landed/<lane>/. Only that folder: a worktree's .scratch also holds
# every earlier lane's tracked REPORT/REVIEW copies, the Unity Library seed and build caches, which copying
# the whole .scratch duplicated into six landed folders (2026-12-07). Files already kept are not overwritten.
keep_evidence() {
    local name kept=0
    # a lane may keep its run under another slug (B548: worktree macalania-crystal-look, run folder
    # .scratch/macalania-lake/, lost on rm 2026-12-18): also keep any other run folder (it holds a PROMPT.md or
    # REPORT.md) that has files git does not track, i.e. this worktree's own work, not an earlier lane's copies.
    for name in "$lane" $(other_run_folders); do
        keep_one "$name" && kept=1
    done
    (( kept )) || printf 'Evidence: no %s; nothing kept.\n' "$dir/.scratch/$lane"
}

other_run_folders() {
    local d name
    for d in "$dir"/.scratch/*/; do
        name=$(basename -- "$d")
        [[ $name == "$lane" ]] && continue
        [[ -f $d/PROMPT.md || -f $d/REPORT.md ]] || continue
        [[ -n $(git -C "$dir" ls-files --others -- ".scratch/$name" | head -1) ]] && printf '%s\n' "$name"
    done
}

keep_one() {
    local name=$1 src="$dir/.scratch/$1" dst="$main/.scratch/landed/$1"
    [[ -d $src ]] || return 1
    mkdir -p -- "$dst"
    rsync -a --ignore-existing -- "$src/" "$dst/" \
        || { printf 'Evidence: copying %s failed; the worktree is kept.\n' "$src" >&2; exit 1; }
    printf 'Evidence: %s -> %s (%s)\n' "$src" "$dst" "$(du -sh -- "$dst" | cut -f1)"
    # the lane's text (prompts, reports, reviews) also goes into the durable ticket log; a failure only warns
    "$main/tools/ticket-log.sh" sync "$name" || printf 'Ticket log: sync of %s failed; run tools/ticket-log.sh sync %s\n' "$name" "$name" >&2
}

# .scratch/ stays out of git (the owner, 2026-12-27): reports and pictures live on disk and in the ticket log.
# Refuse to land a commit that adds or changes a file there; removing one is fine.
refuse_scratch() {
    local paths
    paths=$(git -C "$main" diff --name-only --diff-filter=d "$integration...$1" -- .scratch)
    [[ -z $paths ]] && return 0
    printf 'Not landed: %s has files under .scratch/, which stay out of git:\n%s\n' "$1" "$(head -5 <<<"$paths")" >&2
    printf 'In the lane: git rm -r --cached --quiet .scratch, then commit. The files stay on disk.\n' >&2
    exit 1
}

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
        # upstream/ is read-only for lanes. Git needs real submodule checkouts there (a symlink makes
        # `git status` fail), so clone each from the main tree's at the pinned commit, borrowing its
        # objects (--shared: only the working files are written). Native builds use the main tree's
        # patched ffx-rust copy (tools/ffx-rust-source.sh), so the shared Cargo target stays warm.
        for sub in upstream/ffx-rust upstream/gd-ffx; do
            pinned=$(git -C "$main" ls-tree HEAD "$sub" | awk '{print $3}')
            rmdir "$dir/$sub" 2>/dev/null || true
            git clone --quiet --shared --no-checkout "$main/$sub" "$dir/$sub"
            git -C "$dir/$sub" checkout --quiet --detach "$pinned"
        done
        # the native plug-ins are build outputs, not in git: copy the main tree's current ones
        rsync -a "$main/unity/FFXUnity/Assets/FFXU/Plugins/" "$dir/unity/FFXUnity/Assets/FFXU/Plugins/"
        seed_warm_library
        seed_project_files
        # point plain cargo (rust-analyzer, ffxu-cli, ffx-state-cs) at the patched ffx-rust copy, as
        # tools/native.sh does; a base from before the carried patches has no such script
        if [[ -x "$dir/tools/ffx-rust-source.sh" ]]; then
            "$dir/tools/ffx-rust-source.sh" --write-config >/dev/null
        fi
        printf 'Worktree: %s (branch lane/%s from %s)\n' "$dir" "$lane" "$base"
        ;;
    sync)
        [[ $# == 2 ]] || usage
        lane=$2; lane_ok "$lane"
        git -C "$wt_root/$lane" merge --no-edit "$integration"
        ;;
    land)
        [[ $# -ge 2 && $# -le 3 ]] || usage
        lane=$2; lane_ok "$lane"
        [[ $(git -C "$main" branch --show-current) == "$integration" ]] \
            || { printf 'The main tree must be on %s.\n' "$integration" >&2; exit 1; }
        # a lane may ask for one green commit to land while later ones are still being checked
        if [[ $# == 3 ]]; then
            commit=$(git -C "$main" rev-parse --verify --quiet "$3^{commit}") \
                || { printf 'No commit %s.\n' "$3" >&2; exit 1; }
            git -C "$main" merge-base --is-ancestor "$commit" "lane/$lane" \
                || { printf '%s is not on lane/%s.\n' "$3" "$lane" >&2; exit 1; }
            refuse_scratch "$commit"
            git -C "$main" merge --no-edit --no-ff -m "land lane/$lane at $(git -C "$main" rev-parse --short "$commit")" "$commit"
            exit
        fi
        if [[ -e $wt_root/$lane ]] && [[ -n $(git -C "$wt_root/$lane" status --porcelain --untracked-files=no) ]]; then
            printf 'lane/%s has uncommitted changes in its worktree; commit first.\n' "$lane" >&2; exit 1
        fi
        refuse_scratch "lane/$lane"
        # merging touches only the files the lane changed; others' uncommitted files elsewhere stay
        git -C "$main" merge --no-edit --no-ff -m "land lane/$lane" "lane/$lane"
        ;;
    rm)
        [[ $# == 2 ]] || usage
        lane=$2; lane_ok "$lane"
        dir="$wt_root/$lane"
        # the submodule clones are untracked content to git worktree: remove them first
        for sub in upstream/ffx-rust upstream/gd-ffx; do
            if [[ -L $dir/$sub ]]; then rm -- "${dir:?}/${sub:?}"
            elif [[ -d $dir/$sub/.git ]] && [[ -z $(git -C "$dir/$sub" status --porcelain) ]]; then rm -rf -- "${dir:?}/${sub:?}"
            fi
        done
        # refuse while tracked files have uncommitted changes or there are untracked non-ignored
        # files; the ignored ones (.scratch with the Unity mirror, .build, the copied plug-ins) go
        if [[ -n $(git -C "$dir" status --porcelain --ignore-submodules=all) ]]; then
            printf '%s has uncommitted or untracked files (git status); commit or remove them first.\n' "$dir" >&2
            exit 1
        fi
        keep_evidence
        git -C "$main" worktree remove --force "$dir"
        if git -C "$main" merge-base --is-ancestor "lane/$lane" "$integration"; then
            git -C "$main" branch -d "lane/$lane"
        else
            printf 'lane/%s has not landed; branch kept.\n' "$lane" >&2
        fi
        ;;
    list) git -C "$main" worktree list ;;
    *) usage ;;
esac
