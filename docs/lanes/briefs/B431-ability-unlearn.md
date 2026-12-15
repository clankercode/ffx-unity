# B431 ability-unlearn: a mod to unlearn abilities, from Triangle › Abilities

Owner request 2026-12-16 (in chat): "a plugin (with integration to character abilities list page via triangle menu)
that allows unlearning an ability. can be used to curate ability lists later to remove like 'extract speed' and other
such useless abilities."

Runner: MiniMax M4 (owner's pick, to see how it does).

## What is known

- Triangle › Abilities is FFXU's own page: `Runtime/UI/FieldMenu/AbilitiesPage.cs` and `AbilitiesModel.cs` (tabs by
  command record `+0x18`, cells with the game's entry index, name, MP, greying); self-test `AbilitiesPageSelfTest.cs`.
- The save editor (B416, Mod API 26, `StreamingAssets/mods/save-editor/`, `native/ffx-unity-core/src/save_editor.rs`)
  already edits the running game's save block through a queued, gated path (refused in battle, during menus that
  hold the block, before a game is loaded) and is a cheat mod (`cheats = true` sections fold and grey while
  Settings › Mods › Allow cheat mods is off). Its Ronso Rage edit (`g_SaveSharedCommands`) is the nearest example:
  per-ability bits, a refusal list, and the game's own menu refresh afterwards.
- A character's learned abilities live in their `ply_save` record (`PLY_SAVE 0x0113205c`, `0x94` bytes each);
  find the exact learned-command bits and the game's own get/set functions (`MsGetSaveCommand`-style, see
  `docs/modding.md` and `upstream/ffx-rust`, read only) rather than poking raw offsets.
- Mod API: 25 = blitz-scorers-cheat, 26 = save-editor, 27 = B399, 28 = B421, 29 = B415. Take **30** if a new API is
  needed.

## Do

1. A bundled cheat mod "Ability Curator" (off by default): on Triangle › Abilities, the selected ability of the
   shown character gets an "Unlearn" action (mouse, keys and pad), with a confirm. It also lists unlearned abilities
   so each can be learned again (undo), across saves.
2. Rules, as native checks with tests that fail first: never unlearn in battle or while the game holds the block;
   refuse abilities that would break the game (anything the story needs, an aeon's or a character's only command in
   a group, Overdrive modes, Kimahri's starting Rages — list and justify each); say what happens to the Sphere Grid
   node that taught it (the node stays activated; say whether the game ever re-grants the bit and test it).
3. Esc › Mods page for the mod: per character, the unlearned list with "Learn again"; the cheats-off rule as the
   save editor has it.
4. Ability names from the game's own text (no typed-in game names in git).
5. Docs: `docs/modding.md` for any new API; the mod's own README line in the Mods page.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux` (if native changes), `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Abilities|SaveEditor|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ability-unlearn`, developer saves only: unlearn an ability,
  save, reload, it stays gone; learn it again; refusal in battle; stills of the Abilities page action and the Mods
  page, Classic + Remastered.

## Not this lane

- Hiding abilities without unlearning them (a display filter) — a possible follow-up if the owner wants both.
