You are the independent reviewer (and fixer) for lane B528 battle-free-cam in
/data/projects/ffx-unity-wt/battle-free-cam (branch lane/battle-free-cam, ready 21a85b524).
Work only in this worktree. Merge ffxu-dev first if it moved, and keep both sides.

Read first: docs/lanes/RULES.md, the brief docs/lanes/briefs/B528-battle-free-cam.md, and
.scratch/battle-free-cam/REPORT.md. Diff: `git diff ffxu-dev...HEAD` (CameraModes, CameraNotice, BattleCameraBar,
BattleFreeCameraSelfTest, OptionsPanel, ffxu-battle.uss, UserSettings, tests). The lead has already checked the
pictures (lit/unlit bar both looks, 1280x720 and 2738x1338 at UI scale 85%): do not redo pictures unless you change
the bar's layout.

Review hard, then fix what you find (commit each fix, red test first where it is code):
1. Item 1: the free-camera-in-battle default and the one-time migration of old settings (BattleFreeCamera false).
   Does it run exactly once, survive a save/load of settings, and leave a user who turns it off afterwards alone?
   Is the command line `--battle-free-camera` still honoured?
2. Item 2: every refusal of F in battle gives a toast that names the setting; no silent refusal path left
   (controls off, menus open, cutscene, paused, Classic look).
3. Item 3: the bar's Free button does exactly what F does (one code path, not a copy): toggle, toast, the same
   hold/no-hold rule (B497 decision still open: F does not hold the battle). Lit state follows the real mode,
   including when Free is left by Auto, a room change, battle end or F7. Reachable by mouse and by the bar's
   keyboard/pad cursor. Label shows the bound key and follows a rebind.
4. Cost: nothing new per update when the bar is hidden; no per-frame allocations (string building for the label,
   class toggles).
5. Tests: do the new BattleCameras/FreeCameraKeys tests fail on the old code and pin the rules (default, migration,
   toast, button toggle, layout census)?
6. Checks: tools/unity.sh check; `python3 -I tools/check-test-filter.py "<filter>"`, then tools/unity.sh test
   EditMode with the lane's filter (.scratch/battle-free-cam/filter.txt) plus StaticTablesGuard. After any code fix:
   one hidden x-boss battle self-test run (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-free-cam, developer saves
   only) as the lane ran it (see REPORT). PID 2496191 / 1664712 are the owner's players; never touch them.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree.
- Run players only via tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs. Never end your
  turn to wait.
- Developer saves only; never open ~/.config/unity3d/.
- Before each commit: restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  python3 -I tools/check-privacy.py; commit. No attribution lines.
- Clean the boxes at the end.

Finish with .scratch/battle-free-cam/REVIEW.md:
- line 1 `land`, `land with follow-ups` or `do not land`;
- line 2 `reviewed head <sha>`;
- then findings, fixes (with commits), checks with numbers, an "Implementer quality (muse-ember-1.1 trial)" section
  (what the lane did well and badly, incl. the two picture rounds), follow-ups, and an owner-check paragraph
  (what the owner should try in the build).
Commit it last with `git add -f`, SendMessage "main" the first line plus the head sha and the filter you ran, and
stop.
