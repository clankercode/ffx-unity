# B434 evrae-summon-stuck: a summon that cannot finish never hangs the battle, and Load still works from a stuck battle

Owner reports, build 201, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-16b/reports/2026-12-16_0435_hiku15/` (Airship deck, Evrae, map 277 `hiku15`, ×2): "When
   yuna tries to summon here, she enters a running animation and gets stuck. Granted, she isn't meant to be available
   at this point and this happens in the base game too, but can you please have an agent investigate and fix it?"
2. `.scratch/owner-2026-12-16b/reports/2026-12-16_0441_hiku15/` (same battle, stuck): "I tried to load a save from
   here, but it sat on the loading screen for ages (no inputs did anything, but the item shown was spinning) and then
   after like 15s it faded back to the fight with a message like \"battle didn't end\"".

The owner's own save from this fight is off limits. Yuna is in the party there only because the owner edited it in;
make the same state with `--party` or the save editor (B416) on a developer save.

## What is known

- Research (read it first): `.scratch/research/evrae-summon/FINDINGS.md`. Summon placement is position-aware
  (`upstream/ffx-rust/crates/ffx-battle/src/pos.rs` 105-113 and 219-228, `MsGetSummonerPos`,
  `MsSetChrPosAfterSummon`, the post-summon `+0xdea` step in `upstream/ffx-rust/docs/formats/battle.md`). The
  cause is NOT established: a low-confidence guess is that the summoner runs to a summon point this stage lacks.
  The retail game hangs too (owner).
- Report 2's log: `saves: load: code 3, Leave`, then `battle leave: the battle is busy (a command or its numbers);
  ask again ... 59 more times` for 30 s, then `Fail` (`Runtime/Saves/LoadRoute.cs`, B148 load-anywhere). So a hung
  command blocks the load's way out of battle: a second bug.
- `docs/dev-tools.md`: `--battle=F,G,N` and `--party=`; find Evrae's tuple from the battle table for
  `hiku15_00` (don't guess).

## Do

1. Reproduce on a developer save with Yuna forced into the Evrae battle; record what the summon waits for (motion
   end, arrival at a point, an event) with a command-state trace.
2. Fix the shared cause: a summon whose approach point or move can't complete ends (the aeon appears at the
   formation's summon spot) within a bounded time on any stage, without changing normal summons. Census the stages
   that can't host a summon (airship, moving or scripted stages) and say which ones the fix touches. If the honest
   fix is "grey out Summon here with a reason", say why.
3. Load from any stuck battle: when the battle stays "busy" past a bound, the load path takes a safe way out (the
   same teardown as Quit to Start Screen, B418) instead of failing after 30 s; the loading screen shows that it is
   waiting and accepts Cancel.
4. Tests that fail first for the bounded summon and for load-from-busy-battle.

## Checks

- `tools/native.sh clippy` and `tools/native.sh test linux` (native or carried-patch changes);
  `tools/unity.sh check`; `tools/unity.sh test EditMode "LoadRoute|LoadAnywhere|Saves|Summon|Battle|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/evrae-summon`, developer saves only: the Evrae summon (before:
  hang; after: the aeon arrives), a normal summon elsewhere unchanged, Load from the stuck state before/after.

Runner: Opus high (native battle work).
