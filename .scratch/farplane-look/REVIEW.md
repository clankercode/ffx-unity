land with follow-ups
reviewed head 7f8bf13f5

# B249 farplane-look: review and finish (Opus high, took over from glm-5.4 `blocked 6b39c15a9`)

The implementer's work was kept where it held up live and redone where it didn't. Item 1 was undiagnosed: it is now
diagnosed and fixed. Item 4 was wrongly diagnosed: the cause was a depth fault, not the camera. Items 2 and 3 were never
proven: they are now proven live. Every claim below comes from the pictures and probe data in `.scratch/farplane-look/`
and `.scratch/farplane-look/runs/<run>/` (stills of r7x/r9/r13; raw run folders cleaned). Runs are on x-boss (hidden, via `tools/xleft.sh`), using the owner's save copies and the
owner's camera.

## Item 1: a pyrefly inside Chappu (owner 2328, ikai06)

- **Cause.** At ikai06, the game's fly programs fp8, fp9 and fp10 also draw glint groups over each ghost (n240 Chappu,
  n250, n330). Each group has one large glow, about 8 units wide, plus 5–16 small glints, and no trail, all under one
  effect key.
  - The card tracker averaged each group's head quads into one fly card.
  - That card jumped 0.3–1.2 units per update; a real fly moves about 0.1.
  - It was then drawn as a Remastered fly with a tail, inside the ghost.
  - It is not a placed fly and not bone-bound. It is a keyed group that is not one fly.
- **Fix (the class, all rooms).** `PyreflyCardTracker` refuses a keyed group whose head centres spread more than
  `MaxHeadSpreadOfWidth` (0.05) times its widest head quad. The game draws its own cards for that group
  (`DrawTracked` false).
  - Commits: 98ab31380 (first rule, measured by the narrowest head) and d7c088367 (by the widest head).
  - The first rule flickered: the narrowest head is a 0-width glint in every other update, so a group was refused
    only half the time, and r11 still had 3 jittering flies.
  - Measured over the r11 groups.tsv (ikai06, two owner places, about 3,000 groups):
    - real flies (with trails) spread at most 0.0102 of their widest head;
    - every glint group spreads at least 0.1;
    - at 0.05, no key flips between refused and kept in any update.
- **Live evidence.**
  - `jitter.py` counts tracked flies whose card jumps over 0.4 units in 10% of updates:
    - Q-69 (owner 2328 place, story save s1154 plus walk): r9 3 → r11 3 → **r13 0**.
    - Q-70: r11 5 → **r13 0**.
  - 22 and 28 groups are left to the game at the last update.
  - Picture: `item1-q69-before-after-game.png`:
    - left, r9 (no rule): flies with tails drawn inside Chappu's chest and at his hand;
    - middle, r13: only the game's own faint glints, as in the game's cards on the right.
  - Classic draws the game's cards and is untouched (r9-q69c).
- **Test.** `FieldPyrefliesTests.AKeyWhoseHeadsAreScatteredGlintsIsLeftToTheGame`: a scattered glint key is refused, a
  real 3-head fly is kept, and there are 3 `ScatteredHeads` boundary cases.
  - With the rule replaced by `if (false)`, it fails (exit 8, 1/1 failed) on "the scattered glints are not a card; the
    real fly is" (`mut-scatter.log`).

## Item 2: ghosts show their inner layers (owner 2328, ikai06)

- **Cause.** ActorFader's fade clones draw alpha-over with ZWrite off, so every layer of a faded character blends.
- **Fix (implementer's design, reviewed and kept).**
  - ActorFadeDepth draws each faded actor's opaque-origin fragments into a private half-res R32F min-depth texture,
    before the transparents.
  - The clones' front pass then drops fragments behind it (margin 0.4% of eye depth).
  - Commits: c24863e2c, 1898f9695 (gate set via FindPass; no depth without R32F blend), 2d17c32bf (off in Classic),
    60882e5a1 (gate test).
  - Review notes:
    - Devices without R32F render+blend take no depth and fade as before.
    - At most 4 actors at once; the rest fade as before.
    - Other cameras clear the textures.
    - Replaced textures are retired after 4 frames.
    - Slots are released with the fader.
    - The pass is unhooked when the last slot frees, so nothing runs while nothing fades.
    - `ReadsDepth => !Classic`: Classic is the game's look and draws every layer.
- **Live evidence.**
  - Pictures, from the same held frame: `item2-r13-q69-ab.png` (r13: without the rule on the left, with it on the right)
    and `item2-q69-ab.png` (r9).
    - Without the rule, dark inner layers show at the face/headband, crotch and knees.
    - With it, Chappu is one translucent surface.
  - `ab.py`, r13: 1570 px change, all inside the faded actor's screen rect (0 outside); mean |diff| 23.2/255.
  - Classic: classic vs classic-nodepth differ by 0 px (r9-q69c).
- **Tests.**
  - `ActorFadeDepthTests.OnlyTheRemasteredLookReadsTheFadeDepth`: with the gate broken (`ReadsDepth => true`), it fails
    on "Classic draws every layer of a faded model".
  - The other 3 ActorFadeDepthTests (slot take/return, shader pass present, nearest-depth logic) pass. The pixel test
    ignores itself on the Editor's null device.
- **Item-2 pass cost** (ikai06 owner place, same held view, with the pass vs `--no-fade-depth`), GPU mean:
  - r11: 1.44 vs 1.45;
  - r13: 1.47 vs 1.28;
  - r14 (order reversed): 1.39 vs 1.44.
  - p95: 1.71–1.73 in both. Render thread +0.01–0.05 ms. 0 B GC.
  - Mean of the three pairs: +0.04 ms GPU, within run-to-run noise (±0.2).

## Item 3: far pyreflies too bright (owner 2330, ikai06)

- **Cause.** The placed flies' glow quad had a 13 px floor (of 540), and the ribbons had a 1.6/4.2 px floor, whatever
  the distance. A far fly drew as a big bright blob.
- **Fix.**
  - `PyreSmokeMath.PlacedGlow`: the far quad follows its card down to 1.5 px.
  - `PlacedKind` is 1.25, and the trail light fades with the card.
  - `PyreSmoke.FarFlyFade`, with the `--no-far-fly-fade` A/B switch.
  - Commits: c24863e2c, 83725a0fd (switch moved out of Burst-compiled code), 60882e5a1.
- **Live evidence**, r13-q70r at the owner's 2330 place (Third camera, flies about 135 units away), 8 measured flies:

  | | light per fly (mean) | peak above bg | area (px, median) | tails > 3 px |
  |---|---|---|---|---|
  | Remastered | **6547** | 87 | 555 | 8/8 |
  | no far fade | 13710 | 89 | 635 | 8/8 |
  | game's cards | 6061 | 90 | 267 | 8/8 |

  - Far flies now carry about the game's light (half the old), with tails and colour.
  - Near flies (q69, about 86 units): rem 7591 vs game 6649 (r9), as before.
  - Stills: `r9-q70-rc.png`, plus `runs/r13-q70r/{remastered,remastered-nofarfade,cards}.png`.
- **Tests.**
  - `PyreFarFlyTests.ANearFlysGlowIsAsBeforeAndAFarOneFollowsItsCard`: with the 13 px floor put back, it fails on "quad
    at 0.5 px, size 1".
  - `PyreSmokeTests.SubMeshesPartitionSmokeLightAndFlashCleanlyForBothJobsAndManaged`: with `PlacedKind => 1f`, it
    fails on "submesh 1 idx[78...". The broken-kind run was made again (`mut.txt`).

## Item 4: Jyscal missing, no Farplane boundary (owner 2338, ikai01, classic book)

- **Cause (not the camera).** The blended map layers drew their fully clear texels into depth: the layer shader had no
  alpha cut of its own. The clear parts of the Farplane layers then hid Jyscal (alpha 0.4, behind them) and the
  white boundary glow. The game cuts each layer at its own AlphaThreshold.
- **Fix.** `ClassicMaterials` sets `_TexCut` from the layer's `_LayerCut` on blended-map layers. ClassicSurface,
  ClassicLayer and ClassicProjectedLayer discard texels below it (commit 3555ce01b).
- **Live evidence.** `item4-before-after.png`:
  - r7x-jyr (before): no Jyscal, no boundary.
  - r9x-jyr Remastered and r9x-jyc Classic (after): Jyscal translucent where the owner's 2338 screenshot shows him, and
    the white boundary glow present.
  - Item-4 code has not changed since r9.
- **Test.** `ClassicWorldTests.ABlendedMapsLayerDiscardsTexelsBelowItsOwnThreshold`: with `_TexCut` forced to 0, it
  fails on "preTransparent: the layer's own threshold".

## Checks (on a4a21797a; 7f8bf13f5 adds only 4 brief docs from ffxu-dev)

- `tools/unity.sh check`: compile ok.
- Filtered tests, `FieldPyrefliesTests|IntroFireTests|PyreflyCardTracker|ClassicWorldTests|MapLayersTests|
  ActorFadeDepthTests|PyreFarFlyTests|PyreSmokeTests|RebuiltRoom`: 140 total, 138 passed, 0 failed, 2 skipped.
- Mutations: all 5 rules broken in turn (scatter, cut, kind, gate, far); each fails its test (exit 8, 1/1 failed), and
  the source was restored.
- Sweep (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/farplane-look tools/xleft.sh sweep 7 15 27`): 3/3 PASS, 3 exact
  map/update matches, median / worst 6.923 / 9.265 per 255.
- Cost at ikai06, owner's 2328 place, Remastered, 1281 held frames, mean / p95 (ms):

  | run | main | render thread | GPU | GC |
  |---|---|---|---|---|
  | r14 | 0.04 / 0.00 | 0.53 / 0.70 | 1.39 / 1.71 | 0 B/frame |
  | r13 | 0.16 / 0.86 | 0.64 / 0.89 | 1.47 / 1.71 | 0 B/frame |

  - The 2330 place (r13-q70r): main 0.05, render 0.57 / 0.76, GPU 1.45 / 1.76, 0 B.

## Follow-ups

1. The half-res fade depth leaves a few dark specks along a faded actor's silhouette edges (`item2-r13-q69-ab.png`,
   right). Try a full-res depth, or a 2×2 min when sampling. A simpler design (a ZWrite depth prepass of the clone, then
   ZTest LEqual) was not tried.
2. The scattered-heads threshold (0.05 of the widest head) was measured only on ikai06's fp8, fp9 and fp10. Run a
   census of keyed groups in other pyrefly rooms (Guadosalam, Macalania, the Via Purifico) to confirm that no real
   fly's heads spread that far.
3. Far-fly colour is slightly cooler than the game's: hue median 93 vs 60 at the 2330 place. Brightness and size now
   match.
4. ffx-rust `docs/formats/scene-maps.md` (about line 488) says blended layers write no depth. The game cuts at the
   layer's AlphaThreshold; fix the doc upstream.
5. The probe saw glow groups (fp2, fp4 and fp5) that the field tracker never takes. They are drawn by the game and are
   correct; this is only noted.

## Owner checks

- **Item 1.** At ikai06, load the owner's 2328 quick-save (Chappu and the ghosts; Remastered, Third camera). Watch for
  no fly darting about inside Chappu or the other two ghosts; only faint glints, as in Classic.
- **Item 2.** Same save, Remastered. The ghosts read as one translucent surface, with no face, arms or legs showing
  through the body. Press F7 for Classic, which is unchanged (the game's look).
- **Item 3.** At ikai06, load the 2330 save (Third camera looking out over the Farplane). The far pyreflies should be
  small dim points with tails and colours. Near flies should look as before.
- **Item 4.** At ikai01, load the 2338 save (classic book, the Jyscal scene), in both looks. Jyscal should be visible,
  translucent, and the white Farplane boundary glow present.
