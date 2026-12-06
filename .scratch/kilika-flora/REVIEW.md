review kilika-flora: land with follow-ups
reviewed head sha: 2a60b568

# Review of lane B100 kilika-flora

Reviewed `lane/kilika-flora` at 2a60b568. Commits made in this review, in order:

- 65415370: merge of `ffxu-dev` (R12 included; both sides kept in `FoliageRuntime.cs` and `FoliageSelfTest.cs`).
- 09eed2e7: fix 1 below.
- This file, the last commit.

The reviewed player was built from 09eed2e7. "Before" is the release 067 player where a developer save reaches the room,
and the same reviewed player run with `--flora-legacy-placement --foliage-legacy-alpha-cut` elsewhere.
Evidence is in `.scratch/kilika-flora/review/` (`pics/`, `cost-*/report.txt`, the run, check and test logs).

## Findings and fixes

### Fix 1, commit 09eed2e7: the made-floor test rejected real grass (Mi'ihen, Moonflow)

At 2a60b568 a ground part needed `AxisStructure < .42 && MirrorSymmetry < .53`. The mirror score was taken on the raw
texel luminance, so a grass patch that is only lighter in the middle and darker at both edges scored like a drawn
carpet, and a grass-to-dirt edge along one axis scored like planks. The offline check over all rooms
(`tools/foliage-census.py`) listed mihn05 #56 and #59, genk00 #39 and #65 and genk16 #24 as made floors: no grass.

Now `FoliageRules.IsMadeFloor` is `(AxisStructure >= .42 && BandShare >= .10) || MirrorSymmetry >= .50`:

- `BandShare` is new: the share of a texture's luminance variance that sits in sharp row or column bands (the profile
  minus its running mean, a sixteenth of the texture each side). A smooth grass-to-dirt edge has almost none (<= 0.03);
  woven stripes, rug borders and awning bands have plenty (>= 0.10).
- `MirrorSymmetry` is now taken on what is left after each row's and column's mean is removed, and is 0 when that
  residual holds under 2% of the variance.

The four parts above are ground again; rugs, awnings and chevron carpets are still rejected (existing tests).
Added `GrassFadingToDirtAlongOneAxisStaysGround` to `FoliageRulesTests`, and the same measures to
`tools/foliage-census.py`.
Live at Mi'ihen (developer save 32): 20 ground parts and 6631 blades, the same with the lane's rules on and off.
One miss remains (follow-up 1).

### Checked, no change needed

1. **The alpha-cut rule** (`ClassicMaterials.UsesAlphaTest`), against the game's pixel programs for the 20 effects
   the maps use:
   - Every pass whose pixel program reads `AlphaThreshold` discards where `tex.a - AlphaThreshold < 0`.
   - Passes flagged `IGNORE_CLIP` upload `AlphaThreshold = 0`, so they never discard; sky clouds have 0 as well.
   - Characters always cut, as before. A map material cuts where its pass reads `AlphaThreshold` and the threshold is
     positive. That now includes blended passes that also write depth (before: opaque passes only); the game discards on
     those too. Blended passes that never read `AlphaThreshold` are unchanged.
   - `DepthOnly` in `ClassicMap.shader` and `FoliageMap.shader`: `ZWrite [_ZWrite]`, the forward pass's value, so a
     blended surface that does not write depth does not write it in the depth prepass either. `ShadowCaster` is `ZWrite
     On`, unchanged.
   - Pictures (Classic, 067 against the reviewed player, same held update): Besaid village bsvr02 0.03 of 255 mean
     difference, Besaid island bsil06 0.94, Mi'ihen mihn00 1.18. Luca (developer save 30, picture lchb05) 0.06 with the
     rules off and on. What changes is what should: thatch and splinter cards are cut out instead of solid rectangles
     (map 46, the stall), Mi'ihen's flowers show leaves that transparent card pixels hid. No hair, cloth, glass, water
     or smoke card lost a soft edge in these rooms.
2. **Statue plants at klyt05 (owner save 92), fixed by this lane.** With the rules off the room counts as natural: the
   green trim on top of the four statue plinths (axis share .98) is classed as grass, and the room gets 797 blades,
   62 ferns, 82 clovers, 152 moss mats and 10 flowers, most of it on the plinths. With the rules on the room is a town
   (`natural=False`): 0 blades, 0 ferns, 0 clovers, 0 moss, 0 flowers. What is left is R12's 410 joint plants, on the
   floor paving only. B110 needs no rule of its own for this.
3. **Placement rules.**
   - Ground support: a solid, visible, opaque, upward-facing surface (normal.y >= 0.60, so ramps and stairs up to 53
     degrees) within 0.6 m below or 0.3 m above the plant, and 0.15 m above the water inside the water area. Besaid
     island bsil06 keeps its 14287 blades and Mi'ihen mihn00 its 6631 (mihn00 keeps 845 of 903 bush-ferns and 10 of 19
     bushes; bsil06 45 of 52). klyt00: 18 bushes and 464 bush-ferns become 0 and 39; 1386 of 2016 plant islands have no
     solid ground under them and are dropped; 202 blades, 16 ferns, 20 clovers, 25 moss mats, 3724 joint plants and 402
     vines are unchanged.
   - Made floors and the town gate, live: ptkl13 (map 46, save 79) 1 bush + 10 bush-ferns become 0 (20705 underwater
     seagrass stays); ptkl02 (quick save 23) 6 ground parts, 1883 blades, 140 ferns, 194 clovers, 122 moss mats and 6
     flowers become 0: nothing on the merchant's stall. bsvr02 and lchb05 get no plants either way.
4. **MSAA leaves.** klyt00 in Third person, MSAA 4x and SMAA, Classic and Remastered: leaf walls and plants are clean,
   no holes, white fringes or speckle, and MSAA 4x looks the same as SMAA. Same at Mi'ihen (mihn00) with both.
5. **Cost and leaks.** Below: no per-frame cost, nothing kept per room or per frame.

## Cost

x-left, windowed, `--exclusive` (others on the GPU 0.5% on average, 1.1% at most), 1861x1024, `--foliage-cost=4`
(4 s x 2 rounds a phase, uncapped). Work, not the gap: main-thread work less its waits, the render thread and the GPU,
mean / p95 / p99 in ms. Time between frames is logged beside them.

klyt00 (owner save 86):

| reviewed player 09eed2e7 | main-thread work | render thread | GPU | frames |
|---|---|---|---|---|
| lane's rules on, flora off | 2.306 / 5.537 / 5.968 | 0.746 / 1.030 / 1.152 | 2.478 / 2.613 / 2.626 | 2036 |
| lane's rules on, all flora on | 2.397 / 5.579 / 6.019 | 0.829 / 1.146 / 1.210 | 2.663 / 3.437 / 3.452 | 1958 |
| rules off, flora off | 2.252 / 5.421 / 5.789 | 0.764 / 1.053 / 1.167 | 2.480 / 2.612 / 2.622 | 2057 |
| rules off, all flora on | 2.428 / 5.632 / 5.987 | 0.829 / 1.154 / 1.269 | 2.664 / 3.492 / 3.506 | 1950 |

Time between frames 3.82 ms (p95 6.47) with flora off and 3.97 ms (6.55) with all flora on. The lane's own evidence
(before R12 was merged): before the lane 2.315 / 0.767 / 2.349 off and 2.396 / 0.832 / 2.628 with all flora; after the
lane 2.235 / 0.794 / 2.363 and 2.380 / 0.846 / 2.637.

ptkl13 (owner save 79; underwater plants only):

| reviewed player 09eed2e7 | main-thread work | render thread | GPU | frames |
|---|---|---|---|---|
| lane's rules on, flora off | 1.531 / 2.444 / 2.795 | 0.641 / 0.878 / 0.948 | 1.798 / 2.622 / 2.645 | 3007 |
| lane's rules on, all flora on | 1.590 / 2.555 / 2.886 | 0.672 / 0.936 / 1.013 | 1.866 / 2.858 / 2.920 | 2936 |

Time between frames 2.60 ms (p95 3.03) and 2.67 ms (3.15). The lane's evidence: before 1.761 / 0.643 / 1.891 and
1.703 / 0.698 / 1.925; after 1.570 / 0.652 / 1.834 and 1.588 / 0.684 / 1.892.

The lane costs nothing per frame: in klyt00, same build, rules on against off, flora off is +0.054 ms main-thread work,
-0.018 ms render and -0.002 ms GPU, all flora on -0.031, 0.000 and -0.001; all within the spread between two runs of
the same settings.

Room setup is time-sliced on the main thread; the classification, the placement and the ground-support queries run in
the setup worker (`FoliageRuntime.RunWorker`).

| room | lane's rules on | rules off | plants visible after |
|---|---|---|---|
| klyt00, run 1 | 62.1 ms over 70 frames, slowest 14.4 ms | 38.6 ms over 72 frames, slowest 6.7 ms | 0.52-0.54 s |
| klyt00, run 2 | 51.5 ms over 75 frames, slowest 7.0 ms | 41.3 ms over 70 frames, slowest 7.3 ms | 0.52-0.59 s |
| ptkl13 | 38.6 ms over 58 frames, slowest 6.6 ms | not run | 0.43 s |
| klyt05 (save 92) | 64.6 ms, slowest 11.7 ms | 60.8 ms, slowest 19.8 ms | |

The slowest frame is always the mesh extraction step, which this lane did not change. With the rules on, klyt00 spends
10 to 24 ms more on the main thread at setup in these two pairs (the lane's own pair: 44.0 before, 39.2 ms after);
I did not isolate which step, and it is once per room (follow-up 4). The lane's evidence at ptkl13: 48.0 before,
32.9 ms after.

Allocation per frame: the lane's diff has no per-frame code. Every change is in room setup (extraction, worker, swap),
material setup, teardown or the dev panel's text; on a leaf copy it is one `SetFloat` fewer. This is from reading the
code, not a measurement: the bench's GC counter is not available in this player (`recorders ... gc False`), so the
bench prints -1.0 KB. Bench at Mi'ihen (developer save 32, Remastered, 1861x1024, shared GPU, so only the counts
compare): 067 463 draws, work 3.71 / 4.98 / 6.17 ms; reviewed player 466 draws, 3.77 / 5.03 / 5.87 ms.

Leaks: `FloraGroundSupport` is a local of the setup worker, nothing static or per frame keeps it. Leaf copies are made
and destroyed as before (`Destroy(m.Look)` in the room teardown, unchanged).

## Checks

- `tools/unity.sh check` at 09eed2e7: `FFXU compile ok`.
- EditMode, full suite, at 09eed2e7: 1567 total, 1560 passed, 0 failed, 7 skipped. At the merged head before the fix:
  1566 total, 1558 passed, 1 failed (the known `ModdingTests.NativeCapsStopHugeAllocationsAndPatternDos` timing flake;
  passed in both later runs), 7 skipped. `FoliageRulesTests` after the fix: 52 of 52.
- Classic sweep `tools/xleft.sh sweep 7 15 27` at 09eed2e7: 3/3 PASS, 3/3 exact map/update matches, 3/3 within 12 of
  255. Mean RGB difference 9.355 / 6.908 / 6.669 (the lane at b8db0425: 9.205 / 6.912 / 6.666).
- Battle, Classic, Sinspawn Echuilles (developer save 12, `--selftest-aspects --aspect-scene=battle --battle=9,1,0`,
  held): 067 against the reviewed player, the models are the same, no holes or hard edges on the fins or the party.
  The picture differs by 4.6 of 255 on average (2.6% of the pixels over 20): the underwater overlay's phase, the
  monster's animation frame, and the menu layout (other lanes).

## Pictures (`.scratch/kilika-flora/review/pics/`)

Statues, klyt05, owner save 92, rules off (left or top) against on:

- `klyt05-s92-third-person-before-vs-after-remastered.png` and `-classic.png`: Third person, same camera. Classic
  differs by 0.78 of 255 on average, Remastered by 1.14 (the plants are small in this view).
- `klyt05-s92-statues-before-vs-after.png` and the two `*-statues-crop.png`: the game's camera close up, grass on the
  plinths before, none after.
- `klyt05-s92-{before,after}-remastered.png`, `klyt05-s92-classic.png`.

Kilika, rules off against on (reviewed player, same frame):

- `s79-classic-before-after.png`, `s79-classic-crop.png` (map 46, save 79).
- `q23-classic-before-after.png`, `q23-classic-crop.png` (the merchant's stall, quick save 23).
- `klyt00-before-after-remastered.png`, `s86-classic-crop.png`, `klyt00-leaves-msaa4-vs-smaa.png` (save 86).
- Raw sets: `{s79,q23,s86,s92tp}-{before,after}/`, `aa-msaa4-s86/`, `aa-smaa-s86/`.

Outside Kilika, 067 against the reviewed player (held at update 900, SMAA, 1861x1024; mean difference of 255, share of
pixels over 20):

| room | Classic | Remastered | MSAA 4x |
|---|---|---|---|
| Besaid village bsvr02 (save 8) | 0.03, 0.01% | 17.23, 26.09% (see below) | not taken |
| Besaid island bsil06 (save 10) | 0.94, 0.77% | 1.84, 2.35% | 1.77 |
| Mi'ihen mihn00 (save 32) | 1.18, 1.17% | 1.78, 2.80% | 1.57 |

Files: `bsil06-r067-vs-after-{classic,remastered}-crop.png`, `bsil06-msaa4-067-vs-after-palms.png`,
`mihn00-r067-vs-after-{classic,msaa4,remastered}-crop.png`, `bsvr02-r067-vs-after-remastered.png`,
`d10-classic-crop.png`, `d32-classic-crop.png`, `d32-flowers-zoom.png`, `d8-classic-crop.png`,
`d30-lchb-lchb05-classic-crop.png`.

bsvr02 in Remastered is left out of this comparison: the two pictures are taken from different camera positions,
because another lane changed loading between 067 and this build. bsvr02 gets no plants either way.

Same build, rules off against on (the alpha-cut rule's own effect; the self-test's frame): Classic bsvr02 1.23 of 255
(1.49% over 20), bsil06 2.25 (0.98%), mihn00 4.01 (2.04%), lchb05 0.06 (0.01%); Remastered bsvr02 2.08 (1.61%),
bsil06 4.40 (4.67%), mihn00 4.35 (2.76%).

Battle: `echuilles-battle-classic-067-vs-after.png`, `echuilles-battle-classic-models-crop.png`.

## Follow-ups

1. genk00 #91 (axis share .637, band share .136) still counts as a made floor: one real ground part gets no grass.
2. The town gate `IsNaturalRoom` (2+ ground parts, or 3000+ plant triangles and 6+ plant parts). Offline, against the
   rule before this lane, rooms that were natural and are towns now: bika03, guad06, mcfr13, ptkl06, ptkl16. The Calm
   Lands (nagi00) and mcfr00 are `natural=False` as well. No developer save reaches most of them; they need owner saves
   or a walk before anyone changes the rule.
3. R12's path detail, not this lane: a hard-edged stippled patch on mihn00's ground in Remastered (developer save 32).
   `--path-detail=off` removes it, and it is there with this lane's rules off too
   (`mihn00-067-vs-nopath-vs-legacy.png`).
4. Room setup at klyt00 with the rules on: 51.5 to 62.1 ms of main-thread work against 38.6 to 41.3 ms with them off
   (two exclusive pairs), in the room's first 0.6 s. Once per room; the cause is not isolated.
5. Release player 067: `--shot` together with `--loadpack` writes black pictures. The "before" at map 46, the stall and
   klyt00 therefore comes from the reviewed player with the lane's rules switched off, not from 067.
6. `--selftest-aspects --aspect-scene=battle --battle=8,0,4` (Garuda, developer save 7) fails with "the battle's
   command menu never came" on 067 and on the reviewed player alike. Not a regression.
7. The bench's GC counter is invalid in this player flavor, so a lane cannot measure allocation per frame with it.
