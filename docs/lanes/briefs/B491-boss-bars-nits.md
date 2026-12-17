# B491 boss-bars-nits: B429's code follow-ups

BACKLOG "B429 boss-bars-aeons", follow-ups 2, 3, 5 and 9 (code only):

1. First use of the FINAL FORM watermark blur compiles two shaders (Hidden/UIR/GaussianBlur, ColorEffect), a
   possible hitch: warm both at boot with the other prewarmed shaders.
2. The watermark box is sized to the word: its outer ring (7.5 px) and 0.22 em shadow may be trimmed at the box
   edge. Pad the box by the ring + shadow, with a test on the computed rect.
3. A test that pins the Cinzel advance table to the bundled TTF (read its `hmtx`), so a font swap fails loudly.
4. An allocation test for the boss plate's name path (fit + draw), 0 B per update after the first.

Tests that fail first for 2-4. Find the code from `HudNameFit` and the watermark in the B429 commits
(`git log --oneline 5e4a41936^..5e4a41936`, or `git log -S HudNameFit`).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BossBar|HudNameFit|Watermark|Cinzel|QuitCodes|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Boot log shows both shaders warmed; first-use hitch measured before/after from a self-test log if one reaches a
  FINAL FORM (else say so).
