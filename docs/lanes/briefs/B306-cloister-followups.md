# B306 cloister-followups: three small follow-ups from B301 cloister-shiva's review

B301 `cloister-shiva` landed 1a4a3cd98 (review: land with follow-ups). Its review is in
`/data/projects/ffx-unity/.scratch/landed/cloister-shiva/` (REVIEW.md). This lane does its three follow-ups. They are
small and mechanical; keep each one its own commit with a test where one fits.

## Do

1. **Status page focus leak.** In `unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenu/StatusPage.cs` (around line 170)
   call `FfxuKeys.DisableFocusRecursive(colRightScroll)` like the other columns do. The leak came in with
   64f83d56c and breaks `--selftest-cloister-manual --devsave=7`. Add or extend an EditMode test in the StatusPage
   tests that fails without the call (no focusable element under the right column).
2. **Dev-only self-tests.** Gate `CloisterSelfTest.Install()` and `CloisterManualSelfTest.Install()` on
   `BuildFlavor.IsDev`, the way the other self-tests are gated (find one with `grep -rn "BuildFlavor.IsDev"`).
3. **Settle loop.** Harden the self-test settle loop in `CloisterSelfTest.cs` (around lines 807-813): wait on the
   condition it needs with a deadline and a clear failure message, not a fixed number of frames.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "StatusPage|Cloister|FieldMenu"`.
- Live once: `--selftest-cloister-manual --devsave=7` PASS through `tools/xleft.sh` (x-boss hidden or x-left).

## Report

`.scratch/cloister-followups/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; each item, its commit, its test,
the checks. Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first.
- Work only in `/data/projects/ffx-unity-wt/cloister-followups`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- Players only through `tools/xleft.sh` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloister-followups`; developer
  saves only; clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started. Long jobs in the background, wait on the PID.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
- No images: you don't need to look at pictures for this lane; the self-test's PASS line is the check.
