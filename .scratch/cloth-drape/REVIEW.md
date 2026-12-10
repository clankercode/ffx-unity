review cloth-drape: land with follow-ups
2bc2a627

## Fixes (one commit each)
- c01b6a7e: header `ffxu_classic_cloth_params` lacked `ffxu_game *g` (native/include/ffx_unity_classic.h:119); smoke test calls it with NULL (native/ffx-unity-core/tests/smoke.c:67).
- 2bc2a627: census names each part still pinned at its bone (Tests/EditMode/ClothFallbackTests.cs:807).

## Checked, sound
Reader: 276k fuzz cases, no panic. Mapping 147/147 surfaces. StitchSeams per surface, cached. Burst equals managed (1e-6), synchronous, arrays disposed. No gate weakened.

## Live (3440×1440)
- kino07 ×1/×2/×4: 0.66/0.72/0.71 vs bind 3.55/3.48/3.57.
- bvyt09: PASS; c006 bind 8.0 → 1.0.
- kami01 (2D room, so Third refuses): c004 (Wakka) 0.58 vs 0.62. Pictures match the game's cloth.
- Settle on a cut: 8.5–12.9 ms mean, 26 ms worst.

## Cost (x-left --exclusive, kino07 Third, 1861×1024)
| | off | on | Δ |
|---|---|---|---|
| main (p95) | 3.93 (6.22) | 4.40 (6.67) | +0.46 (+0.45) |
| render | 1.04 (1.35) | 1.05 (1.36) | +0.01 |
| GPU | 3.60 (4.19) | 3.92 (4.21) | +0.31 (+0.02) |
| GC B/f | 0 | 0 | 0 |
Other GPU use during the run: 0.5% on average.

## Checks
native 519/0/4 after merging B209 (clippy clean) + ffx-import 6/6; unity check ok; EditMode 84/84; sweep 3/3 exact (9.22/6.89/6.68).

## Follow-ups
1. Free census at 3440×1440 fails at random: 3 of 7 B208 runs, 0 of 3 build-119 runs. The log says `w012#17 m1p0 off screen`: the cull's saved `entry.Root` disagrees with the census's current root. Patch in review/census-miss-diagnostic.patch.
2. 9 parts stay pinned at their bone (c104, c107).
3. c007 is barely better than bind (3.30 vs 3.56).
4. `native.sh install` is really `install-unity`, and `native.sh test` skips ffx-import.
5. The ModelParams cache is never cleared; StitchSeams is O(n²).

## Owner check
In Third/Free, Yuna's sleeves and Lulu's braids hang like the game's.
