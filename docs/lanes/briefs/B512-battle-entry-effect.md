# B512 battle-entry-effect: the game's screen effect when a story battle starts

Owner reports, build 229, airship. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-17d/reports/2026-12-17_1553_ssbt00/` (Airship Deck, Sin's Left Fin battle): "when we enter some battles, particularly story
   battles or where characters are already in place, the base game has an effect on the screen (not the screen
   smash effect), but we have nothing. We should enable and/or remaster that effect for us here."

## What is known

- Battle-start screen passes: B23 screen-passes (battle shatter), B340 final-form-blur, B178 battle-fire. The other
  entry kind (no shatter, party already placed) has some other full-screen effect in the game that FFXU does not draw.

## Do

1. Find which effect the game draws there (its command/effect id, the frames it lasts, what it does to the picture)
   from the game's data and ffx-rust (read-only), and on which battles. Grab Classic frames with FFXU's own capture
   and compare with Remastered.
2. Draw it in both looks for every battle that uses it (the class, not ssbt00), with a test that fails first.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<real screen-pass/battle test classes>|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  and `python3 -I tools/check-test-filter.py`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-entry-effect`, developer saves only: frames of the entry
  before/after in both looks (the lead looks at them); cost; sweep `7 15 27`.
