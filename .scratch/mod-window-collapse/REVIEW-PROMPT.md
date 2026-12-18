You are the independent reviewer (and fixer) for lane B538 mod-window-collapse in
/data/projects/ffx-unity-wt/mod-window-collapse (branch lane/mod-window-collapse, ready 5a6a59701, head efd0979ce). Work
only in this worktree. Merge ffxu-dev first if it has moved, keeping both sides.

Read first:
- docs/lanes/RULES.md
- docs/lanes/briefs/B538-mod-window-collapse.md
- .scratch/mod-window-collapse/REPORT.md
- the diff: `git diff ffxu-dev...HEAD` (ModWindows.cs, ModdingFoldViewTests.cs, the arena self-test, docs)

Review hard, then fix what you find. Commit each fix, with a red test first where the fix is code.

1. **Against the brief.** Every collapsible window in every bundled mod must fold to its title bar alone, not only
   Monster Arena. The lane's census counts 11 windows in 7 mods. Check that:
   - the expanded size comes back on expand;
   - with `remember`, the fold is kept like place and size, across a close/reopen and a game restart;
   - a drag or resize while folded does not lose the expanded size;
   - nothing writes a height on every update.
   Also check the side fix: a resized, never-dragged window no longer reopens at 0,0.
2. **Tests.** Do the ModdingFoldViewTests fail on the old ModWindows.cs? Check by reverting the product change
   locally. Do they test the real window classes, not stand-ins? Is there any allocation per tick?
3. **Checks.**
   - Run `tools/unity.sh check`.
   - Run `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, starting from the lane's filter
     `ModWindow|ModUi|Modding|ArenaHelper|AllocationWindowsRuleTests|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard`.
     Widen it if it needs to.
   - Run `tools/unity.sh test EditMode` with that filter, and write the final filter to
     .scratch/mod-window-collapse/filter.txt.
   - The lane's stills are in .scratch/mod-window-collapse/shots/. The lead has looked at b538-fold-strip.png and it
     is right.
   - You need no new live run unless you change window code. If you do, make one hidden x-boss run with
     `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mod-window-collapse`.
   - PIDs 2496191, 1664712 and 3191551 are the owner's players. Never touch them.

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

Finish by writing .scratch/mod-window-collapse/REVIEW.md:
- line 1: `land`, `land with follow-ups` or `do not land`;
- line 2: `reviewed head <sha>`;
- then:
  - findings;
  - fixes, with their commits;
  - checks, with numbers;
  - an "Implementer quality (glm-5.4)" section;
  - follow-ups;
  - an owner-check paragraph (what the owner can try in a build);
  - the paths of any new stills.

Commit REVIEW.md last, with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head
sha and the filter you ran. Send it to "ffx-unity" with SendMessage, then stop.
