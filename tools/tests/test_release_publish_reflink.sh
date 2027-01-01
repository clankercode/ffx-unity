#!/usr/bin/env bash
# Integration test for tools/release.sh --publish reflink deduplication.
# Verifies:
#   1. On XFS (reflink=1), unchanged files in build 002 share physical extents (FIEMAP) with build 001,
#      changed files share extents with the staged player build, and CoW keeps build 001 immutable.
#   2. Exclusions (*_BurstDebugInformation_DoNotShip, .scratch), symlinks, 0-byte files, and modes are preserved.
#   3. On a non-reflink filesystem (/tmp ext4), FICLONE falls back cleanly to a regular copy.
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
export GIT_AUTHOR_NAME=Test GIT_AUTHOR_EMAIL=test@localhost GIT_COMMITTER_NAME=Test GIT_COMMITTER_EMAIL=test@localhost

xfs_tmp=$(mktemp -d "$repo/.scratch/test-publish-reflink.XXXXXX")
ext4_tmp=$(mktemp -d /tmp/test-publish-reflink.XXXXXX)
trap 'rm -rf -- "$xfs_tmp" "$ext4_tmp"' EXIT

setup_repo() {
    local base=$1
    local main=$base/main progress=$base/progress
    mkdir -p "$main/tools" "$main/docs/lanes" "$main/.scratch" "$progress"
    cp "$repo/tools/release.sh" "$repo/tools/shared.sh" "$repo/tools/mem-guard.sh" "$main/tools/"
    printf '1. **First open check**\n\n## Done\n' > "$main/docs/lanes/OWNER-CHECKS.md"
    git -C "$main" init -q -b ffxu-dev
    git -C "$main" add tools docs
    git -C "$main" commit -q -m base
    printf '#!/usr/bin/env bash\necho launcher\n' > "$base/ffx.sh"
    chmod +x "$base/ffx.sh"
}

stage_build() {
    local main=$1 n=$2 unchanged_val=$3 changed_val=$4
    local commit player=$main/.build/release-$n/linux64
    commit=$(git -C "$main" rev-parse --short HEAD)
    mkdir -p "$player/FFXUnity_Data/Managed" \
        "$player/FFXUnity_BurstDebugInformation_DoNotShip" \
        "$player/.scratch"
    printf '#!/bin/sh\nexit 0\n' > "$player/FFXUnity.x86_64"
    chmod +x "$player/FFXUnity.x86_64"
    python3 -I - "$player" "$unchanged_val" "$changed_val" <<'PY'
import pathlib, sys
p = pathlib.Path(sys.argv[1])
# >4 KiB files so XFS allocates real extents rather than inline data
(p / 'UnityPlayer.so').write_bytes(sys.argv[2].encode() * 20000)
(p / 'FFXUnity_Data/Managed/FFXU.Runtime.dll').write_bytes(sys.argv[3].encode() * 20000)
(p / 'FFXUnity_Data/empty.marker').write_bytes(b'')
PY
    ln -s UnityPlayer.so "$player/libplayer.so"
    printf 'debug\n' > "$player/FFXUnity_BurstDebugInformation_DoNotShip/sym"
    printf 'junk\n' > "$player/.scratch/temp"

    printf '%s\n' "$commit" > "$main/.scratch/release-$n-commit"
    printf '%s\n' "$commit" > "$main/.scratch/release-$n.ok"
    printf 'Build %s at COMMIT (CHECKS_OPEN open)\nCHECKED_BLOCK\n' "$n" > "$main/.scratch/release-$n-README.md"
    printf -- '- smoke: PASS\n' > "$main/.scratch/release-$n-checked.md"
    printf '## %s (commit `COMMIT`)\n- test\n' "$n" > "$main/.scratch/progress-CHANGES.md"
}

check_publish_tree() {
    local dst=$1 expect_changed=$2
    [[ -x $dst/linux64/FFXUnity.x86_64 ]]
    [[ -x $dst/ffx.sh ]]
    [[ -L $dst/linux64/libplayer.so ]]
    [[ $(readlink "$dst/linux64/libplayer.so") == UnityPlayer.so ]]
    [[ -f $dst/linux64/FFXUnity_Data/empty.marker ]]
    [[ ! -s $dst/linux64/FFXUnity_Data/empty.marker ]]
    [[ ! -e $dst/linux64/FFXUnity_BurstDebugInformation_DoNotShip ]]
    [[ ! -e $dst/linux64/.scratch ]]
    grep -q "$expect_changed" "$dst/linux64/FFXUnity_Data/Managed/FFXU.Runtime.dll"
}

# --- 1. XFS test (same filesystem as /data) ---
setup_repo "$xfs_tmp"
stage_build "$xfs_tmp/main" 001 "UNITY_RUNTIME_V1_" "GAME_CODE_V1_____"
out1=$(cd "$xfs_tmp/main" && FFXU_PROGRESS_ROOT="$xfs_tmp/progress" FFXU_RELEASE_FFX_SH="$xfs_tmp/ffx.sh" \
    tools/release.sh --publish 001 first)
check_publish_tree "$xfs_tmp/progress/001-first" "GAME_CODE_V1_____"
printf '%s\n' "$out1" | grep -q 'reflinked from build'

stage_build "$xfs_tmp/main" 002 "UNITY_RUNTIME_V1_" "GAME_CODE_V2_____"
dry2=$(cd "$xfs_tmp/main" && FFXU_PROGRESS_ROOT="$xfs_tmp/progress" \
    tools/release.sh --publish --dry-run 002 second)
printf '%s\n' "$dry2" | grep -q "reflink $xfs_tmp/progress/001-first/linux64"

out2=$(cd "$xfs_tmp/main" && FFXU_PROGRESS_ROOT="$xfs_tmp/progress" \
    tools/release.sh --publish 002 second)
check_publish_tree "$xfs_tmp/progress/002-second" "GAME_CODE_V2_____"
printf '%s\n' "$out2" | grep -q 'reflinked from 001-first'

# Verify physical extents via FIEMAP on XFS
python3 -I - "$xfs_tmp" <<'PY'
import fcntl, os, struct, sys

FS_IOC_FIEMAP = 0xC020660B
FIEMAP_EXTENT_SHARED = 0x00002000

def first_extent(path):
    fd = os.open(path, os.O_RDONLY)
    try:
        buf = bytearray(32 + 16 * 56)
        struct.pack_into('<QQIIII', buf, 0, 0, (1 << 63) - 1, 0, 0, 16, 0)
        fcntl.ioctl(fd, FS_IOC_FIEMAP, buf)
        _, _, _, mapped, _, _ = struct.unpack_from('<QQIIII', buf, 0)
        assert mapped > 0, f'no extents for {path}'
        _, phys, length, _, _, flags = struct.unpack_from('<QQQQQI', buf, 32)
        return phys, length, flags
    finally:
        os.close(fd)

base = sys.argv[1]
u1 = first_extent(f'{base}/progress/001-first/linux64/UnityPlayer.so')
u2 = first_extent(f'{base}/progress/002-second/linux64/UnityPlayer.so')
assert u1[0] == u2[0], f'unchanged UnityPlayer.so not reflinked: {u1} vs {u2}'
assert (u2[2] & FIEMAP_EXTENT_SHARED), f'expected SHARED extent flag on {u2}'

c1 = first_extent(f'{base}/progress/001-first/linux64/FFXUnity_Data/Managed/FFXU.Runtime.dll')
c2 = first_extent(f'{base}/progress/002-second/linux64/FFXUnity_Data/Managed/FFXU.Runtime.dll')
cb = first_extent(f'{base}/main/.build/release-002/linux64/FFXUnity_Data/Managed/FFXU.Runtime.dll')
assert c1[0] != c2[0], f'changed DLL unexpectedly shared with build 001: {c1} vs {c2}'
assert c2[0] == cb[0], f'changed DLL not reflinked from release-002 build: {c2} vs {cb}'

# Verify CoW isolation: mutating build 002 does not touch build 001
with open(f'{base}/progress/002-second/linux64/UnityPlayer.so', 'r+b') as f:
    f.write(b'MUTATED!')
with open(f'{base}/progress/001-first/linux64/UnityPlayer.so', 'rb') as f:
    assert f.read(17) == b'UNITY_RUNTIME_V1_', 'CoW isolation broken!'
PY

# --- 2. Non-reflink FS fallback test (/tmp ext4) ---
setup_repo "$ext4_tmp"
stage_build "$ext4_tmp/main" 001 "UNITY_RUNTIME_V1_" "GAME_CODE_V1_____"
(cd "$ext4_tmp/main" && FFXU_PROGRESS_ROOT="$ext4_tmp/progress" FFXU_RELEASE_FFX_SH="$ext4_tmp/ffx.sh" \
    tools/release.sh --publish 001 first >/dev/null)
stage_build "$ext4_tmp/main" 002 "UNITY_RUNTIME_V1_" "GAME_CODE_V2_____"
out_ext4=$(cd "$ext4_tmp/main" && FFXU_PROGRESS_ROOT="$ext4_tmp/progress" \
    tools/release.sh --publish 002 second)
check_publish_tree "$ext4_tmp/progress/002-second" "GAME_CODE_V2_____"
printf '%s\n' "$out_ext4" | grep -q 'copied'

printf 'release publish reflink test: PASS\n'
