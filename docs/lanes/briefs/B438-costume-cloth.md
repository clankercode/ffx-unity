# B438 costume-cloth: Kimahri's beard seam, FFX-2 Rikku's scarf and FFX-2 Yuna's skirt

Owner reports, build 201, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-16b/reports/2026-12-16_0406_azit03/` (Home corridor, a cutscene): "in remastered lighting,
   kimahri's beard has a visible seam (probably because of hair stuff). We should be careful with all the hair and
   fabric stuff to make sure we don't have any lighting issues like this."
2. `.scratch/owner-2026-12-16b/reports/2026-12-16_0413_hiku08/` and `..._0414_hiku08/` (Airship bridge, a menu):
   "when using the ffx-2 rikku model, her scarf flips sides of her leg back and forth."
3. `.scratch/owner-2026-12-16b/reports/2026-12-16_0444_hiku15/`: "Reminder: we still need to add fabric physics to
   ffx-2 yuna's skirt/dress thing." (task #302, also battle hands.)

4. `.scratch/owner-2026-12-16f/reports/2026-12-16_1221_znkd06/` and `..._1221_znkd06_2/` (Zanarkand, the intro, build
   208, screenshot): "yuna outfit features a bit weird through arm here." / "it's in the intro btw". The wedding
   dress's feathers (B439) cut through her upper arm.
5. `.scratch/owner-2026-12-16f/reports/2026-12-16_1337_hiku08/` (Airship bridge, field, build 209, screenshot) and
   `..._1341_hiku08/` (a cutscene): "Something is wrong with Yuna's wedding dress and the feathers, they go through
   her." and "here's a video of some more weridness with yuna's wedding outfit features:
   ~/Videos/Screencasts/Screencast_20261216_134044.webm" (frames only into the lane's own `.scratch/`).
6. `.scratch/owner-2026-12-16g/reports/2026-12-16_1359_nagi00_a/` (Calm Lands, a battle, build 209, screenshot):
   "Yuna's hands need rigging for battle animations (wedding dress outfit / model)". The gloved hands stay flat and
   open while the battle pose holds the staff.
7. `.scratch/owner-2026-12-16g/reports/2026-12-16_1359_nagi00_a_2/` (same battle, screenshot): "Also, yuna in wedding
   dress, her feet aren't quite touching the ground". The heeled shoes hang a little above the grass.

## What is known

- Hair and cloth: `Runtime/Look/Hair/`, `ClassicLibrary.Hair.cs` (B198, B225, B245), `Runtime/Effects/ClothView.cs`,
  `ClothFallback*.cs`, `Animation/ClothChains.cs`, `Look/ModelDetail/HighDetailClothDrape.cs` (B208). FFX-2
  costumes: `Look/ModelDetail/ModelDetailSettings.cs`.
- 1 is likely split normals/tangents where hair cards meet the face mesh, or the hair shader's lighting differing from
  the body's: check every party hair/beard/fur edge, not Kimahri alone.
- 2 is a cloth chain choosing a side of a leg collider each update (no stable side, or the collider passes through
  the chain).

## Do

00. (Items 6-7) The wedding-dress model in battle: its fingers follow the battle hand bones (grip the staff like
   the stock model; the same class as task #302, FFX-2 Yuna battle hands), and its feet meet the ground (heel height or
   root offset from the model, not a per-room nudge). Check every costume swap the same way.

0. (Items 4-5) The wedding dress feathers (B439 follow-up (a): an authored cloth chain or fixed bones for them)
   stay outside the arm and body in every pose: collide them with the arm/body, or bind them to the right bones.

1. A seam census of every hair/fur/cloth edge in Remastered lighting (party, both costume sets); fix the shared cause.
2. Rikku's scarf keeps its side: a fix in the chain/collider rule that holds for every chain near a leg.
3. FFX-2 Yuna's skirt gets cloth chains like the other drapes (and note battle hands if in reach).
4. Tests that fail first for 2's rule; pictures for 1 and 3.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Hair|Cloth|ModelDetail|Drape|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/costume-cloth`, developer saves only: Kimahri close-ups in two rooms,
  FFX-2 Rikku walking (clip, 60 fps), FFX-2 Yuna walking and in battle; cost; sweep `7 15 27`.

Runner: Opus high (pictures, cloth).

## Added 2026-12-16 08:5x (owner report, build 202, Remastered)

4. `.scratch/owner-2026-12-16c/reports/2026-12-16_0525_bvyt11/` (Bevelle Trials, the field): "there seems to be some weird interaction between the
   bevelle sphere in the pedestal and tidus's shorts" (screenshot: Tidus behind the pedestal, the sphere's glow on
   his shorts). Check for cloth pushed through the pedestal, or the sphere's light or effect drawn on the shorts.
