ready 13733aec9

# B534 walk-model-physics-2

## Changes (merged with ffxu-dev at 13733aec9, compile ok)
- 231f0eecb: another character's model on Tidus (Yuna c102, Kimahri c104) gets C# cloth on every cloth part, with its own parameters (sleeves, loose parts).
- e167bb381: Kimahri's tail is a chain on other members' motions (chains=2).
- 24ab43d72 + e35fcf4f5: new `hair` self-test mode. Strands ride the body and feel clamped acceleration. Tip swing p95, before -> after:

  | Model | ×0.5 | ×1 |
  |---|---|---|
  | Yuna | 0.433 -> 0.062 | 0.952 -> 0.211 |
  | Kimahri | 1.121 -> 0.301 | 1.332 -> 0.203 |

  Strand resets 0.
- 9ac9c7304: cloth body capsules come from the model's other skinned parts. Before this, every party cloth surface had 0. Now c102 has 17/17 surfaces with a body, and the skirt halves have 3 and 5 leg capsules within reach.

## Tests
- Filtered EditMode with the census dir: 348/351 pass, 2 skipped. The 1 failure is x2_c001 with no rig map (environment).
- `check-test-filter`: ok, 5/5 classes.
- Full EditMode: 6390/6418 pass. The 6 failures come from a stale installed native plugin (6 exports missing), not this lane.
- Sweep `7 15 27`: 3/3 exact.
- Cost on x-left, `--exclusive --vsync=off`, build 243 -> lane, walker on:
  - Main-thread work: mean 4.03 -> 4.11 ms, p99 6.74 -> 7.10 ms.
  - Render thread: flat at about 1.2 ms.
  - GPU: mean 3.86 -> 3.94 ms, p99 flat.
  - Walker off: unchanged.
- Clips (60 fps): `clips/{before,after2}-{behind,side}`.

## Follow-ups
1. **Skirt not shown fixed live.** The unit test (0.71 -> 0.14 of the radius deep) and the census pass. But in the side clip, Yuna at ×1 changes by under 0.2% of pixels, and her boots still show. Next: log the live c102 skirt subs 2 and 16 (capsules, depth). Suspects: chain skin vs fallback, or capsules shrunk by the bind pose (SurfaceRadii).
2. The c121 dress walk depth is 0.959 against a 0.25 limit (Cloth.4). Not checked whether it predates this lane.
3. Rig maps for x2 models in `ffx-import`.
4. Reinstall the native plugin.
5. `unity.sh build` re-saves QualitySettings with vsync on, which skews cost runs.
