ready 7c11089e

# Lane B83 `frame-leftovers` report

Branch `lane/frame-leftovers` at `7c11089e` (merged `ffxu-dev` `1319615a`).
Commits: `7541236b` (`Actors()` cache), `a1a1ace1` (blob shadow bone cache & rebuild rule), `516244c6` (`--foliage-room-clip`), `797a0750` + `ef1be772` + `60058b4f` (budgeted async/worker foliage setup & Awake pre-creation), `bc59057f` (adapt B77 `StateView3D.RetireUnseen`), `cb924957` (`docs/performance.md`).

## Before and after (x-left `--exclusive`, 1920×1080 fullscreen, 10 s uncapped, 2 runs each)

Baseline `1f9b82aa` vs after `60058b4f` (same base before B76/B77 landed on `ffxu-dev`). Frame time is work (`main_work_minus_present_wait`), not gap; all times ms.

| Scene | fps r1 / r2 | work mean/p95/p99 | upd / btw mean | render mean/p95/p99 | GPU mean/p95/p99 | gap p99 / max |
|---|---|---|---|---|---|---|
| Classic kami01 (save 52) before | 253.6 / 252.6 | 3.81 / 7.31 / 7.75 | 7.22 / 3.35 | 0.53 / 0.70 / 0.77 | 1.23 / 1.27 / 1.28 | 7.88 / 43.7, 32.7 |
| Classic kami01 (save 52) after | 282.1 / 284.5 | 3.37 / 6.94 / 7.37 | 6.90 / 2.95 | 0.55 / 0.70 / 0.77 | 1.23 / 1.26 / 1.28 | 7.49 / 31.1, 50.0 |
| Classic Besaid (save 7) before r1 | 277.9 | 3.32 / 7.11 / 7.71 | 7.06 / 2.87 | 0.71 / 0.94 / 1.01 | 1.95 / 1.98 / 1.99 | 7.91 / 46.1 |
| Classic Besaid (save 7) before r2 (49% CPU) | 252.1 | 3.74 / 8.06 / 9.16 | 7.90 / 3.18 | 0.69 / 0.98 / 1.15 | 1.95 / 1.98 / 1.99 | 9.29 / 31.3 |
| Classic Besaid (save 7) after | 299.6 / 298.5 | 3.06 / 6.95 / 7.56 | 6.91 / 2.64 | 0.72 / 0.94 / 1.02 | 1.95 / 1.98 / 1.99 | 7.74 / 44.7, 22.8 |
| Remastered Besaid walk before | 277.8 / 278.4 | 3.23 / 3.88 / 20.56 | 7.10 / 2.81 | 0.88 / 1.20 / 1.34 | 2.35 / 3.78 / 4.32 | 20.53 / 158.6, 161.8 |
| Remastered Besaid walk after | 284.4 / 273.9 | 3.22 / 4.15 / 19.68 | 6.80 / 2.83 | 0.87 / 1.20 / 1.39 | 2.35 / 3.93 / 4.39 | 19.76 / 151.0, 152.2 |

**GPU during the runs:** others 0.1% avg (0.4–0.6% max) across all 12 runs; shader 800–1140 MHz (kami01), 800–805 MHz (Besaid), 800–2020 MHz (walk), mem 100–875 MHz; box CPU busy 22–24% avg (26–35% max) on quiet runs, except Classic Besaid before r2 (30% avg / 49% max) and Remastered walk after r2 (28% avg / 42% max).

### Three costs: before → after

1. **Blob shadows + `Actors()` (Classic kami01 & Besaid):** kami01 work mean fell **0.44 ms** (3.81 → 3.37 ms; +30.2 fps) and p99 **0.38 ms** (7.75 → 7.37 ms; between-update frames 3.35 → 2.95 ms). Besaid work mean fell **0.26 ms** vs quiet r1 (3.32 → 3.06 ms; +21.2 fps) and p99 **0.15 ms** (7.71 → 7.56 ms).
2. **Foliage room set-up (Remastered `bsil00 → bsil02`):** before, `bsil02` had two single-frame main-thread hitches: `SetRoom` **64.9 / 73.5 ms** (93 sync `ReadPixels`, `PreLateUpdate` **75.00 / 82.19 ms** in `slowest_frames`) plus `BuildGrass` **32.4 / 28.5 ms** (`bsil00`: 158.7–161.9 ms + 137.6–140.9 ms). After, `bsil02` totals **6.4 / 6.9 ms** main-thread with **worst single foliage frame 2.1 ms `[Assets:cover]` / 2.5 ms `[Assets:walkField]`** (50 deduplicated async reads; `bsil00` worst frame **6.3 / 6.7 ms**), well below 16 ms.
3. **Worst single frame of the room change:** zero foliage frames remain in `slowest_frames` (peak `LateUpdate` dropped from 75.0–82.2 ms to 5.1–5.6 ms). The worst single frame is now **145.83 / 151.13 ms**, almost all in `Update/ScriptRunDelayedDynamicFrameRate` (141.70 / 147.17 ms: glTFast async room/character continuations; `LateUpdate` 0.30 ms).

## How each fix works & why the picture is unchanged

- **`GameStateView.Actors()` (`GameStateView.cs`, `MapView.cs`, `StateView3D.cs`):** double-buffered, sealed `ActorFrameList` (`IReadOnlyList<ActorFrame>` with struct enumerator; does not implement `IList`/`ICollection`), keyed on `(frame, Decoded, Current, Previous, Alpha, OwnCamera)`, with snapshot-level transform lookup reuse. Identical `ActorFrame` data, read-only by type.
- **Blob shadows (`GroundShadowRule.cs`, `GroundShadowView.cs`):** one-time skeleton scan per `(Model, Root)` picks 5–8 anchor bones (`SelectSampledBones` + `BuildShapeFromSampled`); per-caster `CasterCache` reuses `Shape`, `Box`, and `MaterialPropertyBlock` when neither `Decoded` nor caster root/light changed (`ShouldRebuildShape`, `ShouldRebuildBox`), while still updating smoothly every frame a caster moves. Shadow-delta stills (before vs after, `x-boss` Vulkan) match with mean abs diff **0.003/255** (kami01) and **0.017/255** (Besaid); Remastered Besaid `GroundShadowSelfTest` PASS (`off: 6 casters, 222 boxes; high: 0 casters, realtime=True`).
- **Foliage room set-up (`FoliageRuntime.cs`, `FoliageBudgetSplitter.cs`, `FoliageGrass.cs`, `Flora*.cs`):** 6-phase setup under a ~2 ms/frame main-thread budget (`ExtractParts` → 1D-strip `AsyncGPUReadback` `ProbeTextures` immune to Vulkan Y-flip → `WaitGpuAndFloor` → off-thread `WorkerCompute` for shape/texture/classify/weights/edge/grass/cover/bushes/underwater/detail → budgeted `CreateUnityAssets` → single-frame atomic `Reveal`), with flora layers pre-created in `Awake()`. All counts match bit-for-bit (`bsil02`: 8 plant parts, 3,756 tris, 9 ground parts, 15,909 blades, 1,256 ferns + 1,533 clovers, 76 bush-ferns, 40 moss mats, 115 flowers + 231 seeds).

## Foliage arrival timing & 60 fps clips

- **Arrival timing (`bsil02`):** **135.9 / 143.1 ms** wall over 35–37 uncapped frames on x-left `--exclusive`; **181 ms** (11 frames) at 60 fps on quiet x-boss; **406.8 ms** (18 frames) on shared x-left at 71–89% CPU. Room displays cleanly without foliage until the atomic single-frame reveal (no half-built pop).
- **Clips (`.scratch/frame-leftovers/clips/`, 60 fps, x-left):**
  - `before-classic-walk.mp4` (301 f) & `after-classic-walk.mp4` (300 f): 119/119 consecutive moving frames, even/odd frame diff ratio 0.994 vs 0.992 before (no 30 Hz stepping). (Flipped upright with `ffmpeg -vf vflip` because pre-existing `GroundShadowSelfTest.Clip` omits Vulkan Y-flip.)
  - `before-room-change.mp4` (321 f): `changeFrame=172, plantsFrame=172, grassFrame=176 (+4f, 110 ms), maxChangeDt=123.8 ms`.
  - `after-room-change.mp4` (297 f): `changeFrame=166, plantsFrame=grassFrame=184 (+18f, 406.8 ms under shared CPU)`, atomic arrival with zero pop.

## Checks

- `tools/unity.sh check` (post-merge): `FFXU compile ok`.
- `tools/unity.sh test`:
  - At `60058b4f` (pre-merge): **1330 total, 1323 passed, 0 failed, 7 skipped** (stamped).
  - At `b65ccdde` (post-merge, default shared host data dir): **1403 total, 1394 passed, 2 failed, 7 skipped** — all 16 B83 tests (`GameStateViewActorsCacheTests` 4/4, `GroundShadowRuleTests` 8/8, `FoliageBudgetSplitterTests` 4/4) and `CharacterPoseTests` 20/20 passed; the 2 unrelated failures are `ShadowRuleTests.ParseEffectiveLabelAndUserSettingsOverride` and `IntroFireTests.FireRuntimeReleasesHiddenCardsOnRoomChangeWithoutRescanningStaleCapture` (see below).
  - At `7c11089e` with isolated `FFXU_DATA_DIR=<temp> tools/unity.sh test`: **1403 total, 1396 passed, 0 failed, 7 skipped**.
- `tools/xleft.sh sweep 7 15 27` (at `60058b4f`): **3/3 PASS**, 3 exact map/update matches (save 7: `9.320`, save 15: `6.913`, save 27: `6.668`, all ≤ 12/255).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- `tools/xleft.sh clean` & `tools/xleft.sh --host x-boss clean`: emptied 722 MB on x-left and 552 MB on x-boss.

## Notes for next lane / lead

- **EditMode shared `settings.json` isolation:** `tools/unity.sh test` shares the host's `Application.persistentDataPath/settings.json`, which EditMode tests (`OptionsPanel.Persist(true)`) write to. When `ClassicLook` is `true` in that file, `ShadowRuleTests.ParseEffectiveLabelAndUserSettingsOverride` and `IntroFireTests.FireRuntimeReleasesHiddenCardsOnRoomChangeWithoutRescanningStaleCapture` fail because neither resets `LiveLook` to Remastered. Exporting a temporary `FFXU_DATA_DIR` in `tools/unity.sh test` (outside B83's scope) fixes this cleanly.
- **Remaining room-change spike:** `145.8–151.1 ms` in `ScriptRunDelayedDynamicFrameRate` (glTFast async continuations), outside B83's scope.
- **`GroundShadowSelfTest.Clip`:** does not call `FlipRows` when `SystemInfo.graphicsUVStartsAtTop` is true on Vulkan.

## Left in `.scratch/frame-leftovers/`

- `PROMPT.md`, `REPORT.md`: lane brief prompt and this report.
- `before/`, `after/` (12 runs × `.json`, `.log`, `.gpu-others.txt`, 3.6 MB): cited x-left `--exclusive` benchmark evidence.
- `before-gs/`, `after-gs/` (8 PNGs, 15.4 MB): cited Classic kami01 & Besaid blob-shadow stills (on/off).
- `clips/` (4 MP4s, 37 MB): cited 60 fps walking & Remastered room-change before/after clips.
