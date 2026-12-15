# Review and fix B369 gagazet-trial (agy Gemini 4 Neon high)

You own the independent review of lane B369 in `/data/projects/ffx-unity-wt/gagazet-trial` (branch
`lane/gagazet-trial`). The implementer reported `ready dd86f4c21`; its report is `.scratch/gagazet-trial/REPORT.md`
(pictures, ring CSVs and logs beside it); the brief is `docs/lanes/briefs/B369-gagazet-trial.md`. The diff is
`git diff ffxu-dev...HEAD` (10 files).

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **Bug 1034 (flora above water).** The fix adds `FloraUnderwater.SolidOccluder` (opaque non-water triangles over
   the seabed hide under-water flora), removes the `> 450 u` and `!p.Visible` skips from `FoliageRuntime`'s ceiling
   coverage, and marks `mtgz06`/`mtgz07` Indoors. Check:
   - The occluder does not strip flora from real seabeds under overhangs, bridges or floating parts that the
     player sees under water (the census says 35 rooms lose >= 5%: look at its list and the pictures; take your own
     before/after of two or three of those rooms, both looks, and look at them yourself).
   - Removing the two ceiling skips: which rooms change their indoor/ceiling share because of it (not only the
     Gagazet ones)? Hidden parts (`!Visible`) can be off-screen debris or parts the game hides until later; say
     whether counting them is right, and re-run the foliage census to list every room whose wind/indoor class moves.
   - Setup cost of the occluder index on the largest water rooms (the report gives `mtgz06` 48.1 -> 3.0 ms; check one
     big open seabed such as `bsil00`), and no per-frame cost.
   - The fail-first tests really fail without the fix.
3. **Bug 1035 (ring trial).** The lane says drawn = game within 0.01 deg and the unexplained bounces come from the
   game's own `w22` check. Read the CSVs and the w22 reading in the report and judge whether the evidence proves it.
   If it does, the owner check should say so plainly; if not, say what is missing.
4. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Foliage|Flora|CharacterPoseTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gagazet-trial-review`, developer saves only (Room Graph warp is
  fine); look at your pictures yourself.
- If you change product code: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gagazet-trial-review tools/xleft.sh --host x-left
  sweep 7 15 27` exact.

## Finish

Write `.scratch/gagazet-trial/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f` for
REVIEW.md only, then commit it), then stop. Clean your run folders on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Never open `~/.config/unity3d/` or any owner save; never load or copy an owner report's `quick-save/`.
- Long jobs run in the background; wait on their exact PID and keep working. Don't end your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only via `tools/xleft.sh`; `--exclusive` at most 300 s.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
