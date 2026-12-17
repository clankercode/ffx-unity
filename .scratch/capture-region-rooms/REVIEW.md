land with follow-ups
reviewed head f9c860de5

Findings
- Lead's still settled: the unfold happened in the item list, but the heading and fiends rendered below the window's fold at the default size. The lane's live self-test checked Items (Selected + a Row existed) and passed while the screen showed no fiends; the REPORT's "zero clicks" was therefore false on screen. Cards cap 220 in a 320px window left no room under the cards.
- Follow edge: while a new room's region was unread, draw() left the previous room's pick/unfold in place, so another region showed as "here" during read latency; a Species-tab pick also ended Regions following.
- RegionHidden fix 43abbfde5 is correct in substance: it checks the Arena window's pick/unfold, not its presence. The finish wording still said the window "stayed hidden"; corrected.
- Cost: window.lua/counter.lua register only arena_region_changed + captures_changed (grep-verified; no update/frame handler) and draw() is event/setting/open driven. Fresh settings keep window and counter off (main.lua defaults false; no auto-enable of the counter).
- Rooms: census + deduped B506 jump-map keying cover mcfr00/01/02 (battle 310/311/312 -> Macalania), mcfr04 (no field, jump 312 -> mcfr02's field), mcfr03 (313 rate-0 hidden), lake agency/maca01 (no field -> known empty), Monster Arena (307 -> known area 0, window opens unpicked, counter hides). ArenaRegion.cs has no lane diff vs ffxu-dev.
- Tests: the lane's new tests fail on old window.lua (red proven pre-merge) and pin follow incl. reopen; my red tests also failed for the intended reasons (Selected was 2 while unknown; cap 220). Full filter below: 418 total, 416 passed, 1 failed, 1 skipped. The one failure is TasksGoWithTheirModOverAHundredReloads (GC-liveness: 1 of 10 weak refs alive); rerun alone it passes 1/1 — the known flake, not this lane. The skip is the FFX_GAME_DIR census (no game dir in this invocation; the lane ran it with the game dir).

Fixes (red test first where code)
- 381af4548 merge ffxu-dev (was 34bbe3d3a; clean).
- 9c8475e76 fail-first review tests: fit (cap + drawn visibility) and follow edges (stale pick while unread; Species pick must not end following).
- 28a195014 window.lua: unknown region picks nothing while following; Species leaf picks no longer end following; cards cap 220 -> 140.
- fe8b3759d drawn-visibility oracle (ModWindows.VisibleRowsForTest + ModRuntime.VisibleRows), CaptureHelperSelfTest fold check + wording, EditMode drawn assertions.
- 0d7d41542 + f9c860de5 layout iterated from live stills: 140/320 showed 3 of 10, 110/380 showed 7 of 10, final 90/420 shows 10 of 10 (live fold check PASS). EditMode cap assertion tightened to <=90.
- Final head f9c860de5.

Checks
- tools/unity.sh check: FFXU compile ok (exit 0).
- check-test-filter vs ffxu-dev: ok, selects both changed ModdingTests classes.
- EditMode filter ArenaHelper|ArenaRegion|CaptureHelper|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard: 418 total, 416 passed, 1 failed (known GC flake above), 1 skipped (game census). TasksGoWithTheirMod alone: 1/1 passed.
- Focused re-runs after layout changes: fit test 1/1 passed at 140, 110 and 90 caps.
- Live (x-boss hidden, devsaves only, FFXU_XLEFT_DIR=/data/shared/ffxu-runs/capture-region-rooms, synced f9c860de5): region devsave 54 mcfr00 PASS with "10 of 10 fiend row(s) inside the drawn window"; region-hidden devsave 80 mcfr11 PASS (map 183, jump=0, known, area=0, rows=0, nothing picked/unfolded). Earlier intermediate live runs failed the fold check at 3/10 and 7/10, which is how the final layout was sized.
- Box cleaned: xleft clean exit 0 (.scratch 262M emptied).

Implementer quality (muse-ember-1.1 trial)
- Root-cause work is strong: full 96-field census, correct dedupe onto B506 instead of shipping a second tracker, fail-first tests, and the region-hidden self-test was retargeted at the real pick. Live legs were run for both encounter and hidden rooms.
- The miss was presentational, not logical: claiming "unfolded, zero clicks" from the item list without looking at the drawn window. The lead's still caught it. Lesson already applied in review: unfold claims need a drawn-bounds check, now pinned in both EditMode and the live self-test. One incorrect finish-message wording shipped with 43abbfde5.

Follow-ups
- EnemyEditorView LiveMapId uses the same event-map key (lane's note; separate lane).
- At the 260px minimum height the unfolded list still scrolls (pre-existing B506 layout; default height now fits all 10).
- Cards list is short (90px, ~3 cards visible) at default size so the fiends fit; players can scroll the cards or resize taller. If the owner dislikes the trade, a taller default window is the lever, not the cap.

Owner check
- Enable Settings > Mods > arena-helper > Arena window. Walk Macalania Woods mcfr01 -> mcfr02 -> mcfr04: Regions should open on Macalania with the heading and all 10 fiends visible at the default window size, no click. In mcfr03 (no encounters), the lake agency and maca01 nothing is picked. At the Monster Arena the window opens unpicked and the counter chip stays hidden. After picking another region card the pick sticks across room changes until close/reopen. Fresh settings keep both Arena window and Region counter off.
- Unfolded still for the lead: .scratch/capture-region-rooms/live3/mcfr00ar3.png
