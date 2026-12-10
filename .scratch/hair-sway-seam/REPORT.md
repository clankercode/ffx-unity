blocked 2e0dbc9be

# B227 hair-sway-seam: report

Lane tip 2e0dbc9be, seven commits on c81125b7e. **Not ready**: the seam is not fixed, and parts 3 and 4 could not be checked
in guad06 (no developer save shows Yuna there; I asked the lead for the owner's guad06 quick save and had no answer).

## 1. The seam: not fixed

- Class: cards that overlap or meet with different weights. HD Yuna (c102, 53 cards): the cap cards 15 and 16 over the nape
  strands 20-22, and the long cards 13, 17, 19, 23 that lie over the cap.
- Direction (a), "a card may not swing more than what lies under it", is built: a hanging card whose free end lies 0.15-0.50
  above the rooted top of another hanging card is scaled as a whole to (gap / 0.75)^2 (unity/FFXUnity/Assets/FFXU/Runtime/Look/Hair/PartyHairMeshPrep.cs:108-933;
  66 gives each card its factor and limit). Its tests pass. **Its picture fails** (hiku08, close-up from behind, sway on
  against sway off): the back of the hair is darker by more than 20 over 177 pixels with B225's sway and over 746 with the rule;
  in the tear's own region (x 960-1040, y 400-500, where the lead read the tear before) 2-4 dark pixels before, 151 after.
  The cap stops, the long cards over it keep their full sway and open larger gaps. So the rule is **off by default**
  (PartyHairMeshPrep.cs:124); a dev build starts it with `--hair-stack`.
- Direction (b), "swing follows the stand-off from the skull": not built. From the card table (scratch `py/cards.py c102`)
  the cap's free end and the fringe tips are 0.05-0.2 from skin alike, so a stand-off law that still lets the fringe sway
  (B198: tips above 0.45-0.50) also lets the cap lift.
- What the pictures point to: one amplitude for a position (cards that overlap move together), not a factor per card. Not built.
- Census of the rule on the real models (EditMode `HairStackTests`, 36 of 469 cards bound): c001 6 of 94 (least factor
  0.061), c101 9 of 93 (0.052), c102 7 of 53 (0.077), c103 14 of 58 (0.093); c002-c007 and c104-c107 none. B198's
  invariants hold with it: every root 0, tips 0.85-1.00, Rikku's front tips 1.00.

## 2. Dark first frames: not reproduced, cause not found

On saves 105 and 44 the clips' frame 0 equals frames 1-14 to 0.1/255, sway on and off (`/data/projects/ffx-unity-wt/hair-sway-seam/.scratch/hair-sway-seam/logs`, PICTURES.md). The shadow
system has no logic in time (`ShadowView.Tick` snaps on a room change) and a snap puts the hair at rest. B225's reviewer saw
it only on the owner's guad06 save. `--pose-warp=MAP,ENTRANCE` was added for it (unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/PoseSelfTest.cs:152, 424):
the warp reaches guad06 from developer save 52 in 0.2 s, but only Tidus stands there; saves 7, 6 and 105 may not jump; ten
others do not arrive (`/data/projects/ffx-unity-wt/hair-sway-seam/.scratch/hair-sway-seam/logs/probe.out`). **Needs the owner's save.**

## 3. Hair shades the hair: hair-only cards stop casting

- Change: `Looks.ShadowSettings.CastsCard(card, hair)` (unity/FFXUnity/Assets/FFXU/Runtime/Look/Shadows/ShadowSettings.cs:330, 338); the asset's materials know their hair
  submeshes once the hair weights are prepared (unity/FFXUnity/Assets/FFXU/Runtime/ClassicLibrary.cs:365, 694). The hair submeshes are 96.5-100 % hair.
- Evidence (hiku08, sway off, hair casting against not): 9.85 % of the pixels of the close-up from behind differ by more
  than 6 (head box luma 162.0 against 162.5), 3.80 % from the front. The 6/255 on guad06 and the ground shadow are **not
  checked** (no Yuna in guad06; watch pictures differ 4-6 % between any two runs). By construction the opaque head and
  body still cast. `--shadows-hair-casts` keeps the old way in dev builds.

## Checks (tip 2e0dbc9be)

- `tools/unity.sh check`: "FFXU compile ok", exit 0.
- EditMode `Hair|PartyHair|HairBlend|ClassicMaterials`: 37 total, 37 passed, 0 failed, 0 skipped (4 new in `Tests/EditMode/HairStackTests.cs`).
- Sweep `7 15 27` with the tip's player on x-left: 3/3 PASS, 3 exact map/update matches, mean RGB 9.222 / 6.889 / 6.681
  (save 7's mean moved 0.08-0.15 between my own runs; B225: 9.301).
- Cost, guad06 with the whole party, x-left windowed `--exclusive`, one 20 s window each, two runs per player, B225's way:

| player | main work mean/p95 ms | main work minus present wait | render thread mean/p95 ms | GPU mean/p95 ms | draws |
|---|---|---|---|---|---|
| base, run 1 / 2 | 3.26/4.76, 3.24/4.68 | 2.90/4.38, 2.89/4.33 | 0.95/1.29, 0.94/1.28 | 2.36/3.38, 2.35/3.38 | 365, 365 |
| lane (dafc07a8a), run 1 / 2 | 3.25/4.77, 3.25/4.75 | 2.90/4.43, 2.89/4.38 | 0.93/1.29, 0.95/1.28 | 2.36/3.43, 2.36/3.42 | 361, 360 |

  "GPU during the run: others 0.4-0.5 % on average, 1.3 % at most (gnome-shell)"; GPU busy 57-60 %; box CPU 25-27 %.
  Measured on dafc07a8a; the tip only changes weights prepared at load.

## Owner check (for the lead to place)

"With high-detail field models on, in guad06: (1) the shade on the hair under the back of Yuna's hair is gone while her
shadow on the ground still shows her head and body; (2) the seam at the back of her hair with sway on is still there
(not this lane's fix)."

## Lua

Nothing exposed to Lua: hair weights and shadow casting are mesh and material state fixed when a model loads.

## Pictures and scratch

`/data/projects/ffx-unity-wt/hair-sway-seam/.scratch/hair-sway-seam/PICTURES.md` (before and after, what each shows), `/data/projects/ffx-unity-wt/hair-sway-seam/.scratch/hair-sway-seam/LEAD-READING.md` (the lead's reading of the before pair), logs in `/data/projects/ffx-unity-wt/hair-sway-seam/.scratch/hair-sway-seam/logs/`,
numbers in `/data/projects/ffx-unity-wt/hair-sway-seam/.scratch/hair-sway-seam/logs/after-numbers.txt`. No owner save was copied or read; run folders on both boxes are cleaned.
