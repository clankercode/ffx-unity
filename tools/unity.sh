#!/usr/bin/env bash
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
project="$root/unity/FFXUnity"
scratch="$root/.scratch"
# shellcheck source=tools/shared.sh
. "$root/tools/shared.sh"   # $shared: the main tree (the machine-wide Unity lock lives there)
usage() {
    printf 'Usage: %s check|build win64|build linux64|test [EditMode|PlayMode [filter]]|csproj|quickbuild|settings|' "$0" >&2
    printf 'configure-splash|open\n' >&2
    exit 2
}
editor() {
    # the script holds .scratch/unity.lock (fd 9) from before the mirror sync to the end
    "$root/tools/capped.sh" nice -n 15 unity "$@"
}
# With the Linux IL2CPP module installed (lane B78), the editor adds com.unity.toolchain.linux-x86_64-linux and
# com.unity.sdk.linux-x86_64 to Packages/manifest.json whenever it opens on the Linux target (its "automatic toolchain
# installation"), which rewrote every lane's manifest once the Hub was signed in. The project doesn't use them
# (FFXU_BACKEND=il2cpp builds without them): this environment variable is Unity's own switch for it.
export UNITY_DISABLE_LINUX_AUTO_TOOLCHAIN_INSTALLATION=1
# A batch editor starts a job worker per core whatever its CPU quota: about 30 runnable threads on this machine, which
# other projects' load gates count (2026-12-04, load 56). Batch runs need few: two by default.
jobs_args=(-job-worker-count "${FFXU_UNITY_JOB_WORKERS:-2}")
# The project folder may be open in someone's interactive editor (Unity refuses a
# second editor on one project). Then, or with FFXU_UNITY_MIRROR=1, editor runs use a
# mirror under .scratch/: the sources are copied in before each run (Library/ and the
# other caches stay with the mirror, so later runs are quick). Players and logs still
# land under .build/ and .scratch/. FFXU_UNITY_MIRROR=0 forces the live folder;
# FFXU_UNITY_SOURCE=head checks the committed HEAD instead of the working tree.
live_project_open() {
    local pid
    for pid in $(pgrep -f -- "-projectpath $project( |\$)" 2>/dev/null || true); do
        [[ -r /proc/$pid/cmdline ]] && return 0
    done
    return 1
}
use_mirror() {
    [[ ${FFXU_UNITY_SOURCE:-tree} == head ]] && return 0
    case ${FFXU_UNITY_MIRROR:-auto} in
        1) return 0 ;;
        0) return 1 ;;
        *) live_project_open ;;
    esac
}
sync_mirror() {
    local mirror="$scratch/unity-mirror/FFXUnity" source="$project" head="" warm_lib="$shared/.scratch/unity-mirror/FFXUnity/Library" warm_lock=0 warm_fd=0
    mkdir -p "$mirror"
    # A lane's mirror starts with the main tree's warm Library too (copy-on-write), not a full import. If the main
    # checkout's mirror is busy, skip the seed rather than copy caches mid-write.
    if [[ ! -d $mirror/Library && -d $warm_lib ]]; then
        if [[ -f $shared/.scratch/unity.lock ]]; then
            exec 7>"$shared/.scratch/unity.lock"
            if flock --shared --nonblock 7; then warm_lock=1; warm_fd=1; else exec 7>&-; fi
        else
            warm_lock=1
        fi
        if (( warm_lock )); then
            # Copy beside it and rename when complete: a copy cut short (killed, disk full) must not leave a partial
            # Library that the next run would take as seeded.
            rm -rf -- "$mirror"/Library.seed.*
            if cp -a --reflink=auto "$warm_lib" "$mirror/Library.seed.$$" 2>/dev/null; then
                mv -T -- "$mirror/Library.seed.$$" "$mirror/Library" 2>/dev/null || rm -rf -- "$mirror/Library.seed.$$"
            else
                rm -rf -- "$mirror/Library.seed.$$"
            fi
        fi
        (( warm_fd )) && exec 7>&- 2>/dev/null || true
    fi
    # FFXU_UNITY_SOURCE=head: the committed project at HEAD, without anyone's uncommitted
    # files (lanes share one tree; another lane's half-done file can break the compile).
    # The native plug-ins are not in git: they come from the working tree either way.
    if [[ ${FFXU_UNITY_SOURCE:-tree} == head ]]; then
        head=$(mktemp -d "$scratch/unity-head.XXXXXXXX")
        git -C "$root" archive HEAD unity/FFXUnity | tar -x -C "$head"
        rsync -a --ignore-existing "$project/Assets/FFXU/Plugins/" "$head/unity/FFXUnity/Assets/FFXU/Plugins/"
        source="$head/unity/FFXUnity"
    fi
    rsync -a --delete \
        --exclude '/Library/' --exclude '/Temp/' --exclude '/Logs/' --exclude '/UserSettings/' \
        --exclude '/obj/' --exclude '*.csproj' --exclude '*.sln' --exclude '*.slnx' \
        "$source/" "$mirror/"
    [[ -n $head ]] && rm -rf "$head"
    printf 'Unity project is open elsewhere or a mirror was asked for: using %s\n' "$mirror" >&2
    project="$mirror"
}
run_method() {
    local log="$scratch/unity-$1.log" status=0
    # A unique log avoids stale compiler diagnostics and keeps concurrent callers
    # from deleting the previous invocation's log while waiting for the lock.
    log=$(mktemp "$log.XXXXXXXX")
    printf 'Unity Editor log: %s\n' "$log"
    editor run "$project" --log-file "$log" --no-tail -- -nographics "${jobs_args[@]}" \
        -executeMethod "FFXU.Editor.BuildChecks.$1" || status=$?
    grep -E 'FFXU (compile|build|generated|settings|graphics)|error CS[0-9]+' "$log" || true
    if grep -qE 'error CS[0-9]+' "$log"; then
        return 1
    fi
    if (( status != 0 )); then
        return "$status"
    fi
    if ! grep -qE "^FFXU $2" "$log"; then
        printf 'Unity exited without reporting completion; see %s\n' "$log" >&2
        return 1
    fi
}
# The quick check's lock: one dotnet build per checkout, with no machine-wide build or Unity slot. Editor commands
# take it too (after their heavy slots), so a dotnet build never races an editor over the same project files/Temp.
take_light_lock() {
    [[ ${FFXU_LIGHT_LOCKED:-} == 1 ]] && return 0
    mkdir -p "$scratch"
    exec 8>"$scratch/quickbuild.lock"
    if ! flock --exclusive --nonblock 8; then
        printf 'Waiting for the other quick build in this checkout (%s/.scratch/quickbuild.lock)...\n' "$scratch" >&2
        flock --exclusive 8
    fi
    FFXU_LIGHT_LOCKED=1
    trap unity_exit EXIT
}
drop_light_lock() {
    [[ ${FFXU_LIGHT_LOCKED:-} == 1 ]] || return 0
    flock --unlock 8 2>/dev/null || true
    exec 8>&-
    unset FFXU_LIGHT_LOCKED
}
unity_exit() {
    trap - EXIT
    drop_light_lock 2>/dev/null || true
    build_lock_exit 2>/dev/null || true
}
# A stamp for the generated .csproj files. It covers what can change Unity's generated project contents: the source
# file set, asmdef/asmref/rsp files, the package resolution and the project settings. Editing a .cs file does not make
# a csproj stale (the file is compiled in place); adding or removing one does. The stamp lives outside the Unity
# project, keyed by its path, so a mirror can be re-synced without losing it.
project_state_file() {
    printf '%s/project-state/%s.csproj.state\n' "$scratch" "$(printf '%s' "$project" | sha256sum | cut -c1-20)"
}
project_inputs_hash() {
    python3 -I - "$project" <<'PY'
import hashlib, pathlib, sys
root = pathlib.Path(sys.argv[1])
h = hashlib.sha256()
def add(label, path, contents):
    h.update(label.encode() + b"\0" + path.encode() + b"\0")
    if contents:
        h.update(pathlib.Path(path).read_bytes() if pathlib.Path(path).is_absolute() else (root / path).read_bytes())
        h.update(b"\0")
assets = root / "Assets"
files = []
if assets.is_dir():
    for p in assets.rglob("*"):
        if not p.is_file():
            continue
        rel = p.relative_to(root).as_posix()
        # Unity ignores dot-files and folders ending in ~.
        parts = p.relative_to(assets).parts
        if any(part.startswith(".") or part.endswith("~") for part in parts):
            continue
        if p.suffix in (".cs", ".asmdef", ".asmref") or p.name in ("csc.rsp", "mcs.rsp", "smcs.rsp"):
            files.append((rel, p))
for rel, p in sorted(files):
    add("source", rel, p.suffix != ".cs")
for rel in ("Packages/manifest.json", "Packages/packages-lock.json", "ProjectSettings/ProjectSettings.asset",
            "ProjectSettings/ProjectVersion.txt"):
    p = root / rel
    if p.is_file():
        add("project", rel, True)
    else:
        add("missing", rel, False)
print(h.hexdigest())
PY
}
project_artifacts_hash() {
    (cd -- "$project" && find . -maxdepth 1 -type f \( -name '*.csproj' -o -name '*.sln' \) -printf '%P\n' | LC_ALL=C sort | while read -r f; do sha256sum -- "$f"; done) | sha256sum | cut -c1-20
}
generated_projects_hash() {
    (cd -- "$project" && find . -maxdepth 1 -type f -name '*.csproj' -printf '%f\n' | LC_ALL=C sort) | sha256sum | cut -c1-20
}
project_asmdefs_covered() {
    python3 -I - "$project" <<'PY'
import json, pathlib, sys
root = pathlib.Path(sys.argv[1])
assets = root / "Assets"
missing = []
if assets.is_dir():
    for p in sorted(assets.rglob("*.asmdef")):
        parts = p.relative_to(assets).parts
        if any(part.startswith(".") or part.endswith("~") for part in parts):
            continue
        try:
            name = json.loads(p.read_text()).get("name") or p.stem
        except Exception as e:
            print(f"{p.relative_to(root)}: {e}")
            sys.exit(2)
        if not (root / (name + ".csproj")).is_file():
            missing.append(name)
if missing:
    print(", ".join(missing))
    sys.exit(1)
PY
}
write_csproj_state() {
    local inputs=${1:-} state tmp
    [[ -n $inputs ]] || inputs=$(project_inputs_hash)
    state=$(project_state_file)
    mkdir -p -- "$(dirname -- "$state")"
    tmp=$state.$$
    {
        printf 'project %s\n' "$project"
        printf 'inputs %s\n' "$inputs"
        printf 'projects %s\n' "$(generated_projects_hash)"
        printf 'artifacts %s\n' "$(project_artifacts_hash)"
    } > "$tmp" && mv -f -- "$tmp" "$state"
}
project_files_current() {
    project_stale_reason=""
    local state recorded_project="" recorded_inputs="" recorded_projects="" recorded_artifacts="" key value current
    state=$(project_state_file)
    if [[ ! -f $state ]]; then
        project_stale_reason="no project-file stamp (run tools/unity.sh csproj)"
        return 1
    fi
    while read -r key value; do
        case $key in
            project) recorded_project=$value ;;
            inputs) recorded_inputs=$value ;;
            projects) recorded_projects=$value ;;
            artifacts) recorded_artifacts=$value ;;
        esac
    done < "$state"
    if [[ $recorded_project != "$project" ]]; then
        project_stale_reason="the project-file stamp belongs to another folder"
        return 1
    fi
    if [[ ! -f $project/FFXU.Runtime.csproj || ! -f $project/FFXUnity.sln ]]; then
        project_stale_reason="generated solution/projects are missing"
        return 1
    fi
    current=$(generated_projects_hash)
    if [[ $current != "$recorded_projects" ]]; then
        project_stale_reason="the generated project file set changed"
        return 1
    fi
    if ! current=$(project_asmdefs_covered); then
        project_stale_reason="the generated projects do not cover every asmdef (${current:-unreadable asmdef})"
        return 1
    fi
    current=$(project_artifacts_hash)
    if [[ $current != "$recorded_artifacts" ]]; then
        project_stale_reason="a generated project file changed since csproj"
        return 1
    fi
    current=$(project_inputs_hash)
    if [[ $current != "$recorded_inputs" ]]; then
        project_stale_reason="source files, asmdefs, packages or project settings changed"
        return 1
    fi
    # The projects compile against Library/ScriptAssemblies, Library/PackageCache and the editor's own DLLs. A checkout
    # without them (a Library not imported or not seeded yet, another editor version) would fail with CS0006/CS0246:
    # a false compile error, not a reason to stop. Use the editor then.
    if ! current=$(project_references_present); then
        project_stale_reason="referenced assemblies are missing ($current); the editor imports them"
        return 1
    fi
    return 0
}
project_references_present() {
    python3 -I - "$project" <<'PY'
import pathlib, re, sys
root = pathlib.Path(sys.argv[1])
missing = []
for proj in sorted(root.glob("*.csproj")):
    for hint in re.findall(r"<HintPath>([^<]+)</HintPath>", proj.read_text(errors="replace")):
        path = pathlib.Path(hint.replace("\\", "/"))
        if not (path if path.is_absolute() else root / path).is_file():
            missing.append(hint)
if missing:
    print(f"{len(missing)}, e.g. {missing[0]}")
    sys.exit(1)
PY
}
# MSBuild decides what to recompile by file times, not contents. A source that changes but keeps an older time (the
# HEAD copy is untarred with commit times; rsync -a and cp -a keep the source's times) would be skipped and an old
# FFXU.*.dll would make "compile ok" a false pass (review of B105: a broken file with an older time passed). Record
# each input's hash after a dotnet build and give any file whose contents differ from that record the current time,
# so MSBuild sees it as changed. $1: "touch" (before a build) or "record" (after a successful one).
dotnet_inputs_sync() {
    python3 -I - "$1" "$project" "$scratch/project-state/$(printf '%s' "$project" | sha256sum | cut -c1-20).dotnet-inputs" <<'PY'
import hashlib, json, os, pathlib, sys
mode, root, record = sys.argv[1], pathlib.Path(sys.argv[2]), pathlib.Path(sys.argv[3])
files = [p for p in root.glob("*.csproj")] + [p for p in root.glob("*.sln")]
assets = root / "Assets"
if assets.is_dir():
    for p in assets.rglob("*"):
        if p.is_file() and (p.suffix in (".cs", ".rsp", ".asmdef", ".asmref")):
            files.append(p)
now = {p.relative_to(root).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest() for p in files}
if mode == "touch":
    try:
        old = json.loads(record.read_text())
    except Exception:
        old = {}
    for rel, digest in now.items():
        if old.get(rel) != digest:
            os.utime(root / rel)
else:
    record.parent.mkdir(parents=True, exist_ok=True)
    tmp = record.with_name(record.name + ".%d" % os.getpid())
    tmp.write_text(json.dumps(now))
    tmp.replace(record)
PY
}
dotnet_build_projects() {
    local start=$SECONDS count=0 status=0
    dotnet_inputs_sync touch
    if [[ -f $project/FFXUnity.sln ]]; then
        count=$(find "$project" -maxdepth 1 -type f -name '*.csproj' | wc -l)
        "$root/tools/capped.sh" nice -n 15 dotnet build "$project/FFXUnity.sln" --nologo --verbosity quiet \
            --disable-build-servers -maxcpucount:1 -p:LangVersion=9.0 || status=$?
    else
        local file
        for file in "$project"/*.csproj; do
            [[ -f $file ]] || continue
            count=$((count + 1))
            "$root/tools/capped.sh" nice -n 15 dotnet build "$file" --nologo --verbosity quiet \
                --disable-build-servers -maxcpucount:1 -p:LangVersion=9.0 || { status=$?; break; }
        done
    fi
    (( status == 0 )) || return "$status"
    dotnet_inputs_sync record
    printf 'FFXU compile ok (dotnet: %s projects, %ss)\n' "$count" "$((SECONDS - start))"
}
# 0 = compiled, 1 = a real compiler error (do not fall back), 75 = the quick path is unavailable/stale.
quick_check() {
    local log status
    if ! command -v dotnet >/dev/null; then
        project_stale_reason=".NET SDK not found"
        return 75
    fi
    if ! project_files_current; then return 75; fi
    printf 'Quick compile: dotnet over the generated project files (no build or Unity slot)\n'
    log=$(mktemp "$scratch/unity-quickcheck.XXXXXXXX.log")
    set -o pipefail
    dotnet_build_projects 2>&1 | tee "$log"
    status=${PIPESTATUS[0]}
    if (( status == 0 )); then return 0; fi
    if grep -qE 'error (CS|MSB)[0-9]+' "$log"; then
        printf 'Quick compile found compiler errors; see %s\n' "$log" >&2
        return 1
    fi
    project_stale_reason="dotnet could not run the generated projects"
    return 75
}
# Player builds: a full player is reused only when nothing changed since it was built (the full-input hash covers the
# source file set, asmdefs, packages, project settings and non-C# assets; the script hash the C# contents). Any change,
# C# included, takes the full Unity build: see try_scripts_only_build for why managed DLLs are not patched.
player_state_file() {
    printf '%s/player-builds/%s.state\n' "$scratch" "$(printf '%s' "${FFXU_PLAYER_DIR}/linux64" | sha256sum | cut -c1-20)"
}
source_cs_hash() {
    (cd -- "$project" && find Assets -type f -name '*.cs' -print0 2>/dev/null | LC_ALL=C sort -z | xargs -0 -r sha256sum) | sha256sum | cut -c1-40
}
player_full_inputs_hash() {
    {
        project_inputs_hash
        python3 -I - "$project" <<'PY'
import hashlib, pathlib, sys
root = pathlib.Path(sys.argv[1])
assets = root / "Assets"
h = hashlib.sha256()
# Every project setting changes the player (quality levels, graphics APIs, the scene list, tags and layers, input), not
# only ProjectSettings.asset; project_inputs_hash covers that one and the packages.
settings = root / "ProjectSettings"
if settings.is_dir():
    for p in sorted(settings.iterdir()):
        if p.is_file():
            h.update(b"settings\0" + p.name.encode() + b"\0" + p.read_bytes() + b"\0")
if assets.is_dir():
    for p in sorted(assets.rglob("*")):
        if not p.is_file() or p.suffix == ".cs":
            continue
        parts = p.relative_to(assets).parts
        if any(part.startswith(".") or part.endswith("~") for part in parts):
            continue
        rel = p.relative_to(root).as_posix()
        h.update(rel.encode() + b"\0")
        with p.open("rb") as f:
            for chunk in iter(lambda: f.read(1024 * 1024), b""):
                h.update(chunk)
        h.update(b"\0")
print(h.hexdigest())
PY
    } | sha256sum | cut -c1-40
}
standalone_backend() {
    awk '/^scriptingBackend:/{f=1; next} f && /^[^ ]/{exit} f && /Standalone:/{print $2; exit}' \
        "$project/ProjectSettings/ProjectSettings.asset" 2>/dev/null || printf '0\n'
}
write_player_build_state() {
    local full=$1 scripts=$2 state tmp
    state=$(player_state_file)
    mkdir -p -- "$(dirname -- "$state")"
    tmp=$state.$$
    {
        printf 'project %s\n' "$project"
        printf 'platform linux64\n'
        printf 'release %s\n' "${FFXU_RELEASE:-0}"
        printf 'backend %s\n' "$(standalone_backend)"
        printf 'ffxu-backend %s\n' "${FFXU_BACKEND:-mono}"
        printf 'full %s\n' "$full"
        printf 'scripts %s\n' "$scripts"
    } > "$tmp" && mv -f -- "$tmp" "$state"
}
# 0 = the player was updated (or already was current), 1 = a compiler error, 75 = use the full Unity build.
# The caller holds the quick lock and has synced the mirror when it uses one.
try_scripts_only_build() {
    local state recorded_project="" platform="" release="" backend="" ffxu_backend="" full="" scripts="" key value
    local current_full current_scripts
    scripts_only_reason=""
    if [[ ${FFXU_UNITY_SOURCE:-tree} == head ]]; then
        scripts_only_reason="a HEAD build is always made in full"
        return 75
    fi
    if [[ ${FFXU_RELEASE:-0} == 1 ]]; then
        scripts_only_reason="release-flavor defines need the full Unity build"
        return 75
    fi
    if [[ -n ${FFXU_BACKEND:-} && ${FFXU_BACKEND:-} != mono ]]; then
        scripts_only_reason="the $FFXU_BACKEND backend needs the full Unity build"
        return 75
    fi
    state=$(player_state_file)
    if [[ ! -f $state ]]; then
        scripts_only_reason="no earlier full player build is recorded"
        return 75
    fi
    while read -r key value; do
        case $key in
            project) recorded_project=$value ;;
            platform) platform=$value ;;
            release) release=$value ;;
            backend) backend=$value ;;
            ffxu-backend) ffxu_backend=$value ;;
            full) full=$value ;;
            scripts) scripts=$value ;;
        esac
    done < "$state"
    if [[ $recorded_project != "$project" || $platform != linux64 || $release != "${FFXU_RELEASE:-0}" ]]; then
        scripts_only_reason="the recorded player was made for another project, platform or build flavour"
        return 75
    fi
    # FFXU_BACKEND=il2cpp builds an IL2CPP player while ProjectSettings stays Mono (B78): a state from before this
    # field, or from an IL2CPP build, is not a Mono player.
    if [[ $(standalone_backend) != 0 || $backend != 0 || $ffxu_backend != mono ]]; then
        scripts_only_reason="only the Mono backend can be patched scripts-only"
        return 75
    fi
    if [[ ! -x ${FFXU_PLAYER_DIR}/linux64/FFXUnity.x86_64 || ! -d ${FFXU_PLAYER_DIR}/linux64/FFXUnity_Data/Managed ]]; then
        scripts_only_reason="the previous Linux player is incomplete"
        return 75
    fi
    if ! project_files_current; then
        scripts_only_reason="the generated project files are stale ($project_stale_reason)"
        return 75
    fi
    current_full=$(player_full_inputs_hash)
    if [[ $current_full != "$full" ]]; then
        scripts_only_reason="assets, asmdefs, packages or project settings changed"
        return 75
    fi
    current_scripts=$(source_cs_hash)
    if [[ $current_scripts == "$scripts" ]]; then
        printf 'FFXU build linux64: up to date (no C# change since the last player build)\n'
        return 0
    fi
    # Patching the player's managed DLLs from dotnet is off (review of B105, 2026-12-06). The generated projects are
    # the editor's: they define UNITY_EDITOR and reference UnityEditor.*, so the patched FFXU.Runtime.dll failed to
    # load in the player ("Could not load file or assembly 'UnityEditor.CoreModule'"; local-box selftest FAIL). Even
    # with the player's defines, Unity's player build post-processes FFXU.Runtime.dll (ILPostProcess changes it) and
    # regenerates RuntimeInitializeOnLoads.json and ScriptingAssemblies.json, which a DLL copy never updates. Until
    # a patch reproduces all of that and a patched player passes a self-test, any C# change takes the full build.
    scripts_only_reason="C# changed; patching managed DLLs is off (editor-define DLLs broke the player)"
    return 75
}

main() {
    local cmd=${1:-} mode filter_args results watchdog status stamp_key pre_csproj_inputs=""
    local build_mode pre_player_full pre_player_scripts
    local check_mode=${FFXU_UNITY_CHECK_MODE:-auto}
    [[ $check_mode =~ ^(auto|quick|editor)$ ]] || { printf 'FFXU_UNITY_CHECK_MODE: auto, quick or editor\n' >&2; exit 2; }
    mkdir -p "$scratch" "$shared/.scratch"
    export FFXU_PLAYER_DIR="${FFXU_PLAYER_DIR:-$root/.build/player}"
    # the .NET SDK for quickbuild: PATH, else ~/tools/dotnet-sdk-*
    if ! command -v dotnet >/dev/null; then
        for sdk in "$HOME"/tools/dotnet-sdk-1[0-9]; do
            [[ -x $sdk/dotnet ]] && { export PATH="$sdk:$PATH" DOTNET_ROOT="$sdk"; break; }
        done
    fi
    case $cmd in
        check)
            [[ $# == 1 ]] || usage
            if [[ $check_mode != editor ]]; then
                take_light_lock
                if use_mirror; then sync_mirror; fi
                status=0
                quick_check || status=$?
                if (( status == 0 )); then exit 0; fi
                if (( status != 75 )); then exit "$status"; fi
                if [[ $check_mode == quick ]]; then
                    printf 'Quick compile unavailable: %s (FFXU_UNITY_CHECK_MODE=quick)\n' "$project_stale_reason" >&2
                    exit 1
                fi
                printf 'Quick compile unavailable (%s): falling back to the Unity editor (build and Unity slots).\n' \
                    "$project_stale_reason" >&2
                drop_light_lock
            fi
            take_build_lock
            take_unity_lock
            take_light_lock
            if use_mirror; then sync_mirror; fi
            run_method CompileAll 'compile ok'
            ;;
        quickbuild)
            [[ $# == 1 ]] || usage
            command -v dotnet >/dev/null || { printf '.NET SDK is required on PATH.\n' >&2; exit 1; }
            take_light_lock
            # Bring the mirror's sources to this caller's tree (or HEAD) first: another lane's sync since this caller's
            # csproj would otherwise be what gets compiled (a false pass).
            if use_mirror; then sync_mirror; fi
            if ! project_files_current; then
                printf 'quickbuild: warning: %s; run tools/unity.sh csproj if it misses new files.\n' "$project_stale_reason" >&2
            fi
            dotnet_build_projects
            ;;
        csproj)
            [[ $# == 1 ]] || usage
            take_build_lock
            take_unity_lock
            take_light_lock
            if use_mirror; then
                sync_mirror
                # The mirror's ProjectSettings/Library may be re-saved by the editor. Stamp the source as synced,
                # not the editor's re-save: the next check syncs the same source back.
                pre_csproj_inputs=$(project_inputs_hash)
            fi
            run_method GenerateProjectFiles 'generated project files'
            write_csproj_state "$pre_csproj_inputs"
            ;;
        build)
            [[ $# -eq 2 || ( $2 == linux64 && $# -eq 3 && ( $3 == --scripts-only || $3 == --full ) ) ]] || usage
            export FFXU_RELEASE="${FFXU_RELEASE:-0}"
            case $2 in win64|linux64) ;; *) usage ;; esac
            build_mode=${FFXU_UNITY_BUILD_MODE:-auto}
            if (( $# == 3 )); then
                case $3 in --scripts-only) build_mode=scripts-only ;; --full) build_mode=full ;; esac
            fi
            [[ $build_mode =~ ^(auto|full|scripts-only)$ ]] || { printf 'FFXU_UNITY_BUILD_MODE: auto, full or scripts-only\n' >&2; exit 2; }
            if [[ $2 == win64 && $build_mode == scripts-only ]]; then
                printf 'scripts-only builds are for Linux Mono players only.\n' >&2; exit 2
            fi
            # A test player reuses the last full Linux player when only C# changed: no build slot, editor or Unity slot.
            if [[ $2 == linux64 && $build_mode != full ]]; then
                take_light_lock
                if use_mirror; then sync_mirror; fi
                status=0
                try_scripts_only_build || status=$?
                if (( status == 0 )); then exit 0; fi
                if (( status == 1 )); then exit 1; fi
                if [[ $build_mode == scripts-only ]]; then
                    printf 'Scripts-only build unavailable: %s (FFXU_UNITY_BUILD_MODE=scripts-only)\n' "$scripts_only_reason" >&2
                    exit 1
                fi
                printf 'Scripts-only build unavailable (%s): full Unity build.\n' "$scripts_only_reason" >&2
                drop_light_lock
            fi
            take_build_lock
            take_unity_lock
            take_light_lock
            if use_mirror; then sync_mirror; fi
            if [[ $2 == linux64 ]]; then
                pre_player_full=$(player_full_inputs_hash)
                pre_player_scripts=$(source_cs_hash)
            fi
            case $2 in
                win64) run_method BuildWindows64 'build win64: Succeeded' ;;
                linux64)
                    run_method BuildLinux64 'build linux64: Succeeded'
                    write_player_build_state "$pre_player_full" "$pre_player_scripts"
                    ;;
            esac
            ;;
        test)
            mode=${2:-EditMode}
            filter=${3:-}
            [[ $# -le 3 && ( $mode == EditMode || $mode == PlayMode ) ]] || usage
            take_build_lock
            take_unity_lock
            take_light_lock
            if use_mirror; then sync_mirror; fi
            # A passing EditMode run at HEAD leaves a stamp that a progress build may reuse. Its key is taken before the
            # sources are copied, and only when they are HEAD's: the committed project or a working tree without changes.
            stamp_key=""
            if [[ $mode == EditMode ]] \
                && { [[ ${FFXU_UNITY_SOURCE:-tree} == head ]] || [[ -z $(git -C "$root" status --porcelain -- unity/FFXUnity) ]]; }; then
                stamp_key=$(editmode_key)
            fi
            filter_args=()
            if [[ -n $filter ]]; then filter_args=(--filter "$filter"); stamp_key=""; fi
            results=$(mktemp --suffix=.xml "$scratch/unity-$mode.XXXXXXXX")
            printf '%s results: %s\n' "$mode" "$results"
            # Unity sometimes writes its results and then hangs in shutdown, holding the machine-wide lock (2026-12-04:
            # nine minutes, every lane queued behind it). Once the results file stops growing, give the editor
            # FFXU_UNITY_EXIT_GRACE seconds (default 120) to exit, then end it. Only the editor whose command line names
            # this run's results file.
            (
                grace=${FFXU_UNITY_EXIT_GRACE:-120} size=-1 still=0
                ours() {
                    local pid
                    for pid in $(pgrep -x Unity || true); do
                        tr '\0' '\n' < "/proc/$pid/cmdline" 2>/dev/null | grep -qxF -- "$results" && printf '%s ' "$pid"
                    done
                }
                while sleep 10; do
                    pids=$(ours)
                    now=$(stat -c %s -- "$results" 2>/dev/null || echo 0)
                    if [[ $now -gt 0 && $now == "$size" ]]; then still=$((still + 10)); else still=0; fi
                    size=$now
                    if [[ $now -eq 0 ]] || ! grep -q '</test-run>' -- "$results" 2>/dev/null; then
                        [[ -z $pids && $now -gt 0 ]] && break
                        continue
                    fi
                    [[ -z $pids ]] && break
                    if [[ $still -ge $grace ]]; then
                        printf 'tools/unity.sh: the editor wrote %s but has not exited after %ss; ending it (PID %s)\n' \
                            "$results" "$grace" "$pids" >&2
                        kill $pids 2>/dev/null || true; sleep 10
                        pids=$(ours)
                        [[ -n $pids ]] && kill -9 $pids 2>/dev/null || true
                        break
                    fi
                done
            ) &
            watchdog=$!
            status=0
            editor test "$project" --mode "$mode" "${filter_args[@]}" --output "$results" -- -nographics "${jobs_args[@]}" \
                || status=$?
            kill "$watchdog" 2>/dev/null || true
            wait "$watchdog" 2>/dev/null || true
            # A finished run whose editor had to be ended still has its results: judge by the file.
            if [[ $status -ne 0 ]] && grep -q '</test-run>' -- "$results" 2>/dev/null; then
                failed=$(grep -o '<test-run [^>]*' -- "$results" | grep -o 'failed="[0-9]*"' | grep -o '[0-9]*' || echo 1)
                [[ ${failed:-1} == 0 ]] && status=0
            fi
            if [[ $status == 0 && -n $stamp_key ]] && grep -q '</test-run>' -- "$results" 2>/dev/null; then
                counts=$(grep -o '<test-run [^>]*' -- "$results" | grep -oE '(total|passed|failed|skipped)="[0-9]+"' | tr '\n' ' ')
                # The same inputs after the run as before it: HEAD didn't move, the plug-in wasn't replaced and, for a
                # working-tree run, nothing under unity/FFXUnity changed meanwhile.
                if [[ $counts == *'failed="0"'* && $counts != *'total="0"'* && $(editmode_key) == "$stamp_key" ]] \
                    && { [[ ${FFXU_UNITY_SOURCE:-tree} == head ]] || [[ -z $(git -C "$root" status --porcelain -- unity/FFXUnity) ]]; }; then
                    mkdir -p "$proven"
                    printf '%s %s %s\n' "$(git -C "$root" rev-parse --short HEAD)" "$results" "$counts" > "$proven/editmode-$stamp_key"
                    printf 'EditMode passed at HEAD: stamp %s\n' "$proven/editmode-$stamp_key"
                fi
            fi
            exit "$status"
            ;;
        settings)
            [[ $# == 1 ]] || usage
            take_build_lock; take_unity_lock; take_light_lock
            if use_mirror; then sync_mirror; fi
            run_method PrintSettings 'settings:'
            ;;
        configure-splash)
            [[ $# == 1 ]] || usage
            take_build_lock; take_unity_lock; take_light_lock
            if use_mirror; then
                printf 'configure-splash edits settings: close the open editor first.\n' >&2
                exit 1
            fi
            run_method ConfigureSplash 'settings:'
            ;;
        open)
            [[ $# == 1 ]] || usage
            take_build_lock; take_unity_lock; take_light_lock
            if use_mirror; then sync_mirror; fi
            # --wait keeps the lock until the Editor process actually exits.
            editor open "$project" --batchmode --wait --args=-nographics
            ;;
        *) usage ;;
    esac
}
if [[ ${FFXU_UNITY_LIB_ONLY:-} == 1 ]]; then
    return 0 2>/dev/null || exit 0
fi
main "$@"
