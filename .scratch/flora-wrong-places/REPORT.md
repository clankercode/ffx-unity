ready 032c521f6

# B295 flora-wrong-places

**1. Oasis bika00 (map 129), green on the sand.** Cause: the palms make the room "natural", so room moss swaps
onto every ground material, the dunes too; the shader's warm-sand guard reads the lit colour and fails in shade.
Change: `FoliageRules.IsSandSurface` refuses moss in
`FloraMoss.IsCandidate`; `FloraBiome.IsDesertRoom` (no grass ground, sand ≥ 75 % of floor) is never natural.
Live: moss 54 → 0, bush-grass 73 → 0; palms, pond plants kept (`pics/pair-bika00-*`).

**2-3. Via Purifico bvyt10 (map 195), sea grass in a stone tunnel and over the cutscene camera.** Cause:
`FloraUnderwater` had no room gate; nothing faded flora near the camera. Change: `FloraBiome.AllowsSeaFlora`
(open water only); `FloraViewFade` in all 6 flora shaders (40-70 % of view height). Live: seagrass 1749 / kelp 161 / coral 61 → 0;
owner's cutscene camera `pics/pair-bvyt10-own1-remastered.png`: the grass wall is gone.

Class: any desert room, any sand surface in any room, any roofed/sunless water room. No room list.

**Census** (224 field rooms, `census-b295.md`): 22 change. Desert: bika00 only. Sand moss refused (1-15 mats) in 11
beach/shore rooms. Sea flora refused in 10 roofed rooms (bjyt, bvyt09/10, dome07, lchb04/05, mcyt02,
mtgz06/07). Green kept: Besaid 8/8 natural, Mi'ihen moss 467 → 467, Kilika 64 → 63, all
sea-flora kept in open water. Bare families: 0 natural, 0 moss.

**Pictures** (looked at): bika00, bvyt10 (2 owner cams), bsvr00, bsil02, mihn02, klyt00, Remastered + Classic.
Classic unchanged.

**Tests:** check ok; `Flora|Foliage` 95/95 (after merge). FloraWrongPlacesTests 6: 5 fail with their rule
stubbed (the negatives test passes either way).

**Cost** (x-left exclusive, 10 s × 2 rounds, all flora on, before → after): bika00 main 1.995 → 1.976 ms, render 0.99 → 0.97, GPU 2.44 → 2.36 (p95 3.21 → 3.57; off-phase p95 3.46-3.47 both runs). bsvr00
main 2.42 → 2.41, render 1.19 → 1.22, GPU 3.11 → 3.13. Set-up
times: noise.

**Sweep 7 15 27:** 3/3 PASS, exact.

Dev: `--flora-legacy-b295` (before look), `--foliage-any-state` (self-test in cutscene rooms).

## Owner checks
1. Oasis (bika00), Remastered: the dunes in shade stay sand-coloured, no green; palms and pond plants still there.
2. Via Purifico (bvyt10), Remastered: no sea grass, kelp or coral anywhere in the tunnels.
3. Via Purifico entry cutscene, Remastered: nothing green covers the camera.
4. Besaid, Kilika woods, Mi'ihen, Macalania forest: flora as before. Gagazet's underwater cave (mtgz06/07) now has
   no seabed plants (roofed water); say if it should keep them.
