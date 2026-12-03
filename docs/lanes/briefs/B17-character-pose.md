# Lane B17 `character-pose`: hair, tassels, sleeves and weapons where the game puts them, and aeons that show

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner, 2026-12-04, build 011 in Besaid (pictures in `.scratch/owner-2026-12-04/9.png` and `10.png` of the main
tree, annotated):
> "occasionally some parts of clothing or models seem to be calculated at the wrong angles, like yuna's hair braid,
> belt tassles, and her staff ... and when she summoned valefor, it either wasn't drawn or their height was wrong so
> it was off the top of the screen or something"

In the pictures:
- Yuna's braid and the belt's tassels stick straight out sideways, as in a bind pose;
- her sleeves are flat, rigid planes;
- her staff is a long pole crossing the frame, not in her hand;
- Valefor doesn't show when summoned.

## What to look at first

- **`StateView3D.BoneDriver`** (`Runtime/StateView3D.cs`). A bone whose element the snapshot leaves unposed (an
  identity matrix, or out of range) keeps its **rest** local pose under its parent. The game's secondary bones
  (hair, tassels, sleeve tips) are computed by `Ch_CalcMiddle` once per `Sg_MainLoop`, after the ticks (ffx-rust
  `docs/formats/frame-timing.md`). Check whether the snapshot's `Actor.Bones` is read before or after
  `Ch_CalcMiddle`, and whether it holds those elements at all. Log, for Yuna (`c003`... check the id), which
  elements are identity or missing in a snapshot.
- **Cloth** (`Runtime/Effects/ClothView.cs`, from gd-ffx): a cloth piece that isn't matched in a frame
  (`Frame.Find`: actor slot, instance, model, piece, count) falls back to the mesh's rest shape. The flat
  sleeves look like that. Count matched and unmatched pieces per actor.
- **Weapons:** a weapon is its own actor (`kind` 4) bound to a holder (`Actor.Parent`, `Actor.ParentBone`).
  Check how FFXU places it (the game's world matrix for it, or the holder's bone). The staff crossing the frame
  points at a wrong bone or a wrong matrix order.
- **Aeons:** Valefor (`chr/sum/s001`, imported; the game loaded it in the owner's log at the summon) must be drawn
  at the game's position. Check `GameStateView.Drawn` (hidden flags, alpha, a zero world matrix), the summon's
  `MsSetChrPosAfterSummon` placement, the model's scale, and whether the import of `s001` has its skeleton.

## Checks

- **Developer saves** with Yuna on screen (Besaid; say which). Pictures before and after, and the same frames from
  the reference oracle where one exists (`.scratch/refs`). Braid, tassels and sleeves follow her motion; the
  staff is in her hand.
- **A summon:** a battle with Yuna where she can summon Valefor (a developer save or `--loadpack`; say which).
  Valefor appears in frame at the game's place. Pictures at the summon and after.
- **No regression:** the sweep's character saves (`tools/sweep.py`) are no worse than before, Classic and
  Remastered.
- **Cost:** no new allocation per frame; posing stays within today's time (log the actors' pose time).
- **Real GPU:** one visible run on x-left (`tools/xleft.sh`).
- EditMode tests for what you change in `BoneDriver`, a Linux build, the privacy check.

## Files

- **You own:** `StateView3D.cs`'s `BoneDriver` and actor placement, `ClothView.cs`, and their tests.
- **Small, named changes allowed in:** the native snapshot side (`native/ffx-unity-core/src/snapshots.rs` or an
  additive export) if the bones must be read after `Ch_CalcMiddle`; never change the ABI's version or existing
  fields.
- ffx-rust is read-only: write up what upstream needs in `docs/upstream/`.

Commit in your worktree, `lane(character-pose): ...`. When a slice is green, ask the lead to land it. Report at most
400 words.
