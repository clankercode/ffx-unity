# B518 save-editor-5: the save editor's blitzball players (levels, techs, team sizes)

The owner's save editor (B416 slice 1; BACKLOG "Save editor" lists the slices). This lane is **slice 5: blitzball**,
the last slice. Slices 1, 2 and 4 landed (B416 f9daf1332, B484 993a072ad, B457 3cbff2ae5); slice 3 (B499 gear) is in
review: don't touch its section.

## What is known

- Pattern: bundled opt-in cheat mod `StreamingAssets/mods/save-editor/` (`cheats = true`), native
  `native/ffx-unity-core/src/save_editor.rs` + `save_editor/{items,stats}.rs` (typed, queued edits written at the
  frame boundary; refusals in battle, save/load, room change, locked cutscene, no game), Lua `ffxu.save` reads and
  `ffxu.cheats.save_*` writes. Read `.scratch/landed/save-editor-4/` and `.scratch/landed/save-editor-2/` (REPORT,
  REVIEW) in the main tree first, and follow slice 4's shape: add a section, not a rewrite.
- Blitzball in the save, `upstream/ffx-rust/docs/formats/save.md` (read-only) ~l.216 and ~l.278-286:
  `BlitzballTeamSizes` (6 × u8; team 5 is the Aurochs, the stadium is refused while `[5] < 6`, at most 8),
  `BlitzballPlayerTechsLearnedPage1/2` (60 × u32 bits), `BlitzballPlayerTechs` (60 × 5 × u8 slots),
  `BlitzballPlayerTechSlots` (60 × u8, set from the level after a match: 0 below 3, then 1..5 from 3, 7, 12, 20, 30),
  `BlitzballPlayerLevels` (60 × u8). Player and tech names: the game's own text (the blitz lanes B384/B389/B413 read
  them: reuse their readers, don't copy them).
- Lua API: ffxu-dev is at 42; 43-46 are taken by lanes in flight. Take **47** and say so in docs/modding.md.

## Do

1. **List:** each team's players (Aurochs first), each player's level, tech slots in use/available, the five equipped
   techs, and the learned techs by name.
2. **Edit:** set a player's level (1-99) and its tech slot count the game's way (from the level, as the game does after
   a match); learn / forget a tech (bits); set the five equipped slots (only learned techs, slots within the count).
   No team-size or roster edits in this slice unless the game's own signing routine is easy to call (then say how and
   test it).
3. **Safe writes only,** as slices 1/2/4: exact bytes, refused during a blitzball game and the other refusals, toasts
   the same way.
4. **Tests that fail first:** native rule tests per write (exact bytes for level, slot count from the level, tech bit
   set/clear, equipped slot write, refusal of an unlearned tech or a slot past the count), the Lua API gate, the mod
   section in EditMode, the ABI census.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/native.sh build linux` + `install-unity linux`;
  `tools/unity.sh check`;
  `tools/unity.sh test EditMode "SaveEditor|Modding|NativeExports|Cheat|ModActions|Blitz|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (use the real class names; add yours) and `python3 -I tools/check-test-filter.py` on it.
- Live, hidden on x-boss with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/save-editor-5`, developer saves only (one after
  blitzball is unlocked): raise Tidus's level, learn and equip a tech, save in game and reload: the edit is still there
  (log lines; you don't read pictures). Stills of the section for the lead.

## Not this lane

Gear (slice 3, B499).

Runner: DeepSeek-Flash (trial); Opus-high review (native writes).
