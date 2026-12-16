ready dec77ae0f

# B459 airship-map-arrow

**Cause.** The cause was ours, not the water shader; Classic showed the same fault. The red route arrow (`f176`) is a blended character card (game pass: SRC_ALPHA/INV_SRC_ALPHA, depth write on). Lane B336 splits such cards into two parts: an opaque core (alpha × `MaterialColour.a` ≥ 0.9, depth written) and a fringe with no depth write. Every texel of `f176` is at alpha 0.75, so the core drew nothing. Every later blended draw then painted over the arrow: the map's blended sheets (3100+), the game's water (3790/3800) and Remastered water.

**Fix and class.** A card with no texel at the core cut now keeps the game's single blended pass, with its depth write, in its `CardQueue` slot (`ClassicMaterials.HasCardCore`). The decode worker records each texture's largest alpha (`MaxAlphaOf`, `NoteMaxAlpha`). The fix covers every later blended overlay over such a card, not only water. Census over 857 chr models: 6 of 1,221 two-pass cards (`f176` m0; `s022` m0/4/5/6; `w075` m0). Side effect: in Remastered these 6 now cast the real-time shadow, as every other depth-writing card already does.

**Failing-first test.** `AirshipMapArrowTests` has 3 tests. Before the fix, `ACardWithNoCoreWritesDepth…` and `TheMaterialColoursAlphaCounts…` failed ("Expected 1.0f But was 0.0f", ZWrite). `ACardWithACoreKeepsTheTwoPassSplit` passes before and after.

**Checks.**
- `unity.sh check`: compile ok.
- EditMode with the lane filter plus every test file that touches cards (HairBlend, CachedDraws, FadedActorOrder, MirroredModelCull, PartyPicker): 248/248 passed. The run is marked `Failed(Child)` only because RealDataIsolation's TearDown went inconclusive: the owner's live player (PID 1206887) was writing the real data folder.
- Pictures on x-left, devsave 108, destination rows 0-14 in both looks, before and after (`shots-before/`, `shots-after/`, `compare-*.png`, `crops-before-after.png`). Before, the arrow's top was faded wherever it lay over sea. After, it is whole over sea and land in Classic and Remastered.
- Water drawing is unchanged, so the 7/15/27 sweep was not run. GPU: one pass fewer for 6 materials.

**Owner check.** Board the airship and open the destination map in both looks (F7). Move the cursor through the rows: the red arrow should be whole wherever it sits, over sea or land. Where models `s022` or `w075` appear, they now cast a shadow in Remastered; check that it looks right.

**Leftovers in `.scratch/airship-map-arrow`:** before/after shots and comparisons, census log and result, `chr-names.txt`, check/test/build logs. The game-derived glb exports were deleted. Both boxes are clean.

**Lua:** nothing exposed.

Also: `--airship-rows=N,...` self-test flag; dev-tools.md documents both.
