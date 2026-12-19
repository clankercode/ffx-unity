#!/usr/bin/env python3
"""Review B560: the test's counters, the edge margin and the sheet differences from the dumped sheets."""
import os
import sys

import numpy as np

out = sys.argv[1]
W, H, F = 160, 128, 10


def load(name):
    a = np.fromfile(os.path.join(out, name + ".rgba"), dtype=np.uint8).reshape(H, F * W, 4)
    return np.stack([a[:, f * W:(f + 1) * W] for f in range(F)])  # frame, y, x, rgba


dev = [load("old-look%d" % i) for i in range(3)]
head = [load("new-look%d" % i) for i in range(4)]
print("HEAD looks: the sheet test's counters per frame [min..max]; thresholds opaque>3500 green>2000 dark>900 "
      "diff>1200 (frames 1..9), edge=0 within 3 px")
for i, s in enumerate(head):
    op, gr, dk, df, margin = [], [], [], [], 99
    for f in range(F):
        c = s[f].astype(int)
        o = c[..., 3] > 200
        op.append(int(o.sum()))
        gr.append(int((o & (c[..., 1] > 100) & (c[..., 1] > c[..., 0] + 20) & (c[..., 1] > c[..., 2] + 20)).sum()))
        dk.append(int((o & (c[..., 0] < 70) & (c[..., 1] < 70) & (c[..., 2] < 50)).sum()))
        if f:
            df.append(int((np.abs(c - s[f - 1].astype(int))[..., [0, 1, 3]].sum(-1) > 24).sum()))
        ys, xs = np.nonzero(c[..., 3] > 0)
        margin = min(margin, int(min(xs.min(), ys.min(), W - 1 - xs.max(), H - 1 - ys.max())))
    print("  look %d: opaque %5d..%5d  green %5d..%5d  dark %4d..%4d  diff %5d..%5d  nearest ink %d px from the cell edge"
          % (i, min(op), max(op), min(gr), max(gr), min(dk), max(dk), min(df), max(df), margin))


def cmp(a, b, la, lb):
    d = np.abs(a.astype(int) - b.astype(int)).sum(-1)
    n = int((d > 0).sum())
    if n == 0:
        print("  %s vs %s: IDENTICAL" % (la, lb))
        return
    ys, xs = np.nonzero(d.max(0))
    print("  %s vs %s: %d px differ in 10 frames (%d by more than 24), x %d..%d y %d..%d"
          % (la, lb, n, int((d > 24).sum()), xs.min(), xs.max(), ys.min(), ys.max()))


print("sheet differences:")
cmp(dev[0], head[0], "ffxu-dev Sprint (B555's shipped sheet)", "HEAD Sprint")
cmp(dev[0], head[1], "ffxu-dev Sprint (B555's shipped sheet)", "HEAD Button (shipped)")
for i, j in ((1, 2), (1, 3), (2, 3), (2, 0), (3, 0)):
    cmp(head[i], head[j], "HEAD look %d" % i, "HEAD look %d" % j)
