# B524 auto-run-until: Smarter Autobattle runs around in the field until a goal is met

Owner reports, build 231, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-17e/reports/2026-12-17_2128_bika03/` (Sanubia Desert West): "the smarter autobattle plugin should have a mode added called
   \"Auto-run Until\" which, in the overworld, when auto battle is enabled, shows a new window (small, and the player
   can drag it around) with a button that says \"Start\" or \"Stop\" (state dependent), and it will just keep running
   around in circles while active until a condition is met. The conditions can be: None (so run forever), Captured
   All (10/10 for all capturable fiends in that region) ... item count exceeds a threshold ... best left for a
   separate ticket later".

## What is known

- Mod `StreamingAssets/mods/smart-autobattle/`; B464 (profiles/editor) and B523 (budget, auto-revive) also edit it:
  start after B464 lands and merge ffxu-dev often.
- Region captures: B506 arena-helper rewrites the region lists (`Runtime/Modding/ArenaRegion.cs`); use its API, don't
  copy the table.
- Moving the leader: the auto-input / click-to-move paths (B70, B332 `AutoInputHold`) hold game input; walking in a
  circle needs a Lua call that sets the stick (grow the API if none; next free API number at merge time).

## Do (tests first)

1. A small draggable window in the field while auto battle is on: Start/Stop and a condition choice (None, Captured
   all in this region). Stop on the condition, on any menu, cutscene or room change, and on F4 off.
2. Running in a small circle that stays on the walk mesh (no walking into an exit).
3. Item-count threshold: a BACKLOG entry only.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SmartAutobattle|AutoBattle|Modding|LuaApi|ArenaRegion|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- A live x-boss run on a developer save in an encounter field: runs, battles, stops on "Captured all" with a nearly
  done region; stills and a 60 fps clip: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/auto-run-until`.
