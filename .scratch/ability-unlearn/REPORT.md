# B431 ability-unlearn: report

## Evidence
- Native (`native-test-2.log`): core 818/0/2 ignored. 15 `ability_curator` tests; all 15 failed on the stub first (`native-stub.log`). Clippy clean (`clippy-3.log`).
- EditMode, filtered as the brief says plus `BattleWinGate` (`test-4.log`): **316/316**, including `AbilitiesUnlearnTests` (11) and ModdingTests at API 30.
- Live x-left `--selftest-ability-curator --devsave=108`, run `20261216-074818-288080`, **PASS**, exit 0, 0 error lines (`.scratch/xleft/20261216-074818-288080.log`).
  - Tidus Delay Attack unlearned (rows 12→11); stays unlearned after save + load (re-grant seen, cleared); Mods page lists it, locked with cheats off; Learn again works; in battle, unlearn returns `not in battle`, bit unchanged.
- Stills 02-10 are in `.scratch/ability-unlearn/stills/`: the page (02 Rem, 03 Cla, 04 confirm, 05 after) and Mods (06 Rem, 07 Cla, 08 cheats off, 09 learned again).

## Commits
- `7a1d96afb`: native rules, kept set, ABI.
- `af0adc8dc`: API 30, the Abilities page action, and the bundled `ability-curator` mod (off by default), plus docs/modding.md.
- `78b8ddfe8`: the live self-test and docs/dev-tools.md.
- `b659fcd38`: the self-test ends in battle; FFXU.Modding may not call `RequestBattleWin` (guard test).

## Brief items
1. Done: button, Z or pad Square, twice; list in `ffxu.store` (across saves).
2. Done: native rules, tests first.
3. Done: per character, Learn again; `cheats = true` as in the save editor.
4. Done: game text at run time.
5. Done: docs/modding.md API 30; mod.toml description.

## Refusals
- **Battle or a pending battle:** battle uses its own copy of the data.
- **The game holding the block** (Sphere Grid, save screen, room change, cutscene, another menu).
- **Not on the Abilities page:** Attack, Item, Defend, Swap, Escape, fixed commands.
- **Overdrives** (Overdrive cost); Overdrive modes aren't commands.
- **Kimahri's starting Rages (`0x3068`/`0x3069`):** same rule as the save editor.
- **Starting abilities (`ply_save.bin` `+0x3e`):** the tutorials and first battles use them.
- **Last learned ability in its tab:** stands in for "only command in a group".

## Sphere Grid
Only the learned bit changes; the node stays activated. The game re-grants the bit after a load (`MsSetSaveParam` ORs grid totals in); the live run saw it. FFXU clears it again outside battle (test `the_game_regrants_a_grid_taught_bit_and_the_curator_clears_it_again`).

## Follow-ups
- No refused-row still was taken, because all 12 of Tidus's rows were allowed. Still 10 shows the battle-entry shatter; the log is the evidence.
- A player build needs `tools/native.sh install-unity linux` first. A stale plugin turns every edit into "the game refused the list".
