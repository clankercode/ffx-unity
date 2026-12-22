land with follow-ups

B594 wedding-train-fabric, lead review (2026-12-22 12:4x) of 2ca53bfc9 (code cc15c5691).

Checked:
- REPORT and the lane's Opus-high REVIEW ("fix first"). Every must- and should-fix is done in 0348a56eb and
  cc15c5691: the census now runs with FFXU_HD_CENSUS_DIR and passes, and leg depth fell for every model with seams
  (c121 0.536→0.205, x2_c201 0.279→0.115, x2_c001 0.150→0.137, c006 0.959→0.898). Seam velocity is kept only after
  physics, never on a cut, and clamped. Gaps come from the bind pose, a seam needs 3 or more shared vertices, and the
  cap applies after the sort. Ragdolls get no seams and no lean. The side ledge is measured from the best floor.
- Diff: ClothChains.cs. Damping ≥3× critical and pull ×0.6 apply to drapes only, with gravity and the outside push
  scaled by the same amount; ragdolls are exempt. Side samples ignore ledges above the floor. ClothFabric.cs
  allocates only in Create, and the tick allocates nothing (per the review). `--no-cloth-seams` restores the old
  drapes.
- Tests: Cloth|Wedding|Fabric 235/222/0/13 (tests-fix.xml); the fail-first run e29d94135 failed 4/4.
- Pictures: sbs-hiku19-x1-walk.jpg and an 8-frame sheet of sbs-hiku19-x1.mp4. Before, the panels fan out into a wide
  flat sheet, and after a stop they swing back. After, the train is one cloth trailing behind her and lies on the
  plating. The feathers stay still.
- Cost (x-boss, hidden, so no GPU number): cloth 0.120→0.121 ms; main minus waits 1.68/2.97→1.69/3.01 ms. Flat.

Follow-ups:
1. Sweep 7 15 27 not run: x-left is closed for the browser lane's runs. The lane runs it when x-left reopens, before
   its worktree is removed. A failure becomes a fix lane.
2. Tests that switch SideLedgeLimit, DrapePullScalesGravity and FabricAuthoredLean (review item 5).
3. The slow walk now takes 2.2 s to settle (was 0.6 s). The owner should judge whether it reads as syrupy (owner
   check).
4. B585 (a) deck bounce: a different cause, still [Ignore]d. B585 (e) is untouched.
5. Cost on x-left (GPU, exclusive) not measured.

---

Lane Opus-high review (all items fixed in 0348a56eb, cc15c5691):

fix first

B594 wedding-train-fabric review (Opus, high; read-only). Diff ffxu-dev...4eae7e0ae.

Verified: the fail-first run (`3TbHw9fm.xml`) failed 4/4 and the final run (`qXoihyC2.xml`) passed 266/253/0/13. The tick
allocates nothing. Knob restores are correct.

## Must-fix

1. **`ClothChainCensusTests` was skipped in every run of this lane.** All four of the lane's result XMLs show Skipped
   because `FFXU_HD_CENSUS_DIR` was not set. Pull ×0.6, damping ×3 and gravity ×0.6 now apply to every drape, and seams
   form on more than the train. Running seams.py on the census cache found seams in c121/c043 (train), in
   **x2_c001/x2_c201** (FFX-2 Yuna's panels 2-4, 2-5, 3-5) and in **c008/c108** (Cloth.0–Cloth.1, mirrored panels at
   x ±0.92, 38 shared vertices). The census guards exactly these (leg depth, flips);
   x2_c201 Cloth.2 already reaches into the shin. Fix: run
   `FFXU_HD_CENSUS_DIR=.scratch/landed/hd-census-cache/chr tools/unity.sh test EditMode ClothChainCensusTests`, compare it
   with ffxu-dev, and put the numbers in REPORT.

## Should-fix

2. **ClothFabric.cs:273, the velocity kick has no guard.** `Vel += move/dt` runs in all three solves, even on `cut`
   frames, and has no clamp. In the second and third solves the seam undoes position-only turns from `CollideSkin` and
   `RestOnFloor`, and those passes add no velocity. So each tick a seam pulling a pushed panel back toward the leg adds
   speed toward it. Fix: no kick on `cut`, clamp it, and make the post-skin
   and post-floor solves position-only.
3. **The seams now have the last word over the legs.** They run after `RestOnFloor`, and their re-projection keeps
   the floor but not the leg skin. The comment at ClothChains.cs:1256 says the floor rest "has the last word", which is
   no longer true. Covered by fix 1, and fix the comment.
4. **ClothFabric.cs:116-122 measures the seam gap on the live pose.** c121's panels hang from different parent bones,
   so `Gap` uses the live `ra`/`rb` at `Create`. `CreateForRagdoll` builds mid-fall,
   so if those parents are posed then, the rest gaps are wrong. Fix: compute both joints from bind (`driver.Descs`) up
   to a common ancestor.
5. **The new knobs have no tests.** `SideLedgeLimit`, `DrapePullScalesGravity` and `FabricAuthoredLean` say "off only
   in the test that shows the fault", but no test references them. Add red-then-green tests (the notched step, the rib
   flicker, the authored-lean tip lag) or drop that wording.
6. **ChainsShareSkin seam detection (ClothFabric.cs:98).** One vertex with ≥ 0.15 weight makes a seam: c008 gets
   Cloth.0 j3–Cloth.1 j1 from a single vertex. Require a few shared vertices. `MaxFabricSeams` truncates before the
   sort (line 113), so which seams survive depends on HashSet order. Cap after sorting.
7. **Docs and lane account say ragdolls are untouched (cloth.md, REPORT).** Only pull, damping and gravity skip
   `_ragdollStep`. Seams and the authored lean also run on ragdoll drivers (`CreateForRagdoll` → `Create` →
   `SetFabricSeams`; Tick does not check). Either say so or gate them.
8. **Side-ledge rule (ClothChains.cs:2113).** The limit is `under + r`, where `under` is the floor under the tip. If the
   tip falls in a walk-mesh crack running along the link, with floor below, the side samples that used to bridge the
   real floor are now refused. Base the limit on the best floor along the link instead of the tip point.

## Nits

- `externalAccel` is not scaled with the pull (a Game-mode impulse is now 1.67× stronger).
- `--no-cloth-seams` leaves `SideLedgeLimit` on, so the "before" picture is not fully before.
- `weight[]` and `FabricSeamCount` are unused.
- cloth.md "up to 7×" is 8.5× (+752 %). REPORT gives the tip lag in "m"; it is in units.
- Settling at the slow walk went from 0.58 s to 2.17 s. Ask the owner to check whether that reads as syrupy.

## Not checked

- What c008/c108 are, and whether their Cloth.0/1 rig-map chains are stepped while standing.
- Clips, pictures, cost numbers, damping stability on hitch frames, cloth cull interaction.
