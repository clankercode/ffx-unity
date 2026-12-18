You are the independent reviewer (and fixer) for lane B524 auto-run-until in
/data/projects/ffx-unity-wt/auto-run-until (branch lane/auto-run-until, merge 82977fa51, report 2b653eb6e). Work only
in this worktree. Merge ffxu-dev first if it moved, and keep both sides. Lane B523 smart-autobattle-2 edits the same
mod (main.lua, mod.toml, docs/modding.md) and is not landed yet; it also bumps the API. Keep your changes out of its
rules/std files, and note the expected mod.toml/API reconciliation in REVIEW.md.

Read first: docs/lanes/RULES.md, the brief docs/lanes/briefs/B524-auto-run-until.md, and
.scratch/auto-run-until/REPORT.md. Diff: `git diff ffxu-dev...HEAD` (API 51 ffxu.loop host side, FieldLoopDriver,
lib/autorun.lua, main.lua, mod.toml, docs/modding.md, AutoRunUntilTests).

Lead's picture check (done; the evidence is in .scratch/auto-run-until/evidence/):
- window_rem.png: window reads well, "Stopped: room change", Bikanel 0/6.
- running_rem.png: Tidus runs across the dunes, state "Running...". Good.
- auto-run-retry.mp4 (60 s): mid-clip a dialogue scene plays ("I forgive you, this time." / "Be good for a while,
  okay?", Tidus close-up) while the window still says "Running...". The brief says a cutscene ends a run at once, and
  lost control pauses it. Find out what happened there. Did the driver keep steering during the scene? Did the
  900-update grace hide a cutscene as "lost control"? Is the label wrong? Fix the class: the run must never feed stick
  input while the game is in a scripted scene, and the label must say what is true (Paused / Stopped: cutscene).
- running_early.jpg and running_mid.jpg read "Stopped: no player control" after only a short run. Check the lost-control
  stop isn't firing on ordinary field moments (camera pans, an NPC barks).

Review hard, then fix what you find (commit each fix, red test first where it is code):
1. Control and scene detection: list every way the game takes control (talk, chest, cutscene, room change, battle
   start/return, Esc menu, save sphere, game over, F4 off, look switch F7). For each, check by code what the run does:
   pause, end, or keep steering. The 900-update grace: is it right for every one, or does it let a scripted beat run
   with stick input held?
2. ffxu.loop API: one owner only, refusals as documented, queued loop_changed events drained outside mod calls, no
   re-entry, no allocation per frame, state reset on room change/battle/load/quit. Can a mod leave the stick held?
3. FieldLoopDriver: the circle planner on the walk mesh (snap, exit margin, FindPath), stuck detection and replanning,
   the leg fallback (never run live; prove it with a test). Can it walk into a room exit?
4. Captured all: proven only in EditMode. Check the Lua reads the same capture counts the game uses (B412 capture
   float / B452 capture count tables), so it stops on the right count.
5. Tests: do AutoRunUntilTests fail on the old code and pin the rules? Also the two toasts the lane says get cut off:
   fix them if they are short work.
6. Checks: tools/unity.sh check; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` starting from
   `AutoRunUntil|Modding|LuaApi|ModWindows|SmartAutobattle|CaptureFloat|AbilitiesUnlearn|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
   (widen it if needed), then tools/unity.sh test EditMode with it. Write the final filter to
   .scratch/auto-run-until/filter.txt. After any code fix, rerun the lane's live run (devsave 62) on x-boss and one
   windowed clip on x-left with FFXU_XLEFT_DIR=/data/shared/ffxu-runs/auto-run-until, developer saves only. PIDs
   2496191 and 1664712 are the owner's players; never touch them.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree.
- Run players only via tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs. Never end your
  turn to wait.
- Developer saves only; never open ~/.config/unity3d/.
- Nothing of the game goes in git: check `git diff --name-only ffxu-dev...HEAD` holds no picture, frame, clip or dump.
- Before each commit: restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  python3 -I tools/check-privacy.py; commit. No attribution lines.
- Clean both boxes at the end.

Finish with .scratch/auto-run-until/REVIEW.md:
- line 1 `land`, `land with follow-ups` or `do not land`;
- line 2 `reviewed head <sha>`;
- then findings, fixes (with commits), checks with numbers, an "Implementer quality (muse-ember)" section, follow-ups,
  an owner-check paragraph (Bikanel desert, F4 on, open Auto-run Until, Start with None: Tidus runs loops and fights;
  open a menu or walk off: it stops; talk to someone: it never steers through the scene), and the paths of any new
  stills.
Commit it last with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head sha and the
filter you ran. Send that to "ffx-unity", then stop.
