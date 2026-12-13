land with follow-ups
reviewed head 931551d3f (lane 1f6bb1db3 + merge of ffxu-dev)

# B271 summon-looks: review (Opus, medium)

No code changes from this review. The code and tests are sound. Two of the report's claims needed correcting: the
cold-air figures, and the Anima floor verdict, which explains a different shot from the owner's.

## 1. The regrowth rule (GrowthHold.Visible + Overlaps)
- **Safe for B248's growths.** I re-checked the B248 vertex dumps myself (`.scratch/landed/thunder-plains/census4-8`,
  fx-sample + fx-flagged). Reviewer script `/tmp/slrev/mist.py` applies the index-wise Overlaps rule for every half
  size and every smaller size seen. It matched only the 15456 cold-air sprites (224 draws). It matched 0 kami00 mist
  draws (824, 4944, 4992, 13824, 336, 208, 592, 152…).
  - Note: B248's census3 and census9 hold render-texture data only, not vertices. The report's "censuses 3-9" really
    means 4-8 for vertex evidence.
- **First-time growths stay held.** A draw needs a whole High within 8 updates and an exact repeat of the kept vertices.
- **History handling:**
  - The history is per (key, nth, texture) in `_older`/`_last`/`_now`.
  - It is cleared by `Reset()`, which runs on ClearForNewRoom and on a level change (EffectDrawView.Rendering.cs:216,
    :231), so it is reset on room and battle changes.
  - A rebuild of the same update compares with the same `_older` (tested).
- **No per-frame allocation.** Value tuples go into dictionaries pre-sized to 256 that swap and clear. `Overlaps` is a
  plain loop that runs only on a draw that grew.
- **Small, harmless.** `_update - was.HighAt` is a uint subtraction. Updates only rise between Resets, so it can't wrap.

## 2. The claims
- **Cold air: the fix is real, but the report's 64% → 19% / 4% isn't like for like.**
  - "Before" was one census with every vertex listed (v-rem, 97 updates). The "after" runs (ab-*-new2) had no
    `--bench-fx-census-verts`, so they list vertices only for flagged draws. That is a filtered subsample.
  - Same build (931551d3f), same args, every vertex, 400 clip frames, cross-fade draws held:

    | Run | Cross-fade draws held | Regrowth holds | Rule |
    |---|---|---|---|
    | Remastered | 433/799 (54%) | 259 | old (`--fx-hold-last-only`) |
    | Remastered | 70/782 (9%) | 0 | new |
    | Classic | 129/784 (16%) | 0 | new |

    What is left are first growths (B248's protection). Raw files are in `.scratch/xleft/clip-{rem-old,rem-new,cla-new}/`.
- **Cost flat: agreed.** The lane's x-left exclusive A/B: work 4.10 → 4.08 ms mean, render 1.19 → 1.20, GPU 3.09 → 3.08.
  The work only runs for draws that grew. I did not rerun the cost.
- **1604/1605 "not reproduced on head": agreed.**
  - Head pictures on both APIs and both looks, at the owner's size with FSR1 + FXAA, show clean shards and an upright
    face.
  - d607d4852 (grown slots withheld in blend and AtOne) is a plausible cause; it landed after build 150.
  - It stays an owner check.
- **1606 Anima floor "not a port bug": not shown for the owner's shot.**
  - The owner's screenshot (`owner/2026-12-13_1606_mcyt06.jpg`) was taken from the overhead arrival camera: game
    camera eye (-68, -60, 16.5), looking at the floor (from snapshot.txt). It shows the fire burst on the floor tiles.
  - The lane bisected a different shot. Its sharp edge-on horizontal ring edges (14112, magic_0601) are seen from the
    parked summon camera at (-31.1, 20, 79.6) a few seconds later.
  - The edge-on explanation for that later shot is convincing: `--fx-skip=14112_19` alone removes it, and cull,
    blend and depth match gd-ffx.
  - What the owner saw on the floor (a dark smudge and possibly the 14496 outer-ring junk that passes ValidVertex,
    which the lane noted) has not been compared at that camera.
  - Follow-up below.

## 3. Tests
- **Mutation, run by me.** With `visible = vertices` in the cross-fade branch replaced by a no-op:
  - FxCaptureCost: 27 run, 25 passed, 2 failed (`ACrossFadeGrowingBackToARecentWholeSizeIsNotHeld`,
    `ACrossFadeIsRememberedForRecentlyWholeUpdatesExactly`).
  - The code is restored; `OverlapsNeedsEveryNewPointOnTheKeptOne` and `LastOnlyFlag…` pin the helper and the A/B flag.

## Checks (on the merge 931551d3f)
- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "FxCapture|GrowthHold|Effect|ThunderPlains"`: 87 total, 83 passed, 0 failed, 4 skipped.
- Player build linux64 succeeded.
- `FFXU_XLEFT_DIR=…/summon-looks-review tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, worst mean
  RGB 9.258/255.
- Boxes cleaned: x-left (940 MB removed); nothing on x-boss.

## Follow-ups
1. **1606 at the owner's camera.** Run Anima's arrival on mcyt06 with a census from the overhead camera (game eye
   about (-68, -60, 16)). Bisect the floor burst there (14496, DTT rings, 14112) and compare it with the reference
   oracle, if it reaches. Includes the 14496 / DTT unwritten-slot junk that passes ValidVertex (the B248 class with no
   growth).
2. **Correct the REPORT's cold-air numbers** to the like-for-like figures above when the lead writes the owner check.
3. **B248 report wording:** only censuses 4-8 are vertex dumps.

## Owner check text
- **1606_2 cold air:**
  - Where: mcyt06 Seymour, save ffx_284, a build with B271, at 1.5×.
  - Summon Shiva. The cold air at her feet should glow steadily, with no every-frame flicker. Check both looks (F7).
- **1604/1605 shards:**
  - Where: same battle, Shiva's intro, 2465×1364 with FSR1 + FXAA, once on OpenGL.
  - The shards should be clean, and her reflected face upright.
- **1606 Anima floor: not settled.**
  - When Anima arrives (the camera looking down on the fire at the floor), say whether the floor glitch is still there.
  - A screenshot helps. The straight bands seen a moment later from the low camera are the game's own rings seen
    edge-on.
