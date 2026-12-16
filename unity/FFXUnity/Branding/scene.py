"""B450: R6b night-sea backdrop and curve/splat helpers. R7 adds the currents in drift.py.
Coordinates are in a 1024 box (x right, y down). The layer renders at SS times that, and the caller downsamples it.
"""
import math

import numpy as np

SIZE = 1024
SS = 2
N = SIZE * SS
HORIZON = 640.0


# ------------------------------------------------------------------ helpers
def smoothstep(a, b, x):
    t = np.clip((x - a) / (b - a), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def blur(img, sx, sy=None):
    """Gaussian blur by FFT. Sigmas are in 1024-box units."""
    sy = sx if sy is None else sy
    sx, sy = sx * SS, sy * SS
    H, W = img.shape[:2]
    fy = np.fft.fftfreq(H).astype(np.float32)[:, None]
    fx = np.fft.rfftfreq(W).astype(np.float32)[None, :]
    g = np.exp(-2.0 * math.pi ** 2 * ((sx * fx) ** 2 + (sy * fy) ** 2)).astype(np.float32)

    def one(a):
        return np.fft.irfft2(np.fft.rfft2(a) * g, s=(H, W)).astype(np.float32)
    if img.ndim == 2:
        return one(img)
    return np.stack([one(img[..., c]) for c in range(img.shape[2])], axis=-1)


def noise(rng, octaves):
    """Smooth noise: white noise blurred at each (sx, sy, amplitude), each octave normalised."""
    out = np.zeros((N, N), np.float32)
    for sx, sy, amp in octaves:
        n = blur(rng.standard_normal((N, N)).astype(np.float32), sx, sy)
        out += amp * (n - n.mean()) / (n.std() + 1e-8)
    return out


def grid():
    v = (np.arange(N, dtype=np.float32) + 0.5) / SS
    return np.meshgrid(v, v)


def ramp(v, stops):
    pos = np.array([p for p, _ in stops], np.float32)
    cols = np.array([c for _, c in stops], np.float32)
    return np.stack([np.interp(v, pos, cols[:, k]).astype(np.float32) for k in range(3)], axis=-1)


def palette(t):
    """FFXU's pyrefly palette, the same maths as PyreSmoke.EvalPalette."""
    t = np.asarray(t, np.float32)
    tau = 2.0 * math.pi
    s = (0.5 + 0.5 * np.sin(tau * t))[..., None]
    u = (0.5 + 0.5 * np.sin(tau * (t * 0.63 + 0.2)))[..., None]
    a, b = np.array([0.0, 0.85, 1.0]), np.array([0.3, 0.35, 1.0])
    c, d = np.array([0.95, 0.3, 1.0]), np.array([0.15, 1.0, 0.7])
    ab, cd = a + (b - a) * s, c + (d - c) * s
    cool = ab + (cd - ab) * u
    gs = 0.5 + 0.5 * np.sin(tau * (t * 0.41 + 0.55))
    gt = np.clip((gs - 0.82) / 0.15, 0, 1)
    g = (gt * gt * (3 - 2 * gt))[..., None]
    w0, w1 = np.array([1.0, 0.2, 0.55]), np.array([1.0, 0.62, 0.12])
    warm = w0 + (w1 - w0) * (0.5 + 0.5 * np.sin(tau * t * 1.3))[..., None]
    return (cool + (warm - cool) * g).astype(np.float32)


def catmull(pts, n=24):
    P = [pts[0]] + list(pts) + [pts[-1]]
    out = []
    for i in range(1, len(P) - 2):
        p0, p1, p2, p3 = (np.array(P[k], np.float64) for k in (i - 1, i, i + 1, i + 2))
        for j in range(n):
            t = j / n
            out.append(0.5 * (2 * p1 + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t
                              + (-p0 + 3 * p1 - 3 * p2 + p3) * t ** 3))
    out.append(np.array(pts[-1], np.float64))
    return np.array(out)


def resample(pts, step):
    seg = np.hypot(*np.diff(pts, axis=0).T)
    cum = np.concatenate([[0.0], np.cumsum(seg)])
    m = max(int(cum[-1] / step), 2)
    d = np.linspace(0, cum[-1], m + 1)
    return np.stack([np.interp(d, cum, pts[:, 0]), np.interp(d, cum, pts[:, 1])], axis=-1)


def normals(pts):
    t = np.gradient(pts, axis=0)
    t /= np.hypot(t[:, 0], t[:, 1])[:, None] + 1e-9
    return np.stack([-t[:, 1], t[:, 0]], axis=-1)


def avoid_factor(x, y, box, pad=6.0, fade=20.0):
    """0 on the letters, 1 a little way off them: trails never cross a letter stroke.

    box is either a (1024, 1024) keep-out map (round 5: 1 in the open, 0 on the letters, built from the letters'
    own shapes) or, as in round 4, an (x0, y0, x1, y1) box."""
    if box is None:
        return np.ones_like(x)
    if isinstance(box, np.ndarray):
        ix = np.clip(np.asarray(x), 0, SIZE - 1).astype(np.int64)
        iy = np.clip(np.asarray(y), 0, SIZE - 1).astype(np.int64)
        return box[iy, ix]
    x0, y0, x1, y1 = box
    dx = np.maximum(np.maximum(x0 - x, x - x1), 0.0)
    dy = np.maximum(np.maximum(y0 - y, y - y1), 0.0)
    return smoothstep(pad, pad + fade, np.hypot(dx, dy))


# ------------------------------------------------------------------ light accumulation
class Light:
    def __init__(self):
        self.parts = {"lines": [], "points": [], "stars": [], "smoke": []}

    def add(self, kind, x, y, w):
        self.parts[kind].append((np.asarray(x, np.float64).ravel(), np.asarray(y, np.float64).ravel(),
                                 np.asarray(w, np.float32).reshape(-1, 3)))

    def buffer(self, kind):
        buf = np.zeros((N, N, 3), np.float32)
        if not self.parts[kind]:
            return buf
        x = np.concatenate([p[0] for p in self.parts[kind]]) * SS - 0.5
        y = np.concatenate([p[1] for p in self.parts[kind]]) * SS - 0.5
        w = np.concatenate([p[2] for p in self.parts[kind]])
        x0, y0 = np.floor(x).astype(np.int64), np.floor(y).astype(np.int64)
        fx, fy = (x - x0).astype(np.float32), (y - y0).astype(np.float32)
        flat = buf.reshape(-1, 3)
        for dx, dy, k in ((0, 0, (1 - fx) * (1 - fy)), (1, 0, fx * (1 - fy)),
                          (0, 1, (1 - fx) * fy), (1, 1, fx * fy)):
            xi, yi = x0 + dx, y0 + dy
            ok = (xi >= 0) & (xi < N) & (yi >= 0) & (yi < N)
            idx = yi[ok] * N + xi[ok]
            for c in range(3):
                flat[:, c] += np.bincount(idx, weights=w[ok, c] * k[ok], minlength=N * N).astype(np.float32)
        return buf


# ------------------------------------------------------------------ stars
def stars(light, rng, X, band):
    k = 720
    x, y = rng.uniform(62, 962, k), rng.uniform(62, HORIZON - 10, k)
    b = 0.12 + 0.88 * rng.uniform(0, 1, k) ** 7
    tint = np.array([[0.85, 0.9, 1.0], [1.0, 0.93, 0.82], [0.72, 0.86, 1.0]], np.float32)[rng.integers(0, 3, k)]
    light.add("stars", x, y, tint * (b * 16.0)[:, None])
    # extra faint stars in the Milky Way
    k2 = 5000
    x2, y2 = rng.uniform(62, 962, k2), rng.uniform(62, HORIZON - 10, k2)
    keep = rng.uniform(0, 1, k2) < band(x2, y2) * 0.55
    b2 = 0.15 + 0.5 * rng.uniform(0, 1, keep.sum()) ** 3
    light.add("stars", x2[keep], y2[keep], np.array([0.8, 0.85, 1.0], np.float32) * (b2 * 9.0)[:, None])
    # a few four-point sparkles
    for sx, sy, L, br in [(760, 92, 16, 1.0), (205, 300, 11, 0.7), (930, 470, 9, 0.6), (390, 250, 8, 0.55),
                          (640, 330, 10, 0.6), (80, 560, 8, 0.5)]:
        r = np.linspace(-L, L, int(4 * L) + 1)
        fall = (1 - np.abs(r) / L) ** 2.2 * br * 1.3
        light.add("stars", sx + r, np.full_like(r, sy), np.array([0.9, 0.95, 1.0]) * fall[:, None])
        light.add("stars", np.full_like(r, sx), sy + r, np.array([0.9, 0.95, 1.0]) * fall[:, None])
        light.add("stars", [sx], [sy], np.array([0.9, 0.95, 1.0]) * 30.0 * br)


# ------------------------------------------------------------------ the scene
def render(seed=11, sea_detail=1.0):
    """The tile's picture (no frame, no letters): (N, N, 3) floats in 0..1."""
    rng = np.random.default_rng(seed)
    X, Y = grid()
    sea = Y > HORIZON
    t = np.clip((Y - HORIZON) / (SIZE - HORIZON), 0.0, 1.0)

    sky = ramp(Y, [(0, (0.010, 0.026, 0.075)), (280, (0.018, 0.058, 0.140)), (520, (0.030, 0.110, 0.200)),
                   (HORIZON, (0.075, 0.235, 0.300))])
    water = ramp(Y, [(HORIZON, (0.045, 0.175, 0.215)), (740, (0.026, 0.110, 0.150)),
                     (SIZE, (0.008, 0.045, 0.075))])
    img = np.where(sea[..., None], water, sky)

    # the Milky Way: a soft band of cloud and dust across the upper sky
    p0, p1 = np.array([180.0, 30.0]), np.array([1010.0, 470.0])
    dvec = (p1 - p0) / np.linalg.norm(p1 - p0)

    def band(x, y):
        d = (x - p0[0]) * dvec[1] - (y - p0[1]) * dvec[0]
        return np.exp(-(d / 100.0) ** 2) * (y < HORIZON - 40)
    mw = band(X, Y)
    cloud = noise(rng, [(34, 34, 0.6), (11, 11, 0.32), (3.5, 3.5, 0.18)])
    lanes = noise(rng, [(20, 9, 1.0)])
    neb = mw * np.clip(0.5 + 0.42 * cloud, 0, None) * (1.0 - 0.35 * np.clip(lanes, 0, None))
    img += neb[..., None] * np.array([0.14, 0.15, 0.24], np.float32)
    img += (mw * np.clip(cloud - 0.8, 0, None))[..., None] * np.array([0.10, 0.08, 0.16], np.float32)

    # far clouds just above the horizon
    clouds = noise(rng, [(70, 6, 0.7), (24, 2.5, 0.4)])
    cmask = np.clip(clouds - 0.15, 0, None) * smoothstep(HORIZON - 130, HORIZON - 60, Y) * (Y < HORIZON - 4)
    img *= (1.0 - 0.22 * np.clip(cmask, 0, 1))[..., None]
    img += (np.clip(cmask, 0, 1) * smoothstep(0.6, 1.4, clouds) * 0.05)[..., None] * np.array([0.5, 0.8, 0.9])

    # glow along the horizon, strongest behind the wordmark
    hx = 0.35 + 0.65 * np.exp(-((X - 512) / 330.0) ** 2)
    hg = (np.exp(-((Y - HORIZON) / 10.0) ** 2) * 0.20 + np.exp(-((Y - HORIZON) / 85.0) ** 2) * 0.07) * hx
    img += hg[..., None] * np.array([0.35, 0.78, 0.88], np.float32)

    # the sea: waves as streaks, fine at the horizon and broad close by, and a light path under the wordmark
    fine = noise(rng, [(14, 0.9, 0.7), (5, 0.6, 0.4)])
    coarse = noise(rng, [(46, 3.4, 0.7), (16, 1.6, 0.45)])
    tw = t ** 0.7
    wv = fine * (1 - tw) + coarse * tw
    img = np.where(sea[..., None], img * (1.0 + 0.24 * sea_detail * wv)[..., None], img)
    lw = 26.0 + 250.0 * t ** 0.85
    path = np.exp(-((X - 512) / lw) ** 2) * (0.9 * (1 - t) ** 1.5 + 0.08)
    glint = np.clip(wv - 0.3, 0, None) ** 1.6 * path * sea_detail
    far = np.clip(wv - 1.5, 0, None) * 0.08 * (1 - t) * sea_detail
    shine = glint[..., None] * np.array([0.62, 0.92, 1.0]) * 0.8 + (path * 0.11)[..., None] * np.array(
        [0.30, 0.75, 0.85]) + far[..., None] * np.array([0.5, 0.85, 1.0])
    img = np.where(sea[..., None], img + shine, img)

    # gentle vignette
    v = ((X - 512) ** 2 + (Y - 470) ** 2) / 600.0 ** 2
    img *= (1.0 - 0.30 * np.clip(v, 0, 1.6) ** 1.5)[..., None]
    img = np.clip(img, 0, 1)

    # light: stars, then pyreflies
    lt = Light()
    stars(lt, rng, X, band)
    stars_l = lt.buffer("stars")
    stars_l = blur(stars_l, .45) + .25 * blur(stars_l, 2)
    stars_l *= (~sea)[...,None]
    def down(a):
        return a.reshape(1024, SS, 1024, SS, -1).mean(axis=(1,3)).astype(np.float32)
    return dict(bg=down(img), stars=down(stars_l), waves=down(wv)[:,:,0])

if __name__ == '__main__':
    np.savez('sky.npz', **render(seed=26061))
