#!/usr/bin/env python3
"""Check unscaled, full-resolution cheek crops for the URP SSAO diagonal (B513).

Use --crop X Y W H on a smooth patch free of hair, lips and silhouettes. Coordinates
start at top left. Pass the same crop on held shots with AO on and off as a control.
Requires Pillow and NumPy. See Runtime/Look/README.md for the player recipe.
"""
import argparse
from pathlib import Path

import numpy as np
from PIL import Image


def contrast(luma):
    # URP's InterleavedGradientNoise has an inner ramp (0.06711056, 0.00583715)
    # and an outer multiplier near 53. The 16th harmonic aliases to this visible
    # 9.69-pixel grating. Test both UV origins (GL and Vulkan). A Hann window
    # suppresses leakage from the crop edges; factor two gives sine amplitude.
    h, w = luma.shape
    y, x = np.ogrid[:h, :w]
    weight = np.outer(np.hanning(h), np.hanning(w))
    signal = (luma - luma.mean()) * weight
    return max(2 * abs((signal * np.exp(2j * np.pi * (0.09024512 * x + fy * y))).sum()) / weight.sum()
               for fy in (-0.0500968, 0.0500968))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('pictures', type=Path, nargs='+')
    parser.add_argument('--crop', type=int, nargs=4, required=True, metavar=('X', 'Y', 'W', 'H'))
    parser.add_argument('--limit', type=float, default=0.12, help='maximum sine amplitude in 8-bit luma')
    args = parser.parse_args()
    x, y, w, h = args.crop
    failed = False
    for path in args.pictures:
        with Image.open(path) as image:
            if min(x, y) < 0 or min(w, h) < 96 or x + w > image.width or y + h > image.height:
                parser.error(f'{path}: need an in-bounds crop at least 96 x 96')
            rgb = np.asarray(image.crop((x, y, x + w, y + h)).convert('RGB'))
        luma = rgb @ [0.299, 0.587, 0.114]
        if luma.std() < 0.5:
            parser.error(f'{path}: empty or flat crop; check framing')
        amplitude = contrast(luma)
        passed = amplitude <= args.limit
        print(f'{path.name}: {amplitude:.4f}/255 {"PASS" if passed else "FAIL"}')
        failed |= not passed
    return int(failed)


if __name__ == '__main__':
    raise SystemExit(main())
