#!/usr/bin/env python3
"""Privacy check for ffx-unity's tracked files.

Fails when a tracked file holds a home path, the machine's user name, an
e-mail address, or an absolute path into this machine's tools or game
folders. Nothing of the build machine may end up in a file that is shared.

    python3 -I tools/check-privacy.py            # every tracked file
    python3 -I tools/check-privacy.py PATH...    # these files (tracked or not)

Text files only (binary files are skipped by content). `tools/privacy-allow.txt`
lists substrings that are allowed (one a line, `#` comments), for example an
e-mail address in a licence notice.
"""
from __future__ import annotations

import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ALLOW = ROOT / "tools" / "privacy-allow.txt"

EMAIL = re.compile(r"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")
HOME_PATH = re.compile(r"(?<![\w.])/(?:home|Users|var/home)/[A-Za-z0-9._-]+")
WIN_HOME = re.compile(r"[A-Za-z]:\\Users\\[A-Za-z0-9._-]+", re.IGNORECASE)
TOOLS = re.compile(r"/data/(?:unity|SteamLibrary|extract|other)/[^\s\"'`)]*")
TOKEN = re.compile(r"\b(?:vn_enrol|ghp_|gho_|sk-)[A-Za-z0-9_]{16,}")


def tracked(paths: list[str]) -> list[Path]:
    if paths:
        return [ROOT / p for p in paths]
    out = subprocess.run(
        ["git", "-C", str(ROOT), "ls-files", "-z"], capture_output=True, check=True
    ).stdout
    files = []
    for name in out.decode("utf-8", "surrogateescape").split("\0"):
        if name:
            p = ROOT / name
            if p.is_file():  # submodules are directories
                files.append(p)
    return files


def main() -> int:
    import getpass
    import os

    user = getpass.getuser()
    home = os.path.expanduser("~")
    allowed = [
        line.strip()
        for line in ALLOW.read_text(encoding="utf-8").splitlines()
        if line.strip() and not line.startswith("#")
    ] if ALLOW.exists() else []
    user_re = re.compile(r"(?<![\w.-])" + re.escape(user) + r"(?![\w-])") if len(user) > 3 else None
    findings: list[str] = []
    for path in tracked(sys.argv[1:]):
        try:
            data = path.read_bytes()
        except OSError as e:  # unreadable: say so, a shared file may not be
            findings.append(f"{path.relative_to(ROOT)}: unreadable: {e}")
            continue
        if b"\0" in data[:8192]:
            continue  # binary
        rel = str(path.relative_to(ROOT))
        if rel.startswith("upstream/") or rel == "tools/check-privacy.py" or rel == "tools/privacy-allow.txt":
            continue
        text = data.decode("utf-8", "replace")
        for number, line in enumerate(text.splitlines(), 1):
            hits = []
            if user_re and user_re.search(line):
                hits.append("user name")
            if HOME_PATH.search(line) or WIN_HOME.search(line):
                hits.append("home path")
            if home not in ("/", "/root") and home in line:
                hits.append("home path")
            if TOOLS.search(line):
                hits.append("machine path")
            # Only a line with an "@" can hold an address. Without this gate EMAIL is quadratic on a long line with
            # no "@" (a Unity texture asset's 2 MB hex line took about half an hour).
            if "@" in line and EMAIL.search(line):
                hits.append("e-mail address")
            if TOKEN.search(line):
                hits.append("token")
            hits = [h for h in hits if not any(a in line for a in allowed)]
            if hits:
                findings.append(f"{rel}:{number}: {', '.join(sorted(set(hits)))}: {line.strip()[:120]}")
    if findings:
        print("privacy: found in tracked files (fix, or allow in tools/privacy-allow.txt):")
        print("\n".join(findings[:80]))
        if len(findings) > 80:
            print(f"... {len(findings) - 80} more")
        return 1
    print("privacy: clean")
    return 0


if __name__ == "__main__":
    sys.exit(main())
