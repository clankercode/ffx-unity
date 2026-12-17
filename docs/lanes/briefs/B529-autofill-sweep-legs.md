# B529 autofill-sweep-legs: Auto-fill gets every node Move & Sweep would

Owner reports, build 235, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-18a/reports/2026-12-18_0000_nagi04/` (Sphere Grid, Yuna, auto-fill running, ×2):
   "autofill sometimes skips over some nodes. like it'll go past them, even though sweep and fill would get them.
   maybe it'd be a good idea to take the autofill plan and do it in chunks using sweep and fill?"
2. `.scratch/owner-2026-12-18a/reports/2026-12-18_0001_nagi04/`: "uh by sweep and fill i meant Move & Sweep."

## What is known

- B508 sphere-autofill (landed 44c504858; `.scratch/landed/sphere-autofill/` in the main tree):
  `Runtime/UI/SphereGrid/SphereGridAutoFill.cs` plans a multi-leg route greedily by value per sphere level.
  `SphereGridPlanner.PlanSweep(board, chr, target, ...)` (Move & Sweep) is a forward sweep to one target that
  activates **every** basic gain on or next to the route. The auto-fill legs evidently don't take that
  "everything on or next to the leg" pass, so nodes it walks past stay dark.
- The screenshot shows auto-fill running ("Sweeping to #649 · Step 2/6 · Activating Ability") with lit and dark nodes
  near Yuna's path.
- Driver: `SphereGridDriver` taps the game's own keys and stamps the board before and after each operation.
  B417/B444 cover Move & Sweep's confirm and playback.

## Do

1. **Reproduce first, as a test.** Build a board (from a developer save's snapshot or a synthetic board) where an
   auto-fill leg passes a reachable, affordable gain that `PlanSweep` to the same leg target would activate. Write a
   failing test: no auto-fill leg may leave a gain that `PlanSweep` over the same leg would take.
2. **Build auto-fill out of Move & Sweep legs,** as the owner suggests. Auto-fill picks the leg targets (keeping
   its value-per-level choice and the B508 lock/key rules), then runs each leg with `PlanSweep`'s activation pass, so
   every gain on or beside the leg is taken when affordable. Re-plan the next leg from the board after each leg; the
   driver already stamps the board.
3. **A census over real boards:** for every developer save with a sphere grid and every party member, count the
   gains left on or next to the auto-fill route that Move & Sweep would take. It must be 0.
4. Keep B508's rules: allowed spheres only, keys only under the held ≥ remaining rule, stop reasons, no UI-thread
   planning, Stop/Pause.

## Checks

- `tools/unity.sh check`; `python3 -I tools/check-test-filter.py "<filter>"`, then `tools/unity.sh test EditMode
  "SphereGrid|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"` (use the real class
  names check-test-filter gives).
- Live: one hidden x-boss auto-fill on a developer save with many sphere levels
  (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/autofill-sweep-legs`), with before and after pictures of the grid around
  the route. The lead checks them.
- Plan time for a full late-game board, before and after (it runs off the UI thread, but say how long it takes).
