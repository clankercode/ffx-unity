review clear-gaps: land with follow-ups
2345ec3d

## Findings & Fixes
- **High — `FarScenerySkirt.cs:148-504` (fixed in `abd51b65`)**: `BuildForMap` filtered `IsLowestInGroup` per whole `Mesh` and `BuildSkirtMesh` welded edges per submesh in local space. On 30 multi-submesh domes (`maca00`, `mihn00`, `mtgz08`, `mtgz03`, `bsil05_a`, `bsil06`, `kino04`, `kino07`, `sins02`, `cdsp01`, `stbv01_a`, `slik00`), upper submeshes extruded walls down through lower rings; on 4 transformed nodes (`mihn02 m58` rotated 180°, `bika01` 1.257× scale, `stbv01_a`, `kino07`), local `-Y` pointed wrong/upward; and unmarked upper dome `slik11 m1` (`+28.7`) extruded an opaque wall over ocean/underwater cylinder `m0`/`m2`. Fixed by evaluating bounds/candidates per submesh in map space (`localToMap`), welding edges across all submeshes of a mesh, and rejecting unmarked non-water domes above a lower wide perimeter shell (87 skirted rooms / 154 skirts across 197 cached GLBs).
- **Medium — `HorizonFillPass.cs:86-122`, `ClassicLibrary.cs:428-435` (fixed in `2345ec3d`)**: `HorizonFillPass` still scheduled a RenderGraph pass when looking above the horizon or inside a watertight 360° opaque skirt, and `DisposeSkirts` called `Object.Destroy` directly. Added `FrustumSeesBelowHorizon` and closed-loop 16/16 `OpaqueSeal` checks (32 sealed rooms incl. Kilika `ptkl13`) to skip the pass completely, and switched `DisposeSkirts` to `CoreUtils.Destroy`.
- **Verified clean**: Classic queue `3790` touches only 5 far-ocean rooms (`ptkl01/02/13/16`, `kino07`) before foreground `3800` water and before `AfterRenderingTransparents` effects (pyreflies, fire, falling water, underwater); Room Map (B96) / Esc map still (B111) read `MapParts` (no skirts) on their own `CommandBuffer`; `bvyt09` fill matches identically on Vulkan, OpenGL 4.6 (`--api glcore`, bottom-right RGB `2/17/20` on both vs `3/3/4` before), and FSR 1 at 67% scale; `selftest-sky` and 20 room jumps (`FoliageSelfTest --foliage-path-leak=20`) stay flat (`totalRT delta=0`, native `+0.9 MB`, GC `-6.7 MB`, steady `0 B/f`, F7 round-trip `2 px`).

## Checks (post-fix `2345ec3d`)
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode 'ClearGapsTests|SkyToggleTests|SkyAndCameraTests'`: **24/24 passed, 0 failed, 0 skipped** (12 `ClearGapsTests`, +4 review tests).
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, exact map/update matches (mean RGB diff `9.162 / 6.897 / 6.667`).
- `tools/xleft.sh --host x-boss run --headless ... --selftest-sky --devsave=7`: **PASS**.
- Pictures: inspected all 5 lane PNGs plus new matched Third-person pair in fill-closed `bvyt09` (`devsave=73`, y090, 0 skirts, `.scratch/clear-gaps/bvyt09-review.png`), Kilika post-fix, OpenGL 4.6, and FSR 1 67%.
- Cost (`x-left --exclusive`, Kilika `ptkl13` map 46, Third person y180 z2.5, 1861×1024 Vulkan, RX 5700 XT, GC `0/0/0`):
  - Before (`--no-clear-gaps`): main work `3.60/4.29/4.88`, render `1.02/1.36/1.48`, GPU `2.65/3.06/3.08` ms (mean/p95/p99; gap `3.85 ms`, `259.5 fps`). `GPU during the run: others 0.5% on average, 1.1% at most, shader clock 800-1510 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 31% at most`.
  - After (`2345ec3d`): main work `3.59/4.25/4.86` (-0.01), render `1.03/1.35/1.47` (+0.01), GPU `2.66/3.32/3.33` (+0.01) ms (gap `3.86 ms`, `259.4 fps`). `GPU during the run: others 0.5% on average, 1.3% at most, shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 25% on average, 35% at most`.

## Follow-ups
- In rooms with no sky above the horizon whose clear colour differs from fog (`mcyt00`), `HorizonFillPass` produces a visible horizontal transition at `ray.y = 0` when looking off-stage; extending or blending across the horizon in sky-less rooms is a polish follow-up.
- In `genk00`, `DobjKind == 1` sky cylinder `m19` (radius `301.2`) already sits inside distant terrain `m35` (`x = -491.2`); live spot-check in Mushroom Rock Aftermath if visited in Free/Third camera.
- Battle stages (`/btlmap/`) inherit the rule only in `CameraMode.Free` (Third/First suspend to `Game` in battles); acceptable, worth a quick Free-cam battle spot-check later.
