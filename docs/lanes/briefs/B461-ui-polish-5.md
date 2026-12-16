# B461 ui-polish-5: a crisp, matching, fading next-page mark; a Stolen band that fits the results design

Owner reports, builds 206/209, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load
or copy a report's saves.

1. `.scratch/owner-2026-12-16f/reports/2026-12-16_1047_nagi07/` (Calm Lands arena, dialogue; the owner's crop is
   `owner-shot.png` there): "on some dialog (such as this), it goes over multiple pages or something. In this case, a
   little white triangle pointing up flashes. problems: 1. it is lower res than the text and looks fuzzy 2. its
   styling doesn't match the text (should have the same stroke etc) 3. it would be much more aesthetic if it gentle
   faded in and out (with easings)."
2. `.scratch/owner-2026-12-16f/reports/2026-12-16_1334_zkrn02/` (battle results): "the stolen section is much too wide.
   it should integrate nicely with the existing design, not fight with it."

## What is known

- 1: `Runtime/UI/MessageView.cs` ~338 (the mark's triangle texture, built once) and ~2272 (B248: the game's
  next-page mark). The texture is small and scaled up, so it blurs; the text has an outline/shadow the mark lacks.
- 2: `Runtime/UI/BattleEndView.cs` ~210/~654 (B430 results-stolen): a full-width purple band under the three cards.

## Do

1. The next-page mark: drawn at the text's real pixel size (vector mesh or a texture sized to the UI scale), the same
   colour, outline and shadow as the message text, and a gentle eased fade in/out instead of a blink. All dialogue
   kinds, all UI scales, both looks where it applies.
2. The Stolen section: part of the results grid (e.g. a card in the row beside Items/Equipment, or rows inside Items
   with a "stolen" mark), in the panel's own colours, not a full-width band. Keep it readable with several thieves.
3. Tests that fail first where a rule exists (mark size follows scale; results layout census), plus pictures.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "MessageView|BattleEnd|ResultsStolen|Results|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Pictures with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ui-polish-5`, developer saves only: a multi-page message at
  UI 100/150%, a short clip of the fade (60 fps), results with one and with three thieves.
