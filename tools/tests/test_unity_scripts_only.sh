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
printf '  scriptingBackend:\n    Standalone: 0\n' > "$project/ProjectSettings/ProjectSettings.asset"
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
write_player_defines() { : > "$(player_defines_file)"; }
dotnet_build_player_assemblies() {
    echo dotnet >> "$tmp/calls"
    mkdir -p "$2"
    printf 'new runtime\n' > "$2/FFXU.Runtime.dll"
    printf 'new api\n' > "$2/FFXU.Api.dll"
}

# No recorded full build: fall back, saying why.
status=0
try_scripts_only_build || status=$?
[[ $status == 75 && $scripts_only_reason == *'no earlier full player build'* ]]

# Record the full build, then change only C#: both matching managed DLLs are replaced and the state advances.
write_player_build_state full scripts-old
: > "$tmp/calls"
try_scripts_only_build > "$tmp/patch.out"
grep -qx dotnet "$tmp/calls"
grep -q 'new runtime' "$FFXU_PLAYER_DIR/linux64/FFXUnity_Data/Managed/FFXU.Runtime.dll"
grep -q 'new api' "$FFXU_PLAYER_DIR/linux64/FFXUnity_Data/Managed/FFXU.Api.dll"
grep -q 'FFXU build linux64: Succeeded (scripts-only' "$tmp/patch.out"
grep -q '^scripts scripts-new$' "$(player_state_file)"

# No C# change: no dotnet run at all.
: > "$tmp/calls"
try_scripts_only_build > "$tmp/current.out"
[[ ! -s $tmp/calls ]]
grep -q 'up to date' "$tmp/current.out"

# A non-C# asset change cannot be patched; it asks for the full build.
player_full_inputs_hash() { echo full-changed; }
status=0
try_scripts_only_build > "$tmp/asset.out" || status=$?
[[ $status == 75 && $scripts_only_reason == *'assets, asmdefs, packages or project settings changed'* ]]

# Real compiler errors are returned, not hidden by a fallback.
player_full_inputs_hash() { echo full; }
source_cs_hash() { echo scripts-newer; }
dotnet_build_player_assemblies() { echo 'error CS1002: ; expected'; return 1; }
status=0
try_scripts_only_build > "$tmp/error.out" 2>&1 || status=$?
[[ $status == 1 ]]
grep -q 'error CS1002' "$tmp/error.out"

printf 'unity scripts-only test: PASS\n'