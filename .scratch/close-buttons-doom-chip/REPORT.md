ready ebfb208c7

**Cause.** The battle chips drew a status's fixed label and were cached on the status mask alone
(`SensorView.RebuildStatusPills`, `BattleMenuView.TargetStatusStrip.Render`), so the Doom count B375 reads never
showed. The Scan window and the bug report box had keys only.

**Fixes**
- `fa9804ffe`: seams and tests, written first.
- `8e41c4709`: `BattleStatuses.ChipText` gives `Doom (N)` from a 256-string table (plain `Doom` if the count is
  unknown); both chip sites key their redraw on the count. Scan gets `Button.scan-close`, tapping
  `GameInput.ConfirmAction`. The report box gets Save and Cancel, `focusable = false` (B135 holds).
- `aec44be6d`: two SensorTests stayed red: in Unity 6000.3 a `Clickable` runs its own action and sends no `ClickEvent`
  (read with `ikdasm`), so the X is `new Button(ClickScanClose)`, like B31's X. Its layout
  test then showed the X after the name: `.scan-name` now fills the row.
- `ebfb208c7`: that test's name lookup (a class).

**Checks**, `F` being `tools/unity.sh test EditMode "BattleStatus|BattleHud|Sensor|BugReport|Badge"`:
- `fa9804ffe`, `F`: 107 tests, 98 passed, 8 failed: four chip tests (`"Doom (6)"` expected, `"Doom"` shown), two
  report-button tests, two X tests.
- `8e41c4709`, `F`: 107 / 104 / 2 (the X tests). `aec44be6d`, `F`: 108 / 106 / 1 (the layout test).
- `tools/unity.sh test EditMode "SensorOverkillLayout"` on commit B's sheet: 3 / 2 / 1, the X 503 px short of the
  window's right edge (979 expected, 476).
- `ebfb208c7`: `tools/unity.sh check` ok; `F`: 108 / 107 / 0 / 1 skipped (needs the game folder); privacy clean.

**What the tests prove**
- `BattleStatusChipTests` (6): both chip sites read `Doom (6)`, then `Doom (5)` on a tick, allocate 0 B on a steady
  frame and a tick, and show nothing without Doom or counters.
- `SensorTests` (2), `SensorOverkillLayoutTests` (1): the X is in both looks, takes no focus, answers a left click with
  the Confirm tap, stays quiet while the window is down, and is a 28 px square at the window's top right.
- `BugReportTests` (2): help, Save, Cancel in one row, none focusable; the buttons run what Ctrl+Enter and Esc run.

**Not checked.** No player run (small lane): hover looks and a real click are the owner's. Suggested check: "a doomed
battler: chips read Doom (N); Scan's X closes it; Insert: Save and Cancel work." Classic reads `Doom (N)` too.

**Lua.** Nothing exposed: engine views and input stay in C#.

**.scratch**: logs, XMLs, scripts and the sheet copy, kept as review evidence.
