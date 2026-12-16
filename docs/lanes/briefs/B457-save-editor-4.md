# B457 save-editor-4: the save editor's items, key items and Al Bhed primers

The owner's save editor (B416 slice 1, brief `B416-save-editor-1.md`; BACKLOG "Save editor" at the top lists the
slices). This lane is **slice 4: party items** (items and counts, key items, Al Bhed primers).

## What is known

- Slice 1 landed f9daf1332: bundled opt-in cheat mod `StreamingAssets/mods/save-editor/` (`cheats = true`), native
  `native/ffx-unity-core/src/save_editor.rs` (typed, queued edits written at the frame boundary, refusals in battle,
  save/load, room change, locked cutscene, no game), Lua `ffxu.save` reads and `ffxu.cheats.save_*` writes. Read its
  REPORT/REVIEW in `.scratch/landed/save-editor-1/` first and follow the same pattern: add a section, not a rewrite.
- Grants already exist: `grant_item` (B415 grant-spheres, `grant-ap` mod) and item names (`ffxu.item_name`, API 29).
  The Primer Helper mod (B396/B399) reads the primer bits: the editor must read the same bits, and the helper must
  show the change at once.
- Lua API: ffxu-dev is at 33; 34 and 35 are taken by lanes in flight (B436, B422). Take **36** and say so.

## Do

1. **Items:** list every item with its count (in the game's inventory order), set a count (0-99; 0 removes it the way
   the game does), add an item the player lacks. Use the game's own inventory rules (slot order, max 99).
2. **Key items:** list all, toggle owned. Mark ones whose removal could block the story (e.g. ones a script checks
   to open a path) and ask for a second press to confirm removal.
3. **Al Bhed primers:** list I-XXVI, toggle owned; the Primer Helper and the Al Bhed text (learned letters) follow.
4. Safe writes only, as slice 1: exact bytes, refusals and toasts the same way.
5. Tests that fail first: native rule tests for each write (exact bytes for item count/add/remove, key item bit,
   primer bit and the learned-letter effect), refusals, the API gate, the mod section in EditMode, ABI census.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/native.sh build linux` + `install-unity linux`;
  `tools/unity.sh check`;
  `tools/unity.sh test EditMode "SaveEditor|Modding|NativeExports|Cheat|ModActions|PrimerHelper|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/save-editor-4`, developer saves only: set a count, add and remove
  an item, toggle a primer and see the Primer Helper follow, save in game and reload. Stills for the lead (glm54:
  don't read them yourself).

## Not this lane

Party/aeon stats (slice 2), gear (slice 3), blitzball (slice 5).

Runner: glm54; Opus-high review (native writes).
