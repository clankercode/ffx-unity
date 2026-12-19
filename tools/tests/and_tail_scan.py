#!/usr/bin/env python3
"""Source scan for a class of exit-status bugs (lane B566): a `cond && cmd` list that is the last command of a
function, directly or through the blocks it ends (an if branch, a loop body, a case arm, a group, a subshell).

Under `set -e` the list itself does not end the script when its condition is false (it is not the command after the
final `&&`), but its status is the value of the block it ends, that value is the value of the block around it when
the first block is its last command, and a function whose value it is returns it: a failed command for whoever calls
the function (`main` as the script's last command is no exception). So what follows matters: the list is harmless
when a command comes after the block it ends (`for ...; do a && b; done; return 0`), as it is in the middle of a
block, and so is `a && b || c`.

What counts as one list (review of B566): the statement it is part of, read as bash reads it. A line that ends in a
backslash, in `&&`, `||` or `|`, or inside a string still open, goes on with the next (`a && \\` then `b`, and
`a &&` then `b`, are one list); a word in quotes is a word (`"a && b"`, `'else'`); and a block closer is a word
(`fi` closes, `filter_args=` opens nothing). A block may close later on the same line (`if c; then a && b; fi`,
`f() { a && b; }`). When the list's last command is itself a block (`a && {` ... `}`, `a && if` ... `fi`), the list
ends where that block ends. A list inside a group or a subshell that is the whole statement (`( a && b )`,
`{ a && b; }`) ends that statement as well.

A function that spans lines is known by its last line: a `}` (or the `)` of a body in a subshell) that starts a
line unindented.

Not seen (rare, and a block's own last command is meant to be its value there): a `[[ ... ]]`, an `(( ... ))` or
another plain command that ends a block, a list nested inside a block that is only part of its statement
(`( a && b; c )`), and the script's own last line when no block closes after it. Heredoc bodies are skipped.

Usage: and_tail_scan.py FILE...   Exit 1 and print each offender as FILE:LINE: TEXT (the line the list starts on).
"""
import re
import sys

# An opener of a block, and the word or sign that closes it.
BLOCK = {"{": "}", "(": ")", "[": "]", "if": "fi", "for": "done", "while": "done", "until": "done", "case": "esac"}
TOKEN = re.compile(r"[A-Za-z_]+|[{}()\[\]]")
HEREDOC = re.compile(r"<<-?\s*(['\"]?)([A-Za-z_][A-Za-z0-9_]*)\1")
VALUE = re.compile(r"^(?:return|exit|break|continue)\b")
OPENER = re.compile(r"^\{|^\(|^(?:if|for|while|until|case)\b")
WORD = re.compile(r"[^\s;]+")
ARM_END = re.compile(r"\s*(;;&?|;&)")          # `;;`, `;;&` or `;&`: the end of a case arm
# What stands before the bracket that opens a function body: `name() {`, `name() (`, `function name {`.
BODY = re.compile(r"(?:[A-Za-z_][A-Za-z0-9_]*\s*\(\s*\)|\bfunction\s+[A-Za-z_][A-Za-z0-9_]*)\s*$")
# A function with its whole body on one (logical) line.
FUNC = re.compile(r"^\s*(?:function\s+)?[A-Za-z_][A-Za-z0-9_]*\s*(?:\(\s*\))?\s*(?:\{(.*)\}|\((.*)\))\s*$", re.S)
KEYWORD = ("fi", "done", "esac", "else", "elif")


def code_only(text):
    """The line without its comment (a `#` that starts a word, outside quotes)."""
    quote, i = "", 0
    while i < len(text):
        c = text[i]
        if quote:
            if c == quote and text[i - 1] != "\\":
                quote = ""
        elif c == "\\" and i + 1 < len(text):
            i += 1
        elif c in "'\"":
            quote = c
        elif c == "#" and (i == 0 or text[i - 1] in " \t;$&|("):
            return text[:i]
        i += 1
    return text


def blank_quotes(text, quote):
    """The line with every quoted or escaped character blanked (same length) and its comment cut: what is left has
    no string in it, so a metacharacter there is one. `quote` is the string still open at the line's start ('', '
    or "); the one still open at its end is returned with it."""
    out = []
    i = 0
    while i < len(text):
        c = text[i]
        if quote == "'":
            if c == "'":
                quote = ""
            out.append(" ")
        elif quote == '"':
            if c == "\\" and i + 1 < len(text) and text[i + 1] in '"\\$`\n':
                out.append("  ")
                i += 2
                continue
            if c == '"':
                quote = ""
            out.append(" ")
        elif c == "\\" and i + 1 < len(text):
            out.append("  ")
            i += 2
            continue
        elif c in "'\"":
            quote = c
            out.append(" ")
        elif c == "#" and (i == 0 or text[i - 1] in " \t;$&|("):
            break
        else:
            out.append(c)
        i += 1
    return "".join(out), quote


def logical(lines):
    """(first line number, the statement's lines blanked and joined, its text) for each statement line: one that
    ends in a backslash, in `&&`, `||` or `|`, or in a string still open, goes on with the next."""
    i, n = 0, len(lines)
    while i < n:
        first, masked, raw, quote = i + 1, [], [], ""
        while i < n:
            m, quote = blank_quotes(lines[i], quote)
            masked.append(m)
            raw.append(lines[i])
            i += 1
            if quote:
                continue
            last = masked[-1].rstrip()
            if last.endswith("\\") and not last.endswith("\\\\"):
                masked[-1] = last[:-1]     # backslash and newline are one blank
                continue
            if last.endswith(("&&", "||", "|")):
                continue
            break
        yield first, " ".join(masked), "\n".join(raw)


def statements(code):
    """(where it starts, its text): the commands of one statement line, split on `;` outside every bracket."""
    parts, depth, start = [], 0, 0
    for i, c in enumerate(code):
        if c in "([{":
            depth += 1
        elif c in ")]}" and depth > 0:     # a case item's `pattern)` has no opening: it must not go below 0
            depth -= 1
        elif c == ";" and depth == 0:
            parts.append((start, code[start:i]))
            start = i + 1
    parts.append((start, code[start:]))
    return parts


def depth_of(text, pos):
    """How many brackets are open at `pos`."""
    depth = 0
    for c in text[:pos]:
        if c in "([{":
            depth += 1
        elif c in ")]}" and depth > 0:
            depth -= 1
    return depth


def unwrapped(stmt):
    """The inside of a statement that is one group or subshell around the rest (`( ... )`, `{ ...; }`); else None."""
    s = stmt.strip()
    if len(s) < 2 or s[0] not in "{(":
        return None
    depth = 0
    for i, c in enumerate(s):
        if c in "([{":
            depth += 1
        elif c in ")]}" and depth > 0:
            depth -= 1
            if depth == 0:
                return s[1:i] if c == BLOCK[s[0]] and not s[i + 1:].strip() else None
    return None


def starts_command(code, pos):
    """True when the word at `pos` is where a command starts: nothing, a separator, an opener or `then` is before it."""
    before = code[:pos].rstrip()
    if not before:
        return True
    return before[-1] in ";&|({" or before.split()[-1] in ("then", "do", "else", "elif", "time")


def in_case(stack):
    """True when the block that closes first inside `stack` is a case and not a subshell: a `)` there is a
    pattern's own."""
    for closer in reversed(stack):
        if closer in (")", "esac"):
            return closer == "esac"
    return False


class Scan:
    """One file: its statement lines as [first line number, blanked code, text], and the lists that end a function."""

    def __init__(self, rows):
        self.rows = rows
        self.funclose = self.function_ends()

    def keyword(self, code, t, start):
        """True when a word opens or closes a block: `if`, `done` and the like only where a command starts (as an
        argument they are words); brackets always."""
        if t in "{}()[]":
            return True
        return t not in BLOCK and t not in KEYWORD or starts_command(code, start)

    def tokens(self, i, pos):
        """(token, row, start, end) of every block token from row `i`, position `pos`, on to the end of the file.
        Brackets of a test or a subscript (`[`, `]`) are not blocks: they are left out, so one that is unbalanced in
        a pattern derails nothing."""
        for r in range(i, len(self.rows)):
            code = self.rows[r][1]
            for m in TOKEN.finditer(code, pos if r == i else 0):
                t = m.group(0)
                if t not in "[]" and self.keyword(code, t, m.start()):
                    yield t, r, m.start(), m.end()

    def block_end(self, i, pos, stack=()):
        """The place (row, position) just after the block that starts at row `i`, position `pos`, or after the block
        that closes the brackets already in `stack`; None where it never closes."""
        stack = list(stack)
        for t, r, s, e in self.tokens(i, pos):
            if t in BLOCK:
                stack.append(BLOCK[t])
            elif stack:
                if t == ")" and in_case(stack):
                    continue
                if t == stack[-1]:
                    stack.pop()
                    if not stack:
                        return r, e
        return None

    def function_ends(self):
        """(row, position) of every bracket that ends a function body: a `}`, or a `)` of a body in a subshell, that
        starts its own line unindented (every function that spans lines in these scripts ends so), or the closing
        bracket of a function whose body is written on one line."""
        found = set()
        for i, row in enumerate(self.rows):
            code = row[1]
            if code.startswith(("}", ")")):
                found.add((i, 0))
            # The whole row first: to statements() the `)` of a case pattern is no bracket, so it splits a one-line
            # function that holds a case.
            for start, stmt in [(0, code)] + statements(code):
                whole = FUNC.match(stmt)
                if whole:
                    found.add((i, start + whole.end(1 if whole.group(1) is not None else 2)))
        return found

    def next_word(self, i, pos):
        """The next word from row `i`, position `pos` on (separators are skipped): (word, row, start, end), or None."""
        for r in range(i, len(self.rows)):
            code = self.rows[r][1]
            m = WORD.search(code, pos if r == i else 0)
            if m:
                return m.group(0), r, m.start(), m.end()
        return None

    def ends(self, i, pos):
        """True when from row `i`, position `pos` (just after a list) only block ends follow, up to the end of a
        function or of the file: the list is then the value of every block it ends, up to the function's."""
        passed = False
        while True:
            m = ARM_END.match(self.rows[i][1], pos)
            if m is None and not self.rows[i][1][pos:].strip():
                # Nothing more on this row: the arm's `;;` may be the first thing on the next row that has anything.
                nxt = next((r for r in range(i + 1, len(self.rows)) if self.rows[r][1].strip()), None)
                if nxt is not None:
                    m = ARM_END.match(self.rows[nxt][1])
                    if m:
                        i = nxt
            if m:     # the end of a case arm: the arm that is taken makes the case's value its last command's
                end = self.block_end(i, m.end(), ["esac"])
            else:
                w = self.next_word(i, pos)
                if w is None:
                    return passed
                word, i, start, pos = w
                if word in ("else", "elif"):
                    end = self.block_end(i, pos, ["fi"])
                elif word in BLOCK.values():
                    if word in "})"[:2] and (i, start) in self.funclose:
                        return True
                    end = i, pos
                else:
                    return False
            if end is None:
                return False
            i, pos = end
            passed = True

    def lists(self, code, base, i):
        """The place just after every `cond && cmd` list of `code`, a piece of row `i` that starts at `base`."""
        for start, stmt in statements(code):
            at = base + start
            whole = FUNC.match(stmt)      # a function on one line: the last list of its body ends the function
            if whole:
                part = 1 if whole.group(1) is not None else 2
                yield from self.lists(whole.group(part), at + whole.start(part), i)
                continue
            inner = unwrapped(stmt)
            if inner is not None:
                yield from self.lists(inner, at + len(stmt) - len(stmt.lstrip()) + 1, i)
            marks = [m.start() for m in re.finditer(r"&&", stmt) if depth_of(stmt, m.start()) == 0]
            if not marks:
                continue
            last = marks[-1]
            if "||" in stmt[last:] or re.search(r"(?<!&)&\s*$", stmt):
                continue            # a && b || c never fails; `a && b &` runs in the background and is always 0
            tail = stmt[last + 2:]
            stripped = tail.strip()
            if not stripped or VALUE.match(stripped):
                continue            # `cond && return 0` is a value by design, and never a failing one
            pos = at + last + 2 + len(tail) - len(tail.lstrip())
            if OPENER.match(stripped):   # the last command is a block: the list ends where that block does
                end = self.block_end(i, pos)
                if end is None:
                    continue
                yield end
            else:
                yield i, at + len(stmt)

    def run(self):
        """Yield (line number, line) for every statement line that holds a cond && cmd list ending a function."""
        for i, row in enumerate(self.rows):
            for end in self.lists(row[1], 0, i):
                if self.ends(*end):
                    yield row[0], row[2].split("\n")[0]
                    break


def scan(text):
    """Yield (line number, line) for every statement line that holds a cond && cmd list ending a function."""
    lines = text.split("\n")
    kept, heredoc = [], None
    for line in lines:
        if heredoc is not None:            # a heredoc's body is data, however it starts
            kept.append("")
            if line.strip() == heredoc:
                heredoc = None
            continue
        m = HEREDOC.search(code_only(line))
        if m:
            heredoc = m.group(2)
        kept.append(line)
    yield from Scan(list(logical(kept))).run()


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
