# B416 save-editor-1: a save editor mod, slice 1 (party members, Omega Ruins chests)

The owner, 2026-12-15 23:0x: "a comprehensive save-file editor plugin. I say comprehensive but that is the goal and
not an immediate goal (we can do it chunk by chunk and have backlog tasks). For example: for the first set of things
to edit we should include which party members are available at that time, and also omega ruins flags (like whether
chests have been opened)."

This lane is slice 1. Later slices (lower priority, in `docs/lanes/BACKLOG.md`): party and aeon attributes; gear and
gear attributes; party items (with key items and primers); blitzball.

## What the editor is

A bundled, opt-in **cheat mod** `StreamingAssets/mods/save-editor/` (`enabled = false`, `cheats = true`), like
`grant-ap`, `primer-helper` and `blitz-scorers`. It edits the **running game's save block** (what the next save will
write), never the `.dat` files on disk. Its page lives under Esc › Mods, in sections that later slices add to. While
cheats are off, its edit sections are collapsed and greyed (the B415 rule for `grant-ap`; reuse it if B415 has
landed, otherwise do the same thing the same way and say so in the report).

Build it so later slices add sections, not rewrites: one native module with a small, typed edit queue; one Lua API
namespace (`ffxu.save` for reads, `ffxu.cheats.save_*` for writes); one mod with a section per area.

## Slice 1: do

1. **Party members available.** For each of the 7 party characters (and say what the game does for the aeon slots;
   don't edit them in this slice): show whether they can join (`ply_save +0x2c` bit 0, `MsGetSavePlyJoin`) and
   whether they are fixed (bit 2, `MsGetSavePlyFix`), and who is in the front line and the reserve (`IN_PARTY`
   `0x011307e8`, `OUT_PARTY`; `upstream/ffx-rust/crates/ffx-battle/src/save.rs`). Let the player turn "can join" on
   or off per character, and put a joined character into the party or take one out (the game's own
   `MsExchangeSaveParty` rules: a fixed character can't be removed, the front line keeps at least one, Tidus rules as
   the game has them). Find what the field menu's party picker (B150, `party_picker.rs`; formation B117) reads so the
   change shows there at once.
2. **Omega Ruins flags.** List every chest in the Omega Ruins rooms (`omeg00`, `omeg01`, ...) with what it gives and
   whether it is opened, and let the player set it opened or closed. There is no single treasure bitfield: B58
   `map-chests` audited all 397 event scripts and found that each room keeps its chests' bits in its own save
   variables (`.scratch/landed/map-chests/REPORT.md` "Flag used and why", and B58's chest census in the minimap code).
   Use that same census so the map's opened/closed icon and the editor agree. Also list any other Omega Ruins
   progress flags you can name with confidence (glyph-sphere doors, the Ultima/Omega Weapon fights, the save
   sphere), read-only if writing them is risky; the report says which and why. Describe the census so later slices
   can list chests in every area.
3. **Safe writes only.** Every write is queued and done on the game thread at the frame boundary (as the cheats
   `grant_ap`/`grant_item`/`set_blitz_goals` do), refused in battle, during a save/load, a room change, a cutscene
   with the menu locked, or before a game is loaded. Every refusal and success toasts like the other cheats; the
   pending-ticket cap and the done callback work the same way. Writes change only the bytes named. Refuse values the
   game can't hold (for example removing the last front-line member).
4. **The Lua API and docs.** New fields and functions are the next mod API number after `ffxu-dev`'s (check
   `ModManifest.CurrentApi` when you start and again before you finish: other lanes are taking 24 and 25). Document
   it in `docs/modding.md` under that API, with the read tables read-only and nil (not an error) when no game is
   loaded. No per-frame allocation from the mod's draw path: read on open and refresh only.
5. **Tests that fail first:** native rule tests for each refusal and for the exact bytes written (party join/fix,
   party slots, each Omega chest flag), the census lookup for the Omega rooms, ABI census (`NativeExportsTests.cs`,
   `native/ffx-unity-core/tests/smoke.c`), and EditMode tests for the mod's sections, the cheats-off fold/grey rule
   and the API gate.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/native.sh build linux` + `install-unity linux`;
  `tools/unity.sh check`;
  `tools/unity.sh test EditMode "SaveEditor|Modding|NativeExports|Cheat|ModActions|ModLogs|PartyPicker|Formation|MapMarkers|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live, developer saves only (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/save-editor-1`): take a character out of
  "can join" and back, swap party members, and confirm the field menu's party list follows; on a developer save that
  reaches Omega Ruins (find one in `docs/` or the debug launcher list; if none does, say so and use a warp with a
  developer save after the airship), open and close a chest flag, then confirm the room map's chest icon and the
  chest itself follow after a room reload. Save in game, reload that save, and confirm the edits stayed. Stills of
  the mod page (cheats on and off) and the map for the lead.

## Not this lane

Character and aeon stats, gear, items/key items/primers, blitzball (later slices). Editing save files on disk. Live
in-room state edits / forced room reloads (withdrawn in Owner note 2; follow-up lane if wanted).

## Owner note 1 & 2 (2026-12-15 23:2x–23:3x)

- **Save-block edits only** (Owner note 2 withdrew note 1's live-edit / room-reload requirement): edits mutate
  `g_SaveData` (what the next in-game save writes and what room load / menus read); no room reloads, no re-running
  chest inits. Keep the Mods page wording plain about it.
- **Omega Ruins minigame chests in particular** (Owner note 1 item 2, kept): list every chest of the 12-chest Omega
  Ruins minigame with its prize table, the save bits (`save+0x03be` bits `0x08..0x40`) and in-room counter (`v31`,
  `storage 6 + 0x94`, read-only because it lives in script RAM rather than `g_SaveData`), and let the minigame chests
  be set or reset cleanly to the exact save-block bytes the game uses. Native rule tests pin the exact bytes written.

## Owner note 3 (2026-12-16 00:2x)

- **Kimahri's Overdrives (Ronso Rages)**: add a `cheats = true` section listing all 12 Ronso Rages (`0x3068..=0x3073`,
  stored in `g_SaveSharedCommands` at `g_SaveData + 0x3d6d..=0x3d6e`), resolving names at run time from the game's
  command text (`command.bin`, never hardcoded in the mod or git). Allow unlocking and locking via the same queued
  frame-boundary save-block edit path (`set_ronso_rage`), refusing to lock the 2 starting Rages (`0x3068`, `0x3069`)
  so Kimahri's battle Overdrive group (`0xe`) never becomes empty and `0x3068` (not taught by any monster) cannot be
  lost. Pin exact bytes written + `st_number.bin` census in native tests, add EditMode tests, and verify live on a
  developer save with Kimahri (unlock -> save -> reload -> open Overdrive list in battle -> lock again).
