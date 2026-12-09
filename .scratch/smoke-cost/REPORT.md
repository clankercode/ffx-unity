ready dc181a7d

# B202 smoke-cost

**Cause.** `PyreSmoke.Build` (`Effects/Remaster/PyreSmoke.cs:879`, managed `:910`) built every ribbon on the main
thread. In zkrn03 that was 3.44 ms: ribbons 2.27, gather 0.54, cull 0.53.
**Fix.** `PyreSmoke.Jobs.cs:103` runs `GeometryJob` (`:330`, parallel per fly), then `LayoutJob` (`:670`), then
`CopyJob` (`:701`), all in the same frame. It's the default for every user (field, deaths, opening);
`--pyre-smoke-managed` keeps the old path. No LOD, so the look is unchanged.
**Largest difference measured:** 0.426 px / 1.35 % (EditMode). It comes from the turn cap's acos at ribbon ends with
near-zero steps (`PyreSmoke.cs:1227` vs `PyreSmoke.Jobs.cs:745`). Live: ≤1.6e-5.

## Cost (x-left --exclusive, ms)

| | jobs | managed |
|---|---|---|
| zkrn03 smoke.build mean/p95 | 0.225/0.283 | 3.760/5.369 |
| zkrn03 Rem−Cla main/render/GPU | +0.419/+0.110/+0.328 | +4.179/+0.164/+0.673 |
| maca04 smoke.build | 0.096/0.122 | 0.786/0.974 |
| maca04 Rem−Cla main/render/GPU | +0.210/+0.120/+0.206 | +1.257/+0.164/+0.722 |
| death, 64 flies: main with−without (p95 with) | +0.211 (3.31) | +2.919 (6.46) |
| opening Rem−Cla main/render/GPU | +0.078/+0.122/+0.259 | +0.200/+0.107/+0.288 |

GPU others <1.5 %. Death runs fail only the 0.5 ms GPU budget gate (B109's draw cost).

## GC per frame

The 11.2 KB/frame was the self-test's own probe buffers (about 1.5 MB per span, reset inside the timed window).
`FieldPyreflySelfTest.cs` now warms them first.
zkrn03 Classic/Remastered: 171/173 B. maca04: 181/182 B.
`--probe-alloc` (`Debug/BenchSamples.cs`) reads 0 B in smoke.build, fp.capture, fp.place and every other span.
The ~170 B is also in Classic and outside all spans: the engine/SRP player loop, not ours.

## Pictures, managed vs jobs, same frame

In `.scratch/smoke-cost/pics/*/`, `*-crop.png` shows the nearest fly as managed | jobs | diff×8. Mean |RGB diff|:
- zkrn03 0.00000/255
- death 0.00033
- Ochu 0.00435
- opening 0.454

The opening's mesh A/B moves 0.0001 px; its difference is scene noise across 46 % of the frame, not the flies.

## Checks

- `unity.sh check` ok.
- EditMode `Pyre|IntroPyreflies|PyreSmoke|Effect`: 139 total, 135 passed, 0 failed, 4 skipped, including
  `TheJobsBuildAllocatesNothingPerFrame`.
- sweep 7 15 27: 3/3 PASS, exact map/update matches, worst 9.3/255.

## Owner check

Remastered, Pyreflies on. Walk zkrn03 (devsave 96) and Macalania, kill a big fiend, and watch the opening. The flies
should look as before at ×1/×2/×4 and paused, and zkrn03 frame time should be lower.

## Lua

The per-vertex build stays in C#/Burst. Lua drives flies through the existing API.
