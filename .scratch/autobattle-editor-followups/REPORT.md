ready 0f870debc

**Built**
- (d) `ruleindex.lua`: rules indexed by character and "any"; `Rules.decide` keeps its order and results (fixed seed: 120 profiles, 1,440 turns, 0 mismatches). Auron on 119 rules not his: 125 resumes, 69,698 steps → 7, 11,163; long profiles: 67% of the scan's steps, 27% of its resumes.
- (f) A budget stop is one notice, not two: `ModRuntime.Toast` → `Ui.SayModToast` → `ModStopToast.SayToast`, the box or the feed, never both; a long sentence wraps, never "…".
- (i) `SelfTestGameOver`: a self-test in a lost battle fails at once with `FAIL — game over in battle 88,0,12 (devsave 7)` in 27 s (was the whole timeout).

**Checks**
- On 0f870debc (ffxu-dev dc90e97ef merged): `tools/unity.sh check`: compile ok. `check-test-filter.py`: ok. EditMode `SmartAutobattle|Modding|LuaApi|ModWindows|AllocationWindowsRuleTests|UiOrderTests`: 497 total, 496 passed, 0 failed, 1 skipped.
- Full EditMode on c95310574 (before the last merges): 6700, 6655 passed, 2 failed, 43 skipped, both B523's wall-clock. Alone: `…DefaultProfileNoResume…` (29.7 ms, bound 25) and `BlitzScorersTests.Api21…` (254,480 > 245,760 B) pass: load flakes. `…B523WorstProfile…` (52.3 ms, bound 50) fails alone: 106.6 ms at load 35; B523's, untouched (its evidence: 13.5–126.2 ms).
- Red run (old rule and route back by script): wrap test "a row for every line of it: none is cut away" 22 < 43; routing test "one notice: no row in the pickup feed beside the box" 1 ≠ 0.
- Live on x-left, developer saves (players a8c8af48d, c95310574): editor and defaults PASS, one budget stop.

**Stills** (`.scratch/autobattle-editor-followups/`, from pixels)
- `stop-toast-on.png`: one notice: a box top centre (703×41 px, salmon bar at left) with the whole sentence "Budget burner (B544 check) took too long and was stopped; see Mods › Logs" on one line, no "…"; no bottom pill (0 px; 7,087 before).
- `stop-toast-gone.png` (+6.7 s): the same scene, no box, no pill.

**Known gaps**
- Before the game's UI has its box, a stop still goes to the feed's cut row.
- The index misses in-place edits of a rule's character, id or place, parses each `when` string every turn and adds ~50 steps a rule where every rule is a candidate.
- Other battle self-tests do not use `SelfTestGameOver` yet.

**Lua-first**: the index is Lua in the mod; the toast route and the game-over fail are host C#; nothing new exposed to Lua.

**Next lane**: in-place changes of `app.rules` must call `Rules.reindex`; rule-changing clicks stay under `ModBudget.FreeSteps`.
