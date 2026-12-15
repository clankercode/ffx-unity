# Review and fix B394 seagrass-pattern (agy Gemini 4 Neon, high)

You own the independent review of lane B394 in `/data/projects/ffx-unity-wt/seagrass-pattern` (branch
`lane/seagrass-pattern`). The implementer reported `ready c284d014e`; its report is
`.scratch/seagrass-pattern/REPORT.md`; the brief is `docs/lanes/briefs/B394-seagrass-pattern.md`. The diff is
`git diff ffxu-dev...HEAD` (12 files: `Foliage.hlsl`, six flora/grass shaders, `FloraUnderwater.cs`, `FloraBatch.cs`,
`FoliageRules.cs`, `FloraPatternTests.cs`).

The lane's changes: removes the world-space sine stripe from underwater sea grass and kelp (the owner's ~30° diagonal
bands in Baaj bjyt02), gives the blades their own UVs and veins, and decorrelates yaw / sway phase / tint across every
grass and flora kind (new hash, no linear world phase ramps, rotated scatter noise).

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **The owner's bug is gone.** Look at the before/after pictures in `.scratch/seagrass-pattern/` and take your own
   in bjyt02 at the owner's view (devsave 104), both looks. No diagonal or regular banding on sea grass or kelp, from
   two more camera angles too. Say what each picture shows.
3. **Land grass didn't get worse.** The change reaches every grass/flora shader. Compare land rooms before/after
   (mihn00, kami01 or bsil00, one Kilika woods room): the look should be as dense and varied as before, with no new
   pattern, popping, flicker or sway in lockstep. The sweep reported 6.9-9.2/255 mean difference: find what moved
   (expected: grass placement and tint changed by the new hash) and say whether that is only foliage, not the room.
   Classic must be unchanged.
4. **Wind and current still move as a field.** Removing the linear world phase ramps must not make sway look like
   per-blade jitter. Take a short 60 fps clip (land wind and underwater current) and judge it.
5. **Cost.** The report shows main-work p95 2.805 → 4.103 ms in the `+detail` phase while GPU and render stay flat.
   Re-measure (`--foliage-cost`, `--exclusive` ≤300 s) and find whether it is the change (CPU scatter with the
   rotated noise? more instances?) or noise; fix it if it is the change. Per the rules, frame time is work, not the gap.
6. **Tests.** The source-scan tests in `FloraPatternTests` must test behaviour where they can (not only that strings are
   absent); the spectral detector thresholds must not be tuned only to pass.
7. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Foliage|Flora|Underwater|QuitCodes|SelfTestRetapGuard|FloatSortGuard"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/seagrass-pattern-review`, developer saves only.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/seagrass-pattern-review tools/xleft.sh --host x-left sweep 7 15 27`.

## Finish

Write `.scratch/seagrass-pattern/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`),
line 2 `reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f`
for REVIEW.md only, then commit it), then stop. Clean your run folders on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save; never
  load or copy an owner report's saves. Never commit a save.
- Long jobs run in the background; wait on their exact PID and keep working. Don't end your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only via `tools/xleft.sh`; `--exclusive` (windowed runs only) at most 300 s.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
