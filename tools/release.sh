#!/usr/bin/env bash
# A progress build (Linux), replacing the per-build copies of .scratch/release-NNN.sh and publish-NNN.sh.
#
#   tools/release.sh [--dry-run] [--full] NNN SLUG   build and check this checkout's HEAD
#   tools/release.sh --publish [--dry-run] NNN SLUG  copy the checked build to the progress folder
#
# The build comes first, so that it can be played while the tests run:
#   1. native (Linux build and install; skipped when the installed plug-in is already these sources' build) and the
#      Linux player from HEAD (FFXU_UNITY_SOURCE=head), into .build/release-NNN/linux64;
#   2. an early copy, PROGRESS/preview-NNN-SLUG/ (linux64/, ffx.sh and a README that says it is not verified). Its path
#      is printed as "PLAYABLE NOW". It is no published build: nothing counts it as build NNN, and --publish removes it;
#   3. the tests, in buckets: clippy, EditMode core and cloth, the native tests, EditMode multiplayer;
#   4. the smoke checks on the test boxes through tools/xleft.sh.
# A bucket that already passed on the same file contents, in any checkout, is not run again (tools/test-buckets.py;
# docs/dev-tools.md, "Test buckets"). --full (or --no-cache) builds and runs everything whatever is proven. The player
# build and the smoke checks always run. A check fails when its player log has an exception or error repeated more than
# 10 times (tools/log-scan.py, lane B130), even if the self-test passed. Each step is logged in
# .scratch/release-NNN.log ("== HH:MM:SS step"), and a table of step times ends it. The commit goes to
# .scratch/release-NNN-commit, and a passing build leaves .scratch/release-NNN.ok, which --publish requires. Each smoke
# check's output and player log are kept in .scratch/release-NNN/.
#
# --publish writes PROGRESS/NNN-SLUG/ (PROGRESS: FFXU_PROGRESS_ROOT, default /data/progress/ffxu):
#   README.md   .scratch/release-NNN-README.md (the lead's text) with COMMIT, CHECKED_BLOCK (from
#               .scratch/release-NNN-checked.md) and CHECKS_OPEN (the open items of docs/lanes/OWNER-CHECKS.md at
#               the build's commit) filled in
#   CHANGES.md  .scratch/progress-CHANGES.md, its first "commit `COMMIT`" filled in (in place too)
#   ffx.sh      the newest previous build's launcher in PROGRESS (or FFXU_RELEASE_FFX_SH)
#   linux64/    the player, without *_BurstDebugInformation_DoNotShip and .scratch (unchanged files reflinked from
#               the newest previous build in PROGRESS when the filesystem supports FICLONE)
# and then removes the early copies of this and earlier numbers, except one that is being played.
#
# Environment: FFXU_RELEASE_BOX_DIR is the run folder on the boxes (default /data/shared/ffxu-runs/release-NNN).
#   FFXU_RELEASE_SKIP=name[,name] leaves checks out (an owner-accepted break for one build); logged and listed.
#   FFXU_MIN_AVAIL_MB, FFXU_UNITY_TEST_MEM_MAX, ...: the memory limits (tools/mem-guard.sh).
#   FFXU_UNITY_HOST (lane B556) runs the EditMode tests and the Linux player build on that editor host (x-left)
#     instead of here; the env var is passed through to tools/unity.sh, which does the rest. Native stays here.
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
FFXU_LOCK_COMMAND="$0 $*"
# shellcheck source=tools/shared.sh
. "$root/tools/shared.sh"
# shellcheck source=tools/mem-guard.sh
. "$root/tools/mem-guard.sh"
usage() { sed -n '2,/^set -/p' "$0" | sed '$d' | sed 's/^# \{0,1\}//' >&2; exit 2; }

mode=build dry=0 full=0
args=()
while [[ $# -gt 0 ]]; do
    case $1 in
        --publish) mode=publish ;;
        --dry-run) dry=1 ;;
        --full|--no-cache) full=1 ;;
        -h|--help) usage ;;
        --*) printf 'Unknown option: %s\n' "$1" >&2; usage ;;
        *) args+=("$1") ;;
    esac
    shift
done
[[ ${#args[@]} == 2 ]] || usage
n=${args[0]} slug=${args[1]#"${args[0]}"-}
[[ $n =~ ^[0-9]{3}$ ]] || { printf 'NNN is three digits (got %s)\n' "$n" >&2; exit 2; }
[[ $slug =~ ^[a-z0-9][a-z0-9-]*$ ]] || { printf 'SLUG is lower-case words joined by - (got %s)\n' "$slug" >&2; exit 2; }

cd "$root"
scratch=$root/.scratch
log=$scratch/release-$n.log
keep=$scratch/release-$n                      # each smoke check's output and player log
player=$root/.build/release-$n
box=${FFXU_RELEASE_BOX_DIR:-/data/shared/ffxu-runs/release-$n}
progress=$(realpath -m -- "${FFXU_PROGRESS_ROOT:-/data/progress/ffxu}")   # /proc names resolved paths, and find follows no link
dest=$progress/$n-$slug

# Published builds are PROGRESS/NNN-SLUG and nothing else: an early copy (preview-NNN-SLUG) sorts after them and has an
# ffx.sh and a linux64 too, so every search here names the three digits.
newest_published() {   # <f|d> <name>: that file or folder in the newest numbered build, leaving out this build's own
    find "$progress" -mindepth 2 -maxdepth 2 -type "$1" -name "$2" -path "$progress/[0-9][0-9][0-9]-*/*" \
        -not -path "$dest/*" 2>/dev/null | sort | tail -1 || true
}
launcher() { if [[ -n ${FFXU_RELEASE_FFX_SH:-} ]]; then printf '%s\n' "$FFXU_RELEASE_FFX_SH"; else newest_published f ffx.sh; fi; }
in_use() {   # <folder>: whether a running process has its program or its working folder in it
    local at dir
    dir=$(realpath -m -- "$1") || return 0   # not to be resolved: leave it alone
    # one find for all of them: a readlink each took 14 s here, and one readlink for all stops at the first it can't read
    while IFS= read -r at; do
        if [[ $at == "$dir" || $at == "$dir"/* ]]; then return 0; fi
    done < <(find /proc/[0-9]*/exe /proc/[0-9]*/cwd -maxdepth 0 -printf '%l\n' 2>/dev/null || true)
    return 1
}
# the early copies that publishing this build makes out of date: its own and those of earlier numbers
old_previews() {
    local d m
    for d in "$progress"/preview-[0-9][0-9][0-9]-*/; do
        [[ -d $d ]] || continue
        d=${d%/} m=${d##*/preview-}; m=${m%%-*}
        if (( 10#$m <= 10#$n )); then printf '%s\n' "$d"; fi
    done
    return 0
}

# A player folder without *_BurstDebugInformation_DoNotShip and .scratch; files that an earlier build has too are
# reflinked from it, the others from the source (copied where the filesystem has no reflinks).
copy_player() {   # <from> <to> <an earlier build's linux64, or empty>
    python3 -I - "$1" "$2" "$3" <<'PY'
import errno, fcntl, fnmatch, os, shutil, stat, sys

FICLONE = 0x40049409  # _IOW(0x94, 9, int) from <linux/fs.h>
FALLBACK_ERRNOS = {errno.EXDEV, errno.EOPNOTSUPP, errno.EINVAL, errno.EPERM, errno.ETXTBSY, errno.ENOSYS}
EXCLUDES = ('*_BurstDebugInformation_DoNotShip', '.scratch')
CHUNK = 1024 * 1024

src_root, dst_root, prev_root = sys.argv[1:4]

def excluded(name):
    return any(fnmatch.fnmatchcase(name, pat) for pat in EXCLUDES)

def same_bytes(p1, p2):
    with open(p1, 'rb') as f1, open(p2, 'rb') as f2:
        while True:
            b1 = f1.read(CHUNK)
            b2 = f2.read(CHUNK)
            if b1 != b2:
                return False
            if not b1:
                return True

def try_ficlone(from_path, dst_path):
    with open(from_path, 'rb') as sf, open(dst_path, 'wb') as df:
        try:
            fcntl.ioctl(df.fileno(), FICLONE, sf.fileno())
            return True
        except OSError as e:
            if e.errno not in FALLBACK_ERRNOS:
                raise
            return False

def publish_file(src_path, dst_path, prev_path, src_st):
    mode = stat.S_IMODE(src_st.st_mode)
    times = (src_st.st_atime_ns, src_st.st_mtime_ns)
    if prev_path:
        try:
            prev_st = os.lstat(prev_path)
        except FileNotFoundError:
            prev_st = None
        if prev_st and stat.S_ISREG(prev_st.st_mode) and prev_st.st_size == src_st.st_size and same_bytes(src_path, prev_path):
            if try_ficlone(prev_path, dst_path):
                os.chmod(dst_path, mode)
                os.utime(dst_path, ns=times)
                return 'prev', src_st.st_size
    if try_ficlone(src_path, dst_path):
        os.chmod(dst_path, mode)
        os.utime(dst_path, ns=times)
        return 'src', src_st.st_size
    with open(src_path, 'rb') as sf, open(dst_path, 'wb') as df:
        shutil.copyfileobj(sf, df, CHUNK)
    os.chmod(dst_path, mode)
    os.utime(dst_path, ns=times)
    return 'copy', src_st.st_size

counts = {'prev': 0, 'src': 0, 'copy': 0}
sizes = {'prev': 0, 'src': 0, 'copy': 0}
dir_meta = []

for dirpath, dirnames, filenames in os.walk(src_root, followlinks=False):
    rel_dir = os.path.relpath(dirpath, src_root)
    dst_dir = dst_root if rel_dir == '.' else os.path.join(dst_root, rel_dir)
    os.makedirs(dst_dir, exist_ok=True)
    src_dir_st = os.lstat(dirpath)
    dir_meta.append((dst_dir, stat.S_IMODE(src_dir_st.st_mode), src_dir_st.st_atime_ns, src_dir_st.st_mtime_ns))

    keep_dirs = []
    for d in dirnames:
        if excluded(d):
            continue
        sp = os.path.join(dirpath, d)
        dp = os.path.join(dst_dir, d)
        if os.path.islink(sp):
            os.symlink(os.readlink(sp), dp)
            continue
        keep_dirs.append(d)
    dirnames[:] = keep_dirs

    for fn in filenames:
        if excluded(fn):
            continue
        sp = os.path.join(dirpath, fn)
        dp = os.path.join(dst_dir, fn)
        st = os.lstat(sp)
        if stat.S_ISLNK(st.st_mode):
            os.symlink(os.readlink(sp), dp)
            continue
        if not stat.S_ISREG(st.st_mode):
            raise RuntimeError(f'publish: unsupported non-regular file in player: {sp}')
        pp = os.path.join(prev_root, fn) if (prev_root and rel_dir == '.') else (os.path.join(prev_root, rel_dir, fn) if prev_root else '')
        kind, sz = publish_file(sp, dp, pp, st)
        counts[kind] += 1
        sizes[kind] += sz

for dp, mode, atime_ns, mtime_ns in reversed(dir_meta):
    os.chmod(dp, mode)
    os.utime(dp, ns=(atime_ns, mtime_ns))

parts = []
if counts['prev']:
    prev_label = os.path.basename(os.path.dirname(prev_root))
    parts.append(f"{counts['prev']} reflinked from {prev_label} ({sizes['prev']/1048576:.1f} MiB)")
if counts['src']:
    parts.append(f"{counts['src']} reflinked from build ({sizes['src']/1048576:.1f} MiB)")
if counts['copy']:
    parts.append(f"{counts['copy']} copied ({sizes['copy']/1048576:.1f} MiB)")
print(f"linux64: {sum(counts.values())} files — {', '.join(parts) or 'empty'}")
PY
}

# ---------------------------------------------------------------------------------------------------------- publish
if [[ $mode == publish ]]; then
    commit=$(cat "$scratch/release-$n-commit" 2>/dev/null || true)
    ok=$(cat "$scratch/release-$n.ok" 2>/dev/null || true)
    ffx_sh=$(launcher)
    prev_linux64=$(newest_published d linux64)
    missing=()
    [[ -n $commit ]] || missing+=("$scratch/release-$n-commit (run the build first)")
    [[ -n $ok && $ok == "$commit" ]] || missing+=("$scratch/release-$n.ok for commit ${commit:-?} (the build didn't pass)")
    [[ -x $player/linux64/FFXUnity.x86_64 ]] || missing+=("$player/linux64/FFXUnity.x86_64")
    for f in "$scratch/release-$n-README.md" "$scratch/release-$n-checked.md" "$scratch/progress-CHANGES.md"; do
        [[ -f $f ]] || missing+=("$f")
    done
    [[ -n $ffx_sh && -f $ffx_sh ]] || missing+=("ffx.sh (no earlier build in $progress has one; set FFXU_RELEASE_FFX_SH)")
    [[ -e $dest ]] && missing+=("$dest must not exist yet")
    if [[ $dry == 1 ]]; then
        printf 'publish %s from commit %s\n  to      %s\n  player  %s/linux64 (no *DoNotShip, no .scratch)\n  reflink %s\n  ffx.sh  %s\n' \
            "$n-$slug" "${commit:-?}" "$dest" "$player" "${prev_linux64:-(none)}" "${ffx_sh:-?}"
        old_previews | sed 's/^/  remove  /'
        for m in "${missing[@]}"; do printf '  missing: %s\n' "$m"; done
        exit 0
    fi
    if [[ ${#missing[@]} -gt 0 ]]; then
        for m in "${missing[@]}"; do printf 'publish: missing %s\n' "$m" >&2; done
        exit 1
    fi
    # built in a hidden staging folder and renamed when complete: a failed publish leaves no half-made build behind
    final=$dest dest=$progress/.$n-$slug.partial
    rm -rf -- "$dest"; mkdir -p "$dest"
    copy_player "$player/linux64" "$dest/linux64" "$prev_linux64"
    cp --reflink=auto -- "$ffx_sh" "$dest/ffx.sh"
    python3 -I - "$n" "$commit" "$dest" "$scratch" <<'PY'
import pathlib, re, subprocess, sys
n, commit, dest, scratch = sys.argv[1:5]
scratch = pathlib.Path(scratch)
checks = subprocess.run(['git', 'show', commit + ':docs/lanes/OWNER-CHECKS.md'], capture_output=True, text=True, check=True).stdout
open_checks = len(re.findall(r'^\d+\. \*\*', checks.split('## Done')[0], re.M))
checked = (scratch / f'release-{n}-checked.md').read_text().rstrip()
readme = (scratch / f'release-{n}-README.md').read_text()
readme = readme.replace('CHECKED_BLOCK', checked).replace('COMMIT', commit).replace('CHECKS_OPEN', str(open_checks))  # block first: it may say COMMIT too
for word in ('COMMIT', 'CHECKED_BLOCK', 'CHECKS_OPEN'):
    assert word not in readme, f'README still has {word}'
pathlib.Path(dest, 'README.md').write_text(readme)
changes_file = scratch / 'progress-CHANGES.md'
changes = changes_file.read_text().replace('commit `COMMIT`', f'commit `{commit}`', 1)
assert 'COMMIT' not in changes, 'CHANGES.md still has COMMIT'
changes_file.write_text(changes)
pathlib.Path(dest, 'CHANGES.md').write_text(changes)
print(f'README: {open_checks} owner checks open')
PY
    if (cd "$dest" && find . \( -name '*DoNotShip*' -o -path '*/.scratch*' \) -print -quit) | grep -q .; then
        printf 'publish: %s has DoNotShip or .scratch files\n' "$dest" >&2; exit 1
    fi
    mv -T -- "$dest" "$final"
    while IFS= read -r d; do
        [[ -n $d ]] || continue
        if in_use "$d"; then
            printf 'publish: %s is being played: kept (the next publish removes it)\n' "$d"
        else
            rm -rf -- "$d"; printf 'publish: removed the early copy %s\n' "$d"
        fi
    done <<< "$(old_previews)"
    ls -la "$final"; du -sh "$final"
    exit 0
fi

# ------------------------------------------------------------------------------------------------------------ build
commit=$(git rev-parse --short HEAD) pinned=$(git rev-parse HEAD)
# The release is HEAD's: a landing during it (HEAD moves) stops it rather than ship a mix (the lead's 042 same_head).
same_head() { [[ $(git rev-parse HEAD) == "$pinned" ]] || fail "HEAD moved during the release (from $commit to $(git rev-parse --short HEAD); a landing?): run it again"; }
# tools/native.sh builds the working tree, while the native key is HEAD's: an uncommitted change to the native inputs
# (or the ffx-rust submodule on another commit) would build and stamp a plug-in that isn't HEAD's.
native_dirty() { git status --porcelain --ignore-submodules=dirty -- native docs/upstream upstream/ffx-rust tools/native.sh tools/ffx-rust-source.sh; }
# the smoke checks, run at once: name, host, the player's arguments
checks=(
    # x-left takes three hidden runs at once, x-boss two: the release sends four there (the fourth waits for a slot)
    # and two here
    "cameras|x-left|--selftest-ops-cameras=quick --devsave=7 --assume-focus"
    "smoke|x-left|--selftest-devsave --devsave=7 --assume-focus"
    "overdrive|x-left|--selftest-overdrive --battle=6,0,0 --devsave=7 --language=en --assume-focus"
    "walk|x-boss|--selftest-resume-control --devsave=7 --assume-focus"
    # lane B123: the Esc menu's cold and warm open (~20 s); the gate, 6 ms of the menu's own share of the open, is wider
    # than x-left's 1 ms for x-boss's hidden runs; a big layer moved at the open (the B123 regression) cost 14-33 ms there.
    # Retried once on failure, and report-only if both tries fail only the timing gate while x-boss is busy/held; on a
    # quiet box the gate is confirmed once on x-left --exclusive (menu_open_verdict, lane B493) and a pass is a flake.
    "menu-open|x-boss|--selftest-pc-menu-bench --devsave=7 --language=en --assume-focus --pc-menu-gate-ms=6"
    # lane B490/B500: the late-save check on developer save 108 (all eighteen characters' stats; the boot rebuild).
    # x-left: it is sixth to launch (4 s apart, so t=20), when all three x-left slots are taken. The smoke check's slot
    # frees first (16-19 s after its own start at t=4: release-228 and 229); on x-boss the first free slot is the walk's
    # (t=32-33). It took 22 s on x-boss headless --fresh (release-checks-2; not timed on x-left), so it ends near
    # t=45, about where menu-open ends on x-boss (release-229: 33 s from t=16). A slot wait is tmc's own and doesn't
    # count against --timeout (tm-ci-lease docs/lease-service-ops.md).
    "save-editor|x-left|--selftest-save-editor-attributes --devsave=108 --mods --language=en --assume-focus"
)
# FFXU_RELEASE_BOX=x-boss (or x-left) runs every check on that one box, e.g. when the other box's run slots are all
# taken by lane runs (the owner, 2026-12-08: building and checking on x-boss is fine). xleft.sh queues them there.
if [[ -n ${FFXU_RELEASE_BOX:-} ]]; then
    for i in "${!checks[@]}"; do
        IFS='|' read -r c_name _ c_args <<< "${checks[$i]}"
        checks[$i]="$c_name|$FFXU_RELEASE_BOX|$c_args"
    done
fi
# FFXU_RELEASE_SKIP=name[,name] leaves those checks out, when the owner accepts a known break for one build (the owner,
# 2026-12-14: the \ double tap may be broken for a build). Each skipped name is logged; an unknown name stops the build.
skipped=()
if [[ -n ${FFXU_RELEASE_SKIP:-} ]]; then
    IFS=',' read -r -a skip_names <<< "$FFXU_RELEASE_SKIP"
    for s in "${skip_names[@]}"; do
        found=0 kept=()
        for c in "${checks[@]}"; do
            if [[ ${c%%|*} == "$s" ]]; then found=1; else kept+=("$c"); fi
        done
        [[ $found == 1 ]] || { printf 'FFXU_RELEASE_SKIP: no check named %s\n' "$s" >&2; exit 2; }
        checks=("${kept[@]}") skipped+=("$s")
    done
fi

# What is proven already, by content (tools/test-buckets.py): a bucket that passed on HEAD's contents is not run again.
buckets_where=()   # an editor on another host is given none of this machine's variables (FFX_GAME_DIR): keys of its own
if [[ -n ${FFXU_UNITY_HOST:-} ]]; then buckets_where=(--remote); fi
buckets() {
    python3 -I tools/test-buckets.py --proven "$proven" --project head --above head --plugin-as-built "${buckets_where[@]}" "$@"
}
native_run=() editmode_run=() plan=()
read_plan() {   # <suite>: fills ${suite}_run and adds to the plan's lines
    local out name state text
    local -n run=$1_run
    out=$(buckets status "$1") || { printf 'release: tools/test-buckets.py could not read the %s buckets\n' "$1" >&2; exit 1; }
    while read -r name state text; do
        if [[ $full == 1 ]]; then state=run text="--full"; fi
        if [[ $state == run ]]; then run+=("$name"); fi
        plan+=("$(printf '%-6s %-28s %s' "$state" "$1 $name" "$text")")
    done <<< "$out"
}
read_plan native
read_plan editmode
plugin_plan=build why_plugin="the installed plug-in isn't a recorded build of these sources"
if [[ $full == 1 ]]; then
    why_plugin="--full"
elif buckets plugin-current; then
    plugin_plan=skip why_plugin="the installed plug-in is these sources' build"
fi
has() { local w=$1 x; shift; for x in "$@"; do if [[ $x == "$w" ]]; then return 0; fi; done; return 1; }

# a native build or test uses the working tree: it must be HEAD's (a skip reuses what the stamps name, whatever the tree holds)
dirty=$(native_dirty)
if [[ -n $dirty && ( $plugin_plan != skip || ${#native_run[@]} -gt 0 ) ]]; then
    printf 'release: native would be built or tested, but its inputs differ from HEAD (commit or revert them first):\n%s\n' "$dirty" >&2
    [[ $dry == 1 ]] || exit 1
fi
if [[ $dry == 1 ]]; then
    printf 'release %s-%s from %s (HEAD %s)\n' "$n" "$slug" "$root" "$commit"
    printf '  native:   %s (%s)\n' "$plugin_plan" "$why_plugin"
    printf '  player:   %s/linux64 (FFXU_UNITY_SOURCE=head)\n' "$player"
    printf '  early copy, playable before the tests: %s/preview-%s-%s\n' "$progress" "$n" "$slug"
    printf '  then the tests:\n'
    printf '    %s\n' "${plan[@]}"
    [[ -n ${FFXU_UNITY_HOST:-} ]] && printf '  editor:   remote host %s (FFXU_UNITY_HOST; EditMode and linux64 there, player fetched home)\n' "$FFXU_UNITY_HOST"
    for c in "${checks[@]}"; do
        IFS='|' read -r name host pargs <<<"$c"
        printf '  check %-9s on %-6s: %s\n' "$name" "$host" "$pargs"
    done
    [[ ${#skipped[@]} == 0 ]] || printf '  skipped:  %s (FFXU_RELEASE_SKIP)\n' "${skipped[*]}"
    printf '  box folder: %s\n  log: %s\n' "$box" "$log"
    exit 0
fi

mkdir -p "$scratch" "$keep"
: > "$log"
rm -f -- "$scratch/release-$n.ok"
printf '%s\n' "$commit" > "$scratch/release-$n-commit"
step() { printf '== %s %s\n' "$(date +%H:%M:%S)" "$*" | tee -a "$log"; }
times=() t0=0 tname="" start=$(date +%s)
begin() { tname="$*" t0=$(date +%s); step "$@"; }
end() { local s=$(( $(date +%s) - t0 )); times+=("$(printf '%-22s %2d:%02d' "$tname" $((s / 60)) $((s % 60)))"); }
summary() {
    local s=$(( $(date +%s) - start ))
    times+=("$(printf '%-22s %2d:%02d' total $((s / 60)) $((s % 60)))")
    printf '== step times\n' | tee -a "$log"
    printf '   %s\n' "${times[@]}" | tee -a "$log"
}
fail() { step "FAIL $*"; preview_note "FAILED: $*"; summary; exit 1; }
# the machine is shared: each heavy step waits for free memory (tools/mem-guard.sh), and says so here as well as in the log
waitmem() { mem_wait "$tname" 2>&1 | tee -a "$log"; }

# The early copy. It never stands in the release's way: where it can't be made, the release says so and goes on.
preview="" preview_open=0
preview_note() {   # <what is known of this build>
    [[ -n $preview && -d $preview ]] || return 0
    preview_open=0
    {
        printf '# Preview of build %s (%s): NOT a published build\n\n' "$n" "$slug"
        printf 'Commit %s. Start it from this folder: ./ffx.sh\n\nState at %s: %s\n' "$commit" "$(date '+%F %H:%M')" "$1"
        printf '\nThe checked build will be %s. Publishing it removes this folder.\n' "$dest"
    } > "$preview/README.md" || true
}
make_preview() {
    local name=preview-$n-$slug part k=1 ffx_sh start=./linux64/FFXUnity.x86_64
    part=$progress/.$name.partial preview=$progress/$name
    # an earlier try's copy is replaced, unless it is being played: then this one gets a name of its own
    while [[ -e $preview ]] && in_use "$preview"; do k=$((k + 1)); preview=$progress/$name-$k; done
    ffx_sh=$(launcher)
    if [[ -d $progress ]] && rm -rf -- "$part" && mkdir -- "$part" \
        && copy_player "$player/linux64" "$part/linux64" "$(newest_published d linux64)" \
        && { [[ ! -f $ffx_sh ]] || cp --reflink=auto -- "$ffx_sh" "$part/ffx.sh"; } \
        && rm -rf -- "$preview" && mv -T -- "$part" "$preview"; then
        preview_note 'the automated tests and the live checks are still running.'
        preview_open=1
        if [[ -f $preview/ffx.sh ]]; then start=./ffx.sh; fi
        step "PLAYABLE NOW: cd $preview && $start   (not verified yet: the tests and checks run from here on)"
    else
        rm -rf -- "$part" 2>/dev/null || true
        preview=""
        step "PLAYABLE NOW: $player/linux64/FFXUnity.x86_64   (no early copy could be made in $progress; not verified yet)"
    fi
    step "  While EditMode tests run, playing on the default data folder can fail RealDataIsolation: set FFXU_DATA_DIR to a scratch folder"
}
release_exit() {
    if (( preview_open )); then preview_note 'the release was stopped before its tests and checks ended.'; fi
    build_lock_exit
    rm -f -- "$pidfile"
}
export CARGO_BUILD_JOBS=4

# .scratch/release-NNN.pid marks a running build for the land batch (.scratch/land-batch.sh waits while one is live):
# landing mid-build moves HEAD and fails the release (273). Written here, removed on any exit.
pidfile=$scratch/release-$n.pid
printf '%s\n' "$$" > "$pidfile"
# The build lock once for every build step (the nested tools inherit it), first in line (tools/shared.sh); given back
# before the smoke checks, which don't build. A release that ends early drops its place in line too.
trap release_exit EXIT
begin build lock
take_build_lock --priority 2>> "$log"; end   # not in a pipe: the lock (fd 8) and its export stay in this shell
step "native plug-in: $plugin_plan: $why_plugin"
if [[ $plugin_plan != skip ]]; then
    begin native build; waitmem
    tools/native.sh build linux >> "$log" 2>&1 || fail native build
    tools/native.sh install-unity linux >> "$log" 2>&1 || fail native install; end
    [[ -z $(native_dirty) ]] || fail "the native inputs changed during the build"
    buckets plugin-current || fail "native.sh recorded no build of these sources (is FFX_RUST_DIR set? see $log)"
fi
same_head
export FFXU_UNITY_SOURCE=head FFXU_PLAYER_DIR=$player
# Lane B556: FFXU_UNITY_HOST is inherited by the tools/unity.sh calls below (the Linux player and EditMode run
# on that host; the player is fetched back into $player). Say so in the plan and the log, and when the host is
# x-left the fetched player is already there for the smoke syncs.
if [[ -n ${FFXU_UNITY_HOST:-} ]]; then
    step "remote editor host: $FFXU_UNITY_HOST (EditMode and linux64 there; native stays here)"
fi
begin unity linux64; waitmem
if ! tools/unity.sh build linux64 >> "$log" 2>&1; then
    # Unity's build tool sometimes fails once (2026-12-04)
    step "unity linux64 failed once; retrying"; sleep "${FFXU_RELEASE_RETRY_WAIT:-20}"
    tools/unity.sh build linux64 >> "$log" 2>&1 || fail unity linux64
fi; end
same_head
begin early copy; make_preview; end

# The tests. A flaky test never blocks a progress build (the owner, 2026-12-16): up to 5 failed tests are run again, only
# those, once; a rerun that passes is logged as a flake and the release goes on. Such a bucket gets no stamp: its run
# did fail, so the next release runs it again.
flake() {   # <which run> <test names...>
    local which=$1 name
    shift
    mkdir -p "$keep"
    for name in "$@"; do
        printf '%s %s flake (failed in the full run, passed alone): %s\n' "$(date -Is)" "$which" "$name" >> "$keep/flakes.txt"
    done
    step "$which: rerun passed; flake logged in $keep/flakes.txt"
}
# What failed in a native test run's output: "test NAME" for each failed test, "whole WHAT" for each failure that no test
# accounts for (a program that crashed or named none, the doc tests). With --no-fail-fast the other programs run on, so the
# names that one program gives say nothing about another.
native_failures() {   # <output>
    awk '{ gsub(/\033\[[0-9;]*[A-Za-z]/, "") }
        /^ +(Running|Doc-tests) / { listing = named = 0 }
        /^failures:$/ { listing = 1; next }
        /^test result:/ { listing = 0 }
        listing && /^    [A-Za-z_][A-Za-z0-9_:]*$/ { print "test", $1; named++ }
        /^error: test program ended with exit status / { sub(/^error: test program /, ""); print "whole", $0; said++; named++ }
        /^error: test failed, to rerun pass / {
            said++
            if (!named) { sub(/^error: test failed, to rerun pass /, ""); print "whole", $0 }
            listing = named = 0
        }
        /^error: (doctest failed|the doc tests failed)/ { print "whole the doc tests"; said++ }
        END { if (!said) print "whole a run that names no failed program" }' "$1" | sort -u
}
native_tests() {   # <buckets...>
    local out line name what rc
    local -a lines args failed whole
    mapfile -t lines < <(buckets native-args "$@")
    (( ${#lines[@]} > 0 )) || fail "native test (no arguments for $*)"
    for line in "${lines[@]}"; do
        read -r -a args <<< "$line"
        out=$(mktemp "${TMPDIR:-/tmp}/ffxu-native-test.XXXXXX")
        rc=0; tools/native.sh test linux "${args[@]}" > "$out" 2>&1 || rc=$?
        cat "$out" >> "$log"
        if (( rc == 0 )); then rm -f -- "$out"; continue; fi
        failed=() whole=()
        while read -r what name; do
            if [[ $what == test ]]; then failed+=("$name"); else whole+=("$name"); fi
        done < <(native_failures "$out")
        if grep -qE '^FAIL: (native-test reached its memory limit|the kernel ended)' "$out"; then whole+=("out of memory"); fi
        # 101 is "tests failed". With any other status the run itself was ended (137: its whole scope was killed), and the
        # programs after that never ran: an earlier program's flake must not stand for them
        (( rc == 101 )) || whole+=("the run ended with exit status $rc")
        rm -f -- "$out"
        # none of these is ever a flake: there is no test to run again alone
        (( ${#whole[@]} == 0 )) || fail "native test (no failed test accounts for: $(printf '%s; ' "${whole[@]}" | sed 's/; $//'))"
        (( ${#failed[@]} >= 1 && ${#failed[@]} <= 5 )) || fail native test
        step "native test: ${#failed[@]} failed (${failed[*]}); rerunning each alone once"
        for name in "${failed[@]}"; do
            tools/native.sh test linux "$name" -- --exact >> "$log" 2>&1 || fail "native test (failed again on rerun: $name)"
        done
        flake native "${failed[@]}"
    done
}
editmode_tests() {   # <bucket>: an editor of its own, so its memory is given back before the next bucket
    local filter xml names rc=0
    local -a failed=()
    filter=$(buckets filter "$1")
    tools/unity.sh test EditMode "$filter" >> "$log" 2>&1 || rc=$?
    if (( rc == 0 )); then return 0; fi
    (( rc != 137 )) || fail "unity EditMode $1 (cut into from outside: out of memory?)"
    xml=$(grep -a -oE 'EditMode results: [^ ]+\.xml' "$log" | tail -1 | cut -d' ' -f3)
    [[ -n $xml && -f $xml ]] || fail "unity EditMode $1"
    # a fixture that failed by itself (the run changed the real data folder) has no test to run again: never a flake
    names=$(buckets failed-tests "$xml" 2>> "$log") \
        || fail "unity EditMode $1 ($(tail -n 1 "$log" | sed 's/^FAIL: //' | cut -c1-400))"
    if [[ -n $names ]]; then mapfile -t failed <<< "$names"; fi
    (( ${#failed[@]} >= 1 && ${#failed[@]} <= 5 )) || fail "unity EditMode $1"
    filter=$(printf '%s\n' "${failed[@]}" | sed 's/[][\.*^$()+?{}|]/\\&/g; s/^/^/; s/$/$/' | paste -sd'|')
    step "EditMode $1: ${#failed[@]} failed (${failed[*]}); rerunning only those once"
    tools/unity.sh test EditMode "$filter" >> "$log" 2>&1 || fail "unity EditMode $1 (failed again on rerun)"
    flake "EditMode $1" "${failed[@]}"
}
for line in "${plan[@]}"; do step "tests: $line"; done
if has clippy "${native_run[@]}"; then
    begin native clippy; waitmem
    tools/native.sh clippy >> "$log" 2>&1 || fail native clippy; end
fi
# quick buckets first: a break shows early
for bucket in core cloth native multiplayer; do
    if [[ $bucket == native ]]; then
        programs=()
        for b in "${native_run[@]}"; do if [[ $b != clippy ]]; then programs+=("$b"); fi; done
        (( ${#programs[@]} > 0 )) || continue
        begin native test; waitmem; native_tests "${programs[@]}"; end
    else
        has "$bucket" "${editmode_run[@]}" || continue
        begin "EditMode $bucket"; waitmem; editmode_tests "$bucket"; end
    fi
    same_head
done
if [[ $plugin_plan != skip || ${#native_run[@]} -gt 0 ]]; then
    [[ -z $(native_dirty) ]] || fail "the native inputs changed during the tests"
fi
buckets plugin-current || fail "the installed plug-in is no longer this release's"
same_head   # the player was built from the HEAD that native and EditMode were proven for

export FFXU_XLEFT_DIR=$box
drop_build_lock
# the boxes the checks use, synced at once
hosts=()
for c in "${checks[@]}"; do
    IFS='|' read -r _ host _ <<<"$c"
    [[ " ${hosts[*]} " == *" $host "* ]] || hosts+=("$host")
done
begin "sync ${hosts[*]}"
sync_pids=()
for host in "${hosts[@]}"; do
    tools/xleft.sh --host "$host" sync "$player/linux64" > "$keep/sync-$host.out" 2>&1 & sync_pids+=($!)
done
sync_failed=()
for i in "${!hosts[@]}"; do wait "${sync_pids[i]}" || sync_failed+=("${hosts[i]}"); done
cat -- "$keep"/sync-*.out >> "$log"
[[ ${#sync_failed[@]} == 0 ]] || fail "sync ${sync_failed[*]}"; end
# One check: its output and player log in $keep, its result lines in the release log, its time in $keep/NAME.secs.
# Each check writes the release log once, when it ends, so the lines of checks running at once don't interleave.
xboss_busy() {
    local mpq=${FFXU_MP_QUEUE_FILE:-/data/ff33-wt/notes/mp-common/queue-when-24-25-free.md} # as xboss-hold.sh
    if [[ -r $mpq ]] && grep -E '^- [0-9]{1,2}:[0-9]{2} [A-Za-z0-9_-]+ (HOLDS|RELEASED) ' "$mpq" | tail -1 | grep -q ' HOLDS '; then
        echo "ffx-multiplayer holds x-boss"
        return 0
    fi
    local load
    load=$(awk '{print $1}' /proc/loadavg 2>/dev/null || echo 0)
    if awk -v l="$load" 'BEGIN { exit !(l + 0 >= 16) }'; then
        echo "x-boss 1m load $load >= 16"
        return 0
    fi
    return 1
}
# the result lines of a run for a check's summary: those of its player log and of its xleft output, each cut and capped
# (|| true: no match, or head closing the pipe, must not end the check under set -e)
check_result_lines() {   # <player log> <xleft output>
    grep -a -h -E '^ffx selftest(: | ops-cameras(-quick)?: FAIL)|^ffx selftest [A-Za-z0-9_-]+: (PASS|FAIL)([^A-Za-z0-9_]|$)|^ffx pc-menu (pause_edge|open_cold|open_warm)|GPU during|Waiting|tmc was busy|launch is in progress' \
        "$@" 2>/dev/null | cut -c1-400 | head -20 || true
}
# a run's verdict line: the standard `ffx selftest: PASS|FAIL (...)` or a named one, `ffx selftest NAME: PASS|FAIL (...)`
# (SaveEditorAttributesSelfTest logs the named form; lane B500). The verdict word stands alone, as the player's own rule
# has it (MovieView.IsFailVerdict): the next character is no letter, digit or underscore. A detail line that only begins
# with one (`...: PASSING 3 of 9 steps`, `...: FAILED at step 3`) is none (review of B500).
check_has_verdict() {   # <player log> <PASS|FAIL>
    grep -a -q -E "^ffx selftest(: | [A-Za-z0-9_-]+: )$2([^A-Za-z0-9_]|$)" "${1:-/dev/null}" 2>/dev/null
}
# A check's final state (lane B500), in one place: $keep/NAME.state holds "STATE|short reason" (PASS|, FAIL| or
# WARN|why). run_check writes it once the check's verdict (menu_open_verdict or a later one) is in; the summary's
# verdict line (check_summary_verdict) and the end table (check_table_result / print_check_table) both read it, so
# the table can never show a FAIL for a check a verdict turned into a WARN.
set_check_state() {   # <name> <PASS|WARN|FAIL> [short reason]
    printf '%s|%s\n' "$2" "${3:-}" > "$keep/$1.state"
}
check_state() {   # <name>: prints "STATE|reason" (a check with no state is a failure, never a silent pass)
    cat -- "$keep/$1.state" 2>/dev/null || printf 'FAIL|no state recorded\n'
}
# the summary's verdict line: only a verdict that left a short reason writes one (menu_open_verdict's WARN, or its
# FAIL); a plain pass or a check's own failure already has its result lines in the summary
check_summary_verdict() {   # <name>
    local name=$1 state reason
    IFS='|' read -r state reason <<< "$(check_state "$name")"
    case $state in
        WARN) printf -- '-- %s: WARN (%s)\n' "$name" "$reason" ;;
        FAIL) [[ -z $reason ]] || printf -- '-- %s: FAIL (%s): the release fails\n' "$name" "$reason" ;;
    esac
}
# the end table's result text for one check, read from its final state: a WARN shows the WARN and its short reason
# (never the player log's FAIL line); a FAIL its verdict's reason or the player's FAIL line; a PASS its result line
check_table_result() {   # <name>
    local name=$1 state reason line
    IFS='|' read -r state reason <<< "$(check_state "$name")"
    case $state in
        WARN) printf 'WARN (%s)\n' "$reason" ;;
        FAIL)
            if [[ -n $reason ]]; then
                printf 'FAIL (%s)\n' "$reason"
            else
                line=$(grep -a -m1 -h -E '^ffx selftest(: | [A-Za-z0-9_-]+: )FAIL([^A-Za-z0-9_]|$)' "$keep/$name.log" 2>/dev/null | cut -c1-160 || true)
                printf '%s\n' "${line:-FAIL (no result line)}"
            fi ;;
        *)
            line=$(grep -a -m1 -h -E '^ffx selftest(: | [A-Za-z0-9_-]+: (PASS|FAIL)([^A-Za-z0-9_]|$))' "$keep/$name.log" 2>/dev/null | cut -c1-160 || true)
            printf '%s\n' "${line:-no result line}" ;;
    esac
}
# menu-open failed its tries (lane B493): report-only, or a failed release. run_check calls it once its own summary
# lines are written. It appends its detail lines to the check's summary (<run folder>/menu-open.summary), sets the
# check's final state (set_check_state; the summary's verdict line and the end table read it, lane B500), logs a
# passing confirm in <run folder>/flakes.txt, and returns 0 when the release may go on, 1 to keep menu-open's failure.
#  - anything but the open timing gate in the last try's FAIL line (a crash, a timeout, an idle heap/GC/UI gate): never
#    excused;
#  - only that gate while x-boss is busy, or was held by ffx-multiplayer or waiting: report-only, as before, and the
#    lead confirms by hand;
#  - only that gate on a quiet, unheld x-boss (build 227: 6.37 ms on both tries while lanes' live runs loaded the box,
#    then 3.71 ms alone; the owner, 2026-12-16: flaky tests never block a progress build): the same bench once more on
#    x-left, alone on its GPU, on the player this release synced there. It passes as any check's run must (exit 0, a
#    PASS line, no FAIL line, no repeated exception in its log, lane B130), and then it is a flake: one WARN line, one
#    flakes.txt line, and the release goes on. A FAIL, a crash or a timeout there fails the release, and the summary
#    says which. Its output and log are kept as menu-open.confirm.out and menu-open.confirm.log.
# Safe under set -e either way: run_check calls it in a && list, where set -e is off inside it.
menu_open_verdict() {   # <host> <player log> <xleft output> <run folder> <synced hosts...>
    local host=$1 plog=$2 out=$3 keep=$4 verdict=1
    shift 4
    local summary=$keep/menu-open.summary fail_line busy_why="" h synced=0
    for h in "$@"; do
        if [[ $h == x-left ]]; then synced=1; fi
    done
    fail_line=$(grep -a -m1 '^ffx selftest: FAIL (pc-menu-bench: ' "${plog:-/dev/null}" 2>/dev/null || true)
    # If both tries failed ONLY the open timing gate (open_cold/open_warm menu_ms), the box's noise may be the cause;
    # crashes, timeouts and idle heap/GC/UI failures have another line, or none, and always fail.
    if [[ -n $fail_line ]] && printf '%s\n' "$fail_line" | grep -Eq 'open_(cold|warm) menu_ms=' \
        && ! printf '%s\n' "$fail_line" | grep -Eq 'idle_|navigate_|timed out|did not'; then
        if busy_why=$(xboss_busy); then
            set_check_state menu-open WARN "report-only: $busy_why; confirm on x-left --exclusive"
            verdict=0
        elif grep -q -E 'Waiting for|ffx-multiplayer holds x-boss' "$out" "$keep/menu-open.try1.out" 2>/dev/null; then
            set_check_state menu-open WARN "report-only: x-boss was waiting/contended during the check; confirm on x-left --exclusive"
            verdict=0
        elif ! grep -a -m1 '^ffx selftest: FAIL (pc-menu-bench: ' "$keep/menu-open.try1.log" 2>/dev/null \
            | grep -E 'open_(cold|warm) menu_ms=' | grep -vqE 'idle_|navigate_|timed out|did not'; then
            # the confirm needs BOTH tries to have failed only the open gate (the brief): a first try that crashed,
            # stalled or failed an idle gate is not excused by a timing-only retry (review of B493)
            set_check_state menu-open FAIL "$host open gate failed on the retry, but the first try failed otherwise; no confirm"
        elif (( synced )); then
            local cout=$keep/menu-open.confirm.out clog="" crc=0 scan_rc=0 ct=$SECONDS cold="" warm="" why="" passed=0
            rm -f -- "$cout" "$keep/menu-open.confirm.log" "$keep/menu-open.confirm.scan"
            printf -- '-- menu-open: only the open gate failed twice on %s: confirming on x-left --exclusive\n' "$host" >> "$summary"
            FFXU_LOG_SCAN=off tools/xleft.sh --host x-left run --exclusive --timeout 150 -- \
                --selftest-pc-menu-bench --devsave=7 --language=en --assume-focus --pc-menu-gate-ms=6 --pc-menu-alloc-trace > "$cout" 2>&1 || crc=$?
            clog=$(sed -n 's/^Log: //p' "$cout" 2>/dev/null | tail -1 || true)
            if [[ -n $clog && -f $clog ]]; then
                mv -- "$clog" "$keep/menu-open.confirm.log" || true
                clog=$keep/menu-open.confirm.log
            else
                clog=""
            fi
            printf -- '-- menu-open: confirm on x-left --exclusive: exit %s after %ss (%s)\n' "$crc" $((SECONDS - ct)) "${clog:-no log}" >> "$summary"
            check_result_lines "${clog:-/dev/null}" "$cout" >> "$summary"
            # exit 0 alone isn't a pass (as for every check: the same verdict rule, check_has_verdict), and neither is a
            # PASS over a repeated exception
            if [[ $crc == 0 && -n $clog ]] && check_has_verdict "$clog" PASS && ! check_has_verdict "$clog" FAIL; then
                python3 -I tools/log-scan.py --quiet "$clog" > "$keep/menu-open.confirm.scan" 2>&1 || scan_rc=$?
                cut -c1-400 "$keep/menu-open.confirm.scan" 2>/dev/null | head -8 >> "$summary" || true
                passed=1
                if [[ $scan_rc == 1 ]]; then passed=0; why='PASS, but its log repeats an exception (log-scan FAIL)'; fi
            fi
            if (( passed )); then
                cold=$(sed -n 's/^ffx pc-menu open_cold: .* menu_ms=\([0-9.]*\).*/\1/p' "$clog" | tail -1 || true)
                warm=$(sed -n 's/^ffx pc-menu open_warm: .* menu_ms=\([0-9.]*\).*/\1/p' "$clog" | tail -1 || true)
                set_check_state menu-open WARN "$host open gate failed twice; confirmed on x-left --exclusive: PASS, cold ${cold:-?} ms, warm ${warm:-?} ms"
                printf '%s menu-open flake (the open gate failed twice on %s, passed alone on x-left --exclusive): %s: %s; x-left cold %s ms, warm %s ms\n' \
                    "$(date -Is)" "$host" "$host" "${fail_line#ffx selftest: FAIL }" "${cold:-?}" "${warm:-?}" >> "$keep/flakes.txt"
                verdict=0
            else
                if [[ -z $why ]]; then
                    if [[ -n $clog ]] && grep -a -q '^ffx selftest: FAIL' "$clog"; then
                        why=$(grep -a -m1 '^ffx selftest: FAIL' "$clog" | cut -c1-300 || true)
                        why=${why#ffx selftest: }
                    else
                        why="exit $crc without a \"ffx selftest: PASS\" line (a crash, a timeout, or the run never started)"
                    fi
                fi
                # no log came back: the runner's own last lines say why (the box can't be reached, there is no player, ...)
                if [[ -z $clog ]]; then tail -n 3 "$cout" 2>/dev/null | cut -c1-400 >> "$summary" || true; fi
                set_check_state menu-open FAIL "$host open gate failed twice; not confirmed on x-left --exclusive: $why"
            fi
        else
            set_check_state menu-open FAIL "$host open gate failed twice; not confirmed on x-left --exclusive: this release synced no player there (FFXU_RELEASE_BOX=${FFXU_RELEASE_BOX:-})"
        fi
    fi
    return "$verdict"
}
run_check() {
    local name=$1 host=$2 pargs=$3 out rc=0 plog="" t=$SECONDS
    local timeout=300 max_attempts=1 attempt=0 retried=0
    if [[ $name == menu-open ]]; then timeout=120 max_attempts=2; fi
    out=$keep/$name.out
    # an earlier attempt at this build number leaves none behind (lane B493; try1: the confirm reads its log)
    rm -f -- "$keep/$name".confirm.{out,log,scan} "$keep/$name".try1.{out,log} "$keep/$name.state"
    while (( ++attempt <= max_attempts )); do
        # tmc takes one launch at a time on a box and refuses another meanwhile (exit 75, "another FFX Unity launch is in
        # progress"): try again, for up to two minutes
        local tries=0
        while :; do
            rc=0
            # shellcheck disable=SC2086 # the arguments are words
            FFXU_LOG_SCAN=off FFXU_XBOSS_PRIORITY=release FFXU_XBOSS_NOTE="release-$n:$name" \
                tools/xleft.sh --host "$host" run --headless --fresh --timeout "$timeout" -- $pargs > "$out" 2>&1 || rc=$?
            if [[ $rc != 75 ]] || ! grep -q 'launch is in progress' "$out" || (( ++tries >= 24 )); then break; fi
            plog=$(sed -n 's/^Log: //p' "$out" | tail -1); [[ -n $plog ]] && rm -f -- "$plog"
            sleep 5
        done
        (( tries > 0 )) && printf 'tmc was busy launching: started after %s tries\n' "$((tries + 1))" >> "$out"
        plog=$(sed -n 's/^Log: //p' "$out" | tail -1)
        if [[ -n $plog && -f $plog ]]; then mv -- "$plog" "$keep/$name.log"; plog=$keep/$name.log; else plog=""; fi
        # exit 0 alone isn't a pass: the player must have said so (a self-check that never started exits 0 too)
        if [[ $rc == 0 ]] && { ! check_has_verdict "$plog" PASS || check_has_verdict "$plog" FAIL; }; then
            rc=1
        fi
        # lane B130: an exception or error repeated more than 10 times fails the check (tools/log-scan.py; its
        # allowed native lines and their reasons are listed there). A crash-free, PASSing run can still be broken.
        rm -f -- "$keep/$name.scan"
        if [[ $rc == 0 && -n $plog && -f $plog ]]; then
            local scan_rc=0
            python3 -I tools/log-scan.py --quiet "$plog" > "$keep/$name.scan" 2>&1 || scan_rc=$?
            if [[ $scan_rc == 1 ]]; then rc=1; fi
        fi
        [[ $rc == 0 ]] && break
        if (( attempt < max_attempts )); then
            retried=1
            [[ -n $plog && -f $plog ]] && cp -f -- "$plog" "$keep/$name.try${attempt}.log"
            cp -f -- "$out" "$keep/$name.try${attempt}.out"
        fi
    done
    {
        printf -- '-- %s on %s: exit %s after %ss%s (%s)\n' "$name" "$host" "$rc" $((SECONDS - t)) \
            "$( (( retried )) && printf ' (retried once)' || true )" "${plog:-no log}"
        check_result_lines "${plog:-/dev/null}" "$out"
        if [[ -f $keep/$name.scan ]]; then cut -c1-400 "$keep/$name.scan" | head -8 || true; fi
    } > "$keep/$name.summary"   # (|| true: no match, or head closing the pipe, must not end the check under set -e)
    if [[ $rc != 0 ]] && grep -q '^log-scan: FAIL' "$keep/$name.scan" 2>/dev/null; then
        printf -- '-- %s: failed on repeated exceptions (log-scan; fix the cause, see docs/dev-tools.md "Log scan")\n' "$name" >> "$keep/$name.summary"
    elif [[ $rc != 0 ]] && ! check_has_verdict "$plog" FAIL; then
        printf -- '-- %s: failed without a "ffx selftest: FAIL" line (crash, timeout, or missing PASS)\n' "$name" >> "$keep/$name.summary"
    fi
    if [[ $name == menu-open && $rc != 0 ]]; then
        printf -- '-- menu-open: inspect open_cold/open_warm (UiOrder, PcMenuJit, PauseInfoView) or idle_* (heap/UI); confirm on x-left --exclusive with --selftest-pc-menu-bench --devsave=7 --language=en --assume-focus --pc-menu-alloc-trace\n' \
            >> "$keep/$name.summary"
        # A flaky open gate must not hold up a progress build (the owner, 2026-12-16): a timing-only failure on a quiet,
        # unheld box is confirmed once on x-left --exclusive, and a pass there is logged as a flake (menu_open_verdict).
        if menu_open_verdict "$host" "$plog" "$out" "$keep" "${hosts[@]}"; then rc=0; fi   # (not `&& rc=0`: the last command of a branch must not be able to fail the script)
    fi
    # the check's final state, in one place (lane B500): a verdict that set WARN or FAIL keeps that state; otherwise
    # rc decides. The summary's verdict line and the end table both read it.
    local state=""
    if [[ -f $keep/$name.state ]]; then IFS='|' read -r state _ < "$keep/$name.state"; fi
    if [[ -z $state ]]; then
        if [[ $rc == 0 ]]; then set_check_state "$name" PASS; else set_check_state "$name" FAIL; fi
    fi
    check_summary_verdict "$name" >> "$keep/$name.summary"
    printf '%s\n' $((SECONDS - t)) > "$keep/$name.secs"   # after a confirm, so the step table counts it
    cat -- "$keep/$name.summary" >> "$log"
    return "$rc"
}
# the end-of-release table's result lines: one per check, from its final state (check_table_result); the caller's
# `times` array collects the step-time rows too
print_check_table() {
    local c name host _ secs
    for c in "${checks[@]}"; do
        IFS='|' read -r name host _ <<<"$c"
        secs=$(cat "$keep/$name.secs" 2>/dev/null || echo 0)
        times+=("$(printf '  %-20s %2d:%02d  %s' "$name" $((secs / 60)) $((secs % 60)) "$host")")
        printf '   %-9s %s\n' "$name" "$(check_table_result "$name")" | tee -a "$log"
    done
}
# the checks all at once, each its own process, waited on by exact PID
begin "checks (${#checks[@]} at once)"
[[ ${#skipped[@]} == 0 ]] || step "SKIPPED checks (FFXU_RELEASE_SKIP, owner-accepted for this build): ${skipped[*]}"
names=() pids=()
for c in "${checks[@]}"; do
    IFS='|' read -r name host pargs <<<"$c"
    rm -f -- "$keep/$name".{out,log,secs,summary,scan,state}
    run_check "$name" "$host" "$pargs" & pids+=($!) names+=("$name")
    step "started $name on $host (PID $!)"
    sleep 4   # tmc launches one at a time on a box
done
failed=()
for i in "${!pids[@]}"; do wait "${pids[i]}" || failed+=("${names[i]}"); done
end
print_check_table
[[ ${#failed[@]} == 0 ]] || fail "checks: ${failed[*]} (logs in $keep)"
for host in "${hosts[@]}"; do tools/xleft.sh --host "$host" clean --all >> "$log" 2>&1 || true; done
printf '%s\n' "$commit" > "$scratch/release-$n.ok"
step "PASS $n-$slug from $commit"
preview_note "every test and live check passed; not published yet."
summary
