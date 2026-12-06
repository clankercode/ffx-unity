ready 6d78e0ca

# Lane B120 `clear-gaps` — Report

## Cause
In Kilika (`ptkl13`, map 46) and dozens of other 3D field rooms, distant ocean cylinders (`m29/30`, radius 1219.6, `y = -93.7..-0.1`, `-4.4°`) and sky/horizon domes end at shallow angles below the horizon while foreground water/floors end closer in. The game's own camera never views that gap, so its clear colour (`s.Look.Background`, e.g. Kilika's `RGB(26, 34, 114)`) stayed hidden; FFXU's Third-person, First-person and Free cameras look down over the foreground edge and under the far rim into empty clear colour.

## Rule
Two complementary C#/URP mechanisms (kept in C#/HLSL because they generate runtime meshes and run a URP RenderGraph pass; no settings row added because cost is <0.1 ms):
1. **Far-scenery bottom skirts (`FarScenerySkirt.cs`)**: At map load, finds open bottom-rim boundary edges on the lowest-reaching far shells (`DobjKind == 1` with `width >= 0.25 * roomWidth && >= 100`, or centered unmarked UV-scrolled/water domes with `width >= 0.65 * roomWidth && >= 200`), extrudes downward in the rim's own material and fog, and caps full shells (`>= 10/16` sectors). Non-water rims clamp UVs (no cloud wrap); solid-rim water cylinders continue tiling `v` and sort at queue `3790` (`ClassicMaterials.RenderQueue`) strictly before foreground `postTransparent` water (`3800`). Blended rims fading below `0.5` alpha are left to `HorizonFillPass` to avoid opacity seams.
2. **Below-horizon empty-depth fill (`HorizonFillPass.cs`, `HorizonFill.shader`)**: Runs at `BeforeRenderingTransparents` at `UNITY_RAW_FAR_CLIP_VALUE` (`ZTest LEqual`, `ZWrite Off`) for remaining empty depth below the horizon (`ray.y < 0`), filling with curved room fog (`Curve(_ffx_fog_colour * _ffx_colour_scale)`) or dark neutral fallback `(0.05, 0.05, 0.06)` when fog is off.

Both are active in **both Classic and Remastered** in own cameras (`Third`, `First`, `Free`), and completely off in `CameraMode.Game` (sweep bit-exact), under `--no-sky`, in 2D-only rooms, and with `--no-clear-gaps`.

## Census (all 224 3D field rooms, offline ray-cast)
- **All 224 3D field rooms**: **167** had `>= 1%` below-horizon clear before (`157` in TP 1x); **96** received skirts (**59** closed to `0.0%` by skirts alone); **0 / 224** remain gapped after skirts + `HorizonFillPass`.
- **150 pure-3D rooms**: **116** gapped before -> **73** skirted (**48** closed to `0.0%` by skirts alone) -> **0 / 150** after.

## Checks & Evidence
- `tools/unity.sh check`: `FFXU compile ok` (post-merge `6d78e0ca`).
- `tools/unity.sh test EditMode "ClearGapsTests|SkyToggleTests|SkyAndCameraTests"`: **20/20 passed, 0 failed, 0 skipped** (8 new `ClearGapsTests`).
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, exact map/update matches (mean RGB diff `9.045 / 6.891 / 6.667`).
- `--selftest-sky --devsave=7` (`x-boss` hidden): **PASS**; Kilika `--no-sky` verified (`kilika-rem-nosky.png`).
- **Windowed `x-left` pictures (both looks, before/after)**: `.scratch/clear-gaps/kilika-before-after.png` (`ptkl13`, `54.5% -> 0.0%`), `mcyt00-y315.png` (`83.7% -> 0.0%`), `bsil02-y315.png` (`77.5% -> 0.0%`), `nagi01-y270.png` (`73.1% -> 0.0%`).
- **Cost (`x-left` `--exclusive`, Kilika `ptkl13` map 46, Third person yaw 180 zoom 2.5, 1861×1024 Vulkan, RX 5700 XT)**:
  - Remastered before: main work `3.56/4.22/4.76`, render `1.01/1.34/1.43`, GPU `2.62/3.06/3.08` ms (mean/p95/p99; gap 262.5 fps, p99 4.84 ms). `GPU during the run: others 0.5% on average, 1.1% at most, shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 33% at most`.
  - Remastered after: main work `3.61/4.27/4.70` (+0.05), render `1.04/1.37/1.48` (+0.03), GPU `2.67/3.34/3.36` (+0.05) ms (gap 258.3 fps, p99 4.88 ms). `GPU during the run: others 0.5% on average, 1.1% at most, shader clock 800-1375 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 32% at most`.
  - Classic before: main work `2.47/3.01/3.29`, render `0.58/0.76/0.83`, GPU `1.74/1.80/1.81` ms (gap 378.8 fps). `GPU during the run: others 0.5% on average, 1.0% at most, shader clock 800-1090 MHz, memory clock 100-875 MHz; box CPU busy 21% on average, 25% at most`.
  - Classic after: main work `2.54/3.11/3.33` (+0.07), render `0.58/0.76/0.82` (0.00), GPU `1.83/2.02/2.03` (+0.09) ms (gap 371.1 fps). `GPU during the run: others 0.5% on average, 0.9% at most, shader clock 800-1070 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 27% at most`.

## Left in `.scratch/clear-gaps/`
Cited evidence only (8.6 MB): 5 comparison PNGs, 4 benchmark JSONs + `gpu-others.txt`, offline census scripts/JSONs, `PROMPT.md`, and `REPORT.md`. Remote run folders cleaned on `x-left` and `x-boss`.
