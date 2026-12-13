#!/usr/bin/env python3
"""Generate the original 64x64 Ronso Rage hint icon PNG for FFXU's bundled ronso-hint mod.

Pure Python standard library (zero external dependencies). Renders a 4x supersampled
(256x256) SDF medallion with a stylized Ronso head & forehead horn silhouette in FFXU's
UI palette (#0d242d deep teal, #84c8ba accent teal, #ffe1aa gold, #f4f5ec ivory) and
box-downsamples to 64x64 RGBA PNG so it reads cleanly over both bright and dark battle
backgrounds at UI scales 1.0-1.5.
"""

from __future__ import annotations

import math
import os
import struct
import sys
import zlib
from pathlib import Path

SIZE = 64
SS = 4
W = SIZE * SS
H = SIZE * SS


def clamp(v: float, lo: float = 0.0, hi: float = 1.0) -> float:
    return lo if v < lo else hi if v > hi else v


def smoothstep(edge0: float, edge1: float, x: float) -> float:
    t = clamp((x - edge0) / (edge1 - edge0))
    return t * t * (3.0 - 2.0 * t)


def mix(a: float, b: float, t: float) -> float:
    return a + (b - a) * t


def blend_over(
    dst: tuple[float, float, float, float],
    src: tuple[float, float, float, float],
) -> tuple[float, float, float, float]:
    sr, sg, sb, sa = src
    if sa <= 0.0:
        return dst
    dr, dg, db, da = dst
    oa = sa + da * (1.0 - sa)
    if oa <= 1e-6:
        return (0.0, 0.0, 0.0, 0.0)
    r = (sr * sa + dr * da * (1.0 - sa)) / oa
    g = (sg * sa + dg * da * (1.0 - sa)) / oa
    b = (sb * sa + db * da * (1.0 - sa)) / oa
    return (r, g, b, oa)


def sd_segment(px: float, py: float, ax: float, ay: float, bx: float, by: float) -> tuple[float, float]:
    """Distance from point (px, py) to segment AB, and parameter t in [0, 1]."""
    vx, vy = bx - ax, by - ay
    wx, wy = px - ax, py - ay
    denom = vx * vx + vy * vy
    t = clamp((wx * vx + wy * vy) / denom) if denom > 1e-12 else 0.0
    dx = wx - vx * t
    dy = wy - vy * t
    return math.hypot(dx, dy), t


def sd_ellipse(px: float, py: float, cx: float, cy: float, rx: float, ry: float) -> float:
    """Approximate signed distance to axis-aligned ellipse (negative inside)."""
    nx = (px - cx) / rx
    ny = (py - cy) / ry
    k0 = math.hypot(nx, ny)
    if k0 < 1e-6:
        return -min(rx, ry)
    k1 = math.hypot(nx / rx, ny / ry)
    return k0 * (k0 - 1.0) / k1


def sd_poly(px: float, py: float, pts: list[tuple[float, float]]) -> float:
    """Exact signed distance to a simple polygon (negative inside)."""
    d = 1e9
    inside = False
    n = len(pts)
    for i in range(n):
        ax, ay = pts[i]
        bx, by = pts[(i + 1) % n]
        seg_d, _ = sd_segment(px, py, ax, ay, bx, by)
        if seg_d < d:
            d = seg_d
        if ((ay > py) != (by > py)) and (px < (bx - ax) * (py - ay) / (by - ay + 1e-12) + ax):
            inside = not inside
    return -d if inside else d


def smin(a: float, b: float, k: float) -> float:
    h = clamp(0.5 + 0.5 * (b - a) / k)
    return mix(b, a, h) - k * h * (1.0 - h)


# Stylized Ronso head geometry in normalized coordinates (0..1, y down).
# Left/right ears (mirrored), mane/cheeks, and proud single curved forehead horn.
HEAD_POLY_R = [
    (0.50, 0.36),  # brow center
    (0.59, 0.35),  # upper brow
    (0.66, 0.24),  # right ear outer-top tip
    (0.73, 0.21),  # right ear tip
    (0.72, 0.36),  # right ear outer edge
    (0.79, 0.48),  # right cheek tuft upper
    (0.75, 0.56),  # right cheek notch
    (0.78, 0.65),  # right mane tuft lower
    (0.67, 0.72),  # right jaw
    (0.59, 0.80),  # right chin
    (0.50, 0.83),  # chin tip
]

HORN_POLY = [
    (0.435, 0.42),  # base left
    (0.445, 0.29),  # mid left
    (0.475, 0.14),  # upper left
    (0.510, 0.085), # horn apex (proud curved tip)
    (0.545, 0.135), # broken-tip notch bevel
    (0.540, 0.22),  # upper right
    (0.565, 0.34),  # mid right
    (0.565, 0.42),  # base right
    (0.500, 0.455), # base brow ridge center
]

EYE_R = [
    (0.555, 0.535),
    (0.635, 0.495),
    (0.675, 0.525),
    (0.600, 0.560),
]

SNOUT_POLY = [
    (0.50, 0.56),
    (0.56, 0.62),
    (0.53, 0.67),
    (0.50, 0.69),
    (0.47, 0.67),
    (0.44, 0.62),
]


def mirror_x(pts: list[tuple[float, float]]) -> list[tuple[float, float]]:
    return [(1.0 - x, y) for x, y in pts]


HEAD_POLY_FULL = HEAD_POLY_R + list(reversed(mirror_x(HEAD_POLY_R[1:-1])))
EYE_L = list(reversed(mirror_x(EYE_R)))


def sample(x: float, y: float) -> tuple[float, float, float, float]:
    """Evaluate RGBA (0..1) at normalized coordinate (x, y)."""
    cx, cy = 0.50, 0.51
    dist_c = math.hypot(x - cx, y - cy)

    # 1. Medallion backing with soft dark outer halo (reads on bright & dark battle backgrounds)
    r_outer = 0.435
    r_halo = 0.485
    c = (0.0, 0.0, 0.0, 0.0)

    if dist_c < r_halo:
        halo_a = (1.0 - smoothstep(r_outer - 0.01, r_halo, dist_c)) * 0.68
        c = blend_over(c, (0.02, 0.06, 0.08, halo_a))

    # Deep teal medallion fill with vertical gradient
    fill_cov = 1.0 - smoothstep(r_outer - 0.012, r_outer + 0.008, dist_c)
    if fill_cov > 0.0:
        gy = clamp((y - (cy - r_outer)) / (2.0 * r_outer))
        bg_r = mix(0.085, 0.035, gy)
        bg_g = mix(0.225, 0.115, gy)
        bg_b = mix(0.275, 0.155, gy)
        # Subtle inner radial glow behind the Ronso head
        glow = (1.0 - smoothstep(0.05, 0.36, math.hypot(x - 0.50, y - 0.46))) * 0.18
        c = blend_over(c, (bg_r + glow * 0.35, bg_g + glow * 0.72, bg_b + glow * 0.68, fill_cov * 0.94))

    # Crisp accent-teal rim (#84c8ba) with brighter top highlight (#b1dccc)
    rim_d = abs(dist_c - (r_outer - 0.018))
    rim_cov = 1.0 - smoothstep(0.013, 0.025, rim_d)
    if rim_cov > 0.0:
        top_hi = clamp(1.0 - (y - 0.08) / 0.55)
        rr = mix(0.40, 0.72, top_hi)
        rg = mix(0.72, 0.89, top_hi)
        rb = mix(0.68, 0.82, top_hi)
        c = blend_over(c, (rr, rg, rb, rim_cov * 0.96))

    # Subtle inner gold ring accent
    inner_rim_d = abs(dist_c - (r_outer - 0.048))
    inner_rim_cov = (1.0 - smoothstep(0.004, 0.012, inner_rim_d)) * 0.32
    if inner_rim_cov > 0.0:
        c = blend_over(c, (0.95, 0.78, 0.53, inner_rim_cov))

    # 2. Stylized Ronso head silhouette (mane, ears, fierce brow & jaw)
    d_head = sd_poly(x, y, HEAD_POLY_FULL)
    d_head = smin(d_head, sd_ellipse(x, y, 0.50, 0.57, 0.22, 0.21), 0.03)

    # Dark outline around head silhouette so it stays razor-sharp
    head_out_cov = 1.0 - smoothstep(-0.005, 0.024, d_head)
    if head_out_cov > 0.0:
        c = blend_over(c, (0.03, 0.08, 0.11, head_out_cov * 0.95))

    # Head fill: cool Ronso blue-teal fur transitioning to warm ivory highlight on brow/cheeks
    head_cov = 1.0 - smoothstep(-0.010, 0.006, d_head)
    if head_cov > 0.0:
        # Radial/vertical shading for volume
        fy = clamp((y - 0.22) / 0.62)
        fx = abs(x - 0.50) / 0.28
        fur_r = mix(0.56, 0.30, fy * 0.7 + fx * 0.3)
        fur_g = mix(0.84, 0.55, fy * 0.65 + fx * 0.25)
        fur_b = mix(0.84, 0.64, fy * 0.5 + fx * 0.2)
        # Lighter mane/cheek crest
        crest = (1.0 - smoothstep(0.0, 0.16, abs(x - 0.50))) * (1.0 - smoothstep(0.32, 0.78, y))
        fur_r = mix(fur_r, 0.92, crest * 0.38)
        fur_g = mix(fur_g, 0.94, crest * 0.32)
        fur_b = mix(fur_b, 0.90, crest * 0.25)
        c = blend_over(c, (fur_r, fur_g, fur_b, head_cov))

    # Snout / nose bridge accent (deep teal nose + ivory chin)
    d_snout = sd_poly(x, y, SNOUT_POLY)
    snout_cov = 1.0 - smoothstep(-0.008, 0.008, d_snout)
    if snout_cov > 0.0:
        c = blend_over(c, (0.09, 0.22, 0.27, snout_cov * 0.75))

    # Fierce glowing golden eyes
    d_eye = min(sd_poly(x, y, EYE_L), sd_poly(x, y, EYE_R))
    eye_out = 1.0 - smoothstep(-0.004, 0.016, d_eye)
    if eye_out > 0.0:
        c = blend_over(c, (0.04, 0.10, 0.13, eye_out * 0.92))
    eye_cov = 1.0 - smoothstep(-0.008, 0.005, d_eye)
    if eye_cov > 0.0:
        c = blend_over(c, (1.0, 0.89, 0.62, eye_cov))

    # 3. Iconic single Ronso forehead horn rising above the brow (warm gold/ivory)
    d_horn = sd_poly(x, y, HORN_POLY)
    horn_out = 1.0 - smoothstep(-0.004, 0.022, d_horn)
    if horn_out > 0.0:
        c = blend_over(c, (0.04, 0.10, 0.13, horn_out * 0.98))
    horn_cov = 1.0 - smoothstep(-0.009, 0.005, d_horn)
    if horn_cov > 0.0:
        hy = clamp((y - 0.085) / 0.37)
        hx = clamp((x - 0.435) / 0.13)
        # Luminous warm gold tip -> rich amber-gold base, lit from top-left
        hr = mix(0.99, 0.88, hy * 0.45 + hx * 0.35)
        hg = mix(0.93, 0.72, hy * 0.55 + hx * 0.30)
        hb = mix(0.75, 0.46, hy * 0.65 + hx * 0.30)
        # Subtle diagonal horn ridges
        ridge = math.sin((y * 42.0 - x * 8.0)) * 0.045
        c = blend_over(c, (clamp(hr + ridge), clamp(hg + ridge * 0.8), clamp(hb + ridge * 0.5), horn_cov))

    return c


def render_rgba() -> bytearray:
    out = bytearray(SIZE * SIZE * 4)
    inv_ss2 = 1.0 / (SS * SS)
    for py in range(SIZE):
        for px in range(SIZE):
            # Premultiplied accumulation for clean anti-aliased edges
            ar = ag = ab = aa = 0.0
            for sy in range(SS):
                y = (py * SS + sy + 0.5) / H
                for sx in range(SS):
                    x = (px * SS + sx + 0.5) / W
                    r, g, b, a = sample(x, y)
                    ar += r * a
                    ag += g * a
                    ab += b * a
                    aa += a
            aa *= inv_ss2
            idx = (py * SIZE + px) * 4
            if aa > 1e-6:
                r = clamp(ar * inv_ss2 / aa)
                g = clamp(ag * inv_ss2 / aa)
                b = clamp(ab * inv_ss2 / aa)
                out[idx] = int(round(r * 255.0))
                out[idx + 1] = int(round(g * 255.0))
                out[idx + 2] = int(round(b * 255.0))
                out[idx + 3] = int(round(clamp(aa) * 255.0))
    return out


def encode_png(width: int, height: int, rgba: bytes | bytearray) -> bytes:
    def chunk(tag: bytes, data: bytes) -> bytes:
        crc = zlib.crc32(tag + data) & 0xFFFFFFFF
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", crc)

    raw = bytearray()
    stride = width * 4
    for y in range(height):
        raw.append(0)  # filter type 0 (None)
        raw.extend(rgba[y * stride : (y + 1) * stride])
    ihdr = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)
    return (
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", ihdr)
        + chunk(b"IDAT", zlib.compress(bytes(raw), 9))
        + chunk(b"IEND", b"")
    )


def write_preview(icon_rgba: bytearray, preview_path: Path) -> None:
    """Write a 320x160 contact sheet over dark, mid, sky, and bright white backgrounds."""
    pw, ph = 320, 160
    buf = bytearray(pw * ph * 4)
    bgs = [
        (16, 20, 26),     # dark cave
        (46, 84, 62),     # green field
        (145, 195, 232),  # bright sky
        (246, 248, 250),  # bright snow/white
    ]
    for y in range(ph):
        for x in range(pw):
            br, bg, bb = bgs[min(3, x // 80)]
            idx = (y * pw + x) * 4
            buf[idx] = br
            buf[idx + 1] = bg
            buf[idx + 2] = bb
            buf[idx + 3] = 255

    def blit_scaled(dst_x: int, dst_y: int, sz: int) -> None:
        for y in range(sz):
            sy = min(SIZE - 1, int((y + 0.5) * SIZE / sz))
            for x in range(sz):
                sx = min(SIZE - 1, int((x + 0.5) * SIZE / sz))
                sidx = (sy * SIZE + sx) * 4
                sa = icon_rgba[sidx + 3] / 255.0
                if sa <= 0.0:
                    continue
                didx = ((dst_y + y) * pw + (dst_x + x)) * 4
                for ch in range(3):
                    buf[didx + ch] = int(round(icon_rgba[sidx + ch] * sa + buf[didx + ch] * (1.0 - sa)))

    for col in range(4):
        cx = col * 80
        blit_scaled(cx + 8, 12, 64)
        blit_scaled(cx + 16, 92, 48)
    preview_path.parent.mkdir(parents=True, exist_ok=True)
    preview_path.write_bytes(encode_png(pw, ph, buf))


def main() -> int:
    repo = Path(__file__).resolve().parent.parent
    out_path = repo / "unity/FFXUnity/Assets/StreamingAssets/mods/ronso-hint/icon.png"
    preview_path: Path | None = None
    args = sys.argv[1:]
    if args and args[0] == "--preview":
        preview_path = Path(args[1])
        args = args[2:]
    if args:
        out_path = Path(args[0])

    rgba = render_rgba()
    out_path.parent.mkdir(parents=True, exist_ok=True)
    png = encode_png(SIZE, SIZE, rgba)
    out_path.write_bytes(png)
    print(f"wrote {out_path} ({SIZE}x{SIZE}, {len(png)} bytes)")
    if preview_path is not None:
        write_preview(rgba, preview_path)
        print(f"wrote preview {preview_path}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
