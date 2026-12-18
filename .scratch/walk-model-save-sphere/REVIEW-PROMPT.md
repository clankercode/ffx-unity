You are the independent reviewer (and fixer) for lane B541 walk-model-save-sphere in
/data/projects/ffx-unity-wt/walk-model-save-sphere (branch lane/walk-model-save-sphere, ready 14d433292, head
538a772b4). Work only in this worktree. Merge ffxu-dev first if it has moved, keeping both sides. B534
walk-model-physics-2 (also WalkModel.cs) may land just before you: if a conflict comes, keep both sides' behaviour.

Read first:
- docs/lanes/RULES.md
- docs/lanes/briefs/B541-walk-model-save-sphere.md
- .scratch/walk-model-save-sphere/REPORT.md
- the diff: `git diff ffxu-dev...HEAD` (WalkModel.cs, WalkModelTests.cs, the new self-tests, docs)

Review hard, then fix what you find. Commit each fix, with a red test first where the fix is code.

1. **Against the brief.** The walking model must stay the walker through every event that takes control and that is
   not a real scene: talks, chests, save spheres, shops, menus, signposts, battles won. It must hand back to the
   game's model in real story scenes. Check the new rule:
   - the leader found by its last slot when the player flag clears;
   - "a scene is a camera cut or a fade without control, 15 game updates on";
   - "a fade that ends in a room change is an exit".
   Can it misfire?
   - A story scene that starts with no cut or fade (the leader walks under script control): does it keep the walker
     on Tidus's skeleton? That is the class the owner reported before.
   - A short cut inside a talk.
   - A party swap during an event.
   - A load.
   Is 15 updates the same at ×2 and ×4?
2. **The lead's finding.** `stills/final-sphere-1-touch.png` is described as "save-sphere window open", but the
   picture shows Yuna in the wedding dress in Besaid village with no window and no save sphere in view. So the save
   screen and sphere moment were not shown. Retake it so the open sphere window (or the save screen) is on screen with
   the walker still drawn, or say in REVIEW.md exactly why it can't be done. Describe each still in words.
3. **Tests.** Do the new tests fail on the old code? Do they test the real WalkModel rule, not a copy? Any allocation
   per update in the new gate?
4. **Checks.**
   - `tools/unity.sh check`.
   - `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, starting from the lane's
     `WalkModel|Rooms3D|StateView3D|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
     (widen it if needed).
   - `tools/unity.sh test EditMode <filter>`. Write the final filter to .scratch/walk-model-save-sphere/filter.txt.
   - Live: run on **x-left** first
     (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-walk-model-save-sphere tools/xleft.sh --host x-left ...`). Use
     developer saves only. Run the sphere and census self-tests, plus one real story scene hand-back.
   - Sweep `7 15 27` if anything drawn changed.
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

Finish by writing .scratch/walk-model-save-sphere/REVIEW.md:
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
