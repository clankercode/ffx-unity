# B343 ops-tap-regression: double tap of \ no longer opens the operations menu (blocks build 180)

Found by release 180 (lead, 2026-12-14 21:04). The release check `cameras`
(`--selftest-ops-cameras=quick --devsave=7 --assume-focus`, x-left) fails twice in a row, so it is not noise:
`ffx selftest ops-cameras-quick: FAIL a double tap of \ opened the operations menu`. Build 179 (275a9c74b) passed
the same check. The logs are in `.scratch/ops-tap-regression/release-180-cameras.{summary,log}`.

## What we know

- Since 179, only two lanes changed input: B332 auto-input-unfocused (722087ebd: GameHost auto-input holds, UI views)
  and B333 double-input-speed (20786ae5e: `GameInput.cs` +422 lines: an `InputSystem.onEvent` hook that records key
  transitions per scan code, `CollectSameFrameKeyTransitions`, a changed block/withhold path for keys). B333 is the
  likely cause.
- The menu: `Runtime/Operations/OperationsMenu.cs` `Update()` counts presses of `\` (`FfxuKeys.Pressed` /
  `PressedFree`, `DoubleTap`) and calls `GameInput.WithholdUntilReleased(BackslashScan)` on the second press. The
  self-test (`SelfTests/OpsCamerasQuickTest.cs`, through `SelfTestInput.DoubleTapAndWait`) types two taps on a virtual
  keyboard and waits 5 s.
- Things to check: whether the virtual keyboard is `Keyboard.current` (the new hook skips other keyboards); whether
  the first tap's withhold or block now outlives its release, so the second press is swallowed; whether `FfxuKeys`
  `BlockedKeys` / `IsKeyBlocked` changed meaning; whether `DoubleTap` sees both presses.

## Do

1. Reproduce: bisect, or run the check on builds of 722087ebd^ / 722087ebd / 20786ae5e. Name the cause in the report.
2. Fix it at the cause, keeping B333's goal (double input speed: every press reaches the game once, at any game
   speed). Look for the class: any FFXU double-tap or hotkey that a key withhold, block or the new event path could
   swallow (operations menu, F-keys, `~` room warp, Esc, `[`/`]`), and check them all.
3. An EditMode test that fails before the fix and passes after (a `GameInput` + `DoubleTap`/hotkey sequence).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "GameInput|SelfTestInput|SelfTestRetap|Operations|Ops|InputSpeed|AutoInput|FfxuKeys"`.
- Live on x-left: the failing check exactly as release.sh runs it (`tools/xleft.sh --host x-left run --headless
  --fresh -- --selftest-ops-cameras=quick --devsave=7 --assume-focus`), plus `--selftest-input-speed` (B333's own
  check) and `--selftest-resume-control --devsave=7 --assume-focus`. All must pass.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ops-tap-regression tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

Write `.scratch/ops-tap-regression/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; cause, fix, the class
census, tests, live results. Commit it with `git add -f`, last, and stop. This blocks build 180: be quick but exact.

## Rules

- Read `docs/lanes/RULES.md` first. Work only in `/data/projects/ffx-unity-wt/ops-tap-regression`. Never edit the
  main tree, never push, never run `tools/wt.sh land`.
- Players only through `tools/xleft.sh --host x-left` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ops-tap-regression`;
  developer saves only, never `.scratch/owner-*` saves or `~/.config/unity3d/`; clean the box afterwards.
- Nothing derived from the game goes into git. Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
- Long jobs run in the background; wait on their exact PID. Never end your turn to wait.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
