#!/usr/bin/env -S python3 -I
"""Compare a local Unity shot to a local oracle shot in 8-bit RGB."""

import argparse
import math
from pathlib import Path

from PIL import Image, ImageChops, ImageStat


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("actual", type=Path)
    parser.add_argument("reference", type=Path)
    parser.add_argument("--diff", type=Path, help="diff output (default: beside the actual shot)")
    parser.add_argument("--tolerance", type=float, default=12.0, help="maximum mean RGB error on a 0–255 scale")
    args = parser.parse_args()
    if not math.isfinite(args.tolerance) or not 0 <= args.tolerance <= 255:
        parser.error("tolerance must be finite and between 0 and 255")
    output = args.diff or args.actual.with_suffix(".diff.png")
    if output.resolve() in (args.actual.resolve(), args.reference.resolve()):
        parser.error("diff may not overwrite either input")
    try:
        with Image.open(args.actual) as src, Image.open(args.reference) as ref:
            actual = src.convert("RGB")
            if actual.size != ref.size:
                print(f"resizing actual from {actual.width}x{actual.height} to {ref.width}x{ref.height}")
                actual = actual.resize(ref.size, Image.Resampling.LANCZOS)
            diff = ImageChops.difference(actual, ref.convert("RGB"))
    except FileNotFoundError as error:
        parser.error(f"image not found: {error.filename}")
    r, g, b = ImageStat.Stat(diff).mean
    mean = (r + g + b) / 3
    diff.save(output)
    print(f"mean RGB: {mean:.3f}/255 (R={r:.3f} G={g:.3f} B={b:.3f}); diff: {output}")
    return int(mean > args.tolerance)


if __name__ == "__main__":
    raise SystemExit(main())
