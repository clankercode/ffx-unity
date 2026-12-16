# B465 plain-label-key-icons: game text in plain labels still shows `[X]` key boxes

Follow-up to B403 game-text-key-icons (lane report `.scratch/landed/game-text-key-icons/REPORT.md` once landed).
B403 moved every button code inside a message window (messages, choices, tutorials, blitzball lists) onto the
`ButtonGlyphs` glyph run with a badge (`KeyRunText`, decoded in `MessageView`). It left alone the game text that FFXU
draws in plain labels: battle help, kernel help (ability/item descriptions) and any other label that shows a key code
as `[X]`. The owner wants every key in the game's text to use the new icons ("we should upgrade all such instances
to the new pretty ones", report 2026-12-16 13:52 bltz02; B403 brief item 1).

## What is known

- `KeyRunText` (B403) builds the glyph run for a line: label per device, the look's key colour, badge, baseline at
  every interface scale. It is written for `MessageView`'s lines; a plain `Label` has no line layout of its own.
- `tools/button-codes.py` (B403) lists every `{0b:c}` code in the game's text: 2622 codes, 18 arguments, 8 languages.
- Battle help sits in the battle HUD (B84/B402/B424 lanes); kernel help in the menus (B171/B373).

## Do

1. Find every label that draws game text with a button code (start from the census: which text files and which
   views show them). List them in the report.
2. Fix the class: one shared path that turns a decoded string with key codes into a run of text + key badges for a
   plain label (reuse `KeyRunText`, don't fork it), used by every such label.
3. Tests that fail first: a help string with each key argument gives badges, not `[X]`; baseline and scale as B403.
4. Live stills on x-left (developer saves only): battle help with a key, one menu help with a key, both looks.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "KeyRunText|KeyHint|ButtonPrompt|BattleMenu|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests"`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/plain-label-key-icons`.
