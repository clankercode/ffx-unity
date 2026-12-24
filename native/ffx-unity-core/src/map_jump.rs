// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B66, room-warp): safe field map jump via AtelSetEventJump2.

//! Field map jump (`ffxu_request_map_jump` / `ffxu_map_jump_check`).
//!
//! Runs the game's own `AtelSetEventJump2(map, entrance, 0)` (`0x0086ff40`) on the game thread at
//! the frame boundary (`crate::game::run_frame_jobs`), after verifying both the target room/entrance
//! and the live field state (no battle, field control held, no field menu, no dialog, no event
//! effect, no room change or fade in flight).
//!
//! Refusal lists come from static analysis of the shipped `eventid.bin` and `cdrom.fnd` tables
//! (documented in ff33's `2026-11-22-devtools-shortcuts.md` section 5 and verified against FFXU's
//! archive). All memory addresses match `upstream/ffx-rust/symbols/ffx.sym`.

use std::sync::atomic::{AtomicU32, Ordering};
use std::sync::{Mutex, PoisonError};

use ffx_bridge::Mem as _;
use ffx_host::exec::Exec;

use crate::battle::Source;

/// `AtelSetEventJump2(map, entrance, own)` (`0x0086ff40`, cdecl).
pub const ATEL_SET_EVENT_JUMP2: u32 = 0x0086_ff40;
/// `g_CurrentMapNo` (`u32`): 0 before init, `0x17` (23) title, `0x15c`/`0x15d` opening/attract.
pub const CURRENT_MAP: u32 = 0x012f_bc40;
/// `g_BtlStatus` (`u8`, nonzero in battle) and `g_BtlExe` (`u8`, battle request pending).
pub const BATTLE: u32 = 0x0112_a8e0;
pub const BATTLE_PENDING: u32 = 0x0112_a8e2;
/// `g_ScriptContext`: pointer to current ctrl work; byte `+0` bit 1 (`0x02`) is field control
/// (`getUCStatus` / `AtelUcOn`), bit 7 (`0x80`) is map-jump armed (`AtelSetEventJump2`).
pub const SCRIPT_CONTEXT: u32 = 0x0132_6b28;
pub const CTRL_CONTROL: u8 = 0x02;
pub const CTRL_JUMP_ARMED: u8 = 0x80;
/// `g_TkMenuMainActiveMask` (`u32`): nonzero while any main-menu (Triangle) slot is open.
pub const MENU_ACTIVE_MASK: u32 = 0x0184_08ec;
/// Pending menu reserve (`u32`, `u32::MAX` when none; `Sg_MainCheckMenu`).
pub const MENU_RESERVE: u32 = 0x012f_bc38;
/// `g_MovieFading` (`u32`), `g_PauseOn` (`u32`), and active movie flag (`0x025d_16c0`, `u32`).
pub const MOVIE_FADING: u32 = 0x0134_0824;
pub const PAUSE_ON: u32 = 0x0134_0828;
pub const MOVIE_PLAYING: u32 = 0x025d_16c0;
/// `g_MsgWindows` (`0x0186_76f0`): 8 pointers to TO-layer message windows (`+0x2e` `i16` status).
pub const TO_MSG_WINDOWS: u32 = 0x0186_76f0;
pub const TO_MSG_COUNT: u32 = 8;
pub const TO_MSG_STATUS_OFF: u32 = 0x2e;
/// `g_AtelMsgWindows` (`0x0132_6d70`, 2 banks × 8 × `0x2c` bytes; `+0x14` `u16` state 1/2 = open)
/// and `g_AtelMenuExecStatus` (`0x0132_6b82`, `i8` bank).
pub const ATEL_MSG_BANK: u32 = 0x0132_6b82;
pub const ATEL_MSG_WINDOWS: u32 = 0x0132_6d70;
pub const ATEL_MSG_SIZE: u32 = 0x2c;
/// Event-effect state (`g_BtlEventEffectStat`, `i8`) and magic-file handles (`i32`, `-1` = none).
pub const EFFECT_STATE: u32 = 0x0113_3364;
pub const MAGIC_HANDLE: u32 = 0x00c6_4cac;
pub const MAGIC_PENDING: u32 = 0x00c6_4cb0;
/// `g_TkEventJumpRequest` (`u32`, nonzero while a map jump is queued/in progress).
pub const JUMP_REQUEST: u32 = 0x0133_084c;
/// `g_FadeActive` (`u32`): 5 screen-filter slot bits (`0x01` cross-fade, `0x02` motion blur,
/// `0x04` flash, `0x08` colour filter, `0x10` black/white screen fade from `Sg_Fade_Common`).
/// Only slot 4 (`FADE_SLOT_MASK`) is a screen fade; rooms like Bikanel Oasis keep slot 3 set.
pub const FADE_ACTIVE: u32 = 0x0130_0704;
pub const FADE_SLOT_MASK: u32 = 0x10;

/// Non-playable system maps (title, opening logos, attract loop).
pub const TITLE_MAP: u32 = 0x17;
pub const OPENING_MAP: u32 = 0x15c;
pub const ATTRACT_MAP: u32 = 0x15d;

/// Valid map ids in `eventid.bin`: `0..=401`.
pub const ROOM_COUNT: i32 = 402;
/// Valid entrance ids: `0..=255` (stored as `u8`; past a room's table falls back to 0).
pub const ENTRANCE_MAX: i32 = 255;

/// Rooms with an empty event name in `eventid.bin`: loading reads through a NULL name and crashes.
pub const ROOM_CRASH_NO_NAME: &[u16] = &[
    3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15,
    24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40,
    66, 101, 111, 114, 246, 251, 278, 281, 328,
    343, 344, 345, 346, 378, 379, 400, 401,
];

/// Rooms named in `eventid.bin` whose `.ebp` event script is not shipped: the loader loops forever.
pub const ROOM_HANG_NO_FILE: &[u16] = &[
    186, 216, 228, 229, 231, 232, 233, 262, 300, 304, 342, 350, 353, 357, 358, 360, 369, 373,
];

/// Room 399 triggers a soft reset (`g_AtelResetRequest = 1`) instead of jumping.
pub const ROOM_SOFT_RESET: u16 = 399;

/// The Eternal Calm scenes (`scene1`..`scene6`, `isEternalCalmScene`). Their set-up asks `CDfileSize_CD` (`0x0076c320`)
/// for the file's size, which ffx-host has no port of: the game thread ends (lane B614's review, rooms 393 and 398).
pub const ROOMS_ETERNAL_CALM: std::ops::RangeInclusive<u16> = 393..=398;

/// Leftovers of the game's making (`event00`, `startmap0`, `camtest0`). Map 0 also reads as "no field", so
/// [`check_gate`] lets nobody out of room 0 again.
pub const ROOMS_NOT_OF_THE_GAME: std::ops::RangeInclusive<u16> = 0..=2;

/// The game over screen (`gameover`): the only way on is the title.
pub const ROOM_GAME_OVER: u16 = 292;

/// Rooms with a script that no script of the game leads to: two blitzball matches without their texts (`lchb0806`,
/// `bltz0002`), `mmmc0000`, whose script has no map change, and `ssbt0400`.
pub const ROOMS_LEFT_OVER: &[u16] = &[230, 240, 321, 352];

/// The snowmobile scene `maca0500`: its script has no map change and never gives control, and the game's autosave on
/// arrival leads back into it.
pub const ROOM_DEAD_END: u16 = 365;

/// `g_SaveData` (`0x0112ca90`): live save state block (`upstream/ffx-rust/docs/formats/save.md`).
pub const SAVE_DATA: u32 = 0x0112_ca90;
/// `affection_room_flags` (`g_SaveData + 0x4c`, 20 × `u32`, 640 bits indexed by event room id).
pub const SAVE_AFFECTION_ROOMS: u32 = SAVE_DATA + 0x4c;
pub const SAVE_AFFECTION_WORDS: u32 = 20;
/// `saved_current_room_id` (`u16`, `+0xba`), `saved_last_room_id` (`u16`, `+0xc2`),
/// `play_time` (`u32`, `+0xbc`), `story_progress` (`u16`, `+0xbec`),
/// `last_save_sphere_map` (`u32`, `+0xc54`), `unlocked_airship_destinations` (`u16`, `+0xc81`).
pub const SAVE_SAVED_ROOM: u32 = SAVE_DATA + 0xba;
pub const SAVE_PLAY_TIME: u32 = SAVE_DATA + 0xbc;
pub const SAVE_SAVED_LAST_ROOM: u32 = SAVE_DATA + 0xc2;
pub const SAVE_STORY_PROGRESS: u32 = SAVE_DATA + 0xbec;
pub const SAVE_LAST_SPHERE_MAP: u32 = SAVE_DATA + 0xc54;
pub const SAVE_AIRSHIP_DESTS: u32 = SAVE_DATA + 0xc81;

/// Live save-file evidence for the room graph's visited, current, and airship-unlock indicators
/// (lane B137). Read on demand only when the room graph opens or refreshes; zero per-frame cost.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct RoomGraphSaveState {
    pub current_map: u16,
    pub last_map: u16,
    pub saved_map: u16,
    pub saved_last_map: u16,
    pub last_save_sphere_map: u16,
    pub story_progress: u16,
    pub play_time: u32,
    pub airship_destinations: u16,
    pub affection_rooms: Vec<u16>,
}

/// Reads the live save's room-graph fields from `src` (mapped-page checked).
#[must_use]
pub fn read_save_state(src: &impl Source) -> Option<RoomGraphSaveState> {
    let current_map = read_u16(src, SAVE_DATA)?;
    let last_map = read_u16(src, SAVE_DATA + 2).unwrap_or(0);
    let saved_map = read_u16(src, SAVE_SAVED_ROOM).unwrap_or(0);
    let play_time = read_u32(src, SAVE_PLAY_TIME).unwrap_or(0);
    let saved_last_map = read_u16(src, SAVE_SAVED_LAST_ROOM).unwrap_or(0);
    let story_progress = read_u16(src, SAVE_STORY_PROGRESS).unwrap_or(0);
    let sphere_raw = read_u32(src, SAVE_LAST_SPHERE_MAP).unwrap_or(0);
    let last_save_sphere_map = u16::try_from(sphere_raw).unwrap_or(0);
    let airship_destinations = read_u16(src, SAVE_AIRSHIP_DESTS).unwrap_or(0);

    let mut affection_rooms = Vec::new();
    for word_idx in 0..SAVE_AFFECTION_WORDS {
        let Some(bits) = read_u32(src, SAVE_AFFECTION_ROOMS + word_idx * 4) else {
            break;
        };
        if bits == 0 {
            continue;
        }
        for bit in 0..32u32 {
            if (bits & (1u32 << bit)) != 0
                && let Ok(room) = u16::try_from(word_idx * 32 + bit)
                && i32::from(room) < ROOM_COUNT
            {
                affection_rooms.push(room);
            }
        }
    }

    Some(RoomGraphSaveState {
        current_map,
        last_map,
        saved_map,
        saved_last_map,
        last_save_sphere_map,
        story_progress,
        play_time,
        airship_destinations,
        affection_rooms,
    })
}

/// Serializes `RoomGraphSaveState` to compact JSON for `ffxu_room_graph_save_state`.
#[must_use]
pub fn save_state_to_json(state: &RoomGraphSaveState) -> String {
    serde_json::json!({
        "currentMap": state.current_map,
        "lastMap": state.last_map,
        "savedMap": state.saved_map,
        "savedLastMap": state.saved_last_map,
        "lastSaveSphereMap": state.last_save_sphere_map,
        "storyProgress": state.story_progress,
        "playTime": state.play_time,
        "airshipDestinations": state.airship_destinations,
        "affectionRooms": state.affection_rooms,
    })
    .to_string()
}

/// JSON object mapping every statically refused room id (`0..ROOM_COUNT`) to its native refusal
/// reason from [`check_target`]: single source of truth for the room graph's refused-room marks.
#[must_use]
pub fn refused_rooms_json() -> String {
    let mut map = serde_json::Map::new();
    for id in 0..ROOM_COUNT {
        if let Err(reason) = check_target(id, 0) {
            map.insert(id.to_string(), serde_json::Value::String(reason));
        }
    }
    serde_json::Value::Object(map).to_string()
}

/// Snapshot of the live game state relevant to deciding whether a map jump is safe right now.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct GateState {
    pub observed: bool,
    pub current_map: u32,
    pub in_battle: bool,
    pub has_script_context: bool,
    pub field_control: bool,
    pub menu_open: bool,
    pub dialog_open: bool,
    pub effect_active: bool,
    pub room_change: bool,
    pub fade_active: bool,
    pub paused_or_movie: bool,
}

/// The gate last read on the game thread; `None` while nobody has asked lately (see [`WANT_UPDATES`]).
static CACHED_GATE: Mutex<Option<GateState>> = Mutex::new(None);

/// Game updates the gate is still read for after the last ask (`ffxu_map_jump_check`): about 3 s at 30 updates a
/// second. Lane B66's review measured a read at about 2 µs, so `observe` reads only while the room graph's card (or a
/// self-test) keeps asking, and costs one atomic load per update otherwise.
pub const WANT_UPDATES: u32 = 90;
static WANTED: AtomicU32 = AtomicU32::new(0);

/// What `observe` does this update: nothing (nobody asked), forget the gate (the last wanted update has passed, so a
/// later ask never sees a stale one), or read it.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Turn {
    Cold,
    Forget,
    Read,
}

/// Game thread only (the one decrement); an ask racing it can lose one update of the countdown, never the read.
fn take_turn() -> Turn {
    match WANTED.load(Ordering::Relaxed) {
        0 => Turn::Cold,
        n => {
            WANTED.store(n - 1, Ordering::Relaxed);
            if n == 1 { Turn::Forget } else { Turn::Read }
        }
    }
}

/// Asks `observe` to read the gate for the next [`WANT_UPDATES`] game updates.
pub(crate) fn want() {
    WANTED.store(WANT_UPDATES, Ordering::Relaxed);
}

fn read_u8(src: &impl Source, at: u32) -> Option<u8> {
    let mut b = [0u8; 1];
    src.read(at, &mut b).then_some(b[0])
}

fn read_i8(src: &impl Source, at: u32) -> Option<i8> {
    read_u8(src, at).map(u8::cast_signed)
}

fn read_u16(src: &impl Source, at: u32) -> Option<u16> {
    let mut b = [0u8; 2];
    src.read(at, &mut b).then(|| u16::from_le_bytes(b))
}

fn read_i16(src: &impl Source, at: u32) -> Option<i16> {
    read_u16(src, at).map(u16::cast_signed)
}

fn read_u32(src: &impl Source, at: u32) -> Option<u32> {
    let mut b = [0u8; 4];
    src.read(at, &mut b).then(|| u32::from_le_bytes(b))
}

fn read_i32(src: &impl Source, at: u32) -> Option<i32> {
    read_u32(src, at).map(u32::cast_signed)
}

/// Reads the live map-jump gate flags from `src` (mapped-page checked).
#[must_use]
pub fn read_gate(src: &impl Source) -> GateState {
    let Some(current_map) = read_u32(src, CURRENT_MAP) else {
        return GateState::default();
    };
    let in_battle = read_u8(src, BATTLE).is_some_and(|v| v != 0)
        || read_u8(src, BATTLE_PENDING).is_some_and(|v| v != 0);
    let ctx = read_u32(src, SCRIPT_CONTEXT).unwrap_or(0);
    let (has_script_context, field_control) = if ctx != 0 {
        match read_u8(src, ctx) {
            Some(b0) => (true, (b0 & CTRL_CONTROL) != 0),
            None => (false, false),
        }
    } else {
        (false, false)
    };
    let menu_open = read_u32(src, MENU_ACTIVE_MASK).is_some_and(|v| v != 0)
        || read_u32(src, MENU_RESERVE).is_some_and(|v| v != u32::MAX);
    let paused_or_movie = read_u32(src, MOVIE_FADING).is_some_and(|v| v != 0)
        || read_u32(src, PAUSE_ON).is_some_and(|v| v != 0)
        || read_u32(src, MOVIE_PLAYING).is_some_and(|v| v != 0);
    let mut dialog_open = false;
    for i in 0..TO_MSG_COUNT {
        if let Some(part) = read_u32(src, TO_MSG_WINDOWS + i * 4)
            && part != 0
            && read_i16(src, part).is_some_and(|in_use| in_use != 0)
            && read_i16(src, part.wrapping_add(TO_MSG_STATUS_OFF)).is_some_and(|s| s != 0)
        {
            dialog_open = true;
            break;
        }
    }
    if !dialog_open {
        let bank = i32::from(read_i8(src, ATEL_MSG_BANK).unwrap_or(0))
            .clamp(0, 1)
            .cast_unsigned();
        for i in 0..8u32 {
            let w = ATEL_MSG_WINDOWS + (bank * 8 + i) * ATEL_MSG_SIZE;
            if let Some(state) = read_u16(src, w + 0x14)
                && matches!(state, 1 | 2)
                && (read_u16(src, w + 0x16).is_some_and(|f| f != 0)
                    || read_u8(src, w + 0x1d).is_some_and(|m| m & 0x32 != 0))
            {
                dialog_open = true;
                break;
            }
        }
    }
    let effect_active = read_i8(src, EFFECT_STATE).is_some_and(|v| v != 0)
        || read_i32(src, MAGIC_HANDLE).is_some_and(|v| v != -1)
        || read_i32(src, MAGIC_PENDING).is_some_and(|v| v != -1);
    let room_change = read_u32(src, JUMP_REQUEST).is_some_and(|v| v != 0);
    let fade_active = read_u32(src, FADE_ACTIVE).is_some_and(|v| (v & FADE_SLOT_MASK) != 0);

    GateState {
        observed: true,
        current_map,
        in_battle,
        has_script_context,
        field_control,
        menu_open,
        dialog_open,
        effect_active,
        room_change,
        fade_active,
        paused_or_movie,
    }
}

/// Validates target `(map, entrance)` against the event table bounds and refusal lists.
pub fn check_target(map: i32, entrance: i32) -> Result<(u16, u8), String> {
    if !(0..=ENTRANCE_MAX).contains(&entrance) {
        return Err(format!("entrance {entrance} is outside 0..{ENTRANCE_MAX}"));
    }
    if !(0..ROOM_COUNT).contains(&map) {
        return Err(format!(
            "room {map} is outside the event table (0..{})",
            ROOM_COUNT - 1
        ));
    }
    #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
    let m = map as u16;
    #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
    let e = entrance as u8;
    if ROOM_CRASH_NO_NAME.contains(&m) {
        return Err(format!(
            "room {m} has no event name in the shipped table (jumping there crashes)"
        ));
    }
    if ROOM_HANG_NO_FILE.contains(&m) {
        return Err(format!(
            "room {m} has no shipped event script (jumping there hangs)"
        ));
    }
    if m == ROOM_SOFT_RESET {
        return Err(format!(
            "room {m} triggers a soft reset instead of jumping"
        ));
    }
    if ROOMS_ETERNAL_CALM.contains(&m) {
        return Err(format!("room {m} is an Eternal Calm scene and cannot be warped to"));
    }
    Ok((m, e))
}

/// Lane B614: [`check_target`] for a target a mod names, which may be another player's word: no title, opening, attract
/// or game over room either, none of [`ROOMS_NOT_OF_THE_GAME`] and [`ROOMS_LEFT_OVER`], not [`ROOM_DEAD_END`], and only an
/// entrance the room's own event script has (`entrances`: `Classic::room_entrances`; the game takes entrance 0 for one
/// past the table). Without the archive nothing can be checked, so nothing is allowed.
pub fn check_mod_target(map: i32, entrance: i32, entrances: Option<&[u16]>) -> Result<(u16, u8), String> {
    let (room, at) = check_target(map, entrance)?;
    if matches!(u32::from(room), TITLE_MAP | OPENING_MAP | ATTRACT_MAP) {
        return Err(format!("room {room} is a title or opening screen"));
    }
    if ROOMS_NOT_OF_THE_GAME.contains(&room) {
        return Err(format!("room {room} is not a room of the game"));
    }
    if room == ROOM_GAME_OVER {
        return Err(format!("room {room} is the game over screen"));
    }
    if ROOMS_LEFT_OVER.contains(&room) {
        return Err(format!("room {room} is a leftover the game never leads to"));
    }
    if room == ROOM_DEAD_END {
        return Err(format!("room {room} is a scene with no way out"));
    }
    let Some(entrances) = entrances else {
        return Err("the game's rooms cannot be checked now".into());
    };
    if usize::from(at) >= entrances.len() {
        return Err(format!("room {room} has no entrance {at} (it has {})", entrances.len()));
    }
    Ok((room, at))
}

/// Validates the live field gate.
pub fn check_gate(gate: &GateState) -> Result<(), &'static str> {
    if !gate.observed || gate.current_map == 0 {
        return Err("game has not loaded a field yet");
    }
    if matches!(gate.current_map, TITLE_MAP | OPENING_MAP | ATTRACT_MAP) {
        return Err("cannot warp from the title or opening screen");
    }
    if gate.in_battle {
        return Err("cannot warp during a battle");
    }
    if gate.room_change {
        return Err("a room change is already in progress");
    }
    if gate.fade_active {
        return Err("a screen fade is in progress");
    }
    if gate.menu_open {
        return Err("cannot warp while the field menu is open");
    }
    if gate.paused_or_movie {
        return Err("cannot warp while paused or during a movie");
    }
    if gate.dialog_open {
        return Err("cannot warp while a dialog or message window is open");
    }
    if gate.effect_active {
        return Err("cannot warp while an event effect is playing");
    }
    if !gate.has_script_context || !gate.field_control {
        return Err("cannot warp without field control (cutscene or event)");
    }
    Ok(())
}

/// Full pre-jump validation: static target checks first, then live field state.
pub fn check_all(map: i32, entrance: i32, gate: &GateState) -> Result<(u16, u8), String> {
    let target = check_target(map, entrance)?;
    check_gate(gate).map_err(str::to_owned)?;
    Ok(target)
}

/// Samples the live gate on the game's main thread (`crate::game::run_frame_jobs`), only while it is wanted.
pub(crate) fn observe(exec: &Exec) {
    let gate = match take_turn() {
        Turn::Cold => return,
        Turn::Forget => None,
        Turn::Read => Some(read_gate(exec.arena())),
    };
    *CACHED_GATE
        .lock()
        .unwrap_or_else(PoisonError::into_inner) = gate;
}

/// Clears the cached gate when the game stops (`crate::game::Game::stop`).
pub(crate) fn reset() {
    WANTED.store(0, Ordering::Relaxed);
    *CACHED_GATE
        .lock()
        .unwrap_or_else(PoisonError::into_inner) = None;
}

/// Latest gate observed on the game thread, `None` until `observe` has read one since the last [`want`].
#[must_use]
pub(crate) fn cached_gate() -> Option<GateState> {
    *CACHED_GATE
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
}

/// Runs on the game's main thread at the frame boundary: re-checks the live gate, arms the script
/// context's jump bit (`0x80`), invokes `AtelSetEventJump2(map, entrance, 0)`, and confirms the
/// jump was queued (`g_TkEventJumpRequest != 0`).
pub(crate) fn execute_on_game_thread(
    exec: &mut Exec,
    map: u16,
    entrance: u8,
) -> Result<String, String> {
    let gate = read_gate(exec.arena());
    check_all(i32::from(map), i32::from(entrance), &gate)?;

    let ctx = exec.mem().read::<u32>(SCRIPT_CONTEXT);
    if ctx == 0 || !exec.arena().is_mapped(ctx, 1) {
        return Err("no active script context to arm map jump".into());
    }
    let old_flags = exec.mem().read::<u8>(ctx);
    exec.mem().write(ctx, old_flags | CTRL_JUMP_ARMED);

    let call_res = exec
        .call_cdecl(ATEL_SET_EVENT_JUMP2, &[u32::from(map), u32::from(entrance), 0])
        .map_err(|e| e.to_string());
    let queued = exec.mem().read::<u32>(JUMP_REQUEST) != 0;
    if let Err(err) = call_res {
        exec.mem().write(ctx, old_flags);
        return Err(format!("AtelSetEventJump2 failed: {err}"));
    }
    if !queued {
        exec.mem().write(ctx, old_flags);
        return Err(format!(
            "the game did not queue the jump to room {map} from room {}",
            gate.current_map
        ));
    }
    Ok(format!(
        "map jump queued: room {map} entrance {entrance} (from {})",
        gate.current_map
    ))
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::HashMap;

    /// Sparse mapped memory mock implementing `crate::battle::Source`.
    #[derive(Default)]
    struct MockMem {
        bytes: HashMap<u32, u8>,
    }

    impl MockMem {
        fn write_u8(&mut self, at: u32, v: u8) {
            self.bytes.insert(at, v);
        }
        fn write_u16(&mut self, at: u32, v: u16) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.bytes.insert(at + i as u32, b);
            }
        }
        fn write_u32(&mut self, at: u32, v: u32) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.bytes.insert(at + i as u32, b);
            }
        }
        fn write_i32(&mut self, at: u32, v: i32) {
            self.write_u32(at, v.cast_unsigned());
        }
        fn clear_field() -> Self {
            const CTRL0: u32 = 0x0132_5ba0;
            let mut m = Self::default();
            m.write_u32(CURRENT_MAP, 70); // Besaid beach
            m.write_u8(BATTLE, 0);
            m.write_u8(BATTLE_PENDING, 0);
            m.write_u32(SCRIPT_CONTEXT, CTRL0);
            m.write_u8(CTRL0, CTRL_CONTROL | CTRL_JUMP_ARMED);
            m.write_u32(MENU_ACTIVE_MASK, 0);
            m.write_u32(MENU_RESERVE, u32::MAX);
            m.write_u32(MOVIE_FADING, 0);
            m.write_u32(PAUSE_ON, 0);
            m.write_u32(MOVIE_PLAYING, 0);
            for i in 0..TO_MSG_COUNT {
                m.write_u32(TO_MSG_WINDOWS + i * 4, 0);
            }
            m.write_u8(ATEL_MSG_BANK, 0);
            for i in 0..8u32 {
                m.write_u16(ATEL_MSG_WINDOWS + i * ATEL_MSG_SIZE + 0x14, 0);
            }
            m.write_u8(EFFECT_STATE, 0);
            m.write_i32(MAGIC_HANDLE, -1);
            m.write_i32(MAGIC_PENDING, -1);
            m.write_u32(JUMP_REQUEST, 0);
            m.write_u32(FADE_ACTIVE, 0);
            m
        }
    }

    impl Source for MockMem {
        fn read(&self, at: u32, into: &mut [u8]) -> bool {
            for (i, slot) in into.iter_mut().enumerate() {
                let Some(&b) = self.bytes.get(&at.wrapping_add(i as u32)) else {
                    return false;
                };
                *slot = b;
            }
            true
        }
    }

    #[test]
    fn refuses_out_of_range_rooms_and_entrances() {
        let gate = read_gate(&MockMem::clear_field());
        assert!(check_all(-1, 0, &gate).unwrap_err().contains("outside the event table"));
        assert!(check_all(402, 0, &gate).unwrap_err().contains("outside the event table"));
        assert!(check_all(9999, 0, &gate).unwrap_err().contains("outside the event table"));
        assert!(check_all(70, -1, &gate).unwrap_err().contains("entrance"));
        assert!(check_all(70, 256, &gate).unwrap_err().contains("entrance"));
        assert_eq!(check_all(70, 0, &gate), Ok((70, 0)));
        assert_eq!(check_all(70, 255, &gate), Ok((70, 255)));
    }

    #[test]
    fn refuses_every_crash_hang_and_reset_room() {
        let gate = read_gate(&MockMem::clear_field());
        assert_eq!(ROOM_CRASH_NO_NAME.len(), 47);
        assert_eq!(ROOM_HANG_NO_FILE.len(), 18);
        for &r in ROOM_CRASH_NO_NAME {
            let err = check_all(i32::from(r), 0, &gate).unwrap_err();
            assert!(err.contains("crashes"), "room {r}: {err}");
        }
        for &r in ROOM_HANG_NO_FILE {
            let err = check_all(i32::from(r), 0, &gate).unwrap_err();
            assert!(err.contains("hangs"), "room {r}: {err}");
        }
        let err = check_all(i32::from(ROOM_SOFT_RESET), 0, &gate).unwrap_err();
        assert!(err.contains("soft reset"), "{err}");
    }

    #[test]
    fn refuses_every_unsafe_live_field_state() {
        // Clear field passes.
        let ok = read_gate(&MockMem::clear_field());
        assert_eq!(check_all(17, 0, &ok), Ok((17, 0)));

        // Unobserved / map 0.
        assert!(check_gate(&GateState::default()).unwrap_err().contains("not loaded"));
        let mut m = MockMem::clear_field();
        m.write_u32(CURRENT_MAP, 0);
        assert!(check_gate(&read_gate(&m)).unwrap_err().contains("not loaded"));

        // Title / opening / attract.
        for sys in [TITLE_MAP, OPENING_MAP, ATTRACT_MAP] {
            let mut m = MockMem::clear_field();
            m.write_u32(CURRENT_MAP, sys);
            assert!(check_gate(&read_gate(&m)).unwrap_err().contains("title"));
        }

        // In battle / battle pending.
        let mut m = MockMem::clear_field();
        m.write_u8(BATTLE, 1);
        assert!(check_gate(&read_gate(&m)).unwrap_err().contains("battle"));
        let mut m = MockMem::clear_field();
        m.write_u8(BATTLE_PENDING, 1);
        assert!(check_gate(&read_gate(&m)).unwrap_err().contains("battle"));

        // No script context / no field control.
        let mut m = MockMem::clear_field();
        m.write_u32(SCRIPT_CONTEXT, 0);
        assert!(check_gate(&read_gate(&m)).unwrap_err().contains("field control"));
        let mut m = MockMem::clear_field();
        m.write_u8(0x0132_5ba0, CTRL_JUMP_ARMED); // bit 0x02 clear
        assert!(check_gate(&read_gate(&m)).unwrap_err().contains("field control"));

        // Field menu open (Triangle menu mask, or menu reserve queued).
        let mut m = MockMem::clear_field();
        m.write_u32(MENU_ACTIVE_MASK, 0x2);
        assert!(check_gate(&read_gate(&m)).unwrap_err().contains("field menu"));
        let mut m = MockMem::clear_field();
        m.write_u32(MENU_RESERVE, 0);
        assert!(check_gate(&read_gate(&m)).unwrap_err().contains("field menu"));

        // Paused / movie.
        for addr in [MOVIE_FADING, PAUSE_ON, MOVIE_PLAYING] {
            let mut m = MockMem::clear_field();
            m.write_u32(addr, 1);
            assert!(check_gate(&read_gate(&m)).unwrap_err().contains("paused or during a movie"));
        }

        // Dialog open: TO message window (in_use != 0 && +0x2e != 0) or Atel message window (state 1/2 + busy flags).
        let mut m = MockMem::clear_field();
        let part = 0x0200_1000;
        m.write_u32(TO_MSG_WINDOWS + 2 * 4, part);
        m.write_u16(part, 0); // closed (in_use == 0) with stale status must NOT block
        m.write_u16(part + TO_MSG_STATUS_OFF, 3);
        assert!(check_gate(&read_gate(&m)).is_ok());
        m.write_u16(part, 1); // in_use != 0 && status != 0 blocks
        assert!(check_gate(&read_gate(&m)).unwrap_err().contains("dialog"));
        let mut m = MockMem::clear_field();
        m.write_u16(ATEL_MSG_WINDOWS + ATEL_MSG_SIZE + 0x14, 1);
        m.write_u16(ATEL_MSG_WINDOWS + ATEL_MSG_SIZE + 0x16, 1);
        assert!(check_gate(&read_gate(&m)).unwrap_err().contains("dialog"));

        // Event effect playing.
        let mut m = MockMem::clear_field();
        m.write_u8(EFFECT_STATE, 4);
        assert!(check_gate(&read_gate(&m)).unwrap_err().contains("event effect"));
        let mut m = MockMem::clear_field();
        m.write_i32(MAGIC_HANDLE, 12);
        assert!(check_gate(&read_gate(&m)).unwrap_err().contains("event effect"));
        let mut m = MockMem::clear_field();
        m.write_i32(MAGIC_PENDING, 7);
        assert!(check_gate(&read_gate(&m)).unwrap_err().contains("event effect"));

        // Room change / fade: ambient filter slots (0..3, e.g. 0x08 colour filter) must not block;
        // slot 4 (0x10, Sg_Fade_Common) must block.
        let mut m = MockMem::clear_field();
        m.write_u32(JUMP_REQUEST, 1);
        assert!(check_gate(&read_gate(&m)).unwrap_err().contains("room change"));
        let mut m = MockMem::clear_field();
        m.write_u32(FADE_ACTIVE, 0x0a); // motion blur + ambient colour filter
        assert!(check_gate(&read_gate(&m)).is_ok());
        m.write_u32(FADE_ACTIVE, FADE_SLOT_MASK);
        assert!(check_gate(&read_gate(&m)).unwrap_err().contains("fade"));
    }

    #[test]
    fn the_gate_is_read_only_while_asked_and_forgotten_after() {
        WANTED.store(0, Ordering::Relaxed);
        assert_eq!(take_turn(), Turn::Cold, "nobody asked: nothing per update");
        assert_eq!(take_turn(), Turn::Cold);
        want();
        for _ in 1..WANT_UPDATES {
            assert_eq!(take_turn(), Turn::Read);
        }
        assert_eq!(take_turn(), Turn::Forget, "the last wanted update drops the cached gate");
        assert_eq!(take_turn(), Turn::Cold);
        want();
        assert_eq!(take_turn(), Turn::Read, "a new ask reads again at once");
        WANTED.store(0, Ordering::Relaxed);
    }

    #[test]
    fn embedded_host_ports_atel_set_event_jump2() {
        let table = ffx_host::ports::table();
        assert!(
            table.get(ATEL_SET_EVENT_JUMP2).is_some(),
            "missing AtelSetEventJump2 port at {ATEL_SET_EVENT_JUMP2:#010x}"
        );
    }

    #[test]
    fn refusal_lists_cover_all_missing_and_empty_events_in_archive() {
        let Some(game) = crate::test_support::game_dir(
            "map_jump::refusal_lists_cover_all_missing_and_empty_events_in_archive",
        ) else {
            return;
        };
        let imp = ffx_import::Importer::open(&game).expect("open archive");
        let table = imp.map_table();
        assert_eq!(table.events, ROOM_COUNT as usize, "eventid.bin count");
        let mut unrefused_broken = Vec::new();
        for sk in &table.skipped {
            if matches!(sk.reason, "no_script" | "not_ev") {
                let refused = check_target(i32::from(sk.map), 0).is_err();
                if !refused {
                    unrefused_broken.push((sk.map, sk.name.clone(), sk.reason));
                }
            }
        }
        assert!(
            unrefused_broken.is_empty(),
            "missing/non-EV events not on refusal list: {unrefused_broken:?}"
        );
    }

    #[test]
    fn refused_rooms_json_matches_check_target_and_save_state_reads_fields() {
        let json: serde_json::Value =
            serde_json::from_str(&refused_rooms_json()).expect("valid refused json");
        let obj = json.as_object().expect("json object");
        assert_eq!(
            obj.len(),
            ROOM_CRASH_NO_NAME.len() + ROOM_HANG_NO_FILE.len() + 1 + ROOMS_ETERNAL_CALM.count(),
            "all 47 crash + 18 hang + 1 soft-reset + 6 Eternal Calm rooms"
        );
        assert!(obj["3"].as_str().unwrap().contains("crashes"));
        assert!(obj["186"].as_str().unwrap().contains("hangs"));
        assert!(obj["399"].as_str().unwrap().contains("soft reset"));
        assert!(!obj.contains_key("70"));

        let mut m = MockMem::clear_field();
        m.write_u16(SAVE_DATA, 70);
        m.write_u16(SAVE_DATA + 2, 17);
        m.write_u16(SAVE_SAVED_ROOM, 70);
        m.write_u32(SAVE_PLAY_TIME, 1234);
        m.write_u16(SAVE_SAVED_LAST_ROOM, 19);
        m.write_u16(SAVE_STORY_PROGRESS, 118);
        m.write_u32(SAVE_LAST_SPHERE_MAP, 17);
        m.write_u16(SAVE_AIRSHIP_DESTS, 0b0000_0000_0101); // Baaj + Omega
        // Set affection room flags for maps 17 and 70 (word 0 bit 17, word 2 bit 6).
        for w in 0..SAVE_AFFECTION_WORDS {
            m.write_u32(SAVE_AFFECTION_ROOMS + w * 4, 0);
        }
        m.write_u32(SAVE_AFFECTION_ROOMS, 1u32 << 17);
        m.write_u32(SAVE_AFFECTION_ROOMS + 2 * 4, 1u32 << 6);

        let st = read_save_state(&m).expect("save state read");
        assert_eq!(st.current_map, 70);
        assert_eq!(st.last_map, 17);
        assert_eq!(st.saved_map, 70);
        assert_eq!(st.saved_last_map, 19);
        assert_eq!(st.last_save_sphere_map, 17);
        assert_eq!(st.story_progress, 118);
        assert_eq!(st.play_time, 1234);
        assert_eq!(st.airship_destinations, 5);
        assert_eq!(st.affection_rooms, vec![17, 70]);
        let txt = save_state_to_json(&st);
        assert!(txt.contains("\"storyProgress\":118"));
        assert!(txt.contains("\"affectionRooms\":[17,70]"));
    }

    #[test]
    fn exit_conditions_census_over_live_archive() {
        let Some(game) = crate::test_support::game_dir(
            "map_jump::exit_conditions_census_over_live_archive",
        ) else {
            return;
        };
        let imp = ffx_import::Importer::open(&game).expect("open archive");
        let table = imp.map_table();
        let (mut rooms, mut total, mut always, mut story, mut partial, mut unknown) =
            (0usize, 0usize, 0usize, 0usize, 0usize, 0usize);
        let mut refused_in_catalogue = Vec::new();
        for level in &table.levels {
            for event in &level.events {
                rooms += 1;
                if check_target(i32::from(event.map), 0).is_err() {
                    refused_in_catalogue.push(event.map);
                }
                if let Ok(bytes) = imp.read(&event.script)
                    && let Ok(container) = ffx_script::Container::parse(bytes)
                {
                    let conds = ffx_import::exits::exit_conditions(&container.script);
                    for cond in conds.values() {
                        total += 1;
                        match cond.kind_name() {
                            "always" => always += 1,
                            "story" => story += 1,
                            "story_partial" => partial += 1,
                            _ => unknown += 1,
                        }
                    }
                }
            }
        }
        eprintln!(
            "ROOM-GRAPH EXIT CENSUS: rooms={rooms} exits={total} always={always} story={story} story_partial={partial} unknown={unknown} refused_in_catalogue={refused_in_catalogue:?}"
        );
        assert!(rooms >= 250, "expected >= 250 rooms, got {rooms}");
        assert!(total >= 200, "expected >= 200 exits, got {total}");
        assert!(always + story > 0, "expected analyzed open/story exits");
    }

    #[test]
    fn no_jump_leads_to_an_eternal_calm_scene() {
        for room in 393..=398 {
            let why = format!("room {room} is an Eternal Calm scene and cannot be warped to");
            assert_eq!(check_mod_target(room, 0, Some(&[0])), Err(why.clone()));
            assert_eq!(check_target(room, 0), Err(why), "the room graph's jump takes the same way");
        }
        assert_eq!(check_mod_target(392, 0, Some(&[0])), Ok((392, 0)));
    }

    #[test]
    fn a_mod_goes_to_no_room_outside_the_game() {
        for room in [0, 1, 2] {
            let why = check_mod_target(room, 0, Some(&[0])).unwrap_err();
            assert_eq!(why, format!("room {room} is not a room of the game"));
        }
        let why = check_mod_target(292, 0, Some(&[0])).unwrap_err();
        assert_eq!(why, "room 292 is the game over screen", "it leads to the title only");
        assert_eq!(check_mod_target(16, 0, Some(&[0])), Ok((16, 0)), "the first room of the game");
    }

    #[test]
    fn a_mod_goes_to_no_leftover_room_and_to_no_dead_end() {
        for room in [230, 240, 321, 352] {
            let why = format!("room {room} is a leftover the game never leads to");
            assert_eq!(check_mod_target(room, 0, Some(&[0])), Err(why));
        }
        assert_eq!(check_mod_target(365, 0, Some(&[0])), Err("room 365 is a scene with no way out".into()));
        assert_eq!(check_mod_target(364, 0, Some(&[0])), Ok((364, 0)));
        assert_eq!(check_target(365, 0), Ok((365, 0)), "the player's own room graph is not a mod");
    }

    /// Whether `script` has a map change (`pushimm` room, `pushimm` entrance, the native) to another room a mod may name.
    /// Native 0x8006 is none: it goes to another entrance of the same room.
    fn leads_elsewhere(script: &ffx_script::Script, room: u16) -> bool {
        use ffx_script::opcode::{OPCODES, Operand};
        let pushed = |i: &ffx_script::Instr| i.operand.filter(|_| OPCODES[usize::from(i.opcode)].name == "pushimm");
        script.workers().iter().filter_map(|w| script.decode(w.range.clone()).ok()).any(|code| {
            code.windows(3).any(|w| {
                OPCODES[usize::from(w[2].opcode)].operand == Operand::Func
                    && w[2].operand.is_some_and(|n| ffx_import::gamedata::MAP_CHANGES.contains(&n))
                    && pushed(&w[1]).is_some()
                    && pushed(&w[0]).is_some_and(|to| to != room && check_mod_target(i32::from(to), 0, Some(&[0])).is_ok())
            })
        })
    }

    /// On the player's game (skips without `FFX_GAME_DIR`): no room a mod may name keeps the player for good.
    #[test]
    fn every_room_a_mod_may_name_has_a_way_out_in_its_script() {
        let Some(game) = crate::test_support::game_dir(
            "map_jump::every_room_a_mod_may_name_has_a_way_out_in_its_script",
        ) else {
            return;
        };
        let imp = ffx_import::Importer::open(&game).expect("open archive");
        let (mut accepted, mut dead_ends) = (0, Vec::new());
        for room in 0..u16::try_from(ROOM_COUNT).unwrap() {
            if check_mod_target(i32::from(room), 0, Some(&imp.room_entrances(room))).is_err() {
                continue;
            }
            accepted += 1;
            let name = imp.event_name(room).expect("a name").to_ascii_lowercase();
            let file = format!("ffx_ps2/ffx/master/jppc/event/obj/{}/{name}/{name}.ebp", &name[..2]);
            let event = ffx_script::Container::parse(imp.read(&file).expect("the script")).expect("an event script");
            if !leads_elsewhere(&event.script, room) {
                dead_ends.push((room, name));
            }
        }
        eprintln!("ROOMS A MOD MAY NAME: {accepted}, without a way out: {dead_ends:?}");
        assert!(dead_ends.is_empty(), "rooms a mod may name that nobody leaves: {dead_ends:?}");
        assert!(accepted > 300, "only {accepted} rooms were looked at");
    }

    #[test]
    fn a_mod_goes_to_a_playable_rooms_own_entrances_only() {
        let three = [70u16, 70, 70];
        assert_eq!(check_mod_target(70, 0, Some(&three)), Ok((70, 0)));
        assert_eq!(check_mod_target(70, 2, Some(&three)), Ok((70, 2)));
        assert_eq!(check_mod_target(70, 3, Some(&three)).unwrap_err(), "room 70 has no entrance 3 (it has 3)");
        assert_eq!(check_mod_target(323, 0, Some(&[])).unwrap_err(), "room 323 has no entrance 0 (it has 0)");
        for room in [TITLE_MAP, OPENING_MAP, ATTRACT_MAP] {
            let why = check_mod_target(room.cast_signed(), 0, Some(&three)).unwrap_err();
            assert_eq!(why, format!("room {room} is a title or opening screen"));
        }
        assert!(check_mod_target(i32::from(ROOM_SOFT_RESET), 0, Some(&three)).unwrap_err().contains("soft reset"));
        for room in ROOM_CRASH_NO_NAME.iter().chain(ROOM_HANG_NO_FILE) {
            assert!(check_mod_target(i32::from(*room), 0, Some(&three)).is_err(), "room {room}");
        }
        for (room, entrance) in [(-1, 0), (402, 0), (i32::MAX, 0), (70, -1), (70, 256), (70, i32::MIN)] {
            assert!(check_mod_target(room, entrance, Some(&three)).is_err(), "room {room} entrance {entrance}");
        }
        assert_eq!(check_mod_target(70, 0, None).unwrap_err(), "the game's rooms cannot be checked now");
    }
}
