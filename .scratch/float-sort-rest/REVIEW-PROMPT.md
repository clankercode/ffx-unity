# Review and fix B315 float-sort-rest (glm-5.4)

You own the independent review of lane B315 `float-sort-rest`: the worktree
`/data/projects/ffx-unity-wt/float-sort-rest` (branch `lane/float-sort-rest`). The implementer reported
`ready 75dbf6ca0` (report commit 91c99299e); its report is `.scratch/float-sort-rest/REPORT.md`; the brief is
`docs/lanes/briefs/B315-float-sort-rest.md`. The diff is `git diff ffxu-dev...75dbf6ca0` (20 files, +874/-15): ten
float sorts under `Runtime/` moved to `FloatSort`, a `--fx-verify` total logged once more on `Application.quitting`
(`EffectDrawView.Verify.cs`), and `FloatSortTests`, `FloatSortGuardTests`, `EffectDrawVerifyTests`.

You must not read image files. This lane has no visible change.

## Do

1. **Same results.** For each of the ten sites, check the old and new code sort the same range of the same buffer
   in the same order (ascending), with the same `index`/`length` and no off-by-one. Check `FloatSort` against
   Mono's `Array.Sort(float[])` on NaN, ±Infinity, -0/+0 and duplicates: does any caller read a NaN position or a
   zero's sign? If one does, fix it or say why it can't matter. Do the sites still allocate nothing per frame?
2. **The exit hook.** Is `Application.quitting` subscribed at most once per run (domain reload in the editor, a
   second static touch, tests calling it), never when `--fx-verify` is off, and safe if the view never existed?
   Does it log at most one total line per orderly exit? No exception may escape at quit.
3. **The guard test.** Does `FloatSortGuardTests` catch a new `Array.Sort`/`List<float>.Sort` of floats in
   `Runtime/` (add one to a scratch copy, run it, see it fail, remove it)? Does it give false failures on int or
   double sorts, comments or strings? Is its allow-list small and justified?
4. **`ClothFallbackTests` timing.** The report says its two timing tests fail on a loaded machine (2 of 7 runs).
   Read them: is the limit measuring our code or the machine? If the limit is fragile, make it robust (e.g.
   compare against a same-run baseline, or a median of several runs) without hiding a real slowdown, with a test
   that still fails on a deliberate 10× slowdown.
5. Fix what you find, each as its own commit with a test where one fits.

## Checks

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "FloatSort|FireDetector|ClothFallback|EffectAlloc|EffectDraw|Fire|FrameStats|SphereGrid|Foliage|PathRelief|LoopSubdivider|HighDetailCloth"`.
- Live from the head you review (fresh `tools/unity.sh build linux64`, `tools/xleft.sh --host x-left sync`):
  `--selftest-effects-battle --devsave=7 --fx-verify` PASS with exactly one `at the end of the run` total line.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/float-sort-rest-review tools/xleft.sh --host x-left sweep 7 15 27` stays
  exact.

## Finish

Write `.scratch/float-sort-rest/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, the NaN/zero answer, the timing-test answer, checks and follow-ups.

Commit it last (`git add -f` for REVIEW.md only; no logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/float-sort-rest-review`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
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
  - Batch tool calls; never poll in short loops (the model provider rate-limits).
