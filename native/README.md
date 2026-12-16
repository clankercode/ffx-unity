# FFX Unity native library

Unity embeds the pinned ffx-rust host as `ffx_unity_core`. The host supplies the
logic and runs on its own threads; Unity feeds input and draws from game-state
packets. No game data is bundled. Give the library a read-only Steam HD Remaster
installation containing `FFX.exe` and `data/FFX_Data.vbf`, and a separate,
absolute, frontend-private documents folder for settings and saves. Use a
new or empty folder on first launch; the library writes a `.ffxu-sandbox`
marker to permit reuse. Never use the real game's save directory. The Unity platform
has no Steam backend. No Unicorn or Ruffle features are enabled.

## Build and test

Run from the repo root with the upstream submodules checked out. The native
workspace pins the same Rust toolchain as ffx-rust. Windows builds from Linux
need `cargo-xwin`, `clang-cl`, and the Rust `x86_64-pc-windows-msvc` target.

```sh
tools/native.sh build linux
tools/native.sh build windows
tools/native.sh install-unity linux
tools/native.sh install-unity windows
tools/native.sh clippy
tools/native.sh test
FFX_GAME_DIR="" tools/native.sh test
FFX_GAME_DIR=/path/to/game tools/native.sh test
```

The build prepares a patched copy of the pinned `upstream/ffx-rust` commit under
the main tree's `.build/ffx-rust-patched/` (`tools/ffx-rust-source.sh`, applying
the patches listed in `docs/upstream/carried-patches.txt`), writes the gitignored
`native/.cargo/config.toml` pointing the `ffx-rust` workspace dependencies at it,
sets `FFX_RUST_DIR`, uses `.build/cargo-target`, and runs Cargo through the shared
cap. Run `tools/ffx-rust-source.sh --write-config` once before invoking `cargo`
directly in `native/` (`tools/wt.sh new` runs it for a new worktree). Update a
dependency with `cargo update -p <crate>`: a plain `cargo update` keeps retrying the
placeholder `ffx-rust` registry until it is stopped. `tools/native.sh test` runs
`ffx-unity-core`, `ffx-import`, and `ffx-state-cs` and auto-discovers the game
folder via `tools/find-game.sh` when `FFX_GAME_DIR` is unset (pass
`FFX_GAME_DIR=""` to run without the game and skip game-gated tests);
`tools/native.sh clippy` lints the same three crates (`--all-targets -- -D warnings`).
`install-unity` copies a previously built library into the
Unity project's `Assets/FFXU/Plugins/{Linux,Windows}/x86_64/`. The C smoke runs
without game data; the headless test uses its own `.scratch/native/` documents
subfolder and tests both real-clock pacing and the Besaid beach developer save.
Its pacing checks (24–36 updates a second, the rate after a park, play time
after a park) need a quiet host: on a loaded machine (load average near the
core count) the game falls below 24 updates a second and the test fails
before the park checks, so rerun it when the machine is idle.

A move's answer comes before the game has moved. A developer save, a load
or a map jump answers in the update that copies the save block or queues
the jump; that same update's step resets the event frame, and only the
update's end advances `updates`. The state read with the answer already
names the new map but still counts the old scene's frames, so a wait for
"the new map and N frames" can pass inside the answering update, and
what follows (a save pack, a battle) runs before the new scene gives
control. Wait for a later update than the one that answered (`landed` in
the library's tests). Without the answer at hand, read `updates` right
after the request and wait for a later update than that read plus one.
Never anchor the wait on a read from before the request: under load the
ask can be any number of updates late, and the wait passes inside the
window again. A wait before a save pack also waits for
`ffxu_save_availability` to be 1. `ffxu_state` reads `updates` before
`map` and `event_frame`: a read torn across the answering update reports
an older update with the newer frames, so the wait stays shut. Keep
that order.

Classic GLB cache format 7 fills gaps in `TEXCOORD_n` attributes. This lets
Unity import the higher channels that carry colour morphs and cloth vertex
indices without duplicating vertex data. Earlier cache entries are rebuilt as
needed. With `FFX_GAME_DIR` set, the `ffx-import` test
`imports_from_the_players_archive` checks both types of packed channels.

A map's texture animations (`ffx-import/src/texanim.rs`) are written beside
its model as `<map>.texanim.json`: each animation of more than one frame that
a material names (`PMaterial.m_texAnimID`), with its frames' textures in the
archive and the glTF materials it drives. A frame id is a place in the level's
asset list (`<map>.ahwin32`). The file has its own format number (1), so the
GLB cache format stays 7; a model imported before gets the file on its next
import request. With `FFX_GAME_DIR` set,
`texture_animations_of_the_players_archive` checks every map's frame ids
against its asset list (196 files, 495 animations, 10,272 frames).

## Using the ABI

[`include/ffx_unity.h`](include/ffx_unity.h) includes all area headers. Those
headers are the reference for each function and its JSON fields.

- `ffxu_abi_version` identifies the C contract, not the wire protocol used in
  snapshots; `ffxu_version` reports the library, state API and upstream commit.
- `ffxu_start` returns a handle when the game thread has been launched, not
  when a playable scene is ready. Poll `ffxu_state` for `booted` and `outcome`;
  `ffxu_last_error` reports startup or rejected-request details. A second
  `ffxu_start` in one process fails. In the Unity editor, the owner keeps the
  handle across managed domain reloads and reattaches on the next Play session,
  after stopping its audio and input callbacks before each reload (the 250 ms
  audio expiry keeps the mixer paced meanwhile). An owner that loses the only
  handle, or stops the game, needs a new process to start another.
  Call `ffxu_set_native_opening(NULL, 1)` before boot to opt into
  native opening instead of skipping it.
- `ffxu_stop` requests shutdown. A timeout returns 0 without destroying the
  handle, so the caller may retry. Returning 1 consumes the handle. Do not
  unload the plugin with outstanding game threads or audio callbacks.
- `ffxu_snapshots` and `ffxu_snapshots_held` return the newest pair of encoded
  FFXS state API packets and JSON timing metadata. `ffxu_snapshot_update` is a
  cheap poll for a changed update. `ffxu_snapshot_tick` (`ffx_unity_core.h`,
  `abi/core.rs`) is the game's tick counter alone: one atomic read, no lock and
  no allocation, so a HUD can sample it every display frame; a null game reads
  -1. The effect/cloth functions expose the wire
  packets in upstream `docs/state-api.md`; effects may fall back to the latest
  frame, cloth never does. `*_address` returns the last encoded packet again.
- `ffxu_texture_animations` (`ffx_unity_texanim.h`, `src/texanim.rs`) returns
  the frame each of the map's texture animations shows as of an update (the
  snapshot the frontend draws), read from the game's texture animation
  manager at each update's boundary; the last four updates are kept. The game
  is read only while a frontend calls it (and for 90 updates after), so a
  room whose frontend shows no animation costs nothing. The result has its
  own buffer, not the shared held one. The ABI version stays 3.
- `ffxu_scan_input` accepts DirectInput scan codes (not OS virtual keys).
  `ffxu_mouse_input` accepts pixel deltas or buttons and `dy` wheel units (120
  per notch). Call `ffxu_mouse_exited`, `ffxu_set_focus` and `ffxu_set_window`
  with frontend events; the game only consumes foreground keyboard/mouse input.
  Unity owns pad polling; pass XInput-shaped states for slots 0–3 and remove
  disconnected pads. `ffxu_set_poll_pads` is a compatibility no-op.
- `ffxu_audio_pull` is the only audio-thread function. Provide `2 * frames`
  floats at 48 kHz; the remainder beyond the returned frame count is silent.
  It does not allocate or wait for the producer lock. Unity must quiesce the
  callback before destroying the handle. When Unity stops pulling for 250 ms,
  the mixer follows the wall clock and drops its stale audio before resuming.
  Resample and remap channels on the Unity side if its output is not 48 kHz
  stereo. Unity's own hardware/mixer latency
  is not measured by the native state.
- `ffxu_request_battle` and `ffxu_request_devsave` queue a game-thread request;
  `ffxu_request_results` drains completion strings. `ffxu_set_battle_party`
  queues eight party slots to update at the game-thread frame boundary
  before a subsequent battle request. An empty slot is `0xff`.
  `ffxu_set_speed` changes the real-clock multiplier, clamped to 0.25–8×;
  the game's mix follows it, time-stretched at its own pitch
  (`ffxu_audio_set_stretch(0)` turns that off: the mix as it is).
- **Saves** (`abi/saves.rs`): `ffxu_request_save_pack` packs the live game
  the way the game packs a save, and `ffxu_request_load_pack` loads 0x6900
  save bytes into either book. Both run at the frame boundary and recheck
  there. `ffxu_save_availability` (1 free control in the field, 2 blocked,
  3 battle, 4 the title with its menu idle) and `ffxu_load_availability`
  (1 allowed, 2 blocked, 3 battle, 5 a map change is queued, 6 the title is
  not ready) are the last boundary's answers, for a front end to enable or
  disable its buttons; the load makes the same check itself.
  - **The title is judged by the game's own state, not by `g_SaveData`.** Its
    menu takes input when the title script (`test20`) waits in its choice:
    message window 2 open as a choice window with its rows laid out, no fade
    (`g_FadeActive`) and no queued map jump. After a game has been played,
    `g_SaveData` keeps that game's maps, and a title reached again (a game
    over: the title's first visit, the logo, the opening, Start) has the
    opening as its previous map, not the logo. A load is also allowed while
    the game holds its own Load screen open for the front end (the title's
    Load choice).
  - **A save is never left empty** (`abi/saves/guard.rs`). The game writes a
    save by opening it with `_wfopen(L"wb")`, which empties the file, and
    then writing it; a stop between the two used to lose the slot. Both of
    the game's writers (the autosave's and the save menu's) are chained:
    before one runs, its slot is copied to `ffx_NNN.bak` when it holds a
    good save (size and CRC), through a temporary file and a rename; when it
    returns with the slot empty or short, that copy is put back.
    `ffxu_take_save_guard` reports each write (`saved`, `kept`, `failed`)
    with its book and slot. A slot left empty by a stop is restored by the
    front end (`SaveLibrary.Repair`). The fix that belongs in ffx-host is in
    `docs/upstream/ffx-host-atomic-save-write.md`.
  - `ffxu_saves_test_hook` is for self-checks. Action 1: from free control
    in the field, back to the title the way a game over goes. Action 2: the
    game's next save write stops the game between its open and its write
    (`tests/save_guard.rs`). Action 3: the next write fails after its open
    emptied the file, and the game goes on.
- `ffxu_request_map_jump` returns an error. The pinned host has no map-jump
  request at the main-thread frame boundary. Its script-native transition
  assumes an active event/worker and managed transition state. Exposing it
  directly would bypass those requirements. A host request should validate
  the destination, entrance and current event/battle state before scheduling
  the normal transition.

- `ffxu_battle_view` returns the battle UI's data beside the snapshot, as held
  "FXBV" bytes ([`include/ffx_unity_battle.h`](include/ffx_unity_battle.h)): the
  turn order as the game's own CTB window lists it (`MsGetCTBlist`), the same
  list with the command being chosen applied, who acts on whom, each battler's
  name bytes, icon number, haste and slow, the overkills so far, each
  character's AP toward the next sphere level, the rows of the game's own CTB
  window (to check a front end's list against), and, while the results screen's
  gear exchange runs, the gear held in the game's order (version 2). It is read on the game thread at
  each update boundary. The list function writes into the game's memory, so it
  runs on a copy-on-write overlay: the game itself is not touched.
  `ffxu_battler_name` copies one battler's name, still in the game's encoding;
  decode it with `ffxu_decode_text`.
- `ffxu_formation_state` ([`include/ffx_unity_formation.h`](include/ffx_unity_formation.h),
  `src/formation.rs`, lane B117) copies the 192-byte `"FXFM"` v1 record of the
  Triangle-menu Formation page (option menu id 6, `TkMenuCtrlMain` states
  `0x0a..=0x18`) into a caller-supplied buffer: active/reserve counts, row order
  (`g_TkMenuPlayers`), cursor and pending first pick (`g_TkMenuMainSwapFrom`/
  `g_TkMenuMainSwapTo`), per-row `ply_save + 0x2c` join/fix flags, and help
  bytes. Lock-free and zero-allocation while Formation is closed.
- `ffxu_equipment_state` ([`include/ffx_unity_equipment.h`](include/ffx_unity_equipment.h),
  `src/equipment.rs`, lane B153) returns a held `"FXEQ"` v1 buffer of the
  Triangle-menu Equipment page (`MainMask` bit 4 / `0x10`, slot 4,
  `TkMenuCtrlEquip` states `0..=30`): active member list and cursor, slot cursor
  (`Weapon`/`Armour`), worn weapon & armour records, open gear list window
  cursor/scroll/entries (including Armour's unequip row, `equipped_by`, the
  celestial flag `+3 & 4` as `TkFindLegendWeapon` tests it, and read-only `MsSetSaveParam`-exact stat previews), HP/MP drop
  confirmation dialog, and help line. Lock-free and zero-allocation while
  Equipment is closed.
- `ffxu_party_picker_state` ([`include/ffx_unity_party_picker.h`](include/ffx_unity_party_picker.h),
  `src/party_picker.rs`, lane B150) copies the 64-byte `"FXPP"` v1 record of the
  game's character selects: the main menu's member select (`TkMenuCtrlMain`
  states 6/7), the Items/Abilities target window (`0x0186a39c`) and the member
  pages: mode, cursor row, rows drawn and selectable, the target window's
  coloured rows, each row's character, join flags and model id
  (`PLAYER_MODELS`). One mask read and no lock while no Triangle-menu page is up.

Except for audio pull, call from Unity's main thread. Keep every held result
read-only and copy it **before the next ABI call**. Strings are UTF-8; output
lengths exclude the terminator. Use a null buffer to query the required size,
allocate one extra byte, and retry if a changing result outgrows the buffer.
A negative return means the buffer contains an error string if it fitted.
