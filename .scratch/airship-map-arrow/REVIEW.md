land with follow-ups
reviewed head 2f63d540a

# B459 airship-map-arrow: review (Opus high)

The lane was ready at f60a0a9a1, and its fix is dec77ae0f. This review adds one fix commit, 2f63d540a.

## Findings

1. **The cause and the class are right, but the rule was too narrow.** f176 really has alpha 0.75 on every texel, so the B336 core pass drew nothing. Its fringe then had no depth write, and every later blended draw (the map sheets at 3100+, game water at 3790/3800, Remastered water) painted over the arrow.
   - I re-ran the census on my own glb exports of all chr models and it matches the lane: 1,221 blended two-pass cards plus 89 coverage cards, of which 6 have no core (f176 m0; s022 m0/4/5/6; w075 m0).
   - The lane's rule ("at least one texel reaches the core cut") misses cards whose core is only a token. On these the core pass draws a speck, and the rest of the card (>99.9 %) is fringe with no depth write, which is the arrow's fault:
     - w074: 1 of 9,352 drawn texels
     - w092: 3 of 35,175
     - m020 m0/2/3/4: 78 of 262,144 (0.03 %)
   - The smallest real cores are 2.3 % (m016, m232, m241) and 3.3 % (f105, f108). A 1 % share cleanly separates the two groups, and no coverage card is affected.
   - **Fixed** (see below). Under the new rule, 12 of the 1,310 cards keep the game's own pass instead of 6.
2. **The shadow claim in REPORT.md and dev-tools.md is wrong.** `ShadowSettings.Material` already counts an enabled core pass as "writes depth", so these cards cast the real-time shadow before the fix too. Shadow casting does not change. I corrected the dev-tools.md paragraph; the owner-check text below is corrected too.
3. **Classic and B336 behaviour for cards with a core is unchanged.** Such a card still gets the same pass state, the same core cut, ZWrite 0 on the fringe and the same queue. Tests `ACardWithACoreKeepsTheTwoPassSplit` and `ACardWithARealCoreShareKeepsTheTwoPassSplit` cover this, and the X2Hair, SeeThrough, ClassicMaterial and Water filters pass.
4. **Cost.** The decision is made once per material, in `ClassicMaterials.Apply`. The histogram (256 ints) is built on the decode worker from bytes it already holds (`DecodedImage.Alphas`). It is stored per texture in a `ConditionalWeakTable`, so nothing is read back on the main thread and nothing is allocated per frame. The lane's max-alpha version had the same shape.

## Fixes

- 2f63d540a `lane(airship-map-arrow): review: token-core cards keep the game's pass`
  - `HasCardCore` now uses a histogram: a card keeps the B336 split only when at least `CardCoreMinShare` (1 %) of its drawn texels reach the core cut. It still counts alpha × `MaterialColour.a` and still skips texels under the card's own cut.
  - `MaxAlphaOf`/`NoteMaxAlpha` are replaced by `AlphasOf`/`NoteAlphas`.
  - Tests: `ACardWhoseCoreIsATokenFewTexelsKeepsTheGamesPassToo` failed first ("Expected 1.0f But was 0.0f"; review-test-before.xml, 4/5). `ACardWithARealCoreShareKeepsTheTwoPassSplit` pins the 2.3 % case.
  - Docs: the dev-tools.md paragraph now covers the census and the class, and says shadow casting is unchanged.

## Checks

- `tools/unity.sh check`: compile ok, both on the lane head and after the fix.
- `tools/unity.sh test EditMode "AirshipMapArrow|ClassicMaterial|X2Hair|SeeThrough|Water|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: 129/129 passed after the fix.
- Live on x-left, devsave 108, the destination map, rows 0-14, in both looks: PASS.
  - The arrow is whole over sea and land in Classic and Remastered (`review-shots/`, `review-rows.png`, `review-arrow-crops.png`).
  - The first Classic try stalled for 5 s at the airship bridge before the map opened, with the box at 81 % CPU. That is self-test timing, not this change; the retry with `--selftest-stall=15` passed.
- Sweep 7 15 27: 3/3 PASS, 3 exact map/update matches, worst mean RGB difference 9.2/255.
- Census: my own script over fresh exports. The exports were deleted afterwards.

## Follow-ups

- s022 (an aeon-kind model) and w075/w074/w092 (weapon models) have no live picture. I could not find a devsave scene that shows them within about 10 minutes. Someone should look at one in a scene where they appear, in both looks.
- m020 (Flame Flan) now uses one blended pass with a depth write. It is worth a quick look in a battle, in both looks.
- The airship self-test's 5 s stall limit is tight on a busy x-left. It fails at the bridge before the map opens.

## Owner check

Board the airship and open the destination map in both looks (F7). Move the cursor through the rows: the red arrow should be whole wherever it sits, over sea or land. The same rule now also applies to models s022, w074, w075, w092 and m020 (Flame Flan): where they appear, they should look as before, without parts that vanish behind water or effects. Their real-time shadow does not change.
