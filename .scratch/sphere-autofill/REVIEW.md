land with follow-ups

B508 sphere-autofill, independent review (glm-5.4). Lane HEAD 7f13f42f0 (report c16854517), merged with ffxu-dev
14d8279e8 as 505188f02. Review commits on top: ef124a0ac (failing test), 005e65ff2 (fix). Every changed line of
`git diff ffxu-dev...505188f02` read (10 files); no player run.

## The six points

**Key rule: right.**
- Locks are counted over every node of the board, once per search: `FillSearch`'s constructor walks all `NodeCount`
  nodes and does `Locks[level]++` for each lock kind (`SphereGridAutoFill.cs:115-124`). Nothing in it looks at the route.
- An opened lock is no longer a lock. The game writes the plain empty kind for it (`abmap_para_get_special` calls
  `abmap_cheng_panel(1, node)`, `upstream/ffx-rust/crates/ffx-field/src/abmap.rs:2732-2740`) and the planner simulates
  the same (`SphereGridAutoFill.cs:173`), so it is not counted again on the next search.
- A level's locks may be opened only while `Held[level] >= Locks[level]` (`:63`; `Held` is the summed count of the
  key spheres, `:110-114`). Otherwise the lock stays blocked (`_keyLevel[i] = -1`, `:123`), which `Distances` and
  `BestStand` refuse to pass (`:251`, `:272`).
- The game's rule is the same: a key opens only a lock of its level (`abmap_special_effect`, `abmap.rs:2060`: key
  kind 1..4 against lock glyph 0x12, 0x11, 0x00, 0x10, the glyphs `BoardKind.LockLevel` reads).
- A key is spent only for more gains. The keyed plan replaces the plain one only when it lights more nodes (`:70-72`);
  each lock it opens is then dropped in turn and the plan is kept only if dropping that lock costs a gain (`:73-81`).
  `KeysUsed[level]` cannot pass `Locks[level]`: the sim turns every opened lock into an empty node.
- Tests: `AutoFillCountsEvenDisconnectedLocksBeforeSpending` (held = locks, held > locks, held < locks, one lock
  disconnected from the route), `AutoFillKeepsAnOptionalKeyUnlessItBuysAnotherGain`.

**Never spend: an allow list.**
- A use target is an ordinary activator (`_gain[i]`, `SphereGridAutoFill.cs:126-131`) or a key from
  `EvaluateLockActivation`. Predicates: `BoardSphere.IsOrdinaryActivator` (`SphereGridBoard.cs:201`: `Special == 0 &&
  Behaviour == 1 && Range != 0x20`) and `IsKeySphere` (`:202`: `Special` 1..4). There is no deny list to slip past.
- Checked against the real US `sphere.bin` with the two predicates (`.scratch/sphere-autofill/review/sphere_table.py`):
  they admit rows 0-4 only (Power, Mana, Speed, Ability, Luck) and rows 10-13 (the keys). Master (row 9, `Range` 0x20),
  the empty-node fills (rows 14-16 and 21-27), Clear (row 28), Return, Friend, Teleport and Warp (rows 17-20) all fail.
- Test: `AutoFillCannotSubstituteSpecialSpheresOrSpendPastStockAtZeroSlv` adds every special with 99 held and checks
  that only Power and Ability are used.

**Sphere levels: right.** Activating a node costs no S.Lv in this game; travel does (the lane's live run on save 27:
`levels=13 gains=10 cost=13 stops=7`, 10 activations and 7 moves, `stock=True`).
- Every leg is planned with `PlanMove` on the sim, whose `SlvAvail` already lacks the earlier legs (`:152-158`); a leg
  that is not reachable within them ends the plan (`:153-154`).
- `BestStand` only scores stands within `_cost[i] <= Left * 4` and continuations within `cost <= Left` (`:243`,
  `:251`). A travelled leg is rounded up to a whole level before a key stop (`:273`), so a leg split at a lock is not
  rounded twice (`AutoFillChainsKeysAndChargesOneLevelForFourTravelledLinks`,
  `AutoFillDoesNotSplitATravelledLegBeforeItsBestStand`).
- The driver asks the game again: the whole proposed result, price included, is checked at Yes/No
  (`SphereGridDriver.cs:1450-1463`), and the board is stamped against the plan before and after every operation.

**Off-thread planning: right.**
- The snapshot is taken on the UI thread (`CopyBoard`, `SphereGridView.cs:3060-3069`); the worker closure captures
  only the snapshot and the character. `PlanAutoFill`, `FillSearch` and `SphereGridBoard` have no static mutable state
  and call no Unity API on the plan path.
- A stale plan cannot run: the preview closes when the mode or character changes (`:1742`), when the grid closes
  (`:1383`) and on a click on the board (`:2842`); `ConfirmAutoFill` stamps the live board against `Checkpoints[0]`
  and refuses with "Grid changed. Preview Auto-fill again." (`:3143-3153`); the driver stamps again before every
  operation (`SphereGridDriver.cs:1520-1521`).
- A dropped plan leaks nothing: the task has no callback, only `PollAutoFill` reads it; `CloseAutoFill` drops the
  reference (`:3162-3170`). A faulted plan is logged and toasted (`:3082-3088`).

**Driver stops: right.**
- Divergence: before any tap of a pick (`SphereGridDriver.cs:1475-1485`), at Yes/No for a move (`:1450-1463`), after
  every operation (`:1493`, `:1520-1521`). After Confirm the board check is skipped only in ItemsPanel, where the
  driver taps nothing: the operation is Done or failed there (`:1311-1324`).
- Refusal and stop: `RecoverUseAbort` / `RecoverMoveAbort` back the grid out screen by screen and end in Browse with
  one notice (`:1430-1449`).
- Cancel, Esc, Stop and the mouse back button: `HandleEscape` (`SphereGridView.cs:1081-1090`) calls `StopAutoFill`
  (`SphereGridDriver.cs:220-225`); a pick in hand is backed out first. Pause only resets the timers (`:531-533`); the
  grid closing or being blocked cancels (`Cancel()` also clears `Paused`, `:471`).
- What is done stays done (the game has already spent it). No held input is left: `Cancel()` releases the taps and G is
  withheld from the game while held (`SphereGridView.cs:1153`).
- Tests: `AutoFillDriverRefusesDivergenceBeforeItsFirstTap`, `AutoFillDeclinesAnUnexpectedPriceOrRouteBeforeYes`,
  `AutoFillStopWhilePausedBacksOutWithoutUsingTheSelectedSphere`, `AutoFillPausesWithoutTappingAndRechecksStockOnResume`.

**G binding: right.** Keyboard only. `AutoKeyFree` (`SphereGridView.cs:3057-3058`) yields to an FFXU action, a Lua mod
key holder and the player's own game binding; G is used nowhere else in the view; no pad button is taken (the brief
asked for "a key or pad binding").

## Findings

1. **Fixed: an Auto-fill that stops or is refused said "Sweep".** `SweepStopPrefix` (`SphereGridDriver.cs:931-937`
   before the fix at `:927-930`) built every stop and failure notice of a sweep goal with "Sweep stopped (N lit): " or
   "Sweep failed: ", for an Auto-fill too ("Sweep failed: Grid changed during Auto-fill"), while completion already
   said "Auto-fill complete: N activated" (`:1517`). Low severity, but it names another button.
2. **Nit, not fixed: the Stop button now toasts "Cancelled".** `OnStopDriverClicked` (`SphereGridView.cs:3271-3275`)
   calls `HandleEscape`, which toasts "Cancelled" (`:1088`); before the lane the button toasted "Stopped". It also
   covers Move & Sweep. One word either way; left for the owner.
3. **Not run live: the keyed route.** The report says so (no save needed a key). From the game code a key step has the
   same shape as an ordinary activation with a longer wait: the stock goes first (`abmap_try_use_item`,
   `abmap.rs:2622`), the node's kind is written on frame 19 of `AbmapState_ChangingNode` (`:3562-3570`), and that state
   ends like the ordinary `AbmapState_RestoreSaved`, under the same hold word `0x01a8607e`, by putting the saved state
   back (`:3602-3610`; `ffx-prender/src/wp5g.rs:335-347`). The driver waits out `ChangingNode` (`SphereGridDriver.cs:1306`)
   and then takes ItemsPanel or Browse like any use. The kind the game writes for an opened lock is kind 1 in the real
   `panel.bin`, the kind the planner simulates (`_empty`, `SphereGridAutoFill.cs:108-109`), so the checkpoint after
   the key should match. This is reading, not a run.
4. **Not measured: plan time with many openable locks.** The drop-each-key loop restarts at the first lock after every
   drop (`SphereGridAutoFill.cs:73-81`), so k opened locks cost up to about k² searches. Both live boards used no key,
   and a level is only openable while at least as many keys as locks are held, which late in the game is rare. A
   planning task that the player cancels also runs to its end in the background (no cancellation flag).

## Fixes

- ef124a0ac `AutoFillStopsAndRefusalsAreNoticesAboutAutoFillNotSweep` (`SphereGridUpgradeTests.cs:908`): an Auto-fill
  stopped after its first activation must say "Auto-fill stopped (1 activated): ", one refused before its first tap
  "Auto-fill failed: Grid changed since Auto-fill preview". Run alone before the fix it failed with
  "Sweep stopped (1 lit): Stopped by player" (`.scratch/sphere-autofill/review-test-red.log`, 0/1).
- 005e65ff2 `SweepStopPrefix` names Auto-fill when the plan is an Auto-fill (`SphereGridDriver.cs:927-937`); the trace
  line that ends a goal says "auto-fill" there too (`:939-953`). A plain sweep's wording is unchanged (the two
  `AssertSweepStoppedInBrowse(…, "Sweep failed")` tests still pass).

## Follow-ups

1. Owner check: one Auto-fill in the real game on a character who holds at least as many keys of a level as there are
   locks of that level left. Expected: the lock opens and the route goes on. If the game lands somewhere else after
   the change, the run stops cleanly right after the key (key spent, lock open, one notice). Also Stop and Esc mid-run.
2. Measure the plan time on a board where a level has many locks and at least as many keys held; if it is slow, cap
   the drop loop and give the planning task a cancellation flag.
3. Whether the Stop button should toast "Stopped" again (finding 2).
4. Pause is Auto-fill only: the button is shown for Auto-fill (`SphereGridView.cs:2459`), so Move & Sweep still cannot
   be paused from the screen although `TogglePause` would allow it. The brief asked for Auto-fill only.

## Checks (final HEAD 005e65ff2)

- `python3 -I tools/check-test-filter.py "SphereGrid|SphereGridView|SphereGridUpgrade|SphereStock|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  ok, selects all 1 changed test class (the lane added no new class).
- `tools/unity.sh check`: "FFXU compile ok", `CHECK EXIT 0` (`.scratch/sphere-autofill/review-check-final.log`).
- `tools/unity.sh test EditMode "<the same filter>"`: `TEST EXIT 0`, XML root `Passed`, 171/171 (170 + the new test;
  `.scratch/unity-EditMode.pq7cTiC4.xml`, log `.scratch/sphere-autofill/review-test-final.log`).
- Settings, ProjectSettings and `unity/FFXUnity/Packages/` restored before each commit; `tools/check-privacy.py`
  clean on both.
