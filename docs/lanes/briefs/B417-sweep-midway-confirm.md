# B417 sweep-midway-confirm: Move & Sweep never stops to ask again partway through

Owner report, build 197, Remastered, game speed ×3, machine under high load. Read only its text, screenshot,
`map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-15f/reports/2026-12-15_2202_mtgz01/` (Gagazet - Mountain Trail, map 244 `mtgz01`):
   "sometimes during move and sweep, idk why, maybe frame rate issues and system load? (it's high atm), anyway
   someitmes it asks you to confirm the move or move and sweep, but it's an intermediate location / part of an
   existing move and sweep operation."

## What is known

- The screenshot shows the Sphere Grid with the Route & Sweep preview card open again ("Confirm Move (2 S.Lv)",
  "[Z] Move & Sweep") and a red toast "Cursor landed on #95 instead of #96". The report's frame times: main-thread
  p99 38.7 ms, worst 71 ms, 58 fps at the time.
- The toast comes from `Runtime/UI/SphereGrid/SphereGridDriver.cs` (`_expectCursor`): the driver steps the game's
  cursor node by node and checks where it landed. When a step lands short (a slow frame, the game still moving),
  the operation appears to end and the preview card for the remaining route opens as if the player had picked it.
- Earlier lanes: B32 sphere-grid, B348 sphere-grid-labels, B358 sphere-stock, B388 sphere-grid-mouse, B398
  sphere-stop-default (stop before a skipped node).

## Do

1. Find why a step lands short under load (a fixed frame count or time budget per step instead of waiting for the
   game's cursor to settle; input sent while the game is still animating; ×3 speed). Fix the class: every step of a
   multi-step move waits on the game's own state, not on a frame count, at any speed and any frame rate.
2. If a step really fails, retry it a bounded number of times; if it still fails, stop the whole operation with one
   clear toast. Never reopen the confirm card for an intermediate node as if it were a new pick.
3. Tests that fail first: a driver test that delays the cursor by N frames (and lands short once) and checks the
   operation finishes or stops cleanly without a second confirm.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SphereGrid|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sweep-midway-confirm`, developer saves only: a long Move & Sweep
  at ×1 and ×3, and once with the player's frame rate held low (an artificial per-frame delay or `--fps-cap 30`);
  log each step and say whether any confirm card reopened.
