# B361 swim-hint: the "Z: surface / X: dive" hint drawn with key glyphs, left-aligned

Owner report 2026-12-14 16:26 (`bjyt02`, Baaj underwater; text only:
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-e/reports/2026-12-14_1626_bjyt02/report.md`): "the 'Z: surface
/ X: dive' status msg that shows up in bottom right here should use the nice way of rendering controls/keys, it's a
bit ugly. Also should be aligned to left so they look nice."

## What is known

- FFXU already draws key and button glyphs: `Runtime/UI/Text/ButtonCodes.cs`, used by `Runtime/UI/IntroSkipHint.cs`
  and the button prompts (`Runtime/SelfTests/ButtonPromptTest.cs`). Glyphs follow the player's bindings and pad
  type (keyboard vs pad), so the hint must too: don't hard-code Z and X.
- Find where the swim hint text comes from (FFXU's own HUD text or the game's message) with `grep` for the strings
  and the underwater/swim state; say which in the report.

## Do

1. The swim hint uses the same glyph rendering as the other prompts, shows the player's current binding for each
   action (keyboard and pad), and its lines are left-aligned in one tidy block, placed where it is now (bottom
   right) unless that clashes with other HUD (B349 `hud-overlaps` rules).
2. Fix the class: find every other FFXU hint or status line that still writes keys as plain letters ("Z:", "X:",
   "Esc", "Tab") and move them to the glyph rendering in the same lane if each is a small change; list any you
   leave.
3. EditMode tests that fail first: the hint text for keyboard and pad bindings, a rebound key, and left alignment.
4. One live self-test run underwater (a developer save in Baaj or another swim area) that logs the hint's text and
   layout rect as text.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "ButtonCodes|ButtonPrompt|Hint|Hud|Swim"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/swim-hint` (developer saves only).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/swim-hint tools/xleft.sh --host x-left sweep 7 15 27` exact.
