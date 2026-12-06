#!/usr/bin/env python3
"""Scan player logs for repeated exceptions and errors (lane B130).

A run fails (exit 1) when any one exception or error, keyed by its message and its first frame in our own code,
appears more than --max times (default 10). Everything counted is printed as a table, worst first, so a run's
output names what repeated, where, and how often.

What counts:
  - a C# exception: a line `SomethingException: message` (or `...Exception` alone) at the start of a line, with the
    stack that follows (Unity's player log prints `  at Type.Method (...)` lines under it). The key is the exception
    type, the message with numbers blanked, and the first stack frame in FFXU's code (or the first frame at all);
  - a Unity error line from `Debug.LogError`/`LogException`/assertions (`UnityEngine.Debug:LogError` in its stack,
    or a line starting `Error:`/`ERROR:` from the player itself).

What doesn't fail a run (ALLOWED, each with its reason): the game core's own messages printed by the native library,
which the port cannot change and which say nothing about a fault of ours. They are still counted and listed.

Usage:
  tools/log-scan.py [--max N] [--quiet] [--warn-only] LOG...
Exit: 0 clean (or only allowed), 1 a repeat over N (unless --warn-only), 2 a file can't be read.
"""
from __future__ import annotations

import argparse
import re
import sys
from collections import Counter
from pathlib import Path

DEFAULT_MAX = 10

# The game core's own lines (native library output). (pattern, reason); matched against the whole line.
ALLOWED: list[tuple[re.Pattern[str], str]] = [
    (re.compile(r"^VIRTUOS ERROR: Unable to get open reader stream to file "),
     "the game's loader probing for an optional file (battle font pages the PC data lacks); twice per battle map"),
    (re.compile(r"^\[Fmod Error\]"),
     "the game's FMOD wrapper: a missing language bank or a slow command sync; the game falls back by itself"),
    (re.compile(r"^SteamAPI_Init\(\) failed"),
     "runs set FFX_NO_STEAM=1 on purpose: Steam is never reached"),
    (re.compile(r"^\(process:\d+\): (Gtk|GLib-GObject)-CRITICAL"),
     "GTK on a headless display (no clipboard, no widgets): the toolkit's noise, not ours"),
    (re.compile(r"^Failed to load plugin 'UnityPlayer\.so'"),
     "Unity probes its own player library as a plug-in once at start"),
]

EXC_HEAD = re.compile(r"^([A-Za-z_][\w.]*(?:Exception|Error))(?::\s?(.*))?$")
FRAME = re.compile(r"^\s+at (\(wrapper [^)]*\) )?([\w.`<>\[\],+]+?)(?: ?\(| \[0x|$)")
UNITY_ERROR = re.compile(r"^(?:Error|ERROR)[: ]")
UNITY_STACK_FRAME = re.compile(r"^([A-Za-z_][\w.`<>\[\],+]*:[\w.`<>]+)\s*\(")
DEBUG_LOG_ERROR = re.compile(r"^UnityEngine\.Debug:Log(?:Error|Assertion)(?:Format)?\s*\(")
DEBUG_SKIP = ("UnityEngine.DebugLogHandler:", "UnityEngine.Logger:", "UnityEngine.Debug:")
OUR_CODE = ("FFXU.",)
MAX_FRAMES = 40


def normalise(message: str) -> str:
    message = re.sub(r"0x[0-9A-Fa-f]+|\d+", lambda m: "0xN" if m.group(0).startswith("0x") else "N", message)
    return message.strip()[:200]


def allowed_reason(line: str) -> str | None:
    for pattern, reason in ALLOWED:
        if pattern.search(line):
            return reason
    return None


def scan_lines(lines: list[str]) -> tuple[Counter, Counter]:
    """Returns (faults, allowed): Counter of (kind, message, where) -> count."""
    faults: Counter = Counter()
    allowed: Counter = Counter()
    i, n = 0, len(lines)
    while i < n:
        line = lines[i].rstrip("\r\n")
        head = EXC_HEAD.match(line)
        if head and head.group(1) not in ("Error", "Exception") and not line.startswith(("Error:", "ERROR:")):
            kind = head.group(1)
            message = head.group(2) or ""
            first = ours = None
            # a message can run over several lines ("Parameter name: material") before the stack;
            # never swallow another exception, error, allowed native line, or unrelated lines when no stack follows
            cand_end = i + 1
            while cand_end < n and cand_end < i + 4:
                cont = lines[cand_end].rstrip("\r\n")
                if (not cont.strip() or FRAME.match(cont) or EXC_HEAD.match(cont)
                        or UNITY_ERROR.match(cont) or allowed_reason(cont)):
                    break
                cand_end += 1
            if cand_end < n and FRAME.match(lines[cand_end].rstrip("\r\n")):
                for m in range(i + 1, cand_end):
                    message += " " + lines[m].strip()
                j = cand_end
            elif cand_end > i + 1 and lines[i + 1].lstrip().startswith("Parameter name:"):
                message += " " + lines[i + 1].strip()
                j = i + 2
            else:
                j = i + 1
            k = j
            while k < n and k < j + MAX_FRAMES:
                frame = FRAME.match(lines[k].rstrip("\r\n"))
                if not frame:
                    break
                name = frame.group(2)
                first = first or name
                if ours is None and name.startswith(OUR_CODE):
                    ours = name
                k += 1
            where = ours or first or "(no stack)"
            if first and ours and first != ours:
                where = f"{ours} (in {first})"
            faults[(kind, normalise(message), where)] += 1
            i = max(k, i + 1)
            continue
        reason = allowed_reason(line)
        if reason:
            allowed[("native", normalise(line), reason)] += 1
            i += 1
            continue
        if line.strip():
            # Unity Debug.LogError / LogAssertion with ScriptOnly stack trace
            stack_end = i + 1
            has_log_error = False
            while stack_end < n and stack_end < i + 7:
                sf = lines[stack_end].rstrip("\r\n")
                if not UNITY_STACK_FRAME.match(sf):
                    break
                if DEBUG_LOG_ERROR.match(sf):
                    has_log_error = True
                stack_end += 1
            if has_log_error:
                first = ours = None
                k = i + 1
                while k < n and k < i + 1 + MAX_FRAMES:
                    m = UNITY_STACK_FRAME.match(lines[k].rstrip("\r\n"))
                    if not m:
                        break
                    name = m.group(1)
                    if not name.startswith(DEBUG_SKIP):
                        first = first or name
                        if ours is None and name.startswith(OUR_CODE):
                            ours = name
                    k += 1
                where = ours or first or "(no stack)"
                if first and ours and first != ours:
                    where = f"{ours} (in {first})"
                faults[("LogError", normalise(line), where)] += 1
                i = k
                continue
        if UNITY_ERROR.match(line):
            faults[("error", normalise(line), "(log line)")] += 1
        i += 1
    return faults, allowed


def scan(path: Path) -> tuple[Counter, Counter]:
    with path.open("r", encoding="utf-8", errors="replace") as handle:
        return scan_lines(handle.readlines())


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("logs", nargs="+", type=Path)
    parser.add_argument("--max", type=int, default=DEFAULT_MAX,
                        help=f"fail when one fault repeats more than this many times in a log (default {DEFAULT_MAX})")
    parser.add_argument("--warn-only", action="store_true", help="report, but exit 0")
    parser.add_argument("--quiet", action="store_true", help="print only the verdict and the repeats over --max")
    args = parser.parse_args(argv)
    status = 0
    for path in args.logs:
        try:
            faults, allowed = scan(path)
        except OSError as error:
            print(f"log-scan: {path}: {error}", file=sys.stderr)
            return 2
        over = {key: count for key, count in faults.items() if count > args.max}
        total = sum(faults.values())
        verdict = "FAIL" if over else "ok"
        print(f"log-scan: {verdict}: {path.name}: {total} exception/error line(s) in {len(faults)} kind(s), "
              f"{len(over)} over {args.max}; {sum(allowed.values())} allowed native line(s)")
        rows = sorted(faults.items(), key=lambda kv: -kv[1]) if not args.quiet else sorted(over.items(), key=lambda kv: -kv[1])
        for (kind, message, where), count in rows:
            mark = "REPEATS" if count > args.max else "       "
            print(f"  {mark} {count:6d}  {kind}: {message}  @ {where}")
        if not args.quiet:
            for (_, message, reason), count in sorted(allowed.items(), key=lambda kv: -kv[1]):
                print(f"  allowed {count:6d}  {message[:120]}  ({reason})")
        if over and not args.warn_only:
            status = 1
    return status


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
