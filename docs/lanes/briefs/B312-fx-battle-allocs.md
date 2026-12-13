# B312 fx-battle-allocs: no managed allocation in the battle effects path

## Why

The B302 review (x2-models, landed db3211e56; `.scratch/landed/x2-models/REVIEW.md` in the main tree, follow-up 1)
measured battle GC with `--probe-alloc`. The effects spans allocate every battle frame. This is not in B302's
code; it was there before.
- `fx.blend-begin` allocates 128 B/frame with the x2 swaps off and 202 B with them on.
- `fx.tick` allocates 192 B/frame with them off and 269 B with them on.

A steady allocation every frame means periodic GC hitches. The goal is 0 B/frame in both spans in battle, field
and the opening, without changing what is drawn.

## Do

1. **Measure first.** Run a battle with `--probe-alloc` on x-left. Read `docs/dev-tools.md` for the flag, and for a
   battle self-test with a cost or `cost spans` line (e.g. devsave 7 with `--battle=8,0,4`, or the B302 note's
   `--devsave=105 --battle=34,0,0`). Write down the per-span bytes. Then narrow it down: `BenchProbe` spans can be
   nested, so add finer temporary spans inside `fx.tick` and `fx.blend-begin`
   (`Runtime/Effects/EffectDrawView.Rendering.cs` and the code they call) until each allocation site is named.
   Typical causes: closures or lambdas capturing locals, LINQ, `foreach` over interfaces, boxing (enums as keys,
   struct to interface), string building, `new List`/arrays per frame, `params` arrays, `GetComponents`,
   `Mesh.vertices`-style getters that copy.
2. **Fix each site**: pooled or reused buffers, cached delegates, non-allocating Unity APIs. Fix the class, not the
   instance: grep the rest of `Runtime/Effects/` for the same pattern and fix it there too.
3. **Pin it.** Add an EditMode test with the shared `AllocCounter` (lane B133) for each fixed path you can drive in
   EditMode, so that putting the allocation back fails a test. Revert each fix once and note which test fails.
4. **No change in the picture or timing.** Effects must look the same: run the field sweep (3 saves, exact) and one
   battle look check from `docs/dev-tools.md`. Main-thread `fx.tick` time must not get worse (mean and p95, same
   box, same run length).

## Tests

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Effect|EffectDraw|AllocCounter|BenchProbe|PyreSmoke|Fire"`.
- Live on x-left from your own build (`tools/unity.sh build`, then `tools/xleft.sh sync`): the battle
  `--probe-alloc` run before and after (both spans at 0 B/frame, or name each byte left and why), one field run with
  `--probe-alloc`, and the sweep.

## Report

Write `.scratch/fx-battle-allocs/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- then each allocation site found (file:line, bytes/frame, cause), its fix, the before/after bytes per span,
  the mutations and which test failed, the sweep and the cost numbers.

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first.
- Work only in `/data/projects/ffx-unity-wt/fx-battle-allocs`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/fx-battle-allocs`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed, only for the cost runs.
  - Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
  - Long jobs run in the background; wait on their exact PID in the foreground. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it, never break it.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
