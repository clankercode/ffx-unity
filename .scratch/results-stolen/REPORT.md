# B430 results-stolen: REPORT

**Why.** After a steal the results read "No items": Steal and Mug pay into the bag at once. The owner wants a
"STOLEN" section apart from the drops.

**Commits** (`lane/results-stolen`, on `ff5e7b1d8`): `9dad97b45` native recorder; `3e5f5c674` STOLEN band and
steal-only results; `be1d05af8` tests; `48fb3bb9c` dev-tools page; `c000a29e6` results read the steals after the
battle state is gone.

**Brief items**

1. From the game's own event: a hook chained on `MsCalcCommand` (`0x0078_92e0`) scans the 62 hit records' steal
   flags around each command calculation and takes the freshly flagged ones (thief, item, count, gil). The flags
   clear at the hit frame, often within one update: read at the update boundary, 5 of 6 live steals were missed.
   `Battle_Steal` is called directly, so the calculation is the only place to chain. `ffxu_battle_stolen` hands
   them out; native keeps them to the next battle.
2. STOLEN band below the spoils (`BattleEndView`, `ffxu-battle-results.uss`): violet accent, round mark, thief's
   name, item and count, gil rows after; Classic in navy glass with a lavender accent. Never in the 3D tray;
   stolen gil is not added to gil won.
3. `IsEmpty` counts steals: steal-only and 99-count results show; nothing at all still skips.
4. Tests first: red 1 passed / 10 failed (`editmode-red.xml`). `c000a29e6` came live: the game leaves its battle
   state twenty updates before the results, so C# follows the native list (`debug-timeline.txt`).

**Checks** (on `c000a29e6`): `tools/unity.sh check` ok; the brief's EditMode filter 287 passed / 0 failed
(`editmode-final.xml`; ResultsStolenTests 11); native clippy clean, 889 passed / 0 failed / 4 ignored.

**Live** (x-left, devsave 82, `--battle=6,0,0 --party=00060301020405ff --battle-ui-command=Steal`, 16:9 at 85%
and 150%): 8 runs, each logged `character 6 stole item 0x2025 x1` and `stolen 1, listed 1`. PASS: flee and win,
both looks, 85%; flee at 150%. FAIL: win at 150%, both looks, after the results were right: the self-test's
made-up exchange "shows 4 row(s) of the gear held" (wants 6). The merge-base `ff5e7b1d8` fails the same way
(`base-win-*-150.lines`): not this lane's.

**Stills** (`.scratch/results-stolen/stills/`; runner glm54, the lead views the pictures):
`flee-{rem,cls}-{85,150}-flee-results.png`, `win-{rem,cls}-{85,150}-results-{count,gil-count,done}.png`,
`win-{rem,cls}-85-staged-exchange.png`.

**Not verified**: Mug live (no tool hands a character Mug); 99-count live; pictures.

**Lua**: nothing to expose; a per-frame C#/USS view of native state.

**Follow-ups**: the exchange's 4 rows at 150% (already on `ffxu-dev`); thief portrait instead of name; a battle
begun under 8 updates after another keeps its steals (not live-tested).
