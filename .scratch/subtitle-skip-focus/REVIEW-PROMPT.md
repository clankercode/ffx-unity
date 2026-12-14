You are the independent reviewer (and fixer) for lane B322 subtitle-skip-focus in
/data/projects/ffx-unity-wt/subtitle-skip-focus (branch lane/subtitle-skip-focus, ready ad0d3cb51, report 0cdb2b885).
Work only in this worktree. First merge ffxu-dev (it moved: B325, B327, a PoseSelfTest fix); keep both sides.

Read first: docs/lanes/RULES.md, /data/projects/ffx-unity/.scratch/crash-continue.md, the brief
docs/lanes/briefs/B322-subtitle-skip-focus.md and .scratch/subtitle-skip-focus/REPORT.md.
Diff: `git diff ffxu-dev...HEAD` (21 files, ~1,100 lines: GameHost.HoldAutoInput, GameInput.Gates, BackgroundPower,
CutsceneSkip, PauseView, SubtitleScale, UserSettings migration, MessageView, tests).

What the lane claims: subtitles default to 140% (a saved 1.0 moves once via SubtitleScaleVersion); the cutscene skip
keeps going unfocused: FFXU's own taps reach the game, the player's keys stay ignored unfocused.

Review hard, then fix what you find (commit each fix):
1. Input safety: unfocused, no player key or pad input reaches the game in any state (field, battle, menus, name
   entry, minigames, the Esc menu); only FFXU-owned taps pass, and only while the skip (or the hold owner) is
   active. The hold is always released: skip ends, skip cancelled, room change, battle, game over, quit, look switch,
   an exception in the skip, refocus mid-skip. No leak that leaves the game "told active" or the frame cap lifted.
2. Background power: minimized/hidden rules unchanged; the 30 fps cap lift is returned when the skip ends.
3. Subtitles: the one-time 1.0 -> 1.4 migration (new installs, old files, a player who later picks 100% again keeps
   it, --subtitle-scale override); 100% draws exactly as before; 140% fits at 4:3, large Interface scale and in
   battle (B200/B216 placement); no slower path at 1.4; no per-frame allocations (AllocCounter).
4. Tests: the planted-old-rule claims (9 of 12 new tests fail on old rules) hold; add what's missing.
5. Live on x-left (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/subtitle-skip-focus-review), developer saves only:
   `--selftest-cutscene-skip --skip-unfocused` on devsave 6 or 22. You may not read images; judge by logs.
6. Checks: tools/unity.sh check; tools/unity.sh test EditMode
   "CutsceneSkip|SubtitleScale|BackgroundPower|GameInput|TutorialPages|PauseView|SelfTestRetapGuard|UserSettings";
   FFXU_XLEFT_DIR=... tools/xleft.sh --host x-left sweep 7 15 27 stays exact.

Rules: never push, never run tools/wt.sh land, never edit the main tree. You must not read image files. Players only
via tools/xleft.sh --host x-left (windowed). Never pgrep -f/pkill -f/killall; wait on exact PIDs; never end your turn
to wait. Nothing game-derived in git. Before each commit restore re-saved Assets/FFXU/Settings/*.asset,
ProjectSettings/*.asset and unity/FFXUnity/Packages/; git add, python3 -I tools/check-privacy.py, commit, no
attribution. Clean both boxes at the end (--host x-left clean --all, then --host x-boss).

Finish with .scratch/subtitle-skip-focus/REVIEW.md: line 1 `land`, `land with follow-ups` or `do not land`;
line 2 `reviewed head <sha>`; findings, fixes (commits), runs, follow-ups. Commit it with `git add -f`, last, then
send the verdict (line 1 + a short summary) to the team lead and stop.
