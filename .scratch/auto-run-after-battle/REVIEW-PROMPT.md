You are the independent reviewer (and fixer) for lane B553 auto-run-after-battle in
/data/projects/ffx-unity-wt/auto-run-after-battle (branch lane/auto-run-after-battle, ready 3e8e5b06a, head d4187a8b1).
Work only in this worktree. Merge ffxu-dev first if it has moved, keeping both sides. Expect B523 smart-autobattle-2
(ea4b40030: ModWindows, smart-autobattle Lua) to be on ffxu-dev already.

Read first:
- docs/lanes/RULES.md
- docs/lanes/briefs/B553-auto-run-after-battle.md
- .scratch/auto-run-after-battle/REPORT.md
- the diff: `git diff ffxu-dev...HEAD`. It touches:
  - SceneHold.cs (BattleResultsOpen, RoomAdvance)
  - ModHost.Api51.cs (PollLoop, LoopStart)
  - FieldLoopDriver.cs, ModState.cs, ModRuntime.cs
  - AutoRunUntilSelfTest.cs, AutoRunUntilTests.cs
  - docs/modding.md

Review hard, then fix what you find. Commit each fix, with a red test first where the fix is code.

1. **Against the brief.** Auto-run Until must survive every won battle: the results page (skipped or waited for),
   the battle-map tail and the return to the field. It must still end on a real room change, a menu, F4 or a real
   cutscene, and every end must say why.
   - Is `SceneHold.BattleResultsOpen` the same rule every caller uses?
   - Does making the results page "not a menu" in `ModState.Menu` change any other mod that reads `menu` (grep the
     mods in StreamingAssets/mods)?
   - `RoomAdvance` freezes room tracking on any non-field level. Can a real room change be missed? Cases:
     - a battle that ends in a different field room (a story battle, a scripted move after a battle);
     - game over;
     - fleeing;
     - a load during a battle.
   - What happens on a battle lost, an escape, and a chest gear-exchange page?
2. **The lead's finding.** Both live stills (`.scratch/shots-off/window_rem.png`, `.scratch/shots-on/window_rem.png`)
   show the window state "Stopped: room change". Confirm from the run logs that this is the self-test's deliberate
   genuine-end leg, not a battle tail read as a room change. If you can't tell, retake one still mid-run (state
   Running, after at least one resumed battle) on x-left. Describe each still in words.
3. **Tests.**
   - Do the new tests fail on the old code? Revert the two fix commits in a scratch copy and name the tests that go red.
   - Do they call the real SceneHold/ModHost rules, not copies?
   - Is there any allocation per update in PollLoop or the toast/log path? Check that the toast string is built only
     on the end edge.
4. **Checks.**
   - `tools/unity.sh check`.
   - `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, starting from the lane's
     `AutoRun|FieldLoop|ModHost|Modding|WalkModel|AutoBattle|AllocationWindowsRuleTests|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard`
     (widen if needed).
   - `tools/unity.sh test EditMode <filter>`. Write the final filter to
     .scratch/auto-run-after-battle/filter.txt.
   - Live on **x-left** first
     (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-auto-run-after-battle tools/xleft.sh --host x-left ...`, developer
     save 64, the lane's self-test), if anything you fixed changes behaviour. Use x-boss (hidden) only if x-left's
     slots are full.
   - PIDs 2496191, 1664712, 3191551 and 3437089 are the owner's players. Never touch them.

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

Finish by writing .scratch/auto-run-after-battle/REVIEW.md:
- line 1: `land`, `land with follow-ups` or `do not land`;
- line 2: `reviewed head <sha>`;
- then:
  - findings;
  - fixes, with their commits;
  - checks, with numbers;
  - an "Implementer quality (muse-ember)" section;
  - follow-ups;
  - an owner-check paragraph (what the owner can try in a build);
  - the paths of any new stills.

Commit REVIEW.md last, with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head
sha and the filter you ran. Send it to "ffx-unity" with SendMessage, then stop.
