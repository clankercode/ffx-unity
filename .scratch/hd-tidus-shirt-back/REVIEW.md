land with follow-ups
reviewed head ef312d3b1

# B551 hd-tidus-shirt-back — review

Merged ffxu-dev (306820e7b) into the lane first (merge ef312d3b1, clean, no
conflicts) and reviewed that tree. The lane adds a box collider for every
non-tube bone with >=24 body verts, per-surface shrink, and a census test.
No code fix was needed; the only commit from this review is this file.

## Findings

### The rule — correct, cheap, safe (no fix needed)

- **Box fit (FitBox, Jacobi).** I replicated the Jacobi eigensolver
  numerically over 300 random rotated clouds: worst off-diagonal after the
  sweeps 9.6e-13, worst non-orthonormality 3.6e-16, worst eigen-residual
  1.4e-12 (covariance scale ~1e3). Degenerate cases behave: all-zero and
  collinear covariances give zero extents on the flat axes -> `h > 1e-3f`
  fails -> null (no box), matching the doc claim; equal eigenvalues (sphere)
  keep the identity axes (a valid, if arbitrary, frame — any orthonormal
  frame gives a box around a sphere); NaN covariance yields NaN extents ->
  rejected by the same `!(h > 1e-3f) || !IsFinite` guard. Axis sign flips are
  irrelevant (percentiles + half extents are sign-symmetric). `eig` columns
  stay orthonormal because Jacobi rotations are orthogonal by construction.
  Stable for few verts (min 24 by the caller), flat sheets and collinear
  points (null), equal eigenvalues (identity frame). No NaN, no zero-size
  box can reach the job: a kept box has every half extent > 1e-3 (fit) and
  >= 1/5 of that (shrink, below).
- **Shrink (SurfaceBoxes).** Order-independent by construction and in fuzz:
  each face's final position is 0.95*min|slot coord on that side| - margin
  (or the fitted face), the minimum over slots, computed over up to 8 passes.
  I fuzzed a replica over 10,000 random cases (slots inside the box, near
  centre, opposite sides): 0 order differences, 0 cases with a free slot
  left inside a kept box+margin. Opposing slots can shrink a box until the
  1/5 floor or a face crosses the centre (`f <= 0` -> drop); both are
  handled — the box is dropped for that part rather than kept degenerate.
  The 1/5 floor mirrors SurfaceRadii's capsule rule, which is the right
  precedent: a box shrunk below a fifth on any axis is mostly guessed, and
  the capsule twin drops it the same way. Two slots on opposite sides at
  0.2 of the half extent each would leave a fifth-size box — kept, not
  dropped; defensible, since both faces then sit just inside their slots.
- **Push into body / through a limb.** A box can only push a slot out
  through its nearest face, and the shrink guarantees no bind-pose free
  slot starts inside box+margin, so the first step cannot shove modelled
  cloth. Boxes run before capsules in both Collide twins (managed
  ClothFallback.Collide, job ClothFallbackJob.Collide), and both call
  Collide last in the step (BodyLast / "the body wins last"), so a capsule
  can still push a slot back into an overlapping box in the same pass —
  but that is the pre-existing capsule-vs-capsule behaviour too, the box
  pass next substep/frame re-ejects it, and the slab test walks 240 frames
  against box+capsule with 0 slots inside. No regression risk beyond what
  capsules already had.
- **The 2 dropped parts** (c005 m0p4 bone 35, 140 free slots; c008 m0p9
  bone 70, 12 free slots): dropping is right. Their bind poses sit inside
  the fitted box deep enough that any kept face would have to cross the
  centre or shrink an axis under a fifth — i.e. the part is modelled
  *inside* the body bone's volume, so a smaller box would either push the
  cloth off the body it was modelled against (this lane's whisker test is
  exactly that failure) or be a sliver that collides with nothing useful.
  Dropping restores pre-B551 behaviour for those two parts only; the other
  parts on the same bones keep their box. Confirmed by re-running the
  census (same two lines here).
- **Rebuilds / stale boxes.** Boxes are per-surface state rebuilt whenever
  Prepare rebuilds: mesh change (ReferenceEquals on Source), Broken, or
  BoxesEnabled flip (the nobox guard) all fall through to BodyOf+Allocate,
  which also Releases the job memory (Boxes range given back). Outfit swap,
  x1/x2 switch and F7 all swap the mesh/renderer, and ClothView
  ResetBindings nulls Fallback on re-rent, so a fresh State (Boxes empty,
  BoxesOn=true default) is built. Room change re-rents instances the same
  way. No stale box can survive: a State whose mesh changed never reaches
  the fast path. The Bodies cache is keyed (mesh, clothMask, withParts)
  and Prune() drops dead meshes — unchanged by this lane.
- **Allocation / Burst safety.** No per-update allocation in the new code:
  PlaceBoxes writes into preallocated State arrays; the job places boxes
  into preallocated arena arrays (BoxWc/Wu/Wv/Ww/Wh) grown only in
  FitArenas at build; dispose paths free every new arena (ClearCaches) and
  give ranges back (Release). The job reads only NativeArrays, no managed
  access. `BoxesEnabled` is a plain bool read on the main thread at
  Prepare time. The zero-alloc test (FortySurfacesStepCheaply) and the
  Burst-vs-managed agreement test both pass in my run.
- **PartyPickerStage.** Deliberate and safe: it takes `.Capsules` only.
  The stage's chains collide via BodyCapsule (capsule-only struct, sphere
  reach test in ResolveBodyCapsules) — adding boxes would need a new
  collision path in the chain driver, which is out of this lane's scope
  (docs/cloth.md "Menus: one figure path" says the picker shares the
  field's chain driver, but the cloth *surface* fallback is a different
  system; the picker figures hang at idle in a menu, boxes would do
  nothing visible). Keeping capsules-only preserves the exact pre-B551
  picker behaviour. Follow-up noted below, not a blocker.

### The x2 crease — not fixed here (pre-existing solver behaviour)

`final-x2-hood-aligned.png` (nobox left, after right, leg-matched):
nobox f50 shows a dark vertical crease in the middle of the hood; after
f86 a dark notch at the hood's top centre; after f98 a small dark hole
centre-left; nobox f70/f164/f166 and their after twins are clean smooth
hoods. So the crease appears in both modes at different frames — it is not
the box rule (after is no worse). `final-x2-before-hood.png` (C# cloth
off, hood skinned): seven frames f40-f98, the hood is a smooth pale
pillow in every frame, no crease — the crease is in the C# cloth
simulation, not the HD skinning.

Cause within the solver (ClothFallbackJob.Integrate + twin): at x2 the
game clock hands the cloth ~2x the game-dt per drawn frame, capped at
MaxStepSeconds (8 x 1/60). Substeps(dt) therefore runs up to 8 substeps of
1/60 at x2 where x1 runs 1-2, and each substep re-derives velocity from
the constraint projection, V = (P-X)/h (the "body wins last" comment
flags this same push-speed debt). More substeps per drawn frame means
more projection/velocity round-trips per game second, and a hood slot
pressed against the chest box/capsule can fold along a seam instead of
settling — a fold is exactly a dark crease in the sheet. I did not fix
it: the mechanism touches the shared solver (substep count, velocity
derivation, or compress stiffness), needs a red test that reproduces a
fold at x2 without breaking x1/x4 agreement (FrameRateAndGameSpeedAgree)
and the accuracy numbers, and a blind change here risks the whole cloth
surface for one hood. Follow-up lane, sketched below.

### Pictures (all in sheets/)

- `final-x1-f110.png`: Tidus from behind mid-walk, four modes (game,
  nobox, after, before). The pale hood lies flat on the upper back in all
  four; no sinking, no dark patch at the shirt back in any mode.
- `final-x1-hood-aligned-a.png`: six leg-matched nobox/after hood
  close-ups at x1. Hood shape, strap crossing and back opening are the
  same in both columns; after never looks worse.
- `final-side-aligned.png`: six leg-matched pairs from the side at x1.
  The hood profile against the back is the same in nobox and after in
  every pair.
- `final-party-turn180-crops.png`: five party members from behind,
  nobox | after | 4x difference. Tidus, Lulu, Auron, Kimahri difference
  frames are the outline only (idle sway between shots); Yuna's pair is
  two different poses (not comparable, as the report says). No cloth
  piece reads worse in after.

Confirmed: after never looks worse than nobox in any sheet.

## Fixes

None. No code fix was required; this review commit is the only change.

## Checks

- `tools/unity.sh check`: FFXU compile ok (review-check.log).
- `python3 -I tools/check-test-filter.py --base ffxu-dev <filter>`: ok —
  selects ClothFallbackTests, the one class with added lines.
  Filter (in .scratch/hd-tidus-shirt-back/filter.txt):
  `Cloth|HdFaces|HdSleeves|ModelDetail|Hair|LookSwitch|PartyPicker|WalkModel|Costume|X2|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
- Lane EditMode, that filter: 447 total, 417 passed, 0 failed, 30 skipped.
  All 4 new tests pass (3 Passed, census Skipped without the env var).
- ffxu-dev scratch checkout (detached worktree at 306820e7b, removed
  after), same filter: 443 total, 414 passed, 0 failed, 29 skipped.
  Delta is exactly the lane's 4 new tests. No failure unique to either side.
- Census-gated run with FFXU_HD_CENSUS_DIR set to the landed hd-sleeves
  cache, filter `ClothChainCensusTests|ClothGarmentTests|ModelDetailCensusTests|EveryClothBoneWithBodyVertsHasACollider`:
  - Lane (ef312d3b1): 20 total, 15 passed, 5 failed, 0 skipped.
    EveryClothBoneWithBodyVertsHasACollider Passed; output reproduces
    the report: 178 cloth-carrying bones with body verts, 146 capsule,
    32 box, 0 without, 2 dropped (c005 m0p4 bone 35, c008 m0p9 bone 70).
  - ffxu-dev scratch (306820e7b): 19 total, 14 passed, same 5 failed,
    0 skipped (the census test does not exist there).
  The 5 failures are identical on both sides, word for word:
  ClothChainCensusTests.OutfitChainsKeepTheCrownTheLegsAndTheirSideCensus
  (missing x2_c001.glb in the census dir),
  ClothGarmentTests.NonHairModelGarmentRunsOffTheMainThreadAndMatchesSync
  (c008 garment hang must run on a worker),
  ClothGarmentTests.NothingToChangeModelsCacheNoOpAndSkipSubsequentPasses
  (c005 no-change cached),
  ClothGarmentTests.PartyModelsHangFromTheirPinsCensus (c001 rig map),
  ModelDetailCensusTests.EverySwappedPairProducesAValidRigMap
  (format 2, this build reads 3).
  All five are cache/rig-map environment failures, none touches a file
  this lane changed. Pre-existing, proven.
- Mutation claim checked: test-mutation-2.log's results XML
  (.scratch/unity-EditMode.AzzOwL9o.xml) shows 37 total, 35 passed,
  2 failed — ASlabBoneGetsABoxThatKeepsTheClothOutOfIt ("the slab gets a
  box": expected 1, was 0) and EveryClothBoneWithBodyVertsHasACollider
  ("every bone... has a collider": expected 0 missing, was 32). Exactly
  the two the report names; the other two new tests (whisker, shrink)
  pass with the box rule reverted, as expected — they test SurfaceBoxes,
  which still exists without the fit rule. Claim holds.
- Tests call the real code: FitBody and SurfaceBoxes are invoked
  directly; the slab/whisker tests then step the real Rig/Step path
  (managed twin) and TheBurstStepMatchesTheManagedStep covers the job
  twin with a turned box. No copies.
- No live run from this review: no code changed, and the lane's live
  evidence (x1/x2/party sheets, cost table, sweep 7 15 27) stands on the
  merged tree minus the doc-only save-in-cutscene merge, which touches
  no cloth file.
- Privacy/diff hygiene: no picture/mesh/dump in
  `git diff --name-only ffxu-dev...HEAD`.

## Implementer quality (MiniMax-M4)

Strong lane. The honest negative result (symptom gone on ffxu-dev,
pictures show no visible change) is reported plainly instead of dressed
up, and the guarantee is then proven the right way: fail-first tests
(real mutation evidence, with the one wrong-reason run explicitly
discarded in the report), a real-model census over all 16 party models
with counts that reproduce exactly, and matched-frame picture pairs
with a stated matching method. Cost is measured both ways with repeats
and reported as noise rather than a win. The two dropped parts are
named with slot counts. Weak spots are minor: the x2 crease is left
with no hypothesis (this review supplies one), and the accuracy
self-test FAIL is recorded without noting it also fails on ffxu-dev
(it does — same corners, pre-existing). The merge discipline (keeping
both sides through B534 and the later merges) is clean.

## Follow-ups

1. **x2 hood crease (C# cloth fold at speed).** Mechanism hypothesis
   above: at x2, up to 8 substeps/frame each re-derive velocity from the
   constraint projection (V=(P-X)/h), and a slot pressed to the chest
   collider folds instead of settling. Candidates, in order: (a) cap
   substeps by game-dt the way ClockStep already caps the step (fewer,
   larger substeps at x2/x4 — but that changes x1/x4 agreement, needs
   FrameRateAndGameSpeedAgree to stay green); (b) keep the pre-collide
   velocity through the final Collide instead of re-deriving it (the
   B534 review already flagged "the speed its push gives (depth/h) is a
   follow-up"); (c) compress-stiffness tweak for the hood's part params.
   Needs a red test: a sheet pressed to a box at dt=2/60 folding, then
   fixed. Live check: devsave 7, --sleeves-speed=2, hood frames.
2. **Party picker boxes.** PartyPickerStage keeps capsules only by
   design today (safe, pre-B551 behaviour). If menu figures ever get
   cloth-surface fallback, boxes should come with it; until then the
   capsules-only comment is the record.
3. **Accuracy self-test FAIL** (HdSleeves, x1/x2/x4): pre-existing on
   ffxu-dev, unrelated to this lane; worth its own look since it fails
   at every speed by ~0.01.
4. **bjyt12** remains untested (no developer save reaches it) — owner
   check below is the real test of the original report.

## Owner check

In a build with this lane: go to bjyt12 (Ruins · Fayth) with Remastered
look and high-detail models on, camera Free or Third, and walk in a loop
so Tidus's back is to the camera, at x1 and at x2. The original report
was clipping at the back of his shirt mid-walk: check the hood/collar
area and the shirt hem against his back, especially when he turns. Also
worth a glance in any room with the full party: no cloth piece (Lulu's
skirt, Auron's coat back, Yuna's sash) should sit noticeably further off
its body than before, and at x2 the hood may still crease occasionally
(that is the follow-up above, present with the boxes off too).

## New stills

None from this review — no code changed and no live run was needed.
The lane's sheets stand: sheets/final-x1-f110.png,
sheets/final-x1-hood-aligned-a.png, sheets/final-side-aligned.png,
sheets/final-party-turn180-crops.png, sheets/final-x2-hood-aligned.png,
sheets/final-x2-before-hood.png (all under
.scratch/hd-tidus-shirt-back/sheets/).
