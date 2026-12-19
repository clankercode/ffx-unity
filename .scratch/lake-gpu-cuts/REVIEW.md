land with follow-ups

# Review: lane lake-gpu-cuts (B558)

Review head 86b1ee3e2 (lane head a99ce0468). No behaviour bug. (b) is a no-op: its fade is 0 past
depth 700. (c) has no NaN or derivative path. The warm gate runs once per room on the worker, by
texture, colour and light. The four map shaders' forward stencil equals ClassicMap's; ClassicMap
only gains two unused vectors.

## Fixed

1. `Tests/EditMode/FloraLakeTests.cs:287`: the stencil was a copy of ClassicMap's text, and only two
   vectors were checked against the buffer. Now each map shader's forward stencil is compared with
   ClassicMap's own block, and every uniform Material property must sit in UnityPerMaterial.
   `TheFarVeilIsSkippedOnlyWhereItsFadeIsZero` pins the skip's depth to the fade's end. cb5356525,
   86b1ee3e2.
2. `Shaders/ClassicSurface.hlsl:44`, `Look/Foliage/README.md:217`: "one UnityPerMaterial layout,
   which the SRP Batcher needs" is not the rule; the file has no single layout (FFX_CHARACTER and
   FFX_CLOTH add members). The Batcher wants each shader's listed properties in one buffer. fa65d21a4.

## Not fixed (nits)

`FloraLake.cs:103` dead `seen`; `FoliageSelfTest.cs:1111` `setPass.LastValue` read without
`setPass.Count`; `FoliageRuntime.cs:1160` one 8-item list per outdoor-room material.

## Checks

Before (a99ce0468): `FFXU compile ok`; EditMode 283/284 passed, 1 skipped.
After cb5356525 the compile failed on my own typo (CS1061); fixed in 86b1ee3e2.
After (86b1ee3e2): `FFXU compile ok`; `check-test-filter: ok`; EditMode 284/285 passed
(HairColdPrepTests skips), FloraLakeTests 20/20. Logs: `.scratch/lake-gpu-cuts/review/`.

## For the lead to decide

- Lake GPU is still +2.16/+2.48 ms against about +1.0. End to end the lake costs what B548 costs;
  only the in-build A/B shows the 0.05 ms of (b)+(c). Cut (d), the bake, is a new lane, or accept
  the cost.
- Older, not checked live: nine other flora shaders keep per-material floats outside
  UnityPerMaterial; the map shaders lack ClassicMap's `TargetMask`/`TargetId` passes (drawn by
  `BattleTargetOutline.cs:54`), so a battle target behind lake or moss ground may show its outline
  through it.
