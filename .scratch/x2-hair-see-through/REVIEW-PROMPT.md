# Review and fix B336 x2-hair-see-through (agy Gemini 4 Neon, high)

You own the independent review of lane B336 `x2-hair-see-through`: the worktree
`/data/projects/ffx-unity-wt/x2-hair-see-through` (branch `lane/x2-hair-see-through`). The implementer reported
`ready 4a5bc91eb`; its report is `.scratch/x2-hair-see-through/REPORT.md`; the brief is
`docs/lanes/briefs/B336-x2-hair-see-through.md`. The diff is `git diff ffxu-dev...4a5bc91eb` (16 files, +262/-11): a
general two-pass rule for ordered character alpha cards (opaque `FFXU_CardCore` depth-writing core, then a blended
non-depth-writing fringe), census over the 4 FFX-2 models (42 cards).

## Do

1. **The rule as a class.** Check `ClassicMaterials.UsesTwoPassCard` against every character model, not only FFX-2:
   FFX characters, HD faces/hair (B158/B225/B245), lenses, cloth, post-transparent and Classic. Nothing that drew
   right before may change; list what the rule now catches and the verdict for each.
2. **Pass order and consumers.** The core pass vs SSAO / depth-normals / outlines / see-through fade (B104/B115) /
   shadows / reflections (B204 mirror) / portraits and party picker / ActorFader fades: no holes, no doubled
   fringes, no dark halos, fades still fade both passes together.
3. **Cost:** an extra pass per card; measure main/GPU on a scene with several FFX-2 models (party picker, bvyt05)
   both looks; 0 B/frame.
4. Look at the pictures yourself (bvyt05 and the party picker, both looks, zoomed crops of hair edges).
5. Fix what you find, each fix as its own commit with a test where one fits. Tests must fail before a fix.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "ModelDetail|X2|Hair|Retarget|Cloth|LookSwitch|Backface|Shadow|ActorFade|PartyPicker|BattlePortrait"`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-hair-see-through-review tools/xleft.sh --host x-left sweep 7 15 27` exact.
- A progress build may hold the build lock: queue behind it.

## Finish

Write `.scratch/x2-hair-see-through/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, cost, follow-ups and the owner-check line.

Commit it last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait. If a turn
  ends on a server error, carry on from your notes.
- **Players:** only through `tools/xleft.sh` with `--host x-left` (or `--host x-boss`) and
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-hair-see-through-review`; developer saves only; never `.scratch/owner-*`
  saves or `~/.config/unity3d/`; windowed; clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
