# Review and fix B312 fx-battle-allocs (medium effort)

You own the independent review of lane B312 `fx-battle-allocs`: the worktree
`/data/projects/ffx-unity-wt/fx-battle-allocs` (branch `lane/fx-battle-allocs`). The implementer (agy, Gemini 4 Neon)
reported `ready 14a26c5d4` (report commit 01c1a7255); its report is `.scratch/fx-battle-allocs/REPORT.md`; the brief is
`docs/lanes/briefs/B312-fx-battle-allocs.md`. The diff is `git diff ffxu-dev...14a26c5d4` (12 files, +663/-87):
- `EffectBlend`/`EffectDrawView`: buffers pre-sized (16384 vertices, 32768 indices, dictionaries 128-256), CPU
  `Positions`/`Colours` grown lazily in `Blend()`, `Grow<T>` rounds to a power of two;
- `FallingWaterShapes` and `BodySampler`: an in-place heapsort `SortFloats` in place of `List<float>.Sort()` /
  `Array.Sort<float>`, reused loop/history buffers, separate pools;
- `Tests/EditMode/EffectAllocTests.cs` (8 `AllocCounter` tests).

## Do

1. **Same picture.**
   - The lazy CPU `Positions`/`Colours`: is every reader (GPU path, fx-verify, captures, Lua or dev panels,
     reflections) still given filled arrays when it needs them? Grep for every reader.
   - `SortFloats`: correct for NaN, equal values, length 0/1, and the exact sub-range the old sort covered. Does
     `ScrollOf` give the same result as before for the same input? A small EditMode test against the old sort fits.
   - Reused loop/history buffers: can a stale entry from an older sheet or room survive (room change, look switch,
     camera cut)?
2. **Memory.** The pre-sizing is fixed memory per view and per `EffectBlend`. Add it up (bytes per instance × how
   many instances exist in field and in battle) and say if it's fine. Nothing may grow without bound.
3. **Tests.** Do the 8 tests really fail on the old code (the report's mutations M1-M5)? Run one mutation of your own.
   `GrowRoundsToPowerOfTwoWithHeadroom` must not lock in an arbitrary number.
4. Fix what you find, each as its own commit with a test where one fits.

## Checks

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Effect|EffectDraw|AllocCounter|BenchProbe|PyreSmoke|Fire|FallingWater|FxCapture"`.
- Live from the head you review (fresh player build, `xleft.sh sync`, `--host x-left`): the sweep (3 saves, exact),
  `--selftest-effects-battle --devsave=7 --fx-verify` PASS with 0 mismatches, and one `--probe-alloc` battle run
  (`--bench=battle --devsave=105 --battle=34,0,0`) showing `fx.blend-begin` at 0 B/frame.

## Finish

Write `.scratch/fx-battle-allocs/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks and follow-ups.

No owner check is needed (no visible change).

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:**
  - Only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/fx-battle-allocs-review`.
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
