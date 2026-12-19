#!/usr/bin/env python3
"""Review B560: three counting probes in a copy of AutosaveCactuarSprite.cs (never the repo's file)."""
import pathlib
import sys

src, dst = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2])
s = src.read_text()


def sub(old, new):
    global s
    assert s.count(old) == 1, (old, s.count(old))
    s = s.replace(old, new)


sub("private static byte ToByte(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);",
    "private static byte ToByte(float v) { Harness.Stats.ToByte_(v); "
    "return (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255); }")
sub("float a = c.a * cov;\n                if (a <= 0.0001f) return;",
    "float a = c.a * cov;\n                Harness.Stats.Blend_(x, y, c.r, c.g, c.b, a, c.a, cov);\n"
    "                if (a <= 0.0001f) return;")
sub("float a = SmoothStep(1f - r) * _s.Blush * _s.BlushColor.a;",
    "float a = SmoothStep(1f - r) * _s.Blush * _s.BlushColor.a; Harness.Stats.Blush_(a);")
dst.parent.mkdir(parents=True, exist_ok=True)
dst.write_text(s)
