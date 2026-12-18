ready 0f4a30d4d

**Built** (`lane/lua-eval-followups`, ffxu-dev `fd9430826` merged)
1. Paused writes apply where the game parks (native `ParkJob`), no update; inside a long update they wait for it.
2. The budget stops at the first instruction past its deadline; `over_ms` says how late, and an instruction-limit stop names its limit.
3. Session copies are whole up to 65536 bytes; a `"<cut: ...>"` value and a log line say when the cap cut.
4. One answer drain for every caller (`RequestAnswers`); self-tests read with `Take`; a census test finds no `RequestResults()` call under `Runtime`.
5. Live runs on x-boss hidden and x-left.

**Run, and what it printed** (tested tree `113b754d5`)
- `tools/native.sh test`: 1139 passed, 0 failed, 4 ignored; `build` and `install`: exit 0.
- `tools/unity.sh check`: `FFXU compile ok`. `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- `tools/unity.sh test EditMode` (full): 6617 total, 6569 passed, 0 failed, 48 skipped. On `a6ea181ba` one failed: `HostCostTests.OnlyTheBattleWaitReadsTheGamesAnswers` pinned the harness's old `RequestResults()` calls. Fixed.
- `tools/check-test-filter.py` with `LuaEval|Modding|BattleWin|StateOverlay|AllocationWindowsRuleTests|UiOrderTests|HostCostTests`: ok (`HostCostTests` is added to the brief's filter). Client tests: 26, OK.
- x-boss, `tools/lua.sh`: a paused write reads back in the same call (`00905a4d` to `00915a4d` to `00905a4d`), 0 updates over 38 frames. `over_ms` over seven budget runs (20, 50, 2000 ms): largest 1.3. Session of 3000 numbers: `2046 <cut: ...>` and the log line; 100 and 2000 whole.
- x-left: the ssh client answered every call (budget 50: `over_ms` 0.9; the same paused write and cut line).
- ffxu-dev moved to `fd9430826` after these runs (1 commits, 0 source or tool files): merged, not re-run.
**Not working, or not run**
- `--selftest-room-warp` fails on both boxes at its first warp (`cannot warp while the game is paused`): bsil00's foliage reveal hold is still on, and it fails before any request. A room-graph warp through the shared drain was so not run live; the self-test was not run on a ffxu-dev-only build.
- Answers carry no request id: an "err ..." refusal reaches every waiting caller.
- `ms` includes overhead outside the budget; `over_ms` is the check's lateness.

**Next lane**
- `unity test` sat 24 minutes in a futex wait after its editor exited with code 0, holding the machine-wide lock; `tools/unity.sh`'s watchdog ends editors only.

**Lua**: nothing new in the mod API; Lua sees `over_ms` and the cut marker.

**Left in `.scratch/lua-eval-followups/`**: the logs cited above, the probe, chain and patch scripts.
