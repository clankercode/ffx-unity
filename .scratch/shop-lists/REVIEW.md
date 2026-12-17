land with follow-ups
reviewed head ae86de987

Lane B509 shop-lists, independent review by glm-5.4. The lane was at d47da7a5c (ready 1f28ba06e); ffxu-dev was
merged first (b63277ed2, merge ae86de987, no conflicts). The four fix commits sit on top of that merge.

## Findings and fixes

### 87cb1629e lane(shop-lists): a page lands on the page, a second one extends the walk

1. **The rule was wrong when the cursor was outside the shown page.** After a wheel scroll `PageCursor` clamped the
   target into the window but kept the cursor's row offset, so the target sat off the page and the window did not
   move. `ListWindow.Compute` only clamps the first line; it does not re-page. Now the cursor lands inside the page
   shown: `Math.Clamp(cursor + moved, Math.Min(shown, last), last)`.
2. **A page key during a walk went raw to the game.** Equipment and Items read the key only when the driver was not
   busy. Mid-walk the press reached the game as L2/R2 (it pages the game's window) while FFXU's window did not move.
   Now a press is read while a walk is on, retargets it (`PlanWalk` restarts the pager on the new target) and FFXU's
   page is shown at once.
3. **A second PageDown in Equipment counted as "the player acted".** It cleared the driver's goal and stopped the
   walk on a page the player had not reached. The pump now reads the page key before the acted check and passes
   `withoutPageKeys: pageTaken`.
4. **The key was dropped, not eaten, while the list was still scrolling** (`ListScrolling`): FFXU did nothing and
   the game got it. Both pages read the press first; the key is withheld either way.
5. **A walk abandoned short left a page without its cursor.** Esc, a click or a blocked menu stopped the walk while
   FFXU showed the page; the cursor stayed on another page. The hold now ends when the walk ends anywhere but its
   target, and the window follows the cursor again.
6. **A resized window kept the stale page.** UI scale or aspect changes the rows per page; the held first line was
   out of date. The hold ends when the rows change.
7. **A tap of a page key sounded like a cursor step** in Equipment and Items walks (the shop had it right): the
   first page tap cleared the quiet flag. `CursorWalk.Quiet` now sees page taps as cursor moves in all three drivers.
8. **The shop batch kept a pager from the row before** after a sale removed a row: `_pager = default` after each sale.

Checked by reading, no change needed: a list shorter than a page (no page shown, the key is not eaten), both ends
(full first/last page, a press there is eaten and does nothing), a rebound page key and the pad triggers
(`GameInput.ReadPagePress`, held triggers read 0 until release), two-column lists keep the raw key (Items returns on
`win.Columns != 1`), the walk only taps (no cursor write exists; settle-gated; caps 5 s and 80 attempts in
Equipment, 48 attempts in Items, 250 attempts and 6 s without progress in the shop batch; page keys are dropped
from a walk after a tap that does not move the cursor), Esc and close clear through `!ListOpen` and the blocked
paths, a room change makes `menuOpen` false which clears the drivers, withheld keys are one-shot.

### e90471d7d lane(shop-lists): badge Confirm, Back and Select in the battle-end hints

Three Battle-end lines (the count, the gear exchange, its picked state) badged the arrows and left Confirm, Cancel
and the game's Select button as words, so a keyboard player was never told that Select is N. They are `HintLine`
tokens now (`[Confirm]`, `[Back]`, `[Select]`), like the rest of the lane, and `HintLineTests` pins them per device
(Keyboard Enter, Esc, N; Xbox A, B, View; PlayStation cross, circle, Share).

### c135a6d0f, 159b19b24 lane(shop-lists): tests, and one page hold for both pages

`ListPagerTests` grew from 34 to 45 test cases (7 new tests): cursor off the window; a press during a walk; the
ends and a list that fits; the hold given back when the rows change or the walk ends short; a walk sounds once
however it walks; the pager ends at its row; a batch selling every marked row while the list shrinks under it
(3 cases); BattleEnd hint tokens.
The page hold was two copies of three fields (Equipment and Items); it is `ListPager.PageShown` now, one rule.

**Fail before, pass after.** The new rule and driver tests fail on ae86de987: they call members that did not exist
(`PageShown`, `Done`, `PageTarget`) or assert behaviour the old code did not have. They were
written after the fixes, so the fail-before is by reading the old code, not by a run on it; no standalone csc
harness was available (the Unity bundled Roslyn could not resolve the core library). The tests that did fail on a
run were three of mine with wrong expectations, fixed before commit: a batch of neighbouring rows needs no page
key; `Done` is set by `Step`; `ListWindow.Compute` keeps its first line when the rows change.

## Hints

`HintLine.Of` caches per template, device and bindings; nothing is built per frame. The census
(`HintLineTests.NoHintInRuntimeUiWritesABareKeyName`, `KeyHintTests`) is a real guard: no hint literal names a bare
key, and a bracket token must be a key the templates know. `AllocationWindowsRuleTests` is in the test filter.

## Checks (all on 159b19b24)

- `tools/unity.sh check`: `FFXU compile ok` (rv-check4.log).
- `check-test-filter`: the prompt's filter FAILS on this branch, it leaves out `FFXU.Tests.KeyHintTests` (changed
  lines on the branch). Ran with `KeyHint` added: ok (rv-filter2.log).
- `tools/unity.sh test EditMode` with that filter, 639 tests: 636 passed, 0 failed, 3 inconclusive
  (`.scratch/unity-EditMode.rAzjZbRz.xml`). The three turned Inconclusive because the owner's live player wrote
  `settings.json` while the run was on (the settings sandbox guard), they passed in the run before:
  `AllocationWindowsRuleTests.EveryZeroAllocationWindowGoesThroughLeastBytes`,
  `BattleEndGearExchangeTests.AChestsGearExchangeListsNothingOfAnEarlierBattle`,
  `HintLineTests.NoHintInRuntimeUiWritesABareKeyName`. Rerun alone: see below.
- Rerun of the three alone, with ListPager: 48 passed, 0 failed, 0 inconclusive
  (`.scratch/unity-EditMode.Hs6AX7RY.xml`, rv-test5.log). A flake, logged; it does not block.
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)` (rv-build2.log).

## Live (x-boss, hidden, devsave 55, player synced from 159b19b24)

- Shop self-test `mode=lists`, O'aka XXIII weapon shop, 55 rows, 9 drawn
  (`.scratch/xleft/20261218-004128-462776.log`):
  `PASS page down: 6 taps, 4.42 s (0.74 s a tap), first 46 of 46, cursor 46`; `PASS page up: 6 taps, 4.42 s,
  first 0, cursor 0`; `PASS batch fewest taps: 30 of 30 rows in 13.91 s (0.464 s a row), first sale after 0.85 s;
  rows whose walk scrolled the window 21 x 0.508 s, the others 9 x 0.359 s; page keys on 2 rows; gil 66320->84941`.
  Same as the lane's 13.8 s and 0.46 s a row. WARN the batch is 30 rows, not 37 (the inventory has 40 sellable).
- Shop weapon: PASS (buy, compare pane, both looks, sell). Equipment: PASS members=7. Items: PASS items=19
  keyItems=36 stalls=0. Log scan on all four: 0 exception or error lines.

## Pictures checked (looked at them myself, `.scratch/shop-lists/rv-pics/`)

- Shop `weapon-sell-remastered.png`: "Click to select · Click again or [Enter] to confirm · [Esc] back". Enter and
  Esc are badges, the owner's report 1 is done.
- Equipment `03-weapon-hover-compare-remastered.png`: "[↑] [↓] Browse · [Z] Mark (Sale/Fav) · Hover Compare ·
  Click/[Enter] Equip · [Esc] Back". Badges for the arrows, Z, Enter, Esc.
- Items `10-gear-sort-remastered.png`: "[←] [→] Manual or Auto · Confirm acts · Back returns to Top Bar".
  Items `01-use-remastered.png`: "[Arrows] Wheel browse · Confirm uses · Back moves to Top Bar". The arrows are
  badges. Confirm and Back are bare words here, see follow-ups.

## Implementer quality

Well: one rule in a pure struct (`ListPager`) with the game's list window as a test model; the walk chooses page
taps or steps by a cost model, no cursor write; the hint census test makes the class a rule, not a patch; tests
drive the real Equipment and Items drivers at both ends; care for allocations; the report says what was not
verified.

Badly: the page key was read only when the driver was idle, so a second press mid-walk double-paged in the game;
the cursor outside the wheel-scrolled window, the abandoned walk and the resized window were not thought of; the
quiet fix went into the shop driver only; the battle-end hints mixed badges and bracket words; Equipment and Items
page keys had no live run; the test model could not change its row count, so the shrinking list under the batch was
untested.

## Follow-ups

1. Two-column game lists (Items usable, Abilities, Overdrive) and target windows still take the raw page key: the
   game's grid paging was not read.
2. Hint convention: Shop and Equipment write `[Confirm]`, `[Back]`, `[Enter]`, `[Esc]`; Items, Abilities,
   ExtraMenus, PartyPicker and Arena lines write Confirm and Back as words. Pick one (badges) and extend the census.
3. No live self-test for the Equipment and Items page key. The fixes there are covered by the pager and hold tests
   and by reading only.
4. A 37-row batch is not live: devsave 55 has 40 sellable, 30 rows are marked.
5. Per-row tap counts in the self-test log can lag a row (press counter); cursor, window and time are game state.
6. The brief's test filter for this lane needs `KeyHint`, or `check-test-filter` fails.
