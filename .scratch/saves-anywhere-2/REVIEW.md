review saves-anywhere-2: land
85674909

# Review of B187 `saves-anywhere-2`

Reviewed `ffxu-dev` (`1c448ca6`)..`a8a62d54` (ready `afc2662b`), fixed four real findings (one commit each, ending at `85674909`), and re-verified compile, EditMode, live x-boss (including battle load-anywhere → sphere save), and x-left sweep.

## Findings and fixes

1. **Medium — Overwrite book precedence (`SaveController.cs:142`, `SaveRules.cs:216`, commit `27240d25`):**
   `SaveController.SaveNumbered` passed `classic ?? overwrite?.Classic` to `SaveRules.NumberedSaveClassic`, letting a caller's `classic` argument override `overwrite.Classic` (which would fail in `WriteNumbered` or mismatch thumbnail handling if they differed). Fixed to `SaveRules.NumberedSaveClassic(game.AnywhereActive, classic, overwrite?.Classic)` (`overwriteClassic ?? chosen ?? !anywhereActive`) so an overwrite always keeps its own book, a new save uses the chosen tab, and F12 keeps the active book. Added overwrite-precedence and cross-book-refusal assertions in `SaveOrderTests.cs:183-191`.
2. **Medium — Load screen "Copy autosave" broken under newest-first slot order, plus tab state (`AnywhereLoadView.cs:98-99, 590, 611-621, 703-710, 848`, commit `28285722`):**
   `_copy.SetEnabled` checked `_entries.TryGetValue(0, ...)` assuming slot `0` was index `0` in `_slots`, disabling "Copy autosave to a new slot" on the Title Load screen whenever any numbered save was newer than the autosave. Fixed with `CanCopyAutosave(_slots, _entries)` looking up slot `0` in `_slots`. Also disabled book tabs visually while confirming or busy (`UpdateTabs` called from `UpdateActions`), made clicking the already-selected tab a no-op (matching Left/Right), ignored simultaneous Left+Right, and updated the stale `Navigate` doc comment. Added tests in `SaveOrderTests.cs:144-171`.
3. **Low — Timestamp edge cases (`SaveLibrary.cs:777, 786-791`, commit `ee8877c9`):**
   `SavedTicks` would throw on a null entry and shifted `DateTimeKind.Unspecified` ISO timestamps by local timezone (unlike `AnywhereLoadView.SavedAt`'s `AssumeUniversal`), and `IndexSlotsNewestFirstTimed` did not catch `ArgumentOutOfRangeException` on corrupt file mtimes. Hardened both and added tests in `SaveOrderTests.cs:64-83`.
4. **Coverage (Lead note) — Live load-anywhere from battle → sphere save (`SaveBooksTest.cs:133-155, 160-165, 200-210`, `docs/dev-tools.md:419-425`, commit `85674909`):**
   Extended `--selftest-save-books` to enter a battle (`8,0,4`, `LoadAvailability == 3`), load Anywhere quick save `Q-1` from battle, verify `game.AnywhereActive == true`, talk to the Besaid sphere, switch to Classic, and write Classic `ffx_002`. Also asserted in every `SphereSave` that the other book's numbered count does not change and Classic saves write no `.png` thumbnail. Picture: `.scratch/saves-anywhere-2/after/save-books-classic-tab-after-battle-load.png`.

## Verification

- **Before fixes (`a8a62d54`):**
  - `python3 -I tools/check-privacy.py`: `privacy: clean`
  - `tools/unity.sh check`: `FFXU compile ok`
  - `tools/unity.sh test EditMode "Save|Load|Quick"`: `246` total, `243` passed, `0` failed, `3` skipped (note: `SaveOrderTests` had 13 cases before review, not 15 as noted in `REPORT.md`)
  - x-boss `--selftest-save-books --devsave=7`: `PASS`, `0` exceptions/errors
- **After fixes (`85674909`):**
  - `python3 -I tools/check-privacy.py`: `privacy: clean`
  - `tools/unity.sh check`: `FFXU compile ok`
  - `tools/unity.sh test EditMode "Save|Load|Quick"`: `248` total, `245` passed, `0` failed, `3` skipped (`SaveOrderTests`: `15/15` passed)
  - `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`
  - x-boss `--selftest-save-books --devsave=7` (`20261210-015838-1339665`): `PASS` (`Save 1 @14:59:10.977, Autosave @14:58:53.177, Q-1 @14:58:50.686`; battle load-anywhere from code 3 left battle and loaded `Q-1` into Anywhere book, then sphere saved Classic `ffx_002` with no `.png` and Anywhere untouched; `0` exception/error lines)
  - x-left `tools/xleft.sh sweep 7 15 27`: `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.895 / 9.473 (0–255)` (`7`: 9.473, `15`: 6.895, `27`: 6.667)
- **Rules & cost:** IL2CPP-safe, no per-frame allocations or sorts (one `O(n log n)` sort on book open/switch), `upstream/` untouched, settings assets restored, no game data committed.

## Owner check

> **B187 Saves order and both books.** In Esc → Saves → Anywhere, the newest save is always on top regardless of kind (slot saves, autosaves and quick saves mixed by write time). After loading any Anywhere save (quick load, Anywhere tab, or load-anywhere from battle), a save sphere opens on the Anywhere book and ← / → (or clicking the tab) switches to Classic; "New save" there writes a Classic save (no thumbnail) without changing your active book. The reverse also works: after a Classic load, a sphere can save on the Anywhere tab.

## Follow-ups

None.
