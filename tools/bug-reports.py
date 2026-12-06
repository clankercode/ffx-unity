#!/usr/bin/env python3
"""FFXU bug reports (lane B111): lists the reports a player filed in game, with each report.md's header.

In the game: Insert (the "Bug report" key on Settings > Controls), type what is wrong, Ctrl+Enter. Each report is one
folder under the player's data folder, reports/2026-12-06_1912_klyt01/, with report.md, screenshot.png, map.png,
snapshot.txt, player-log-tail.txt and copies of saves (quick-save/, last-save/). Nothing leaves the machine.

    tools/bug-reports.py --data DIR              the reports not listed yet (remembered in reports/.seen), oldest first,
                                                 each with the head of its report.md (where, which build, what is wrong)
    tools/bug-reports.py --data DIR --all        every report
    tools/bug-reports.py --data DIR --new        only the new ones' folder names, one per line (for a script)
    tools/bug-reports.py --data DIR --dry        list the new ones without remembering them
    tools/bug-reports.py --data DIR --full       with each report's whole report.md
    tools/bug-reports.py --data DIR --saves      with each report's copied saves' file sizes
    tools/bug-reports.py --data DIR NAME...      these reports (by folder name), however old

--data defaults to $FFXU_DATA_DIR. (The player's data folder is its --data-dir, else Unity's persistentDataPath:
~/.config/unity3d/<company>/<product> on Linux.) The script only reads the reports; it writes reports/.seen alone.
Exit status: 0, or 2 on a wrong call (argparse's usage error).
"""

import argparse
import os
import sys

HEADER_TEXT = "## What is wrong"
HEADER_END = "\n## "
HEADER_NOTE = "(... the report continues with Where, Settings, Saves, Files)"
SKIP = {".seen"}


def folder_name(path):
    """A folder's name from its path, without a trailing slash."""
    return os.path.basename(os.path.normpath(path))


def reports(data):
    """Every report (folder name, path), oldest first by name; a folder is one when it holds report.md."""
    root = os.path.join(data, "reports")
    if not os.path.isdir(root):
        return []
    found = []
    for name in sorted(os.listdir(root)):
        path = os.path.join(root, name)
        if name not in SKIP and os.path.isdir(path) and os.path.isfile(os.path.join(path, "report.md")):
            found.append((name, path))
    return found


def seen_file(data):
    return os.path.join(data, "reports", ".seen")


def read_seen(data):
    try:
        with open(seen_file(data), encoding="utf-8") as handle:
            return {line.strip() for line in handle if line.strip()}
    except OSError:
        return set()


def header(path):
    """report.md's lines before its "Where" details: the place, the mode, the build, the look and the report's text."""
    try:
        with open(path, encoding="utf-8") as handle:
            text = handle.read(262144)
    except OSError as error:
        return f"(report.md could not be read: {error.strerror})"
    text_at = text.find(HEADER_TEXT)
    cut = text.find(HEADER_END, text_at + 1 if text_at >= 0 else 0)
    return (text if cut < 0 else text[:cut]).rstrip()


def sizes(path):
    """The files in a report's saves folders: relative path and size in bytes."""
    rows = []
    for sub in ("quick-save", "last-save"):
        folder = os.path.join(path, sub)
        if not os.path.isdir(folder):
            continue
        for name in sorted(os.listdir(folder)):
            file = os.path.join(folder, name)
            if os.path.isfile(file):
                rows.append(f"{sub}/{name}  {os.path.getsize(file)} bytes")
    return rows


def main(argv):
    parser = argparse.ArgumentParser(description="List FFXU bug reports and their headers.", allow_abbrev=False)
    parser.add_argument("--data", default=os.environ.get("FFXU_DATA_DIR"), help="the player's data folder (default: $FFXU_DATA_DIR)")
    parser.add_argument("--all", action="store_true", help="every report, listed before or not")
    parser.add_argument("--new", action="store_true", help="only the new reports' folder names, one per line")
    parser.add_argument("--dry", action="store_true", help="list the new ones without remembering them")
    parser.add_argument("--full", action="store_true", help="print each report's whole report.md")
    parser.add_argument("--saves", action="store_true", help="add the copied saves' file sizes")
    parser.add_argument("names", nargs="*", help="these reports, by folder name")
    args = parser.parse_args(argv)
    if not args.data:
        parser.error("pass --data DIR (or set FFXU_DATA_DIR): the player's data folder, the one holding reports/")
    data = os.path.abspath(args.data)
    every = reports(data)
    if args.names:
        by_name = dict(every)
        missing = [name for name in args.names if name not in by_name]
        chosen = [(name, by_name[name]) for name in args.names if name in by_name]
        for name in missing:
            print(f"{name}: no such report (a folder under reports/ with a report.md)")
    else:
        known = read_seen(data)
        chosen = every if args.all else [report for report in every if report[0] not in known]
        if chosen and not args.dry and not args.all:
            with open(seen_file(data), "a", encoding="utf-8") as handle:
                for name, _ in chosen:
                    handle.write(name + "\n")

    if args.new:
        for name, _ in chosen:
            print(name)
        return 0
    if not chosen:
        print("no reports" if not every else f"no new reports ({len(every)} listed before)")
        return 0
    for name, path in chosen:
        print(f"## {name}")
        for line in header(os.path.join(path, "report.md")).splitlines():
            print(f"   {line}" if line else "")
        if not args.full:
            print(f"   {HEADER_NOTE}")
        if args.saves:
            for row in sizes(path):
                print(f"   {row}")
        print()
    if args.full:
        for name, path in chosen:
            print(f"===== {name}/report.md =====")
            with open(os.path.join(path, "report.md"), encoding="utf-8") as handle:
                print(handle.read())
    note = "" if args.all or args.names else " (dry run; not marked seen)" if args.dry else " (now listed; --all shows them again)"
    print(f"{len(chosen)} report(s){note}")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv[1:]))
    except OSError as error:
        print(f"bug-reports: {error}", file=sys.stderr)
        sys.exit(1)
