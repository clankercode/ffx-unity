#!/usr/bin/env bash
# Integration test for tools/wt.sh new: a new worktree gets a copy-on-write warm Library and generated project
# files only when their stamp matches the lane's own sources. Everything is created under a temporary folder.
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
export GIT_AUTHOR_NAME=Test GIT_AUTHOR_EMAIL=test@localhost GIT_COMMITTER_NAME=Test GIT_COMMITTER_EMAIL=test@localhost
main=$tmp/main
mkdir -p "$main/tools" "$main/unity/FFXUnity/Assets/FFXU/Runtime" "$main/unity/FFXUnity/Assets/FFXU/Plugins" \
    "$main/unity/FFXUnity/Packages" "$main/unity/FFXUnity/ProjectSettings" "$main/upstream/ffx-rust" "$main/upstream/gd-ffx"
cp "$repo/tools/wt.sh" "$repo/tools/unity.sh" "$repo/tools/shared.sh" "$repo/tools/mem-guard.sh" "$main/tools/"
printf '{"name":"FFXU.Runtime"}\n' > "$main/unity/FFXUnity/Assets/FFXU/Runtime/FFXU.Runtime.asmdef"
printf 'class A {}\n' > "$main/unity/FFXUnity/Assets/FFXU/Runtime/A.cs"
printf '{"dependencies":{}}\n' > "$main/unity/FFXUnity/Packages/manifest.json"
printf '{}\n' > "$main/unity/FFXUnity/Packages/packages-lock.json"
printf 'scriptingBackend:\n  Standalone: 0\n' > "$main/unity/FFXUnity/ProjectSettings/ProjectSettings.asset"
printf 'm_EditorVersion: 6000.3.29f1\n' > "$main/unity/FFXUnity/ProjectSettings/ProjectVersion.txt"
printf 'plugin\n' > "$main/unity/FFXUnity/Assets/FFXU/Plugins/placeholder"
git -C "$main" init -q -b ffxu-dev
for sub in ffx-rust gd-ffx; do
    git -C "$main/upstream/$sub" init -q
    printf '%s\n' "$sub" > "$main/upstream/$sub/README"
    git -C "$main/upstream/$sub" add README
    git -C "$main/upstream/$sub" commit -q -m init
    git -C "$main" update-index --add --cacheinfo "160000,$(git -C "$main/upstream/$sub" rev-parse HEAD),upstream/$sub"
done
git -C "$main" add tools unity
git -C "$main" commit -q -m base

# The main tree's mirror: the same sources, one generated csproj per asmdef, and a Library with a marker. The
# state stamp is written by the real functions the lane will use.
mirror=$main/.scratch/unity-mirror/FFXUnity
mkdir -p "$mirror/Library"
cp -a "$main/unity/FFXUnity/." "$mirror/"
printf 'warm-library\n' > "$mirror/Library/marker"
printf '<Project><ItemGroup><Compile Include="Assets/FFXU/Runtime/A.cs" /></ItemGroup></Project>\n' > "$mirror/FFXU.Runtime.csproj"
printf 'Microsoft Visual Studio Solution File, Format Version 12.00\n' > "$mirror/FFXUnity.sln"
(
    export FFXU_UNITY_LIB_ONLY=1
    . "$main/tools/unity.sh"
    scratch=$main/.scratch
    shared=$main
    project=$mirror
    write_csproj_state
)

if ! ( cd "$main" && tools/wt.sh new warm-lane > "$tmp/wt.out" 2>&1 ); then
    cat "$tmp/wt.out"; exit 1
fi
lane=$tmp/main-wt/warm-lane
[[ -f $lane/unity/FFXUnity/Library/marker ]]
[[ -f $lane/unity/FFXUnity/FFXU.Runtime.csproj ]]
[[ -f $lane/unity/FFXUnity/FFXUnity.sln ]]
[[ -f $lane/.scratch/project-state/$(printf '%s' "$lane/unity/FFXUnity" | sha256sum | cut -c1-20).csproj.state ]]
grep -q 'Warm Library: seeded' "$tmp/wt.out"
grep -q 'Warm project files: the first check can use dotnet' "$tmp/wt.out"
(
    export FFXU_UNITY_LIB_ONLY=1
    . "$lane/tools/unity.sh"
    scratch=$lane/.scratch
    shared=$main
    project=$lane/unity/FFXUnity
    project_files_current
)

# A stale main mirror is not trusted: the lane keeps the Library but falls back to the editor for its first check.
# B is committed after the mirror's stamp, so the lane's source has a file the generated project set cannot cover.
printf 'class B {}\n' > "$main/unity/FFXUnity/Assets/FFXU/Runtime/B.cs"
git -C "$main" add unity/FFXUnity/Assets/FFXU/Runtime/B.cs
git -C "$main" commit -q -m second
( cd "$main" && tools/wt.sh new stale-lane > "$tmp/wt-stale.out" 2>&1 )
stale=$tmp/main-wt/stale-lane
[[ -f $stale/unity/FFXUnity/Library/marker ]]
[[ ! -f $stale/unity/FFXUnity/FFXU.Runtime.csproj ]]
grep -q 'stale for this lane' "$tmp/wt-stale.out"
printf 'worktree seed test: PASS\n'