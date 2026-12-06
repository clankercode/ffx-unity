# B75 `look-switch`: report

## What press 1 built (before vs after)

Fixed `--live-look-markers` in `LiveLookSelfTest.cs` to trigger on the unlagged `Main Thread` player loop (`ProfilerCategory.Internal`, >12 ms same frame) instead of the 4-frame-lagged `CPU Main Thread Frame Time` counter, and added `ProfilerMarker`s + opt-in Stopwatch/PlayerLoop breakdown (`LiveLookProfile`, zero cost when `--live-look-markers` is off).

**Shared `ProfilerMarker` names** (for B71 `frame-audit`): `FFXU.LiveLook.Set`, `FFXU.LiveLook.Options`, `FFXU.LiveLook.Shadows`, `FFXU.LiveLook.ShadowView`, `FFXU.LiveLook.GroundShadows`, `FFXU.LiveLook.AntiAliasing`, `FFXU.LiveLook.Upscale`, `FFXU.LiveLook.Foliage`, `FFXU.LiveLook.Underwater`, `FFXU.LiveLook.Remaster`, `FFXU.LiveLook.Fire`, `FFXU.LiveLook.FieldBackdrop`.

Baseline (`6d77124a`, `x-left`, `--exclusive`, 1861×1024 Vulkan RX 5700 XT) named three first-press costs on Kilika (save 15):
1. **Off-screen UI Toolkit repaints (`6.220 ms` press 1, `2.111 ms` press 2 → `0.070 ms` after):** `OptionsPanel.LookChanged` refreshed hidden Settings rows while closed, and `BattleMenuView` / `BattleCameraBar` / `OverdriveScreens` toggled `-classic` USS classes in field rooms (`!s.World.Battle`), triggering a full panel style/repaint on every F7 press (`+1` `UIElementsUpdatePanels`: `1.449 → 0.000 ms`).
2. **`GroundShadowView` first activation (`4.350 ms` press 1 vs `0.306 ms` press 2 → `0.672 ms` after):** `GroundShadowRule` static init/JIT, `StateView3D.Skeleton` lookup, and `LookPasses.Add` ran for the first time on press 1 to Classic.
3. **First-use shader variants & AA resources (`FinishFrameRendering` `4.580 → 3.452 ms` Rem→Classic; `8.338 → 1.1–3.5 ms` + `EndGraphicsJobs` `7.859 → 0.073 ms` Classic→Rem):** opposite `FFXU_SHADOWS` variants, `ShadowCaster`, `FfxuGroundShadow`, foliage/flora shaders, and lazy `AntiAliasingResources` `PostProcessData` lookup.

**Per-subscriber & PlayerLoop cost on Kilika Rem→Classic (`--live-look-markers`, ms):**

| Scope | Before P1 | Before P2 (#3) | After P1 | After P2 (#3) |
|---|---:|---:|---:|---:|
| `LiveLook.Set` (total) | 1.604 | 0.267 | 1.246 | 0.113 |
| `Options` | 0.726 | 0.223 | 0.510 | 0.056 |
| `Shadows` (`ShadowSettings.Apply`) | 0.376 | 0.008 | 0.351 | 0.007 |
| `Remaster` | 0.184 | 0.011 | 0.047 | 0.012 |
| `Fire` | 0.008 | 0.001 | 0.007 | 0.001 |
| `AntiAliasing` | 0.008 | 0.002 | 0.008 | 0.003 |
| `Upscale` | 0.001 | 0.001 | 0.001 | 0.002 |
| `Foliage` (`Apply`) | 0.038 | 0.039 | 0.039 | 0.047 |
| `ShadowView` (`LateUpdate`) | 0.194 | 0.010 | 0.212 | 0.009 |
| `GroundShadows` (`LateUpdate`) | 4.350 | 0.306 | 0.672 | 0.321 |
| `Underwater` / `FieldBackdrop` | 0.003 / 0.000 | 0.005 / 0.000 | 0.002 / 0.000 | 0.004 / 0.000 |
| `UIElementsRepaintPanels` | 6.220 | 2.111 | 0.070 | 0.062 |
| `FinishFrameRendering` | 4.580 | 1.008 | 3.452 | 0.963 |
| **Total `Main Thread` player loop** | **25.009** | **13.333** | **11.996** | **9.932** |

## Warm-up and resident cost

Only active when `LiveLook.Switchable` (zero work in pinned `--look=classic` / sweep):
- `OptionsPanel`: skip off-screen `Refresh` in `LookChanged` while Settings is closed (`Show` refreshes all pages on open); `BattleMenuView`, `BattleCameraBar`, `OverdriveScreens`: sync `-classic` classes only when `s.World.Battle`.
- `GroundShadowView`: JIT-warm `GroundShadowRule` (`>=4`-bone path) in `Awake` and one-shot `Skeleton` + `LookPasses.Add/Remove` warm on first room frame.
- `ShadowView`: keep `_trimmedParts` across `DisableShadows` and pre-classify map casters (`WarmRoom`) when starting in Classic.
- `LiveLookWarmup`: pre-load AA materials & SMAA `PostProcessData` LUTs, warm `EffectReplacements.ForgetTaken()`, and progressively warm static + room exact `(shader, localKeywords)` variants (`FFXU_SHADOWS` off/on + `ShadowCaster`, 4 variants/frame via `ShaderVariantCollection.WarmUpProgressively`), then `Destroy` the collection.

**Resident cost in Classic (save 7, 20 s uncapped, `--exclusive` on `x-left`, 1861×1024 Vulkan RX 5700 XT):**
- Pinned (`--look=classic`, n=4940; GPU others `2.7% avg / 3.3% max`, shader `800-800 MHz`, mem `500-875 MHz`, box CPU `40% avg / 56% max`): player loop `4.044 / 8.433 ms` (mean/p95), render `0.699 / 1.011 ms`, GPU `1.842 / 1.864 ms`; Unity allocated `162.4 MB`; `GameObjects 829, Materials 276, Meshes 117, LookPasses 2`.
- Switchable (`--live-look-start=classic`, n=5106; GPU others `2.8% avg / 3.9% max`, shader `800-800 MHz`, mem `100-875 MHz`, box CPU `35% avg / 46% max`): player loop `3.912 / 8.172 ms` (~0 ms added), render `0.713 / 1.022 ms` (`+0.014 ms`), GPU `1.856 / 1.890 ms` (`+0.014 ms`); Unity allocated `188.1 MB` (`+25.7 MB` total, **`+0.2 MB`** over B67's `+25.5 MB`); `GameObjects 830, Materials 349, Meshes 144, LookPasses 2` (identical to B67).

## Press table (after, clean `--exclusive` on `x-left`, 1861×1024 Vulkan RX 5700 XT)

All three clean runs passed with **0 press windows (`+0..+4`) over 16 ms** (before: Kilika Rem→Classic P1 `25.009 ms`, Campfire Rem→Classic P1 `21.633 ms` / `+1` `23.467 ms`, Kilika Classic→Rem P1 `26.903 ms` / `+2` `20.443 ms`):

| Room & direction | Presses | Player loop +0 (mean / p95 ms) | Worst +0..+4 loop (mean / p95 ms) | Render +0 (mean / p95 ms) | GPU +0 (mean / p95 ms) |
|---|---|---:|---:|---:|---:|
| Kilika Rem→Classic | P1 (n=1) | 13.346 / 13.346 | 13.346 / 13.346 | 0.948 / 0.948 | 3.066 / 3.066 |
| Kilika Rem→Classic | P2..10 (n=9) | 7.882 / 11.007 | 9.715 / 11.007 | 0.936 / 1.394 | 2.994 / 3.046 |
| Kilika (then) →Rem | P1 (n=1) | 8.164 / 8.164 | 11.864 / 11.864 | 1.061 / 1.061 | 1.677 / 1.677 |
| Kilika (then) →Rem | P2..10 (n=9) | 7.730 / 9.914 | 10.534 / 11.720 | 0.701 / 0.972 | 1.650 / 1.664 |
| Campfire Rem→Classic | P1 (n=1) | 14.584 / 14.584 | 14.584 / 14.584 | 1.043 / 1.043 | 3.120 / 3.120 |
| Campfire Rem→Classic | P2..10 (n=9) | 6.358 / 10.190 | 7.772 / 10.190 | 0.789 / 1.024 | 2.777 / 2.941 |
| Campfire (then) →Rem | P1 (n=1) | 6.088 / 6.088 | 11.551 / 11.551 | 0.848 / 0.848 | 1.341 / 1.341 |
| Campfire (then) →Rem | P2..10 (n=9) | 6.503 / 8.658 | 8.938 / 11.357 | 0.629 / 0.900 | 1.349 / 1.441 |
| Kilika Classic→Rem | P1 (n=1) | 15.829 / 15.829 | 15.829 / 15.829 | 0.554 / 0.554 | 1.657 / 1.657 |
| Kilika Classic→Rem | P2..10 (n=9) | 7.373 / 8.918 | 10.573 / 12.430 | 0.708 / 0.977 | 1.660 / 1.698 |
| Kilika (then) →Classic | P1 (n=1) | 7.818 / 7.818 | 9.484 / 9.484 | 0.802 / 0.802 | 3.039 / 3.039 |
| Kilika (then) →Classic | P2..10 (n=9) | 8.338 / 10.316 | 10.256 / 11.893 | 1.030 / 2.165 | 2.923 / 3.046 |

Environment lines (`GPU during the run`):
- Kilika Rem→Classic: `others 2.7% avg, 3.4% max, shader 800-1265 MHz, mem 100-875 MHz, box CPU 29% avg, 39% max`.
- Campfire Rem→Classic: `others 2.7% avg, 3.4% max, shader 800-800 MHz, mem 500-875 MHz, box CPU 26% avg, 32% max`.
- Kilika Classic→Rem: `others 2.7% avg, 3.3% max, shader 800-1015 MHz, mem 100-875 MHz, box CPU 29% avg, 34% max`.

## Settings rows showing `"(Classic look)"`

Audited every row across all 7 Settings pages (`Display`, `Graphics`, `Audio`, `Game`, `Controls`, `Interface`, `Mods`):
- **Settings › Game (newly guarded, labelled, greyed with `pc-binding-fixed`, and unchangeable in Classic; restored on Remastered):**
  - `KO'd fighters` (`OptionsPanel.RagdollLabel`): `"Classic (Classic look)"` while Classic is on; saved `"Ragdoll"` / `"Classic"` on Remastered.
  - `Item pickups` (`OptionsPanel.PickupsLabel`): `"Classic message (Classic look)"` while Classic is on (unless `--pickups=toast` forces toasts); saved `"Toast"` / `"Classic message"` on Remastered.
- **Settings › Graphics (already labelled; now also dynamically greyed/un-greyed and non-changeable on live switches):**
  - `Pyreflies`, `Foliage`, `Shadows`, `Underwater`, `Anti-aliasing`.
- All other rows on all pages (including `Battle camera controls`, `Flickering lights at normal speed`, `Render scale`, `Upscalers`, `Skip FMV button`, `Menu background`) remain active in both looks.

## Checks

- `tools/unity.sh check` (post-merge with `ffxu-dev` at `127f74e1`): `FFXU compile ok`.
- `tools/unity.sh test` (post-merge EditMode): `1285 total, 1278 passed, 0 failed, 7 skipped` (20/20 `LiveLookTests`, including `GameRowLabelHelpersFollowClassicAndOverrides` and `GameAndGraphicsRemasterRowsShowClassicLookGreyedAndUnchangeableInClassic`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- `--selftest-live-look` proof on `x-left` (saves 7, 15, 27 × `switch`/`classic`/`remastered`, 9/9 exit 0, mean RGB /255):
  - Save 7: `press` vs `--look=classic` `0.261`, `press→after2` `0.000`, `start→back2` `0.000`, `back2` vs `--look=remastered` `0.328`, Classic vs Remastered `4.332`.
  - Save 15: `press` vs `--look=classic` `0.050`, `press→after2` `0.000`, `start→back2` `0.000`, `back2` vs `--look=remastered` `0.176`, Classic vs Remastered `4.391`.
  - Save 27: `press` vs `--look=classic` `0.013`, `press→after2` `0.000`, `start→back2` `0.000`, `back2` vs `--look=remastered` `0.034`, Classic vs Remastered `0.503`.
- `--live-look-awkward` on `x-boss --headless` (Esc/Settings + Field menu, and mid-battle `--battle=6,0,0`): both `PASS (live-look: awkward moments ok)`.
- `tools/xleft.sh sweep 7 15 27`: `3/3 PASS`, 3 exact map/update matches (`7: 9.468`, `15: 6.912`, `27: 6.667`).
- Merged `ffxu-dev` twice (keeping B74's `FfxuKeys.PressedFree` guard in `LiveLookDriver.Update`). Cleaned both boxes (`x-left`: 685 MB freed; `x-boss`: 256 MB freed).

## Notes & leftovers

- Remaining ~2.5 ms in `FinishFrameRendering` on press 1 is Vulkan Graphics PSO compilation (beyond SPIR-V module warm-up), which stays under the 16 ms budget (`13.3–15.8 ms` total across all rooms and both directions).
- Left in `.scratch/look-switch/`: `PROMPT.md`, `REPORT.md`, `baseline2/` (wrapper logs), `final-cost/` (wrapper logs), `cited-logs/` (11 cited player logs, 4.1 MB), `proof/` (saves 7/15/27 PNGs & wrapper logs, 29 MB), `sweep.log`.
