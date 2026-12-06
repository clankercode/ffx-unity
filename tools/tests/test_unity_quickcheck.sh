#!/usr/bin/env bash
# Unit tests for tools/unity.sh's quick compile path. The script is sourced in library mode and the editor/lock
# functions are replaced: no Unity editor, build slot or machine-wide lock is used.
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
mkdir -p "$scratch" "$shared" "$project"
export FFXU_PLAYER_DIR="$tmp/player"
unset FFXU_UNITY_LIB_ONLY

reset_stubs() {
    events=$tmp/events
    : > "$events"
    take_build_lock() { echo build-lock >> "$events"; }
    take_unity_lock() { echo unity-lock >> "$events"; }
    take_light_lock() { echo light-lock >> "$events"; }
    drop_light_lock() { echo light-unlock >> "$events"; }
    use_mirror() { return 1; }
    sync_mirror() { echo sync >> "$events"; }
    run_method() { echo "editor:$1" >> "$events"; echo 'FFXU compile ok'; }
    dotnet() { return 0; }
}

# 1. A current generated project set compiles through dotnet and takes no heavy slot.
reset_stubs
project_files_current() { return 0; }
dotnet_build_projects() { echo quick >> "$events"; echo 'FFXU compile ok (dotnet)'; }
( main check ) > "$tmp/quick.out" 2>&1
grep -qx quick "$events"
! grep -q 'lock' "$events"
grep -q 'FFXU compile ok' "$tmp/quick.out"

# 2. A stale project set falls back to the editor, saying why, and drops the quick lock first.
reset_stubs
project_files_current() { project_stale_reason='source files, asmdefs, packages or project settings changed'; return 1; }
( main check ) > "$tmp/stale.out" 2>&1
grep -q 'falling back to the Unity editor' "$tmp/stale.out"
grep -q 'source files, asmdefs, packages or project settings changed' "$tmp/stale.out"
printf '%s\n' 'light-lock' 'light-unlock' 'build-lock' 'unity-lock' 'light-lock' 'editor:CompileAll' > "$tmp/expected-events"
diff -u "$tmp/expected-events" "$events"

# 3. A real compiler error is reported by the quick path; it must not start an editor.
reset_stubs
project_files_current() { return 0; }
dotnet_build_projects() { echo 'error CS1002: ; expected'; return 1; }
status=0
( main check ) > "$tmp/error.out" 2>&1 || status=$?
[[ $status == 1 ]]
grep -q 'error CS1002' "$tmp/error.out"
grep -qx light-lock "$events"

# 4. Forcing quick mode never falls back.
reset_stubs
project_files_current() { project_stale_reason='generated solution/projects are missing'; return 1; }
status=0
( FFXU_UNITY_CHECK_MODE=quick; export FFXU_UNITY_CHECK_MODE; main check ) > "$tmp/force.out" 2>&1 || status=$?
[[ $status == 1 ]]
grep -q 'FFXU_UNITY_CHECK_MODE=quick' "$tmp/force.out"
! grep -q 'build-lock' "$events"

# 5. The project-file stamp catches a new source file, an asmdef change and a hand-edited csproj.
# Re-source the real functions: cases 1-4 replaced them with stubs.
export FFXU_UNITY_LIB_ONLY=1
# shellcheck source=tools/unity.sh
. "$repo/tools/unity.sh"
set -euo pipefail
scratch=$tmp/scratch
shared=$tmp/shared
project=$tmp/FFXUnity
unset FFXU_UNITY_LIB_ONLY
mkdir -p "$project/Assets/FFXU/Runtime" "$project/Packages" "$project/ProjectSettings"
printf 'class A {}\n' > "$project/Assets/FFXU/Runtime/A.cs"
printf '{"dependencies":{}}\n' > "$project/Packages/manifest.json"
printf '{}\n' > "$project/Packages/packages-lock.json"
printf 'company: Test\n' > "$project/ProjectSettings/ProjectSettings.asset"
printf 'm_EditorVersion: 6000.3.29f1\n' > "$project/ProjectSettings/ProjectVersion.txt"
printf '<Project><ItemGroup><Compile Include="Assets/FFXU/Runtime/A.cs" /></ItemGroup></Project>\n' > "$project/FFXU.Runtime.csproj"
printf 'Microsoft Visual Studio Solution File, Format Version 12.00\n' > "$project/FFXUnity.sln"
write_csproj_state
project_files_current
printf 'class B {}\n' > "$project/Assets/FFXU/Runtime/B.cs"
if project_files_current; then echo 'new source file was not detected'; exit 1; fi
[[ $project_stale_reason == *'source files, asmdefs, packages or project settings changed'* ]]
# Even a stamp written after B was added must not make a csproj that omits B look current.
write_csproj_state
if project_files_current; then echo 'a csproj missing a C# source was not detected'; exit 1; fi
[[ $project_stale_reason == *'do not cover every C# source'* ]]
rm "$project/Assets/FFXU/Runtime/B.cs"
printf '{"name":"FFXU.Runtime"}\n' > "$project/Assets/FFXU/Runtime/FFXU.Runtime.asmdef"
write_csproj_state
printf '{"name":"FFXU.Runtime","references":["FFXU.Api"]}\n' > "$project/Assets/FFXU/Runtime/FFXU.Runtime.asmdef"
if project_files_current; then echo 'asmdef change was not detected'; exit 1; fi
write_csproj_state
printf '<!-- hand edit -->\n' >> "$project/FFXU.Runtime.csproj"
if project_files_current; then echo 'csproj edit was not detected'; exit 1; fi
[[ $project_stale_reason == *'generated project file changed'* ]]

# 6. A changed source with an older file time (git archive | tar, rsync -a) is made newer than the last dotnet
# build, so MSBuild's time-based incremental build cannot skip it; unchanged files keep their times.
dotnet_inputs_sync record
printf 'class A { int x = ; }\n' > "$project/Assets/FFXU/Runtime/A.cs"
touch -d '2020-01-01' "$project/Assets/FFXU/Runtime/A.cs" "$project/Assets/FFXU/Runtime/FFXU.Runtime.asmdef"
dotnet_inputs_sync touch
(( $(stat -c %Y "$project/Assets/FFXU/Runtime/A.cs") > $(date -d '2025-01-01' +%s) ))
(( $(stat -c %Y "$project/Assets/FFXU/Runtime/FFXU.Runtime.asmdef") < $(date -d '2021-01-01' +%s) ))

# 7. A project whose referenced assemblies are missing (no Library yet: a skipped seed) is not current: the check
# uses the editor instead of reporting CS0006/CS0246 as compiler errors.
printf 'class A {}\n' > "$project/Assets/FFXU/Runtime/A.cs"
printf '<Project><ItemGroup><Compile Include="Assets/FFXU/Runtime/A.cs" /><Reference Include="U"><HintPath>Library/ScriptAssemblies/U.dll</HintPath></Reference></ItemGroup></Project>\n' > "$project/FFXU.Runtime.csproj"
write_csproj_state
if project_files_current; then echo 'a missing Library reference was not detected'; exit 1; fi
[[ $project_stale_reason == *'referenced assemblies are missing'* ]]
mkdir -p "$project/Library/ScriptAssemblies"; : > "$project/Library/ScriptAssemblies/U.dll"
project_files_current

# An empty project cannot report a successful quick build.
project=$tmp/EmptyProject
mkdir -p "$project"
status=0
dotnet_build_projects > "$tmp/empty-build.out" 2>&1 || status=$?
[[ $status == 1 ]]
grep -q 'run tools/unity.sh csproj' "$tmp/empty-build.out"

printf 'unity quickcheck test: PASS\n'