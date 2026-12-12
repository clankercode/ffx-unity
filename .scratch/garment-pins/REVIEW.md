land with follow-ups
reviewed head 4b793566d

# B247 garment-pins: review (Opus, high)

No code fixes. Every finding below is a follow-up. Pictures and logs are in `.scratch/garment-pins/review/`
(`shots/`, `logs/`). The clip frames are stored upside down: turn them 180° to view.

## 1. The look

Judged from the lane's `shots/` (before/after Yuna back, Kimahri front, picker, battle) and from my own walking clips.
My clips are a staged stride (`--pose-head --pose-stride`, cloth drawn by its skin, which is `Hang`'s path),
devsave 52 (kami01), 121 frames at 60 fps, before = `--garment-old`, standard and HD models, x-left headless:

- **Kimahri, front, walking**: `review/shots/w2-{before,after}-kimahri-{off,on}` (distance 650) and
  `walk-*-kimahri-*`.
  - Before: the loincloth panel is dragged sideways across both thighs, following his legs.
  - After: it hangs straight down from the sash in every sampled frame (f62-f102), and the knees are free.
  - In the picker (`shots/picker-{before,after}`), it hung between his knees before and from the waist after.
  - **Fixed.**
- **Yuna, back, walking**: `walk-{before,after}-yuna-{off,on}`.
  - Only 0-42 pixels differ per frame (standard model) and 0-22 (HD).
  - The lane's back close-up shows the lower-back slit gone after.
  - In my clips the hem still swings with the stride, and nothing opens that was closed.
  - **Nothing worse.**
- **Auron, back, walking**: `w2-{before,after}-auron-off`, crops f20-f100.
  - The coat tails swing the same before and after; no leg shows through and nothing is stiffer.
  - About 150-700 pixels differ per frame, mostly the edges of the tails and other characters' hair.
- **Lulu, back, walking**: `w2-{before,after}-lulu-off`, crops f10-f110.
  - The long skirt looks the same: no leg pokes through, and it is no stiffer.
  - At HD, about 200-1000 pixels differ in the first 40 frames, mostly from other characters.
- **Other models the census touched**: the picker idles of the other members look unchanged.
- **Seam**: the HD skirt seam still opens up to 0.62 (0.59 before), as the lane reports. At walking distance I see no
  visible gap from behind.
- **Evidence gap**: the lane's Kimahri field-front picture is hidden by a 2D layer. My walking clips cover it.

## 2. The rule

`GarmentSkin.Hang` moves only the leg part of a free vertex's weight. It applies only when the vertex is deeper on the
legs than its nearest pin; a thigh next to a thigh pin is kept, and simulation auto-pins (red > 0.3) are skipped.

- A long skirt or coat, whose pins are at the waist, loses its leg-following below the thigh. In the clips it still
  swings, because the cloth simulation drives it in the field; only the skinned fallback changed.
- The picker and staged walks are skin-only, and they look right for Auron (c003) and Lulu (c006).
- I did not take a separate c103 close-up: no save I tried stages c103 in the field.
- The code path is the same as for c006, and the lane's census reports 278 vertices moved on c103.
- **The rule looks right for every model I could see.**

## 3. Classic untouched

- **Code**: the garment mesh is swapped only under `!LiveLook.Classic && !GarmentSkin.Old` (ClassicLibrary
  `ApplyInstanceMeshes`). `Hold` applies only in the HD swapped transfer, which `HighDetailFieldEnabled`
  (`!LiveLook.Classic`) never runs.
- **Sweep 7 15 27** (Classic): 3/3 PASS, exact map/update matches, mean RGB difference 9.224 / 6.889 / 6.681.
- **Classic run with and without `--garment-old`** (`cl-{after,before,after2}-kimahri`, 61 frames):
  - after vs before: 10,180 pixels differ by more than 40 out of 56.2 M;
  - after vs after (two runs of the same build): 12,853.
  - So the difference is within run-to-run noise from the moving room NPCs.
  - The Classic close-up camera does not frame Kimahri (follow-up 3), so this run shows the room, not the loincloth.

## 4. Cost

- **Load, main thread**, measured in the Editor (`review/cost-test.keep.log`, temporary test deleted afterwards):
  - per model, best of 5: c001 1.08, c002 3.25, c003 4.09, c004 3.97, c005 1.52, c006 3.51, c007 2.30, c101 1.62,
    c102 4.48, c103 3.47, c104 7.37, c105 1.32, c106 5.66, c107 1.98 ms;
  - first (cold) call up to 14.52 ms (c001); **45.6 ms for the whole party**;
  - models with nothing to change (c005, c105-c107) still pay 1.3-5.7 ms.
  - The work runs synchronously in `ApplyInstanceMeshes`; the result is cached per source mesh.
- **Per frame**: the lane's kami01 bench (`--bench=field`) shows main-thread work p50 3.52 / 3.54 ms and p99
  5.24-5.36 / 5.57 ms; render 0.68 / 0.68 ms; GPU 1.94 / 1.94 ms.
  - The only per-frame code added is one multiply per HD vertex (`w *= 1 - hold[k]`), with no allocation.
  - **GC 0 B added** (507-511 B/frame after, 524 before, all the game's own).

## 5. Tests

ClothGarmentTests has 13 tests. I broke the rule three times (`review/mutate.sh`, `mutate.out`) and restored the file
cleanly afterwards:

| mutation | result |
|---|---|
| `Deeper` never true | 6 failed (AFreeVertexNeverHangsDeeperThanItsPin, AKneeFollowsItsThighPin…, AVertexPartlyOnALeg…, FreeClothVerticesHangFromTheirPins…, LegDepthIsZero…, TheRuleFails…) |
| no half hold next to a pin | 2 failed (PinHoldIsNothingWithoutAPin…) |
| `OffLegs` keeps the leg weight | 5 failed (AFreeVertexNeverHangsDeeperThanItsPin, …) |

## Checks

- `tools/unity.sh check`: OK (15 projects).
- `tools/unity.sh test EditMode "Cloth|Hair|Pose|HdFaces|ModelDetail|PartyPicker"` with the census cache: **260/260
  passed**, 0 failed, 0 skipped.
  - The run without the full cache had 4 failures, all from the lane's partial cache.
- `xleft.sh sweep 7 15 27` (x-left): 3/3 PASS, exact.
- Players: 24 walking clips and 3 Classic clips on x-left headless, all self-tests PASS.

## Follow-ups

1. **Load cost**: move `GetOrCreateGarment` off the main thread.
   - It costs 45.6 ms for the party, up to 14.5 ms cold for one model.
   - Fix: run it in `PrepareInstanceMeshesAsync`'s worker (as smooth hands do), or cache "nothing to change" per
     model so c005/c105-c107 skip the pass.
2. **Seam and split edge**:
   - the HD skirt seam still opens up to 0.62;
   - the loincloth hip/thigh split edge still stretches 2.76 in the picker (3.83 before).
3. **Classic close-up**: `--pose-closeup` under `--look=classic` films the room instead of the model, so Classic parity
   of a single model can't be shown by picture.
4. **No c103 field close-up**: find a save that stages Lulu's other model.

## Owner check

Remastered look, devsave 52 (kami01):

- Walk behind Yuna: the skirt stays on the dress at the back and still swings.
- Walk towards Kimahri: the loincloth hangs from his sash, not his knees.
- Triangle › Status (party picker): Kimahri's loincloth hangs from his waist.
- Classic look: everything looks as before.
