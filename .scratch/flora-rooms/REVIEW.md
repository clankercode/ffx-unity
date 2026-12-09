review flora-rooms: land with follow-ups
234159e0

# B199 flora-rooms: independent review (Opus, high)

Reviewed `git diff ffxu-dev...HEAD` at fec189df (lane head 7b841e09 adds REPORT.md only). ffxu-dev merged at 234159e0
(ko-ragdoll; no foliage/flora files touched). Main question: does the classifier generalise, or does it fit 9 rooms?

**Answer:** the classifier and the indoor gate generalise. They are named constants with reasons, there is no room
list, and the census of all 224 rooms (not just the 9) moves only the materials that should move. But the lane's
tighter **shader hue mask** cut real grass in the liked rooms. Its lower ramp at 52-62° removed sunlit yellow-green
blades: Besaid's alive share fell 13-28%. The lane's report missed this because it counts blades on the CPU, and the
mask removes blades in the shader. Fixed in one commit (below).

## Fix (one commit)

**023b4321 `lane(flora-rooms): review: grass mask lower hue edge 46-56 deg, not 52-62`**
- `Runtime/Look/Foliage/Resources/FoliageGrass.shader:44`, `Runtime/Look/Flora/Resources/FloraCover.shader:36`,
  `Runtime/Look/Flora/Resources/FloraDetail.shader:33`, `Runtime/Look/Foliage/FoliageGrass.cs:653` (CPU copy `GreenMask`):
  `smoothstep(52, 62, hue)` → `smoothstep(46, 56, hue)`. The upper ramp (118-128) and saturation/value ramps unchanged.
- Why: the blade's alive test is `GrassMask(texel) > h*.98+.01`, so the visible blade share ≈ mask. I measured the
  mask over every ground-grass texture (64×64 box, as the probe) for the base mask (40-50/165-175), the lane's
  (52-62/118-128) and lower edges 40-52. Triangle-weighted alive share relative to ffxu-dev:

  | room | lane 52-62 | fix 46-56 |
  |---|---|---|
  | bsil00 / bsil01 | 0.85 | 0.93 |
  | bsil03 | 0.72 | 0.90 |
  | bsvr00 | 0.91 | 0.96 |
  | genk00 | 0.96 | 0.97 |
  | mihn00 / mihn05 / mihn07 | 0.97 / 0.95 / 0.98 | 0.99 / 0.99 / 0.99 |
  | klyt01 | 1.00 | 1.00 |
  | kino04 dirt verges (dropped mats) | 0.45 | 0.53 |
  | bsil02 (cliff/dirt mats) | 0.73 | 0.83 |

  The lane's own `bsvr00` before/after pictures show the thinner grass. 46-56 still thins tan dirt at the
  verges (the purpose of the tighter mask), and the classifier already drops the dirt materials themselves.
- Test: `FoliageGrassTests.cs:118` adds a sunlit yellow-green grass texel (hue ~54°, GreenMask > .8; it was .10 with
  the lane's edge, so this fails on the lane's code) and tan dirt at hue 40° (= 0). The existing dry-dirt texel at
  hue ~47° is now `< .05` (0.036) instead of exactly 0.
- `Foliage/README.md` B199 section and the shader/C# comments say 46-56 and why.

## Findings

1. **Classifier generalises (no room fitting).** `FoliageRules.cs:91-92` constants `GroundVegGreen .45`,
   `GroundMaxCyan .25`, `GroundMaxDarkCrevice .082`, `GroundMinDarkTailRatio .60`, `GroundMaxDeepDark .045`,
   `GroundMinFineGrain .018`, each explained in the doc comments at `:104-108` and README. No room or file names.
   Census of 224 rooms (my own run of `tools/foliage-census.py` at ffxu-dev and HEAD, the lane's import):
   identical to the lane's before/after. 23 materials leave ground-grass:
   - right (bare ground / stone / marble): genk16 #24/#29/#30 (green flagstones, sand cobbles), kino04 #43/#44 (dry
     tan dirt verges), guad00/guad06/dome03/dome07/klyt00/lchb13/lchb14 (cyan marble, cracked stone, carved tiles),
     mihn02 (one root/rock mat), bsil02 #24/#27 (dirt/rock strip).
   - doubtful but acceptable: the grass/dirt **verge strips** (bsil02 #24/#27, kino04 #43/#44, genk16 #24) are
     part-grass textures; they now get no blades at all instead of sparse ones. Pictures below show the rooms still
     read right (plants on the edges come from the room's own grass cards). Follow-up 2.
   - Kept ground-grass in the liked rooms: mihn00-08, bsvr00/01, bsil00-07, genk00/01, klyt01, luca01: all kept.
2. **Thin margins on kept grass (fragile for unseen textures).** Several kept Mi'ihen mats have FineGrain 0.019-0.020
   against the .018 floor; bsil03 #63 crevice .078 vs .082; mihn04 p10r .627 vs .60 and deep-dark .042 vs .045.
   They pass today; a re-export at another texture resolution or a mod texture could flip them. Follow-up 1.
3. **Indoor gate: no outdoor room loses grass.** `FloraBiome.cs:91` `IsIndoorRoom = wind <= .05 || IndoorFactor >=
   .85`; `FoliageRuntime.cs:1692` computes it after the ceiling block (moved up so it runs whenever foliage or path
   detail builds). IndoorFactor (census ceiling + `PathPavingRules.ComputeIndoorFactor`, confirmed by live logs):
   - Macalania woods mcfr00 0.02, mcfr01/02 0.00 (and no ground-grass mats at all in mcfr*);
   - Kilika woods klyt00 0.00 (live: sky, ceil 0.05), klyt01 0.00;
   - Djose road djyt00 0.00; Mushroom Rock kino00-05 0.00 (live kino04: sky, ceil 0.00);
   - Calm Lands nagi00/01/04: 0.00; they have no ground-grass material at ffxu-dev either, so the gate cannot
     change them (nagi05/06 were already indoor by wind). The Calm Lands' edges keep exactly what they had.
   - bsil02 live: sky, ceil 0.10 → 0.00; mihn02 live: sky, ceil 0.05 → 0.00; genk16 .044; Luca docks .11-.21.
   - Gated (no sky): djyt01 1.00, guad00 .997, guad07 .94, klyt05 .87; bjyt10 by wind .04; lchb13 1.00.
   - Side effect: **guad00** (Guadosalam's tree-canopy town, ceiling .64, no sky) loses its grass. The lane listed
     it as cyan marble that should be bare, and its owner-check asks for it bare, so this is intended. Noted in follow-up 3 in case a canopy room with sky=false
     is ever wanted green.
4. **Shader mask: no hard edge, Classic/Low untouched.** Both ramps are 10° smoothsteps (no step at 52/128 or at
   46/128 now). Autumn/yellow ground: the lower ramp was the problem (fixed above). Blue-green ground: the 118-128
   ramp drops nothing in any kept room (all kept mats ratio 1.00 at the upper edge); Macalania has no ground-grass
   mats, so its blue ground never grows blades. The masks run only in the Remastered grass/cover/detail shaders;
   Classic forces foliage Off (`FoliageRuntime.cs:43`, `LiveLook.Classic ? FoliageQuality.Off`), so Classic is
   untouched (the lane measured 0.004-0.57/255 Classic diff; my Classic halves show no blades). Low draws the same
   shaders with fewer instances, so it gets the same mask as High; nothing Low-specific changed.
5. **Census tool matches runtime.** `tools/foliage-census.py` mirrors `Classify`; my census equals the lane's after
   table for all 224 rooms, and live runs agree: kino04 0 grassy ground parts / 0 blades, klyt00 0 ground parts,
   bsil02 5 ground parts / 11,249 blades, mihn02 33 ground parts / 21,304 blades, bsvr00 46,172 blades (= census and
   = ffxu-dev). One gap: the census has no indoor gate, so lchb13 reads 3 mats offline but 0 at runtime (the lane's
   "29→22" counts it as 0; by the census outdoor flag it is 29→23).
6. **Cost.** See Checks. The probe adds 4 `float[4096]` + a kept-luminance array per probed material in
   `FoliageRules.MeasureTexture` (`FoliageRules.cs:151,197-198`): ~80 KB GC per material at room load on the worker
   thread, never per frame. No per-frame work was added (classification is at room setup); the shader change is one
   different constant. IL2CPP-safe: plain arrays and `Array.Sort` on float[], no reflection or generics over value
   types beyond what ffxu-dev already uses. Follow-up 4.
7. **B201 shoopuf-fps overlap:** none in files (B201 is Moonflow frame times; this lane touches foliage
   classification/shaders). Shared territory: genk rooms (genk16 loses 86k blades here, which also lowers its frame
   cost; B201's genk10 numbers were taken without this lane).

## Pictures (x-boss hidden, devsave 7, `--foliage-jump`, both looks from one held frame)

`.scratch/flora-rooms/review/pics/<room>-classic-vs-remastered.png` (Classic left, Remastered right).
Lost-grass rooms (lane build 7b841e09; the classifier is unchanged by my fix):
- **genk16** (Moonflow North Bank Road, the owner's report): flagstones bare, road bare; plants only on the verges.
  Right.
- **kino04** (Mushroom Rock): bare ground under the arches; no blades, no moss. Right: the ground is dirt and rock.
- **bsil02** (Besaid path): the dirt path is bare; tall grass and ferns remain on the green banks (11,249 blades).
  Right; the verge strip on the path edge has no sparse blades now (follow-up 2).
- **mihn02** (Mi'ihen, Rin's agency): road bare, meadows either side full of grass and flowers (21,304 blades).
  Right.
- **klyt00** (Kilika woods): stone path bare, bush ferns and joint plants remain; no ground grass (the forest floor is
  leaf texture, not grass). Right.
Grass rooms the lane did not show (fixed build 234159e0):
- **mihn07** (Mi'ihen, 5,738 blades): meadow full of blades on both sides, the dirt road bare. Right.
- **bsvr00** (Besaid village, 46,172 blades = ffxu-dev): tall sunlit yellow-green grass along the walls and the
  pillars, the stone path and plaza bare. This is the room where the lane's mask thinned the yellow-green blades.
- **genk16** (fixed build): same as the lane build; 0 grassy ground parts, 0 blades; road bare, verge plants only.
- **bsil02** (fixed build): 11,249 blades on the banks, path bare.
- Classic halves of all 9 rooms show no added plants.

## Checks

- Per-material GC in `MeasureTexture` is at room load on the worker, not per frame; bsvr00 grass setup on x-left
  (cost runs): ffxu-dev 41.7 ms main thread (max 11.2 ms/frame) vs B199+fix 25.9 ms (max 6.4 ms/frame), 118
  texture reads each; joints worker 11.84 vs 12.31 ms. No new first-frame hitch from the probe.
- `tools/unity.sh check`: `FFXU compile ok` (after the fix).
- `tools/unity.sh test EditMode "Foliage|Flora|KilikaFlora|IndoorTufts"`: total 70, passed 70, failed 0.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, median / worst mean RGB difference 6.897 / 9.243 (lane 6.896 / 9.280).
- Cost, bsvr00, x-left `--exclusive`, 1861×1024, 46,172 blades, 4 s × 2 rounds per phase (ms, mean / p95):

  | | main work | render thread | GPU |
  |---|---|---|---|
  | ffxu-dev (build 111) off | 2.522 / 3.938 | 1.130 / 1.509 | 2.801 / 3.546 |
  | ffxu-dev full flora | 2.800 / 4.232 | 1.409 / 1.891 | 3.291 / 5.059 |
  | B199 + fix off | 2.484 / 3.890 | 1.141 / 1.514 | 2.805 / 3.547 |
  | B199 + fix full flora | 2.825 / 4.324 | 1.421 / 1.923 | 3.292 / 4.936 |
  | B199 − ffxu-dev, full | +0.025 / +0.09 | +0.012 / +0.03 | +0.001 / −0.12 |

  GPU others: ffxu-dev run 0.5% average, 1.1% at most; B199 run 0.5% average, 1.2% at most (gnome-shell), GPU busy
  59% in both.
  The lane's +0.316 main / +0.510 GPU is the full flora cost in bsvr00, the same as ffxu-dev's, not a B199 cost.
- `python3 -I tools/check-privacy.py`: clean before each commit.

## Owner check

In Remastered (build with B199): Moonflow North Bank Road (`genk16`) has bare flagstones and road with plants only on
the verges; Mushroom Rock (`kino04`), Guadosalam (`guad00`, `guad06`) and Zanarkand Dome (`dome03`) have no grass.
Besaid (`bsil00`-`bsil03`, `bsvr00`), Mi'ihen (`mihn00`-`mihn08`) and the Moonflow south bank (`genk00`) keep their
grass as thick as before, including the sunlit yellow-green patches. Classic is unchanged.

## Follow-ups

1. Thin threshold margins on kept grass (FineGrain .019-.020 vs .018 on Mi'ihen mats; bsil03 crevice .078 vs .082;
   mihn04 p10r .627 / deep-dark .042). Add a census check that lists kept ground-grass within 10% of any threshold
   so a new texture source shows up before it flips.
2. Mixed grass/dirt verge textures (bsil02 #24/#27, kino04 #43/#44, genk16 #24) now get no blades. A per-texel
   density from the mask (already in the shader) would let such mats grow sparse grass instead of all-or-nothing;
   the classifier could pass them as "sparse ground" when VegGreenShare is .25-.45.
3. The indoor gate removes ground grass from sky-less canopy rooms (guad00, ceiling .64). Intended for guad00; if a
   green sky-less canopy room is wanted later, gate on ceiling material (rock/roof vs leaves) not only coverage.
4. `FoliageRules.MeasureTexture` allocates ~80 KB per material (4 × float[4096] + kept-luminance) on the worker at room
   load; pool the buffers (thread-static) to cut GC at room change.
5. The census tool has no indoor gate (lchb13 offline 3 mats vs runtime 0); add the wind/ceiling rule so the offline
   counts equal the runtime ones.
6. The lane's REPORT says the liked rooms are "unchanged" from CPU blade counts; the shader mask changes visible
   density without changing counts. Future mask changes should report alive share (as `review/mask_cover.py` does).
