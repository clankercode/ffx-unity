ready 82977fa51

Built: Smarter Autobattle "Auto-run Until" window (lib/autorun.lua,
show="field", draggable, only while F4 on): State and Region rows,
Start/Stop, condition list (None; Captured all in this region).
API 51: ffxu.loop start/stop/state + loop_changed, host-owned,
single owner, radius 20-120 (default 60); start refused in battle,
under menu/cutscene, without control, or if another mod runs; events
queue and drain outside mod calls (budget-safe). FieldLoopDriver
plans a 12-point circle on the walk mesh at offset centres toward
OpenBounds (snapped, 25-unit exit margin, consecutive FindPath),
falls back to a there-and-back leg, steers via SyntheticStick.
A battle pauses a run (resumes after); lost control pauses it and
ends it after 900 game updates; menu/cutscene/room change ends it
at once. Lua stops it on F4 off and when Captured all is met.
Item-count stop: BACKLOG entry only, as briefed. docs/modding.md
API 51 section included.

Checks: `tools/unity.sh check` → "FFXU compile ok" (one transient
licensing failure, no CS errors; rerun clean). check-test-filter on
the merged tree → "selects all 6" (extended filter; the brief's
literal one missed AutoRunUntilTests + CurrentApi pins in
AbilitiesUnlearnTests/CaptureFloatTests). EditMode: 555 total, 553
passed, 1 skipped, 1 failed — TasksGoWithTheirModOverAHundredReloads
(GC keep-alive); rerun alone passed, same flake family as
NativeCapsStopHugeAllocationsAndPatternDos. All 16 AutoRunUntilTests
pass. `tools/unity.sh build linux64` → Succeeded. Live (devsave 62):
x-boss headless 20261218-111506-1811921 PASS path=417 — grace fix
verified. x-left retry 20261218-112715-2209538 PASS path=411
clipFrames=1542. Evidence in .scratch/auto-run-until/evidence/. 

Known limits: live Captured-all stop unproven (no devsave has a
nearly done region; native seed writes none) — EditMode proves it.
Devsave 62 is bika00/map 129, not the owner's bika03/map 138.
Leg fallback never exercised live. Live F4-off leg hollow (restart
failed; PASS via `!restarted || f4Stopped`); EditMode proves F4-off.
No encounter fired live (sawBattle=False): battle pause unverified
live. One x-left attempt died on `focus lost at frame 4` (KWin class
bug); retry passed. Two autorun toasts truncate (listed in tests).

Next lane: ffxu-dev merged (HEAD 82977fa51 includes bc86ba753; B523
not yet landed). Shared mod files touched: main.lua (+3 lines),
mod.toml (api 51, version 1.2.0) — expect a trivial conflict if B523
edits them; field code is separate in lib/autorun.lua. Review focus:
900-update grace vs long scripted beats; queued-event drains;
driver replans on stuck; toast cuts.

Left in .scratch/: PROMPT.md, evidence/, run logs. Both boxes
cleaned (x-boss 654M, x-left 2.3G).
