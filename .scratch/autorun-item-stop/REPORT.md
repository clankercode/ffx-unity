blocked 22a2579a6

# Lane B564 autorun-item-stop: REPORT

Code is complete and committed; nothing is compiled, tested, built or run. From 20:28 the machine stayed
under the rule's 10 GB gate (3 to 8 GB free, swap full). The background waiters were stopped by Claude Code's
memory-pressure reaper at about 21:20 and not restarted (its note: when asked).

## What was built (five commits after a80e0c8c7)

- a3771155e host: `ModRuntime.MixInventoryWanted`. The bag is re-read every game update while a mod handles
  `mix_changed`, otherwise as before; loot after the battle flag fell was news only at the next battle.
- e843dca72 mod: Auto-run Until's third condition, Item count. Rows: the watched item, Stop at 1..99 with
  -10/-1/+1/+10 tabs, a Find line, a picker of every named item (held first). The run ends when the count
  reaches the goal, on `mix_changed` and after `battle_end`, never per frame. Kept in the store.
- ceccd21fe tests: AutoRunItemStopTests (12) and one more in AutoRunUntilTests.
- 643ba6720 live self-test `--selftest-auto-run-until=item`.
- 22a2579a6 docs/modding.md.

## Commands and results

- `python3 -I tools/check-privacy.py` before each commit: clean.
- `python3 -I tools/check-test-filter.py "<filter>"` on the committed tree: ok. Filter: `QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|AutoRun|Modding|ModHost|MixTracker|SmartAutobattle|FieldLoop|SceneHold`.
- `git merge ffxu-dev`: up to date.
- Not run, all behind the gate: `tools/unity.sh check`, `tools/unity.sh test EditMode "<filter>"`,
  `tools/unity.sh build linux64`, the x-boss run.

## Decisions and why

- No text field in the window API: typing goes through `on_key`; the keys still reach the game.
- The picker is every named item: drop tables are not exposed to Lua.
- A condition that holds at Start ends the run at once.

## Not verified

- Nothing is verified by execution: no compile, no Lua run, no test, no player.
- Fixed by reading: key names are the Input System's (`Digit1`, `Keypad1`, `KeypadMinus`).
- Unjudged: 112 picker cards and four tabs in a 240 px window.

## What the next lane needs

- With 10 GB free: the three commands above, then `tools/xleft.sh --host x-boss sync` and
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/autorun-item-stop tools/xleft.sh --host x-boss run --headless --fresh --timeout 620 --mute -- --devsave=64 --mods --selftest-auto-run-until=item --selftest-timeout=620 --auto-run-shots=shots --mods-alloc-log`.
- Mode `item` watches the default item at goal = stock + 1; the stock comes by loot, or by a field grant
  after two resumed battles or 90 s.
- Stills to look at: `item_window_rem.png`, `item_stopped_rem.png`.

## Left in .scratch/autorun-item-stop

- PROMPT.md, chain.sh, chain.status (the wait as measured), REPORT.md. No run folders.
