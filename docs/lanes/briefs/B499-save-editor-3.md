# B499 save-editor-3: the save editor's gear (weapons, armour) and their auto-abilities

The owner's save editor (B416 slice 1, brief `B416-save-editor-1.md`; BACKLOG "Save editor" at the top lists the
slices). This lane is **slice 3: gear**. Slices 1, 2 and 4 landed (B416 f9daf1332, B484 993a072ad, B457 3cbff2ae5).

## What is known

- Pattern: bundled opt-in cheat mod `StreamingAssets/mods/save-editor/` (`cheats = true`), native
  `native/ffx-unity-core/src/save_editor.rs` + `save_editor/{items,stats}.rs` (typed, queued edits written at the
  frame boundary; refusals in battle, save/load, room change, locked cutscene, no game), Lua `ffxu.save` reads and
  `ffxu.cheats.save_*` writes. Read `.scratch/landed/save-editor-4/` and `.scratch/landed/save-editor-2/` (REPORT,
  REVIEW) in the main tree first, and follow slice 4's shape: add a section, not a rewrite.
- Save layout: `upstream/ffx-rust/docs/formats/save.md` (read-only) ~l.234: `0x449c`, 200 × 22 bytes, `equipment`
  (`g_Equipment`, see `docs/formats/kernel.md`): each slot's owner, type (weapon/armour), name/model, slot count,
  auto-abilities (4 × u16), equipped flag. ~l.257: the party's `auto_ability_effects` are rebuilt from the equipped
  gear by `MsSetSaveParam` (B484/B490 call it: `save_editor/stats.rs`, `devboot.rs`).
- Names: the game's own localized names for gear and auto-abilities (kernel text; `ffxu.item_name` style; B410
  customize-gear-info shows auto-ability names already: reuse its reader).
- Lua API: ffxu-dev is at **42**. Take **43** and say so in docs/modding.md (another lane takes 44).

## Do

1. **List gear:** every equipment slot in use, in the game's order: owner, weapon/armour, name, slots used/total,
   its auto-abilities by name, equipped by whom.
2. **Edit:** change an auto-ability in a slot (from the game's list of auto-abilities valid for that gear type), clear
   a slot, change the slot count (1-4, never fewer than the abilities present). Refuse edits to equipped gear while
   in battle (as all writes). After an edit to equipped gear, rebuild the wearer's derived stats the game's way
   (`MsSetSaveParam`, as B484 does), so stats change at once.
3. **Safe writes only,** as slices 1/2/4: exact bytes, refusals and toasts the same way. No adding brand-new gear in
   this slice (unless the game's own "obtain equipment" routine is easy to call: then say how and test it).
4. **Tests that fail first:** native rule tests per write (exact bytes for ability set/clear, slot count, refusal of
   fewer slots than abilities, refusal on unknown ability ids for the type), the stat rebuild call after an edit to
   equipped gear, the Lua API gate, the mod section in EditMode, the ABI census.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/native.sh build linux` + `install-unity linux`;
  `tools/unity.sh check`;
  `tools/unity.sh test EditMode "SaveEditor|Modding|NativeExports|Cheat|ModActions|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (+ any class you add) and `python3 -I tools/check-test-filter.py` on it.
- Live, hidden on x-boss via tools/xleft.sh with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/save-editor-3`, developer
  saves only (e.g. `--devsave=108`): add an auto-ability to Tidus's equipped weapon, see his stats/ability change,
  save in game and reload, the edit is still there. Quote the log lines (you don't read pictures).

## Not this lane

Blitzball (slice 5).

Runner: DeepSeek-Flash (trial); Opus-high review (native writes).
