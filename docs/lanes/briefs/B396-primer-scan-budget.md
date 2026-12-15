# B396 primer-scan-budget: "Scan all my saves" stops Primer Helper; Primer Helper on by default; Mods › Logs page

Owner (2026-12-15, in chat, build 194): "i ran the 'check all my saves' thing for the primer helper (which should be
enabled by default btw), and the plugin crashed ... we should have a way through the UI to view logs, maybe under
Mods > Logs or something."

## What is known

- The owner's `Player.log` (lead read it; lanes never open `~/.config/unity3d/`) has, after the scan:
  `[mod primer-helper] primers_scanned: stopped after 4 ms (its budget): an endless loop?` and the mod was stopped
  (`ModHost.Fail`). Not a crash of FFXU: the mod's `primers_scanned` handler ran past `ModHost.EventBudgetMs` (4 ms).
- The owner has many saves: about 300 save-anywhere saves (`anywhere/`) and about 1,900 entries under the Classic
  books. The scan itself runs off the handler (`ffxu.primers.scan()`); the handler then calls `ffxu.primers.last()`.
- `ModHost.Api18.cs` `PrimerLast` → `PrimerResultTable` builds one Lua table per save (name, book, slot, mask, count),
  plus 26 holder lists, and wraps each in `ReadOnly(...)` (a Lua call per table) **inside the mod's own call**, so
  FFXU's own marshalling is charged to the mod's 4 ms (`ModBudget`; see `ReadOnly`'s "review B134" comment). Then
  `main.lua` `draw()` walks every missing primer's holders and builds per-save rows, also O(saves).
- Primer Helper's `mod.toml` has `enabled = false`.
- Mod log lines: `ModRuntime.Logs` (last 128 lines, `modId: text`) exists; `ffxu.log`/`print` go through
  `ModHost.ModLog`; errors through `_services.Log(m.Id, m.Error, true)`. Esc › Mods (`Runtime/UI/ModsPage.cs`) shows
  each mod's error on its row but there is no log view.

## Do

1. **The class, not the instance:** host-side work must not be charged to a mod's budget. Any ffxu API call whose
   host cost grows with the player's data (save lists, scan results, data tables) either builds its value outside the
   mod's budget (before the call, or with the budget paused/credited for host work), or returns a compact value
   (e.g. counts plus a lazy per-save accessor) so the Lua side does not need O(saves) tables. Census every API that
   returns lists sized by player data (primers, saves, mods, data tables) and say which are safe; fix those that are not.
2. **Primer Helper itself:** make its `primers_scanned` and `draw` work bounded (cap rows built; per-save work only
   for the rows shown), so 5,000 saves stay well under the budget. Keep its window and the Esc › Mods actions as they are.
3. **When a mod is stopped for its budget**, the toast and the Mods page should say so plainly ("Primer Helper took too
   long and was stopped; see Mods › Logs"), and the mod can be turned on again from its row without a restart (check
   what exists; add it if missing).
4. **Primer Helper on by default** (`enabled = true`). Existing players who never touched its switch get it on once
   (a versioned one-time migration like `UserSettings.UnderwaterVersion`; a player who turned it off keeps it off).
5. **Esc › Mods › Logs:** a page that shows the mod log (newest last, scrolls, each line `time · mod · text`, errors in
   the error colour), with a mod filter (All / one mod), Copy (to clipboard) and Clear. Keep more than 128 lines if
   cheap (e.g. 1,000, ring buffer, no per-frame allocation). Also a button "Open log folder" that opens the folder
   holding `Player.log` (desktop only; no-op with a toast elsewhere). Works with mouse, keys and pad; same look as
   the other Mods pages (B350 menu-chrome, B357 mods-ui).
6. Tests that fail first: a primers result of 5,000 synthetic saves read by a mod handler within its budget (EditMode,
   fake services, count-based `ModBudget.Steps`, not wall clock); the budget-stop message; the one-time enable
   migration (untouched → on, off by choice → stays off); the log ring buffer (order, cap, filter).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Modding|PrimerHelper|MinimapPrimer|ModsPage|LuaApi|Primer"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/primer-scan-budget`, developer saves only: make a synthetic
  save folder with 2,000+ copies of developer saves in a scratch data dir (never the owner's), run Scan all my saves
  from Esc › Mods and from the sphere screen, and show the mod still running; open Mods › Logs (picture, look at it).
- No sweep needed unless drawing code changes.

## Not this lane

- The scan's own reading speed (B365); the primer cheats' rules.

## Added 2026-12-15 (owner asked about background work)

7. `ffxu.task(fn)`: run long mod work as a coroutine, resumed once per frame, each resume on its own budget
   (main thread only, stopped with the mod; a task that never yields is still stopped). Document it in
   `docs/modding.md` with an example; test 10x-budget work in yielded chunks finishes.
