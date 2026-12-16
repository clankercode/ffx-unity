ready 51c6af6fa

# B457 save-editor-4: items, key items and Al Bhed Primers (Lua mod API 36)

Branch `lane/save-editor-4` in `/data/projects/ffx-unity-wt/save-editor-4`, four commits on `49d3767b4`. The native
library the player needs is installed (`tools/native.sh install-unity linux`, built at `49d3767b4`).

## What changed

- `dddaa81f2` native: `native/ffx-unity-core/src/save_editor/items.rs`. Three read sections (`items`, `key_items`,
  `primers`) and three typed edits on slice 1's queue and gate: `set_item_count` (one `MsSaveItemUse` with the
  difference: a held item's count changes, a missing item goes to the first free slot, 0 removes it the way using the
  last one does), `set_key_item` (a bit of `g_SaveImportant` through the game's own set/reset; releasing one a shipped
  script asks for is refused unless `confirm` is true), `set_primer` (`TkMsImportantSet` plus the letter bit, or the
  reset plus clearing it). No new C export: the ABI census is unchanged.
- `a558b6c39` host and mod: `ModHost.Api36.cs` (`ffxu.save.items/key_items/primers`, read-only; the three
  `ffxu.cheats.save_set_*` calls through `QueueSaveEdit`; `ffxu.data.key_item_name`), hooks in `Api26`, `Api3` and
  `ShortReasons`, `ModManifest.CurrentApi = 36`, the bundled Save Editor at `api = 36` with a seventh, cheat-locked
  section whose one row (31 of the 32 entries) opens a window over the field with three tabs.
- `34a8af655`: the window's list is built by `ffxu.task`, 16 cards a slice. The first live run stopped the mod
  ("took too long ... menu action 'lists:items': over its 4 ms budget"): 112 cards with 112 name reads never fit a
  menu handler.
- `51c6af6fa`: `docs/modding.md` API 36 section, the bundled mod paragraph and the test list.

## Tests

- Native: `save_editor::` filter 26 passed, 0 failed (slice 1's 12 + 14 new). Full `tools/native.sh test linux`
  exit 0, "0 game-gated tests skipped (game folder present)". `tools/native.sh clippy` clean.
  (`nattest.log`, `clippy-2.log` here.) The new game-gated ones diff the whole test memory around each write on the
  game's ported routines, pin the catalogue walk against `ms_important_ptr` and `tk_calc_important_list_max` on the
  shipped table, rebuild the story list from the shipped event scripts, and run the inventory rules on the
  developers' saves.
- EditMode, the brief's filter, on the final sources: 320 total, 320 passed, 0 failed, 0 skipped (`em3.xml`).
  `tools/unity.sh check` ok. `SaveEditorTests` is 11 tests: the API gate (a mod at 35 sees none of it), read-only
  tables and `nil` with no game, the typed queue and answers for all three ops, bad arguments, the two new refusal
  toasts, the bundled mod's 7 sections and 31 entries, 0 B between events.

## Live run (developer save only)

Headless on x-left from `/data/shared/ffxu-runs/save-editor-4`, player synced at `a558b6c39` with the task fix:
`--selftest-save-editor-lists --devsave=108 --mods --language=en --assume-focus --mute`. PASS
(`live-pass.log` here). On save 108 (sins00, 78 of 112 bag slots used):

- Esc › Mods: the section is collapsed and greyed with cheat mods off, open with them on; its Items button opens the
  window (112 cards, 3 tabs, 6 steps) once the Esc menu is closed.
- Mana Tablet ×7 → ×8 → ×7 → ×8; Potion (not held) ×1 added, then removed.
- Key items, 25 cards: Mark of Conquest held in one press; Cloudy Mirror held, then its release refused once
  ("a key item the game checks for: press again to confirm") and done on the second press.
- Primers: the Primer Helper's own window read "Al Bhed Primers (25/26)", the editor learned Primer XXVI, and the
  helper read "(26/26)" in the same second.
- Saved in game, reloaded from that save: Mana Tablet ×8, Potion ×0, Mark of Conquest held, Cloudy Mirror as before,
  Primer XXVI known.

## Stills for the lead (I did not read them)

`/data/projects/ffx-unity-wt/save-editor-4/.scratch/save-editor-4/stills/`, 1280×720: `01-mods-cheats-off`,
`02-mods-cheats-on`, `03-items-window`, `04-items-count`, `05-item-added`, `06-key-items`, `07-key-story-held`,
`08-key-story-press-once`, `09-primers-before`, `10-primer-helper-follows`, `11-after-reload` (`.png` each).
To check: the names are the game's own text and fit their cards, the badges and the gold "game checks" mark read well,
and both windows (Save Editor and Primer Helper) are visible in 09 and 10.

## Follow-ups

- API number: I took 36 as told (34 and 35 are other lanes'); the lead renumbers at merge if needed.
- The window takes about 8 frames to appear (one slice a frame); it shows after leaving the Esc menu, like every window.
- Cards and tabs are clicked with the mouse, as API 28 cards are.
- 31 of the 32 Mods-page entries are used: slice 5 (blitzball) must open a window too, or the cap must grow.
- "Story" key items are the 19 a shipped event script asks for by id: the celestial weapons' items and the Magus
  Sisters'. Aeon's Soul, Summoner's Soul and Jecht's Sphere are not script-checked, so they release in one press.
  Key item 0xa022 is a blank catalogue record and is not listed.
- Adding an item marks nothing acquired, which is what the game's own add does: the Item menu shows no "new" mark.
- The save's primer counter (save+0xc4c) is left alone.
- The Al Bhed text following a learned letter is by code reading (the text cache depends on the primer mask); no
  dialogue was on screen live, only the Primer Helper's count.
- x-left run folder removed (`tools/xleft.sh clean --all`, 265 MB); no owner save was opened.
