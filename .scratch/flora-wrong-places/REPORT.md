ready 032c521f6

# B295 flora-wrong-places

**1. Oasis bika00 (map 129), green on the sand.** Cause: the palms make the room "natural", so room moss swaps
onto every ground material, the dunes too; the shader's warm-sand guard reads the lit colour and fails in shade.
Change: `FoliageRules.IsSandSurface` (warm sand hue/saturation share ≥ .85, bright, no crevices) refuses moss in
`FloraMoss.IsCandidate`; `FloraBiome.IsDesertRoom` (no grass ground, sand ≥ 75 % of level floor) is never natural.
Live: moss 54 → 0, bush-grass 73 → 0, palms and pond plants kept. `pics/pair-bika00-*.png`.

**2-3. Via Purifico bvyt10 (map 195), sea grass in a stone tunnel and over the cutscene camera.** Cause:
`FloraUnderwater` had no room gate; nothing faded flora near the camera. Change: `FloraBiome.AllowsSeaFlora`
(seabed flora only under open water: indoor < .85 and sky or wind); `FloraViewFade` in all 6 flora shaders (fades
an item filling 40-70 % of the view, any camera). Live: seagrass 1749 / kelp 161 / coral 61 → 0, "sea refused";
owner's cutscene camera `pics/pair-bvyt10-own1-remastered.png`: the grass wall is gone.

Class: any desert room, any sand surface in any room, any roofed/sunless water room. No room list.

**Census** (224 field rooms, `census-b295.md`): 22 change. Desert: bika00 only. Sand moss refused: bsil00-02,
bsvr00/01, genk00/01/15, kino04, klyt01, lchb13 (1-15 mats each). Sea flora refused: bjyt03/08, bvyt09/10, dome07,
lchb04/05, mcyt02, mtgz06/07. Green kept: Besaid 8/8 natural, Mi'ihen moss 467 → 467, Kilika 64 → 63, all
sea-flora kept in open water. Bare families (bika, bvyt, temples, dome): 0 natural, 0 moss.

**Pictures** (looked at): bika00, bvyt10 (2 owner cams), bsvr00, bsil02, mihn02, klyt00, Remastered + Classic.
Classic unchanged (only the game's swaying plants differ between runs).

**Tests:** check ok; `Flora|Foliage` 95/95 (after merge). FloraWrongPlacesTests: sand, not-sand, moss refusal,
desert, sea gate, shader fade; 5 fail with their rule stubbed (the negatives test passes either way).

**Cost** (x-left exclusive, 10 s × 2 rounds, all flora on, before → after): bika00 main 1.995 → 1.976 ms (p95
3.06 → 3.02), render 0.99 → 0.97, GPU 2.44 → 2.36 (p95 3.21 → 3.57; off-phase p95 3.46-3.47 both runs). bsvr00
main 2.42 → 2.41 (p95 3.61 → 3.63), render 1.19 → 1.22, GPU 3.11 → 3.13 (p95 4.61 → 4.59). Set-up 18.7 → 8.1 ms
(bika00), 22.1 → 27.2 ms (bsvr00; x-boss pair 14.4 → 11.5): noise.

**Sweep 7 15 27:** 3/3 PASS, 3 exact map/update matches.

Dev: `--flora-legacy-b295` (before look), `--foliage-any-state` (self-test in cutscene rooms).

## Owner checks
1. Oasis (bika00), Remastered: the dunes in shade stay sand-coloured, no green; palms and pond plants still there.
2. Via Purifico (bvyt10), Remastered: no sea grass, kelp or coral anywhere in the tunnels.
3. Via Purifico entry cutscene, Remastered: nothing green covers the camera.
4. Besaid, Kilika woods, Mi'ihen, Macalania forest: flora as before. Gagazet's underwater cave (mtgz06/07) now has
   no seabed plants (roofed water); say if it should keep them.
