ready 6e4c79135

**What changed.** The box is dragged by its title row (move cursor, grip), its note or its empty panel
area: 1:1 in panel units, clamped wholly on screen on every move and resize; a release anywhere or a lost capture
ends the drag; a still click does nothing. The dim clears in 150 ms while dragging and stays at 0.2 after a move
until close; the place is kept for the next open (`BugReports.cs`, `pc-menu.uss`, docs). Nothing goes to Lua.

**Tests** (`BugReportDragTests.cs`, 21). Fail first on the old runtime: 18 run, 1 passed, 17 failed
(`test-3-fail-first.xml`). Pass: 122/122, 123/123, 124/124 on the final code (`gate-5.log`), on the brief's
filter; `unity.sh check` OK.

**Live** (`--selftest-bug-report --bug-report-drag`, headless x-left, devsave 7, build of `767159d8d`, 4 runs,
`final.log`). PASS lines:
- 16:9 100%: `ffx selftest: PASS (selftest-bug-report: a report from field in reports/2026-12-16_0042_bsil00)`
- 21:9 100%, 16:9 150%, 21:9 150%: the same line with `reports/2026-12-16_0043_bsil00`

All four: asked (120, 60), moved (120.0, 60.0); dim 0.00 dragging, 0.20 after; focus and text kept; typing
reached the field after the drag. Box before → after (panel units):
- 16:9 100%: (530.0, 255.8) → (650.0, 315.8), 540.0 x 308.3
- 21:9 100%: (796.7, 341.7) → (916.7, 401.7), 540.0 x 308.3
- 16:9 150%: (263.3, 170.6) → (383.3, 230.6), 540.0 x 306.7
- 21:9 150%: (441.1, 227.8) → (561.1, 287.8), 540.0 x 306.7

Stills (not viewed by me): `.scratch/report-drag/live/sheets/` (`sheet-all.png` of the final build,
`crops-100.png`, `crops-150.png`; the cycle-4 ones you viewed: `sheets-cycle-4/`).

**Cost.** A move: 0 B (EditMode, least of 40 moves; live 0 B on 19 of 20, 112 B once on the first, probably the
dim's fade starting). Whole-frame windows hold the check's own stills and text (1005-1976 B/frame idle, 311-833
dragging): not the box's. Closed: no code runs.

**Follow-ups** (not chased, as asked).
- Caret at 35 and the typing before the drag "not reached", explained by this run's note: after the check put
  text into the focused field by code, its typing replaced the whole text (the field read the 35 typed
  characters), leaving the caret at 35. So in the player, typing after a text set by code replaces that text;
  EditMode does not show it. No product path sets text and leaves the player typing (`SubmitBenchReport` submits
  at once); a prefill, if added, must place the caret after its text.
- Logs: `.scratch/report-drag/{cycle-4,gate-5,final}.log`, `.scratch/xleft/20261216-004*.log`.
