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
# Keep the real player compiler and defines extractor for the regressions below; the
# try_scripts_only_build cases replace them.
eval "real_$(declare -f dotnet_build_player_assemblies)"
eval "real_$(declare -f write_player_defines)"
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

# Record the full build, then change only C#: by default the DLLs are not patched (a dotnet compile has no Unity IL
# post-processing and the player's startup lists stay old), so the full build is asked for and nothing is compiled.
write_player_build_state full scripts-old
: > "$tmp/calls"
status=0
try_scripts_only_build > "$tmp/patch-off.out" 2>&1 || status=$?
[[ $status == 75 && $scripts_only_reason == *'patching the player'*'is off'* ]]
[[ ! -s $tmp/calls ]]
grep -q 'old runtime' "$FFXU_PLAYER_DIR/linux64/FFXUnity_Data/Managed/FFXU.Runtime.dll"
grep -q '^scripts scripts-old$' "$(player_state_file)"

# Opted in (FFXU_UNITY_PATCH_DLLS=1): both matching managed DLLs are replaced and the state advances.
export FFXU_UNITY_PATCH_DLLS=1
: > "$tmp/calls"
try_scripts_only_build > "$tmp/patch.out" 2>"$tmp/patch.err"
grep -q 'will not' "$tmp/patch.err"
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

# A player built with FFXU_BACKEND=il2cpp (ProjectSettings stays Mono) is never taken for a Mono build.
player_full_inputs_hash() { echo full; }
FFXU_BACKEND=il2cpp write_player_build_state full scripts-new
status=0
try_scripts_only_build > "$tmp/il2cpp.out" || status=$?
[[ $status == 75 && $scripts_only_reason == *'only the Mono backend'* ]]
grep -q '^ffxu-backend il2cpp$' "$(player_state_file)"
write_player_build_state full scripts-new

# Real compiler errors are returned, not hidden by a fallback.
player_full_inputs_hash() { echo full; }
source_cs_hash() { echo scripts-newer; }
dotnet_build_player_assemblies() { echo 'error CS1002: ; expected'; return 1; }
status=0
try_scripts_only_build > "$tmp/error.out" 2>&1 || status=$?
[[ $status == 1 ]]
grep -q 'error CS1002' "$tmp/error.out"

# Player assemblies built with editor references must never be copied over a good player.
source_cs_hash() { echo scripts-newest; }
dotnet_build_player_assemblies() {
    mkdir -p "$2"
    printf 'UnityEditor.CoreModule\n' > "$2/FFXU.Runtime.dll"
    printf 'new api\n' > "$2/FFXU.Api.dll"
}
before=$(sha256sum "$FFXU_PLAYER_DIR/linux64/FFXUnity_Data/Managed/FFXU.Runtime.dll")
status=0
try_scripts_only_build > "$tmp/editor-ref.out" 2>&1 || status=$?
after=$(sha256sum "$FFXU_PLAYER_DIR/linux64/FFXUnity_Data/Managed/FFXU.Runtime.dll")
[[ $status == 1 ]]
[[ $before == "$after" ]]
grep -q 'refusing to patch the player' "$tmp/editor-ref.out"

# The real player compiler builds in dependency order with BuildProjectReferences=false. Global MSBuild
# properties reach ProjectReferences too: sharing one intermediate path makes ResolveProjectReferences circular,
# and building references would let another assembly overwrite a DLL or compile it with the wrong defines. The
# fake dotnet checks the flag, per-project obj, exact player defines, and that Runtime does not overwrite Api.
(
    root=$tmp/player-build-root
    project=$tmp/player-project
    managed=$tmp/player-managed
    out=$tmp/player-out
    obj=$tmp/player-obj
    defs=$tmp/player-defines.json
    calls=$tmp/player-calls
    mkdir -p "$root/tools" "$project" "$managed"
    printf 'old api\n' > "$managed/FFXU.Api.dll"
    printf 'old runtime\n' > "$managed/FFXU.Runtime.dll"
    printf '<Project></Project>\n' > "$project/FFXU.Api.csproj"
    printf '<Project><ItemGroup><ProjectReference Include="FFXU.Api.csproj" /></ItemGroup></Project>\n' \
        > "$project/FFXU.Runtime.csproj"
    cat > "$defs" <<'JSON'
{"FFXU.Api":["API_ONE","API_TWO"],"FFXU.Runtime":["RUNTIME_ONE","RUNTIME_TWO"]}
JSON
    cat > "$root/tools/capped.sh" <<'SH'
#!/usr/bin/env bash
set -euo pipefail
printf '%s\n' "$*" >> "$CALLS"
file=
out=
build_refs=true
for arg in "$@"; do
    case $arg in
        *.csproj) file=$arg ;;
        -p:OutputPath=*) out=${arg#-p:OutputPath=} ;;
        -p:BuildProjectReferences=false) build_refs=false ;;
    esac
done
name=${file##*/}
name=${name%.csproj}
mkdir -p -- "$out"
printf 'compiled %s\n' "$name" > "$out/$name.dll"
printf 'symbols %s\n' "$name" > "$out/$name.pdb"
# With project-reference builds enabled MSBuild also replaces referenced outputs; it must stay disabled.
if [[ $build_refs == true ]]; then
    for other in FFXU.Api FFXU.Runtime; do
        [[ $other == "$name" ]] || printf 'reference %s built by %s\n' "$other" "$name" > "$out/$other.dll"
    done
fi
SH
    chmod +x "$root/tools/capped.sh"
    export CALLS="$calls"
    real_dotnet_build_player_assemblies "$managed" "$out" "$obj" "$defs" > "$tmp/player-compiler.out"
    api_call=$(grep 'FFXU.Api.csproj' "$calls")
    runtime_call=$(grep 'FFXU.Runtime.csproj' "$calls")
    [[ $api_call == *'-p:BuildProjectReferences=false'* ]]
    [[ $runtime_call == *'-p:BuildProjectReferences=false'* ]]
    [[ $api_call == *"-p:DefineConstants=API_ONE%3BAPI_TWO"* ]]
    [[ $runtime_call == *"-p:DefineConstants=RUNTIME_ONE%3BRUNTIME_TWO"* ]]
    [[ $api_call != *'RUNTIME_ONE'* && $runtime_call != *'API_ONE'* ]]
    [[ $api_call == *"-p:IntermediateOutputPath=$obj/FFXU.Api/"* ]]
    [[ $runtime_call == *"-p:IntermediateOutputPath=$obj/FFXU.Runtime/"* ]]
    mapfile -t built_projects < <(grep -o '[^ ]*\.csproj' "$calls")
    [[ ${#built_projects[@]} == 2 ]]
    [[ ${built_projects[0]##*/} == FFXU.Api.csproj ]]
    [[ ${built_projects[1]##*/} == FFXU.Runtime.csproj ]]
    grep -qx 'compiled FFXU.Api' "$out/FFXU.Api.dll"
    grep -qx 'compiled FFXU.Runtime' "$out/FFXU.Runtime.dll"
    grep -qx 'symbols FFXU.Api' "$out/FFXU.Api.pdb"
    grep -qx 'symbols FFXU.Runtime' "$out/FFXU.Runtime.pdb"
)

# The defines snapshot must come from the newest player input and preserve each assembly's own list.
(
    project=$tmp/defines-project
    scratch=$tmp/defines-scratch
    export FFXU_PLAYER_DIR="$tmp/defines-player"
    mkdir -p "$project/Library/Bee" "$scratch/player-builds"
    python3 -I - "$project/Library/Bee/100P-inputdata.json" "$project/Library/Bee/200P-inputdata.json" <<'PY'
import json, sys
def payload(runtime_defs, api_defs):
    return {"ScriptCompilationBuildProgram.Data.ScriptCompilationData": {"Assemblies": [
        {"Name": "FFXU.Runtime", "Defines": runtime_defs},
        {"Name": "FFXU.Api", "Defines": api_defs},
    ]}}
with open(sys.argv[1], "w") as f:
    json.dump(payload(["OLD_RUNTIME"], ["OLD_API"]), f)
with open(sys.argv[2], "w") as f:
    json.dump(payload([f"RUNTIME_{i}" for i in range(120)], ["API_ONLY"]), f)
PY
    touch -d '2000-01-01 UTC' "$project/Library/Bee/100P-inputdata.json"
    real_write_player_defines
    python3 -I - "$(player_defines_file)" <<'PY'
import json, sys
with open(sys.argv[1]) as f:
    defines = json.load(f)
assert len(defines) == 2
assert len(defines["FFXU.Runtime"]) == 120
assert defines["FFXU.Runtime"][0] == "RUNTIME_0"
assert defines["FFXU.Api"] == ["API_ONLY"]
assert all("UNITY_EDITOR" not in d for d in defines.values())
PY
)

printf 'unity scripts-only test: PASS\n'
