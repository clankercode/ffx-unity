#!/usr/bin/env bash
# Release packages (lane B574): one self-contained file per platform, plus plain zips.
#
#   tools/package.sh VER [--out DIR] [--no-build] [--store]
#
# Builds, from this checkout:
#   - the native plug-ins: the Windows DLL (tools/native.sh build windows) and the Linux .so against Unity's glibc
#     2.35 sysroot (build linux-portable), each installed into the Unity project, so a package never carries a stale
#     plug-in; their exported ffxu_ functions must match;
#   - the release players (FFXU_RELEASE=1): Linux IL2CPP, Windows Mono, into .build/package-player/;
#   - the launcher (native/ffxu-launcher) for Linux and Windows, and its packer.
# Then makes, in DIR (default: the main tree's .scratch/release-package/VER):
#   FFXUnity-VER-linux-x64              one executable file: the launcher with the player appended
#   FFXUnity-VER-windows-x64.exe        the same for Windows (no console window)
#   FFXUnity-VER-linux-x64.zip          the player folder, for anyone who would rather not run a self-extractor
#   FFXUnity-VER-windows-x64.zip
#   SHA256SUMS, README.txt              README.txt is also inside every package
# and checks them (the census): each single file is unpacked again (its hash checked) and the result must hold
# every licence text, no *DoNotShip* folder, no .pdb or IL2CPP symbol files, no file named like or equal to a file
# of the game (when the game is on this machine), and on Linux no ELF needing glibc newer than 2.35. The zips must
# list exactly the same files. Sizes are printed at the end.
#
# --no-build packs the players already in .build/package-player/ (the census still runs).
# --store   packs without compression (fast, for trying the script out; never for a release).
#
# Each package holds ffxu-build.txt with "number VER", so the in-game bug report names the release.
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
FFXU_LOCK_COMMAND="$0 $*"
# shellcheck source=tools/shared.sh
. "$root/tools/shared.sh"   # $shared: the main tree
usage() { sed -n '2,26p' "$0" | sed 's/^# \{0,1\}//' >&2; exit 2; }

ver="" out="" build=1 store=()
while [[ $# -gt 0 ]]; do
    case $1 in
        --out) [[ $# -ge 2 ]] || usage; out=$2; shift ;;
        --no-build) build=0 ;;
        --store) store=(--store) ;;
        -h|--help) usage ;;
        -*) printf 'Unknown option: %s\n' "$1" >&2; usage ;;
        *) [[ -z $ver ]] || usage; ver=$1 ;;
    esac
    shift
done
[[ -n $ver ]] || usage
# A version is a file-name part: digits, letters, dots and dashes ("0.1.0", "0.1.0-rc1").
[[ $ver =~ ^[0-9A-Za-z][0-9A-Za-z.-]{0,31}$ ]] || { printf 'VER: letters, digits, . and - only (got %s)\n' "$ver" >&2; exit 2; }
out=${out:-$shared/.scratch/release-package/$ver}
cd "$root"

step() { printf '\n== %(%H:%M:%S)T %s\n' -1 "$*"; }
fail() { printf 'package: FAIL: %s\n' "$*" >&2; exit 1; }

players=$root/.build/package-player
launcher_target=$root/.build/launcher-target
crate=$root/native/ffxu-launcher
win_target=x86_64-pc-windows-msvc

for tool in zip unzip zstd objdump; do
    command -v "$tool" >/dev/null || fail "$tool is not installed"
done
# A release is built from a commit: the players from HEAD (FFXU_UNITY_SOURCE=head), the plug-ins and the launcher from
# this checkout, which must therefore match HEAD (untracked files such as PROMPT.md do not count).
dirty=$(git status --porcelain --untracked-files=no) || fail "git status"
[[ -z $dirty ]] || { printf '%s\n' "$dirty" >&2; fail "uncommitted changes: commit them first (a release is built from HEAD)"; }
# No build machine's paths in anything shipped: the Cargo home and the checkouts become short names (tools/native.sh
# does the same for the plug-ins; the census below fails on any that are left).
remap="--remap-path-prefix=${CARGO_HOME:-$HOME/.cargo}=cargo --remap-path-prefix=$root=ffxu --remap-path-prefix=$shared=ffxu"

if (( build )); then
    # Unity builds take one machine-wide lock (tools/unity.sh); the native and launcher builds are cargo builds under
    # the shared cap. Each step stops the script on failure with its name.
    step "native: Windows DLL"
    tools/native.sh build windows || fail "native build windows"
    tools/native.sh install-unity windows || fail "native install-unity windows"
    step "native: Linux .so (glibc 2.35 sysroot)"
    tools/native.sh build linux-portable || fail "native build linux-portable"
    tools/native.sh install-unity linux-portable || fail "native install-unity linux-portable"
fi

step "native: the two plug-ins match"
dll=unity/FFXUnity/Assets/FFXU/Plugins/Windows/x86_64/ffx_unity_core.dll
so=unity/FFXUnity/Assets/FFXU/Plugins/Linux/x86_64/libffx_unity_core.so
exports_of() { objdump "$1" "$2" | grep -o 'ffxu_[A-Za-z0-9_]*' | sort -u; }
dll_exports=$(exports_of -p "$dll") so_exports=$(exports_of -T "$so")
if [[ "$dll_exports" != "$so_exports" ]]; then
    diff <(printf '%s\n' "$dll_exports") <(printf '%s\n' "$so_exports") | head -20 >&2
    fail "the Windows DLL and the Linux .so export different ffxu_ functions (rebuild both: drop --no-build)"
fi
printf 'both export the same %s ffxu_ functions\n' "$(grep -c . <<< "$so_exports")"
for p in windows/ffx_unity_core.dll linux-portable/libffx_unity_core.so; do
    rev=$(cat ".build/native/$p.rev" 2>/dev/null || echo none)
    printf '%s built at %s (HEAD %s)\n' "$p" "$rev" "$(git rev-parse --short HEAD)"
    # Stale: the plug-in's sources or its build script changed since it was built (the launcher is not part of it).
    git rev-parse -q --verify "$rev^{commit}" >/dev/null || fail "$p: built at an unknown commit ($rev): drop --no-build"
    git diff --quiet "$rev" HEAD -- native ':!native/ffxu-launcher' tools/native.sh tools/ffx-rust-source.sh docs/upstream ||
        fail "$p was built at $rev and its sources changed since: drop --no-build"
done
if ! cmp -s ".build/native/windows/ffx_unity_core.dll" "$dll" ||
   ! cmp -s ".build/native/linux-portable/libffx_unity_core.so" "$so"; then
    fail "an installed plug-in is not this checkout's last build (tools/native.sh install-unity windows|linux-portable)"
fi

if (( build )); then
    step "player: Linux IL2CPP release"
    FFXU_UNITY_SOURCE=head FFXU_PLAYER_DIR=$players FFXU_RELEASE=1 FFXU_BACKEND=il2cpp tools/unity.sh build linux64 ||
        fail "player linux64"
    step "player: Windows Mono release"
    FFXU_UNITY_SOURCE=head FFXU_PLAYER_DIR=$players FFXU_RELEASE=1 FFXU_BACKEND=mono tools/unity.sh build win64 ||
        fail "player win64"
fi
for p in linux64/FFXUnity.x86_64 win64/FFXUnity.exe; do
    [[ -f $players/$p ]] || fail "no $players/$p (build the players: drop --no-build)"
done

step "launcher: tests and builds"
export CARGO_TARGET_DIR=$launcher_target
( cd "$crate" && RUSTFLAGS=$remap "$root/tools/capped.sh" cargo test --offline --release ) || fail "launcher tests"
( cd "$crate" && RUSTFLAGS=$remap "$root/tools/capped.sh" cargo build --offline --release ) || fail "launcher build linux"
(
    cd "$crate"
    FFX_RUST_DIR=$("$root/tools/ffx-rust-source.sh") || exit 1
    export PATH="$FFX_RUST_DIR/tools/shims:$PATH"
    eval "$("$FFX_RUST_DIR/tools/xwin-env.sh" "$win_target")"
    # The C runtime linked in, as for the plug-in: nothing for the user to install.
    export CARGO_TARGET_X86_64_PC_WINDOWS_MSVC_RUSTFLAGS="${CARGO_TARGET_X86_64_PC_WINDOWS_MSVC_RUSTFLAGS:-} -C target-feature=+crt-static $remap"
    "$root/tools/capped.sh" cargo xwin build --offline --release --bin ffxu-launcher --target "$win_target"
) || fail "launcher build windows"
unset CARGO_TARGET_DIR
pack=$launcher_target/release/ffxu-pack
linux_launcher=$launcher_target/release/ffxu-launcher
win_launcher=$launcher_target/$win_target/release/ffxu-launcher.exe
# A GUI-subsystem exe (2) never opens a console window; a console one (3) would.
# awk reads to the end: an early exit would SIGPIPE objdump and, under pipefail, end the script silently.
subsystem=$(objdump -p "$win_launcher" | awk '/^Subsystem/ && !s {s = $2} END {print s}')
[[ $subsystem == 00000002 ]] || fail "the Windows launcher is not a GUI program (subsystem $subsystem)"
# The Linux launcher runs before anything is unpacked: it too must need nothing newer than glibc 2.35.
newest=$(objdump -T "$linux_launcher" | { grep -v ' w ' || true; } | { grep -o 'GLIBC_[0-9.]*' || true; } | sort -uV | tail -1)
[[ -n $newest && $(printf '%s\nGLIBC_2.35\n' "$newest" | sort -V | tail -1) == GLIBC_2.35 ]] ||
    fail "the Linux launcher needs ${newest:-no versioned glibc?} (more than glibc 2.35)"
printf 'Linux launcher needs at most %s\n' "$newest"
# The launchers are not inside the unpacked folders the census reads: check them for build paths here.
leaks=$(grep -laF -e "$HOME/" -e "$root/" -e "$shared/" -- "$linux_launcher" "$win_launcher" || true)
[[ -z $leaks ]] || fail "build paths inside: $leaks"

step "stage"
stage=$root/.scratch/package-stage
rm -rf -- "$stage"
mkdir -p -- "$stage" "$out"
readme=$stage/README.txt
sed "s/{VER}/$ver/g" tools/package-README.txt > "$readme"
for plat in linux64 win64; do
    dest=$stage/$plat
    # The player without Burst's debug information (DoNotShip), IL2CPP's symbols (kept outside the player folder by
    # tools/unity.sh) and .pdb files: a release carries no debug symbols.
    rsync -a --exclude '*_DoNotShip' --exclude '*_BackUpThisFolder_ButDontShipItWithYourGame' --exclude '*.pdb' \
        --exclude '.scratch' "$players/$plat/" "$dest/"
    # The release's own number for the bug report (BuildInfo reads "number").
    sed -i "s/^number .*/number $ver/" "$dest/ffxu-build.txt"
    lic=$dest/licenses
    mkdir -p -- "$lic/launcher"
    cp -- LICENSE LICENSE-CC0 THIRD-PARTY-NOTICES.md "$readme" "$dest/"
    # Every licence file THIRD-PARTY-NOTICES.md links to, under the same path beside a copy of it in licenses/, so
    # its links work there.
    cp -- THIRD-PARTY-NOTICES.md "$lic/"
    grep -oE '\]\([^)#]+\)' THIRD-PARTY-NOTICES.md | sed -E 's/^\]\((.*)\)$/\1/' | grep -v '^https\?:' | sort -u |
        while read -r f; do install -Dm644 -- "$f" "$lic/$f"; done
    cp -- "$crate/THIRD-PARTY-NOTICES.md" "$lic/launcher/"
done

step "pack"
sums=()
pack_one() { # plat program launcher name
    local plat=$1 program=$2 launcher=$3 name=$4
    rm -f -- "$out/$name" "$out/${name%.exe}.zip"
    "$pack" "$launcher" "$stage/$plat" "$program" "$ver-${plat%64}" "$out/$name" "${store[@]}" ||
        fail "pack $name"
    # The zip: the same folder under one top folder, so unzipping never spills files.
    local top=FFXUnity-$ver-${plat%64}
    ( cd "$stage" && rm -rf -- "$top" && mv -- "$plat" "$top" && zip -qr -9 -X "$out/${name%.exe}.zip" "$top" &&
      mv -- "$top" "$plat" ) || fail "zip $name"
    sums+=("$name" "${name%.exe}.zip")
}
pack_one linux64 FFXUnity.x86_64 "$linux_launcher" "FFXUnity-$ver-linux-x64"
pack_one win64 FFXUnity.exe "$win_launcher" "FFXUnity-$ver-windows-x64.exe"
cp -- "$readme" "$out/README.txt"
( cd "$out" && sha256sum -- "${sums[@]}" README.txt > SHA256SUMS ) || fail "SHA256SUMS"

step "census"
# One byte order for every sort and comm below (comm misses matches when their collations differ).
export LC_ALL=C
check=$root/.scratch/package-census
rm -rf -- "$check"
mkdir -p -- "$check"
game=$(tools/find-game.sh 2>/dev/null || true)
census_one() { # plat package
    local plat=$1 package=$2 got=$check/$1 bad=0
    "$pack" --extract "$out/$package" "$got" || fail "unpack $package"
    # The zip must hold exactly what the single file holds.
    diff <(cd "$got" && find . -type f | sed 's|^\./||' | sort) \
         <(unzip -Z1 "$out/${package%.exe}.zip" | grep -v '/$' | sed 's|^[^/]*/||' | sort) >/dev/null ||
        { printf '  %s: the zip and the single file hold different files\n' "$package"; bad=1; }
    for f in LICENSE LICENSE-CC0 THIRD-PARTY-NOTICES.md README.txt licenses/launcher/THIRD-PARTY-NOTICES.md \
             ffxu-build.txt; do
        [[ -s $got/$f ]] || { printf '  %s: no %s\n' "$package" "$f"; bad=1; }
    done
    local found
    found=$(cd "$got" && find . \( -iname '*DoNotShip*' -o -iname '*.pdb' -o -iname '*.debug' -o -iname '*.dbg' \
        -o -iname '*_BackUpThisFolder*' -o -path '*/.scratch*' \) -print)
    [[ -z $found ]] || { printf '  %s: debug or do-not-ship files:\n%s\n' "$package" "$found"; bad=1; }
    grep -q "^number $ver$" "$got/ffxu-build.txt" || { printf '  %s: ffxu-build.txt is not number %s\n' "$package" "$ver"; bad=1; }
    if [[ $plat == linux64 ]]; then
        # Every ELF: no symbol from glibc newer than 2.35 (weak ones are optional and do not count).
        local elf newest
        while IFS= read -r elf; do
            newest=$( { objdump -T "$elf" 2>/dev/null || true; } | { grep -v ' w ' || true; } | { grep -o 'GLIBC_[0-9.]*' || true; } |
                sort -uV | tail -1)
            if [[ -n $newest && $(printf '%s\nGLIBC_2.35\n' "$newest" | sort -V | tail -1) != GLIBC_2.35 ]]; then
                printf '  %s: %s needs %s\n' "$package" "${elf#"$got"/}" "$newest"; bad=1
            fi
        done < <(find "$got" -type f -exec sh -c 'head -c4 "$1" | grep -q "ELF"' _ {} \; -print)
    fi
    # No build machine's paths, user name or machine names in any shipped file (panic messages, PDB paths,
    # [CallerFilePath] strings). Fixed strings, so random bytes of compressed data can't match.
    local leaks user pats=(-e "$HOME/" -e "$root/" -e "$shared/")
    user=$(id -un)
    (( ${#user} >= 5 )) && pats+=(-e "$user")   # a short name would match by chance
    # Machine names as whole words ("fflocal-boxbars" is a crate name, not local-box).
    leaks=$( { grep -rlaF "${pats[@]}" -- "$got"; grep -rlaE '(^|[^[:alnum:]_-])(local-box|test-box)([^[:alnum:]_-]|$)' -- "$got"; } |
        sort -u || true)
    [[ -z $leaks ]] || { printf '  %s: files holding a local path, user or machine name:\n%s\n' "$package" "$leaks"; bad=1; }
    if [[ -n $game ]]; then
        # Nothing of the game: no file with a game file's name (other than names any program has) and none with
        # a game file's content.
        local names hits
        names=$(cd "$game" && find . -type f -printf '%f\n' | tr '[:upper:]' '[:lower:]' | sort -u)
        hits=$(cd "$got" && find . -type f -printf '%f\n' | tr '[:upper:]' '[:lower:]' | sort -u |
            comm -12 - <(printf '%s\n' "$names") | grep -vxE 'license(\.txt)?|readme(\.txt)?|unityplayer\.dll|unitycrashhandler64\.exe|.*\.dll' || true)
        [[ -z $hits ]] || { printf '  %s: files named like game files:\n%s\n' "$package" "$hits"; bad=1; }
        hits=$(comm -12 <(cd "$got" && find . -type f -size +0 -exec sha256sum {} + | cut -c1-64 | sort -u) \
                        <(find "$game" -type f -size -64M -size +0 -exec sha256sum {} + | cut -c1-64 | sort -u) || true)
        [[ -z $hits ]] || { printf '  %s: %s files equal to game files\n' "$package" "$(grep -c . <<< "$hits")"; bad=1; }
    else
        printf '  %s: the game is not on this machine: name and content checks against it skipped\n' "$package"
    fi
    (( bad == 0 )) || fail "census $package"
    printf '  %s: OK (%s files)\n' "$package" "$(find "$got" -type f | grep -c .)"
}
census_one linux64 "FFXUnity-$ver-linux-x64"
census_one win64 "FFXUnity-$ver-windows-x64.exe"
rm -rf -- "$check" "$stage"

step "sizes"
( cd "$out" && ls -l -- "${sums[@]}" README.txt SHA256SUMS | awk '{printf "%-44s %8.1f MB\n", $NF, $5 / 1048576}' )

# The GitHub release (brief B574, owner 2026-12-20): the lead publishes it by hand, so this only writes the notes
# and prints the command. The tag must point at the public repo's commit for this source (after sync.sh):
# FFXU_PUBLIC_SHA=<that commit> fills it in.
step "GitHub release (not run)"
cat > "$out/RELEASE-NOTES.md" <<EOF || fail "release notes"
FFX Unity $ver: an early, unofficial test release.

FFX Unity (FFXU) is a fan-made engine port: it runs FINAL FANTASY X from your own copy of
FINAL FANTASY X/X-2 HD Remaster, inside a new Unity front end. It contains no game files: you need the
Steam version of FINAL FANTASY X/X-2 HD Remaster installed. It is not made, endorsed or supported by Square Enix.

- **Linux** (desktop or Steam Deck desktop mode): \`FFXUnity-$ver-linux-x64\`, then \`chmod +x\` and run it.
- **Windows**: \`FFXUnity-$ver-windows-x64.exe\`. It is not code-signed, so SmartScreen warns
  ("More info", then "Run anyway"). The Windows build is less tested than the Linux one.
- The \`.zip\` files hold the same program as a plain folder.

The first start unpacks the program into a cache folder (Windows \`%LOCALAPPDATA%\\FFXUnity\\\`,
Linux \`~/.cache/ffxunity/\`); later starts go straight in.

Saves, settings, mods and the log live in:
- Windows: \`%USERPROFILE%\\AppData\\LocalLow\\ffx-unity\\FFX Unity\\\`
- Linux: \`~/.config/unity3d/ffx-unity/FFX Unity/\`

To uninstall, delete the downloaded file and the cache folder; delete the folder above too to remove saves and
settings.

FFXU's own code is under the Unlicense or CC0 1.0; code ported from gd-ffx and ffx-rust keeps its MIT OR Apache-2.0
licence, and bundled libraries and fonts keep theirs (THIRD-PARTY-NOTICES.md and \`licenses/\` inside each package).
FINAL FANTASY is a registered trademark of Square Enix Holdings Co., Ltd.

Check the downloads with \`SHA256SUMS\` (\`sha256sum -c SHA256SUMS\`). README.txt has the rest.
EOF
target=${FFXU_PUBLIC_SHA:-PUBLIC_COMMIT_OF_$(git rev-parse --short=12 HEAD)}
printf 'Run by hand after sync.sh (the target is the public commit for HEAD %s):\n\n' "$(git rev-parse --short=12 HEAD)"
printf 'gh release create v%s --repo clankercode/ffx-unity --prerelease --target %s \\\n' "$ver" "$target"
printf '  --title %q --notes-file %q \\\n' "FFX Unity $ver" "$out/RELEASE-NOTES.md"
# Every file SHA256SUMS lists is uploaded with it, so `sha256sum -c SHA256SUMS` passes on a full download.
printf '  %q %q %q %q %q %q\n' "$out/FFXUnity-$ver-linux-x64" "$out/FFXUnity-$ver-windows-x64.exe" \
    "$out/FFXUnity-$ver-linux-x64.zip" "$out/FFXUnity-$ver-windows-x64.zip" "$out/README.txt" "$out/SHA256SUMS"
[[ -n ${FFXU_PUBLIC_SHA:-} ]] || printf '\n(set FFXU_PUBLIC_SHA=<public commit> to fill in --target)\n'

printf '\npackage %s: done in %s\n' "$ver" "$out"
