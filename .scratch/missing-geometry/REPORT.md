ready 5bd43f47

# Lane B159: missing-geometry

## Causes & General Fixes

1. **`ptkl02` building & ship invisible in Remastered (renders in Classic)** — `WaterRuntime.ScanMirrored` hid entire map renderers (`forceRenderingOff`) as baked upside-down water reflections without checking bounds above the water plane, without a minimum underwater triangle count, and by dropping zero-share submeshes from its average. A single mirrored seabed triangle on the hut (`FBXASC052_Shape2`, y=[-9.2, 85.3]) and two on the ship (`FBXASC0506_0Shape`, y=[-34.3, 146.8]) hid both.
   - **Fix**: Added `FloraUnderwater.MirroredCounts` and `WaterRules.IsBakedReflection` (`MaxReflectionAboveWater = 2f`, `MinReflectionTriangles = 8`, triangle-weighted share across all submeshes >= 0.6). Offline audit across all 240 3D maps (74 with level water): eliminated all 18 false-positive hides across 10 maps (`ptkl02`, `bvyt10`, `genk01`, `slik11`, `znkd03`, `znkd04`, `znkd07`, `znkd10`, `bika00`, `mcfr12`, `mcfr13`) while keeping genuine pure-below-water reflections hidden (`klyt00`, `bika00` oasis palms, `znkd07`, `znkd10`).
2. **`cdsp02` crane (`m133`) invisible in both looks** — `StateView3D.BoneDriver` skipped `BuildRigid` whenever `_bones.Length > 0`. Models combining a `SkinnedMeshRenderer` with rigid `MeshRenderer` parts left all rigid parts unposed at local `(0,0,0)` (affecting 32 models across all 857 characters, including `m133` Crane [1+12], `m110` Oblitzerator [1+3], `m111`, `m122`, `m126`, `m131` Seymour Omnis, `m132`, `m140`, and 5 aeons).
   - **Fix**: `BoneDriver` always builds and ticks rigid parts for non-skinned renderers (skipping `SkinnedMeshRenderer`), and `PosedPart` falls through to `_rigid` when no skinned bone is posed.
3. **`lchb01` far-left flag (`f030..f035`) & `ptkl16` pier NPC (`n035`/`n030`) popping on widescreen** — `GameStateView.Shows` followed the game's narrow 16:9/4:3 frustum bit (`Hidden & 0x08`, `graphicCharacterInstanceIsVisible`), culling actors inside Unity's wider/taller viewport.
   - **Fix**: Split `CameraHideBits` into `FrustumHideBit` (`0x08`) and `DistanceHideBit` (`0x20`, `ChrSetClipZ`). In Game camera mode when `ViewWiderThanGame` holds, actors hidden solely by `0x08` are drawn if `InPaddedFrustum` (`halfExtent = 35f`, zero-alloc cached `Plane[6]`) passes. `ChrSetClipZ` (`0x20`), all script/event/battle hides, and 16:9 behavior remain unchanged.

## All-Rooms Live Census (Before vs After, Both Looks, 16:9 & 21:9)

Harness: `MissingGeometrySelfTest` (`--selftest-missing-geo-census`, comparing against `--missing-geo-legacy` at `38251477`), covering 81 unique devsave field rooms, 12 warped water/case rooms, and 7 battle scenes (`cdsp00_a`, `cdsp02`, `genk09`, `maca02`, `ssbt03`, `sins03`, `sins06`); raw TSVs in `.scratch/missing-geometry/census_final/`.

| Suite | Checked (unique maps) | Water false positives (before -> after) | Unposed mixed-rigid (before -> after) | Widescreen frustum drops (before -> after) | Remaining benign/transient |
| --- | --- | --- | --- | --- | --- |
| 16:9 (`1280x720`) | 99–100 entries (96 maps) | 9 -> **0** | 2 (`stbv01` `m126`, `sins03` `m131`) -> **0** | 0 -> **0** | 5 genuine baked water reflections (`klyt00`, `bika00`, `znkd07`, `znkd10`), 3 B110 uncolored A2C 0-pixel blockers (`klyt05`, `mcyt00`, `sins06`), 1 transient 1-frame weapon spawn (`cdsp02` `w066`) |
| 21:9 (`2520x1080`) | 98–99 entries (95–96 maps) | 8 -> **0** | 2 (`stbv01` `m126`, `sins03` `m131`) -> **0** | 32 rooms -> **0** (1 transient async load in `dome00` Rem, resolved in Classic) | Same 5 genuine baked reflections + 3 B110 blockers; 1 unreachable cutscene save (`devsave:24` `lchb13` transitions immediately) |

Plus `cdsp02` battle case (`15,0,0`, settled 2.5s): BEFORE `rigid=4/19` (16:9) / `5/20` (21:9) [`m110` 0/3, `m133` 0/12] -> AFTER `19/19` / `20/20` (both looks).

## Pictures (`.scratch/missing-geometry/shots/`)

Before/after pairs in both Remastered (`_rem.png`) and Classic (`_cla.png`) at 16:9 (`1280x720`) and 21:9 (`2520x1080`):
- `ptkl02_{before,after}_{16x9,21x9}[_ship]_{rem,cla}.png` (hut + S.S. Winno ship restored in Remastered; widescreen NPCs/chest restored)
- `cdsp02_{before,after}_{16x9,21x9}[_wide]_{rem,cla}.png` (crane `m133` boom/hydraulics and Oblitzerator `m110` back engines restored in both looks)
- `lchb01[_up|_walk]_{before,after}_{16x9,21x9}_{rem,cla}.png` (far-left flags `f030..f033` and NPCs stay visible on 21:9; 16:9 unchanged)
- `ptkl16_{before,after}_{16x9,21x9}_{rem,cla}.png` (pier villager `n030` / pier NPC `n035` stay visible on 21:9; 16:9 unchanged)

## Checks & Cost

- **Compile**: `tools/unity.sh check` at `5bd43f47` -> `FFXU compile ok`.
- **EditMode**:
  - Full suite at `38251477`: `2311 total, 2300 passed, 0 failed, 11 skipped` (stamped).
  - Post-merge filtered (`WaterRulesTests|CharacterPoseTests|CameraCullTests|ViewportTests|GameStateViewActorsCacheTests`) at `5bd43f47`: `86/86 passed, 0 failed`.
- **Sweep**: `tools/xleft.sh --host x-left sweep 7 15 27` at `38251477`: `3/3 PASS exact` (`7: mean=9.165`, `15: mean=6.896`, `27: mean=6.666`, all `matched=True`, within `12/255`).
- **Cost** (`x-left --exclusive --fresh`, `1861x1024`, Remastered, Vulkan RX 5700 XT, head-to-head on `38251477` vs `--missing-geo-legacy`):
  - **Besaid (`bsil00`)**:
    - Before: `work 3.86/5.22/5.74 ms, render 1.22/1.63/1.79 ms, gpu 3.00/4.43/5.15 ms` (mean/p95/p99), `568 draws, 0.7 KB GC` (`236.3 fps, p99 6.04 ms`). `GPU during the run: others 0.5% on average, 1.3% at most (14:06:56 gnome-shell:1.3), over 10 samples; GPU busy 52% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 25% on average, 34% at most`
    - After: `work 3.95/5.34/6.05 ms, render 1.25/1.65/1.80 ms, gpu 3.09/4.80/5.28 ms` (mean/p95/p99), `568 draws, 0.6 KB GC` (`230.1 fps, p99 6.26 ms`). `GPU during the run: others 0.5% on average, 1.3% at most (14:06:27 gnome-shell:1.3), over 10 samples; GPU busy 51% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 26% on average, 35% at most`
  - **Luca (`lchb02`)**:
    - Before: `work 3.06/4.31/5.27 ms, render 0.82/1.10/1.23 ms, gpu 2.32/3.28/3.74 ms` (mean/p95/p99), `426 draws, 18.9 KB GC` (`296.9 fps, p99 5.40 ms`). `GPU during the run: others 0.4% on average, 1.3% at most (14:09:48 gnome-shell:1.3), over 24 samples; GPU busy 62% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 37% at most`
    - After: `work 3.07/4.35/5.00 ms, render 0.81/1.12/1.20 ms, gpu 2.35/3.31/3.77 ms` (mean/p95/p99), `428 draws, 19.0 KB GC` (`295.1 fps, p99 5.38 ms`). `GPU during the run: others 0.4% on average, 1.3% at most (14:08:08 gnome-shell:1.3), over 24 samples; GPU busy 62% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 35% at most`
- **Privacy**: `python3 -I tools/check-privacy.py` -> `privacy: clean`.

## Files Changed

- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Flora/FloraUnderwater.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Water/WaterRules.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Water/WaterRuntime.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/StateView3D.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/GameStateView.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/MissingGeometrySelfTest.cs` (+ `.meta`)
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/WaterRulesTests.cs`
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/CharacterPoseTests.cs`
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/CameraCullTests.cs`

## Notes

- **Lua vs C#**: All three root causes live in core C# 3D water scanning, character skeleton/rigid posing, and per-frame actor frustum visibility (`WaterRuntime`, `StateView3D.BoneDriver`, `GameStateView.Actors`), so the fixes stay in C#.
- **Cleanup & `.scratch/`**: Cleaned remote run folders on `x-left` and `x-boss` (`clean --all`) and deleted all owner save copies. Left in `.scratch/missing-geometry/`: `shots/` (60 cited before/after PNGs), `census_final/` (20 census TSVs), `summarize_census.py`, and the lane prompts/report.

## Owner Check

Load your saves at Kilika Port (`ptkl02`: verify the wooden hut and paddle-wheel ship render in Remastered), Oblitzerator (`cdsp02`: verify the full crane boom/arm and Oblitzerator's top engines render in both Remastered and Classic), Luca Dock (`lchb01` on widescreen: walk up/right and confirm far-left flags do not blink out), and Kilika pier (`ptkl16` on widescreen: confirm NPCs on the far left/right of the pier stay visible without popping in).
