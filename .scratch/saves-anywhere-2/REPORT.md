ready afc2662b

# B187 saves-anywhere-2: report

Branch `lane/saves-anywhere-2`, base ffxu-dev c82f4308, ffxu-dev 1c448ca6 merged in (e100c40a, clean).
Commits: 96985a20 (fixes + tests + self-test), 25d912a6 (test dates), e100c40a (merge), afc2662b (self-test talks in place).

## Causes and fixes

1. **The Anywhere tab wasn't newest first.** The old list put every quick save first (by Q number), then the
   numbered slots by file time (base `AnywhereLoadView.cs:279`, `_quick.AddRange` then `_slots`; rows via `Prefix`).
   So an older Q-2 sat above a newer Save 16 (the owner's picture).
   Fix: one order for every list, `SaveRules.NewestFirst` (`Runtime/Saves/SaveRules.cs:187`). It sorts by write time,
   newest first, mixing quick saves, slot saves and autosaves (autosave = a slot). Ties are stable: a quick save comes
   before a numbered save, then the higher Q number, then the id, then the higher slot. Times come from
   `SaveLibrary.IndexSlotsNewestFirstTimed` (`SaveLibrary.cs:765`, file mtime) and `SaveLibrary.SavedTicks`
   (`SaveLibrary.cs:785`, the quick save's `saved`). The page keeps the result in `_order` (`AnywhereLoadView.cs:285`).
   The Classic tab uses the same function (slots only). No other save list sorts (BugReports picks the newest by mtime).
2. **No Classic save after an Anywhere load, even at a sphere.** The sphere's save screen opened on the game's active
   book with both book tabs disabled while saving (base `AnywhereLoadView.cs:668-669`, `SetEnabled(!_saving ...)`).
   Left/Right was also blocked (`:805`). `SaveController.SaveNumbered` always wrote to `!game.AnywhereActive` (base
   `SaveController.cs:140`). After any Anywhere load (title Anywhere tab, quick load, load-anywhere in battle) the game
   is in the Anywhere book, so no route led to Classic.
   Fix: the tabs work on the save screen (`AnywhereLoadView.cs:696-698`, and the title says "Save game · Classic
   book"/"· Anywhere book"). The save goes to the book on screen: `Ui.cs:324` passes `_saves.ClassicBook` into
   `SaveNumbered` (`SaveController.cs:139-142`). `SaveRules.NumberedSaveClassic` (`SaveRules.cs:215`) decides:
   the chosen tab first, then an overwritten entry's own book, then the active book (F12 Save keeps the active book).
   Classic saves don't get the PNG thumbnail. The session's book doesn't change, and the reverse also works: after a
   Classic load, a sphere can save on the Anywhere tab.
3. **Found on the way (pre-existing): Left/Right switched the wrong way.** `_book != left` with
   `SwitchBook(left ? false : true)` meant Right on the Classic tab reloaded Classic instead of doing nothing, and Left
   on Anywhere switched. Now `_book != right` → `SwitchBook(right)` (`AnywhereLoadView.cs:836`): Left is the Anywhere
   tab, Right the Classic tab, in the order they sit on screen.

Native code is untouched (no rebuild needed).

## Pictures (all in .scratch, nothing in git)

- Before: the owner's report picture, read-only at
  `/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0019_mihn08/screenshot.png`
  (Q-3/Q-2 from 12/4 listed above Save 16 from 12/10). The sphere's save screen with greyed tabs isn't pictured: the
  base build never let the test reach a Classic tab after an Anywhere load (that's the bug).
- After, `.scratch/saves-anywhere-2/after/` (x-boss run 20261210-014130-882021, devsave 7, Besaid):
  - `save-books-classic-tab-after-anywhere.png`: sphere save screen after an Anywhere load, on the Classic tab
    ("Save game · Classic book")
  - `save-books-anywhere-tab-after-anywhere.png`: the same sphere on the Anywhere tab
  - `save-books-anywhere-tab.png`: Esc → Saves, Anywhere tab: Save 1 (1:42) › Autosave (1:41:44) › Q-1 (1:41:42)
  - `save-books-anywhere-tab-after-classic.png`: after a Classic load, the sphere on the Anywhere tab
  - `player.log`: the run's log

## Checks

- `tools/unity.sh check`: FFXU compile ok (check3 after the merge, check4 after the last change).
- `tools/unity.sh test EditMode "Save|Load|Quick"`: 246 total, 243 passed, 0 failed, 3 skipped (the usual
  game-absent/census skips). Before the date fix, 245/241/1/3: `TheLibraryGivesEachSlotItsWriteTime` used today's
  fixture date, so the clock made it later than a real save. It's fixed by using dates in the past.
  New: `Tests/EditMode/SaveOrderTests.cs`, 15 cases:
  - the owner's mixed order (Q-65, Save 0, Save 16, Q-64, Q-63, Save 2)
  - stable ties for any input order
  - an unreadable time sorts last
  - the library's slot times
  - the page keeps one order
  - 6 load → save cases (title/Classic load, Anywhere/quick load, each with F12 or either sphere tab)
  - the save screen switches books after an Anywhere load (Right → Classic, Left → Anywhere)
  - a numbered save writes the chosen book either way, and an overwrite keeps its own book
- Live x-boss (`tools/xleft.sh --host x-boss run --headless --fresh -- --selftest-save-books --devsave=7`): **PASS**.
  The run did, in order:
  1. quick save Q-1 (Classic session), then loaded it → Anywhere book
  2. sphere on the Classic tab → Classic ffx_001 written, session stays Anywhere
  3. sphere on the Anywhere tab → anywhere ffx_001
  4. Esc → Saves lists newest first, Save 1 above Q-1
  5. loaded Classic Save 1 → Classic book
  6. sphere on the Anywhere tab → anywhere ffx_002

  The first run (live1) failed in the self-test only: the click-to-move walk to the nearest talk target stopped with
  MenuOpened. Fixed in afc2662b: the test presses Confirm where the save starts, beside the sphere, as SaveTest does,
  and keeps the walk as a fallback. Load-anywhere in battle reaches the same `AnywhereActive` state as the quick load
  (one native flag), so the EditMode cases cover it; it wasn't run live.

## Cost

UI only, no per-frame work. One sort when a book's list opens (O(n log n) over at most ~250 rows, plus one mtime
read per slot, which was already being read). Nothing changes in the field, battle or rendering.

## Owner check

> **B187 Saves order and both books.** In the Esc menu → Saves → Anywhere tab, the newest save is on top, whatever
> its kind: a slot save made after a quick save sits above it, and autosaves fall in by time. Load any Anywhere save
> (or quick load), walk to a save sphere and save: the save screen opens on the Anywhere book, and ← / → (or a click
> on the tab) switches to Classic; "New save" there writes a Classic save. The title reads "Save game · Classic book"
> or "· Anywhere book" so you can see where it goes. The reverse works too: after a Classic load, a sphere can save
> on the Anywhere tab.
