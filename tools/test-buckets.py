#!/usr/bin/env python3
"""The test buckets, what each one's result depends on, and the stamps that say a bucket passed on those contents.

tools/unity.sh and tools/native.sh write the stamps, tools/release.sh reads them (docs/dev-tools.md, "Test buckets").

EditMode buckets, by test class: `multiplayer` (Multiplayer*, StartCodec*), `cloth` (Cloth*) and `core`, which is
written as "none of the others": a new test class is always in exactly one bucket.
Native buckets: `unit` (the library and program tests of the three default crates, and the small crates' tests/),
`doc` (doc tests), one for each ffx-unity-core/tests/NAME.rs, and `clippy`.

A stamp is a file PROVEN/<suite>-<bucket>-<key>. The key hashes the paths and contents of the bucket's inputs, never
a commit: the same bytes have the same key in every checkout. Contents are git blob ids, computed from the file on
disk (tree) or read from HEAD's tree (head), so both give one key for one content.

What a bucket depends on:
  core         the whole Unity project, the plug-in, and the repository files its tests name (docs, native sources)
  multiplayer, cloth
               the folders listed in GLOBS, the bucket's tests, the test helpers they use, and every source file that
               declares a type those tests name; for multiplayer also every file that declares a type those files name
               (STEPS says why they differ). Not followed further: a file that is only reached through more runtime
               files is not an input (following everything reaches most of the project, and nothing would ever be
               reused). tools/release.sh --full runs every bucket whatever the stamps say.
  every EditMode bucket
               which of the environment variables that its tests need are set (FFX_GAME_DIR, ...): without them tests
               skip themselves, and such a run proves nothing for one that has them
  native       the crates' sources, Cargo files, the pinned toolchain, headers, the carried patches, the ffx-rust pin and
               the build tools; a tests/NAME.rs bucket leaves out the other tests/ files and the crate's own #[cfg(test)]
               modules

Commands (--root DIR, --proven DIR, and for the Unity project --project head|tree, --above head|tree, --remote):
  list SUITE                       the buckets, in the order a release runs them
  filter BUCKET[,BUCKET]           the Unity filter that runs exactly these buckets (empty: everything)
  inputs SUITE BUCKET              the input files of a bucket
  keys SUITE [BUCKET...]           "BUCKET KEY" lines
  status SUITE                     "BUCKET proven|run TEXT" lines
  begin-editmode --filter F        keys of the buckets a run with this filter covers whole (nothing: none)
  prove-editmode --filter F --results XML --before KEYS
  judge XML                        exit 1 when a complete results file says that a test or a suite failed
  failed-tests XML                 the failed tests that may be run again alone; none when a suite failed by itself
  prove-native --before KEYS [--manifest JSON --failures FILE] [--doc] [--clippy]
  plugin-key | prove-plugin --before KEY --plugin FILE | plugin-current
  native-args BUCKET...            the tools/native.sh test argument lines that run these buckets
  coverage                         exit 1 unless every EditMode test class is in exactly one bucket
"""
from __future__ import annotations

import argparse
import collections
import datetime
import fnmatch
import hashlib
import importlib.util
import json
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

HERE = Path(__file__).resolve().parent
VERSION = "2"  # part of every key: raise it when the meaning of a key changes
PROJECT = "unity/FFXUnity/"
ASSETS = PROJECT + "Assets/"
FFXU = ASSETS + "FFXU/"
TESTS = FFXU + "Tests/EditMode/"
PLUGIN = FFXU + "Plugins/Linux/x86_64/libffx_unity_core.so"

EDITMODE = ("core", "cloth", "multiplayer")  # the order a release runs them: the quick ones first
NAMED = {"cloth": "Cloth", "multiplayer": "(?:Multiplayer|StartCodec)"}
CLASS_PREFIX = r"^(?:FFXU\.Tests\.(?:EditMode\.)?)?"

# The inputs every named bucket has: what compiles and configures the test assembly, and the fixture around each test.
SHARED_GLOBS = (PROJECT + "Packages/*", PROJECT + "ProjectSettings/*", ASSETS + "*.asmdef", ASSETS + "*.asmref",
                ASSETS + "*.rsp", TESTS + "RealDataIsolation.cs")
GLOBS = {
    "multiplayer": (
        ASSETS + "StreamingAssets/mods/*", ASSETS + "Plugins/MoonSharp/*", FFXU + "Runtime/Modding/*",
        FFXU + "Interop/FfxGame.BattleSync*", FFXU + "Interop/FfxGame.BattleDuel*", FFXU + "Interop/BattleDuelState*",
        FFXU + "Runtime/Field/RemoteFigure*", FFXU + "Runtime/Map/MapMark*", FFXU + "Runtime/UI/Battle/BattleSides*",
        FFXU + "Runtime/UI/BattleHudView*", FFXU + "Runtime/Debug/Resources/StateOverlayTheme.tss*",
        TESTS + "Multiplayer*", TESTS + "StartCodec*"),
    "cloth": (
        FFXU + "Runtime/Animation/Cloth*", FFXU + "Runtime/Effects/Cloth*", FFXU + "Runtime/Rooms3D/FloorTris*",
        FFXU + "Runtime/Rooms3D/WalkFloor*", FFXU + "Runtime/WalkModel*",
        FFXU + "Runtime/Shaders/Resources/ClassicCloth*", TESTS + "Cloth*"),
}
USES_PLUGIN = ("core", "multiplayer")
# How many steps the types are followed from a named bucket's tests. 1: the files that declare a type the tests name.
# 2: also the files that declare a type those files, or the bucket's folders in GLOBS, name. The two differ on purpose
# (review R1, M3, over the releases since 298): multiplayer's folders change in nearly every release, so the wider key
# costs it no reuse, and what Runtime/Modding/ calls directly (GameHost, Paths, NativeMethods...) makes it run again.
# For cloth the second step takes in about 420 files in place of 130, and its stamp would have served 7 of 40 releases, not 21.
STEPS = {"multiplayer": 2, "cloth": 1}
# The variables that tests look for, by their names in the test sources: a new one counts without being listed here.
# Strings that only look like one (shader keywords) are never set. WAYLAND_DISPLAY is left out: tools/unity.sh drops it
# where there is no DISPLAY.
VARIABLE = re.compile(r'"(FFXU?_[A-Z0-9_]+|DISPLAY)"')

CORE_CRATE = "ffx-unity-core"
CRATES = (CORE_CRATE, "ffx-import", "ffx-state-cs")  # tools/native.sh's default_crates
NATIVE_COMMON = ("native/Cargo.toml", "native/Cargo.lock", "native/rust-toolchain.toml", "native/test_runner.py",
                 "native/include/*", "docs/upstream/carried-patches.txt", "docs/upstream/*.patch", "tools/native.sh",
                 "tools/ffx-rust-source.sh") + tuple(f"native/{c}/*" for c in CRATES)
PIN = "upstream/ffx-rust"


def die(text: str, code: int = 2):
    print(f"test-buckets: {text}", file=sys.stderr)
    raise SystemExit(code)


def load(name: str, path: Path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    sys.modules[name] = module
    spec.loader.exec_module(module)
    return module


# ---------------------------------------------------------------------------------------------------------- contents
class Contents:
    """Paths and blob ids of part of the checkout: as they are on disk (tree) or as committed (head)."""

    def __init__(self, root: Path, where: str, paths: tuple[str, ...]):
        self.root, self.where, self.ids = root, where, {}
        self._text: dict[str, str] = {}
        if where == "head":
            for entry in self.git("ls-tree", "-r", "-z", "HEAD", "--", *paths).split(b"\0"):
                if entry:
                    meta, name = entry.split(b"\t", 1)
                    self.ids[name.decode("utf-8", "surrogateescape")] = meta.split()[2].decode()
            return
        # tracked and new files alike: an uncommitted file is compiled too. Ignored ones (Library, the plug-in) aren't listed.
        listed = self.git("ls-files", "-z", "--cached", "--others", "--exclude-standard", "--", *paths)
        for name in {n.decode("utf-8", "surrogateescape") for n in listed.split(b"\0") if n}:
            path = root / name
            if path.is_symlink():
                data = os.readlink(path).encode()
            elif path.is_file():
                data = path.read_bytes()
            elif name == PIN:
                if (path / ".git").exists():
                    self.ids[name] = subprocess.run(["git", "-C", str(path), "rev-parse", "HEAD"], check=True,
                                                    capture_output=True, text=True).stdout.strip()
                else:  # not checked out: git would answer with this repository's own HEAD
                    self.ids[name] = self.git("ls-files", "-s", "--", name).split()[1].decode()
                continue
            else:
                continue  # deleted on disk
            self.ids[name] = hashlib.sha1(b"blob %d\0" % len(data) + data).hexdigest()

    def git(self, *args: str, stdin: bytes | None = None) -> bytes:
        return subprocess.run(["git", "-C", str(self.root), *args], check=True, capture_output=True, input=stdin).stdout

    def texts(self, names) -> dict[str, str]:
        wanted = [n for n in names if n not in self._text]
        if self.where == "tree":
            for name in wanted:
                self._text[name] = (self.root / name).read_text(encoding="utf-8-sig", errors="replace")
        elif wanted:
            out = self.git("cat-file", "--batch", stdin="".join(self.ids[n] + "\n" for n in wanted).encode())
            at = 0
            for name in wanted:
                end = out.index(b"\n", at)
                size = int(out[at:end].split()[2])
                self._text[name] = out[end + 1:end + 1 + size].decode("utf-8-sig", "replace")
                at = end + size + 2
        return {n: self._text[n] for n in names}


def matching(ids, globs) -> set[str]:
    rules = re.compile("|".join(fnmatch.translate(g) for g in globs))
    return {n for n in ids if rules.match(n)}


def digest(label: str, ids: dict[str, str], extra=()) -> str:
    h = hashlib.sha256(f"{VERSION}\0{label}\0".encode())
    for name in sorted(ids):
        h.update(name.encode("utf-8", "surrogateescape") + b"\0" + ids[name].encode() + b"\n")
    for line in extra:
        h.update(line.encode() + b"\n")
    return h.hexdigest()[:24]


# --------------------------------------------------------------------------------------------------- C# declarations
TOKEN = re.compile(r'//[^\n]*|/\*.*?\*/|\$?@\$?"(?:[^"]|"")*"|\$"(?:\\.|[^"\\\n])*"|"(?:\\.|[^"\\\n])*"'
                   r"|'(?:\\.|[^'\\\n])+'", re.S)
WORD = re.compile(r"[A-Za-z_]\w*")
DECLARES = re.compile(
    r"\b(?:class|struct|interface|enum|record(?:\s+struct)?)\s+([A-Za-z_]\w*)"
    r"|\bdelegate\s+[\w.<>\[\],? ]+?\s+([A-Za-z_]\w*)\s*(?:<[^>]*>)?\s*\("
    r"|\bnamespace\s+[\w.]+\s*([{;])|([{}])|(;)")
ABOVE_PARTS = re.compile(r'"(docs|native|tools|game)"((?:\s*,\s*"[\w.\-]+")+)')
ABOVE_PATH = re.compile(r'"((?:docs|native|tools|game)/[\w./\-]+)')


def blanked(text: str) -> str:
    """Comments and strings as spaces, newlines kept, so positions and lines stay."""
    return TOKEN.sub(lambda m: re.sub(r"[^\n]", " ", m.group()), text)


def code_words(text: str) -> set[str]:
    # an interpolated string names code in its holes: everything from its first brace on is kept (too much, not too little)
    def keep(m: re.Match) -> str:
        s = m.group()
        return " " + s[s.index("{"):] if s[0] in "$@" and "$" in s[:2] and "{" in s else " "
    return set(WORD.findall(TOKEN.sub(keep, text)))


class Sources:
    """Which C# file declares a type, and which files a file names types of."""

    def __init__(self, texts: dict[str, str]):
        self.words = {name: code_words(text) for name, text in texts.items()}
        self.top, self.nested = collections.defaultdict(set), collections.defaultdict(set)
        for name, text in texts.items():
            stack: list[str | None] = []
            pending = None
            for m in DECLARES.finditer(blanked(text)):
                kind, delegate, space, brace, end = m.groups()
                if kind or delegate:
                    outer = next((s for s in reversed(stack) if s), None)
                    (self.nested[kind or delegate].add((outer, name)) if outer else self.top[kind or delegate].add(name))
                    pending = kind or pending
                elif space == "{" or brace == "{":
                    stack.append(None if space else pending)
                    pending = None
                elif brace == "}" and stack:
                    stack.pop()
                elif end:
                    pending = None

    def named_by(self, name: str) -> set[str]:
        words, found = self.words[name], set()
        for word in words:
            found |= self.top.get(word, set())
            # a nested type counts where its outer type is named too: `Row` alone is not OptionsPanel's
            found |= {f for outer, f in self.nested.get(word, ()) if outer in words}
        return found


# ----------------------------------------------------------------------------------------------------------- EditMode
def name_rule(bucket: str) -> str:
    return CLASS_PREFIX + NAMED[bucket]


def bucket_filter(buckets) -> str:
    """Unity's filter for these buckets. `!` drops every test whose full name matches; several exclusions are and-ed."""
    wanted = set(buckets)
    if "core" in wanted:
        return ";".join("!" + name_rule(b) for b in NAMED if b not in wanted)
    return "|".join(name_rule(b) for b in NAMED if b in wanted)


def bucket_of(full_name: str) -> list[str]:
    named = [b for b in NAMED if re.search(name_rule(b), full_name)]
    return named or ["core"]


class EditMode:
    def __init__(self, root: Path, proven: Path | None, project: str, above: str, plugin: str | None = None,
                 remote: bool = False):
        self.root, self.proven, self.plugin, self.remote = root, proven, plugin, remote
        self.files = Contents(root, project, (PROJECT,))
        self.above_where, self._above = above, None
        checker = load("check_test_filter", HERE / "check-test-filter.py")
        checker.blank = blanked  # the same result on this project's tests, and quick enough to run around every test run
        self.checker = checker
        self.test_files = sorted(n for n in self.files.ids if n.startswith(TESTS) and n.endswith(".cs"))
        self.classes, self.class_files = {}, collections.defaultdict(set)
        for name, text in self.files.texts(self.test_files).items():
            for cls in checker.test_classes(name, text, set(range(text.count("\n") + 1)), True):
                known = self.classes.setdefault(cls.full, cls)
                if known is not cls:
                    known.tests = known.tests + cls.tests  # a partial class
                self.class_files[cls.full].add(name)
        self._sources = None

    def in_bucket(self, bucket: str) -> list[str]:
        return [full for full in self.classes if bucket_of(full) == [bucket]]

    def above_files(self, tests) -> dict[str, str]:
        """The repository files outside the project that these tests name (docs/modding.md, native sources...)."""
        if self._above is None:
            self._above = Contents(self.root, self.above_where, ("docs", "native", "tools", "game"))
        found = {}
        for text in self.files.texts(tests).values():
            named = {"/".join([m.group(1), *re.findall(r'"([^"]+)"', m.group(2))]) for m in ABOVE_PARTS.finditer(text)}
            for path in named | {m.group(1).rstrip("/") for m in ABOVE_PATH.finditer(text)}:
                found |= {n: i for n, i in self._above.ids.items() if n == path or n.startswith(path + "/")}
        return found

    def inputs(self, bucket: str) -> dict[str, str]:
        if bucket == "core":
            return {**self.files.ids, **self.above_files(self.test_files)}
        if self._sources is None:
            code = [n for n in self.files.ids if n.startswith(ASSETS) and n.endswith(".cs") and "/Tests/PlayMode/" not in n]
            self._sources = Sources(self.files.texts(code))
        names = matching(self.files.ids, SHARED_GLOBS + GLOBS[bucket])
        tests = {f for full in self.in_bucket(bucket) for f in self.class_files[full]}
        tests |= {n for n in matching(names, (TESTS + "*.cs",)) if not n.endswith("/RealDataIsolation.cs")}
        todo, seen = list(tests), set(tests)
        while todo:
            for other in self._sources.named_by(todo.pop()) - seen:
                seen.add(other)
                if other.startswith(TESTS) and bucket_of_file(self, other) in (None, bucket):
                    todo.append(other)  # a helper of the tests: what it names is used too
        for _ in range(1, STEPS[bucket]):
            for name in [n for n in names | seen if n in self._sources.words]:
                named = self._sources.named_by(name)
                # the game's code can't use a type of the test assembly: there it is only the same word
                seen |= named if name.startswith(TESTS) else {n for n in named if not n.startswith(TESTS)}
        helpers = [n for n in seen if n.startswith(TESTS)]
        return {**{n: self.files.ids[n] for n in names | seen}, **self.above_files(helpers)}

    def environment(self, bucket: str) -> list[str]:
        """The variables that this bucket's tests look for and that are set here: without them tests skip themselves."""
        if self.remote:
            return ["of another host"]  # it is given none of this machine's, and what it has itself isn't known here
        ours = {f for full in self.in_bucket(bucket) for f in self.class_files[full]}
        helpers = set(self.test_files) - set().union(*self.class_files.values())
        names = {"FFX_GAME_DIR"}  # the runtime looks for the game itself, so a test need not name it
        for text in self.files.texts(sorted(ours | helpers)).values():
            names |= set(VARIABLE.findall(text))
        found = []
        for name in sorted(names):
            value = os.environ.get(name, "")
            if name == "FFX_GAME_DIR":  # the files that tools/find-game.sh asks for
                there = all(os.path.isfile(os.path.join(value, f)) for f in ("FFX.exe", "data/FFX_Data.vbf"))
            else:
                there = not value.startswith("/") or os.path.exists(value)
            if value:
                found.append(name if there else name + " (nothing there)")
        return found

    def key(self, bucket: str) -> str:
        extra = ["filter " + bucket_filter([bucket]), *("variable " + v for v in self.environment(bucket))]
        if bucket in USES_PLUGIN:
            extra.append("plugin " + (self.plugin or plugin_identity(self.root / PLUGIN, self.proven)))
        return digest("editmode " + bucket, self.inputs(bucket), extra)

    def covered(self, value: str) -> list[str]:
        """The buckets that a run with this filter runs whole. Each class must be chosen by its own name: a value
        that reaches only some tests, or some cases of a test, does not run the class."""
        values = [v for v in value.split(";") if v] if value else []
        try:
            includes = [self.checker.Rule(v) for v in values if not v.startswith("!")]
        except re.error:
            return []
        dropped = {v[1:] for v in values if v.startswith("!")}
        ours = {name_rule(b): b for b in NAMED}
        if dropped - set(ours):
            return []  # an exclusion we can't read class by class
        out = {ours[v] for v in dropped}
        found = []
        for bucket in EDITMODE:
            classes = [self.classes[c] for c in self.in_bucket(bucket)]
            if bucket not in out and classes and all(
                    not includes or any(r.hits(n) for r in includes for n in [c.full, *c.outers]) for c in classes):
                found.append(bucket)
        return found

    def missing(self, bucket: str, results: ET.Element) -> list[str]:
        ran = collections.defaultdict(set)
        for case in results.iter("test-case"):
            ran[(case.get("classname") or "").replace("+", ".")].add(case.get("methodname"))
        gone = []
        for full in self.in_bucket(bucket):
            lost = {t for t in self.classes[full].tests if t != "?"} - ran.get(full, set())
            if full not in ran or lost:
                gone.append(full + (": " + ", ".join(sorted(lost)[:3]) if full in ran else ""))
        return gone


def bucket_of_file(mode: EditMode, name: str) -> str | None:
    """The bucket whose test classes a test file holds, or None for a helper file."""
    held = {bucket_of(full)[0] for full, files in mode.class_files.items() if name in files}
    return min(held) if held else None


# ------------------------------------------------------------------------------------------------------------- native
def cfg_test_modules(files: Contents, names) -> set[str]:
    """Source files that only `cargo test` of the library itself compiles: `#[cfg(test)] mod tests;`."""
    declared = re.compile(r'#\[cfg\(test\)\]\s*(?:#\[path\s*=\s*"([\w./]+)"\]\s*)?(?:pub(?:\([^)]*\))?\s+)?mod\s+(\w+)\s*;')
    found = set()
    sources = [n for n in names if n.endswith(".rs") and "/src/" in n]
    for name, text in files.texts(sources).items():
        path = Path(name)
        folder = path.parent if path.stem in ("lib", "main", "mod") else path.with_suffix("")
        for m in declared.finditer(text):
            if m.group(1):  # #[path]: from the folder of the file that says it
                found |= {n for n in names if n == (path.parent / m.group(1)).as_posix()}
                continue
            base = (folder / m.group(2)).as_posix()
            found |= {n for n in names if n in (base + ".rs", base + "/mod.rs") or n.startswith(base + "/")}
    return found


class Native:
    def __init__(self, root: Path, where: str):
        self.root = root
        self.files = Contents(root, where, ("native", "docs/upstream", "tools/native.sh", "tools/ffx-rust-source.sh", PIN))
        self.where = where
        ids = self.files.ids
        self.common = {n for n in matching(ids, NATIVE_COMMON) if not re.search(r"\.md$|/LICENSE", n)}
        self.tests = {}  # the ffx-unity-core test programs, one bucket each
        self.small = []  # the other crates' test programs (unit)
        for name in sorted(ids):
            m = re.fullmatch(r"native/([\w-]+)/tests/(\w+)(?:\.rs|/main\.rs)", name)
            if m and m.group(1) in CRATES:
                if m.group(1) == CORE_CRATE:
                    self.tests[m.group(2)] = name
                else:
                    self.small.append((m.group(1), m.group(2)))
        self.only_tests = cfg_test_modules(self.files, self.common)

    def buckets(self) -> list[str]:
        return ["clippy", "unit", "doc", *self.tests]

    def library(self) -> set[str]:
        """What the plug-in and a test program's copy of the library are built from."""
        return {n for n in self.common if not re.match(r"native/[\w-]+/tests/.*\.rs$", n)} - self.only_tests

    def inputs(self, bucket: str) -> dict[str, str]:
        ids = self.files.ids
        if bucket in self.tests:
            main = self.tests[bucket]
            own = {main}
            folder = f"native/{CORE_CRATE}/tests/"
            if main.endswith("/main.rs"):
                own |= {n for n in ids if n.startswith(main[:-len("main.rs")])}
            text = self.files.texts([main])[main]
            if "#[path" in text or "include!" in text:  # it may take in any file of the folder
                own |= {n for n in ids if n.startswith(folder)}
            for m in re.finditer(r"(?m)^\s*(?:pub\s+)?mod\s+(\w+)\s*;", text):
                own |= {n for n in ids if n == f"{folder}{m.group(1)}.rs" or n.startswith(f"{folder}{m.group(1)}/")}
            names, read = self.library() | own, own
        elif bucket == "plugin":
            names, read = self.library(), set()
        else:
            names = set(self.common)
            if bucket != "clippy":  # unit and doc neither build nor read the ffx-unity-core test programs
                names -= {n for n in names if re.match(rf"native/{CORE_CRATE}/tests/.*\.rs$", n)}
            read = names
        found = {n: ids[n] for n in names}
        found[PIN] = ids[PIN]
        found.update(self.read_by(read))
        return found

    def read_by(self, names) -> dict[str, str]:
        """Files of the repository that these sources open at run time (the generated C# bindings, a mod's Lua)."""
        sources = [n for n in names if n.endswith(".rs")]
        named = set()
        for text in self.files.texts(sources).values():
            named |= set(re.findall(r'"[^"\n]*?((?:unity/FFXUnity|docs|tools|game)/[\w./\-]+\.\w+)"', text))
        return Contents(self.root, self.where, tuple(sorted(named))).ids if named else {}

    def key(self, bucket: str) -> str:
        return digest("native " + bucket, self.inputs(bucket))


def plugin_identity(plugin: Path, proven: Path | None) -> str:
    """The installed plug-in as an input: the sources it was built from where a build recorded them (two checkouts'
    builds of one source differ in a few path bytes), its own bytes otherwise."""
    if not plugin.is_file():
        return "none"
    sha = hashlib.sha256(plugin.read_bytes()).hexdigest()
    try:
        return "sources " + (proven / f"plugin-{sha[:32]}").read_text().split()[0]
    except (OSError, IndexError, TypeError):
        return "bytes " + sha


# ------------------------------------------------------------------------------------------------------------- stamps
def write(proven: Path, name: str, text: str) -> None:
    proven.mkdir(parents=True, exist_ok=True)
    part = proven / f".{name}.{os.getpid()}"
    part.write_text(text + "\n")
    part.replace(proven / name)


def head(root: Path) -> str:
    return subprocess.run(["git", "-C", str(root), "rev-parse", "--short", "HEAD"], capture_output=True, text=True).stdout.strip() or "?"


def now() -> str:
    return datetime.datetime.now().astimezone().isoformat(timespec="seconds")


def pairs(text: str) -> dict[str, str]:
    return dict(line.split() for line in text.splitlines() if line.strip())


def is_failed(element: ET.Element) -> bool:
    return (element.get("result") or "").startswith("Failed")  # "Failed(Child)" on a run


def run_failed(run: ET.Element) -> bool:
    """Whether a run failed. Its `failed` count is of test cases only: a fixture's OneTimeTearDown that fails
    (RealDataIsolation: the run changed the real data folder) fails its suite and the run and leaves the count at 0.
    `Passed` is not asked for: a green run with ignored tests says `Skipped:Ignored`."""
    return run.get("failed") != "0" or is_failed(run) or any(is_failed(s) for s in run.iter("test-suite"))


def failed_by_themselves(run: ET.Element) -> list[ET.Element]:
    """Suites whose failure is no test's: in their clean-up, or with no failed test in them to run again. A run that says
    Failed with nothing failed in it counts too."""
    if run_failed(run) and not any(is_failed(e) for e in run.iter() if e is not run):
        return [run]
    return [s for s in run.iter("test-suite")
            if is_failed(s) and (s.get("site") == "TearDown" or not any(is_failed(c) for c in s.iter("test-case")))]


def say_failed_by_themselves(run: ET.Element) -> bool:
    found = failed_by_themselves(run)
    # the suites around one only pass its failure on (site Child)
    for suite in [s for s in found if s.get("site") != "Child"] or found[:1]:
        lines = (suite.findtext("failure/message") or "no message").strip().splitlines()
        said = next((line for line in lines if line.startswith("TearDown")), lines[0])
        print(f"FAIL: {suite.get('fullname') or 'the run'} failed by itself, not one of its tests: {said.strip()[:300]}",
              file=sys.stderr)
    return bool(found)


def read_results(path: str) -> ET.Element | None:
    try:
        run = ET.parse(path).getroot()
    except (OSError, ET.ParseError) as error:
        print(f"the results can't be read ({error}): {path}", file=sys.stderr)
        return None
    return run if run.tag == "test-run" else None


def prove_editmode(args) -> int:
    before = pairs(args.before)
    if not before:
        return 0
    try:
        run = ET.parse(args.results).getroot()
    except (OSError, ET.ParseError) as error:
        print(f"EditMode: no stamp: the results can't be read ({error})")
        return 0
    counts = {k: int(run.get(k) or 0) for k in ("total", "passed", "failed", "inconclusive", "skipped")}
    bad = [c.get("fullname") for c in run.iter("test-case") if c.get("result") not in ("Passed", "Skipped")]
    if run.tag != "test-run" or counts["total"] == 0 or counts["inconclusive"] or bad or run_failed(run):
        print(f"EditMode: no stamp: {counts['failed']} failed, {counts['inconclusive']} inconclusive of {counts['total']}, "
              f"the run's result is {run.get('result')}")
        return 0
    mode = EditMode(args.root, args.proven, args.project, args.above, remote=args.remote)
    covered = mode.covered(args.filter)
    for bucket, key in before.items():
        gone = mode.missing(bucket, run)
        if bucket not in covered or gone:
            print(f"EditMode {bucket}: no stamp: the run left out {len(gone)} of its classes ({'; '.join(gone[:3])})")
        elif mode.key(bucket) != key:
            print(f"EditMode {bucket}: no stamp: its inputs changed during the run")
        else:
            write(args.proven, f"editmode-{bucket}-{key}", f"{head(args.root)} {now()} {args.results} "
                  + " ".join(f"{k}={v}" for k, v in counts.items()))
            print(f"EditMode {bucket} passed: stamp {args.proven / f'editmode-{bucket}-{key}'}")
    return 0


def prove_native(args) -> int:
    before = pairs(args.before)
    native = Native(args.root, "tree")
    passed = set()
    if args.clippy:
        passed.add("clippy")
    if args.doc:
        passed.add("doc")
    if args.manifest:
        runner = load("test_runner", args.root / "native/test_runner.py")
        tests = json.loads(Path(args.manifest).read_text())["tests"]
        failed = set(Path(args.failures).read_text().split("\n")) - {""} if args.failures else set()
        ran = set()
        for test in tests:
            selector = runner.target_selector(test)
            if selector in failed:
                if args.fail_fast:
                    break  # the targets after it were never started
                continue
            crate = Path(test["cwd"]).name
            kinds = test["target"].get("kind", [])
            kind = "test" if "test" in kinds else "bin" if "bin" in kinds else "lib"
            ran.add((crate, kind, test["target"].get("name") if kind != "lib" else ""))
        passed |= {t for t in native.tests if (CORE_CRATE, "test", t) in ran}
        unit = {(c, "test", t) for c, t in native.small}
        for crate in CRATES:
            if f"native/{crate}/src/lib.rs" in native.files.ids:
                unit.add((crate, "lib", ""))
        programs = {c for c in CRATES if f"native/{c}/src/main.rs" in native.files.ids}
        if unit <= ran and programs <= {c for c, kind, _ in ran if kind == "bin"}:
            passed.add("unit")
    for bucket in sorted(passed & set(before)):
        if native.key(bucket) != before[bucket]:
            print(f"native {bucket}: no stamp: its inputs changed during the run")
            continue
        write(args.proven, f"native-{bucket}-{before[bucket]}", f"{head(args.root)} {now()}")
        print(f"native {bucket} passed: stamp native-{bucket}-{before[bucket]}")
    return 0


def native_args(native: Native, wanted: list[str]) -> list[str]:
    """Argument lines for `tools/native.sh test linux`, one a run."""
    lines, programs = [], [b for b in native.tests if b in wanted]
    if set(native.buckets()) - {"clippy"} <= set(wanted):
        return ["--no-fail-fast"]
    choice = []
    if "unit" in wanted:
        choice = [f"-p {c}" for c in CRATES] + ["--lib", "--bins"] + [f"--test {t}" for _, t in native.small]
    elif programs:
        choice = [f"-p {CORE_CRATE}"]
    if choice:
        lines.append(" ".join(["--no-fail-fast", *choice, *(f"--test {t}" for t in programs)]))
    if "doc" in wanted:
        lines.append("--doc")
    return lines


def suite(args):
    if args.suite == "editmode":
        plugin = "sources " + Native(args.root, args.project).key("plugin") if args.plugin_as_built else None
        return EditMode(args.root, args.proven, args.project, args.above, plugin, args.remote), list(EDITMODE)
    native = Native(args.root, args.project)
    return native, native.buckets()


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    parser.add_argument("--root", type=Path, default=HERE.parent)
    parser.add_argument("--proven", type=Path)
    parser.add_argument("--project", choices=("head", "tree"), default="tree", help="contents of the project or the crates")
    parser.add_argument("--above", choices=("head", "tree"), default="tree", help="contents of the files above the project")
    parser.add_argument("--plugin-as-built", action="store_true",
                        help="EditMode keys with the plug-in that these sources build, whatever is installed now")
    parser.add_argument("--remote", action="store_true",
                        help="the EditMode tests run on another host (FFXU_UNITY_HOST), without this machine's variables")
    commands = parser.add_subparsers(dest="command", required=True)
    for name in ("list", "keys", "status", "inputs"):
        sub = commands.add_parser(name)
        sub.add_argument("suite", choices=("editmode", "native"))
        if name in ("keys", "inputs"):
            sub.add_argument("buckets", nargs="*" if name == "keys" else 1)
    commands.add_parser("filter").add_argument("buckets")
    commands.add_parser("begin-editmode").add_argument("--filter", default="")
    sub = commands.add_parser("prove-editmode")
    for option in ("--filter", "--results", "--before"):
        sub.add_argument(option, default="")
    for name in ("judge", "failed-tests"):
        commands.add_parser(name).add_argument("results")
    sub = commands.add_parser("prove-native")
    for option in ("--before", "--manifest", "--failures"):
        sub.add_argument(option, default="")
    for option in ("--doc", "--clippy", "--fail-fast"):
        sub.add_argument(option, action="store_true")
    commands.add_parser("plugin-key")
    commands.add_parser("plugin-current")
    sub = commands.add_parser("prove-plugin")
    sub.add_argument("--before", required=True)
    sub.add_argument("--plugin", type=Path, required=True)
    commands.add_parser("native-args").add_argument("buckets", nargs="+")
    commands.add_parser("coverage")
    args = parser.parse_args(argv)
    args.root = args.root.resolve()
    if args.proven is None and args.command in ("status", "prove-editmode", "prove-native", "prove-plugin", "plugin-current"):
        die("--proven DIR is needed")

    if args.command == "filter":
        wanted = args.buckets.split(",")
        if not set(wanted) <= set(EDITMODE):
            die(f"unknown bucket in {args.buckets!r} (there are {', '.join(EDITMODE)})")
        print(bucket_filter(wanted))
    elif args.command in ("list", "keys", "inputs", "status"):
        mode, names = suite(args)
        chosen = getattr(args, "buckets", None) or names
        if not set(chosen) <= set(names):
            die(f"unknown {args.suite} bucket in {' '.join(chosen)} (there are {', '.join(names)})")
        for name in chosen:
            if args.command == "list":
                print(name)
            elif args.command == "keys":
                print(name, mode.key(name))
            elif args.command == "inputs":
                print("\n".join(sorted(mode.inputs(name))))
            else:
                stamp = args.proven / f"{args.suite}-{name}-{mode.key(name)}"
                if stamp.is_file():
                    print(name, "proven", "passed on these contents: " + " ".join(stamp.read_text().split()[:2]))
                else:
                    having = mode.environment(name) if args.suite == "editmode" else []
                    print(name, "run", "no passing run on these contents" + (" with " + ", ".join(having) if having else ""))
    elif args.command == "judge":
        run = read_results(args.results)
        if run is None or run_failed(run):
            if run is not None:
                say_failed_by_themselves(run)
            return 1
    elif args.command == "failed-tests":
        run = read_results(args.results)
        if run is None or say_failed_by_themselves(run):
            return 1
        print("\n".join(c.get("fullname") for c in run.iter("test-case") if is_failed(c)))
    elif args.command == "begin-editmode":
        mode = EditMode(args.root, args.proven, args.project, args.above, remote=args.remote)
        for name in mode.covered(args.filter):
            print(name, mode.key(name))
    elif args.command == "prove-editmode":
        return prove_editmode(args)
    elif args.command == "prove-native":
        return prove_native(args)
    elif args.command == "plugin-key":
        print(Native(args.root, args.project).key("plugin"))
    elif args.command == "prove-plugin":
        if Native(args.root, "tree").key("plugin") == args.before:
            sha = hashlib.sha256(args.plugin.read_bytes()).hexdigest()
            write(args.proven, f"plugin-{sha[:32]}", f"{args.before} {head(args.root)} {now()}")
    elif args.command == "plugin-current":
        # exit 0: the installed plug-in is a recorded build of these sources
        key = Native(args.root, args.project).key("plugin")
        return 0 if plugin_identity(args.root / PLUGIN, args.proven) == "sources " + key else 1
    elif args.command == "native-args":
        print("\n".join(native_args(Native(args.root, args.project), args.buckets)))
    elif args.command == "coverage":
        mode = EditMode(args.root, None, args.project, args.above)
        wrong = {c: bucket_of(c) for c in mode.classes if len(bucket_of(c)) != 1}
        chosen = {b: mode.covered(bucket_filter([b])) for b in EDITMODE}
        for name in EDITMODE:
            print(f"{name}: {len(mode.in_bucket(name))} classes, {sum(len(mode.classes[c].tests) for c in mode.in_bucket(name))} test methods")
        print(f"all: {len(mode.classes)} classes")
        if wrong or any(chosen[b] != [b] for b in EDITMODE) or sum(len(mode.in_bucket(b)) for b in EDITMODE) != len(mode.classes):
            die(f"the buckets don't split the test classes: {wrong or chosen}", 1)
    return 0


if __name__ == "__main__":
    sys.exit(main())
