# B456 skip-selftest-flakes: the cutscene-skip self-test restart and the host-cost battle at ×4

Two follow-ups from the B443 speed-fixes review (`.scratch/landed/speed-fixes/REVIEW.md`, BACKLOG B443 entry
(b) and (c)). Both are harness problems that predate B443; neither is a product bug as far as is known.

## What is known

1. **Skip self-test cancel/restart flake** (1 run in 3): in `Runtime/SelfTests/CutsceneSkipSelfTest.cs` the restart
   right after a cancel (`ui.Pause.TriggerCutsceneSkipForTest`, l.592/l.623) returned `Ignored`. Likely the cancel
   has not finished (skip state still winding down, or the menu still closing) when the restart is asked.
2. **`7b@N` host-cost battle stalls at ×4** in both modes ("waiting for the battle to start"),
   `Runtime/SelfTests/HostCostTest.cs`. At ×1 it starts. Something in the start wait counts frames or updates in a way
   speed changes.

## Do

1. For each, find the cause from logs first (run the self-test several times; developer saves only) and write it in
   the report. Fix the cause in the harness (wait for the real state, not a frame count); if it turns out to be a
   product bug, stop and say so in the report before changing product code.
2. Tests that fail first where the rule can be pinned in EditMode (e.g. the restart waits until the skip state is
   idle; the battle-start wait is in updates or real time, not frames).
3. Live: the skip self-test passes 5 runs in a row, cancel/restart included; `7b@N` starts at ×1 and ×4.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "CutsceneSkip|HostCost|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/skip-selftest-flakes`, developer saves only.

Runner: glm54 (test tooling).
