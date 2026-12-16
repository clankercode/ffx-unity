#!/usr/bin/env python3
"""Census of the button icon codes in the game's own text (lane B403, game-text-key-icons).

The game's text names a pad button with the control code `0b c` (`{BTN:c}`, written `{0b:c}` by FFXU's decoder). This
script reads every shipped table that holds such text, straight from the game's archive (read-only), and counts each
code with examples, so a lane can check that every code the game uses maps to one of FFXU's key icons.

Scanned, per language:
  - event   the event scripts' message tables (`event/obj_ps3/<xx>/<event>/<event>.bin`);
  - battle  the battles' message tables (`battle/btl/<name>/<name>.bin`);
  - kernel  the kernel tables' string areas (`battle/kernel/*.bin`: names, help texts, battle lines).

Each code is also given a shape, from what follows it on its line and what else the line
holds, since each shape is drawn differently (a line that is only a key and words is a key-hint block):
  - hint     every non-empty line is one key, a separator and words (FFXU's `KeyHintRows`; a pen space before a key
             counts as none);
  - columns  keys at a pen position (`{07:40}..{07:bf}`): a list laid out in columns;
  - sentence a key inside words (a tutorial, a prompt), the one FFXU draws as glyph runs (lane B403);
  - alone    a line that is only a key (a prompt to press it);
  - rows     a choice window's rows (it marks its rows with `{10:..}`) that name keys.

Usage:
  tools/button-codes.py [--game-dir DIR] [--json PATH] [--examples N] [--check] [--shapes]
                         [--source event,battle,kernel] [--language us,jp,...]
`--game-dir` defaults to $FFX_GAME_DIR, else to tools/find-game.sh. `--check` exits 1 when the game uses a code
FFXU does not know (`ButtonCodes.cs`: the digits, '@'..'O' and 0x20..0x22), so a new table can never add one
unseen. Nothing is written outside --json.
"""
from __future__ import annotations

import argparse
import json
import os
import re
import struct
import subprocess
import sys
import zlib
from collections import Counter, defaultdict
from pathlib import Path

HERE = Path(__file__).resolve().parent

# The codes FFXU draws an icon for (Runtime/UI/Text/ButtonCodes.cs).
KNOWN = set(range(0x30, 0x3a)) | set(range(0x40, 0x50)) | {0x20, 0x21, 0x22}
# The languages, and the character table each reads its characters from (ffxsjistbl_<table>.bin).
LANGS = {"us": "us", "fr": "us", "sp": "us", "de": "us", "it": "us", "jp": "jp", "kr": "kr", "ch": "ch"}
EVENT = re.compile(r"^ffx_ps2/ffx/master/new_(?P<lang>[a-z]{2})pc/event/obj_ps3/[a-z]{2}/"
                   r"(?P<event>[a-z0-9]+)/(?P=event)\.bin$")
BATTLE = re.compile(r"^ffx_ps2/ffx/master/new_(?P<lang>[a-z]{2})pc/battle/btl/(?P<event>[a-z0-9_]+)/(?P=event)\.bin$")
KERNEL = re.compile(r"^ffx_ps2/ffx/master/new_(?P<lang>[a-z]{2})pc/battle/kernel/(?P<event>[a-z0-9_]+)\.bin$")
BLOCK = 0x10000


class Vbf:
    """The game's archive: a header of MD5s, records, paths and block sizes, then the data in 64 KiB blocks."""

    def __init__(self, path: Path):
        self.file = path.open("rb")
        magic, header, count, _ = struct.unpack("<IIII", self.file.read(16))
        if magic != 0x4B595253:
            raise SystemExit(f"button-codes: {path} is not a VBF archive")
        self.file.seek(0x10 + 16 * count)
        records = self.file.read(32 * count)
        paths_at = 0x10 + 16 * count + 32 * count
        self.file.seek(paths_at)
        length = struct.unpack("<I", self.file.read(4))[0]
        paths = self.file.read(length - 4)
        self.blocks = self.file.read(header - (paths_at + length))
        self.entries: dict[str, tuple[int, int, int]] = {}
        for i in range(count):
            first, _, size, offset, path = struct.unpack_from("<IIQQQ", records, 32 * i)
            name = paths[path:paths.index(b"\0", path)].decode("latin1")
            self.entries[name] = (first, size, offset)

    def read(self, name: str) -> bytes | None:
        entry = self.entries.get(name)
        if entry is None:
            return None
        first, size, offset = entry
        out = bytearray()
        at = offset
        for block in range((size + BLOCK - 1) // BLOCK):
            want = min(BLOCK, size - block * BLOCK)
            stored = struct.unpack_from("<H", self.blocks, (first + block) * 2)[0]
            self.file.seek(at)
            data = self.file.read(stored if stored else BLOCK)
            at += len(data)
            if stored and stored != want:
                data = zlib.decompress(data)
            out += data[:want]
        return bytes(out)

    def names(self, pattern: re.Pattern) -> list[tuple[str, re.Match]]:
        found = [(name, pattern.match(name)) for name in self.entries if pattern.match(name)]
        return [(name, match) for name, match in found if match]


def charset(vbf: Vbf, table: str) -> list[str]:
    """The characters of a language's table, in code order (character n is the nth character of the file)."""
    data = vbf.read(f"ffx_ps2/ffx/master/jppc/ffx_encoding/ffxsjistbl_{table}.bin") or b""
    return list(data.decode("utf-8", "replace"))


def codes(data: bytes):
    """The control codes of one string, by the game's byte grammar: (offset, code, argument or None)."""
    i, n = 0, len(data)
    while i < n:
        b = data[i]
        if b == 0:
            break
        if b in (1, 2, 3, 5):
            i += 1
            continue
        if 0x06 <= b <= 0x2B:
            yield i, b, data[i + 1] if i + 1 < n else 0
            i += 2
            continue
        if b == 4:
            i += 3 if i + 1 < n and data[i + 1] <= 0x2F else 2
            continue
        if 0x2C <= b <= 0x2F:
            i += 2
            continue
        i += 1


def readable(data: bytes, chars: list[str]) -> str:
    """A string as FFXU's decoder writes it: `{xx:yy}` for a code with an argument, characters as themselves."""
    out, i, n = [], 0, len(data)
    while i < n:
        b = data[i]
        if b == 0:
            break
        if b in (1, 2, 3, 5):
            out.append("\n" if b == 3 else f"{{{b:02x}}}")
            i += 1
            continue
        if 0x06 <= b <= 0x2B:
            arg = data[i + 1] if i + 1 < n else 0
            out.append(f"{{{b:02x}:{arg:02x}}}")
            i += 2
            continue
        if b == 4:
            i += 3 if i + 1 < n and data[i + 1] <= 0x2F else 2
            out.append("{04}")
            continue
        if 0x2C <= b <= 0x2F:
            if i + 1 >= n:
                break
            index = (b - 0x2B) * 0xD0 + (data[i + 1] - 0x30)
            out.append(chars[index] if index < len(chars) else f"{{c:{index:x}}}")
            i += 2
            continue
        index = b - 0x30
        out.append(chars[index] if index < len(chars) else f"{{c:{index:x}}}")
        i += 1
    return "".join(out)


TAG = re.compile(r"\{[0-9a-f]{2}(:[0-9a-f]{2})?\}")


def shape(text: str) -> str:
    """hint, columns, sentence, alone or rows: see the module docstring. A line means a line that names a key."""
    if re.search(r"\{10:(?:[3-9a-f])[0-9a-f]\}", text):
        return "rows"
    lines = [line for line in text.split("\n") if "{0b:" in line]
    words = [line for line in text.split("\n") if TAG.sub("", line).strip()]
    starts = [re.sub(r"^\{(?:08|09|0a):[0-9a-f]{2}\}", "", line) for line in lines]
    if len(lines) == len(words) and all(re.match(r"^\{0b:[0-9a-f]{2}\}[\s.\u3000:\uff1a]", line) for line in starts):
        return "hint"
    if all(re.fullmatch(r"\{0b:[0-9a-f]{2}\}", line.strip()) for line in starts):
        return "alone"
    if any(re.search(r"\{07:[4-9a-b][0-9a-f]\}", line) for line in lines):
        return "columns"
    return "sentence"


def kernel_strings(data: bytes):
    """Every string of a kernel table's pooled string area (each record's text, and the suffixes they share)."""
    if len(data) < 20:
        return
    segments = struct.unpack_from("<H", data, 0)[0]
    if segments == 0 or 20 + 12 * segments > len(data):
        return
    # the string area begins where the last segment's records end (MsGetExcelData's third output)
    strings = min(struct.unpack_from("<I", data, 16 + 12 * s)[0] + struct.unpack_from("<H", data, 14 + 12 * s)[0]
                  for s in range(segments))
    for raw in data[strings:].split(b"\0"):
        if raw:
            yield raw


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--game-dir", default=os.environ.get("FFX_GAME_DIR") or "")
    parser.add_argument("--json", type=Path)
    parser.add_argument("--examples", type=int, default=4)
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--shapes", action="store_true", help="also count each shape with its examples")
    parser.add_argument("--source", default="event,battle,kernel")
    parser.add_argument("--language", default=",".join(LANGS))
    args = parser.parse_args()
    sources = set(args.source.split(","))
    languages = set(args.language.split(","))

    game = args.game_dir or subprocess.check_output([str(HERE / "find-game.sh")]).decode().strip()
    vbf = Vbf(Path(game) / "data" / "FFX_Data.vbf")
    chars: dict[str, list[str]] = {}
    per_code: dict[int, Counter] = defaultdict(Counter)
    examples: dict[int, list[str]] = defaultdict(list)
    scanned: Counter = Counter()
    shapes: dict[str, Counter] = defaultdict(Counter)
    shape_examples: dict[str, list[str]] = defaultdict(list)
    unknown: Counter = Counter()
    tables = [(EVENT, "event"), (BATTLE, "battle"), (KERNEL, "kernel")]
    for pattern, source in tables:
        if source not in sources:
            continue
        for name, match in sorted(vbf.names(pattern)):
            lang = match.group("lang")
            if lang not in languages:
                continue
            data = vbf.read(name)
            if data is None:
                continue
            scanned[f"{source} files"] += 1
            if lang not in chars:
                chars[lang] = charset(vbf, LANGS[lang])
            place = f"{lang} {source} {match.group('event')}"
            if source == "kernel":
                messages = [(0, raw, None) for raw in kernel_strings(data)]
            else:
                count = struct.unpack_from("<H", data, 0)[0] // 8
                messages = []
                for index in range(count):
                    if 8 * index + 8 > len(data):
                        break
                    offset, flags = struct.unpack_from("<HH", data, 8 * index)
                    if offset == 0 or offset >= len(data):
                        continue
                    messages.append((index, data[offset:data.index(b"\0", offset)], flags))
            for index, raw, flags in messages:
                scanned[f"{source} messages"] += 1
                found = [(at, arg) for at, code, arg in codes(raw) if code == 0x0B]
                if not found:
                    continue
                scanned[f"{source} messages with keys"] += 1
                text = readable(raw, chars[lang])
                kind = shape(text) if source != "kernel" else "kernel"
                for _, arg in found:
                    per_code[arg][lang] += 1
                    shapes[kind][lang] += 1
                    if arg not in KNOWN or sum(e.startswith(f"{lang} ") for e in examples[arg]) < args.examples:
                        examples[arg].append(f"{place} #{index} flags {flags:04x}: {text}" if flags is not None
                                            else f"{place}: {text}")
                    if arg not in KNOWN:
                        unknown[arg] += 1
                if sum(e.startswith(f"{lang} ") for e in shape_examples[kind]) < args.examples:
                    shape_examples[kind].append(f"{place} #{index} [{kind}]: {text}")

    print(f"button-codes: game archive {Path(game).name}:")
    for key, value in sorted(scanned.items()):
        print(f"  {value:>7} {key}")
    total = sum(sum(c.values()) for c in per_code.values())
    print(f"  {total:>7} button codes in {len(per_code)} distinct arguments")
    print("  arg  what                " + " ".join(f"{lang:>5}" for lang in LANGS) + "   total")
    names = {0x20: "L1 (PC help)", 0x21: "R1 (PC help)", 0x22: "R2 (PC help)"}
    for arg in sorted(per_code):
        if 0x40 <= arg <= 0x4F:  # '@'..'O': one arrow per set bit (1 up, 2 right, 4 down, 8 left; none: the pad)
            what = "d-pad " + ("".join(a for b, a in ((1, "\u2191"), (2, "\u2192"), (4, "\u2193"), (8, "\u2190"))
                                      if arg & b) or "any")
        else:
            what = names.get(arg, chr(arg) if 0x30 <= arg <= 0x39 else "?")
        counts = per_code[arg]
        print(f"  {arg:02x}   {what:<19} " + " ".join(f"{counts.get(lang, 0):>5}" for lang in LANGS)
              + f" {sum(counts.values()):>8}")
        if args.examples:
            shown = [e for e in examples[arg] if e.startswith("us ")] or examples[arg]
            for example in (shown[:args.examples] if arg in KNOWN else examples[arg][:args.examples * 8]):
                print(f"        {example}")
    if args.shapes:
        print("  shape      " + " ".join(f"{lang:>5}" for lang in LANGS) + "   total")
        for kind, counts in sorted(shapes.items()):
            print(f"  {kind:<10} " + " ".join(f"{counts.get(lang, 0):>5}" for lang in LANGS)
                  + f" {sum(counts.values()):>8}")
            many = shape_examples[kind]
            for example in (many[:args.examples] if kind != "kernel" else many[:args.examples * 8]):
                print(f"        {example}")
    if unknown:
        listed = ", ".join(f"{arg:02x} x{n}" for arg, n in sorted(unknown.items()))
        print("button-codes: codes FFXU does not know: " + listed)
    if args.json:
        args.json.write_text(json.dumps({
            "scanned": dict(scanned),
            "codes": {f"{arg:02x}": dict(counts) for arg, counts in sorted(per_code.items())},
            "shapes": {kind: dict(counts) for kind, counts in sorted(shapes.items())},
            "unknown": {f"{arg:02x}": n for arg, n in sorted(unknown.items())},
        }, indent=1) + "\n")
    if args.check and unknown:
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
