ready b9af21b13

# B589 hd-rikku-ragdoll: report

Brief: `docs/lanes/briefs/B589-hd-rikku-ragdoll.md`. Lane commits on `lane/hd-rikku-ragdoll` (started over ffxu-dev 94bd33ad5):

- 9de2cfa42 plan: an only-child end joins its parent (first try; superseded by e1f65d755's skull rule, census test added)
- e1f65d755 the skull and every bone under it are one ragdoll body (the rig view's `Head`), census on all HD models
- 0707910e0 HD ragdoll cloth: a ragdoll-only cloth driver per swapped high-detail node (c107's blue strips)
- 6df9e4308 outfit (FFX-2) hair and cloth on the ragdoll; `ContinueFromPose` (no pop on the first step, nor on getting up)
- 8fc90bf85 ragdoll cost KOs the drawn front line (so `--party` with Rikku/Lulu measures them); `--no-ragdoll-cloth`
- b9af21b13 merge ffxu-dev at 790a0babe (B585 wedding-train-floor's `ClothChains.cs` lift; clean, see below)
- (this report)

## What was wrong (reproduced on build 282, devsave 82, Calm Lands `--battle=57,0,0`, Remastered)

1. **Face/hair torn from the neck.** `RagdollPlan` made c107's (HD Rikku) face bone its own limb body, separate from
   the skull body the hair rides; on a fall the two swung apart (census: 33 of 44 bones under c107's skull on another
   body before, also c102 33/33, x2_c026 3, x2_c202 3).
2. **Blue strips frozen.** HD/outfit models swap in a mapped mesh whose cloth (`ClothChains`) only ran on the standing
   animation; once the ragdoll owned the root the driver stopped, so c107's strips and x2_c202's scarf tails stayed
   in the fall's pose (a stiff V standing off the body). Before pictures: `clips/before-calm/39-census-b6-rest.png`,
   `clips/before-x2/39-census-b6-rest.png`.

## The fix (one rule for every model)

- **Skull rule** (`RagdollModels.OptionsFor` → `RagdollPlan.Options.Skull`): the bone the rig view names `Head`
  (CanonicalRig.Head via the HD/outfit rig map) and every bone under it are one body. Standard models' classic rig
  view names no `Head`, so their plans are byte-for-byte what they were (test `StandardModelsKeepTheirPlans`).
- **Ragdoll cloth**: each swapped high-detail node gets, on its first ragdolled frame, a ragdoll-only
  `ClothChainDriver` (`ClothChainDriver.CreateForRagdoll`): the model's cloth runs the rig map doesn't name (B483
  unmapped specs, e.g. c107 strips), plus for outfit models the rig map's hair as draped cloth (gravity, no own
  motions; the B483 rule) — hair runs under the skull ride the skull's body. While lying it replaces the standing
  driver; on getting up both reset and the standing driver continues from the pose (`ContinueFromPose`, no pop).
- Tests: `HdRagdollCensusTests` (14 HD/outfit models: c101-c108, x2_c001, x2_c026, x2_c201, x2_c202, c043, c121;
  every bone under the skull on the skull's body, ≥ 8 bodies; standard c001-c008 unchanged — needs
  `FFXU_HD_CENSUS_DIR`, ignored without it like KoBodyCensusTests), `ClothSideTests.AMappedStripOnARagdollKeeps
  SteppingUntilItRests` (fails if a ragdolled HD chain stops stepping before rest), `AnOutfitsHairOnARagdollHangs
  AndSettles`.

Census after (from the filtered run's XML): every model 0 bones under the skull on another body; c107 13 → 12
bodies, c102 13 → 11, x2_c202 15 → 14, others unchanged.

## Checks

- `tools/unity.sh check`: compile ok (logs/check2.log, check3.log). The quick compile wasn't available (no project-file
  stamp) so it fell back to the editor compile; ok either way.
- `check-test-filter.py --base ffxu-dev "Ragdoll|ClothChain|ClothSide|HdRagdollCensus"` then EditMode with
  `FFXU_HD_CENSUS_DIR=…/hd-census-cache/chr`: 138/138 passed (`.scratch/unity-EditMode.ykTAMIt4.xml`).
- Full EditMode once (StateView3D is shared): 7300 total, 7280 passed, 0 failed, 20 skipped
  (`.scratch/unity-EditMode.8l5qmWuB.xml`; ModdingTests flake did not fire).
- After merging ffxu-dev (b9af21b13): `tools/unity.sh check` compile ok (logs/check4.log); the same filter 163:
  160 passed, 0 failed, 3 skipped (`.scratch/unity-EditMode.fzEvg6g9.xml`). The 3 skips are B585's
  `ClothChainRulesTests.ATrainOnDeckPlatingOverADropDoesNotJump`, which are [Ignore]d in ffxu-dev. Both census
  tests pass.
- Live self-tests (`--selftest-ragdolls --ragdoll-census --ragdoll-closeup`): after runs PASS 16/16 (×1, ×2, FFX-2).
  `ffx ragdoll-cloth:` lines show a driver on every swapped model: c002→c102 1 chain, c007→c107 2, c002→x2_c201 6,
  c007→x2_c202 3.

## Cost (x-left, RX 5700 XT, 1861×1024, 60 fps, `--exclusive`, `--selftest-ragdolls --ragdoll-cost=20`, devsave 82 Calm Lands)

Each run measures ~1190 frames with ragdolls lying ("on") and then the same battle with none ("off"). Times are
main-thread work minus sleeps/waits, the render thread and the GPU, each as mean (p95 / p99), in ms.

**Round 1: build 282 (before) vs lane 6df9e4308 (after).** The old cost self-test KO'd battlers 0, 1 and 4, so
with `--party=06010500020304ff` only Yuna (c102, HD) fell; every run reports "1 bodies lay" (rc=1). The numbers are
still a valid Yuna-only comparison.

| run | main on | main off | Δ main | render on / off | GPU on / off | ragdoll falling / lying |
|---|---|---|---|---|---|---|
| after-1 | 2.399 (5.92 / 7.11) | 2.036 (5.96 / 7.29) | +0.36 | 2.027 / 1.915 | 4.282 / 4.197 | 0.303 / 0.277 |
| before-1 | 3.029 (6.71 / 8.81) | 2.582 (6.78 / 8.79) | +0.45 | 1.930 / 1.918 | 3.950 / 4.024 | 0.328 / 0.286 |
| after-2 | 3.047 (7.52 / 8.94) | 2.798 (7.96 / 9.74) | +0.25 | 1.907 / 1.945 | 4.150 / 4.165 | 0.311 / 0.268 |
| before-2 | 6.335 (17.99 / 26.97) | 2.281 (6.73 / 9.01) | (disturbed) | 2.741 / 2.053 | 4.175 / 4.168 | 0.301 / 0.713 |

before-2's "on" window was disturbed: the frame gap reached p99 45.9 ms, and render p95 reached 7.1 ms. During it,
B588's headless showcase player was running on x-left (started 04:48:45, `--timeout 320`) and overlapped this run,
likely the cause (not proven). I don't count it. Across the clean runs the lane is no worse:
Yuna's ragdoll costs 0.27-0.31 ms after against 0.29-0.33 before. Render and GPU are flat within ±0.1 ms.

**Round 2: the drawn front line (Yuna c102 + Rikku c107 HD, Lulu c006), 3 bodies, one build (8fc90bf85), ragdoll
cloth on vs `--no-ragdoll-cloth`.** All four runs report "3 of 3 bodies lay through the measurement". A rc=1 here is
only the self-test's 0.4 ms "owner's accepted cost" line for three bodies falling. Lead 12-22: budgets are guides.

| run | box CPU busy avg/max | main on | main off | Δ main (on−off) | render on / off | GPU on / off | ragdoll falling / lying |
|---|---|---|---|---|---|---|---|
| cloth-1 | 21% / 44% | 1.744 (4.27 / 5.56) | 1.596 (7.11 / 8.59) | +0.148 | 1.975 / 1.984 | 4.539 / 4.314 | 0.438 / 0.341 |
| nocloth-1 | 24% / 40% | 0.545 (2.57 / 4.00) | 0.691 (2.81 / 3.99) | −0.146 | 2.009 / 1.978 | 4.574 / 4.586 | 0.438 / 0.349 |
| cloth-2 | 37% / 94% | 3.251 (15.11 / 25.78) | 4.397 (15.46 / 24.98) | (loaded) | 2.711 / 2.545 | 4.440 / 4.214 | 0.388 / 0.354 |
| nocloth-2 | 46% / 97% | 3.359 (10.89 / 17.05) | 1.865 (7.06 / 13.16) | (loaded) | 2.182 / 2.150 | 4.161 / 4.299 | 0.990 / 0.628 |

Round 2's second pair ran while the box was loaded: CPU busy 37-46% on average with peaks of 94-97%, and another
FFXUnity was on the GPU during cloth-2 (16% at 05:06). Its main p99 reached 17-26 ms against about 5 ms clean, so I
don't count it. From the clean pair (cloth-1 / nocloth-1, the same box state):

- **B589's ragdoll cloth costs about +0.3 ms of main-thread work with three bodies lying**: Δ main +0.148 with the
  cloth against −0.146 without, so about 0.29 ms. That is three swapped HD drivers (c102 1 chain, c107 2 chains),
  stepped every drawn frame. The p95/p99 of the "on" window are lower with cloth than the "off" window, so the cloth
  adds no spikes.
- **The ragdolls' own physics is the same with cloth on or off** (0.438 / 0.341 vs 0.438 / 0.349 falling / lying):
  the cloth driver isn't counted there, and its bodies don't change. Three bodies falling read 0.388-0.438 ms. I did not
  measure three bodies on build 282: its cost self-test KO'd only Yuna with this party.
- **Render thread and GPU are flat** within ±0.25 ms, and both directions appear in each pair.
- The skull rule only removes bodies (c107 13 → 12, c102 13 → 11), so it can only make physics cheaper.


## Pictures (all under `.scratch/hd-rikku-ragdoll/clips/`, never in git)

Each folder: 42 PNGs (`01-05 face-b1-alive`, `06-11 census-b1` 0/0.5/1/1.5/2 s + rest, `12-14 face-b1-ko`, then the
same for battler 5 Lulu (15-28) and battler 6 Rikku (29-42)), plus `clip/census-b1|b5|b6/NNNN.jpg` 60 fps fall clips
(raw read-back, stored upside down) with `clip/frames.csv`.

- `before-calm/` — build 282, ×1, Calm Lands: Yuna (c102), Lulu (c006, standard), Rikku (c107)
- `before-calm2/` — build 282, ×2
- `before-x2/` — build 282, FFX-2 outfits (`--x2-rikku --x2-yuna`): Yuna x2_c201, Rikku x2_c202 (x-boss)
- `after-calm/` — lane, ×1
- `after-calm2/` — lane, ×2
- `after-x2/` — lane, FFX-2 outfits
- b6 clip frames: after-calm 246, after-calm2 156, after-x2 300, before-calm 212, before-calm2 147, before-x2 300.

What I saw: before, c107's strips stand as a rigid V off her back at rest and in every clip frame; after, they trail
during the fall and lie curled on the grass at rest (`after-calm/39-census-b6-rest.png`; ×2 `after-calm2/37-census-b6-rest.png`, she rests before 1.5 s there). x2_c202's
scarf tails: before standing up, after flat on the ground. Faces: Yuna's HD face and hair stay on the skull through
the fall and at rest (12-14); Lulu (standard) unchanged.

## Decisions and notes

- One rule from the rig view's `Head`, not per-model bone lists; classic views name no Head, so standard plans can't
  change.
- Ragdoll cloth is a separate driver built lazily on the first ragdolled frame (no cost for models that never fall),
  not a mode of the standing driver, to keep B585's `ClothChains.cs` edits small (two hunks).
- `RetargetRigView.RegisterChain` overwrites by name, so the two drivers registering the same chain names is harmless.
- Rikku's KO face close-ups (40-42) show her boot/the sky: she lands face down (face direction y −0.91) and the
  self-test's close-up camera aims at the face from its front. Not the fix; her evidence is the census rest picture,
  the clip frames and the FFX-2 close-ups.
- Floor jitter of resting strips against the walk floor is left to B585 (wedding-train-floor).
- The strip test measures rest after 3.5 s of simulated time (cloth sleeps by then on a resting body).
- The cost self-test used to KO battlers 0, 1 and 4 only, so with Rikku/Lulu in front it measured Yuna alone (and
  failed "1 bodies lay"); 8fc90bf85 KOs the drawn front line. The first cost pair below predates that and is a
  Yuna-only comparison.
- `xleft.sh sync` labels the player with the worktree HEAD; cosmetic.
- Merged ffxu-dev (35 commits, B585 included) after the last player run. B585 adds a drawing "lift" to every
  `ClothChainDriver`. Its registry (`LiftedDrivers`, `UnliftAll` first in each world frame) is static, and `Reset`
  unlifts, so the ragdoll driver is covered with no change. A driver dropped on get-up is still unlifted the next
  frame. The merge needed no hand edits.
- Run folders cleaned on both boxes (hd-rikku-ragdoll 5.0G x-left / 568M x-boss, hd-rikku-ragdoll-before 1.4G /
  564M).
