# B571 hd-menu-figure-poses: menu figures use the HD model's own pose set

Follow-up to B570 hd-auron-arm (landed 4508b62c8; review `.scratch/landed/hd-auron-arm/REVIEW.md`, follow-ups 1
and 2). No new owner report; the owner plays Remastered with HD field models, so this is what they will see.

## What is known

- B570 taught the walker which pose set an HD mesh actually skins: `ModelRetarget` records it from the low model's
  per-set bones and the high skin (no character IDs). c003→c103 is battle=False, field=True, so `FixedSet` = Field;
  the other HD members have no pose sets. `WalkModel.TryOwnRest(set)` / `WalkerPoseSet` / `WalkerClips` then rest a
  field-only HD model in its member's field stand (0x1064 for Auron).
- The menu figures do not follow it. `MenuFigure.PoseOf` (B511/B542), `PartyPickerStage.ResolveIdleModel`
  (`Runtime/UI/PartyPicker/PartyPickerStage.cs` ~1228, 1562, 2631), the reserve portrait and the loading showcase
  (B414) play `ReserveIdle.TryFor(c003)`, the battle idle, on HD c103 when a retarget exists
  (`StateView3D.cs` ~2203, 2222). The tucked arm then likely leaves the coat there, as it did on the walker before
  B570. Not yet seen in a picture.
- The HD census cache (`.scratch/landed/hd-sleeves/cache/chr`, used with `FFXU_HD_CENSUS_DIR`) is stale: 5 census
  tests fail only because of it (x2_c001.glb missing, rig map format 2 vs 3 twice, c008 garment worker 0, c005
  no-change cache 0).

## Do

1. First check it: one party-picker picture (and one reserve portrait) of HD Auron on a developer save, Remastered,
   HD field models on. If his arm is right already, say so with the picture and skip to step 4.
2. Fix the class: every place that picks a figure's idle or parts mask for a retargeted HD model uses the model's
   fixed pose set (one shared helper with the walker's `WalkerPoseSet`, not a copy). Field-only → the member's field
   stand and field parts; no fixed set → today's behaviour. Standard models unchanged.
3. Tests that fail first: the figure's idle and parts for a field-only retarget, and the no-fixed-set case.
4. Re-export the HD census cache into a fresh folder under the main tree's `.scratch/landed/hd-census-cache/`
   (rig map format 3, x2 models included; see how B194/B507 exported it in `docs/dev-tools.md`), and run the census
   classes against it: all should pass. Don't overwrite the old cache.

## Checks

`tools/unity.sh check`; `python3 -I tools/check-test-filter.py "<filter>"`, then `tools/unity.sh test EditMode
"MenuFigure|PartyPicker|ReserveIdle|Portrait|WalkModel|Retarget|HdPoseSet|ModelDetail"` (adjust to what you touch),
and the census classes with `FFXU_HD_CENSUS_DIR` on the new cache. Pictures before/after with
`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hd-menu-figure-poses`, developer saves only: party picker, reserve portrait,
loading showcase with HD Auron, plus one other HD member to show nothing else changed.

## Not this lane

The walker itself (B568/B570, landed).
