# B542 auron-menu-arm: Auron's arm in the party chooser hangs in his coat as in the game

Owner report, build 243, Remastered, Sphere Grid › Choose a member. Read only its text, screenshot, `map.png` and
`snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-18f/reports/2026-12-18_1059_hiku19/`: "auron's arm is still wrong. 1st there's like a
   sleave still there, but that sleve that is still there had the good arm in it i think maybe? Anyway, the arm that
   is left looks like a wooden hand, but auron's hand *hangs*."

## What is known

- B511 menu-model-fixes drew Auron's two arms "through the room's own submesh rule"; B511's REVIEW follow-ups list
  open items. In the field Auron's left arm rests inside his coat (the sleeve hangs empty or the arm in a sling pose).
  In the chooser an empty sleeve remains and the shown arm is posed stiffly.

## Do

1. Compare the chooser against the field model and the game's own menu/field poses (developer saves only): which
   submesh is the arm-in-coat and which the free arm, and which pose the game plays there. Make the chooser show what
   the game shows: the hanging arm in the sleeve, no extra sleeve, the hand relaxed. Fix the class for every member
   with hidden/alternate parts (HiddenParts rule shared with the field), not Auron only.
2. Before/after sheet of the whole party in the chooser and in the field, both looks.
3. Tests: the chooser's visible submesh set equals the field's for every member.

## Checks

- `tools/unity.sh check`; check-test-filter, EditMode with `PartyPicker|MenuModels|MenuFigure|Portrait|Costume|UiOrderTests|AllocationWindowsRuleTests`.
- Live on x-left, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/auron-menu-arm`.
