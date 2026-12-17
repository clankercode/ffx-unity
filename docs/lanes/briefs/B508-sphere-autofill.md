# B508 sphere-autofill: one button that routes a character through the rest of the sphere grid

Owner request (2026-12-17, in chat): late in the game a character has many sphere levels and plenty of spheres, and
the player just wants to fill out the grid. Add a button that picks an intelligent route taking the character through
as many of the remaining nodes as it can, activating them on the way. Locks: when the player holds at least as many
Key Spheres of a level as there are locks of that level still on the grid, the route may open those locks as it
passes. Spending a key then costs nothing, because there are enough for every remaining lock of that level. When
there are fewer keys than locks of a level, the route never opens a lock of that level (the player chooses those
themselves).

## What is known

- The FFXU sphere grid screen: `Runtime/UI/SphereGridView.cs` and `Runtime/UI/SphereGrid/` (Board, Planner, Driver,
  Stock, Regions). Lanes: B32 sphere-grid, B348 labels, B388 mouse, B398 sphere-stop-default, B417
  sweep-midway-confirm, B444 sphere-playback-control (`.scratch/landed/<lane>/REPORT.md` in the main tree).
- The game spends the spheres itself. FFXU only taps the game's own keys through `SphereGridDriver` (paced
  DirectInput taps, never a memory write), so a route is a sequence of Move / activate / key-sphere steps the driver
  already knows how to tap.
- `SphereGridPlanner.PlanSweep(board, chr, target, ...)` exists: a forward sweep to one target that activates every
  basic gain on or next to the route using ordinary activator spheres. It never crosses or opens a lock.
  `PlanStopsPriced` prices the Move stops (sphere levels). `EvaluateLockActivation` checks one lock against the held
  Key Spheres (`BoardSphere.IsKeySphere`, `Special` = lock level 1..4). `BoardKind.IsLock` / `LockLevel` describe
  lock nodes.
- The "Move & Sweep" button (`_btnSweep`, Square) and the driver's `StartSweep` are the pattern to follow.

## Do

1. **Planner (pure, EditMode-tested): `PlanAutoFill(board, chr, ...)`.** It builds a multi-leg route that visits as
   many unactivated basic gains (stats and abilities this character can take with held ordinary activators) as the
   character's sphere levels and sphere stock allow. It is greedy by value per sphere level, with look-ahead, not an
   exhaustive search. Rules:
   - **Locks:** count, per level 1..4, the Key Spheres held and the lock nodes still on the whole grid. Only when
     held ≥ remaining for a level may the route open locks of that level, as a step on the way; otherwise those locks
     block movement as today. A lock is opened only when it lets the route reach more gains than going around it.
   - **Never** use the special spheres the player picks on purpose: Clear, Master, Return, Friend, Teleport, Warp,
     and the empty-node fill spheres (HP/Str/... spheres). Only ordinary activators (Power, Mana, Speed, Ability,
     Fortune), and Key Spheres under the rule above.
   - Respect the sphere levels the character has. The plan says how far it gets and why it stops (out of sphere
     levels, out of a sphere type, nothing reachable).
   - The same output shape as `SweepPlan` where it can (stops, lights, sphere needs, plus key spheres used per level),
     so the preview and the driver reuse what exists.
2. **Driver:** run the plan leg by leg through the existing Move / activate taps, with key-sphere activation as a
   step. Stop cleanly on any surprise (the board read differs from the plan, a refusal, Cancel/Esc from the player),
   keeping what's done. Reuse the sweep progress banner. It must be pausable and stoppable like a sweep.
3. **UI:** an "Auto-fill" button beside "Move & Sweep", with a key or pad binding that doesn't clash. Before it
   runs, show the preview: the route drawn on the board, and a summary like "61 nodes · 54 S.Lv · Power ×20, Mana ×9,
   Speed ×6, Ability ×12 · Lv.1 Key ×3 (have 20, 3 locks left)". Confirm to start. When keys of a level can't be used
   (held < remaining), say so in one line ("Lv.2 locks kept: 4 keys, 6 locks").
4. **Tests that fail first** (EditMode, synthetic boards): the key rule at held = remaining, held > remaining and
   held < remaining; special spheres never used; the route never exceeds the sphere levels; the stop reasons; a
   greedy-quality check on a small board where the obvious nearest-first route is worse; the driver stops when the
   board diverges.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SphereGrid|SphereGridView|SphereGridUpgrade|SphereStock|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (use the real class names; add yours) and `python3 -I tools/check-test-filter.py` on it.
- Live, hidden on x-boss with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-autofill`, developer saves only (a
  late-game save with many sphere levels, e.g. `--devsave=108`): a self-test that opens the grid, plans an auto-fill,
  runs it, and checks the activated count, the sphere levels spent and the stock afterwards against the plan, with
  PASS lines. Pictures of the preview at 1280×720 and 2974×1338.
- Planning cost: the plan for a full late-game board in well under a frame's work, or computed off the main thread.

Runner: gpt-6.3-astra (owner's pick for this one-off); review Opus-medium or glm54; the lead looks at the pictures.
