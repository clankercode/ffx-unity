You are the independent reviewer (and fixer) for lane B535 capture-region-rooms in
/data/projects/ffx-unity-wt/capture-region-rooms (branch lane/capture-region-rooms, ready 43abbfde5, report
2533ce6ae). URGENT lane: owner reports. Work only in this worktree. Merge ffxu-dev first if it moved, keep both sides.

Read first: docs/lanes/RULES.md, the brief docs/lanes/briefs/B535-capture-region-rooms.md,
.scratch/capture-region-rooms/REPORT.md and census-table.md. The owner's reports (text, screenshot, map, snapshot
only; no saves) are copied in .scratch/capture-region-rooms/owner-mcfr02 and owner-mcfr04: read-only reference.
Diff: `git diff ffxu-dev...HEAD` (arena-helper window.lua, CaptureHelperSelfTest, ArenaHelperTests,
ModdingApi41Tests). B506 arena-helper landed on ffxu-dev (ee13e1130) with the jump-map region keying; this lane
deduped onto it and adds "the Regions tab opens on the room's region and follows it until a pick".

Lead's picture check (live2/mcfr00ar.png, 1280x720): the Arena window shows Regions with Macalania highlighted at
the top (0/10), but the region is NOT unfolded: no fiend rows are visible, only the region list. The REPORT says the
room's region "opens picked and unfolded (fiends + captures, zero clicks)". Settle which is true. If the unfold does
not happen on open, fix it; if it does but the still was taken before it, take a new still after it and say so.
Also check that the unfolded region fits (the lane notes the window scrolls at minimum height when unfolded).

Review hard, then fix what you find (commit each fix, red test first where it is code):
1. Every room in the owner's reports: mcfr01, mcfr02, mcfr04 open on Macalania; mcfr03 (no encounters), the lake
   agency and maca01 pick nothing; the Monster Arena itself hides. Does the follow rule behave on a room change
   inside one region (no flicker, no re-unfold fight with a player's scroll), across regions, after a pick (the pick
   sticks), and after close/reopen (follow restarts)? Settings: fresh settings keep the window and counter off.
2. The fix 43abbfde5 (region-hidden check reads the Arena window's pick, not its presence): is the self-test now
   checking the real thing?
3. Cost: window.lua work only on a room change or open, not per frame; no handler left on update.
4. Tests: do the new ArenaHelper/ModdingApi41 tests fail on the old window.lua and pin the follow rule incl. reopen?
   The lane had 1 failure in ModdingTests (TasksGoWithTheirMod GC flake); rerun it alone and say whether it is the
   known flake.
5. Checks: tools/unity.sh check; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` starting from
   `ArenaHelper|ArenaRegion|CaptureHelper|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
   (widen it if it misses a changed test class), then tools/unity.sh test EditMode with it. Write the final filter to
   .scratch/capture-region-rooms/filter.txt. After any code fix: hidden x-boss runs of the lane's region legs
   (devsave 54 mcfr00 and devsave 80 mcfr11) as REPORT describes, with FFXU_XLEFT_DIR=/data/shared/ffxu-runs/
   capture-region-rooms, developer saves only, plus one still of the unfolded region. PID 2496191 / 1664712 are the
   owner's players; never touch them.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree.
- Run players only via tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs. Never end your
  turn to wait.
- Developer saves only; never open ~/.config/unity3d/; never load or copy an owner save.
- Before each commit: restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  python3 -I tools/check-privacy.py; commit. No attribution lines.
- Clean the boxes at the end.

Finish with .scratch/capture-region-rooms/REVIEW.md:
- line 1 `land`, `land with follow-ups` or `do not land`;
- line 2 `reviewed head <sha>`;
- then findings, fixes (with commits), checks with numbers, an "Implementer quality (muse-ember-1.1 trial)" section,
  follow-ups, and an owner-check paragraph (what the owner should try in the build), plus the path of the unfolded
  still for the lead to look at.
Commit it last with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head sha, the
filter you ran and the still's path. Then stop.
