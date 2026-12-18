You are the independent reviewer (and fixer) for lane B545 lua-eval-followups in
/data/projects/ffx-unity-wt/lua-eval-followups (branch lane/lua-eval-followups, ready 0f4a30d4d, report 08f4b86e3).
Work only in this worktree. Merge ffxu-dev first if it has moved (B534, B539, B523 are landing now), keeping both sides.

Read first: docs/lanes/RULES.md, docs/lanes/briefs/B545-lua-eval-followups.md, .scratch/lua-eval-followups/REPORT.md,
and the diff `git diff ffxu-dev...HEAD` (native ParkJob, LuaEval/ModBudget/ModHost.Eval, the new RequestAnswers drain,
self-tests moved onto it, BattleWinSharedAnswersTests, LuaEvalTests, HostCostTests).

Review hard, then fix what you find. Commit each fix, with a red test first where the fix is code.

1. **Against the brief.** Check each of the five items:
   - paused writes apply where the game parks and never inside an update;
   - the budget stops within 5 ms, `over_ms` is right, and an instruction-limit stop names its limit;
   - session copies are whole up to 65536 bytes, and the cut is marked and logged;
   - one answer drain is shared by every caller. Is any caller still able to steal another's answer? The REPORT says
     answers carry no request id, so an "err" refusal reaches every waiting caller. Is that a real bug (a self-test or
     battle wait treating another caller's refusal as its own)? Fix it in the class if so.
   - The native `ParkJob` path: thread safety, what happens on quit or room change mid-job, and whether a job can
     starve.
2. **The room-warp gap.** `--selftest-room-warp` fails at its first warp on both boxes ("cannot warp while the game is
   paused": bsil00's foliage reveal hold). Find out whether ffxu-dev alone fails the same way:
   - If it does, it's a pre-existing self-test bug. Fix it if small (the self-test should wait out the reveal hold),
     else write it up as a follow-up.
   - Then run one room-graph warp through the shared drain live.
3. **Tests.** Do the new tests fail on the old code? Do they test the real code, not copies? Any allocation per update
   in the drain or the budget check?
4. **Checks.**
   - `tools/native.sh test` and clippy, since native changed.
   - `tools/unity.sh check`.
   - `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` starting from
     `LuaEval|Modding|BattleWin|StateOverlay|AllocationWindowsRuleTests|UiOrderTests|HostCostTests`, widened to any
     self-test you touch.
   - `tools/unity.sh test EditMode <filter>`. Write the final filter to .scratch/lua-eval-followups/filter.txt.
   - Live on **x-left** first (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-lua-eval-followups tools/xleft.sh --host
     x-left ...`), developer saves only: the lua.sh paused-write and budget runs, plus the room warp.
   - PIDs 2496191, 1664712, 3191551 and 3437089 are the owner's players. Never touch them.

Rules:
- Never push, never run tools/wt.sh land, and never edit the main tree (/data/projects/ffx-unity).
- Run players only through tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs.
- Never end your turn to wait for something: poll logs yourself (sleep, then tail) in the same turn.
- Use developer saves only, and never open ~/.config/unity3d/.
- Nothing from the game goes in git: `git diff --name-only ffxu-dev...HEAD` must list no picture, frame, clip or dump.
- Before each commit:
  1. restore any re-saved Settings/*.asset and ProjectSettings/*.asset, and run
     `git checkout -- unity/FFXUnity/Packages/`;
  2. git add;
  3. python3 -I tools/check-privacy.py;
  4. commit, with no attribution lines.
- Clean your run folders on both boxes at the end.

Finish by writing .scratch/lua-eval-followups/REVIEW.md:
- line 1: `land`, `land with follow-ups` or `do not land`;
- line 2: `reviewed head <sha>`;
- then: findings; fixes with commits; checks with numbers; an "Implementer quality (glm-5.4)" section; follow-ups; an
  owner-check paragraph; the paths of any new stills.

Commit REVIEW.md last, with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head sha
and the filter you ran. Send it to "ffx-unity" with SendMessage, then stop.
