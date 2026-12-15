# Lane B416 (`save-editor-1`) Report

## Summary

Implemented slice 1 (plus Owner Notes 1–3) of the bundled, opt-in Save Editor cheat mod
(`StreamingAssets/mods/save-editor/`, `enabled = false`, `cheats = true`, Mod API 25 on this branch) editing the
running game's save block (`g_SaveData`, written by the next in-game save; never edits `.dat` files on disk):

- **Party members available (`0..=6`)**: inspect and edit `can_join` (`ply_save +0x2c` bit 0 via `MsSetSavePlyJoin`)
  and front-line / reserve slots (`IN_PARTY` `0x011307e8`, `OUT_PARTY` `0x011307eb` via `MsExchangeSaveParty`), keeping
  `IN_PARTY` left-compacted and calling `TkMenuRefreshPartyList` (`0x008aae10`) so the Triangle menu's party picker
  (`party_picker.rs`) and Formation (`formation.rs`) reflect changes immediately. Read-only summary of the 10 aeon
  slots (`8..=17`).
- **Kimahri's Overdrives / Ronso Rages (Owner Note 3)**: lists all 12 Ronso Rages (`0x3068..=0x3073`), resolving every
  name at run time from the game's own command text (`command.bin` via `FfxGame.KernelName` — zero command names
  hardcoded in the mod or git). Unlocks and locks individual Rages in `g_SaveSharedCommands`
  (`g_SaveData + 0x3d6d..=0x3d6e`) through the queued save-block edit path (`set_ronso_rage`), refusing to lock the 2
  starting Rages (`0x3068`, `0x3069`) so Kimahri's battle Overdrive group `0xe` never becomes empty and `0x3068` (not
  taught by any monster) cannot be permanently lost.
- **Omega Ruins chests, 12-chest minigame, and progress flags (Owner Note 1 item 2)**: verified census of all 15 chest
  workers across all 7 save bits in `omeg00` (`omeg0000.ebp`, map `258`) and `omeg01` (`omeg0100.ebp`, map `271`),
  including dedicated support for the 4-cluster 12-chest Omega Ruins minigame (set/clear each cluster or reset all 4
  clusters cleanly), the complete 12-prize decoded reward table, read-only exposure of the in-room counter `v31`
  (`storage 6 + 0x94`), and read-only display of other Omega Ruins progress flags.
- **Save-block edits only (Owner Note 2)**: Owner Note 2 withdrew live game-state edits / forced room reloads, so this
  lane edits `g_SaveData` only (no room reloads, no re-running chest inits; plain wording in Esc › Mods). Live in-room
  edits are noted below as a follow-up.
- **Per-section cheats-off fold/grey rule (B415 shape)**: B415 had not landed on `ffxu-dev` (`cabf42845`) when this
  lane branched, so we implemented the exact per-section shape requested (`ffxu.menu.section(id, label, { cheats = true })`
  + `ModActionSection.Locked` + `ModActionsView` + `pc-menu.uss`). Only sections marked `cheats = true` (`party`,
  `ronso-rages`, `omega-minigame`, `omega-chests`) collapse and grey out (`Cheats off` badge) while **Settings › Mods
  › Allow cheat mods** is off; read-only sections (`summary`, `omega-progress`) remain open and readable. When B415
  lands, `save-editor` can reuse B415's identical per-section option directly.
- **Mod API numbering note for merge**: this branch branched from `cabf42845` (`CurrentApi = 24`) and currently uses
  `CurrentApi = 25`. Per lead note (B421 takes `26`, B415 takes the next), renumber `CurrentApi`, `ModHost.Api25.cs`,
  `save-editor/mod.toml`, `docs/modding.md`, and `SaveEditorTests.cs` at the final `ffxu-dev` merge.

## Commits

- `7c87a6bfa` — `lane(save-editor-1): native save-editor queue, party & Omega census`
- `f49e67e98` — `lane(save-editor-1): API 25 save editor mod, UI lock, tests & docs`
- `6e1b9c6e6` — `lane(save-editor-1): add Kimahri Ronso Rages section & battle check`
- `(final commit)` — `lane(save-editor-1): report`

## Native Architecture: Edit Queue, Safety Gate, and Party / Aeon Rules

### Typed edit queue (`native/ffx-unity-core/src/save_editor.rs`, `abi/save_editor.rs`, `include/ffx_unity_save_editor.h`)

- `ffxu_save_editor_state(g, section, buf, cap)`: read-only JSON snapshot for `"party"`, `"ronso"`, or `"omega"`
  (returns `-1` when `g` is `NULL` or no game is loaded, `-2` for unknown section).
- `ffxu_save_editor_apply(g, request_json)`: validates JSON into a typed `SaveEdit` enum (`SetPartyJoin`,
  `SetPartySlot`, `SetChestFlag`, `ResetOmegaMinigame`, `SetRonsoRage`) and queues a ticket (`> 0`) for the game thread
  at the next frame boundary. Refuses invalid requests, NULL/stopped game, no game loaded, or full ticket queue at once
  (`0` with `ffxu_last_error`).
- `ffxu_save_editor_result(g, ticket, buf, cap)`: `-2` while pending, `-1` unknown/NULL, else UTF-8 JSON result byte
  length.
- Built on the same ticket queue / polling model as `cheats.rs` so later slices only add variants to `SaveEdit` and
  sections to `read_section` without changing the C ABI, C# interop, or Lua cheat gate.

### Safety gate and refusals

Applied on the game thread before executing any queued `SaveEdit`:

1. Game not running (`"the game is not running"`).
2. No game loaded (`CURRENT_MAP` in `NO_GAME_MAPS`: `0`, title, opening, attract — `"no game is loaded"`).
3. In battle or battle pending (`"not in battle"`).
4. Game menu open or reserved (`"not while a game menu is open"`).
5. Sphere Grid open (`SPHERE_GRID_RUNNING != 0` — `"not while the sphere grid is open"`).
6. Save/load/merge active or save screen open (`SAVE_MACHINE_STATE` / `SAVE_SCREEN_STATE` / `SAVE_SCREEN_IS_SAVE` —
   `"not while the save screen is open or a save is written or loaded"`).
7. Room transition in progress (`"not during a room change"`).
8. Cutscene or field menu locked (`MENU_ENABLED_GLOBAL` `0x00c5a084 == 0` or `CTRL_WORKS` `0x01325ba0` bit 4 set,
   matching `TOMenuTryOpen` / `AtelGetHyoukaMenuEnable` — `"not during a cutscene or while the menu is locked"`).

Domain refusals:
- `SetPartyJoin`: refuses `chr > 6`, fixed character (`ply_save +0x2c` bit 2 `PLY_FLAG_FIX`), left/event-locked
  character (`bit 1` `PLY_FLAG_LEFT` when removing), or removing the last remaining front-line member (`"the front line
  must keep at least one member"`).
- `SetPartySlot`: refuses `chr > 6`, `slot > 3`, character with `can_join == false`, fixed character, swapping onto a
  fixed character in the target front slot, moving the last front-line member to reserve, or no free reserve slot.
- `SetChestFlag`: refuses unknown chest `id`.
- `SetRonsoRage`: refuses `cmd` outside `0x3068..=0x3073` or locking a starting Rage (`0x3068`, `0x3069` —
  `"starting Ronso Rages cannot be locked"`, short toast `"starting Rage stays on"`).

### Party rules & aeon slots (`8..=17`)

- Playable party members are `g_PlySave` (`0x0113205c`, stride `0x94`) slots `0..=6` (Tidus..Rikku). Slot `7` is
  Seymour (guest, skipped by `TOPlayerListInit`).
- `ply_save +0x2c` flags: bit 0 (`0x01`) `can_join` (`MsGetSavePlyJoin`), bit 1 (`0x02`) `left` (`MsGetSavePlyLeft`),
  bit 2 (`0x04`) `fixed` (`MsGetSavePlyFix`), bit 4 (`0x10`) `ever_joined` (`MsGetSavePlyJoined`, which renders a
  greyed entry in the Triangle menu when `can_join == 0`).
- Neither `MsSetSavePlyJoin` (`0x007869b0`) nor `MsExchangeSaveParty` (`0x00784d00`) has a hardcoded Tidus (`chr == 0`)
  special case: Tidus follows the exact same `PLY_FLAG_FIX`, `PLY_FLAG_LEFT`, and >= 1 front-line member rules as every
  other party member.
- `IN_PARTY` (`0x011307e8`, 3 bytes) is left-compacted after removals so `TkMenuExchangePlayerPos` never indexes an
  `0xff` hole before a valid member.
- Every party write calls `TkMenuRefreshPartyList` (`0x008aae10` → `TOPlayerListInit(0)` `0x008a8f40`), immediately
  updating `g_TkMenuPlayers` (`0x01841c14`) read by `party_picker.rs` (B150) and `formation.rs` (B117).
- **Aeon slots (`8..=17`: Valefor..Mindy)**: use `ply_save +0x2c` bit 0 (`can_join`) and bit 4 (`ever_joined`) to track
  summon availability (`MsDebugFullSummon` sets both bits), and **never** enter `IN_PARTY` or `OUT_PARTY`
  (`MsSetSavePlyJoin` guards `chr < 8`, and `MsExchangeSaveParty` clears reserve entries `> 7` to `0xff`). Slice 1
  exposes them read-only in `ffxu.save.party().aeons` and leaves aeon editing for the party/aeon attributes slice.

## Kimahri's Overdrives / Ronso Rages (Owner Note 3)

### Save-block bytes & bits

Kimahri's Ronso Rages are **not** stored inside `g_PlySave[3]`. In `upstream/ffx-rust/crates/ffx-battle/src/save.rs`,
`MsSetSaveCommand(chr, id, on)` (`0x00785c50`) and `MsGetSaveCommand(chr, id)` (`0x00785cb0`) route every command with
`id >= 0x3060` to **`g_SaveSharedCommands`** (`0x011307fc` = **`g_SaveData + 0x3d6c`**, 16 × `u16`):

- Word index: `w = ((id - 0x60) & 0xfff) >> 4`, bit index `b = (id - 0x60) & 0xf`.
- All 12 Ronso Rages (`0x3068..=0x3073`, verified against shipped `st_number.bin` `STATUS_ROM` for `chr = 3`,
  `b = 0` by `save_editor::tests::ronso_rage_ids_match_shipped_status_rom`) live in **word 0**, spanning **2 exact
  bytes**:
  - `0x3068..=0x306f`: **`g_SaveData + 0x3d6d`** bits `0..=7` (`0x01..=0x80`).
  - `0x3070..=0x3073`: **`g_SaveData + 0x3d6e`** bits `0..=3` (`0x01..=0x08`).
- `g_PlySave[3]` is completely untouched.

### How the game reads and writes these bits

- **Lancet (in battle)**: `after_damage.rs` calls `MsSetSaveCommand(3, id, 1)` on the exact same `g_SaveSharedCommands`
  bit.
- **Triangle › Overdrive (`status_overdrive.rs`)**: `learned_overdrives_into` iterates `STATUS_ROM` for `chr = 3` and
  checks `MsGetSaveCommand(3, id)` directly against `g_SaveSharedCommands`.
- **Battle Overdrive menu (B21, `ability.rs`)**: on battle start, `MsSetRamChrAbility(chr, actor)` copies all 16 words
  of `g_SaveSharedCommands` into `actor + 0x670`, fills Kimahri's Overdrive list at `g_BtlItemMem2 + 0xe8 + 3 * 0x478`
  (group `0xe`), and enables the group `0xe` Overdrive tab iff at least one group `0xe` command bit is set.

### Refusal rule & runtime command names

- **Starting Rages (`0x3068`, `0x3069`)**: locking is refused because `0x3068` is not taught by any enemy via Lancet
  (re-locking it would make it permanently unobtainable without a save editor) and locking all Rages disables group
  `0xe` in battle.
- **Localized names at run time**: `ModHost.Api25.cs` resolves each command's display name via
  `IModItemCheats.ItemName(cmd)` → `FfxGame.KernelName((int)cmd, lang)` (`ffxu_kernel_name` from `command.bin`),
  stripping FFX control codes via `MessageView.Clean`. Zero Ronso Rage command names are hardcoded in Rust, C#, Lua,
  tests, or this report.

## Lua API (Mod API 25 on this branch)

`ModManifest.CurrentApi` bumped from `24` to `25` on this branch (see merge renumbering note above). Older mods
(`api <= 24`) see none of the new API additions. Documented in `docs/modding.md` under `## API version 25`.

- **Read-only (`ffxu.save`, no cheat gate, nil when no game loaded)**:
  - `ffxu.save.party()` → `{ members, front, reserve, aeons }` (all nested tables read-only).
  - `ffxu.save.ronso()` → `{ character, learned_count, total, rages }` where each entry in `rages` has
    `{ cmd, name, unlocked, starting, save_offset, bit_mask }` (`name` resolved at run time from `command.bin`).
  - `ffxu.save.omega()` → `{ current_map, in_omeg00, in_omeg01, chests, flags, last_save_sphere_omega, minigame_count, minigame_next_reward, minigame_rewards }` (all nested tables read-only).
- **Cheat-gated writes (`ffxu.cheats.save_*`, requires `cheats = true` in `mod.toml` and Allow cheat mods ON)**:
  - `ffxu.cheats.save_set_party_join(chr, can_join[, done])`
  - `ffxu.cheats.save_set_party_slot(chr, slot[, done])`
  - `ffxu.cheats.save_set_ronso_rage(cmd, unlocked[, done])`
  - `ffxu.cheats.save_set_chest(id, opened[, done])`
  - `ffxu.cheats.save_reset_omega_minigame([done])`
  - Shares `MaxPendingGrants = 8`, one log line + one fitted toast per refusal/answer (compact chest toasts trimmed to
    fit without ellipsis), `done(result)` callback, and `ModHost.RefusedCheat` full-reason page note.
- **Per-section cheat-locking (`ffxu.menu.section`)**:
  - Optional `opts.cheats = true` locks only that section collapsed and greyed (`Cheats off`) whenever Allow cheat mods
    is off.
- **Bundled mod**: `StreamingAssets/mods/save-editor/{mod.toml,main.lua}` (`api = 25`, `enabled = false`,
  `cheats = true`), 6 sections (`summary`, `party`, `ronso-rages`, `omega-minigame`, `omega-chests`, `omega-progress`),
  30 rows (<= `MaxActions = 32`), zero `update`/`frame` handlers (0 B/frame allocated).

## Omega Ruins Chest Census & Progress Flags

Only two Omega Ruins scripts exist in the game archives: `omeg0000.ebp` (`omeg00`, map `258` / `0x102`) and
`omeg0100.ebp` (`omeg01`, map `271` / `0x10f`). All Omega Ruins chest flags live in `g_SaveData + 0x03be..=0x03bf`
(ATEL storage 0 `+0x01d2`, `u8[2]`). Every chest worker checks its bit in `e0` on room load, sets opened stand motion
`0x50021002`, and in `omeg0000.ebp` calls `Worker_Detach(1)` (`0x019d`), detaching opened chests on room load. Verified
against the shipped VBF archive by native test `save_editor::tests::omega_chest_census_matches_shipped_scripts`.

### All Omega Ruins Chests (15 workers across 7 save bits)

| ID | Room (Map) | Chest / Cluster | Workers | Save Offset & Bit | Gives |
| --- | --- | --- | --- | --- | --- |
| `omeg00_south` | `omeg00` (258) | South Alcove (minigame cluster 1, 2 chests) | `w9`, `w10` | `save+0x03be` bit 3 (`0x08`) | 12-chest minigame progressive prize or Mimic |
| `omeg00_west` | `omeg00` (258) | West Alcove (minigame cluster 2, 3 chests) | `w11`, `w12`, `w13` | `save+0x03be` bit 4 (`0x10`) | 12-chest minigame progressive prize or Mimic |
| `omeg00_northwest` | `omeg00` (258) | Northwest Alcove (minigame cluster 3, 3 chests) | `w14`, `w15`, `w16` | `save+0x03be` bit 5 (`0x20`) | 12-chest minigame progressive prize or Mimic |
| `omeg00_north` | `omeg00` (258) | North Alcove (minigame cluster 4, 4 chests) | `w17`, `w18`, `w19`, `w20` | `save+0x03be` bit 6 (`0x40`) | 12-chest minigame progressive prize or Mimic |
| `omeg00_center` | `omeg00` (258) | Center Platform | `w21` | `save+0x03be` bit 7 (`0x80`) | Teleport Sphere ×1 (`takara #330`) |
| `omeg01_lower` | `omeg01` (271) | Inner Ruins Lower Path | `w10` | `save+0x03bf` bit 0 (`0x01`) | Friend Sphere ×1 (`takara #331`) |
| `omeg01_upper` | `omeg01` (271) | Inner Ruins Upper Platform | `w11` | `save+0x03bf` bit 1 (`0x02`) | Magic Sphere ×1 (`takara #332`) |

### The 12-Chest Omega Ruins Minigame (`omeg0000.ebp` `w9..w20`, `w30`, `w46`)

- **Save bits**: Each of the 4 alcoves shares one bit (`save+0x03be` bits `0x08`, `0x10`, `0x20`, `0x40`). Opening a
  cluster marks all chests in that cluster via its bit (and encountering a Mimic terminates the cluster). Resetting all
  4 clusters clears `save+0x03be & ~0x78` without touching bits `0x01`, `0x02`, `0x04`, or `0x80`.
- **In-room counter (`v31`)**: Lives in script block RAM (`storage 6 + 0x94`, `u32`), **not** in `g_SaveData`. It
  initializes to `0` on every room load and increments for each non-Mimic minigame chest opened during that visit.
  Exposed read-only in `ffxu.save.omega().minigame_count` (and `minigame_next_reward`) while in `omeg00`.
- **Mimic roll**: On room load (`w30 e1`), each cluster whose bit is clear rolls `Native_Random(N + 1)` to pick 0 or 1
  Mimic (`e7`/`e8`).
- **Decoded 12-prize reward table** (`takara #152..#162`, `#329`; `buki_get #44..#49`):
  1. Lv. 4 Key Sphere ×1 (`takara #152`)
  2. Auron Armour (2 slots: Silenceproof, Darkproof — `takara #153`, `buki_get #44`)
  3. Wakka Weapon (2 slots: Magic Counter, Counterattack — `takara #154`, `buki_get #45`)
  4. Lv. 3 Key Sphere ×2 (`takara #155`)
  5. Kimahri Armour (4 slots: Stoneproof, Poisonproof — `takara #156`, `buki_get #46`)
  6. Friend Sphere ×2 (`takara #157`)
  7. Lv. 4 Key Sphere ×1 (`takara #158`)
  8. Yuna Armour (4 slots: Ice Eater, Fire Eater, Lightning Eater — `takara #159`, `buki_get #47`)
  9. Lulu Weapon (1 slot: Half MP Cost — `takara #160`, `buki_get #48`)
  10. Rikku Weapon (1 base slot, 2 via `MsCalcWeaponCap`: Double AP, Double Overdrive — `takara #161`, `buki_get #49`)
  11. Teleport Sphere ×2 (`takara #162`)
  12. Warp Sphere ×99 (`takara #329`)

### Other Omega Ruins Progress Flags (Read-Only & Why)

| ID / Feature | Room (Map) | Storage Location | Writable? | Why |
| --- | --- | --- | --- | --- |
| `omeg00_intro` (Intro cutscene watched) | `omeg00` (258) | `save+0x03be` bit 0 (`0x01`) | Read-only | Cutscene trigger (`w30`); toggling mid-room or unexpectedly can desync arrival triggers |
| `omeg00_ultima_weapon` (Ultima Weapon defeated) | `omeg00` (258) | `save+0x03be` bit 1 (`0x02`) | Read-only | Boss encounter & bridge/platform progression (`w45`) |
| `omeg01_omega_weapon` (Omega Weapon defeated) | `omeg01` (271) | `save+0x03be` bit 2 (`0x04`) | Read-only | Boss & platform script state (`w14`, `w20..w29`) |
| `omega_airship_unlocked` (Airship destination) | `hiku21` (382) | `save+0x0c81` bit 2 (`0x04`) | Read-only | Already owned by `airship-helper` (`ffxu.cheats.unlock_airship`) |
| `omeg00_primer_26` (Al Bhed Primer Vol. XXVI) | `omeg00` (258) | `save+0x3d10` bit 25 (`+0x3d13` bit 1) | Read-only | Owned by `primer-helper` (`TkMsImportantSet` sets both key item and bit) and future primers slice |
| Glyph-sphere walls (`w36`, `w38`) | `omeg00` (258) | Script RAM `storage 6 + 0x8c/0x8d` (`v24`/`v25`) | Not in save | Not persisted in `g_SaveData`; reset on every room load |
| Save sphere (`w23`) | `omeg00` (258) | Global `LastSaveSphereMap` (`+0x0c54 == 258`), `LastSaveSphereEntrance` (`+0x0c58`), `SaveSphereTipsShown` (`+0x0c36`) | Read-only | No per-room save-sphere flag; `last_save_sphere_omega` exposed read-only |

### Chest Census Design for Later Slices

`save_editor::ChestEntry` (`id`, `area`, `room`, `map_id`, `label`, `workers`, `save_offset`, `bit_mask`, `takara`,
`gives`, `cluster_size`, `minigame`) is area-agnostic. Later slices can append area tables (`BESAID_CHESTS`,
`KILIKA_CHESTS`, ...) validated by the same VBF `.ebp` bytecode census test (`e0` motion `0x50021002` + `save_offset`
bit checks) without changing `ffxu_save_editor_state`, `ffxu_save_editor_apply`, or `ffxu.cheats.save_set_chest`.

## Checks & Test Counts

- `tools/native.sh clippy`: **PASS** (0 warnings, re-run on final Rust tree).
- `tools/native.sh test linux`: **PASS** — **877 passed, 0 failed, 4 ignored** across full workspace (including
  `abi::core::tests::c_header_calls_the_library` / `smoke.c`); plus `tools/native.sh test linux -p ffx-unity-core --lib -- save_editor`
  re-run on final Rust tree: **11 passed, 0 failed** (including both real-VBF census tests
  `omega_chest_census_matches_shipped_scripts` and `ronso_rage_ids_match_shipped_status_rom`).
- `tools/native.sh build linux && tools/native.sh install-unity linux`: **PASS** (`nm -D` verified
  `ffxu_save_editor_state`, `ffxu_save_editor_apply`, `ffxu_save_editor_result`).
- `tools/unity.sh check`: **PASS** (`FFXU compile ok` on final tree).
- Filtered EditMode tests (`tools/unity.sh test EditMode "SaveEditor|Modding|NativeExports|Cheat|ModActions|ModLogs|PartyPicker|Formation|MapMarkers|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|UssStyleSheetTests"`):
  **PASS** — **323 passed, 0 failed, 0 skipped** (root XML `Passed`, re-run on final tree; covers `SaveEditorTests`
  including API 24 isolation, `party`/`ronso`/`omega` read-only snapshots, cheat gate/queue/toast, per-section
  cheats-off fold/grey lock & unlock across all 6 sections, 12 runtime-named Ronso Rage rows, 0 B/frame steady-state
  allocation, refusal toast fit including starting-Rage refusal; `NativeExportsTests`; `UssStyleSheetTests`; all guard
  tests).
- `tools/unity.sh build linux64`: **PASS** (0 errors, build guard clean).
- `python3 -I tools/check-privacy.py`: **clean**; zero hardcoded Ronso Rage command names verified by grep.

## Live Verification (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/save-editor-1`)

- Developer save availability: no developer save starts in `omeg00` (`0x0102`) or `omeg01` (`0x010f`). Used post-airship
  developer save `devsave=108` (`map=322`, `/map/sins/sins00/`, full party, 12th Ronso Rage `0x3073` initially locked) +
  `RequestMapJump(258, 0)` to enter `omeg00`.
- Run command: `tools/xleft.sh --host x-boss run --headless --timeout 240 -- --selftest-save-editor --minimap=on --devsave=108 --mods --language=en --assume-focus --mute --save-editor-shots=save-editor-shots`
- Result (`20261216-013846-2776541`): **EXITED with code 0 (`PASS`)**, `log-scan: ok` (`0 exception/error line(s)`):
  - Verified Esc › Mods with **Allow cheat mods OFF**: edit sections (`party`, `ronso-rages`, `omega-minigame`,
    `omega-chests`) collapsed & greyed with `Cheats off`, read-only sections (`summary`, `omega-progress`) open.
  - Verified Esc › Mods with **Allow cheat mods ON**: edit sections unlocked & expanded; all 12 Ronso Rages displayed
    with live `command.bin` names.
  - Verified Ronso Rage `0x3073` unlock → lock → re-unlock live from Esc › Mods.
  - Verified party member remove (`can_join=false`) → rejoin (`can_join=true`) → Auron swapped to Front 2 (`front=[0,2,null]`,
    `reserve=[3,6,4,5,1]`), immediately reflected in the live Triangle field menu (`rows=7, selectable=7, partyMask=2`).
  - Warped to `omeg00` (map 258): verified 13 closed chests on room map → set `omeg00_south` (2-chest minigame cluster)
    and `omeg00_center` (fixed chest) opened → reloaded `omeg00`: `closed` dropped **13 → 10** (3 chests detached by
    `omeg0000.ebp` `e0` `Worker_Detach(1)`) → clicked **Reset All 4** minigame clusters → reloaded `omeg00`: `closed`
    restored **10 → 12** (South Alcove's 2 chests returned while Center Platform stayed opened).
  - Saved in game (`SaveHere` Quick save) and reloaded that save: verified all edits persisted across save + reload
    (`front[1]=2`, `rage(0x3073)=True`, `omeg00_center=True`, `omeg00_south=False`, `omeg00` `closed=12`).
  - Entered battle (`RequestBattle(57, 0, 1)`) with Kimahri in front + `SelfCheckFullGauge(3)`, opened Kimahri's
    Overdrive → Ronso Rage list (`window=0x8, depth=2, count=11`), and verified newly unlocked `0x3073` is present in
    his live battle Overdrive list (`has 0x3073=True`).
- Stills for the lead (all visually inspected, stored in `.scratch/save-editor-1/stills/`):
  - `.scratch/save-editor-1/stills/01-mod-cheats-off.png` — Esc › Mods with cheats off (edit sections collapsed & greyed with `Cheats off`).
  - `.scratch/save-editor-1/stills/02-mod-cheats-on.png` — Esc › Mods with cheats on (edit sections unlocked & expanded).
  - `.scratch/save-editor-1/stills/02b-mod-ronso-rages.png` — Kimahri's Ronso Rages section with live `command.bin` names and unlock/lock actions.
  - `.scratch/save-editor-1/stills/03-field-menu-party.png` — Triangle field menu showing the edited party lineup immediately.
  - `.scratch/save-editor-1/stills/04-omeg00-map-before.png` — `omeg00` room map before edits (all 13 closed chests visible).
  - `.scratch/save-editor-1/stills/05-omeg00-map-opened.png` — `omeg00` room map after opening South Alcove + Center Platform & reload (10 chests; crisp non-truncated toasts).
  - `.scratch/save-editor-1/stills/06-omeg00-map-reset.png` — `omeg00` room map after Reset All 4 minigame clusters & reload (12 chests; South Alcove restored, Center Platform still opened).
  - `.scratch/save-editor-1/stills/07-after-save-reload.png` — `omeg00` room map immediately after loading the in-game Anywhere Quick save (all edits persisted).
  - `.scratch/save-editor-1/stills/08-battle-kimahri-overdrive.png` — Live battle showing Kimahri's Overdrive → Ronso Rage list (`count=11`, `has 0x3073=True`).

## Building Blocks for Next Slices

1. **Party & Aeon attributes**: add `SaveEdit::SetPartyStat` / `SetAeonStat` / `SetAeonJoin` (`ply_save` `8..=17` bit 0/4)
   and `"stats"` / `"aeons"` sections in `save_editor.rs`, `ffxu.save.stats()`, `ffxu.cheats.save_set_stat(...)`, and a
   new `cheats = true` section in `save-editor/main.lua`.
2. **Gear & gear attributes**: add `SaveEdit::SetGearSlot` / `AddGear` touching `g_Equipment` (200 slots), `"gear"`
   section in `save_editor.rs`, and a `cheats = true` Gear section.
3. **Party items, key items & primers**: reuse `MsSaveItemUse` / `TkMsImportantSet` patterns from `cheats.rs` in
   `SaveEdit::SetItemCount` / `SetKeyItem`, `"items"` section, and a `cheats = true` Items section (replacing the
   read-only Primer XXVI flag row with editable toggles where appropriate).
4. **Blitzball**: add `SaveEdit::SetBlitzPlayer` / `SetBlitzTech` / `SetBlitzLeague` and `"blitz"` section.
5. **Optional live in-room edits follow-up (Owner Note 2)**: if wanted in a later lane, live actor motion / `v31`
   counter edits or an explicit opt-in room-reload button can be added cleanly as separate `SaveEdit` variants without
   changing slice 1's save-block-only contract.

## Leftovers

- `.scratch/save-editor-1/stills/`: 9 step stills from the passing live self-check for the lead.
- Remote/local `xleft.sh` run folders cleaned with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/save-editor-1 tools/xleft.sh --host x-boss clean --all` (removed 342M).
