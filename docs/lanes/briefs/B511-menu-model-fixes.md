# B511 menu-model-fixes: Auron's two arms and wedding Yuna's back feathers in the party chooser

Owner reports, build 229, airship. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-17d/reports/2026-12-17_1527_hiku05/` and `..._2/` (Equipment › Choose a member, both looks): "Auron has 2 arms here?
   one inside sleeve, one outside." and "oh no shows 2 arms in classic, too". In the picture his right arm shows
   both bare inside the coat and in the sleeve.
2. `.scratch/owner-2026-12-17d/reports/2026-12-17_1526_hiku05/` (same screen, Remastered): "yuna high poly model here on right: the feathers on her
   back are still rotated wrongly and clipping through her here. we fixed it for her in other situations already."

3. `.scratch/owner-2026-12-18d/reports/2026-12-18_0235_mihn04/` (Sphere Grid › Choose a member, build 236,
   Remastered): "Yuna is about the right size here. We should actually probably show all the party on the same
   scale, like wakka's head is like 2x yuna's and aurons. So whatever scale makes them all look right (which we can
   base on the standard model), that's what we should use for all of them. It's okay if the models on screen aren't
   all the same size. The main thing is that the characters are all the same distance from the camera kinda thing."
   Rule (added 12-18 in review): one world scale and one camera distance for every member, from the standard
   models; no per-model fit; outfit/HD/X-2 swaps keep their character's standard scale.

## What is known

- Party chooser models: B150 party-picker, B382 party-chooser-poses, B252 menu-models, B426 menu-models-sharp
  (`Runtime/UI/PartyPicker/PartyPickerStage.cs`). Wedding feathers fixed elsewhere by B438/B469
  (`.scratch/landed/{costume-cloth,wedding-dress-cloth}`); the menu stage likely builds its models another way
  (no cloth driver, a different pose source, or a hidden-part list missing).
- Auron in both looks: probably a part the field hides (his arm-in-coat pose) that the menu shows, or two pose
  sources at once.

## Do

1. Find each cause with numbers (which mesh parts are shown, which bones drive them) against the field's model.
2. Fix the class: the menu stage builds every character's model through the same parts/cloth/pose rules as the field
   (one shared path), so no menu model differs from the field. Census over all menu screens that show models.
3. Tests that fail first.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "PartyPicker|MenuModels|Costume|Cloth|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (real class names) and `python3 -I tools/check-test-filter.py`.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-model-fixes`, developer saves only: before/after
  pictures of the chooser (both looks), Auron and wedding Yuna close up; sweep `7 15 27`.
