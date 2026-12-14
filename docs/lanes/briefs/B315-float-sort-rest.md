# B315 float-sort-rest: the last allocating float sorts, and an fx-verify total at exit

## Why

The B312 review (fx-battle-allocs, landed 976ef27a0) left two small code-only follow-ups in `docs/lanes/BACKLOG.md`
(the B312 note):

- (b) `--fx-verify` prints its `ffx fx-verify: N captures, M blended starts, K mismatches` total only every 120
  captures (`Runtime/Effects/EffectDrawView.Verify.cs`). A short self-test (the devsave 7 effects battle) ends before
  the first total, so the check can't say how many captures it compared.
- (c) A few runtime paths still sort floats with Mono's `Array.Sort`/`List<float>.Sort()`, which allocate a comparer
  per call. `Runtime/Effects/FloatSort.cs` (from B312) sorts in place with no allocation.

## Do

1. **(b) A total at the end.** When `--fx-verify` is on, also log the same total line once when the run ends (the
   view's teardown, a self-test's finish, or application quit: pick the hook that every exit passes through, and
   log it only once). Keep the every-120 line as it is. If no capture was verified, the line still prints with 0.
2. **(c) The rest of the float sorts.** Move these to `FloatSort.Sort`:
   - `Runtime/Look/Fire/FireDetector.cs` `MedianInPlace` (`Array.Sort(buf, 0, count)` → `FloatSort.Sort(buf, count)`);
   - `Runtime/Effects/ClothFallback.cs` around line 719 (`proj.Sort(); perp.Sort();` on `List<float>`);
   - `Runtime/Look/ModelDetail/HighDetailClothRetarget.cs` around line 921 (`Array.Sort(dists)` if `dists` is
     `float[]`).
   Grep `Runtime/` (not `SelfTests` or `*SelfTest.cs`, which may keep Mono sorts) for any other `float` sort on a
   runtime path and move it too. Leave int and other non-float sorts alone. `FloatSort` is `internal` in
   `FFXU.Runtime.Effects`; if a caller is in another assembly, say so in the report rather than widening access.
3. **Same results.** A median or percentile must give exactly the values it gave before for the same input.

## Tests

- `tools/unity.sh check`.
- Add EditMode tests:
  - `FireDetector.MedianInPlace` gives the same answer as a reference (copy + `Array.Sort`) on odd, even, 0 and 1
    counts, with repeats; and allocates 0 bytes (use the shared `AllocCounter`, as `EffectAllocTests` does);
  - the fx-verify end-of-run total: drive whatever you hook so the line is logged once with the right counts
    (`LogAssert.Expect`), and not twice.
- `tools/unity.sh test EditMode "FloatSort|FireDetector|ClothFallback|EffectAlloc|EffectDraw|Fire"`.
- Revert each change once and note which test fails.

## Checks (live, x-left)

From your own build (`tools/unity.sh build`, then `tools/xleft.sh sync`):
- `--selftest-effects-battle --devsave=7 --fx-verify` PASS, and the log ends with one `ffx fx-verify:` total line
  with 0 mismatches. Read the flags in `docs/dev-tools.md`.
No pictures are needed (no visible change). Do not read image files.

## Report

Write `.scratch/float-sort-rest/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- then each site changed (file:line), the hook chosen for the total and why, the tests, the mutations and the live
  run's last `ffx fx-verify:` line.

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first.
- Work only in `/data/projects/ffx-unity-wt/float-sort-rest`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/float-sort-rest`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
  - Long jobs run in the background; wait on their exact PID. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it, never break it.
  - Batch tool calls; never poll in short loops (the model provider rate-limits).
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
