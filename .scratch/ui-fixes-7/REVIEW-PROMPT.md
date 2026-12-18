You are the independent reviewer (and fixer) for lane B540 ui-fixes-7 in /data/projects/ffx-unity-wt/ui-fixes-7
(branch lane/ui-fixes-7, ready 909073b74, report 648bc1d1b). The implementer was MiniMax-M4 on a trial, so judge it
carefully. Work only in this worktree. Merge ffxu-dev first if it has moved, keeping both sides.

Read first:
- docs/lanes/RULES.md
- docs/lanes/briefs/B540-ui-fixes-7.md
- .scratch/ui-fixes-7/REPORT.md
- the diff: `git diff ffxu-dev...HEAD` (7 files, about 545 lines: PcMenuSlider, the Sphere Grid dock and footer
  layout, slider and label layout tests)

The lead has already checked the pictures (.scratch/ui-fixes-7/sheet.png and grid-compare.png). The slider handle is
centred on the track with the fill ending at the handle, and the Grid Stats panel no longer overlaps the node-info
footer, in both looks.

Review hard, then fix what you find. Commit each fix, with a red test first where the fix is code.

1. **Sliders.** Check all eight sliders share one style and behave the same: drag, click on the track, keys, pad,
   mouse wheel, and typing into the value field. Check the min and max ends. Check that nothing else that used the
   old slider look or code changed, and that the source-scan test is sound (no false passes).
2. **Sphere Grid dock.**
   - Does laying it out from the footer's measured height hold up when the footer changes height? Cases: a node with
     long text, a language switch, a UI scale change, a window resize, F7.
   - Is there per-frame layout work or allocation when nothing changes?
   - Can it flicker during the first frame or two, before the footer has been measured?
3. **Tests.** Do the new tests fail on the old code? Is the 8-language census real, or does it only check its own
   stand-in?
4. **Checks.**
   - Run `tools/unity.sh check`.
   - Run `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, starting from
     `PcMenuSlider|SphereGrid|Settings|UserSettings|SubtitleSize|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`.
     Widen the filter if it needs to.
   - Run `tools/unity.sh test EditMode` with that filter, and write the final filter to
     .scratch/ui-fixes-7/filter.txt.
   - After any code fix, rerun the slider and sphere-grid self-tests on x-boss, hidden, on developer save 7, and
     take one after still of each.
   - PIDs 2496191, 1664712 and 3191551 are the owner's players. Never touch them.

Rules:
- Never push, never run tools/wt.sh land, and never edit the main tree.
- Run players only through tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs.
- Never end your turn to wait for something.
- Use developer saves only, and never open ~/.config/unity3d/.
- Nothing from the game goes in git: `git diff --name-only ffxu-dev...HEAD` must list no picture, frame, clip or
  dump.
- Before each commit:
  1. restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/;
  2. git add;
  3. python3 -I tools/check-privacy.py;
  4. commit, with no attribution lines.
- Clean both boxes at the end.

Finish by writing .scratch/ui-fixes-7/REVIEW.md:
- line 1: `land`, `land with follow-ups` or `do not land`;
- line 2: `reviewed head <sha>`;
- then:
  - findings;
  - fixes, with their commits;
  - checks, with numbers;
  - an "Implementer quality (MiniMax-M4)" section: what it got right, what it missed, and how clean the work was;
  - follow-ups;
  - an owner-check paragraph: in Settings › Audio and Interface every slider handle sits on its track and moves the
    same way; in the Sphere Grid with Grid Stats open, the stats never cover the node-info footer, at 4:3 and wide,
    in both looks;
  - the paths of any new stills.

Commit REVIEW.md last, with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head
sha and the filter you ran. Send it to "ffx-unity", then stop.
