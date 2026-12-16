# B480 picker-feet-to-head: menu figures sized feet to head, not by their whole model

Owner report, build 214, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or copy
a report's saves.

1. `.scratch/owner-2026-12-16i/reports/2026-12-16_1933_hiku08/` (Airship Bridge, map 255 `hiku08`, the "Choose a
   member" party picker): "Yuna in the wedding dress here (choose a member screen) should be scaled feet to head, not
   full height of model." In the screenshot Yuna (wedding dress, B439) is visibly shorter than the others: the dress
   and its long train/hem reach below her feet, so a whole-model fit shrinks her.

## What is known

- Party picker: `Runtime/UI/PartyPicker/PartyPickerStage.cs` (cell fit, feet anchoring ~2144, ~2697, ~2987),
  `PartyPickerView.cs` (`PickerFit`), B150 party-picker, B382 party-chooser-poses, B426 menu-models-sharp.
- Wedding dress: B439 yuna-wedding-outfit (follow-up (c) "sizeRatio"), B438 costume-cloth, B469 wedding-dress-cloth
  (running: the dress cloth itself; don't touch its cloth).
- Other menu stages that fit figures the same way: B252 menu-models (gear/aeon previews), B414 loading-showcase-models,
  the Formation page, results/portraits. Check which share the fit.

## Do

1. Fit every menu figure by its skeleton's feet-to-head height (feet bones to head top), not by mesh bounds, so
   long dresses, trains, weapons, hair and capes don't shrink a character. Keep feet on the cell floor; let the
   dress go below or past the cell edges only as far as the cell allows (clip or let it overlap the card, say which).
2. Fix the class: every menu stage that sizes figures, every costume swap (FFX-2 models, wedding dress, wetsuit)
   and every character. Report a table of each character's height before/after.
3. Tests that fail first: a model whose mesh reaches past its feet fits by its bones.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "PartyPicker|Formation|Portrait|MenuModel|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/picker-feet-to-head`, developer saves only: the party picker
  with Yuna in the wedding dress and in her normal outfit, both looks.

## Not this lane

- The dress cloth (B469).
