#!/usr/bin/env python3
"""Source scan for a class of exit-status bugs (lane B566): a `cond && cmd` list that is the last command of a
function, of an if/else branch, of a loop body or of a case branch.

Under `set -e` such a list ends the script when its condition is false: the list is the value of the block, the
block's value is the function's, and a function's non-zero status is a failed command (`main; ...` is not special:
a failing last command of a case branch that ends main sets the script's exit status). A `[[ -n $x ]] && do` in
the middle of a block is fine (the next command is the block's value), and so is `a && b || c`.

Usage: and_tail_scan.py FILE...   Exit 1 and print each offender as FILE:LINE: TEXT.
"""
import re
import sys

OPENERS = {"if", "for", "while", "until", "case", "{"}
TAILS = ("}", "fi", "done", "esac", "else", "elif", ";;", ";&", ";;&", ")")


def code_part(line):
    """The line without its comment (a # that starts a word, outside quotes)."""
    out, quote, i = [], "", 0
    while i < len(line):
        c = line[i]
        if quote:
            if c == quote and line[i - 1] != "\\":
                quote = ""
            out.append(c)
        elif c in "'\"":
            quote = c
            out.append(c)
        elif c == "\\" and i + 1 < len(line):
            out.append(line[i:i + 2])
            i += 1
        elif c == "#" and (i == 0 or line[i - 1] in " \t;$&|("):
            break
        else:
            out.append(c)
        i += 1
    return "".join(out)


def statements(code):
    """Split one line's code into top-level statements (on ; and newlines), with the text that follows each."""
    parts, depth, cur = [], 0, []
    i = 0
    while i < len(code):
        c = code[i]
        if c in "'\"":
            j = i + 1
            while j < len(code) and code[j] != c:
                j += 2 if code[j] == "\\" else 1
            cur.append(code[i:j + 1])
            i = j + 1
            continue
        if c in "([{":
            depth += 1
        elif c in ")]}" and depth > 0:     # a case item's `pattern)` has no opening: it must not go below 0
            depth -= 1
        if c == ";" and depth == 0:
            parts.append("".join(cur))
            cur = []
        else:
            cur.append(c)
        i += 1
    parts.append("".join(cur))
    return parts


def scan(text):
    """Yield (line number, line) for every cond && cmd list that ends its block."""
    lines = text.split("\n")
    heredoc = None
    stripped = []
    for n, line in enumerate(lines, 1):
        if heredoc is not None:
            if line.strip() == heredoc:
                heredoc = None
            stripped.append("")
            continue
        code = code_part(line)
        m = re.search(r"<<-?\s*(['\"]?)([A-Za-z_][A-Za-z0-9_]*)\1", code)
        if m:
            heredoc = m.group(2)
        stripped.append(code)
    for n, code in enumerate(stripped, 1):
        if "&&" not in code:
            continue
        for stmt in statements(code):
            # A list `A && B` (more tests allowed) that has no `||` fallback after its last &&.
            if "&&" not in stmt:
                continue
            depth = 0
            toplevel_and = [m.start() for m in re.finditer(r"&&", stmt)
                            if depth_of(stmt, m.start()) == 0]
            if not toplevel_and:
                continue
            last = toplevel_and[-1]
            if re.search(r"\|\|", stmt[last:]):
                continue            # a && b || c: the list never fails
            tail = stmt[last + 2:].strip()
            if not tail or tail.startswith(("return", "exit", "break", "continue")):
                continue            # `cond && return 0` is a value by design, and never a failing one
            after = code.split(stmt, 1)[1].strip() if stmt in code else ""
            if after.startswith(TAILS):
                yield n, lines[n - 1]
                continue
            # The next line's first word closes the block this list is the last command of.
            for m in range(n, len(stripped)):
                nxt = stripped[m].strip()
                if not nxt:
                    continue
                if nxt.startswith(TAILS):
                    yield n, lines[n - 1]
                break


def depth_of(stmt, pos):
    depth = 0
    i = 0
    while i < pos:
        c = stmt[i]
        if c in "'\"":
            j = i + 1
            while j < len(stmt) and stmt[j] != c:
                j += 2 if stmt[j] == "\\" else 1
            i = j + 1
            continue
        if c in "([{":
            depth += 1
        elif c in ")]}" and depth > 0:
            depth -= 1
        i += 1
    return depth


def main():
    bad = 0
    for path in sys.argv[1:]:
        with open(path, encoding="utf-8") as f:
            for n, line in scan(f.read()):
                print(f"{path}:{n}: {line.strip()}")
                bad += 1
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
