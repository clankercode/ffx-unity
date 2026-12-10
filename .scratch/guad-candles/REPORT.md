ready 92d33297

# B224 guad-candles: one small flame per candle in the Great Hall

## Cause
Two faults, both in the catalogue/grouping, not the fire recipes:
1. `FireCatalogue` listed `guad06` (map 141 and 217, the Great Hall) as `FireType.Torch` (big flames), `expectedCount: 18`.
2. `FireRuntime` merges active entries of the same program within 3.0 u into one fire (the "stacked/mirrored half"
   rule, made for guad03's fireplace halves). The room's 18 entries are six candelabra of three wicks, about 2.4 u apart
   (entries 0/1/2 at (-55.3,20,-36), (-56.9,21.2,-37.3), (-58.6,20,-38.6)), so each candelabra's wicks chained
   into one fire. Census before: 6 fires of type Torch where the game has 18 cards.

## Changes
- `Runtime/Look/Fire/FireCatalogue.cs:230` `FireRule.OneFirePerEntry` (true for `FireType.Candle`).
- `FireCatalogue.cs:434-443` `StackRadius` and `StacksWith(prev, e, rule)`: the single merge test; never merges for a one-fire-per-entry rule.
- `FireCatalogue.cs:360` `guad06` rule is now `FireType.Candle` (small teardrop, no embers), `expectedCount: 18`.
- `FireRuntime.cs`: the mirroredHalf loop and the partner loop call `StacksWith`.
- `FireCensusSelfTest.cs`: expected-fire merge uses `StacksWith`; the spatial "doubled" check uses 0.5 u instead of 2.5 u
  between wicks of one-fire-per-entry rules (the first run reported doubled=11 on the 2.4 u wicks: a false positive).
- `Tests/EditMode/FireCandleTests.cs`: 5 tests (guad06 is Candle/18, only Candle rules keep one fire per entry,
  three wicks stay three fires, guad03 halves still merge, a candle on top of another stays its own).
- `docs/dev-tools.md`: one note on the rule.

## Before / after (paths under `.scratch/guad-candles/evidence/`)
- Map 141: `141-before-remastered.png` (6 big torch fires), `141-after-remastered.png` (18 small candle flames), `141-classic.png`.
- Map 217 (owner save): `217-before-remastered.png`, `217-after-remastered.png`, `217-classic.png`.
- Census files: `census-before/`, `census-after/`, `census-final/` (map 141), `census-owner/` (map 217, owner save via --loadpack).

## Census (38 reachable catalogued rooms, before.txt vs after.txt)
Only one row differs: map 141 guad06, 6 Torch -> 18 Candle (drawn 18/0, doubled 0, missing 0, off_pos 0).
Every other room is identical, including the other Candle rooms (bsvr03 3/3, bsvr06 1/1, bsyt03 5/5, bsyt04 5/5)
and the TempleBrazier room guad03 (halves still merge). Map 217 cannot be warped to (game paused), so the owner
save was run directly: 18 Candle, drawn 18, doubled 0, 18 positions all on the wicks.

## Checks
- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Fire|IntroFire|TorchBob|FireCandle"`: 76/76 pass.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, median / worst mean RGB difference 6.891 / 9.301.
- Final census 141 + 147: doubled 0, missing 0; owner save 217: doubled 0, missing 0.

## Owner check
Load your Great Hall save (Remastered): each candle on the candelabra should have its own small flame (18 in all),
not three big flames on one. Compare with F7 (Classic). The other candle rooms and the fireplaces should look as before.

## Left in .scratch/
`.scratch/guad-candles/` (git-ignored, evidence + logs + census). The owner save copies are deleted.
