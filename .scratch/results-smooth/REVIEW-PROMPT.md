# Review and fix B314 results-smooth (agy Gemini 4 Neon)

You own the independent review of lane B314 `results-smooth`: the worktree
`/data/projects/ffx-unity-wt/results-smooth` (branch `lane/results-smooth`). The implementer (another agy session)
reported `ready cf268135e` (report commit 04e3148f2); its report is `.scratch/results-smooth/REPORT.md`; the brief is
`docs/lanes/briefs/B314-results-smooth.md`. The diff is `git diff ffxu-dev...cf268135e` (13 files, +2281/-180):
`Runtime/UI/BattleEndView.cs`, a new `ResultsSizeAnimator`, `ffxu-battle-results.uss`, a `--selftest-results-smooth`
self-test and `Tests/EditMode/ResultsSmoothTests.cs`.

The owner asked for this: "the battle results screen looks stuttery because of the way that characters pop in on the
list when they are included in the results. it should look polished and smooth, nicely animated through any size
change stuff, etc."

## Do

1. **Does it look polished?** Look at the clips and contact sheets yourself (`.scratch/results-smooth/after-*.mp4`,
   `contact-compare-*.png`), then make your own 60 fps clip of a real battle end with members joining (developer save,
   e.g. `--devsave=79 --battle=17,0,1`), both looks. Any frame at the wrong size, a flicker, overlap, text clipped
   while a row grows, a row's contents drawn outside its growing box, or a jerky ease is a finding.
2. **Cost while animating.** The report says main-thread work goes from 2.08 to 4.39 ms mean (p95 2.73 → 6.49 ms)
   while the screen animates, and own allocation 73 → 129 B/frame. Find where that goes (UI Toolkit layout every
   frame? style writes that dirty the whole tree?). Cut what can be cut without losing smoothness: e.g. animate with
   `style.translate`/`scale` or a clip container instead of `height` where layout isn't needed, write a style only
   when its value changes, avoid string or boxing allocations in the per-frame path. Settled must stay 0 B/frame.
   Measure before and after on x-left with `--exclusive`, the same way as the report.
3. **Correctness.** Retargeting mid-animation (a member joins while another leaves), the page change while rows are
   still growing, closing the screen mid-animation, game speed ×2/×4 (animations run on real time: check they don't
   run fast), the window resized while open, Classic look, a 1-member and a 7-member party.
4. **The self-test.** Does `--selftest-results-smooth` really fail on the old code? Run one mutation of your own
   (e.g. snap a row's height) and confirm it fails.
5. Fix what you find, each as its own commit with a test where one fits.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleEnd|Results|Spoils|WonGear|BattleUi|AllocCounter"`.
- Live from the head you review (fresh `tools/unity.sh build`, `xleft.sh sync`, `--host x-left`):
  `--selftest-results-smooth` both looks PASS; `--selftest-results-glass` and `--selftest-drops-3d` PASS;
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/results-smooth-review tools/xleft.sh sweep 7 18 45` stays exact.

## Finish

Write `.scratch/results-smooth/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, the cost before/after your fixes, checks, follow-ups, and the owner-check line.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:**
  - Only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/results-smooth-review`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed. Prefer `--host x-left`.
  - Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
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
