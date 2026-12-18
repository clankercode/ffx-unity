#!/usr/bin/env bash
# Unit tests for tools/unity.sh's remote editor host (lane B556, FFXU_UNITY_HOST). The script is sourced in
# library mode with ssh/rsync stubbed and the lock functions replaced: no box, editor or real lock is touched.
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
mkdir -p "$tmp/scratch" "$tmp/shared"
export FFXU_UNITY_LIB_ONLY=1 FFXU_UNITY_HOST=test-box
# shellcheck source=tools/unity.sh
. "$repo/tools/unity.sh"
set -euo pipefail
scratch=$tmp/scratch
project="$repo/unity/FFXUnity"
export FFXU_PLAYER_DIR="$tmp/player"

events=$tmp/events
: > "$events"
remote_ssh() { printf 'ssh %s\n' "$*" >> "$events"; }
remote_lock_hold() { echo lock-hold >> "$events"; return 0; }
remote_lock_release() { echo lock-release >> "$events"; }
remote_sync() { echo "remote-sync $1 $2" >> "$events"; }
remote_fetch_player() { echo "fetch-player $1" >> "$events"; }
rsync() { printf 'rsync %s\n' "$*" >> "$events"; }
# The rsync stub for the log fetch seeds the local log with what the remote editor wrote.
rsync() {
    printf 'rsync %s\n' "$*" >> "$events"
    local a
    for a in "$@"; do case $a in *:*) ;; *) case $a in *unity-*.log*) printf 'FFXU compile ok\n' > "$a" ;; esac ;; esac; done
}
take_build_lock() { echo build-lock >> "$events"; }
take_unity_lock() { echo unity-lock >> "$events"; }
take_light_lock() { echo light-lock >> "$events"; }
drop_light_lock() { echo light-unlock >> "$events"; }
use_mirror() { return 1; }

# 1. The remote file set is exactly the mirror's: one shared list, used by both syncs.
grep -q 'mirror_excludes=' "$repo/tools/unity.sh"
grep -q 'rsync -a --delete "${mirror_excludes\[@\]}" "$source/" "$mirror/"' "$repo/tools/unity.sh"
grep -q 'rsync -a --delete "${mirror_excludes\[@\]}" "$src/" "$host:$dir/project/"' "$repo/tools/unity.sh"
for x in '/Library/' '/Temp/' '/Logs/' '/UserSettings/' '/obj/' '*.csproj' '*.sln' '*.slnx'; do
    grep -qF -- "'$x'" "$repo/tools/unity.sh" || { echo "missing mirror exclude: $x" >&2; exit 1; }
done
echo "remote rsync set = mirror rsync set: ok"

# 2. Unset = local: remote_host is empty without the variable, and run_method takes the local editor path.
( unset FFXU_UNITY_HOST; export FFXU_UNITY_LIB_ONLY=1; . "$repo/tools/unity.sh"; [[ -z $remote_host ]] ) || {
    echo 'FFXU_UNITY_HOST unset must leave remote_host empty' >&2; exit 1; }
echo 'unset FFXU_UNITY_HOST = local: ok'

# 3. The host lock: one editor at a time on the host, taken before the editor command, released after, by PID.
remote_ssh() { printf 'ssh %s\n' "$*" >> "$events"; }
remote_lock_hold() { echo lock-hold >> "$events"; return 0; }
remote_lock_release() { echo lock-release >> "$events"; }
log=$tmp/unity-CompileAll.log
remote_run_method CompileAll "$log" 'compile ok' || { echo 'remote_run_method failed on a success log' >&2; exit 1; }
grep -qxF "$(printf 'ssh test-box bash -s -- %s/project %s/scratch/unity-CompileAll.log %s/player CompileAll mono 0 %s' "$(remote_dir)" "$(remote_dir)" "$(remote_dir)" "-job-worker-count 2")" "$events" || {
    echo 'remote editor command args:' >&2; cat "$events" >&2; exit 1; }
# hold before the editor ssh, release after it: the lock spans the run
hold_line=$(grep -n '^lock-hold$' "$events" | head -1 | cut -d: -f1)
ssh_line=$(grep -n 'bash -s' "$events" | head -1 | cut -d: -f1)
rel_line=$(grep -n '^lock-release$' "$events" | head -1 | cut -d: -f1)
(( hold_line < ssh_line && ssh_line < rel_line )) || { echo 'lock must span the editor run' >&2; cat "$events" >&2; exit 1; }
echo 'remote lock spans the editor run: ok'

# 4. check on a remote host goes to the editor there (no local dotnet), under the local slots, and syncs first.
: > "$events"
remote_sync() { echo "remote-sync $1 $2" >> "$events"; }
run_method() { echo "editor:$1" >> "$events"; }
( main check ) > "$tmp/remote-check.out" 2>&1
grep -q 'remote-sync test-box ' "$events"
grep -qx 'editor:CompileAll' "$events"
grep -qx 'build-lock' "$events"
! grep -q 'Quick compile' "$tmp/remote-check.out"
echo 'remote check = sync + editor on the host: ok'

# 5. A remote build forces a full build (scripts-only/on-the-host patching is local-only) and fetches the player.
: > "$events"
remote_sync() { echo "remote-sync $1 $2" >> "$events"; }
remote_fetch_player() { echo "fetch-player $1" >> "$events"; }
run_method() { echo "editor:$1" >> "$events"; }
stamp_project_files() { :; }
project_inputs_hash() { echo deadbeef; }
player_full_inputs_hash() { echo deadbeef; }
source_cs_hash() { echo deadbeef; }
write_player_build_state() { echo "player-state $1 $2" >> "$events"; }
standalone_backend() { echo 0; }
( main build linux64 ) > "$tmp/remote-build.out" 2>&1
grep -q 'Remote build (test-box): scripts-only reuse is local-only' "$tmp/remote-build.out" || {
    echo 'remote build must say why it builds in full' >&2; cat "$tmp/remote-build.out" >&2; exit 1; }
grep -qx 'editor:BuildLinux64' "$events"
grep -q 'fetch-player test-box' "$events"
echo 'remote build = full editor build + player fetched home: ok'

# 6. IL2CPP on a remote host is refused (B556 scope), not silently built as Mono.
status=0
( FFXU_BACKEND=il2cpp main build linux64 ) > "$tmp/remote-il2cpp.out" 2>&1 || status=$?
[[ $status == 2 ]] || { echo "remote il2cpp must exit 2, got $status" >&2; cat "$tmp/remote-il2cpp.out" >&2; exit 1; }
grep -q 'not supported in lane B556' "$tmp/remote-il2cpp.out"
echo 'remote il2cpp refused: ok'

# 7. win64 on a remote host is out of B556 scope: refused before any lock or sync, not left on the host.
: > "$events"
status=0
( main build win64 ) > "$tmp/remote-win64.out" 2>&1 || status=$?
[[ $status == 2 ]] || { echo "remote win64 must exit 2, got $status" >&2; cat "$tmp/remote-win64.out" >&2; exit 1; }
grep -q 'build win64 on a remote editor host' "$tmp/remote-win64.out"
! grep -q 'remote-sync' "$events"
echo 'remote win64 refused: ok'

# 8. open / configure-splash have no remote form.
status=0
( main open ) > "$tmp/remote-open.out" 2>&1 || status=$?
[[ $status == 1 ]] && grep -q 'no remote form' "$tmp/remote-open.out" || {
    echo 'remote open must be refused' >&2; cat "$tmp/remote-open.out" >&2; exit 1; }
echo 'remote open refused: ok'

echo "unity remote test: PASS"
