ready 6d179da54

# B565 selftest-gameover-all

Every `--selftest*` run now installs one shared game-over watch. A planted party wipe on an ordinary battle FAILs within the run, naming the battle. A normal win of the same battle still PASSes.

## What shipped

- `c2ca9e2a2` plants a self-test party wipe: `lose_battle` sets `END_FORCED=1`, status 2, and releases the script camera. Refused unless the same dev latch as a planted win. `request_battle_lose` also requires `--selftest-wipe`. `RequestBattle` records `LastRequestedBattle`.
- `b00188936` installs `SelfTestGameOverWatch` (marker `selftest-gameover: shared`) for every `--selftest` / `--selftest-...` / `--selftest=...` run. It resets per battle, names the battle from `--battle=` else the last accepted request else `unnamed`, and FAILs with `SelfTestGameOver.Watch`'s line. `--selftest-gameover` is the proof. Census `SelfTestGameOverCensusTests` fails if the marker is missing or duplicated, if the watch is not tied to `SelfTestInput.SelfTestRun`, or if a file opts out (`selftest-gameover: off`).
- `da1b82ce4` declares `ffxu_request_battle_lose` next to the win export.
- `4fa4f2502` plants the wipe on an ordinary battle and keeps asking until the battle is active.

## Choices

- Shared place is a `RuntimeInitializeOnLoadMethod` component, not `GameHost` and not 26 call sites. A new battle self-test gets the watch because it is a `--selftest*` run, not because someone edited it.
- Planted wipe goes through the game's own party-fell end. No HP poke. Asked again for the whole time the battle flag is up (settle 45 frames, then every 20). A cap would stop asking before a slow opening becomes active, and the lose writes nothing until status is 1.
- Proof is a new `--selftest-gameover` check, not a hand edit of an existing self-test. Besaid's ordinary `3,0,0` on developer save 7, not Garuda `8,0,4`: that tutorial never leaves its opening (status stayed 22 for the whole first wipe, so the planted loss was refused). The normal run asks for the win again until the battle flag drops, because a queued win returns before the battle is active and that ask writes nothing.
- Live proofs ran on x-left, hidden. That box has the GPU; x-boss is the fallback when x-left is full.
- Smart Autobattle keeps its own watch. The first FAIL quits; the second is redundant.
- Story losses that never set load code 11 stay null. No silent allowlist.

## Census

Runtime has 96 files mentioning `RequestBattle(`. 89 are `*SelfTest.cs` or `*Test.cs` and the census counts those (floor 20). The other seven are not self-test classes: `BugReports.cs`, `EnemyEditorView.cs`, `StateOverlay.cs`, `FallingWaterPlace.cs`, and the three shadow-harness files. Partial Blitz files are the same class as `BlitzSelfTest.cs`. `PlantedStallSelfTest` does not enter a battle. One shared marker, no opt-out.

## Checks

- native `lose_battle` test: passed (1)
- `FFXU_UNITY_HOST=x-left tools/unity.sh check`: FFXU compile ok
- `tools/check-test-filter.py` then local EditMode `SelfTestGameOverCensusTests`: 1 passed, 0 failed (`EveryBattleSelfTestIsCoveredByTheSharedWatch`)
- first live wipe on `8,0,4`: FAIL was the proof's own stall, not the game-over line. Tutorial never reached status 1. That is why the proof battle is `3,0,0`.
- hidden wipe on x-left, `--devsave=7 --battle=3,0,0 --selftest-wipe`: exit 1. Log `.scratch/xleft/20261220-021712-1656700.log` has `ffx: battle lose: party fell through the game's end-of-battle path (END_FORCED=1)` then `ffx selftest: FAIL (game over in battle 3,0,0 (devsave 7): the party lost it, so nothing more can be checked)`. No PASS. Since start: 13.4 s. The FAIL is the next line after the party-fell log.
- hidden normal run, same battle, no wipe: exit 0. Log `.scratch/xleft/20261220-021755-1683603.log` has `ffx selftest: PASS (battle 3,0,0 won and left)`. No FAIL.
- merge `ffxu-dev`: ancestor at `6d179da54` (includes `44b1974ea`)
- both run folders cleaned
