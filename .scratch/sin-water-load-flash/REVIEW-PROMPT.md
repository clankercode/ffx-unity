You are the independent reviewer (and fixer) for lane B527 sin-water-load-flash in
/data/projects/ffx-unity-wt/sin-water-load-flash (branch lane/sin-water-load-flash, ready f86390ec1).
Work only in this worktree. Merge ffxu-dev first if it moved, and keep both sides.

Read first: docs/lanes/RULES.md, the brief docs/lanes/briefs/B527-sin-water-load-flash.md, and
.scratch/sin-water-load-flash/REPORT.md. Diff: `git diff ffxu-dev...HEAD`. The lead looked at the ff-final stills
(0019 first visible frame, 0059 settled): sins00 is drawn whole on its first visible frame. Do not redo pictures
unless you change drawing.

Review hard, then fix what you find (commit each fix, red test first where it is code):
1. Class, not instance: does the prefetch + reveal gate cover every room's first frames (any animated texture
   sequence, not only trxtex), and every way into a room (load, room change, battle return, warp, look switch)?
2. The synchronous `TextureNow` decode inside capture building: 12 ms budget per what (frame? capture?); can it
   stack up across captures in one frame; what happens on a decode failure (remembered, never retried forever?).
   Main-thread cost on an ordinary room change with nothing missing must be ~0; no new per-frame allocations.
3. The reveal hold: can it hang a room (a texture that never loads)? There must be a cap, logged.
4. The REPORT says the "holding ... effect textures are ready" log never appeared: find out whether the gate ever
   holds, and say so with a number.
5. Tests: does SinWaterFirstFramesTests fail on the old code and pin the rule, not one room?
6. Checks: tools/unity.sh check; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` with
   `Water|SinWater|GameFrames|PauseHoldTakeBackGuard|FreeCam|CameraSummaryGuard|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
   (widen it if it misses a changed test class), then tools/unity.sh test EditMode with it; write the filter to
   .scratch/sin-water-load-flash/filter.txt. After any code fix: one hidden x-boss `--selftest-first-frames` run on
   sins00 (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-water-load-flash, developer saves only) as the lane ran it.
   PIDs 2496191 / 1664712 are the owner's players; never touch them.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree.
- Players only via tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs. Never end your
  turn to wait.
- Developer saves only; never open ~/.config/unity3d/.
- Before each commit: restore re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  python3 -I tools/check-privacy.py; commit. No attribution lines.
- Clean the boxes at the end (both run folders, as the REPORT notes).

Finish with .scratch/sin-water-load-flash/REVIEW.md:
- line 1 `land`, `land with follow-ups` or `do not land`;
- line 2 `reviewed head <sha>`;
- then findings, fixes (with commits), checks with numbers, an "Implementer quality (muse-wonder-1.0 trial)"
  section, follow-ups, and an owner-check paragraph (what the owner should try in the build).
Commit it last with `git add -f`, SendMessage "main" the first line plus the head sha and the filter you ran, and
stop.
