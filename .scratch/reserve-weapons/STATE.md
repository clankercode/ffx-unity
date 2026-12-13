# B284 reserve-weapons state
- DONE 689ec3c6a native export + test; 70af012f5 Unity stage/portraits/self-tests/EditMode tests.
- DONE d01fc08ab cost hooks (ReserveGearStage.Measure; reserve-cost line gives gear ms/B per frame).
- DONE 11430d203 --battle-ux-swap-reopen read as a flag (Arg() never saw the bare flag); docs/dev-tools.md.
- DONE 940657366 merged ffxu-dev (clean); check OK; EditMode Portrait|BattleMenu|ReserveIdle|PartyPicker|BattleInfo 112/112.
- Pictures so far (pics/): alldev 16:9 + 21:9 both looks (4/4 reserve cells hold weapons), 300% close-ups both looks.
- NOW: run3.sh (PID in run3.pid) → steps3.log: build+sync, swap-reopen 16:9/21:9/300%, cost (exclusive windowed), sweep.
- NEXT: look at reopen pictures, REPORT.md, clean boxes, summary to lead.

## 2026-12-14 00:5x: done
- run4 (x-left) 21:9 reopen PASS; 300% sat 28 min in x-left's GPU queue, stopped by PID; run5 on x-boss: 300% + 16:9
  reopen PASS. Merged ffxu-dev (B286); check OK, filtered EditMode 112/112. REPORT.md written (ready).
- x-left and x-boss run folders removed (clean --all). Pictures stay in .scratch/reserve-weapons/pics.
