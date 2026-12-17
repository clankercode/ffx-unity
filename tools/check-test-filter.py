#!/usr/bin/env python3
"""Check that a lane's EditMode filter selects every test class the lane changed (lane B492).

Lane B461's filter left out one of its own test files, so four of its five new tests never ran. This lists the C#
test classes that gained lines on the branch (new, modified, staged or not yet in the index) since --base, and
fails when the given filter would not run all of their tests.

The filter is read the way `tools/unity.sh test EditMode "<filter>"` hands it to Unity's Test Framework:
  - it is one value (Unity splits values on `;`, and a value starting with `!` excludes);
  - a value `^name$` with nothing but plain characters in it is an exact full name; anything else (a dot counts)
    is a regular expression that has to be contained in a name (`MessagePages` runs `FFXU.Tests.MessagePagesTests`);
  - every test is asked on its own: an inclusion reaches a test by its own full name or by the full name of a
    class it is nested in, an exclusion (`!`) drops it by its own full name only.

It fails when the filter leaves any changed test class out, not only when it selects none of them: lane B461's
filter selected its other new classes and still skipped one.

Usage:
  tools/check-test-filter.py [--base ffxu-dev] [--repo DIR] [FILTER]
With FILTER: exit 0 it selects every changed test class, 1 it leaves any out (each listed as MISSED).
Without: the list only. Exit 2 on a filter Unity could not read, an unknown base or git failing.

Known limits: a test class that takes its tests from a base class is listed only when the base itself
changed, and a partial one only by the parts that hold its test attributes (a part with only helpers is not).
"""
from __future__ import annotations

import argparse
import bisect
import json
import re
import subprocess
import sys
from pathlib import Path

CLASS = re.compile(r"(?<![@\w.])class\s+([A-Za-z_]\w*)")
NAMESPACE = re.compile(r"(?<![@\w.])namespace\s+([A-Za-z_][\w.]*)")
TEST_ATTRIBUTE = re.compile(r"\[\s*(?:[A-Za-z_][\w.]*\.)?(?:Test|UnityTest|TestCase|TestCaseSource)\b")
METHOD = re.compile(r"\s*(?:[A-Za-z_][\w.<>\[\],]*\s+)*([A-Za-z_]\w*)\s*(?:<[^<>]*>)?\s*\(")
ATTRIBUTE_LINE = re.compile(r"\s*\[[^\]]*\]\s*$")
NEXT_ATTRIBUTE = re.compile(r"\s*\[")
HUNK = re.compile(r"@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@")


class TestClass:
    def __init__(self, path: str, full: str, outers: list[str], tests: list[str], gained: set[int], new_file: bool):
        self.path, self.full, self.outers = path, full, outers  # outers: the classes it is nested in, outermost last
        self.tests, self.gained, self.new_file = tests, gained, new_file

    def describe(self) -> str:
        where = "a new file" if self.new_file else f"+{len(self.gained)} lines"
        plural = "s" if len(self.tests) != 1 else ""
        return f"{self.full} ({Path(self.path).name}, {where}, {len(self.tests)} test{plural})"


class Rule:
    """One filter value, read as Unity's RuntimeTestRunnerFilter.OptimizedGroupFilter reads it."""

    def __init__(self, value: str):
        plain = len(value) >= 2 and value[0] == "^" and value[-1] == "$" and re.escape(value[1:-1]) == value[1:-1]
        self.exact = value[1:-1] if plain else None
        self.pattern = None if plain else re.compile(value)

    def hits(self, name: str) -> bool:
        return name == self.exact if self.exact is not None else self.pattern.search(name) is not None


def blank(text: str) -> str:
    """C# source with its comments, strings and chars blanked, newlines kept: only code is left to scan."""
    out = list(text)
    stack: list[list] = []  # in an interpolation hole: ['code', braces open]; in a string: ['str', verbatim, $]
    i, n = 0, len(text)
    while i < n:
        frame = stack[-1] if stack else None
        c = text[i]
        if frame is not None and frame[0] == "str":
            if c == '"':
                if frame[1] and text.startswith('""', i):  # a verbatim string's quote
                    out[i] = out[i + 1] = " "
                    i += 2
                    continue
                out[i] = " "
                i += 1
                stack.pop()
            elif c == "\\" and not frame[1]:  # an escape (its newline, if any, stays for the line count)
                out[i] = " "
                if i + 1 < n and text[i + 1] != "\n":
                    out[i + 1] = " "
                i += 2
            elif frame[2] and c == "{":
                if text.startswith("{{", i):  # a literal brace
                    out[i] = out[i + 1] = " "
                    i += 2
                    continue
                out[i] = " "
                i += 1
                stack.append(["code", 0])
            else:
                if c != "\n":
                    out[i] = " "
                i += 1
        elif text.startswith("//", i):
            while i < n and text[i] != "\n":
                out[i] = " "
                i += 1
        elif text.startswith("/*", i):
            while i < n and not text.startswith("*/", i):
                if text[i] != "\n":
                    out[i] = " "
                i += 1
            if i < n:
                out[i] = out[i + 1] = " "
                i += 2
        elif c in "$@":  # a string's prefix: $"...", @"..." or $@"..."
            j = i
            while j < n and text[j] in "$@":
                j += 1
            if j < n and text[j] == '"' and j - i <= 2:
                prefix = text[i:j]
                for k in range(i, j + 1):
                    out[k] = " "
                i = j + 1
                stack.append(["str", "@" in prefix, "$" in prefix])
            else:
                i += 1
        elif c == '"':
            out[i] = " "
            i += 1
            stack.append(["str", False, False])
        elif c == "'":
            out[i] = " "
            i += 1
            if i + 1 < n and text[i] == "\\":
                out[i] = out[i + 1] = " "
                i += 2
            elif i < n:
                out[i] = " "
                i += 1
            if i < n and text[i] == "'":
                out[i] = " "
                i += 1
        elif frame is not None and c == "{":
            frame[1] += 1
            i += 1
        elif frame is not None and c == "}" and frame[1] == 0:  # the hole's end: back to the string
            out[i] = " "
            i += 1
            stack.pop()
        elif frame is not None and c == "}":
            frame[1] -= 1
            i += 1
        else:
            i += 1
    return "".join(out)


def pairs(code: str, symbols: str) -> dict[int, int]:
    """For each opening bracket, the index of the one that closes it."""
    found, stack = {}, []
    for m in re.finditer(f"[{re.escape(symbols)}]", code):
        if m.group() == symbols[0]:
            stack.append(m.start())
        elif stack:
            found[stack.pop()] = m.start()
    return found


def test_classes(path: str, text: str, added: set[int], new_file: bool) -> list[TestClass]:
    code = blank(text)
    lines = code.split("\n")
    newlines = [i for i, c in enumerate(text) if c == "\n"]
    braces, brackets = pairs(code, "{}"), pairs(code, "[]")

    def line(index: int) -> int:
        return bisect.bisect_right(newlines, index)

    spans = []  # (where the keyword starts, body opening, body closing, name, kind)
    for pattern, kind in ((NAMESPACE, "namespace"), (CLASS, "class")):
        for m in pattern.finditer(code):
            opening = m.end()
            while opening < len(code) and code[opening] not in "{;":
                opening += 1
            if opening >= len(code):
                continue
            closing = braces.get(opening, len(code) - 1) if code[opening] == "{" else len(code)
            spans.append((m.start(), opening, closing, m.group(1), kind))
    classes = [dict(start=s, opening=o, closing=c, name=n, tests=[]) for s, o, c, n, k in spans if k == "class"]

    def around(index: int, kind: str) -> list[str]:
        return [n for s, _, c, n, k in sorted(spans) if k == kind and s < index < c]

    def full_name(name: str, index: int) -> str:
        parts = [part for n in around(index, "namespace") for part in n.split(".")] + around(index, "class")
        return ".".join(parts + [name])

    found = []
    for cls in classes:
        inner = [c for c in classes if c is not cls and c["start"] > cls["opening"] and c["closing"] < cls["closing"]]
        for attribute in TEST_ATTRIBUTE.finditer(code, cls["opening"], cls["closing"]):
            if any(c["opening"] < attribute.start() < c["closing"] for c in inner):
                continue  # a nested class's
            at = brackets[attribute.start()] + 1
            while (more := NEXT_ATTRIBUTE.match(code, at)):
                at = brackets[more.end() - 1] + 1
            method = METHOD.match(code, at)
            cls["tests"].append(method.group(1) if method else "?")
        first = line(cls["start"])
        while first > 0 and ATTRIBUTE_LINE.match(lines[first - 1]):
            first -= 1  # a class's own attribute lines (as [TestFixture]) stand above `class`
        last = line(cls["closing"])
        gained = {n for n in added if first <= n <= last}
        if cls["tests"] and any(lines[n].strip() for n in gained):
            outers = [full_name(name, start) for start, _, closing, name, kind in sorted(spans)
                      if kind == "class" and start < cls["start"] < closing]
            found.append(TestClass(path, full_name(cls["name"], cls["start"]), outers, cls["tests"], gained, new_file))
    return found


def gained_lines(repo: Path, base: str) -> dict[str, tuple[set[int], bool]]:
    """Per changed C# file since the merge-base: the line numbers added, and whether the file is new."""
    def git(*args: str) -> str:
        # review (lane B492): the user's diff settings (noprefix, mnemonicPrefix, colour, quoted paths, renames)
        # changed the `+++ b/` line parsed below, so files were skipped and a filter passed; pin them here
        return subprocess.run(["git", "-C", str(repo), "-c", "core.quotePath=false", *args], check=True,
                              capture_output=True, text=True, encoding="utf-8", errors="replace").stdout

    merge_base = git("merge-base", base, "HEAD").strip()
    changed: dict[str, tuple[set[int], bool]] = {}
    path, pending, number, was_empty = None, None, 0, False
    for line in git("diff", "-U0", "--no-color", "--no-ext-diff", "--no-renames", "--src-prefix=a/",
                         "--dst-prefix=b/", merge_base, "--", "*.cs").split("\n"):
        if pending is not None:  # a hunk's body: [old lines left, new lines left]
            if not line.startswith("\\"):  # "\ No newline at end of file" is neither side's line
                if line.startswith("-"):
                    pending[0] -= 1
                else:  # an added or a context line (a context line's space may be stripped)
                    if line.startswith("+"):
                        changed[path][0].add(number)
                    number += 1
                    pending[1] -= 1
                    if not line.startswith("+"):
                        pending[0] -= 1
            if pending[0] <= 0 and pending[1] <= 0:
                pending = None
        elif line.startswith("diff --git "):
            path, was_empty = None, False
        elif line.startswith("--- "):
            was_empty = line.strip() == "--- /dev/null"
        elif line.startswith("+++ "):
            path = line[6:].rstrip("\t") if line.startswith("+++ b/") else None
            if path is not None and path.startswith('"'):  # a name git still quotes (a quote, a control character)
                path = unquote(path[1:-1])
            if path is not None:
                changed[path] = (set(), was_empty)
        else:
            hunk = HUNK.match(line)
            if hunk and path is not None:
                old, old_count, new, new_count = (int(g) if g else 1 for g in hunk.groups())
                pending, number = [old_count, new_count], new - 1
    for path in git("ls-files", "-z", "--others", "--exclude-standard", "--", "*.cs").split("\0"):
        if path:  # a file not in the index yet: every line is new
            try:
                count = (repo / path).read_text(encoding="utf-8-sig", errors="replace").count("\n")
            except OSError:
                continue
            changed[path] = (set(range(count + 1)), True)
    return {path: lines for path, lines in changed.items() if lines[0] and edit_mode(repo, path)}


def unquote(quoted: str) -> str:
    """A path as git quotes it (C escapes, octal bytes) back to its UTF-8 text."""
    raw, i = bytearray(), 0
    while i < len(quoted):
        if quoted[i] == "\\" and i + 1 < len(quoted):
            if quoted[i + 1] in "01234567":
                raw.append(int(quoted[i + 1:i + 4], 8))
                i += 4
                continue
            raw += {"n": b"\n", "t": b"\t", "a": b"\a", "b": b"\b", "f": b"\f", "r": b"\r", "v": b"\v"}.get(
                quoted[i + 1], quoted[i + 1].encode())
            i += 2
            continue
        raw += quoted[i].encode()
        i += 1
    return raw.decode("utf-8", "replace")


def edit_mode(repo: Path, path: str) -> bool:
    """Whether `tools/unity.sh test EditMode` can run the file's tests (review, lane B492): its nearest assembly
    definition is Editor-only. A PlayMode assembly's tests never run there, so they are not counted for or against an
    EditMode filter. A file under no assembly definition counts (it is checked rather than skipped)."""
    folder = (repo / path).parent
    while True:
        for asmdef in sorted(folder.glob("*.asmdef")):
            try:
                platforms = json.loads(asmdef.read_text(encoding="utf-8-sig")).get("includePlatforms") or []
            except (OSError, ValueError, AttributeError):
                return True
            return "Editor" in platforms
        if folder == repo or folder.parent == folder:
            return True
        folder = folder.parent


def selected(cls: TestClass, includes: list[Rule], excludes: list[Rule]) -> tuple[bool, list[str]]:
    """Whether the filter runs all of the class's tests, and the tests it leaves out when it does not."""

    def runs(test: str) -> bool:
        # Unity asks the filter about every test on its own. An inclusion reaches a test by its own full name or by
        # the full name of a class it is nested in; an exclusion drops it by its own full name only (checked in the
        # editor, lane B492: `^Ns.Class$;!OneTest` runs the class without that test, `Class|!^Ns.Class$` runs them all)
        own = f"{cls.full}.{test}"
        return (not includes or any(rule.hits(name) for rule in includes for name in [own, cls.full, *cls.outers])) \
            and not any(rule.hits(own) for rule in excludes)

    left_out = [test for test in cls.tests if not runs(test)]
    return not left_out, left_out


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description="Check that an EditMode filter selects every test class the lane changed.")
    parser.add_argument("filter", nargs="?", help='as given to tools/unity.sh test EditMode "<filter>"')
    parser.add_argument("--base", default="ffxu-dev", help="the branch this one is to land on (default ffxu-dev)")
    parser.add_argument("--repo", default=".", help="the git repository to read (default the current folder)")
    args = parser.parse_args(argv)
    values = args.filter.split(";") if args.filter else []
    try:
        includes = [Rule(value) for value in values if not value.startswith("!")]
        excludes = [Rule(value[1:]) for value in values if value.startswith("!")]
    except re.error as error:
        print(f"check-test-filter: cannot read the filter as Unity would: {error}", file=sys.stderr)
        return 2
    repo = Path(args.repo).resolve()
    try:
        classes = []
        for path, (added, new_file) in gained_lines(repo, args.base).items():
            source = (repo / path).read_text(encoding="utf-8-sig", errors="replace")
            classes += test_classes(path, source, added, new_file)
    except subprocess.CalledProcessError as error:
        print(f"check-test-filter: git {error.cmd[3]} failed: {error.stderr.strip()}", file=sys.stderr)
        return 2
    except OSError as error:
        print(f"check-test-filter: {error}", file=sys.stderr)
        return 2
    if not classes:
        print(f"no test class gained lines on this branch (base {args.base})")
        return 0
    print(f"test classes with lines added on this branch (base {args.base}, {len(classes)}):")
    missed = []
    for cls in classes:
        chosen, left_out = True, []
        if args.filter is not None:
            chosen, left_out = selected(cls, includes, excludes)
            if not chosen:
                missed.append(cls)
        label = "selected" if chosen else "MISSED  "
        print(f"  {label}  {cls.describe()}" if args.filter is not None else f"  {cls.describe()}")
        if left_out:
            print(f"            its tests it leaves out: {', '.join(left_out)}")
    if args.filter is None:
        return 0
    if missed:
        print(f'check-test-filter: FAIL "{args.filter}" leaves out {len(missed)} of {len(classes)}: '
              + ", ".join(cls.full for cls in missed))
        return 1
    print(f'check-test-filter: ok "{args.filter}" selects all {len(classes)}')
    return 0


if __name__ == "__main__":
    sys.exit(main())
