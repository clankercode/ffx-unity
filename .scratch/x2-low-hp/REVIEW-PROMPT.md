# Review and fix B316 x2-low-hp (agy Gemini 4 Neon)

You own the independent review of lane B316 `x2-low-hp`: the worktree `/data/projects/ffx-unity-wt/x2-low-hp`
(branch `lane/x2-low-hp`). The implementer (another agy session) reported `ready eb7500e89`; its report is
`.scratch/x2-low-hp/REPORT.md`; the brief is `docs/lanes/briefs/B316-x2-low-hp.md`. The diff is
`git diff ffxu-dev...eb7500e89` (11 files, +866/-28): a canonical `Pelvis` bone for split-pelvis rigs in
`native/ffx-import/src/rig.rs` (rig map FORMAT 2 → 3, `Hips` always on the upper spine branch), `CanonicalRig.Pelvis`,
`RigMap.Format`, `RetargetRig.Build` (Pelvis takes game position, `BindDetachedBodyBranches` guard), a `--md-low-hp`
self-test mode and new tests.

The owner's in-game report: FFX-2 Yuna and Rikku's battle poses break at low HP (torso and legs come apart).

## Do

1. **Does it look right?** Look at the lane's pictures and clips yourself (`contact-sheet.png`, `before-shots/`,
   `after-shots/`, `before-lowhp-60fps.mp4`, `after-lowhp-60fps.mp4`), then make your own: FFX-2 data is only on
   x-boss (`--host x-boss --headless`). Check, for both FFX-2 models and the HD field ones:
   - full-HP idle, low-HP kneel / W-sit, and the change between them;
   - at least one attack, a victory pose, KO and one status pose (sleep or stone);
   - Yuna's skirt and the shorts: no stretched or inverted skinning at the waist;
   - nothing stepping at 30 Hz (every move blended).
2. **The class, not the instance.** The report says FFX's own `c002`/`c007` rigs are split-pelvis too, so the fix
   reaches more than FFX-2. Check that:
   - every other person rig is unchanged or better: FFX party in both looks, NPCs, aeons, the high-detail field
     models and the stand-in figures. The rig census (`real_archive_rig_census_meets_spec_targets`) and
     `ModelDetailCensusTests` say how many rigs gained a `Pelvis`; list any rig whose labels changed besides adding
     `Pelvis`;
   - nothing pins or doubles a leg on a rig whose `Pelvis` sits under `Hips`;
   - the FORMAT bump regenerates cached `.rig.json` files cleanly on a player that already has format-2 caches
     (no stale cache read, no crash);
   - mod animation clips (B172 `ClipOverrides`) still work on a rig with the new bone.
3. **`BindDetachedBodyBranches`.** Is the "COG-co-located sibling" test robust, or could it bind the wrong branch
   (a weapon or cloth root at the same place)? Add a test for a decoy root if there's any doubt.
4. **Cost.** The report shows main-thread p95 4.73/6.72 → 4.66/7.68 ms in the swap-on battle bench. Is the p95 rise
   noise or real? Re-measure on x-boss twice each way. Allocations must not grow.
5. **Mutation:** run one of your own (e.g. give `Pelvis` `PositionScale = 1`, or put `Hips` back on the lower
   branch for `x2_c202`) and confirm a test fails.
6. Fix what you find, each as its own commit with a test where one fits. The report's follow-up (Yuna's braid
   draping forward in the deep kneel) is a follow-up unless it is a few lines.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "X2|ModelDetail|Anim|BattleModel|Retarget|RigMap|Cloth"`.
- Live from the head you review (fresh `tools/unity.sh build`, `xleft.sh sync`): the `--md-low-hp` self-test PASS
  on x-boss; `--selftest-model-detail` PASS with FFX-2 on and off;
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-low-hp-review tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Finish

Write `.scratch/x2-low-hp/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, the rigs whose labels changed, cost, checks, follow-ups, and the owner-check
  line.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:**
  - Only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-low-hp-review`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed.
  - Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder (including `FFX2_Data.vbf`), `upstream/`, ffx-rust
  and Steam are read-only; never copy `FFX2_Data.vbf`.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both
  sides).
- Processes:
  - Never `pgrep -f`, `pkill -f` or `killall`, not even read-only. Stop only PIDs you started and recorded
    (`$!`); wait on exact PIDs.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A release build (`tools/release.sh`) may hold the build lock for a while: queue behind it, never break it.
