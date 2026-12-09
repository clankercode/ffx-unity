review anim-b90-onto-layer: land with follow-ups
2a3e5b54

# Review of B176 anim-b90-onto-layer (animation lane 6), Opus high

Reviewed head `2a3e5b54` (REPORT.md only); code at `a1764402` (lane work merged with ffxu-dev `13bc9804`).
Paths below are under `unity/FFXUnity/Assets/FFXU/`.

## Verdict

Land. I found no bug and made no fixes, so there are no fix commits and no fixed-build picture. Yuna's jaw, the one
gap the lane left open, is now measured live and passes (check 7).

## Checks

1. **Classic and setting-off do not change: confirmed from the diff.**
   - The only branch removed from `ComputeLocalsJob` (`Runtime/PoseJobs.cs`) was `if (desc.HasRetargetOffset != 0)`.
     Only swapped bones set it. Every other bone runs the same math as before.
   - `NativeBoneDesc` lost two fields, which only shrinks it.
   - `RunRetarget` (`PoseJobs.cs:722-723`) now copies `ShrinkHidden` and `HasFollowers` from the rig.
   - No new per-frame allocation on the classic path. The one new per-frame read is the `highDetail` bool
     (`StateView3D.cs:1796`).
   - The classic `BoneDriver` (`new BoneDriver(n.Instance!)`) keeps the same tables. It no longer runs the
     `HasOffset` checks in Play, Locals or Describe.
2. **One path, not two: confirmed.**
   - `grep RetargetOffset Runtime/` finds nothing. Apart from `TickRigid` and the reserve-portrait `Play`, no managed
     `Tick` poses a swapped actor's bones. Only `_poseBatch.Enqueue(..., Retarget != null && (RetargetAlways ||
     !Classic))` poses them (`StateView3D.cs:1809-1810`).
   - F7 (code reading): `VisualModelOf` goes through `ModelDetailSettings.ResolveModel`. In Classic the PoolKey
     becomes the game model, so the node is re-rented with a plain `BoneDriver` and no `Retarget`. F7 back re-rents
     the c10x node, and `BuildModelRetarget` runs in `Attach`.
   - Room change: `Pool()` calls `Bones.Invalidate()` (`StateView3D.cs:2355`), which also clears the retarget decode.
   - I did not run F7 live. The lane's sweep was 3/3 and the code path is the same rent/attach that B67/B75 already
     cover.
3. **B158's fixes are kept: confirmed by the census.** `tools/unity.sh test EditMode` with `FFXU_HD_CENSUS_DIR` on a
   fresh import of c001-c008 and c101-c108 passes 3/3, with counts identical to the lane's report:
   - c008→c108: exact 129, chain 11, fingers 40; jaw H[99]←L[91] in head-local space, so Seymour's 10.55° tilt holds.
   - c004: eyeFix 2.
   - cloth surfaces/displacements: 4/0, 11/0, 5/0, 14/0, 2/3, 7/1, 10/1, 5/0.
   - rigMap bones 24 (23 for c103), matcher-only 22, sockets 14.
   - `ModelRetarget.TryMapJaw` (`Look/ModelDetail/ModelRetarget.cs:531-640`) still releases the stale dummy jaws on
     c103/c104/c106/c108.
   - The finger guards are still in place (`SetOffsetIfNeeded`, `ModelRetarget.cs:799`).
   - The cloth transfer is unchanged: `ClothView.TickSwappedActor` (`Effects/ClothView.cs:356`) reads only the low
     bones.
4. **The follower pass (`Runtime/Animation/RetargetJob.cs:198-241`) is correct.**
   - It runs after the main loop and before B173's `OverrideOffset` pass (`:245`), so an override still blends over
     the follower's pose.
   - It is gated by `task.HasFollowers != 0`, so it costs nothing on rigs with no followers.
   - `BindUnmappedHelpers` (`RetargetRig.cs:396-451`) marks a bone as cloth when the bone or any of its ancestors is
     in the cloth set, and never binds a cloth bone. It binds only detached roots that have no mapped ancestor or
     descendant, so a bone the cloth sim drives is never moved.
   - The `else if (b.Slot < 0 && b.Parent >= 0)` branch only refreshes the globals of unmapped bones under a moved
     follower. It never touches mapped bones or Output.
5. **The ×4 jaw correlation drop: the lane's explanation is right.** `HdFacesSelfTest.SampleActors` reads the low
   jaw from the unblended `snap.Current` via `StateView3D.GameBone(a, …)` (`SelfTests/HdFacesSelfTest.cs:348-351`).
   It reads the high jaw from `tr.JawTransform.localRotation`, which `RetargetJob` blends at the drawn moment
   (`Alpha`). It samples once per update (`tr.LastUpdate`). At ×4 one update spans several game ticks, so the two
   series are out of phase by part of an update and r drops, while the peaks match (3.59/3.56°, 5.11/4.48°). This is
   a limit of the measurement, not a jaw bug.
6. **The `HdFacesSelfTest` undrawn skip (`HdFacesSelfTest.cs:324` and `:346`) hides no real failure.**
   - When an actor is not drawn, `StateView3D` sets its root inactive and skips its pose (`StateView3D.cs:1719`,
     `:1762` `if (!active || n.Instance == null) … continue`). Its high jaw keeps a stale pose while the low game
     bones go on moving, so comparing them can only produce a false failure (the swin02 case).
   - The skip on an inactive `JawTransform` covers the same case.
   - A drawn actor whose jaw fails is still sampled and still fails.
7. **Yuna's jaw is measured live and passes.** Developer save 30 (luca01), x-boss, setting on, `--hd-faces-tap=1.0`,
   90 s: `actor c002->c102 slot=1 samples=1067 lowMax=6.95deg highMax=6.85deg r=0.985 cloth=11surf+0disp`, selftest
   PASS (`.scratch/xleft/20261209-170921-943895.log`).
   - The same run also passed Wakka (c005, r 0.966 and 0.970) and Lulu (c006, r 0.984); Kimahri (c004, eyeFix 2)
     was silent in this window.
   - Developer save 14 (ptkl14) had only a silent Tidus. Developer save 80 (mcfr11) had 5 silent party members,
     PASS.
   - The extra coverage runs then finished, all PASS with no one speaking: developer saves 71 (bvyt04, Tidus), 13
     (ptkl01, Tidus and Wakka) and 102 (hiku08, 4 party members). 6/6 hunt runs PASS, 0 failures.
   - Yuna's jaw element 64 matches c002.rig.json's `Jaw` bone and socket 13.
8. **Cost: no re-bench.**
   - Swapped actors get only the follower pass, and only on rigs that have followers. The binding search is O(n²)
     and runs once at build time.
   - Removing `RetargetOffset` takes work out of the classic path.
   - Nothing suggests real new work beyond the lane's +0.07 ms main / +0.06 ms GPU, so I did not bench again.
9. **The prompt's checks.**
   - `tools/unity.sh check`: compile ok.
   - `tools/unity.sh test EditMode "ModelDetail|ModelRetarget|Rig|Anim|Retarget|Pose|Cloth|ProceduralBlink"` with
     the census dir: 144 total, 143 passed, 0 failed, 1 skipped.
   - No fixes, so no sweep or fixed-build picture was needed. The live runs above PASS with 0 exception lines.

## Findings (no fixes needed)

- **(nit, behaviour change) Stand-in rigs now bind followers too.** `RetargetRig.Build` (`RetargetRig.cs:287, :308`)
  also calls `BindUnmappedHelpers` for the canonical stand-in rigs. It passes no cloth set, so on a stand-in a
  detached unmapped root now follows its nearest mapped bone instead of staying at its rest origin. That is the
  intended outcome, but the census and tests cover only the c00x→c10x pairs. If a stand-in had a cloth-driven root
  with no mapped relatives, it would now be moved. I found no such case, and the sweep is exact.
- **(nit) `ShrinkHidden` is now on for matched c10x rigs.** `RetargetJob.cs:154` shrinks a c10x bone to a point when
  its game element is hidden (a zero matrix). This matches the old pairwise path's behaviour, so it is not a
  regression. It is recorded here because earlier `RunRetarget` passed `rig.Identity`.
- **(test gap) The ×4 r threshold.** At ×4 the self-test's Pearson r can fall below 0.85 even with a correct jaw
  (check 5). Today it passes only because the lane ran ×4 by hand. See follow-up 1.

## Experimental?

My view for the owner: the setting **can drop "(experimental)"**.
- All 8 party models are posed by the animation layer, with the drawn-moment blend, sockets and cloth.
- Every live jaw sample on a developer save passes, now including Yuna's (r 0.985).
- Classic and setting-off are unchanged.

Two things are still worth one owner look in a build: Kimahri's eyes (c104 eye rest) in a close-up, and a ×4 cutscene
with speech. Battles still use the game models, as the B90 decision said.

## Follow-ups for lanes 9-10

1. `HdFacesSelfTest`: sample the low jaw blended at the same `Alpha` (between `Previous` and `Current`), or sample
   on drawn frames, so that r holds ≥ 0.9 at ×4.
2. A stand-in census, like `EverySwappedPairProducesAValidRigMap`: list every follower `BindUnmappedHelpers` binds on
   the canonical stand-in rigs, and pass the stand-in's cloth set when it has one.
3. Unify the cloth chains: c10x cloth still runs through `HighDetailClothRetarget` and `ClothView.TickSwappedActor`,
   outside the layer. Move it to the layer's cloth hook when lane 9/10 makes one.
4. Clear `RestRotationOverrides` (c104 Kimahri's eyes) from `BoneDriver` once the layer's rig carries rest overrides.
5. Live F7 round trip on a swapped actor in the release checks (Classic→Remastered→Classic with a jaw sample after
   each) so the re-rent path is guarded by a test, not by code reading.
