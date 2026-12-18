#!/usr/bin/env bash
# Integration test for tools/wt.sh rm: it keeps only the lane's own .scratch/<lane>/ in the main tree's
# .scratch/landed/<lane>/ (not the other lanes' tracked report copies a worktree's .scratch also holds), never
# overwrites a file already kept, and a lane without a run folder is removed with nothing kept. Everything is
# created under a temporary folder.
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
export GIT_AUTHOR_NAME=Test GIT_AUTHOR_EMAIL=test@localhost GIT_COMMITTER_NAME=Test GIT_COMMITTER_EMAIL=test@localhost
export FFXU_WT_SEED_LIBRARY=0
main=$tmp/main
mkdir -p "$main/tools" "$main/unity/FFXUnity/Assets/FFXU/Plugins" "$main/upstream/ffx-rust" "$main/upstream/gd-ffx" \
    "$main/.scratch/old-lane"
cp "$repo/tools/wt.sh" "$main/tools/"
printf 'plugin\n' > "$main/unity/FFXUnity/Assets/FFXU/Plugins/placeholder"
# as in the real tree: .scratch is ignored, but earlier lanes' reports in it are tracked (added with -f)
printf '.scratch/\n' > "$main/.gitignore"
printf 'ready 1234\n' > "$main/.scratch/old-lane/REPORT.md"
git -C "$main" init -q -b ffxu-dev
for sub in ffx-rust gd-ffx; do
    git -C "$main/upstream/$sub" init -q
    printf '%s\n' "$sub" > "$main/upstream/$sub/README"
    git -C "$main/upstream/$sub" add README
    git -C "$main/upstream/$sub" commit -q -m init
    git -C "$main" update-index --add --cacheinfo "160000,$(git -C "$main/upstream/$sub" rev-parse HEAD),upstream/$sub"
done
git -C "$main" add .gitignore tools unity
git -C "$main" add -f .scratch/old-lane/REPORT.md
git -C "$main" commit -q -m base

( cd "$main" && tools/wt.sh new keep-lane >/dev/null 2>&1 )
lane=$tmp/main-wt/keep-lane
[[ -f $lane/.scratch/old-lane/REPORT.md ]]   # the checkout carries the tracked copy, as real worktrees do
mkdir -p "$lane/.scratch/keep-lane/pictures" "$lane/.scratch/unity-mirror"
printf 'ready abcd\n' > "$lane/.scratch/keep-lane/REPORT.md"
printf 'png\n' > "$lane/.scratch/keep-lane/pictures/a.png"
printf 'big\n' > "$lane/.scratch/unity-mirror/cache"
# a file the lead already kept by hand is not overwritten
mkdir -p "$main/.scratch/landed/keep-lane"
printf 'lead copy\n' > "$main/.scratch/landed/keep-lane/NOTE.md"
printf 'lead report\n' > "$main/.scratch/landed/keep-lane/REPORT.md"

( cd "$main" && tools/wt.sh rm keep-lane > "$tmp/rm.out" 2>&1 ) || { cat "$tmp/rm.out"; exit 1; }
kept=$main/.scratch/landed/keep-lane
[[ ! -e $lane ]]
[[ -f $kept/pictures/a.png ]]
[[ $(cat "$kept/REPORT.md") == 'lead report' ]]
[[ $(cat "$kept/NOTE.md") == 'lead copy' ]]
[[ ! -e $kept/old-lane && ! -e $kept/unity-mirror && ! -e $kept/keep-lane ]]
grep -q "^Evidence: $lane/.scratch/keep-lane -> $kept" "$tmp/rm.out"

# a lane whose run lives under another slug (B548: worktree macalania-crystal-look, run .scratch/macalania-lake/):
# that folder is kept too, and the earlier lane's tracked copy (old-lane, with a REPORT.md) is still not
( cd "$main" && tools/wt.sh new other-slug >/dev/null 2>&1 )
o=$tmp/main-wt/other-slug
mkdir -p "$o/.scratch/run-slug/logs"
printf 'brief\n' > "$o/.scratch/run-slug/PROMPT.md"
printf 'log\n' > "$o/.scratch/run-slug/logs/a.log"
( cd "$main" && tools/wt.sh rm other-slug > "$tmp/rm-other.out" 2>&1 ) || { cat "$tmp/rm-other.out"; exit 1; }
[[ ! -e $o ]]
[[ -f $main/.scratch/landed/run-slug/PROMPT.md && -f $main/.scratch/landed/run-slug/logs/a.log ]]
[[ ! -e $main/.scratch/landed/old-lane && ! -e $main/.scratch/landed/other-slug ]]
grep -q "^Evidence: $o/.scratch/run-slug -> $main/.scratch/landed/run-slug" "$tmp/rm-other.out"

# a lane with no run folder: removed, nothing kept
( cd "$main" && tools/wt.sh new bare-lane >/dev/null 2>&1 )
( cd "$main" && tools/wt.sh rm bare-lane > "$tmp/rm-bare.out" 2>&1 ) || { cat "$tmp/rm-bare.out"; exit 1; }
[[ ! -e $tmp/main-wt/bare-lane && ! -e $main/.scratch/landed/bare-lane ]]
grep -q 'nothing kept' "$tmp/rm-bare.out"
printf 'worktree rm evidence test: PASS\n'
