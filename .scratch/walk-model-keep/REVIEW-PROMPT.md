You are the independent reviewer (and fixer) for lane B525 walk-model-keep in
/data/projects/ffx-unity-wt/walk-model-keep (branch lane/walk-model-keep, fix 0e3e66e82, merge af89e13f4,
report f243c7354). Work only in this worktree. Merge ffxu-dev first if it moved, and keep both sides. Lane B534
walk-model-physics-2 edits hair/cloth on the same walking model at the same time; keep fixes to the rebuild/re-bind and
scene-gate paths.

Read first: docs/lanes/RULES.md, the brief docs/lanes/briefs/B525-walk-model-keep.md, and
.scratch/walk-model-keep/REPORT.md. Diff: `git diff ffxu-dev...HEAD` (WalkModel.cs IsScene/EndsWalker/IsMinigame,
StateView3D.Walk.cs DecideWalk, Modding/WalkModelSelfTest.cs `event` mode, WalkModelTests.cs, docs/modding.md,
docs/dev-tools.md).

Lead's picture check (done; you can't read images): walk-event-shots/event-chest-end.png (bsil00, Auron after a chest,
"Antidote ×2" toast), kami03-shots/auron-room-162.png (Thunder Plains) and sins04-shots/auron-room-204.png all show the
custom model, not Tidus. Right.

Review hard, then fix what you find (commit each fix, red test first where it is code):
1. The rule: the B483 "revert at the first camera cut after control loss" gate is replaced by "a window open AND a
   present leader playing a non-field motion". Is that the right class? List the transitions it must get right and
   check each by code and by the event log: talk, chest, moving platform, room change, battle return, look switch (F7),
   cutscene start and end, save/load, game over, Esc menu, mini-games (Jecht Shot, lightning dodging, chocobo, blitzball,
   airship). Where can it now FAIL to hand back to the story's leader (a scripted scene drawn with the custom model on
   Tidus's skeleton)? The lane accepts "leader hidden or field-table move with a window open" as a trade-off: is any
   common story scene in that class? Use the field/motion tables, not guesses.
2. IsMinigame: reason 10 (LightningReason) now counts as plain walking; reasons 1-9 still hand back. Is 10 only the
   Thunder Plains dodging state, or does it cover anything that needs the game's own model? Check the native reason
   enum and its writers.
3. DecideWalk now reads message/motion state while the leader actor is absent: any null/stale-read path, any per-frame
   allocation, any state that outlives a room or battle?
4. Tests: do WalkModelTests fail on the old code and pin the rule (scene needs both; reason 10 vs 1-9; EndsWalker
   needs no control + same room)? The self-test `event` mode: is it behind its flag, zero cost in normal play?
5. Mod contract: docs/modding.md says status meanings are unchanged; does the bundled walk-model mod still read right?
6. Checks: tools/unity.sh check; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` starting from
   `WalkModel|Rooms3D|StateView3D|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
   (widen it if needed), then tools/unity.sh test EditMode with it. Write the final filter to
   .scratch/walk-model-keep/filter.txt. After any code fix: the lane's x-boss event run (devsave 6), the kami03 jump
   (devsave 53) and the cutscene run (devsave 71), plus the sweep `7 15 27` on x-left, with
   FFXU_XLEFT_DIR=/data/shared/ffxu-runs/walk-model-keep, developer saves only. PID 2496191 / 1664712 are the owner's
   players; never touch them.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree.
- Run players only via tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs. Never end your
  turn to wait.
- Developer saves only; never open ~/.config/unity3d/.
- Nothing of the game goes in git: check `git diff --name-only ffxu-dev...HEAD` holds no picture, frame or dump.
- Before each commit: restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  python3 -I tools/check-privacy.py; commit. No attribution lines.
- Clean both boxes at the end.

Finish with .scratch/walk-model-keep/REVIEW.md:
- line 1 `land`, `land with follow-ups` or `do not land`;
- line 2 `reviewed head <sha>`;
- then findings, fixes (with commits), checks with numbers, an "Implementer quality (muse-ember)" section, follow-ups,
  an owner-check paragraph (pick Auron or Yuna as the walking model; in Sin sins04 open a chest and ride a moving
  platform, change rooms; on the Thunder Plains walk and dodge; the custom model stays; a story scene still shows the
  game's leader), and the paths of any new stills.
Commit it last with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head sha and the
filter you ran. Send that to "ffx-unity", then stop.
