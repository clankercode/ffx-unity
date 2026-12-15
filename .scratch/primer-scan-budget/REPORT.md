ready 30b8ffd79

**Cause.** `ffxu.primers.last()` built a read-only Lua table per save, plus holder lists, inside the handler's 4 ms budget. Primer Helper then sorted every save to draw. At ~2,200 saves that host work alone stopped the mod.

**Fixes.**
- fd77c389c:
  - Host work credited off the mod budget (≤50 ms a call).
  - Lazy `saves`/`holders`; host-ranked `ffxu.primers.holding`.
  - Primer Helper draws 8 rows plus "... N more saves".
  - Plain stop wording; the mod's row turns it back on.
  - On by default, with a one-time migration.
  - `ffxu.task(fn)` (API 22); 1,000-line log ring.
- 1f0370fce: Esc › Mods › Logs page:
  - `time · mod · text`, newest last, errors in #ffb4a8.
  - Filter, Copy, Clear; Open log folder on desktop only.
  - Mouse, keys and pad. API 22 docs with a task example.
- 61e2e1612: found live. The feed merged different mod toasts less than a second apart (all use id 0), losing the second. Rows now merge only when their text matches.
- b11d54b2c: `--primer-copies=N` self-test; Primer Helper logs each scan.
- 30b8ffd79: `ffxu.yield()` (= `coroutine.yield`); task test: 10× budget in slices finishes, no-yield task stopped.

**Failed first.** Stop wording; 5,000-save handler stopped; 5,000-save draw stopped; default off; migration; `DifferentToastsWithinASecondAreTwoRows` (1 row, 2 expected).

**Census.** Only `last()` grew with the save count; other data APIs are charged, fixed-size or capped.

**Pictures** (read; .scratch/primer-scan-budget/shots):
- 06-logs: 7 lines; the last, in salmon, is Slow Poke "took too long and was stopped…".
- 05-many-window: 8 save rows, then "... 1578 more saves".
- 02-refused: two feed rows, the Slow Poke stop and the cheats-off refusal.

**Cost** (2,204 saves):
- Scan: 376 ms from Esc › Mods, 366 ms from the window.
- Primer Helper: 64 steps in its handler, 4,609 to draw (limit 20,000).
- 0 B allocated per log line once the ring is full; 0 B for an idle open Logs page.

**Checks.**
- `unity.sh check`: compile ok. After yield: Modding|PrimerHelper|LuaApi 201/201.
- EditMode, lane filter plus ModActionsView, UserSettings, Underwater, PickupFeed: 342 tests, 341 pass, 0 fail, 1 skip (developer-save timing).
- Live (x-boss headless, devsave 32, 2,200 copies): PASS on run 3. Run 2 found the toast bug.
- linux64 Mono build succeeded.
- Box cleaned (527 MB). Privacy clean before each commit. No sweep.

**Note.** Players who chose Off when Off was the default were never saved; they now get it on.
