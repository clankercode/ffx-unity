land with follow-ups
reviewed head e7b7048b2

# B396 primer-scan-budget: review (Opus, high)

Lane head at the start: ec04c7da7. Two review fixes are committed on top (1225e8ddf, 8ef7f768b). Native code was not
changed.

## Findings

1. **Budget sandbox: a mod could buy unbounded time by looping on host calls (fixed, 1225e8ddf).**
   - B396 moved host work out of the step count. Inside `BeginHost`/`EndHost` no instruction or native step is
     counted, and up to 50 ms of host time a call is credited back to the deadline.
   - A loop whose body is only a host call therefore did almost no counted Lua work. It stayed under `FreeSteps`
     (20,000), and under FreeSteps a call is excused for any time over its deadline (lane B91).
   - Example: `for i = 1, 1000 do ffxu.primers.holding(0x03fffffc, 64) end` with the credit at 0 and a tiny budget
     ran to the end instead of being stopped.
   - Fix: each outermost host call now charges `HostCallSteps = 16` steps, about what the read-only prelude cost before
     B396. Past FreeSteps, the next instruction reads the clock (`_untilClock = 1`), so a loop of host calls meets its
     deadline within one instruction.
   - API 18 `PrimerLast` built its result table in many small host sections. It now runs as one `BeginHost`/`EndHost`,
     so one large scan result stays a few steps. The lane's 5,000-save handler test still passes.
   - Test: `ModdingB396ReviewBudgetTests.AModLoopingOnAHostCallIsStoppedOnceItsHostCreditIsSpent` fails before the fix
     and passes after it. `HostWorkWithinItsCreditStillDoesNotStopAMod` guards the other side.
2. **`ffxu.task`: no per-frame cap across tasks (fixed, 8ef7f768b).**
   - Each task slice had its own budget, but `ResumeTasks` resumed every live task every frame.
   - 8 tasks a mod × N mods × a few ms each could take tens of milliseconds of the main thread every frame.
   - Fix: all mods share one `TaskFrameBudgetMs = 4` per frame. Turns go round-robin (`_taskTurnMod`, `_taskTurn`), so
     every task gets its turn, and at least one slice always runs. `TasksResumedLastFrame` is kept for tests and the
     F12 panel.
   - Test: `ModdingB396ReviewTaskTests.TasksShareOnePerFrameCapAndEveryTaskGetsItsTurn` fails before the fix (24 slices
     in one frame instead of 1) and passes after it.
3. **Checked and correct (no change):**
   - Every `BeginHost` has its `EndHost` in a `finally`, so an error inside a host call can't leave host mode open.
     Re-entry nests by depth, and `End()` resets the depth.
   - `Charge` is skipped in host mode, so a mod can't spend native work through host time.
   - The B62/B91 1 MiB string/table caps and the native-call charges are unchanged. They still run outside host
     sections, and the lane's and B62's attack tests pass.
   - The prelude captures `setmetatable`, `error`, `next` and `ipairs` as locals, so a mod can't replace them to run
     its own code in host mode.
   - Coroutines (tasks) run under the same `ModBudget` debugger, so a task that never yields is stopped at its slice
     budget. The lane's test checks this, and the Slow Poke live run shows it.
   - Stop, reload and quit clear the task list. `TasksGoWithTheirModOverAHundredReloads` uses a WeakReference to show
     nothing is kept over 100 reloads.
   - A task error stops its mod with one log line and no exception storm (`ATaskThatErrsStopsItsModWithOneLogLine`).
   - Lazy primer lists are read-only: `__metatable = false`, and `DenyReadOnly` guards `rawset` and `table.*`.
   - Each read of `last` sees its own scan: changing the saves between reads gives the new answer, and changing one
     list doesn't change another (`TheLazyListsCannotBeChangedAndEachReadOfLastSeesItsOwnScan`).
   - Logs page:
     - The `ModLogBook` ring holds 1,000 lines, and `ModLog` caps lines at 2,000 characters and 50 lines a second.
     - The page rebuilds only when `Version` moves and reuses its line labels. The lane's test shows an open idle page
       allocates 0 bytes, and a closed page does no work.
     - Copy goes to the clipboard. Clear empties the ring.
     - Open log folder works on desktop players and editors only; elsewhere the page shows a note instead.
     - Mouse, keys and pad all work: Up/Down move along the lines, Left/Right along the bar, and Confirm presses a
       button.
   - Toast merge: different text gives two rows; the same text merges (lane test).
   - Migration removes only the old primer-helper entry from `EnabledMods`. An explicit entry in `DisabledMods` stays
     Off.
   - Cost: the 376 ms (534 ms live at 2,204 saves) is `PrimerScanner.ScanAsync` = `Task.Run(Scan)` time on a worker,
     not main-thread time.
     - The mod's side of the Esc › Mods scan was 80 steps. The window scan was 4,641 steps, which includes building
       its rows.
     - No frame hitch comes from the scan itself.

## Fixes

- 1225e8ddf `lane(primer-scan-budget): review: a host-call loop still meets its deadline`: `ModBudget.HostCallSteps`,
  API 18 single host section, 3 tests, docs/modding.md line.
- 8ef7f768b `lane(primer-scan-budget): review: tasks share one per-frame cap`: shared 4 ms frame cap, round-robin,
  3 tests, docs/modding.md line.

## Checks

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Modding"`: 204/204.
- Full gate filter (`Modding|PrimerHelper|LuaApi|ModActionsView|ModLogs|UserSettings|PickupFeed|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`):
  267 passed and 3 failed out of 270.
  - All 3 failures are guard tests that flag files outside B396's diff. They came in with the ffxu-dev merge
    (blitz-top-scorers).
    - `EveryZeroAllocationWindowGoesThroughLeastBytes`: BlitzScorersTests.cs:525, PartyPickerTests.cs:1352,
      ReserveIdleTests.cs:491.
    - `EveryRuntimeQuitGoesThroughSelfTestExitOutsideTheAllowList`: BlitzScorersSelfTest.cs.
    - `NoRuntimeCodeMovesALayerUnconditionally`: BlitzCards.cs:433.
- Before-fix runs: both new failing tests failed on the lane head, as expected.
- Native: not changed, not run.
- Live run, x-boss, player built from 8ef7f768b:
  - Command: `--selftest-primer-helper --devsave=32 --mods --primer-copies=2200`, with
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/primer-scan-budget-review` and developer saves only.
  - Result: **PASS**.
    - Scans: 4 saves in 14 ms; 2,204 saves in 534 ms from Esc › Mods and 874 ms from the window. Primer Helper kept
      running.
    - Slow Poke was stopped plainly with its toast. The Logs page had 7 lines.
    - Learn from saves and Learn all 26 both worked after the cheat-off refusal, and a quick save plus reload kept all
      26.
    - log-scan: 0 exception/error lines.
- Pictures I looked at:
  - `primer-helper-06-logs.png`: Mods › Logs shows the bar (All mods, Copy, Clear, Open log folder), 7 lines with
    times, and the Slow Poke stop line in the error colour.
  - `primer-helper-05-many-window.png`: the Al Bhed Primers window over 2,204 saves shows 8 save rows and
    "... 1578 more saves", the detail line, and the buttons. Nothing overflows the window.

## Merge with ffxu-dev (API 23)

- e7b7048b2 merges ffxu-dev, which was 121 commits ahead. ffxu-dev had already taken mod API 22 for B391's
  `ffxu.equip_marks`, so B396 moved to API 23.
  - `ModHost.Api22.cs` and its `.meta` are byte-for-byte ffxu-dev's.
  - B396's code is now `ModHost.Api23.cs`, with a new `.meta` GUID: `Api23`, `Api23Primers` and `StopApi23`.
  - `ModHost` calls `Api22` at `>= 22` and then `Api23` at `>= 23`. The API 18 lazy primers are gated at `>= 23`.
  - `ModManifest.CurrentApi = 23`.
- Updated to API 23:
  - the bundled Primer Helper mod (`mod.toml` `api = 23`, header comments)
  - the Slow Poke self-test mod
  - the B396 tests (`Api23Toml`), and the `CurrentApi` and Primer Helper manifest asserts
- docs/modding.md: the B396 section is now `## API version 23`, after B391's API 22 section. The three earlier mentions
  now say API 23.
- `UserSettings.cs` keeps both one-time migrations: B396's `ModDefaultsVersion` (Primer Helper default on) and B398's
  `SphereGridStopBeforeSkipVersion`.
- Checks after the merge:
  - `tools/unity.sh check`: compile ok.
  - The full gate filter: **271/271**, with failed=0 and inconclusive=0 in the XML.
  - The 3 guard failures listed above are fixed by ffxu-dev, and none of them recur.
  - Native was not touched.
- `blitz-scorers-cheat`, which also claimed API 23, moves to API 24 (lead's call).

## Follow-ups (for the lead)

1. ffxu-dev's 3 guard failures above: already fixed on ffxu-dev and gone after the merge.
2. Players who explicitly chose Off while Off was the default have no record of that choice. The migration turns
   Primer Helper on for them. This is a known limitation of the old settings format.
3. `Application.OpenURL("file://" + folder)` doesn't escape the path. gio copes with spaces; `#` or `%` in a home
   folder name would break it. Minor.
4. `TaskFrameBudgetMs` is a static field (tests set it). A Settings row could come later if mods need more.
