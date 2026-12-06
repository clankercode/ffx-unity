# ops-help: the Operations menu's line drew over its rows

**Cause.** `OperationsMenu.Build` put the rows (a MenuList) and the line under them (`OperationRows.Said`, a
`ui-copy` label) in one content box. The box had `max-height: 84%` and the content box had `flex-shrink: 1`, and
there was no scroll. The 13 rows (each `flex-shrink: 0`, 44 px) need more height than the box has at a
1280×720 reference. The content box shrank, the rows spilled out of it, and the line was laid out in the shrunk box.
It drew over Pause / Step / Save (three rows covered), and the last two rows ran below the box under the hints.

**Fix** (`Runtime/Operations/OperationsMenu.cs`, `Runtime/UI/Resources/pc-menu.uss`):
- The rows are in a `ScrollView` (`.ops-scroll`: it shrinks, `min-height: 0`, with a thin bar in the menu's colours).
  `Present` scrolls the cursor's row into view, and does it again after a layout change.
- The line (`#operations-said`, `.ops-said`) is the scroll's sibling below it: a fixed 72 px area (three lines at
  18 px), `flex-shrink: 0`, wrapping, with longer text cut with an ellipsis. Nothing moves when the line changes.
- The hints keep `flex-shrink: 0`.
- The vision pass found a second overlap: in the narrow box, a long name ran under its value ("Camera lock (Tab)" /
  "Off: scenes take over"). Name and value now share the row. Both wrap at spaces; the name keeps at least 40% and
  the value 110 px, so a short value ("Off") never breaks inside a word. Two earlier attempts were rejected from the
  pictures: a one-letter-wide name, and "Of/f" plus a value spilling outside its row with `max-width: 55%`.

**Checks**
- New `--selftest-operations-layout` (documented in docs/dev-tools.md). x-boss hidden runs, both looks, 3 stops
  each (Camera Mode with Third person's line, Load, the last row):
  - Before (c86af35c plus the self-test only): FAIL. The line covers 3 rows; the Load and last rows sit outside
    the box.
  - After: PASS at 1280×720 and 1920×1080, Remastered and Classic, 24 ok lines each.
  - 2560×1440 could not run: x-boss's virtual display caps windows at 1920×1044, and the "2560" run was really
    1920×1044, PASS. The panel scales to a 1280×720 reference (Expand), so any 16:9 size lays out the same in
    panel units.
  - `minWidth: 420` is unchanged; the box is 461 panel px at 16:9.
- EditMode: 1299 total, 1292 passed, 0 failed, 7 skipped. New tests: `OpsLayoutTests` (2). The line is outside the
  scroll and below it; the hints are the box's. The style has a fixed height of about 3 lines, no shrink,
  ellipsis, and the scroll gives way.
- After merging ffxu-dev: `tools/unity.sh check`, compile ok.

**Pictures** (`.scratch/ops-help/`): `owner-bug.png`; `before/*-1280x720-{remastered,classic}.png`;
`after/{camera-mode,load,bottom}-{1280x720,1920x1044}-{remastered,classic}.png`, with each run's log beside it.

**Note for the lead.** Each Unity build here re-saved `Packages/manifest.json` and `packages-lock.json`. They gained
cinemachine, com.unity.pipeline and the Linux sysroot packages, which probably came from the IL2CPP lane's editor
mirror. I restored them every time; none are committed.

**Left in `.scratch/ops-help/`:** the pictures and logs above, `shoot.sh` (the run helper) and this report.
