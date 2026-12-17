# B490 devboot-sphere-totals: the developers' boot loader rebuilds the sphere grid totals

B484 follow-up 1 (BACKLOG "B484 save-editor-2"). The developers' boot loader (`--devsave=N` path) copies a save in
but leaves the sphere grid totals out, so stats before gear read as the bonus alone until the first in-game load.
Dev saves only, but every self-test and lane run on a devsave sees wrong stats.

## Do

1. Find the boot loader's copy step (native, near the save editor's notes in
   `native/ffx-unity-core/src/save_editor/stats.rs` around "eiAbmParaGet").
2. After the copy, run the same rebuild the game's own load path runs (`eiAbmParaGet`, then `MsSetSaveParam` for
   all eighteen), as the in-game load does.
3. Test that fails first: after a dev boot, a character's Strength equals base + sphere grid + gear, not the bonus
   alone (native test on a fixture, or the existing save-editor self-test reading stats right after boot).

## Checks

- Native tests for `native/ffx-unity-core` (clippy clean); rebuild and install the plug-in as the native README says.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "SaveEditor|DevSave|QuitCodes|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live (developer saves only): devsave 108 boot, Tidus's Strength in the log equals the in-game-load value.
