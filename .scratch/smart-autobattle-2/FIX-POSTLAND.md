# B523 post-land fix (lead, 2026-12-18 16:0x)

B523 landed into ffxu-dev as ea4b40030, a hand merge. ModWindows.cs and BACKLOG.md conflicted with B538, and the
lead kept both sides. After the merge, one test fails every time:

- `FFXU.Tests.ModdingTests.B523WorstProfileOnABigBattleStaysWithinBudgetAndIsFast`
  (SmartAutobattle2Tests.cs:117).
- In the batch 211 run it failed with: "took too long and was stopped; see Mods › Logs (task: over its 4 ms budget)".
  The mod is stopped for its budget.
- Run alone at load 50 it went over its 50 ms wall clock (138 ms).
- Run alone at load 16 it failed with the budget stop again.
- At the lane's own head a6fa82eda (before the merge) it **passes** at load 15.

So something that landed on ffxu-dev since the lane branched (merge base 28f0b4eed, 118 commits) makes this turn go
over the 4 ms task budget. That is a real product bug: the worst profile gets stopped in a real battle.

Changes to the host since the merge base:
- `ModHost.Api35.cs` (+91/-) and `ModHost.Api17.cs`;
- `ModHost.Api2.cs`;
- `ModRuntime.cs` (B547's EncounterMapTracker);
- `ModWindows.cs` (B538 fold);
- `ModUi.cs`.

## Do

1. In this worktree, `git merge ffxu-dev` (now 8350a02fb or later). Keep both sides. Reproduce:
   `tools/unity.sh test EditMode 'B523WorstProfileOnABigBattleStaysWithinBudgetAndIsFast'`.
2. Find the cause. Bisect over the host files, or measure steps per resume before and after. Ask: does a
   per-call cost or step count now land inside the budgeted resume (a native call, an allocation, a string build, a
   window layout)? Or did the budget accounting itself change?
3. Fix the class at the right layer. If a host call got more expensive, make it cheap again. Do not raise the budget
   or loosen the test to pass, and do not shorten the profile. If the cause is a ffxu-dev change that is right on its
   own terms, fix how the two meet, and say which commit and why.
4. Add a red-first test if the cause is not already pinned by the failing one.
5. Checks:
   - `tools/unity.sh check`;
   - `tools/unity.sh test EditMode 'SmartAutobattle|Modding|LuaApi|ModWindows|CaptureFloat|AbilitiesUnlearn|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard'`;
   - check-test-filter.
6. Write `.scratch/smart-autobattle-2/FIX-POSTLAND-REPORT.md`:
   - line 1 `ready <sha>`;
   - the cause, with numbers (steps or ms per resume before and after);
   - the fix and the checks.
   Commit it last with `git add -f`. SendMessage "ffx-unity" the first line and the sha, then stop.

## Rules

- Same as PROMPT.md.
- Work only in this worktree. Never touch the main tree, never push or land.
- Restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/ before each commit, then git add,
  `python3 -I tools/check-privacy.py`, commit.
- Never end your turn to wait. Poll logs yourself.
- x-boss is loaded: run only the tests named here, no full suite.
