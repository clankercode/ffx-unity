ready ec2d87bd

## Causes & fixes
1. **Host CPU bottleneck in skinned character updates (43–50% + 34–44% of `FFXApplication_animate`):** `updateBoundsFromSkeleton` (`0x004f96a0`) and `Ch_CalcElement` (`0x00832760`, `JobScheduleWait_Ch_CalcMiddle_Batch`) pushed `frame_ms > 16.7 ms` at ×2, causing tick folding (11–24 upd/s) or ~30 ticks/s caps where `Sg_CanSpeedUp` refuses. Fixed with bit-exact native Rust fast paths + atomic fallback: `native/ffx-unity-core/src/skeleton_bounds.rs:234` (`FFXU_FAST_SKELETON_BOUNDS=0`), `native/ffx-unity-core/src/calc_element.rs:393` (`FFXU_FAST_CALC_ELEMENT=0`).
2. **Snapshot interval EMA poisoning:** `0.9/0.1` EMA inflated `interval` for 30+ updates after a 200–500 ms character-load hitch (`TkCh_Allocate2`), causing sawtooth `Alpha` jumps. Replaced with 5-sample trimmed-median `IntervalTracker` resetting on room change (`native/ffx-unity-core/src/snapshots.rs:45`).
3. **Unblended cutscene fades & lighting:** `ScreenFilterView` (44–83% still) and `ClassicMaterials.SetLook` now interpolate by `view.Alpha` and snap on `view.Cut` (`unity/FFXUnity/Assets/FFXU/Runtime/Effects/ScreenFilterView.cs:83`, `EffectsRuntime.cs:63`, `ClassicMaterials.cs:357`, `StateView3D.cs:316`).

## Census, clips & cost (x-left `--exclusive`, Remastered, 60 fps)
All 15 cutscenes (10 areas) improved (`docs/performance.md`):
- `kino02` gather ×2: host **23.8 → 59.0 upd/s**, `ticks/upd` **2.53 → 1.03**, `update_ms` **34.7 → 9.3**, `frame_ms` **42.0 → 16.1**; work 5.79/9.87/10.83 → 7.80/11.11/15.38 ms, render 1.13/1.63/1.85 → 1.16/1.57/2.03 ms, GPU 4.53/6.00/6.14 → 4.20/5.05/5.52 ms (mean/p95/p99).
- `kino02` gather ×1 / ×4: `update_ms` 20.6 → 10.6 / 48.4 → 23.6 ms (18.5 → 33.1 upd/s, 121.7 ticks/s).
- `kino02` s42 ×2/×4 (25 actors): **30.0 → 60.0** / **29.7 → 64.7 upd/s**; `kino07` aftermath **11.2 → 44.6**; `kino01` **20.1 → 45.5**; `mihn06` **31.5 → 55.4**; `luca01` **21.5 → 48.9**; `bvyt05` **45.0 → 59.9**.
- GPU during runs: Before (`20261210-033309-3703144`, `20261210-035241-7683`) others 0.8% avg/1.1% max, shader 800 MHz, mem 100-875 MHz, CPU 15–27% avg; After (`20261210-042654-1119315`, `20261210-042332-1000223`) others 0.7–0.8% avg/1.0–1.4% max, shader 800 MHz, mem 100-875 MHz, CPU 14–16% avg.
- 60 fps clips (`.scratch/cutscene-smooth/`): `{before,after}-{kino02-gather,kino01,cdsp07,lchb13}-x2.mp4`.

## Checks & notes
- `tools/native.sh clippy`, `test` (468 passed, 0 failed, 0 skipped), `build linux`, `install-unity linux`: pass.
- `tools/unity.sh check`: pass; `EditMode "Cutscene|Smooth|Frame|Camera|Anim"`: 295 passed, 0 failed, 2 ignored.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3/3 exact checkpoints, mean RGB 6.669–9.282.
- `python3 -I tools/check-privacy.py`: clean. Independent review findings fixed (`ec2d87bd`).
- Lua: stayed in Rust/C# (emulated x86 hot loops, snapshot timing, URP/shader globals).
- `.scratch/` leftovers: cited clips (`.scratch/cutscene-smooth/`), 4 census logs (`.scratch/xleft/`); both boxes cleaned.

## Owner check
Play Mushroom Rock Ridge (`kino02` crusade gathering and pre/post-Sinspawn Gui cutscenes) and crowded scenes (Luca, Kilika, Mi'ihen) at ×2/×4 in Remastered: camera pans, motion, and fades should stay smooth without 15–25 fps framiness or post-load hitch judder.
