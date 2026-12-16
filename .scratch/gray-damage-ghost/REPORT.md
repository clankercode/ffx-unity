ready 38b271860

## Cause
- The drawer is a mod float, not the game's number: "-9,999" is `ModHudAnim.cs:1069`; the game's number has no sign
  or comma (`BattleHudView.cs:1350`). Boss-bars is the one caller (`main.lua:901`).
- That text is its kill float, `shown = (dealt >= f.hp) and dealt or f.hp` (`lib/model.lua:797`), for a live fiend
  that leaves the enemy list with pending `dmg_accum` (784–786): damage that never landed, under a full-HP enemy.
- FFXU passed such values on (6db9ac660): the damage tracker forgot its list out of battle (`ModState.cs:378–383`),
  so a number still listed at the next battle's first update made a `Damage` event (`ModRuntime.cs:1307–1310`); mod
  floats cleared only on battle → field or map change (`ModHudView.cs:327–333`); `BattleHudView.TrackNumbers` drew a
  carried number at its old age.
- Not shown: which one fired for the owner. No live run carried a number (`carried into the second battle: none`);
  `MsNumberInit` resets the list head (`ffx-battle/src/misc.rs:113`).

## Fix
71e6f49a9: a battle's first read takes every listed number as a ghost, never drawn. 54a3ae54d: mod floats clear at
battle start and when another monster takes a slot. 38b271860: damage events come from this battle's numbers only.
e56c8d203: self-test fix.

## Census
Game numbers: `BattleHudView.TrackNumbers` draws; `ModRuntime.Events2` and `RagdollDirector.cs:956` read. Mod floats:
`ffxu.draw.float`, one caller, no grey style; words in `ModHudView.FloatWords`. No preview path.

## Failed first
`red2: total 3 passed 0 failed 3`: `…NumberOfTheLastBattleIsNotDrawnInTheNext` twice ("Expected: 0 But was: 2"),
`DamageTrackerKeepsTheLastBattlesNumbersAsThePast` ("Expected: False But was: True"). Chain 2:
`AFloatOfOneBattleNeverShowsInTheNext…`, `AnotherMonsterInASlotClearsOnlyThatSlotsFloats`, `SlotHolders…` red.

## Checks
`U CHECK OK`, `F CHECK OK`, `F2 CHECK OK`; `green2: total 157 passed 156 failed 0 skipped 1` (brief's filter +
`BattlePopLinger|DamageTracker|SlotHolders`); `BUILD U EXIT 0`, `BUILD F EXIT 0`; `RUN U EXIT 1` (windowless check);
`RUN F EXIT 0`: `ffx selftest: PASS`.

## Pictures for the lead (not judged: this lane reads none)
Fixed player 38b271860, x-boss run folder: `.scratch/20261217-023225-163051/data/ghost/{a-hit,b-start,b-mid,
b-menu}.png`. Unfixed 6db9ac660: `pics/runU/` (with `b-float.png`). Copies in `.scratch/gray-damage-ghost/pics/`.

## Follow-ups
1. boss-bars `lib/model.lua:784–808` still floats a kill for a fiend that leaves with pending damage.
2. When the game calls `MsNumberInit` is not established.
3. B478 (in review) edits `ModHudView.FloatWords.cs` too.

## Owner check
B472: fight the Bevelle Tower monks again at ×3 with boss-bars on. No grey number under a full-HP monk's bar, at
battle start or after a kill; a blow's float still shows under the right bar and is gone by the next battle.
