#!/usr/bin/env bash
# Unit tests for tools/unity.sh's scripts-only player reuse. The generated-project build is replaced by a stub that
# writes managed DLLs, so no Unity editor, player or build slot is used.
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
export FFXU_UNITY_LIB_ONLY=1
# shellcheck source=tools/unity.sh
. "$repo/tools/unity.sh"
set -euo pipefail
scratch=$tmp/scratch
shared=$tmp/shared
project=$tmp/FFXUnity
export FFXU_PLAYER_DIR="$tmp/player"
export FFXU_RELEASE=0
export FFXU_UNITY_SOURCE=tree
unset FFXU_BACKEND FFXU_UNITY_LIB_ONLY
mkdir -p "$scratch" "$shared" "$project/Assets/FFXU/Runtime" "$project/ProjectSettings" \
    "$FFXU_PLAYER_DIR/linux64/FFXUnity_Data/Managed" "$project/Temp/bin/Debug"
printf 'class A {}\n' > "$project/Assets/FFXU/Runtime/A.cs"
printf 'scriptingBackend:\n  Standalone: 0\n' > "$project/ProjectSettings/ProjectSettings.asset"
printf 'old runtime\n' > "$FFXU_PLAYER_DIR/linux64/FFXUnity_Data/Managed/FFXU.Runtime.dll"
printf 'old api\n' > "$FFXU_PLAYER_DIR/linux64/FFXUnity_Data/Managed/FFXU.Api.dll"
printf 'player\n' > "$FFXU_PLAYER_DIR/linux64/FFXUnity.x86_64"
chmod +x "$FFXU_PLAYER_DIR/linux64/FFXUnity.x86_64"
printf 'new runtime\n' > "$project/Temp/bin/Debug/FFXU.Runtime.dll"
printf 'new api\n' > "$project/Temp/bin/Debug/FFXU.Api.dll"

project_files_current() { return 0; }
project_inputs_hash() { echo inputs; }
player_full_inputs_hash() { echo full; }
source_cs_hash() { echo scripts-new; }
dotnet() { :; }
dotnet_build_projects() { echo dotnet >> "$tmp/calls"; }

# No recorded full build: fall back, saying why.
status=0
try_scripts_only_build || status=$?
[[ $status == 75 && $scripts_only_reason == *'no earlier full player build'* ]]

# Record the full build. With no C# change the player is reused: no dotnet run at all.
write_player_build_state full scripts-new
: > "$tmp/calls"
try_scripts_only_build > "$tmp/current.out"
[[ ! -s $tmp/calls ]]
grep -q 'up to date' "$tmp/current.out"

# A C# change is never patched into the player (editor-define DLLs failed to load, review 2026-12-06): it asks for
# the full build and leaves the player's managed DLLs alone.
source_cs_hash() { echo scripts-newer; }
: > "$tmp/calls"
status=0
try_scripts_only_build > "$tmp/patch.out" 2>&1 || status=$?
[[ $status == 75 && $scripts_only_reason == *'patching managed DLLs is off'* ]]
[[ ! -s $tmp/calls ]]
grep -q 'old runtime' "$FFXU_PLAYER_DIR/linux64/FFXUnity_Data/Managed/FFXU.Runtime.dll"
grep -q 'old api' "$FFXU_PLAYER_DIR/linux64/FFXUnity_Data/Managed/FFXU.Api.dll"
grep -q '^scripts scripts-new$' "$(player_state_file)"

# A non-C# asset change cannot be reused either; it asks for the full build.
source_cs_hash() { echo scripts-new; }
player_full_inputs_hash() { echo full-changed; }
status=0
try_scripts_only_build > "$tmp/asset.out" || status=$?
[[ $status == 75 && $scripts_only_reason == *'assets, asmdefs, packages or project settings changed'* ]]

# A player built with FFXU_BACKEND=il2cpp (ProjectSettings stays Mono) is never taken for a Mono build.
player_full_inputs_hash() { echo full; }
FFXU_BACKEND=il2cpp write_player_build_state full scripts-new
status=0
try_scripts_only_build > "$tmp/il2cpp.out" || status=$?
[[ $status == 75 && $scripts_only_reason == *'only the Mono backend'* ]]
grep -q '^ffxu-backend il2cpp$' "$(player_state_file)"

printf 'unity scripts-only test: PASS\n'