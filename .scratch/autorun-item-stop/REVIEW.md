land with follow-ups
reviewed head ac41346ff

# B564 autorun-item-stop: review (glm-5.4, medium)

Lane head 455f1b3f3 (code 1ce3cde42 + REPORT) on `lane/autorun-item-stop`, 18 files (+1,448 / -54): the
Auto-run Until window's "Item count" condition (`autorun.lua`, +327), the host's bag gate (`ModRuntime.cs`,
`ModHost.Api28.cs`), mod API 53 `ffxu.mix.item_names()` (`ModHost.Api53.cs`, `ModManifest.cs` 52 -> 53), the
self-test's item mode (`AutoRunUntilSelfTest.cs`), a new EditMode class (`AutoRunItemStopTests.cs`), five
API-pin tests, `mod.toml` and `docs/modding.md`.

`ffxu-dev` was merged twice: before the review's fixes (7f9da984a, at 711c14db1) and after the live run
(ac41346ff, at 347417c7f: B567's 13 files, none shared with this lane). The three fix commits sit on 7f9da984a;
**ac41346ff is the head to land.** The live run was made on b196cabd0 (the fixes before the second merge); the
compile and the EditMode filter were run again on ac41346ff.

## Findings

1. **Stop rule: right, and now pinned.** The mod registers no `update` or `frame` handler (asserted in
   EditMode). `check_condition` runs on `mix_changed`, on `battle_end` and on the window's own inputs, and
   ends the run when `count >= goal` (`ffxu.loop.stop()`, the note `Stopped: <item> ×<count>`, a toast, a log
   line). Below the goal the run goes on, at or above it stops; an item the party lacks (0) is below every goal
   (the goal is 1..99), so using the last one does not end the run; a goal clicked down to the count ends the
   run on that click; an item picked while a run is on is watched from then on. None of the last three had a
   test; they have now (see the fix commit).
   - `mix_changed` is event-driven: the host hashes the bag's 112 slots once per mods tick and fires only on a
     change. The lane's gate (`ModRuntime.MixInventoryWanted`) makes that tick happen on the field too while
     any mod handles the event, not only in battle: that is the fix for loot that lands on a results page.
   - B553's battle pause: a stop that lands while a battle is up goes through `EndLoop`, which clears the
     owner, the paused flag and the hold in one go; the driver idles with no owner, the `loop_changed` echo
     ("stopped") keeps the note, and Start works again after the battle. Pinned by
     `AStopThatLandsWhileABattleIsUpLeavesNothingHalfStopped`.
   - **Found (read from the input path, not played):** a key typed over the window while a run is on is also
     the player's own key: mod windows capture nothing (`GameHost._captors` holds views and tools only), so
     `GameInput.Poll` counts it (`GameInput.cs:1101-1112`) while `ModWindows.Keys` hands it to the mod
     (`ModWindows.cs:2792`), and the driver ends the run as `Stopped: player took over`
     (`FieldLoopDriver.cs:355-360`). The typed goal is kept; the run does not go on to meet it. So the goal can
     be changed mid-run with the `-`/`+` tabs but not by typing. Documented in `docs/modding.md`; the host-side
     change is a follow-up (it touches the input rules of B332).
2. **API 53: bounded, cached, gated, documented, no clash.** `ffxu.mix.item_names()` reads at most 112 names
   (0x2000..0x206f), sorts them and wraps them as read-only tables on the host's credit
   (`ModBudget.BeginHost` / `EndHost`), charging the mod 32 steps per call. The list is kept per mod per
   language (`MixTextVersion`) and returned as the same Lua table until the language changes; an empty list (no
   game loaded) is not kept and is read again on the next call, still 112 reads. It is added only for
   `api >= 53` mods (`ModHost.Api28.cs:209`), and `docs/modding.md` has the row and the note that API 52 does
   not have it. `ffxu-dev` has `CurrentApi = 52` and nothing named `Api53`, so the number does not clash.
   **The budget problem is a class:** the picker's first draw costs 15,482 of the 20,000 free steps, a redraw
   13,304, the stop 15,585 (the lane's STATE.md) because the mod builds a ~112-row table in one event call.
   Any mod with a list that long pays the same; the save editor chunks its list through `ffxu.task` (16 rows
   a slice, each slice with its own budget). Follow-up below; no budget widened.
   - **Seen while re-running EditMode** (load average ~14 on the box): with the Item rows the window's load
     call is over the 20,000 free steps, and a call past them has no excuse for time (`ModBudget.Excused`): one
     run of three failed with `took too long and was stopped; see Mods › Logs (loading: over its 100 ms
     budget)` and the host had stopped the whole mod. In the game the same call runs on the click that selects
     Item count: a stall of ~95 ms or longer there (a collection, a loaded frame) would stop the mod until
     reload. Not fixed here (chunking the picker is a behaviour change); follow-ups 2 and 3.
3. **Settings: saved, restored, an odd old file handled.** `ar_condition`, `ar_item` and `ar_goal` live in the
   mod's store (`keep_store = true`) and come back with the other rows. A stored item id that is outside the
   item table, not a number, or (the range is checked before the floor) above the last id is no choice: the row
   says `(pick an item)`, Start is refused with the toast `Auto-run Until: pick an item first`, and one click on
   a card sets it right. A garbled goal is the default (99). An id inside the table that the game does not name
   is shown by number (`item 0x206e ×0`), no card is selected, and its run goes on (a nit, below).
4. **Allocation: nothing per update while running; the 3.58 MB is the picker's first draw.**
   - The lane's EditMode test had only `PollLoop` inside the window. The rewrite runs 60 updates of all that
     EditMode can reach of the host's per-tick path for this mod (who handles `mix_changed`, the gate, the
     bag's read, `PollLoop`): **0 B**. The gate's first use in the process (a one-off lazy load) is measured on
     its own first: 10,000 B once, printed in the test's output. The native read's "0 B while the bag is
     unchanged" is not reachable from EditMode; it is read off the live log below.
   - Live, `--mods-alloc-log` (headless, 30 fps, 600-frame windows), lane's log
     `.scratch/xleft/20261220-031016-3778999.log` lines 1575 / 1600 / 1623: with the Item rows
     5,378,001 B then 874,640 B and 866,944 B per 600 frames, max 8,272 B a frame; B553's run mode without them
     (`20261220-033104-490208.log` lines 1580 / 1603 / 1628): 1,239,664 B then 868,096 B and 869,056 B, max
     8,272 B a frame. The Item rows add nothing per frame; the ~1.45 KB a frame is the whole mods tick with a
     window shown, which was there before this lane. (The REPORT's 1,473,936 B per 600 frames is a later
     window of the same runs, after the self-test ended: Kilika with the game menu open at 60 fps, 2.46 KB a
     frame, the same in both logs. It compares the two builds, but it is not the running phase.)
   - **Where the 3.58 MB comes from:** the frame of the click that selects "Item count".
     `ModWindows.RenderCards` (`ModWindows.cs:2157-2242`) makes a card for every row on the first draw: each
     a `VisualElement` with three more inside, four `Label`s, its chip labels and a click closure; then first
     layout and text meshes for ~450 labels, and the Lua and host side's 112 card tables. About 32 KB a card,
     once per window build (again whenever the window is built afresh). It is a player's click frame, so a
     hitch is likely: the mod's own part of that draw is 2.79 ms on x-left (the lane's STATE.md), the host's
     card building, layout and text meshes are not measured. I did not time the frame. No obvious small fix:
     paging the picker is a UX change and virtualising `RenderCards` is shared UI code. Follow-up below.
5. **API pins: only the number moved.** `AbilitiesUnlearnTests`, `CaptureFloatTests`, `ModdingApi41Tests`,
   `ModdingTests` (two asserts) change `52` to `53` and the comment in front of it; nothing else. In
   `ModdingToastFitTests` the new stop toast is a second call with the prefix `Auto-run Until: `, so that
   prefix's tails are read for it too: two tails are added (`Remedy ×20`, `Magic Defense Sphere ×99`, the
   longest item name the row must still hold whole) and the count of texts read moves 68 -> 78 (one literal,
   seven tails for the new call, two new tails on the old call). A text that does not fit the row fails as
   before; the test is longer, not looser. `AutoRunUntilTests` (+30 / -4, the lane's own class) gains the
   third condition row, Start on a condition that already holds, and a window lookup that stops at the
   window's live item count (the window shrinks when the condition leaves Item count).

## Fixes (commits on the lane)

- `9af928b37` tests (`AutoRunItemStopTests.cs`): the zero-allocation window runs the host's per-tick path and
  counts the bag reads per window; the gate's first use is measured on its own. New: the goal clicked down to
  the count ends the run; a typed goal is checked the same way (EditMode has no real-key path); an item picked
  mid-run is watched from then on; a count that drops to nothing keeps the run going; a stop that lands while a
  battle is up is a whole stop; an old store's odd item (four cases).
- `8c4e2d03f` self-test driver (`AutoRunUntilSelfTest.cs`): the steps run under `SelfTestSteps.Start`
  (RULES.md's B543 rule: a self-test ends in its verdict line and starts no coroutine of its own). The steps
  are unchanged. This one changes runtime behaviour (of the dev self-test), so the live run below was made.
- `b196cabd0` docs and comments (`docs/modding.md`, `ModRuntime.cs`, `autorun.lua`): "every mods tick", not
  "every game update" (true on both of `ModRuntime.Tick`'s branches); the typed-key finding; what the new
  tests cover.
- `ac41346ff` merge of `ffxu-dev` (347417c7f) after the live run; no shared files, no conflicts.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (28 s after the fixes; 52 s on the merged head under a load
  average of 13).
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: ok, selects all 7 classes with added
  lines.
- `tools/unity.sh test EditMode "<filter>"`, local editor, on the head to land (ac41346ff): **total 604,
  passed 603, failed 0, skipped 1** (the ignored
  `ModdingTests.Api41EveryFieldResolvesByItsBattleMapWhenTheGameIsThere`), rc 0, 69 s.
  `AutoRunItemStopTests` 23 / 23, `AutoRunUntilTests` 35 / 35, `ModdingTests` 466 passed + the 1 skipped.
  The test output says: the bag gate's first use in the process, with 60 updates, 10,000 B; 60 updates of a
  running item-condition loop with the bag read each time, 0 B; the first draw 2.90 ms on the test machine.
- Filter (one string): `AutoRunItemStop|AutoRunUntil|Modding|AbilitiesUnlearn|CaptureFloat|ModdingToastFit`, plus
  the source-scan guards `QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`.
- The run before it, on b196cabd0, was **604 / 602 / 1 / 1**: the budget flake of finding 2
  (`AnOldStoreWithAnOddItemIsHandled`, third case; the result XML is kept as
  `review/editmode-run1-b196cabd0-failed.xml`). The rerun above was clean. One failure in three runs of the
  filter; logged, not fixed (finding 2).
- Two earlier EditMode runs of my own tests were red from my test code, not the lane's: a hand-written store
  file without the host's `s:` key prefix (3 cases) and a count that summed two `LeastBytes` windows (1), then
  a test case above the table's range (1) and the one-off first use inside the window (1). All green after.
- Live, one hidden x-boss run of `--selftest-auto-run-until=item` on devsave 64 with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/autorun-item-stop` (developer saves only), on b196cabd0, because the
  self-test's driver changed:
  `ffx selftest auto-run-until [item]: PASS — item=Ability Sphere id=0x2049 goal=35 count 34->35 battles=0
  resumed=0 granted=True lastEnd=stopped status="Stopped: Ability Sphere ×35" path=57`, exit code 0, 18 s,
  log-scan 0 exception lines (`.scratch/xleft/20261220-052935-2369961.log`, line 1570). The run is shorter
  than one 600-frame window, so `--mods-alloc-log` printed nothing; the running-phase figures above are the
  lane's two logs. The player was built on x-left: `FFXU build linux64: Succeeded (0 errors)`.
- Waited, not worked: the x-left build queued 26 min behind xleft-builds-2's build and then took ~29.5 min
  (shader variants, no cache hits); the local check waited behind it for the checkout's quick-build lock. In
  the main tree's `.scratch/build-waits/autorun-item-stop.md`.

## Follow-ups

1. A key typed over a mod window during an auto-run is the player's own key: the host ends the run
   (`Stopped: player took over`). Withholding a window's `on_key` keys from the real-key takeover would let
   the goal be typed mid-run; it touches the input rules of B332, so it is not done here.
2. The picker's first draw: 3.58 MB in one frame, ~112 cards built at once, 11-15.6k of the 20,000 free
   steps per draw, and with the window's other rows the call is over the free steps, so a stall of ~95 ms in
   it stops the whole mod (seen once in EditMode under load). Page the cards in the mod (a filter plus a page
   at a time) or build them in `ffxu.task` slices as the save editor does; or virtualise `RenderCards`.
   Measure the click frame with the frame audit first.
3. Budget class: a mod that builds a table of ~100 rows in one event call sits at 55-78 % of its free steps
   and, past them, has no excuse for time. A steps census of the bundled mods' heaviest draws, and host-side
   paged cards, would fix the class. Budgets stay as they are.
4. Loot that stops the run on a results page is proven in EditMode only (the lane's known item); the live
   self-test stops by a grant.
5. A stored id inside the table that the game does not name runs with no stop rule until the count reaches the
   goal: Start could be refused for it as it is with no item. Nit.
6. `default_item` runs only when the condition is selected from the list: a bag that was empty then stays
   `(pick an item)` until a card is clicked. Nit.
7. The mods tick allocates ~1.45 KB a frame with a window shown while a run is on at 30 fps, and 2.46 KB a
   frame with the game menu open at 60 fps, before this lane (868-875 KB and 1,474 KB per 600 frames above).
   Nothing of it is the Item rows; a mods-system item.
8. Seen in the lane's earlier live log, not examined: in the battle after the auto-run paused (the Auto-run
   Until window is field-only, so the window shown was another mod's), `20261220-031016-3778999.log` lines
   1888-1988 log 7.2-16.2 MB per 600 frames with single frames of 2.5-6.1 MB.
9. For B566 / B105, not this lane: an x-left build today spends most of ~29 min in shader variants with no
   local or remote cache hits (two 1024-variant passes in this build's log).

## Owner check (in a build)

F4 in the field, Auto-run Until window, condition **Item count**: the item row, the goal and its tabs, the
picker. Pick an item and press Start: the run goes on. With the run on, click the goal's `-` tabs down to the
count the party holds: the run stops on that click, the row reading `Stopped: <item> ×<count>`. Click another
item mid-run: the row shows it from then on. Let loot bring the watched item to the goal (or use the grant
cheat): the run stops with the toast. Type a digit over the window while a run is on: today the run ends as
`Stopped: player took over` (follow-up 1). Watch the click that selects Item count for a small hitch
(follow-up 2). After a battle that came up during a run the run stays stopped and Start works.

## Left in `.scratch/`

`.scratch/autorun-item-stop/` as the lane left it, plus `review/`: `checks.sh`, `checks2.sh`, their status and
exit files, the check and test logs (`check.log`, `check-1.log`, `test.log` for the first green run,
`checks2-*.log`, `checks2-test-run1-failed.log`), the two kept result XMLs, `live.sh`, `live.status`,
`live-*.log`, the three commit message files. `.scratch/xleft/` holds the lane's run logs and stills and this
review's run log (`20261220-052935-2369961.log`). `.scratch/unity-EditMode.*.xml` are the editor's result files.
The run folder `/data/shared/ffxu-runs/autorun-item-stop` on x-left (the project copy with its warm `Library`,
the player, the editor's build log) and its `player` copy on x-boss are still there; they are the lead's to
remove with the lane.
