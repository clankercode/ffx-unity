ready 6e4c79135

**What changed.** The bug report box is dragged by its title row (move cursor, grip), its note or its empty panel
area: 1:1 in panel units (UI scale and safe area respected), clamped wholly on screen on every move and on
resize, pointer captured; a release anywhere or a lost capture ends the drag; a still click does nothing. The dim
clears in 150 ms while dragging and stays at 0.2 after a move until close; the place is kept for the next open
of the run (`BugReports.cs`, `pc-menu.uss`; `docs/dev-tools.md`, UI `README.md`). Nothing goes to Lua.

**Tests** (`BugReportDragTests.cs`, 21). Fail first on the old runtime: 18 run, 1 passed, 17 failed
(`test-3-fail-first.xml`; an earlier 18/0/18 had a harness fault). Pass: 122/122 (cycle 3), 123/123 (cycle 4),
124/124 after the last change (`gate-5.log`), on the brief's filter; `unity.sh check` OK.

**Live** (`--selftest-bug-report --bug-report-drag`, headless x-left, devsave 7, cycle-4 build, 4 runs). Box
before → after, panel units; in all four: asked (120, 60), moved (120.0, 60.0), dim 0.00 dragging and 0.20 after,
focus and text kept.
- 16:9 100%: (530.0, 255.8) → (650.0, 315.8), 540.0 x 308.3
- 21:9 100%: (796.7, 341.7) → (916.7, 401.7), 540.0 x 308.3
- 16:9 150%: (263.3, 170.6) → (383.3, 230.6), 540.0 x 306.7
- 21:9 150%: (441.1, 227.8) → (561.1, 287.8), 540.0 x 306.7

Stills, not viewed by me: `.scratch/report-drag/live/sheets/sheet-all.png` (all four: before | dragging | after),
`crops-100.png`, `crops-150.png` (the box at native pixels); 12 originals in `live/<setting>/`.

**Cost.** A move: 0 B (EditMode, least of 40 moves; live 0 B on 19 of 20 moves, 112 B once on the first, probably
the dim's fade starting). The whole-frame windows hold the check's own stills and text (1780-1955 B/frame idle,
316-342 dragging), so they are not the box's. Closed: no code runs.

**Left.**
- The 4 live runs end FAIL on the check's verdict alone: it wanted the typed text at the start or the end, and
  the field took it at its caret (index 35; 93 → 116 characters, all 23 right after the drag). The verdict now
  takes the text wherever the caret was (`SelfTestTookTyping`, EditMode-tested), but **that build's live PASS
  was not run** (your cap); one run in the next build shows it.
- Not explained: why the caret sits at 35 there, and why the typing before the drag was not judged reached.
- Logs: `.scratch/report-drag/{cycle-4,gate-5,live-4}.log`, `.scratch/xleft/20261215-235*.log`.
