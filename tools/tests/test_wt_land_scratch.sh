#!/usr/bin/env bash
# Integration test for tools/wt.sh land: a lane that adds or changes a file under .scratch/ is refused and nothing is
# merged; a lane that only removes tracked .scratch files lands, and so does an ordinary lane. Everything is created
# under a temporary folder.
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
export GIT_AUTHOR_NAME=Test GIT_AUTHOR_EMAIL=test@localhost GIT_COMMITTER_NAME=Test GIT_COMMITTER_EMAIL=test@localhost
main=$tmp/main
mkdir -p "$main/tools" "$main/.scratch/old"
cp "$repo/tools/wt.sh" "$main/tools/"
printf '/.scratch/\n' > "$main/.gitignore"
printf 'old\n' > "$main/.scratch/old/REPORT.md"
git -C "$main" init -q -b ffxu-dev
git -C "$main" add .gitignore tools
git -C "$main" add -f .scratch/old/REPORT.md
git -C "$main" commit -q -m base

lane() { git -C "$main" worktree add -q -b "lane/$1" "$tmp/main-wt/$1" ffxu-dev; }
land() { ( cd "$main" && tools/wt.sh land "$@" ) >"$tmp/out" 2>&1; }

lane adds; d=$tmp/main-wt/adds
mkdir -p "$d/.scratch/adds"; printf 'r\n' > "$d/.scratch/adds/REPORT.md"; printf 'code\n' > "$d/code.txt"
git -C "$d" add code.txt; git -C "$d" add -f .scratch/adds/REPORT.md; git -C "$d" commit -q -m adds
before=$(git -C "$main" rev-parse HEAD)
if land adds; then echo "FAIL: a lane with a .scratch file landed"; exit 1; fi
grep -q '.scratch/adds/REPORT.md' "$tmp/out"
if land adds "$(git -C "$d" rev-parse HEAD)"; then echo "FAIL: one commit with a .scratch file landed"; exit 1; fi
[[ $(git -C "$main" rev-parse HEAD) == "$before" ]]

# changing a tracked file there, or renaming one into it, is refused too
lane changes; c=$tmp/main-wt/changes
printf 'new\n' > "$c/.scratch/old/REPORT.md"; git -C "$c" commit -q -m changes -- .scratch/old/REPORT.md
if land changes; then echo "FAIL: a lane that changes a .scratch file landed"; exit 1; fi
lane renames; c=$tmp/main-wt/renames
git -C "$c" mv .gitignore .scratch/old/ignore.txt; git -C "$c" commit -q -m renames
if land renames; then echo "FAIL: a lane that renames a file into .scratch landed"; exit 1; fi
[[ $(git -C "$main" rev-parse HEAD) == "$before" ]]

# the advice in the message works: the file leaves git, stays on disk, and the lane lands
git -C "$d" rm -r --cached --quiet .scratch; git -C "$d" commit -q -m untrack
[[ -f $d/.scratch/adds/REPORT.md ]]
land adds
[[ -f $main/code.txt && -z $(git -C "$main" ls-files .scratch) ]]

lane plain; d=$tmp/main-wt/plain
printf 'more\n' > "$d/more.txt"; git -C "$d" add more.txt; git -C "$d" commit -q -m plain
land plain; [[ -f $main/more.txt ]]
echo "test_wt_land_scratch: ok"
