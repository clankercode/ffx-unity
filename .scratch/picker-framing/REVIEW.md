land with follow-ups
reviewed head d4c5d6c7b

# B260 picker-framing: review (Opus, high)

Reviewed the lane from `bbc292c6a` (REPORT line 1) through my fix and the B258 merge.
The diff against `ffxu-dev` covers 4 files: `PartyPickerStage.cs`, `PartyPickerView.cs`,
`PartyPickerComposite.shader` and `PartyPickerTests.cs`.

## Verdict in short

- The goal holds at 4:3, 16:9 and 21:9, in both looks:
  - no held gear past the safe screen edge;
  - no member smaller than before;
  - middle members framed exactly as before (yaw 0, camShift 0).
- One real bug fixed: an outward-yaw fallback could turn an edge member away from the party.
- Steady-state CPU cost while the picker is open is unchanged. GPU while open is +0.15 ms (wider atlas cells).
- The side-on Tidus at 4:3/16:9 is a look the owner should judge (follow-up 1).

## 1. Is it the simplest fix that works?

I checked each part against the hard goals: no gear past the edge, no member shrunk, middle members unchanged.

- **Off-axis frustum (camShift) and the card shift (`PlaceOverflowQuad`)**: needed.
  - They move an edge member's framing without shrinking it or moving the middle members.
  - Auron (cell 6) needs only this, with no turn, even at 4:3.
- **StageAspect 1.24 vs CellAspect 0.78**: needed.
  - The wider stage gives the off-axis shift room to render gear outside the old cell width.
  - The strip page crops back to the cell aspect around `CellBodyU`.
  - Without it, the shifted gear would clip at the cell's own edge.
- **UV crop and shader centring**: follow from the stage aspect; checked in section 3.
- **Gear hull (26-DOP)**: a cheap, bounded stand-in for gear vertices. There are at most 26 points per piece.
  - It is read once per gear piece at staging (`GetVertices` into a static list).
  - Bounds corners alone over-estimate long diagonal blades (Tidus's sword) and would force bigger turns.
- **Inward yaw up to 72°**: needed at 4:3 for Tidus. I measured overflow beyond the clean shift in body half-heights:

  | 4:3 Tidus yaw | 0° | 30° | 48° | 60° | 66° | 72° | 78° | 84° |
  |---|---|---|---|---|---|---|---|---|
  | overflow | 1.02 | 0.99 | 0.75 | 0.48 | 0.31 | 0.13 | 0.07 | 0.105 |

  - Below ~30° the turn barely helps; the sword points along the view.
  - Even 72° leaves 0.13, which the card shift absorbs.
  - Turn picked: 16:9 66°, 21:9 60° (54° leaves 0.05).
  - The only alternative that meets the goals without a turn is shrinking Tidus, which the brief forbids.
  - Kept as is.
- **Idle-phase sampling (4 phases, only near an edge)**: kept. The sword swings through the idle cycle. One pose would
  let gear cross the edge mid-cycle. It runs only for members already near an edge, once per change.

## 2. Does a 72° turn look wrong?

- Pictures: `review/cmp-43-yaw.png` and `review/cmp-43-y60-72-84.png` (4:3 at 0/30/60/72/84°),
  `review/cmp-tidus-169-219.png` and `review/cmp-final.png` (before / lane after / review, all aspects and both looks).
- At 66–72° Tidus reads as three-quarter-to-side-on but still faces into the party; face and chest stay visible.
  - At 4:3 his sword and arm overlap Wakka's card. This was also true before (wider overlap, sword off screen).
- **Bug found and fixed:** the lane fell back to an *outward* turn (up to −54°) when inward turns left more than
  0.12 half-heights.
  - With the inward cap lowered (my experiment `--picker-max-yaw=30`), the search took that branch.
  - The result showed Tidus's back, with the sword across Wakka. That always reads worse.
  - At the lane's real cap of 72° no member reaches the branch today. Other gear (a longer weapon, a mod) would.
  - Fix `416defb0f`: the outward fallback is removed. Anything the inward turns can't bring inside is left to the
    card shift.

## 3. Correctness

- **Off-axis projection, UV crop and shader centring:**
  - `OffAxisPerspective` is the matrix the stage draws with, and the test checks it against `Matrix4x4.Frustum`.
  - The view crops the strip to CellAspect/StageAspect around the same `CellBodyU` that the shader's
    `_PoParams.w` centres the shadow and halo on.
  - The shadow radius is scaled by the same ratio.
  - My pictures at 1440×1080, 1920×1080 and 2520×1080 show shadow and halo under the feet in every column, both
    looks, including the shifted edge cards.
- **Resize:**
  - `SyncScreenBudgets` runs on layout and prefetch. A size change changes the safe budgets, so
    `CellExtentCurrent` turns false and the framing reruns.
  - A GeometryChanged callback on the card root also refreshes the crop.
  - I didn't drag-resize a live window. The aspect runs start at each size; resize is code-read only.
- **Rerun triggers:**
  - The `CellExtentCurrent` guard compares member, weapon/armour refs and ready flags, cell count, strip mode, safe
    min/max and max shift.
  - Gear, party, layout and size changes all rerun.
  - F7 (`SetBackdrop`) doesn't reset the extent, which is right: bones and gear meshes are the same in both looks.
  - B258's detail sync swaps hair, garment and hand meshes only. The extent comes from bones plus the gear hull, so
    it isn't affected. B258's `NeedsSync` atlas condition is kept beside `CellExtentCurrent` (both sides kept in the
    merge).
- **Per-frame work:** once current, the guard is about a dozen field compares per cell, with no allocation.
  - The yaw search (≤12 steps × 2 views × points) runs once per change, for edge members only.
- **Hull reads:**
  - Only `mesh.isReadable` meshes are read, via `GetVertices` into one static list. Unreadable meshes use bounds
    corners.
  - There are no `mesh.vertices` copies.
  - Fix `416defb0f`: the static list now drops its capacity when it grew past 4096 verts, so one big mesh no longer
    pins a large array.
- **Classic look and members without gear:**
  - Classic pictures match Remastered framing.
  - Gearless members get only body points: overflow 0, yaw 0, unchanged framing (the null `GearPiece` paths).
- **IL2CPP:** no reflection, emit, `dynamic` or generic virtuals. Statics are plain lists and arrays. It is C# 9.

## 4. The tests

- `GearCrossingScreenEdgeIsBroughtInsideWhileUnclippedMembersKeepTodaysFraming` and
  `OffAxisPerspectiveMapsShiftedFrustumExactlyToCellUv` call the production `PickerFraming` functions
  (`ScreenOverflow`, `FitCellHorizontal`, `PlaceOverflowQuad`, `OffAxisPerspective`), not copies. That is good.
- Gap: nothing tests the yaw search in `EnsureCellExtent` or the view's safe-edge budgets (follow-up 4). The outward
  bug above lived there.

## 5. Cost

x-left `--exclusive`, windowed 1861×1024, devsave 109, `--picker-cost=5`.
GPU others 0.6% on average in all three runs; shader clock 800–2020 MHz.
The baseline is `ffxu-dev`'s 4 picker files built at the same tree, a temporary player that was never committed.

| run | first open: picker own max | first-open GC | open steady: main mean / p95 / p99 | open steady: picker mean / p99 | open steady: render mean | open steady: GPU mean / p99 | GC/frame |
|---|---|---|---|---|---|---|---|
| baseline | 2.62 ms | 87,504 B | 10.93 / 12.24 / 12.71 | 0.881 / 1.058 | 4.59 | 5.449 / 5.546 | 203 B |
| reviewed run 1 | 3.20 ms | 50,416 B | 11.28 / 12.66 / 13.22 | 0.898 / 1.075 | 4.71 | 5.602 / 5.692 | 205 B |
| reviewed run 2 | 2.65 ms | 52,464 B | 11.13 / 12.32 / 13.05 | 0.888 / 1.053 | 4.64 | 5.596 / 5.695 | 204 B |

- **First open:** same as the baseline. Run 1's 3.20 ms didn't repeat (2.65 ms in run 2).
- **Warm-frame framing isn't in that metric:** the 7 members are framed while the picker is shut (`WarmOneStep`,
  "readied while shut 7"), so the yaw search isn't in the first-open number. Shut-state picker cost is 0.0001 ms
  mean in all runs. The warm steps spread the work over frames; I didn't time one alone (follow-up 3).
- **Steady state while open:** the picker's own work is flat (+0.01 ms, within run-to-run spread) and GC is flat.
  - GPU is +0.15 ms in both reviewed runs. That fits atlas cells 1.24/0.78 ≈ 1.6× wider.
  - Main and render are within +0.2 ms, about the spread between the two reviewed runs.
  - All of it is well inside budget.

## Fixes

- `416defb0f` lane(picker-framing): review: no outward yaw fallback, free hull scratch.
- `d4c5d6c7b` merge of `ffxu-dev` (B258 detail-load `a46b35712`).
  - One conflict, in `PartyPickerStage.cs`'s atlas-match condition; both sides kept
    (`CellExtentCurrent` && `!StageDetailSync.NeedsSync(...)` ×3).

## Checks (all on the reviewed head unless noted)

- `tools/unity.sh check`: FFXU compile ok, after both `416defb0f` and the merge.
- `tools/unity.sh test EditMode "PartyPicker"`: 39/39 passed, after both.
- Live pictures, devsave 109, Triangle › Status, both looks, on `416defb0f` (before the merge; the merge touched only
  the atlas-match condition):
  - 4:3 1440×1080 (x-boss), 16:9 1920×1080 (x-left hidden), 21:9 2520×1080 (x-boss).
  - Self-test PASS at all three sizes.
  - Crops of Tidus, Auron and the middle columns against the lane's `before/`: `review/cmp-final.png`.
  - Per-aspect sheets: `review/cmp-{43,169,219}-0{1,2}-{L,R}.png`.
  - Middle columns: 0–1% pixel change at 16:9/21:9 (idle phase), same framing.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/picker-framing-review tools/xleft.sh sweep 7 15 27` with the player built
  from `d4c5d6c7b` (sync showed `d4c5d6c7b`): 3/3 PASS, 3 exact map/update matches, mean RGB difference 6.9 median /
  9.2 worst (0–255).
- x-left exclusive cost: section 5; self-test PASS in all three runs.

## Follow-ups

1. **Owner check:** Tidus turns 66° (16:9) or 72° (4:3) toward the party on Triangle › Status, and at 4:3 his arm and
   sword overlap Wakka's card. Is that acceptable, or should gear be allowed to clip at 4:3? Pictures:
   `review/cmp-final.png` and `review/cmp-43-y60-72-84.png`.
2. At 4:3 the inward search tops out with 0.13 half-heights left, and the card shift absorbs it.
   - A longer weapon or modded gear would need more than the shift gives.
   - Since `416defb0f` it then stays at the best inward turn, never outward, so the gear may cross the safe edge a
     little.
   - The rule should say what wins in that case: clip or shrink.
3. Time the framing work done in warm frames while the picker is shut: the yaw search on a member's first frame, and
   on a gear change with the picker open. The first-open metric doesn't include it.
4. Tests for the yaw search (inward only, smallest turn that fits, 0 for unclipped members) and for
   `SyncScreenBudgets` at 4:3/16:9/21:9. Today's tests cover only the projection and shift helpers.
5. GPU +0.15 ms while open, from the 1.6× wider stage. A per-cell stage width only for edge members would
   claw it back if it ever matters.
6. Live drag-resize with the picker open wasn't exercised; it was code-read only.

## Notes

- Temporary experiment flags (`--picker-max-yaw`, `--picker-max-out-yaw`, `--picker-shift-share`, sweep logs) were
  local only and reverted before any commit.
- The baseline cost player was built from `ffxu-dev`'s 4 picker files checked out temporarily; HEAD's files were
  restored and the reviewed player was put back on x-left afterwards.
