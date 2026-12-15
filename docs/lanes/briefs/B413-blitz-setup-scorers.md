# B413 blitz-setup-scorers: the Top Scorers section overlaps the Positions list on the set-up page

Owner report, build 197, Remastered, ×2. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or
copy a report's saves (none were copied):

1. `.scratch/owner-2026-12-15e/reports/2026-12-15_2053_bltz02/` (map 347 `bltz02`, team set-up, UI scale 85%,
   window 2394×1347): "top scorers on this page is not well aligned, overlaps positions that we're setting."

## What is known

- B384 blitz-top-scorers: `StreamingAssets/mods/blitz-scorers/main.lua` adds a "Top Scorers" section to the set-up
  card through `ffxu.blitz.set_card_section` while `sc.in_setup`. The card is `BlitzCards._setup`
  (`Runtime/UI/Blitz/BlitzCards.cs`, `PlaceSetup`/`SetupRect`, mark mode vs normal); the section makes the card taller,
  and its placement doesn't keep clear of the game's Positions list.
- The outside lane blitz-scorers-cheat (in review) touches the scorers reader, not this placement.

## Do

1. The set-up card with a mod section never covers the game's Positions/formation lists at any aspect (16:9, 21:9, 4:3)
   or UI scale (85-150%): place it in the free area, or put the section beside the card, or shrink rows (pick, say
   why). Fix in `SetupRect` for every section a mod adds, not just this one.
2. Aligned: section rows line up with the card's own rows (same columns, padding).
3. A layout test (card rect vs the game's list rect) that fails first.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Blitz|BlitzScorers|BlitzCards|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live stills of the set-up page with the scorers mod on (developer save past Luca; `BlitzScorersSelfTest` reaches it)
  at 16:9, 21:9 and UI scale 85%/150%, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-setup-scorers`.
