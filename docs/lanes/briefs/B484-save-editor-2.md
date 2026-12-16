# B484 save-editor-2: the save editor's party and aeon attributes

The owner's save editor (B416 slice 1, brief `B416-save-editor-1.md`; BACKLOG "Save editor" at the top lists the
slices). This lane is **slice 2: party and aeon attributes**. Slice 4 (items, key items, primers) landed as B457
3cbff2ae5: follow its pattern.

## What is known

- Slice 1 landed f9daf1332: bundled opt-in cheat mod `StreamingAssets/mods/save-editor/` (`cheats = true`), native
  `native/ffx-unity-core/src/save_editor.rs` (typed, queued edits written at the frame boundary, refusals in battle,
  save/load, room change, locked cutscene, no game), Lua `ffxu.save` reads and `ffxu.cheats.save_*` writes. Read the
  REPORT/REVIEW of B416 and B457 in the ticket log (`../ffxu-ticket-log/lanes/save-editor-*`) first and add a section,
  not a rewrite.
- Character stats are read already by the status pages (B162 status-page, B392 aeons-page-ux) and the party picker:
  use the same offsets and names.
- Lua API: ffxu-dev is at 37; B473 mods-requests-2 may take 38. Take **39** and say so.

## Do

1. **Party:** per character, HP/MP and their maximums, Strength, Defense, Magic, Magic Defense, Agility, Luck,
   Evasion, Accuracy, AP and S.Lv, Overdrive mode (learned modes and the current one), learned abilities (toggle),
   kills. Use the game's own limits (e.g. max HP 9,999 unless Break HP Limit is equipped, stats 255) and refuse values
   the game can't hold, with a toast saying why.
2. **Aeons:** the same stats the game keeps for aeons, and their learned abilities.
3. Safe writes only, as slices 1 and 4: exact bytes, refusals and toasts the same way. Current HP/MP never above max.
4. Tests that fail first: native rule tests for each write (exact bytes and limits), refusals, the API gate, the mod
   section in EditMode, ABI census.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/native.sh build linux` + `install-unity linux`;
  `tools/unity.sh check`;
  `tools/unity.sh test EditMode "SaveEditor|Modding|NativeExports|Cheat|ModActions|StatusPage|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/save-editor-2`, developer saves only: change a stat and an
  ability, see the status page follow, save in game and reload. Stills for the lead (glm54: don't read them yourself).

## Not this lane

Gear (slice 3), blitzball (slice 5).

Runner: glm54; Opus-high review (native writes).
