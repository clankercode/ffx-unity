#!/usr/bin/env bash
# Tests of the release pipeline: the test buckets (tools/test-buckets.py), their stamps as tools/unity.sh and
# tools/native.sh write them, the order of tools/release.sh, its early copy and --publish, tools/clean.sh beside an early
# copy, and the memory guard (tools/mem-guard.sh).
#
# Part 1 reads this repository. The rest runs the real scripts in a small repository of its own under a temporary
# folder, with stand-ins for the editor (`unity`), `cargo`, `systemd-run` and tools/xleft.sh: no editor, no box, no build
# slot of this machine and no progress folder is touched. Part 6 starts three small real scopes where systemd allows it.
set -euo pipefail
export LC_ALL=C
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
unset FFXU_UNITY_HOST FFXU_UNITY_SOURCE FFXU_UNITY_MIRROR FFXU_PLAYER_DIR FFX_GAME_DIR FFX_RUST_DIR CARGO_TARGET_DIR \
    FFXU_BUILD_LOCKED FFXU_UNITY_LOCKED FFXU_MEM_OWNER FFXU_RELEASE_FFX_SH FFXU_RELEASE_BOX WAYLAND_DISPLAY
tmp=$(mktemp -d "${TMPDIR:-/tmp}/release-pipeline.XXXXXX")
player_pid=""
cleanup() {
    if [[ -n $player_pid ]]; then kill "$player_pid" 2>/dev/null || true; fi
    rm -rf -- "$tmp"
}
trap cleanup EXIT
fail() { printf 'FAIL: %s\n' "$*" >&2; exit 1; }
ok() { printf 'ok: %s\n' "$*"; }
same() { [[ $1 == "$2" ]] || fail "$3: expected '$2', got '$1'"; }
has() { grep -qE -- "$2" "$1" || fail "$3: no /$2/ in $(tail -n 25 "$1")"; }
hasnt() { if grep -qE -- "$2" "$1"; then fail "$3: $(grep -E -m3 -- "$2" "$1")"; fi; }

# --- 1. Every EditMode test class of this repository is in exactly one bucket ----------------------------------------
python3 -I "$repo/tools/test-buckets.py" coverage > "$tmp/coverage" || fail "coverage: $(cat "$tmp/coverage")"
filters=()
for b in core cloth multiplayer; do filters+=("$(python3 -I "$repo/tools/test-buckets.py" filter "$b")"); done
# The same again without the tool's own parser: classes found line by line, filters applied as Unity applies them.
python3 -I - "$repo/unity/FFXUnity/Assets/FFXU/Tests/EditMode" "${filters[@]}" > "$tmp/scan" <<'PY' || fail "the scan: $(cat "$tmp/scan")"
import pathlib, re, sys
folder, filters = pathlib.Path(sys.argv[1]), dict(zip(("core", "cloth", "multiplayer"), sys.argv[2:]))
attribute = re.compile(r"^\s*\[(?:\w+\([^)]*\),\s*)?(?:Test|UnityTest|TestCase|TestCaseSource)\b", re.M)
def runs(filter_text, name):
    values = filter_text.split(";") if filter_text else []
    keep = [v for v in values if v[0] != "!"]
    return (not keep or any(re.search(v, name) for v in keep)) and not any(re.search(v[1:], name) for v in values if v[0] == "!")
count, bad, files = {b: 0 for b in filters}, [], 0
for path in sorted(folder.rglob("*.cs")):
    text = path.read_text(encoding="utf-8-sig")
    if not attribute.search(text):
        continue
    files += 1
    space = re.search(r"^\s*namespace\s+([\w.]+)", text, re.M)
    names = re.findall(r"^\s*(?:\[[^\]]*\]\s*)*(?:(?:public|internal|sealed|static|abstract|partial)\s+)*class\s+(\w+)", text, re.M)
    if not names:
        bad.append(f"{path.name}: no class found")
    for name in names:  # nested helpers too: whatever its tests are, they must be in one bucket
        full = (space.group(1) + "." if space else "") + name + ".ATest"
        chosen = [b for b, f in filters.items() if runs(f, full)]
        if len(chosen) != 1:
            bad.append(f"{full}: {chosen}")
        else:
            count[chosen[0]] += 1
print(files, "files with tests;", count)
for line in bad[:20]: print(line)
sys.exit(bool(bad) or not all(count.values()) or not files)
PY
ok "buckets: $(tail -1 "$tmp/coverage"), each in one bucket; $(head -1 "$tmp/scan")"

# --- 2. What a change to a real file makes run again -------------------------------------------------------------------
# Commits in a bare clone that change one file each: no checkout, and the real dependency lists.
clone=$tmp/clone
git clone -q --shared --bare "$repo" "$clone"
export GIT_AUTHOR_NAME=t GIT_AUTHOR_EMAIL=t@localhost GIT_COMMITTER_NAME=t GIT_COMMITTER_EMAIL=t@localhost
base=$(git -C "$repo" rev-parse HEAD)
git -C "$clone" update-ref --no-deref HEAD "$base"
commit_with() {   # <path>: HEAD of the clone = base with one more line in that file
    local blob
    git -C "$clone" read-tree "$base"
    blob=$({ git -C "$clone" cat-file blob "$base:$1"; echo '// changed'; } | git -C "$clone" hash-object -w --stdin)
    git -C "$clone" update-index --cacheinfo "100644,$blob,$1"
    git -C "$clone" update-ref --no-deref HEAD "$(git -C "$clone" commit-tree "$(git -C "$clone" write-tree)" -p "$base" -m change)"
}
clone_keys() { python3 -I "$repo/tools/test-buckets.py" --root "$clone" --project head --above head --plugin-as-built keys "$@"; }
clone_keys editmode > "$tmp/keys-base"; clone_keys native > "$tmp/native-base"
changed() {   # <suite> <path>: the buckets whose key a change to this file changes
    commit_with "$2"
    clone_keys "$1" > "$tmp/keys-now"
    local against=$tmp/keys-base
    if [[ $1 == native ]]; then against=$tmp/native-base; fi
    { diff "$against" "$tmp/keys-now" || true; } | awk '/^>/ { print $2 }' | sort | paste -sd' '
}
a=unity/FFXUnity/Assets
same "$(changed editmode $a/StreamingAssets/mods/multiplayer/lib/proto.lua)" 'core multiplayer' 'the multiplayer mod'
same "$(changed editmode $a/FFXU/Runtime/Modding/ModHost.cs)" 'core multiplayer' 'the modding runtime'
same "$(changed editmode $a/FFXU/Tests/EditMode/FakeRelay.cs)" 'core multiplayer' 'a helper of the multiplayer tests'
same "$(changed editmode $a/FFXU/Runtime/Animation/ClothChains.cs)" 'cloth core' 'the cloth chains'
same "$(changed editmode $a/FFXU/Runtime/Effects/ClothFallback.cs)" 'cloth core' 'a cloth source found by its type'
same "$(changed editmode $a/FFXU/Interop/FfxGame.cs)" 'cloth core multiplayer' 'the shared interop'
same "$(changed editmode unity/FFXUnity/Packages/manifest.json)" 'cloth core multiplayer' 'the packages'
same "$(changed editmode native/ffx-unity-core/src/lib.rs)" 'core multiplayer' 'the plug-in (the cloth tests never call it)'
same "$(changed editmode docs/modding.md)" 'core' 'a document that tests read'
same "$(changed native native/ffx-unity-core/tests/save_borrow.rs)" 'clippy save_borrow' 'one native test program'
all_native=$(awk '{ print $1 }' "$tmp/native-base" | sort | paste -sd' ')
same "$(changed native native/ffx-unity-core/src/lib.rs)" "$all_native" 'a native source'
same "$(changed native native/ffx-unity-core/src/abi/core/tests.rs)" 'clippy doc unit' 'a test module of the library'
ok 'content keys: each change reaches exactly the buckets that depend on it'

# --- the small repository ----------------------------------------------------------------------------------------------
main=$tmp/work/game lane=$tmp/work/game-wt/lane bin=$tmp/bin progress=$tmp/progress
p=unity/FFXUnity/Assets/FFXU
mkdir -p "$main"/{tools,docs/lanes,docs/upstream,native/include,upstream/ffx-rust} "$bin" "$progress" "$tmp/game/data" \
    "$main"/$p/{Tests/EditMode,Runtime/Modding,Runtime/Animation,Runtime/UI,Interop,Plugins/Linux/x86_64} \
    "$main"/unity/FFXUnity/{Packages,ProjectSettings,Assets/StreamingAssets/mods/multiplayer} \
    "$main"/native/{ffx-unity-core/{src,tests},ffx-import/{src,tests},ffx-state-cs/src,ffxu-cli/src}
for f in release.sh unity.sh native.sh shared.sh clean.sh mem-guard.sh test-buckets.py check-test-filter.py log-scan.py; do
    cp "$repo/tools/$f" "$main/tools/"
done
cp "$repo/native/test_runner.py" "$main/native/"
: > "$tmp/game/FFX.exe"; : > "$tmp/game/data/FFX_Data.vbf"
test_class() { printf 'namespace FFXU.Tests\n{\n    public sealed class %s\n    {\n        [Test]\n        public void Works() { %s }\n    }\n}\n' "$1" "$2"; }
( cd "$main"
  test_class MultiplayerChatTests 'new NetGate(); new Relay(); new FfxGame();' > $p/Tests/EditMode/MultiplayerChatTests.cs
  test_class StartCodecTests 'new NetGate();' > $p/Tests/EditMode/StartCodecTests.cs
  test_class ClothCullTests 'new ClothChain(); new FfxGame();' > $p/Tests/EditMode/ClothCullTests.cs
  test_class MenuTests 'new Panel();' > $p/Tests/EditMode/MenuTests.cs
  test_class PanelTests 'new Panel();' > $p/Tests/EditMode/PanelTests.cs
  echo 'class Relay { Wire w; }' > $p/Tests/EditMode/Relay.cs
  echo 'class RealDataIsolation { }' > $p/Tests/EditMode/RealDataIsolation.cs
  echo 'class NetGate { }' > $p/Runtime/Modding/NetGate.cs
  echo 'class Wire { }' > $p/Runtime/UI/Wire.cs
  echo 'class Panel { }' > $p/Runtime/UI/Panel.cs
  echo 'class ClothChain { }' > $p/Runtime/Animation/ClothChain.cs
  echo 'class FfxGame { }' > $p/Interop/FfxGame.cs
  echo '{}' > unity/FFXUnity/Packages/manifest.json
  echo 'x' > unity/FFXUnity/ProjectSettings/ProjectSettings.asset
  echo '-- mod' > unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/main.lua
  printf '[workspace]\n' > native/Cargo.toml; echo 'int a;' > native/include/a.h
  for c in ffx-unity-core ffx-import ffx-state-cs; do echo 'pub fn a() {}' > native/$c/src/lib.rs; done
  for c in ffx-import ffx-state-cs ffxu-cli; do echo 'fn main() {}' > native/$c/src/main.rs; done
  echo '#[test] fn drives() {}' > native/ffx-unity-core/tests/battle_sync_drive.rs
  echo '#[test] fn borrows() {}' > native/ffx-unity-core/tests/save_borrow.rs
  echo '#[test] fn checks() {}' > native/ffx-import/tests/setup_check.rs
  echo '# none' > docs/upstream/carried-patches.txt
  printf '1. **Look**\n\n## Done\n' > docs/lanes/OWNER-CHECKS.md
  printf '/.build/\n/.scratch/\n*.so\nLibrary/\n__pycache__/\n' > .gitignore
  printf '#!/usr/bin/env bash\nexec "$@"\n' > tools/capped.sh
  printf '#!/usr/bin/env bash\necho "%s"\n' "$tmp/game" > tools/find-game.sh
  printf '#!/usr/bin/env bash\necho "%s"\n' "$tmp/rust" > tools/ffx-rust-source.sh
  cat > tools/xleft.sh <<'EOF'
#!/usr/bin/env bash
echo "xleft $*" >> "$CALLS"
case "$*" in *' run '*) log=$(mktemp "$FAKE_LOGS/player.XXXXXX"); echo 'ffx selftest: PASS (fine)' > "$log"; echo "Log: $log" ;; esac
EOF
  chmod +x tools/*
  git -C upstream/ffx-rust init -q -b main; git -C upstream/ffx-rust commit -q --allow-empty -m pin
  git init -q -b ffxu-dev; git add . 2> /dev/null; git commit -q -m base
)
cat > "$bin/systemd-run" <<'EOF'
#!/usr/bin/env bash
# the scope's options are noted, the command runs without one
echo "scope $*" >> "$CALLS"
while [[ $# -gt 0 ]]; do case $1 in -p) shift 2 ;; -*) shift ;; *) break ;; esac; done
exec "$@"
EOF
cat > "$bin/unity" <<'EOF'
#!/usr/bin/env python3
# The editor: `run` builds a player, `test` runs the project's test classes that the filter chooses, as Unity would.
# FAKE_FAIL=Class fails its test (FAKE_FLAKE=1: only in a run of more than one class), FAKE_LOSE=Class leaves it out,
# FAKE_EDIT=file is changed in the middle of the run.
import os, pathlib, re, sys
args = sys.argv[1:]
def after(flag): return args[args.index(flag) + 1] if flag in args else ""
if args[0] == "run":
    print("unity", after("-executeMethod"), file=open(os.environ["CALLS"], "a"))
    player = pathlib.Path(os.environ["FFXU_PLAYER_DIR"], "linux64")
    (player / "FFXUnity_Data/Managed").mkdir(parents=True, exist_ok=True)
    (player / "FFXUnity.x86_64").write_text("#!/bin/sh\nexec sleep 300\n"); (player / "FFXUnity.x86_64").chmod(0o755)
    (player / "UnityPlayer.so").write_text("engine" * 2000)
    pathlib.Path(after("--log-file")).write_text("FFXU build linux64: Succeeded\n")
    sys.exit()
values = [v for v in after("--filter").split(";") if v]
keep, drop = [v for v in values if v[0] != "!"], [v[1:] for v in values if v[0] == "!"]
chosen = []
for path in sorted(pathlib.Path(args[1], "Assets/FFXU/Tests/EditMode").glob("*Tests.cs")):
    name = "FFXU.Tests." + path.stem
    if (not keep or any(re.search(v, name) or re.search(v, name + ".Works") for v in keep)) \
            and not any(re.search(v, name + ".Works") for v in drop) and path.stem != os.environ.get("FAKE_LOSE"):
        chosen.append(name)
print("unity test", " ".join(n.split(".")[-1] for n in chosen), file=open(os.environ["CALLS"], "a"))
if os.environ.get("FAKE_EDIT"):
    with open(os.environ["FAKE_EDIT"], "a") as f: f.write("// edited\n")
bad = [n for n in chosen if n.endswith("." + os.environ.get("FAKE_FAIL", "-")) and not (os.environ.get("FAKE_FLAKE") and len(chosen) == 1)]
cases = "".join(f'<test-case fullname="{n}.Works" classname="{n}" methodname="Works" result="{"Failed" if n in bad else "Passed"}"/>\n' for n in chosen)
pathlib.Path(after("--output")).write_text(
    f'<test-run total="{len(chosen)}" passed="{len(chosen) - len(bad)}" failed="{len(bad)}" inconclusive="0" skipped="0">\n{cases}</test-run>\n')
sys.exit(2 if bad else 0)
EOF
cat > "$bin/cargo" <<'EOF'
#!/usr/bin/env python3
# Cargo: `build` makes the plug-in; `test` lists one program a target, each of which passes unless FAKE_NATIVE_FAIL names
# it (FAKE_FLAKE=1: not when it is run for one test alone).
import json, os, pathlib, sys
args, root, target = sys.argv[1:], pathlib.Path.cwd(), pathlib.Path(os.environ["CARGO_TARGET_DIR"])
if "--no-run" not in args:
    print("cargo", " ".join(args), file=open(os.environ["CALLS"], "a"))
if args[0] == "build":
    (target / "release").mkdir(parents=True, exist_ok=True)
    (target / "release/libffx_unity_core.so").write_text(f"built in {root}: " + (root / "ffx-unity-core/src/lib.rs").read_text())
if args[0] != "test" or "--no-run" not in args or "--message-format=json" not in args:
    sys.exit()
own = args[:args.index("--")] if "--" in args else args
crates = [own[i + 1] for i, a in enumerate(own) if a == "-p"]
named = [own[i + 1] for i, a in enumerate(own) if a == "--test"]
every = not (named or "--lib" in own or "--bins" in own)
(target / "deps").mkdir(parents=True, exist_ok=True)
for crate in crates:
    found = [("lib", crate)] if every or "--lib" in own else []
    if (root / crate / "src/main.rs").exists() and (every or "--bins" in own): found.append(("bin", crate))
    found += [("test", p.stem) for p in sorted((root / crate / "tests").glob("*.rs")) if every or p.stem in named]
    for kind, name in found:
        exe = target / "deps" / f"{crate}-{kind}-{name}"
        exe.write_text(f'''#!/usr/bin/env bash
echo "native {kind} {name}" >> "$CALLS"
if [[ ${{FAKE_NATIVE_FAIL:-}} == "{name}" && ! ( -n ${{FAKE_FLAKE:-}} && "$*" == *--exact* ) ]]; then
    printf 'failures:\\n    it_works\\n\\ntest result: FAILED. 0 passed; 1 failed\\n'; exit 101
fi
echo 'test result: ok. 1 passed; 0 failed'
''')
        exe.chmod(0o755)
        print(json.dumps({"reason": "compiler-artifact", "package_id": f"path+file://{root}/{crate}#0.1.0",
            "manifest_path": f"{root}/{crate}/Cargo.toml", "target": {"kind": [kind], "name": name, "doctest": kind == "lib"},
            "profile": {"test": True}, "executable": str(exe)}))
EOF
chmod +x "$bin"/*
mkdir -p "$tmp/player-logs"
export PATH="$bin:$PATH" CALLS=$tmp/calls FAKE_LOGS=$tmp/player-logs FFXU_PROGRESS_ROOT=$progress FFXU_MIN_AVAIL_MB=0 \
    FFXU_RELEASE_BOX_DIR=/data/shared/none FFXU_RELEASE_SKIP=cameras,smoke,overdrive,menu-open,save-editor FFXU_RELEASE_RETRY_WAIT=0
proven=$main/.scratch/proven
: > "$CALLS"
git -C "$main" worktree add -q -b lane/lane "$lane"
mkdir -p "$lane/.scratch"
in_dir() { local d=$1; shift; ( cd "$d" && "$@" ); }
stamps() { { find "$proven" -name "$1-*" -printf '%f\n' 2>/dev/null || true; } | sed 's/-[0-9a-f]*$//' | sort -u | paste -sd' '; }
filter_of() { python3 -I "$repo/tools/test-buckets.py" filter "$1"; }
plan_of() { in_dir "$main" tools/release.sh --dry-run 901 first | awk '$1 == "proven" || $1 == "run" { print $1, $2, $3 }'; }

# --- 3. EditMode stamps --------------------------------------------------------------------------------------------------
in_dir "$lane" tools/native.sh build linux > "$tmp/out" 2>&1 || fail "native build in a lane: $(cat "$tmp/out")"
in_dir "$lane" tools/native.sh install-unity linux > /dev/null
same "$(stamps plugin)" 'plugin' 'a build records which sources the plug-in is from'
lane_test() { in_dir "$lane" tools/unity.sh test EditMode "$@" > "$tmp/out" 2>&1; }

lane_test 'MenuTests|MultiplayerChatTests' || fail "$(cat "$tmp/out")"
same "$(stamps editmode)" '' 'part of a bucket proves nothing'
if FAKE_FAIL=ClothCullTests lane_test "$(filter_of cloth)"; then fail 'a failed run exits 0'; fi
same "$(stamps editmode)" '' 'a failed run leaves no stamp'
FAKE_LOSE=StartCodecTests lane_test "$(filter_of multiplayer)" || fail "$(cat "$tmp/out")"
same "$(stamps editmode)" '' 'a run that left a class out leaves no stamp'
has "$tmp/out" 'left out 1 of its classes' 'and says so'
FAKE_EDIT=$lane/$p/Runtime/Animation/ClothChain.cs lane_test "$(filter_of cloth)" || fail "$(cat "$tmp/out")"
same "$(stamps editmode)" '' 'an edit during the run leaves no stamp'
git -C "$lane" checkout -q -- .

# an uncommitted edit: its stamp is for the edited contents, and says nothing about the committed ones
echo '// try' >> "$lane/$p/Runtime/Animation/ClothChain.cs"
lane_test "$(filter_of cloth)" || fail "$(cat "$tmp/out")"
same "$(stamps editmode)" 'editmode-cloth' 'a run on edited files is proven for those'
plan_of > "$tmp/plan"; has "$tmp/plan" '^run editmode cloth' 'the release does not take the edited contents for its own'
git -C "$lane" checkout -q -- .

# the same contents in another checkout: recognised. A larger filter that holds a whole bucket proves it too.
lane_test 'ClothCullTests|MenuTests' || fail "$(cat "$tmp/out")"
plan_of > "$tmp/plan"
has "$tmp/plan" '^proven editmode cloth' 'a lane run is recognised by the release on the main tree'
has "$tmp/plan" '^run editmode core' 'an unproven bucket runs'
lane_test "$(filter_of core)" || fail "$(cat "$tmp/out")"
plan_of > "$tmp/plan"
has "$tmp/plan" '^proven editmode core' 'core too, with the plug-in the lane built from the same sources'
has "$tmp/plan" '^run editmode multiplayer' 'multiplayer was never run whole'
in_dir "$main" tools/release.sh --dry-run --no-cache 901 first > "$tmp/out"
hasnt "$tmp/out" '^ *proven ' '--no-cache reuses nothing'
ok 'EditMode stamps: whole, passing, unchanged runs only, known by content in every checkout'

# --- 4. Native stamps ----------------------------------------------------------------------------------------------------
if FAKE_NATIVE_FAIL=save_borrow in_dir "$lane" tools/native.sh test linux --no-fail-fast > "$tmp/out" 2>&1; then fail 'a failed native run exits 0'; fi
same "$(stamps native)" 'native-battle_sync_drive native-doc native-unit' 'a failed program leaves no stamp, the others do'
rm -f "$proven"/native-*
if FAKE_NATIVE_FAIL=battle_sync_drive in_dir "$lane" tools/native.sh test linux > "$tmp/out" 2>&1; then fail 'a failed native run exits 0'; fi
same "$(stamps native)" 'native-doc native-unit' 'save_borrow, after the program that stopped the run, never ran: not proven'
rm -f "$proven"/native-*
in_dir "$lane" tools/native.sh test linux it_works > "$tmp/out" 2>&1 || fail "$(cat "$tmp/out")"
FFX_GAME_DIR='' in_dir "$lane" tools/native.sh test linux > "$tmp/out" 2>&1 || fail "$(cat "$tmp/out")"
same "$(stamps native)" '' 'a run of one test, or without the game, proves nothing'
in_dir "$lane" tools/native.sh test linux --test save_borrow > "$tmp/out" 2>&1 || fail "$(cat "$tmp/out")"
plan_of > "$tmp/plan"
has "$tmp/plan" '^proven native save_borrow' 'one program proven in a lane'
has "$tmp/plan" '^run native battle_sync_drive' 'the other is not'
ok 'native stamps: one a test program, only for programs that ran and passed with the game'

# --- 5. The release: build first, an early copy, only what is unproven, publish ---------------------------------------------
mkdir -p "$progress/900-before/linux64"; printf '#!/bin/sh\nexec ./linux64/FFXUnity.x86_64\n' > "$progress/900-before/ffx.sh"; chmod +x "$progress/900-before/ffx.sh"
echo old > "$progress/900-before/linux64/UnityPlayer.so"
release() { in_dir "$main" tools/release.sh "$@" > "$tmp/release" 2>&1; }
: > "$CALLS"
if FAKE_FAIL=MultiplayerChatTests release 901 first; then fail 'a release with a failing test passes'; fi
has "$progress/preview-901-first/README.md" 'FAILED: unity EditMode multiplayer' 'the early copy says that the release failed'
[[ ! -e $main/.scratch/release-901.ok && ! -e $main/.scratch/release-901.pid ]] || fail 'a failed release left .ok or .pid'
same "$(grep -cE '^unity test .*(Menu|Cloth)' "$CALLS" || true)" 0 'proven buckets are not run again'
same "$(grep -cE '^native test save_borrow' "$CALLS" || true)" 0 'nor proven native programs'
same "$(grep -cE '^native test battle_sync_drive' "$CALLS" || true)" 1 'an unproven one is'
order=$(grep -nE '^cargo build|^unity .*BuildLinux64|^cargo clippy|^native |^unity test' "$CALLS" | sed 's/ .*//; s/.*://' | uniq | paste -sd' ')
same "$order" 'cargo unity cargo native unity' 'the plug-in and the player are built before anything is tested'
awk '/PLAYABLE NOW/ { seen = 1 } /tests: / { exit !seen }' "$main/.scratch/release-901.log" || fail 'the playable path is not said before the tests'
has "$tmp/release" "PLAYABLE NOW: cd $progress/preview-901-first && ./ffx.sh" 'the path to play'

: > "$CALLS"
FAKE_FAIL=MultiplayerChatTests FAKE_FLAKE=1 release 901 first || fail "a flake stops the release: $(tail -20 "$tmp/release")"
has "$main/.scratch/release-901/flakes.txt" 'EditMode multiplayer flake .*MultiplayerChatTests.Works' 'the flake is logged'
same "$(grep -c '^native \|^cargo' "$CALLS" || true)" 0 'the second try builds and tests no native again'
plan_of > "$tmp/plan"; has "$tmp/plan" '^run editmode multiplayer' 'a flaky run is not stamped as passed'
release 901 first || fail "$(tail -20 "$tmp/release")"
plan_of > "$tmp/plan"; hasnt "$tmp/plan" '^run' 'after a passing release everything is proven'
has "$progress/preview-901-first/README.md" 'every test and live check passed' 'the early copy says so'

# clean.sh: a preview is not a published build, so build 901's staging must stay
mkdir -p "$main/.build/release-902/linux64"   # a newer one, so 901 is not kept as the newest
in_dir "$main" env FFXU_PROGRESS_DIR="$progress" FFXU_CLEAN_AGE_MIN=0 tools/clean.sh > "$tmp/clean"
hasnt "$tmp/clean" 'release-901' 'clean.sh takes an early copy for a published build'

printf 'Build COMMIT, CHECKS_OPEN open\nCHECKED_BLOCK\n' > "$main/.scratch/release-901-README.md"
echo '- fine' > "$main/.scratch/release-901-checked.md"; printf '## 901 (commit `COMMIT`)\n' > "$main/.scratch/progress-CHANGES.md"
mkdir -p "$progress/preview-899-old" "$progress/preview-902-next/linux64"; echo 'not this one' > "$progress/preview-902-next/ffx.sh"
in_dir "$main" tools/release.sh --publish --dry-run 901 first > "$tmp/out"
has "$tmp/out" "ffx.sh  $progress/900-before/ffx.sh" 'the launcher comes from the newest numbered build, never from a preview'
has "$tmp/out" "reflink $progress/900-before/linux64" 'so do the files to share'
has "$tmp/out" "remove  $progress/preview-901-first" 'the plan names what it removes'
[[ -d $progress/preview-901-first ]] || fail 'a dry run removed the early copy'
in_dir "$main" tools/release.sh --publish 901 first > "$tmp/out" 2>&1 || fail "$(cat "$tmp/out")"
[[ -x $progress/901-first/linux64/FFXUnity.x86_64 && -x $progress/901-first/ffx.sh ]] || fail 'the published build is not complete'
same "$(ls "$progress")" $'900-before\n901-first\npreview-902-next' 'publish removes this early copy and older ones, not a newer one'
in_dir "$main" env FFXU_PROGRESS_DIR="$progress" FFXU_CLEAN_AGE_MIN=0 tools/clean.sh > "$tmp/clean"
has "$tmp/clean" 'release-901.*published' 'once published, clean.sh lists its staging'
[[ -d $main/.build/release-901 ]] || fail 'a dry run of clean.sh removed something'

# an early copy that is being played stays
mkdir -p "$progress/preview-902-next/linux64"; cp "$(command -v bash)" "$progress/preview-902-next/linux64/FFXUnity.x86_64"
"$progress/preview-902-next/linux64/FFXUnity.x86_64" -c 'while :; do sleep 1; done' & player_pid=$!
release 902 next || fail "$(tail -20 "$tmp/release")"
has "$tmp/release" 'PLAYABLE NOW: cd .*/preview-902-next-2 ' 'a new try takes another name while the old copy is played'
for f in README checked; do cp "$main/.scratch/release-901-$f.md" "$main/.scratch/release-902-$f.md"; done
in_dir "$main" tools/release.sh --publish 902 next > "$tmp/out" 2>&1 || fail "$(cat "$tmp/out")"
has "$tmp/out" 'preview-902-next is being played: kept' 'publish leaves it alone'
[[ -d $progress/preview-902-next && ! -e $progress/preview-902-next-2 && -d $progress/902-next ]] || fail "publish beside a running player: $(ls "$progress")"
kill "$player_pid"; wait "$player_pid" 2>/dev/null || true; player_pid=""
ok 'release: built and playable first, proven buckets reused, flakes not stamped, publish and clean.sh know a preview'

# --- 6. Memory ---------------------------------------------------------------------------------------------------------------
has "$CALLS" '^scope .*MemoryHigh=8G -p MemoryMax=8G -p MemorySwapMax=1G -p OOMPolicy=continue .*unity-test .* unity test' 'an EditMode run has its limit'
has "$CALLS" '^scope .*MemoryMax=10G .*unity-build .* unity run' 'a player build has its own'
: > "$CALLS"
FFXU_NATIVE_TEST_MEM_MAX=3G FFXU_MEM_SWAP_MAX=0 in_dir "$lane" tools/native.sh test linux > /dev/null 2>&1
has "$CALLS" '^scope .*MemoryMax=3G -p MemorySwapMax=0 .*native-test .*test_runner.py run' 'a native test run, with limits from the environment'
guard() { root=$main shared=$main bash -c '. "$root/tools/mem-guard.sh"; '"$1"; }
rc=0; FFXU_UNITY_TEST_MEM_MAX=plenty guard 'mem_capped unity-test true' 2> "$tmp/out" || rc=$?
same "$rc" 2 'a limit that is no size is refused'
mkdir "$tmp/nosystemd"; printf '#!/bin/sh\nexit 1\n' > "$tmp/nosystemd/systemd-run"; chmod +x "$tmp/nosystemd/systemd-run"
rc=0; PATH="$tmp/nosystemd:$PATH" guard 'mem_capped unity-test sh -c "echo ran; exit 7"' > "$tmp/out" 2>&1 || rc=$?
same "$rc" 7 'without systemd-run --user the command runs, with its own exit status'
has "$tmp/out" 'WITHOUT the CPU and memory caps' 'and that is said'; has "$tmp/out" '^ran$' 'it ran'

# the gate: waits, says so, goes on when there is memory; then one start at a time
meminfo() { printf 'MemTotal: 64000000 kB\nMemAvailable: %s kB\n' "$1" > "$tmp/meminfo.new"; mv "$tmp/meminfo.new" "$tmp/meminfo"; }
export FFXU_MEMINFO=$tmp/meminfo FFXU_MEM_POLL=1
meminfo 2097152
( sleep 2.5; meminfo 9437184 ) &
FFXU_MIN_AVAIL_MB=6144 guard 'mem_wait "a test"' 2> "$tmp/out"; wait $!
has "$tmp/out" 'waiting to start a test: 2048 MB available, 6144 MB needed' 'the gate says what it waits for'
has "$tmp/out" '9216 MB available after [0-9]+s: starting a test' 'and goes on'
rm -f "$main/.scratch/mem-admit"
FFXU_MIN_AVAIL_MB=6144 FFXU_MEM_STAGGER=3 guard 'mem_wait one; mem_wait two' 2> "$tmp/out"
same "$(cat "$tmp/out")" '' "a script's own next step does not wait"
FFXU_MIN_AVAIL_MB=6144 FFXU_MEM_STAGGER=3 guard 'mem_wait three' 2> "$tmp/out"
has "$tmp/out" 'waiting to start three: another job started less than 3s ago' "another script's does: both would count the same free memory"
unset FFXU_MEMINFO
ok 'memory: every editor and native test run has its limit, and waits for free memory one at a time'

# the limit itself, in real scopes
export PATH=${PATH#"$bin:"}
if systemd-run --user --scope -q --collect --unit="ffxu-pipeline-test-$$" true 2>/dev/null; then
    eat='b = bytearray(%d * 1048576)
for i in range(0, len(b), 4096): b[i] = 1'
    # shellcheck disable=SC2059
    FFXU_NATIVE_TEST_MEM_MAX=300M guard "mem_capped native-test python3 -I -c '$(printf "$eat" 60)'" 2> "$tmp/out" || fail "a job inside its limit: $(cat "$tmp/out")"
    rc=0
    # shellcheck disable=SC2059
    FFXU_NATIVE_TEST_MEM_MAX=150M guard "mem_capped native-test sh -c 'sleep 30 & echo \$! > $tmp/helper; python3 -I -c \"\$0\"' '$(printf "$eat" 500)'" 2> "$tmp/out" || rc=$?
    same "$rc" 137 'a job over its limit is ended'
    has "$tmp/out" 'FAIL: native-test reached its memory limit \(150M\)' 'and that is said'
    kill "$(cat "$tmp/helper")" 2>/dev/null || fail 'the small helper process beside it was ended too (the licensing client would be)'
    ok 'memory: a real scope ends the process over the limit and spares its small neighbours'
else
    printf 'skipped: no systemd user session here; the real limit was not tried\n'
fi
printf 'release pipeline tests: PASS\n'
