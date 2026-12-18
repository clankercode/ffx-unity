ready 843de1b00

# B551 hd-tidus-shirt-back

The owner's clipping at the back of Tidus's shirt does not reproduce on current ffxu-dev in the rooms a developer
save reaches. The lane adds the missing-collider rule it asked for (a box for every non-limb bone that carries
cloth), with fail-first tests and a real-model census. The rule makes no visible difference in the live pictures at
x1 or x2, and a crease in the hood at x2 stays in both modes.

## What was run

- Player 65902aba8 (this lane on ffxu-dev e9f96b486, B534 included), x-left, headless, Remastered, HD field models on.
- No developer save reaches bjyt12. Rooms used: bsil00 (`--devsave=7`, Tidus alone, x1 and x2, from behind and from
  the side) and kino07 (`--devsave=44`, the full party).
- Four cloth modes per shot, taken one after another in the same room:
  - `game`: the game's own cloth;
  - `before`: FFXU's C# cloth off (the hood is skinned to the bone);
  - `nobox`: C# cloth on, this lane's boxes off. This is ffxu-dev's behaviour;
  - `after`: C# cloth on, boxes on (the lane).

## What the pictures show

**x1, from behind (bsil00).** In every frame looked at (aligned pairs at nobox frames 26, 42, 72, 82, 104, 110, 178)
the hood lies as a pale flap on the upper back, with no sinking into the back and no dark patch, in `nobox` and in
`after` alike. A scan of 165 frames, matched by leg pose, gave 148 pairs above 0.90 correlation; the median share of
the back crop that differs by more than 48/255 between `nobox` and `after` is 0.62 % (8.42 % above 16/255), which is
pose noise. The game's own clip cannot be matched to the others (0 of 165 frames above 0.90), so it is not compared.

**x1, from the side (bsil00).** Six leg-matched pairs (correlation 0.91 to 0.97): the hood lies the same way in
`nobox` and `after`, no sinking and no dark patch. The two side clips are not pixel-comparable: the character sits
differently in frame in each mode, so a fixed box catches different background (the residual in the hood box is
6 to 20 % of pixels above 48/255 after the best local shift). The sheet is the evidence here, not a number.

**x2, from behind (bsil00).** A crease or notch shows in a few frames in both modes: a dark vertical crease in the
middle of the hood in `nobox` frame 50, a dark notch at the hood's top centre in `after` frame 86, a small dark hole
centre-left in `after` frame 98. Frames 70, 164 and 166 are clean in both. The boxes do not remove it.
With the C# cloth off (`before`), seven x2 frames (40 to 98) show the skinned hood as a smooth pale pillow with no
crease, so the x2 crease comes from the C# cloth, not from the HD mesh's skinning.

**The party (kino07, x1).** Tidus, Yuna, Lulu, Auron and Kimahri from behind and from the side, `nobox` against
`after`: no visible change in any cloth. Yuna's two shots are in different poses and are not comparable. In the
other four the difference picture is the character's outline (hair, arms, hems), which is the idle sway between two
shots. Lulu's skirt width is the same within 1 px at every row from y=380 to y=700 (117 to 359 px wide).

| Model | Crop, from behind | over 16/255 | over 48/255 | From the side, over 48/255 |
|---|---|---|---|---|
| c101 Tidus | 280x660 | 4.45 % | 1.41 % | 0.29 % |
| c102 Yuna | 380x660 | 20.82 % (pose) | 8.52 % (pose) | 11.28 % (pose) |
| c106 Lulu | 380x660 | 4.11 % | 1.08 % | 0.67 % |
| c103 Auron | 370x640 | 2.22 % | 0.13 % | 0.04 % |
| c108 Kimahri | 540x680 | 0.34 % | 0.04 % | 0.03 % |

## Cause

The brief's first guess (a cloth piece with no body collider behind it) is a real gap in the code: before this lane
a bone that is not limb-shaped had no collider at all, and the cloth could sink into it. On current ffxu-dev the
symptom is already gone in the room tested, in `nobox` as well, so this lane's boxes are not what removed it. An
earlier build of this lane, before the B534 merge, showed a crumple at x1 frame 110; I cannot say which change
removed it. The x2 crease is a C# cloth fold and is not fixed here.

## What the lane changes

- `ClothFallback.cs`, `ClothFallbackJob.cs`: a bone with at least 24 body vertices of its own gets a collider. A limb
  keeps its capsule. Any other bone (Tidus's chest under the hood and collar, a pelvis, a head) takes a box fitted
  to its vertices along their three principal axes, between their 2nd and 98th percentiles.
- Per surface: a free slot of the bind pose that lies inside a box leaves through the face it is nearest to, and
  that face comes in to 0.95 of the slot's distance from the centre. A collider that would shrink below a fifth is
  dropped for that part.
- `HighDetailClothRetarget.cs`: `CensusBody`, which reads a model's vertices and weights and marks which are body,
  for the census test. It builds nothing at run time.
- `HdSleevesSelfTest.cs`: a `nobox` mode (`ClothFallback.BoxesEnabled` off) and `--sleeves-cost-nobox`.
- `PartyPickerStage.cs`: takes the capsules out of the new collider list; the stage's chains keep out of capsules
  only, as before.
- `docs/cloth.md`: the rule.

## Tests

Four new tests in `ClothFallbackTests` (42 in the class, +299 lines):

- `ASlabBoneGetsABoxThatKeepsTheClothOutOfIt`
- `ASheetModelledAWhiskerOutsideASlabFaceIsNotPushedOffIt`
- `ABoxTheBindPoseSitsInsideShrinksForThatSurface`
- `EveryClothBoneWithBodyVertsHasACollider`

Fail-first evidence:

- With the box rule reverted (`test-mutation-2.log`): 37 tests, 35 passed, 2 failed, the slab test ("the slab gets a
  box") and the census test ("every bone that carries cloth and has body vertices has a collider").
- The first such run (`test-mutation.log`) failed the slab test for the wrong reason (invalid geometry); it is not
  evidence.
- While the margin and shrink rules were being written, `test-margin-1.log` to `test-margin-4.log` failed the
  margin test and the shrink test; `test-margin-5.log` passes (38 tests, 36 passed, 0 failed, 2 skipped).

Real-model census (`FFXU_HD_CENSUS_DIR`, the landed hd-sleeves cache), all eight HD party models:
178 cloth-carrying bones with body vertices, 146 on a capsule, 32 on a box, 0 without, 2 dropped for their part.
Boxes per model: c101 5, c102 13, c103 8, c104 14, c105 5, c106 15, c107 11, c108 12.
Box rule: 1488 box-and-part pairs, 0 free slots of a bind pose inside the box they collide with.
Dropped: c005 m0p4 bone 35 (140 free slots), c008 m0p9 bone 70 (12 free slots).

## Gates on the merged tree (843de1b00, ffxu-dev 7397cccfe merged)

- `tools/unity.sh check`: FFXU compile ok.
- `python3 -I tools/check-test-filter.py`: ok, `ClothFallbackTests` is the one class with added lines and the filter
  selects it.
- Filtered EditMode (`Cloth|HdFaces|HdSleeves|ModelDetail|Hair|LookSwitch|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`):
  357 total, 350 passed, 5 failed, 2 skipped. `ClothFallbackTests` 42 of 42.
  The 5 failures are the same five cache-dependent census tests that failed before the merge (missing `x2_c001.glb`
  in the census directory, a rig-map format the build does not read, three garment-hang checks). They do not touch
  this lane's files.

## Live runs on x-left

- Party pictures: `ffx selftest: PASS` (all five wanted members on screen).
- Cost: `ffx selftest: PASS (cost measured)`.
- Accuracy: FAIL, as it does without this lane (recorded earlier in the lane): "the C# cloth is nearer the game's
  cloth than the bind pose" fails at x1 (mean 0.38 vs 0.37), x2 (0.33 vs 0.32) and x4 (0.30 vs 0.30).

Cost, kino07, Third camera, 5 party members, 13 C# surfaces, 642 free slots, 1861x1024 Vulkan, exclusive run.
Main-thread work is work minus waits.

| Phase | Main work mean / p95 (ms) | Render mean / p95 (ms) | GPU mean / p95 (ms) | Cloth tick mean / p95 (ms) |
|---|---|---|---|---|
| cloth off, 1st | 4.306 / 7.612 | 1.272 / 1.855 | 3.991 / 5.241 | 0.106 / 0.606 |
| boxes on, 1st | 4.701 / 7.893 | 1.244 / 1.819 | 4.184 / 5.254 | 0.437 / 0.742 |
| boxes off, 1st | 4.589 / 7.718 | 1.257 / 1.836 | 4.140 / 5.255 | 0.430 / 0.737 |
| cloth off, 2nd | 4.228 / 7.565 | 1.232 / 1.831 | 3.921 / 5.235 | 0.104 / 0.606 |
| boxes on, 2nd | 4.618 / 7.653 | 1.267 / 1.831 | 4.150 / 5.253 | 0.433 / 0.729 |
| boxes off, 2nd | 4.598 / 7.736 | 1.257 / 1.845 | 4.138 / 5.257 | 0.430 / 0.732 |

Boxes on against boxes off: main work +0.112 ms and +0.020 ms, GPU +0.044 ms and +0.012 ms, cloth tick +0.007 ms
and +0.003 ms, 0 B GC. That is inside the noise of the two repeats.

## Sweep

`tools/xleft.sh --host x-left sweep 7 15 27` (the first attempt, run on this machine, refused to start the player):
3 of 3 PASS. Means 9.261 (save 7), 6.891 (save 15), 6.681 (save 27) on 0 to 255; 3 exact map/update matches;
3 of 3 within 12/255.

## Pictures

All in `.scratch/hd-tidus-shirt-back/sheets/` of this worktree. Raw clips and stills are in `.scratch/xleft/`
(`pics-final-x1`, `pics-final-side`, `pics-final-x2`, `pics-final-party`).

- `final-x1-f110.png`, `final-x1-f178.png`, `final-x1-f042.png`: four modes side by side, x1, from behind. The hood
  is a pale flap on the upper back in all four; no dark patch.
- `final-x1-hood-aligned-a.png`, `final-x1-hood-aligned-b.png`: `nobox` against `after` at leg-matched frames, hood
  close-up, x1. The two columns look the same.
- `final-x2-hood-aligned.png`: the same at x2. The crease in `nobox` frame 50 and the notches in `after` frames 86
  and 98 are the dark marks in the middle of the hood.
- `final-x2-before-hood.png`: the hood at x2 with the C# cloth off, seven frames. Smooth, no crease.
- `final-side-aligned.png`: six leg-matched pairs from the side, `nobox` left, `after` right. The hood lies on the
  upper back the same way in both.
- `final-side-peek-f100.png`: the four modes at side frame 100 (not aligned), for orientation.
- `final-party-stills.png`: the five party members from behind, `nobox` left, `after` right.
- `final-party-turn180-crops.png`, `final-party-turn90-crops.png`: each member's back cropped, `nobox`, `after` and
  a 4x difference picture.
- `final-party-walk-f100.png`: walk frame 100 of each member in both modes (not aligned).

## Known limits

- bjyt12 was not reached. The owner's room is untested.
- The x2 crease in the C# cloth hood is not fixed and its cause is not established.
- Two parts have their box dropped: c005 m0p4 bone 35 and c008 m0p9 bone 70.
- The party-picker stage still uses capsules only.
- The live build predates the B541 merge; B541 touches no cloth file.
- Self-test clip frames come out vertically flipped on both boxes (stills do not); the sheets flip them back.
- The hood-area count by a fixed box is noisy (the body leaves the box in 110 to 142 of 330 frames) and is not used
  as evidence.
- `tools/unity.sh check` falls back to the Unity editor when there is no project-file stamp.

## For the lead

The brief says to stop if the symptom no longer happens. It no longer happens on ffxu-dev in the room tested. What
this lane adds is the guarantee (no cloth-carrying bone without a collider, no bind-pose slot inside its box) with
tests and a census; the pictures do not show it changing anything. Land it for the guarantee or drop it; the x2
crease is a separate follow-up. Run folders on x-left and x-boss are cleaned.
