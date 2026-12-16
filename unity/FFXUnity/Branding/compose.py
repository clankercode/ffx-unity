"""Round 6b SVG helpers."""
import os
import subprocess
import sys
import tempfile

import numpy as np
import zlib

from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import scene  # noqa: E402
import wordmark  # noqa: E402

def rsvg(svg_text, size):
    with tempfile.TemporaryDirectory(dir=HERE, prefix="ffxu-v7.") as d:
        src, out = os.path.join(d, "in.svg"), os.path.join(d, "out.png")
        with open(src, "w") as fh:
            fh.write(svg_text)
        subprocess.run(["nice", "-n", "15", "rsvg-convert", "-w", str(size), "-h", str(size), src, "-o", out],
                       check=True)
        return np.asarray(Image.open(out).convert("RGBA"), np.float32) / 255.0


def blur1024(a, sigma):
    H, W = a.shape
    fy = np.fft.fftfreq(H)[:, None]
    fx = np.fft.rfftfreq(W)[None, :]
    g = np.exp(-2.0 * np.pi ** 2 * sigma ** 2 * (fx ** 2 + fy ** 2))
    return np.fft.irfft2(np.fft.rfft2(a) * g, s=(H, W))


def keep_out(keep_svg):
    """The pyreflies' keep-out map from the letters' own shapes: 0 on a letter (grown a few pixels), easing to 1
    about 20 px away. Round 4 used the word's bounding box, which cut the trails off in a hard rectangle."""
    a = rsvg(keep_svg, 1024)[..., 3].astype(np.float64)
    b = blur1024(a, 7.0)
    t = np.clip((b - 0.5) / (0.02 - 0.5), 0.0, 1.0)
    return (t * t * (3.0 - 2.0 * t)).astype(np.float32)


def to_srgb8(lin):
    return (np.clip(lin, 0, 1) * 255.0 + 0.5).astype(np.uint8)


