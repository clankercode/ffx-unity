ready a2f94e31

# Lane B92 `multipart-battle`

## Root Causes (Evidence)
Both bugs shared one cause: actor byte `+0xdd2` is `STAT_EXIST_FLAG` (ATEL `0x8e`, defeat required to end battle), not visibility or targetability. `m115.bin` (Echuilles's Sinscales, `0x1073`) clears `0x8e` at start (`SetStat(self, 0x8e, 0)`). Live map 282 (`/map/slik/slik11/`) logs confirmed `20:Sinspawn Echuilles(shown=True)` vs `21..24:Sinscale A..D(shown=False,dead=False,inOrder=True)`.
1. **Target list:** `BattleMenuView.cs` and `CtbBar.cs` skipped `!b.Exists || b.Dead`, dropping Sinscales A–D and ignoring the game's cursor lists (`TOBtlMakeTargetTargetBit`: `0x0133d180` party, `0x0133d1d4` monster).
2. **CTB avatars:** `BattlePortraits.cs` (`Sides`, `DrawCell`) and `PortraitSelfTest.cs` skipped `!b.Shown`, leaving Sinscales A–D permanently on `e.Initial` (`"S"`).

## Fixes
- **Native FXBV v5** (`battle.rs`, `ffx_unity_battle.h`, `BattleModel.cs`): extends B80's v4 header to 76 bytes with live party/monster target masks in cursor order and `BattleActive` (`STATUS == 1`). `TargetList` drives `BattleMenuView.cs` and `CtbBar.cs`, listing every allowed target (including `+0xdd2==0` minions and respawns) and never forbidden targets.
- **CTB avatars** (`BattlePortraits.cs`, `PortraitSelfTest.cs`): removed `!b.Shown`; `BlockReason` gates on `GameStateView.Drawn`, active posed model, and ~0.25 s warm-up (initial fallback lasts ~0.25 s while loading).
- **Dev battle win** (`ffxu_request_battle_win`, `StateOverlay.cs`, `BattleWinShortcut.cs`, `docs/dev-tools.md`): `BuildFlavor.IsDev`-only F12 button **Win this battle** and `--battle-win[=N]` call `Native_7034_BtlSetEndForced(2)` cleanly (never edits HP).
- **Lua** (`ModState.cs`, `ModHost.cs`, `ModRuntime.cs`, `docs/modding.md`): exposed read-only `ffxu.state.battlers` (`index`, `name`, `letter`, `enemy`, `dead`, `targetable`); cursor driving and URP CommandBuffer portraits remain in C#.

## Verification (`a2f94e31`)
- **Native:** `tools/native.sh build linux` + `install-unity linux`; `tools/native.sh clippy` (0 warnings); `cargo test --release -p ffx-unity-core --lib battle` (37/37); `--test battle_view` (1/1).
- **Unity:** `tools/unity.sh check` (ok); `tools/unity.sh test EditMode "BattleUiTests|PortraitFramingTests|ModdingTests|GearCompareTests|PortraitOutlineTests"` (**176 passed, 0 failed, 0 skipped**); `tools/unity.sh build linux64` (0 errors). 3-save sweep: not run (battle UI, dev/mod hooks, additive FXBV v5).
- **Live (`x-left`, both looks):** Reached Echuilles via owner's save 69 (Sin's Fin map 61 → `END_FORCED=2` win → map 282) and `--battle=9,1,0`. Passed: Save 69 Remastered (`--multipart-win-first`), Save 69 Classic (`--battle-win=1`), Echuilles direct Remastered & Classic (7/7 CTB avatars 94–100% fill, 5 rows aimed, Sinscales A–D hit `0x200000..0x1000000` across respawn `M=5→4→5→4`), Geneaux `11,0,0` (3/3 parts hit), Tros `4,0,0`. Sin's Fin `9,0,0` verified 7/7 avatars, 4 rows aimed, Sinscales A–C hit.
- **Pictures (`.scratch/multipart-battle/shots/`):** `save69-remastered-{first-target,target-list,aimed,portraits}.png`, `save69-classic-{target-list,aimed}.png`, `echuilles-remastered-acting.png`, `sinfin-remastered-target-list.png`, `geneaux-remastered-target-list.png`, `tros-remastered-target-list.png`.

## Notes & Leftovers
- Two independent code reviews completed; all 14 findings fixed. FXBV is now v5 (compatible with v1–v4).
- Known non-issues: none. All copies of owner's save 69 and remote runs deleted.
- Remaining in `.scratch/multipart-battle/`: `PROMPT.md`, `REPORT.md`, and 10 cited evidence PNGs in `shots/`.
