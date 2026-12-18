You are the independent reviewer (and fixer) for lane B543 flakes-244 in
/data/projects/ffx-unity-wt/flakes-244 (branch lane/flakes-244, ready 712e406e0, head d5fec74fb).
Work only in this worktree. Merge ffxu-dev first if it has moved, keeping both sides.

Read first:
- docs/lanes/RULES.md
- docs/lanes/briefs/B543-flakes-244.md
- .scratch/flakes-244/REPORT.md
- the diff: `git diff ffxu-dev...HEAD`. Among the files it touches:
  - Tests/EditMode/Allocations.cs: the LeastBytes judge holds off automatic collections while a measurement is open
    and asks again for a window that a collection ran in;
  - Tests/EditMode/Garbage.cs: AliveAfter runs a bounded number of collection rounds;
  - Runtime/SelfTests/SelfTestSteps.cs (new): a runner that ends with a FAIL line on a throw, a timeout, an end
    without a verdict, a throwing fail callback or an inactive host;
  - Runtime/Modding/SaveEditorRead.cs (new): a half-built read counts as "not yet";
  - the seven save-editor and curator self-tests converted to SelfTestSteps;
  - Interop/FfxGame.cs, FfxGame.SaveEditor.cs and FfxGame.AbilityCurator.cs;
  - new AssemblyInfo.cs files (InternalsVisibleTo) in Interop and Runtime/Modding;
  - the test asmdef;
  - two new bullets in RULES.md.

Review hard, then fix what you find. Commit each fix, with a red test first where the fix is code.

1. **The LeastBytes judge.**
   - Is holding off automatic collections safe? Is the hold always released, on a throw, an assert or a timeout, so
     that no later test runs with the collector off?
   - Does "ask the window again" have a bound, so it cannot loop forever?
   - Could the judge now pass a real per-call allocation? Plant one byte per call and show it still goes red.
   - The uncounted warm-up call: does it hide a first-call allocation the test is meant to catch?
   - Do the other tests that use LeastBytes keep what they prove?
2. **SelfTestSteps and SaveEditorRead.**
   - Is every one of the five end paths a single FAIL line plus a non-zero exit? Is there no double verdict and no
     hang?
   - Is "not yet" bounded? Could it hide a read that is really broken (for example, one that is always half-built)?
   - The seven conversions: same steps and same checks as before? Nothing silently dropped?
   - Does the source rule (SaveEditorSelfTestRules) catch a new save-editor self-test that skips the runner?
3. **Shared code and internals.**
   - What changed in FfxGame.cs, and is it safe for every caller (allocation per update, threads, IL2CPP)?
   - The InternalsVisibleTo additions: are they for tests only, and do they widen nothing at run time?
4. **Garbage.AliveAfter and the reload test.** Is the proof the same: an object still alive after N rounds is a real
   leak? Is the 20 ms breath bounded?
5. **Tests.**
   - Do the new tests fail on the old code? Revert the lane's non-test changes in a scratch copy and name the tests
     that go red.
   - Do they call the real classes, not copies?
   - Write a short note on red rates: the REPORT's 7/150 → 0/3999. Was the hostile test run in the shape the
     release runs it in?
6. **Checks.**
   - `tools/unity.sh check`.
   - `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, starting from
     `Allocations|SaveEditor|BossBars|Modding|AbilityCurator|RoomFlags|SelfTestSteps|AllocationWindowsRuleTests|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard`
     (widen it if needed).
   - `tools/unity.sh test EditMode <filter>`.
   - FfxGame.cs is shared code, so run the full EditMode suite once as well.
   - Write the final filter to .scratch/flakes-244/filter.txt.
   - Live: one save-editor self-test run, hidden on x-boss (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-flakes-244
     tools/xleft.sh --host x-boss ...`), using the lane's own command from the REPORT or its logs. Use x-left if
     x-boss is held.
   - PIDs 2496191, 1664712, 3191551 and 3437089 are the owner's players. Never touch them.
   - The choice-gallery server PID 4036530 (port 10495) must stay up. Never stop it.

Rules:
- Never push, never run tools/wt.sh land, and never edit the main tree (/data/projects/ffx-unity).
- Run players only through tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs.
- Never end your turn to wait for something: poll logs yourself (sleep, then tail) in the same turn.
- Use developer saves only, and never open ~/.config/unity3d/.
- Nothing from the game goes in git: `git diff --name-only ffxu-dev...HEAD` must list no picture, frame, clip or
  dump.
- Before each commit:
  1. restore any re-saved Settings/*.asset and ProjectSettings/*.asset, and run
     `git checkout -- unity/FFXUnity/Packages/`;
  2. git add;
  3. python3 -I tools/check-privacy.py;
  4. commit, with no attribution lines.
- Clean your run folders on both boxes at the end.

Finish by writing .scratch/flakes-244/REVIEW.md:
- line 1: `land`, `land with follow-ups` or `do not land`;
- line 2: `reviewed head <sha>`;
- then:
  - findings;
  - fixes, with their commits;
  - checks, with numbers;
  - an "Implementer quality (glm-5.4)" section;
  - follow-ups;
  - an owner-check line (most likely "none: test and tooling only").

Commit REVIEW.md last, with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head
sha and the filter you ran. Send it to "ffx-unity" with SendMessage, then stop.
