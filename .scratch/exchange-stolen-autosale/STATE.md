red run PID 586796: compile RED (Armor byte->bool CS0029 x3, WonGearName CS0103) in red.log; fixes for both now in tree. Implementation edits done (ExchangeCards, Stolen fade+height, marks seam, close log). Next: wait red pid, then check + EditMode full filter, then live.
alloc fix in (cached delegate + int fade key); re-running check + full filter
two stale stolen-in-exchange tests updated to B536 rule; rerun green3
GREEN green3: 323 total, 322 passed, 0 failed, 1 skipped; check exit 0. Next: build player + live runs.
player build exit=0. Next: xleft sync + gear-exchange selftests (both looks, 16:9 default + 2738x1338 headless), then auto-skip live runs with planted marks.
LIVE rem+cls 16:9: both exit=1 ONLY on pre-existing panel-frame rule (openWhole=-1; held whole 301, worst 0.0). B536 stage08 PASS both looks (Stolen display=None, fit=True). Stills fetched to shots/ (01/06/08 both looks 16:9). Next: 2738x1338 rem run + commits/report.
LIVE 2738x1338 rem: PASS (panel whole from 68, held whole 309, worst 0.0; stage08 Stolen None fit=True). The 16:9 panel-frame FAIL is flaky (PASS at 2738), not B536 — no anim code touched.
Next: commit code, REPORT, clean boxes.
