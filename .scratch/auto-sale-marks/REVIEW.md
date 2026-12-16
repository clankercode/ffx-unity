land with follow-ups
reviewed head c7986b4fe

# Review of lane B449 auto-sale-marks (glm-5.4, high)

Started from the lane's `3d2caff33` (merged ffxu-dev `0380f1662` as `982f379e0`). API numbers 31, 32 and 33 were
still free on ffxu-dev, so they stay. Every fix is its own commit with a test that failed before it; the failing
runs are kept under `.scratch/auto-sale-marks/review/` (`prefix-tests.xml`, `mid.xml`, `pre5.out`).

## Findings and fixes

1. **The arrival rule marked the wrong piece and missed the right one** (`08d30a45d`, `ca4086259`).
   The lane took any slot that came to hold a kind the table had more of for new gear. A piece customized where it
   lies can get a new name, so the player's own weapon was marked; a won piece swapped in where a same-name weapon
   with other abilities stood gained no kind, so the one real exchange case was missed. Now: a free slot taken, or,
   only while the results gear exchange is under way, a piece swapped in where another stood. Anything else that
   changes where it lies is never new gear.
   My own first version counted the "before" copies from the piece that was swapped out, so a won piece taking the
   place of one of a pair was never marked; the exchange test caught it and `ca4086259` fixes it.
2. **A table changed during a load, a room change, the title or a save was compared** (`08d30a45d`, `06722e0f6`).
   Gear a load brought could be taken for gear that arrived, and a same-save reload too. Such a table is now never
   compared: the watch waits and takes a new baseline. The game does rewrite the table's identity bytes around a
   battle; run 2 below logged it twice, both skipped. The log now says so once each time.
3. **A kind left the remembered list only when its last marked piece did** (`f142e59d6`).
   With two of a kind marked and one unmarked, the kind stayed and the next one to arrive was marked again: gear the
   player had just declined to sell. One piece unmarked or made a favourite now takes its kind off (a mod's `set`
   alike); selling pieces keeps it. This is a deliberate change of policy; veto if you want the lane's rule back.
4. **The marks file** (`70d78c5fd`). A version 1 file loaded without seeding the remembered list, so nothing was ever
   auto-marked for a player with marks from B391 until they marked again; a file that did not parse threw out of
   `SetSaveIdentity` (null dereference outside the catch), so the store stayed empty. Both fixed: the step-up, and a
   file that does not load gives what it can and an empty store otherwise. Atomic write and per-save scope were
   already right (one file per save key under `equip-marks/`, temp file and replace).
5. **Lua API 33** (`02e49155d`). The runtime raised `equip_mark_changed` for the queued marks and then cleared the
   queue, so a mark set inside a handler was dropped with its batch: a mod that marks another piece on each event
   lost every second mark and none was announced again. Each change is now taken before its handler runs: a
   handler's mark is announced next frame, never lost, one event a frame for a handler that always answers.
   `ffxu.equip_marks.set` also answered with the last game's gear on the title and with no game: it needs a valid
   save block off the title now. Argument types, unknown ids, budgets and mod reload were already sandboxed as the
   rest (API 32 mods see none of it; bad calls throw).
6. **A rebuilt or sorted list could fake an arrival** (``4210a32b3``). "Empty slot fills" alone takes a held piece
   written where nothing stood for new gear. New gear is now a piece the table holds more of than before, always.
7. Small: the native cost test I added first measured nothing (`5490ad6c4`), and the three split test files got
   their `.meta` files (`d42391eb4`).

## Checks (all on the reviewed head unless said)

- Native: `tools/native.sh clippy` clean; `test linux` 956 passed, 0 failed, 2 ignored; `build linux` and
  `install-unity linux` OK. `an_update_with_nothing_changed_costs_microseconds`: 2,398 ns an update with nothing
  changed (one 4,400-byte read and the stamp).
- `tools/unity.sh check`: compile ok.
- EditMode, the prompt's filter plus `BattleInfoTests|CaptureFloatTests|AutoSaleMarks|Api33|SettingsChoiceGroups`:
  590 passed, 0 failed, 0 skipped. Before the fixes 8 of the then 15 lane and review tests failed; after fix 4,
  19 of 19.
- Live (x-left, developer save 79, `--battle=17,0,1`, Mono player built here, four runs, all exit 0, 0 exceptions):
  - Run 1 `--selftest-auto-sale`: PASS, the Equip page toggle marks slot 93 and remembers the kind.
  - Run 2 with `--auto-sale-remember=0x5039:0:0:1:0x8022:0xffff:0xffff:0xffff`: PASS. Log: `ffx auto-sale: 1 piece
    marked for sale: slot 93 (name 0x5039)`, exactly one such line; two `the equipment table changed while the game
    was not still; not compared` lines (around the battle) and nothing marked for them. Results row shows `$`,
    Equip row 12 shows `$`.
  - `EquipmentTableStamp`: 19 (run 1) and 22 (run 2) ns a call over 2,000 calls, 42 and 26
    in the two runs before the last fix: the only native call a frame while nothing changes.
  - One lane test came out Inconclusive once (`AGearMarkedForSaleIsRememberedByWhatItIsWhateverSlotItIsIn`): the
    test-isolation guard saw the real settings file change while another lane's player was live on this box. It
    passed in every other run; no product issue.
- Not run: a purchase at a shop (no developer save known to reach one; it is the same free-slot path as the drop),
  and a live full-inventory swap (see follow-ups).

## Follow-ups

1. Live check of a real full-inventory swap. `--selftest-gear-exchange` opens and checks the screen but never swaps,
   so the exchange rule is unit-tested only, and its live window (`GearFull`, states `0x1c..0x29`, 8 frames of
   grace) comes from reading `BattleEndView`. A swap step there with `--auto-sale-remember` would close it.
2. A won piece identical to the held one (same name, owner, slots, abilities) swapped in with the inventory full
   leaves the table byte for byte the same, and the game's swap state is the cancel's too: unobservable, not marked.
   Its results row still shows `$`.
3. Gear that arrives while the game is not still (a story gift during a room change) is not marked.
4. A marks file from a newer FFXU is loaded as far as it parses and then rewritten as version 2 on the next write.
5. The policy in finding 3 is the lead's or the owner's call.
6. Fixes 1 to 3 were rewritten once to add a missing `using` that only the first test run showed; compile is verified
   per commit only from the final head.
7. `--auto-sale-remember` is read by the auto-sale self-test only, so no other self-test can run with a kind
   remembered; a small shared hook would let the shop and exchange self-tests do it.

## Stills for the lead (from the last two runs, copied back)

.scratch/auto-sale-marks/review/stills/ (not read by me; the names are the self-test's):
  - `01-results-first-win.png`: run 1, results list, the won Ice Brand with no glyph (nothing remembered yet).
  - `02-equip-first-marked.png`: run 1, Equip page, weapon list row 12 `$` after the player's own toggle.
  - `03-results-glyph.png`: run 2, results list, `$` on the won Ice Brand, set by the watch as it arrived.
  - `04-equip-auto-marked.png`: run 2, Equip page, weapon list row 12 `$` from the watch.
