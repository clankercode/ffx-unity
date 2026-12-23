//! FFX-format saves at an executor boundary. The UI owns storage and thumbnails.
use std::ffi::c_char;
use std::sync::Mutex;
use std::sync::atomic::{AtomicI32, AtomicU64, Ordering};

use ffx_bridge::Mem as _;
use ffx_host::exec::Exec;
use serde_json::json;

use super::{with_game, write_error, write_text};
use crate::game::Game;

mod borrow; // lane B601 (mp-save-borrow)
mod guard;
mod load;
mod screen;
pub(crate) fn register(table: &mut ffx_host::table::Table, classic: &std::path::Path) {
    load::register(table, classic);
    screen::register(table);
    guard::register(table);
    crate::save_borrow::register(table); // lane B601: in front of the guard's hooks
    assert!(table.chain(
        BACKUP_EVENT_JUMP,
        ffx_host::table::Link::Rust(on_backup_event_jump)
    ));
    assert!(table.chain(INIT_SCENE, ffx_host::table::Link::Rust(on_init_scene)));
    #[cfg(test)]
    assert!(table.chain(
        0x0064_84d0,
        ffx_host::table::Link::Rust(compare_autosave_prepare)
    ));
}

#[cfg(test)]
pub(super) static BESAID_PACK_AT_AUTOSAVE: Mutex<Option<Result<Vec<u8>, String>>> =
    Mutex::new(None);

#[cfg(test)]
fn compare_autosave_prepare(
    exec: &mut Exec,
    args: &ffx_host::table::Args,
    next: ffx_host::exec::Next,
) -> ffx_host::table::Ret {
    // Sample immediately after the game's TkMenuPreSave, before any field
    // update can change the event flags or timer. The stock writer still runs.
    if load::active() && exec.mem().read::<u16>(0x0112_ca90) == 70 {
        let sample = pack_at_boundary(exec, false).map(|(bytes, _)| bytes);
        *BESAID_PACK_AT_AUTOSAVE.lock().unwrap() = Some(sample);
    }
    next.call(exec, args)
}

static LOAD: Mutex<Option<Option<Result<String, String>>>> = Mutex::new(None);

const SIZE: u32 = 0x6900;
const MENU_ENABLED: u32 = 0x008b_e320;
const FIELD_CONTROL: u32 = 0x0086_bae0;
const BATTLE_STATUS: u32 = 0x0078_16f0;
const SAVE_EVENT: u32 = 0x0088_c830;
const PACK_SAVE: u32 = 0x008b_3e60;
const WRITE_CRC: u32 = 0x0064_8f20;
const CURRENT_MAP: u32 = 0x012f_bc40;
const PLAYER_POS: u32 = 0x00cc_b9a8;
/// The title's map (`test20`).
const TITLE: u32 = 0x17;
/// `g_TkEventJumpRequest`: a map jump waits for the scene step.
const JUMP_REQUEST: u32 = 0x0133_084c;
/// `g_FadeActive`: a bit per running screen filter (`map_jump.rs`); `FADE_SCREEN` alone is a black
/// or white screen fade. The other bits stay set through whole rooms and scenes (a motion blur, a
/// colour filter) and block nothing.
const FADE_ACTIVE: u32 = 0x0130_0704;
const FADE_SCREEN: u32 = 0x10;
/// `g_AtelMsgWindows` (2 banks x 8 windows of 0x2c bytes; `+0x14` the state,
/// `+0x1d` the mode), the bank in use (`g_AtelMenuExecStatus`) and the text
/// boxes' table (one record per window: `+2` the cursor, `+4`/`+5` the rows).
const MSG_WINDOWS: u32 = 0x0132_6d70;
const MSG_BANK: u32 = 0x0132_6b82;
const MSG_TABLE: u32 = 0x0186_8a90;
/// `AtelJumpGameOver`: back to the title, as after a lost battle.
const JUMP_GAME_OVER: u32 = 0x0086_da10;
/// `g_PauseOn`: the game's own pause (Start) is on or still fading back out.
const PAUSE_ON: u32 = 0x0134_0828;
/// `g_MovieFading` and the active movie flag (`map_jump.rs`), and `g_MenuReserve`: a field menu
/// is asked for (`u32::MAX` when none; `Sg_MainCheckMenu`).
const MOVIE_FADING: u32 = 0x0134_0824;
const MOVIE_PLAYING: u32 = 0x025d_16c0;
const MENU_RESERVE: u32 = 0x012f_bc38;
/// `g_TkMenuMainActiveMask` (`0x0184_08ec`) bit `0x4000` (slot `0xe`): name entry.
const MENU_ACTIVE_MASK: u32 = 0x0184_08ec;
const NAME_ENTRY_MASK: u32 = 0x4000;
/// Luca Stadium pool: blitzball match (`CutsceneSkip.BlitzMatchMap`).
const BLITZ_MATCH_MAP: u32 = 62;
/// `g_SaveMachineState` (`0x00ce_72e8`): 1..=6 saving, 0x15..=0x1b Al Bhed merge;
/// `g_SaveScreenState` (`0x00cc_b994`) / `g_SaveScreenIsSave` (`0x00cc_b99c`): unowned save screen.
const SAVE_MACHINE_STATE: u32 = 0x00ce_72e8;
const SAVE_SCREEN_STATE: u32 = 0x00cc_b994;
const SAVE_SCREEN_IS_SAVE: u32 = 0x00cc_b99c;
/// Lane B546: rooms that are never a story cutscene (`CutsceneSkip.NoCutsceneRooms`): the blitzball
/// scripts and the airship's own menu. None of their pages is a scene to save in.
const NO_SCENE_ROOMS: [u32; 10] = [62, 212, 340, 347, 352, 354, 355, 356, 359, 382];
/// The opening's two maps: the loader takes no save that stands on them.
const OPENING_ROOMS: [u32; 2] = [0x15c, 0x15d];
/// `Movie_IsBusy`: 1 in the field, 0 only while a plain full-screen movie plays (a movie over a 3D
/// scene, or with a picture up, reads 1).
const MOVIE_IS_BUSY: u32 = 0x0076_ed10;
/// `isEternalCalmScene(map)`: the bonus scene, which runs its own frame loop.
const ETERNAL_CALM_SCENE: u32 = 0x0067_ab50;
/// A save's place (lane B546): 7 a cutscene in a playable room, whose save loads at the room's
/// entrance; 8, 9 and 10 the game's own save screen, name entry and a blitzball match, the loader's
/// refusals (lane B148), which a save names the same way.
const SCENE: i32 = 7;

static AVAILABILITY: AtomicI32 = AtomicI32::new(0);
static LOAD_AVAILABILITY: AtomicI32 = AtomicI32::new(0);
/// Lane B418: the last "Quit to Start Screen" request: 0 none or not run yet,
/// 1 jumped, -1 refused at its boundary (read once by `ffxu_take_title_result`).
static TITLE_RESULT: AtomicI32 = AtomicI32::new(0);
static PACK: Mutex<Pack> = Mutex::new(Pack::Idle);

enum Pack {
    Idle,
    Pending,
    Done(Result<(Vec<u8>, String), String>),
}

fn call(exec: &mut Exec, target: u32, args: &[u32]) -> Result<u32, String> {
    exec.call_cdecl(target, args).map_err(|e| e.to_string())
}

/// Whether the title's menu takes input: the game's own state, not what
/// `g_SaveData` holds (after the opening or a game over the title's previous
/// map is not the logo's). The title script (`test20`) waits in its choice
/// (window 2 open as a choice window, its rows laid out and the cursor on
/// one), no fade runs and no map jump is queued. A title that is still
/// fading in, or the first visit that goes on to the logo, has no such window.
fn title_menu_idle(exec: &Exec) -> bool {
    let mem = exec.mem();
    if mem.read::<u32>(CURRENT_MAP) != TITLE
        || mem.read::<u32>(JUMP_REQUEST) != 0
        || mem.read::<u32>(FADE_ACTIVE) != 0
    {
        return false;
    }
    let bank = u32::from(mem.read::<u8>(MSG_BANK).cast_signed().clamp(0, 1).cast_unsigned());
    let window = MSG_WINDOWS + (2 + bank * 8) * 0x2c;
    if mem.read::<u16>(window + 0x14) == 0 || mem.read::<u8>(window + 0x1d) & 2 == 0 {
        return false;
    }
    let record = mem.read::<u32>(MSG_TABLE + 2 * 4);
    if record == 0 || !exec.arena().is_mapped(record, 0x19) {
        return false;
    }
    let byte = |offset: u32| mem.read::<u8>(record + offset).cast_signed();
    byte(5) > byte(4) && byte(2) >= byte(4)
}

/// 1 free control in the field (save and load), 2 blocked, 3 battle, 4 the
/// title with its menu idle (load only). A blocked field is a cutscene, a
/// movie, a menu, a map jump, the game's own pause or a mini-game: for a
/// save, [`scene`] and [`save_rule`] tell them apart.
fn eligibility(exec: &mut Exec) -> Result<i32, String> {
    let mem = exec.mem();
    // No field at the title or before initialization. A movie, game pause,
    // an open menu or a queued field menu also precludes a boundary save.
    let map = mem.read::<u32>(CURRENT_MAP);
    if map == TITLE {
        return Ok(if title_menu_idle(exec) { 4 } else { 2 });
    }
    if map == 0 {
        return Ok(2);
    }
    if call(exec, BATTLE_STATUS, &[])? != 0 {
        return Ok(3);
    }
    if held(&exec.mem()) {
        return Ok(2);
    }
    // Match TOMenuTryOpen(0) without calling the opener, which changes state.
    if call(exec, MENU_ENABLED, &[])? != 0 && call(exec, FIELD_CONTROL, &[])? == 1 {
        Ok(1)
    } else {
        Ok(2)
    }
}

/// What precludes any field save whatever runs: a movie's fade, the game's own pause, a movie
/// playing, or a field menu asked for. [`scene`] reads it again, so a blocked field stays blocked
/// unless only a scripted event owns the screen.
fn held(mem: &ffx_host::arena::ArenaRef<'_>) -> bool {
    [MOVIE_FADING, PAUSE_ON, MOVIE_PLAYING]
        .iter()
        .any(|&a| mem.read::<u32>(a) != 0)
        || mem.read::<u32>(MENU_RESERVE) != u32::MAX
}

/// The game's own save screen is open, or a save is being written: `g_SaveMachineState` 1..=6
/// saving, 0x15..=0x1b the Al Bhed merge, or the screen's own state says save.
fn game_save_screen(mem: &ffx_host::arena::ArenaRef<'_>) -> bool {
    matches!(mem.read::<u32>(SAVE_MACHINE_STATE), 1..=6 | 0x15..=0x1b)
        || (mem.read::<u32>(SAVE_SCREEN_STATE) != 0 && mem.read::<u32>(SAVE_SCREEN_IS_SAVE) == 1)
}

/// What the reads and calls of [`scene`] say (testable).
#[derive(Clone, Copy)]
struct SceneFacts {
    map: u32,
    /// The ctrl work's bits: 0 an event or a work is on, 1 the player has control (`AtelUcOn` /
    /// `AtelUcOff`). Free control reads `0x8b`; a scene `0x81` or `0x89`.
    ctrl: u8,
    /// The field menu's own switch (`GetU32_00c5a084`): 0 while a menu is up or a script closed it.
    menu_enabled: bool,
    /// `g_TkMenuMainActiveMask`: a game menu's slot is active (the field menu, name entry, a shop).
    menus: u32,
    /// The mini-game marker (`minigame::state`): the reason in its low byte.
    minigame: u32,
    jump_queued: bool,
    /// A black or white screen fade runs (`g_FadeActive`'s screen slot).
    fade: bool,
    /// [`held`]: a movie's fade, the game's pause, a movie playing or a field menu asked for.
    held: bool,
    /// A plain full-screen movie plays.
    movie: bool,
    /// A scene with its own frame loop (`isEternalCalmScene`).
    special: bool,
}

/// The scene rule: an event is on, the player has no control, the field menu is still enabled, and
/// nothing else owns the screen. A room's own menu loops (the Jecht Shot, a clock, the conveyor, the
/// blitzball event) are not scenes, whatever their room; neither are the blitzball rooms and the
/// airship's menu (the list the cutscene skip reads, lane B385) and the opening's maps.
fn scene_rule(f: SceneFacts) -> bool {
    if matches!(f.map, 0 | TITLE)
        || NO_SCENE_ROOMS.contains(&f.map)
        || OPENING_ROOMS.contains(&f.map)
        || f.ctrl & 0x3 != 0x1
        || !f.menu_enabled
        || f.menus != 0
        || f.jump_queued
        || f.fade
        || f.held
        || f.movie
        || f.special
    {
        return false;
    }
    let reason = f.minigame as u8;
    !(reason == crate::minigame::RAW_PAD || (crate::minigame::CLOCK..=crate::minigame::CONVEYOR).contains(&reason))
}

/// Lane B546: whether a scripted event owns the screen of a playable room: a cutscene, a talk, a
/// choice window. Such a save is packed from the live state with the room's entrance as its return
/// point, so it loads there and the room's event starts over, never in the middle of the scene.
fn scene(exec: &mut Exec) -> Result<bool, String> {
    let mem = exec.mem();
    let reads = SceneFacts {
        map: mem.read::<u32>(CURRENT_MAP),
        ctrl: mem.read::<u8>(load::CTRL_WORKS),
        menu_enabled: true,
        menus: mem.read::<u32>(MENU_ACTIVE_MASK),
        minigame: crate::minigame::state(),
        jump_queued: mem.read::<u32>(JUMP_REQUEST) != 0,
        fade: mem.read::<u32>(FADE_ACTIVE) & FADE_SCREEN != 0,
        held: held(&mem),
        movie: false,
        special: false,
    };
    // The reads answer most frames (a menu, a map jump, a mini-game loop, the player's control):
    // the three calls are made only for the rest.
    if !scene_rule(reads) {
        return Ok(false);
    }
    let movie = call(exec, MOVIE_IS_BUSY, &[])? == 0;
    let special = call(exec, ETERNAL_CALM_SCENE, &[reads.map])? != 0;
    let menu_enabled = call(exec, MENU_ENABLED, &[])? != 0;
    Ok(scene_rule(SceneFacts { movie, special, menu_enabled, ..reads }))
}

/// What a blocked field is for a save, apart from the game (testable).
#[derive(Clone, Copy)]
struct SavePlace {
    field: i32,
    scene: bool,
    save_screen: bool,
    name_entry: bool,
    blitz_match: bool,
}

/// Lane B546: a blocked field gives a cutscene (7) where a save can be made. The game's own save
/// screen, name entry and a blitzball match are what the loader refuses (lane B148), so a save names
/// them the same way (8, 9, 10). Anywhere else the field's own code stands: 1 free control, 3 a
/// battle, 0 before the game runs, 2 the rest (a movie, a menu, a map jump, a fade, a mini-game,
/// the title before its menu). 4 is only the title with its menu idle, `eligibility`'s own code,
/// which the headless title test waits for; the attract demo is never a scene (its map is refused).
fn save_rule(p: SavePlace) -> i32 {
    match p.field {
        2 if p.save_screen => 8,
        2 if p.name_entry => 9,
        2 if p.blitz_match => 10,
        2 if p.scene => SCENE,
        _ => p.field,
    }
}

/// The rest of a blocked field for a save (the calls of [`scene`] are made after these reads).
fn blocked_place(exec: &Exec) -> SavePlace {
    let mem = exec.mem();
    SavePlace {
        field: 2,
        scene: false,
        save_screen: game_save_screen(&mem),
        name_entry: mem.read::<u32>(MENU_ACTIVE_MASK) & NAME_ENTRY_MASK != 0,
        blitz_match: mem.read::<u32>(CURRENT_MAP) == BLITZ_MATCH_MAP,
    }
}

/// Whether a save can be loaded now (lane B148, load anywhere):
/// - 1: yes, as the stock load does it (free control in the field, the
///   title's idle menu, or the game's own Load screen held for FFXU);
/// - 7: yes, but the load leaves what runs (a cutscene, dialogue, a movie, a
///   menu): the map jump takes the control as the developers' loader does;
/// - 3: a battle runs: the frontend leaves it first (`ffxu_request_battle_leave`);
/// - 5: a map jump is queued (wait for its scene step);
/// - 6: the title is not ready yet (wait);
/// - 8: the game's own save screen is open or writing a save (refused);
/// - 9: name entry is open (refused);
/// - 10: a blitzball match is running (refused);
/// - 11: a battle's game over is running (refused);
/// - 2: no event runs yet (boot).
fn load_eligibility(exec: &mut Exec, field: i32) -> i32 {
    let mem = exec.mem();
    let map = mem.read::<u32>(CURRENT_MAP);
    let event = mem.read::<u32>(load::SCRIPT_CONTEXT);
    let screen = screen::current();
    let save_screen = screen == screen::SAVE || game_save_screen(&mem);
    let name_entry = mem.read::<u32>(MENU_ACTIVE_MASK) & NAME_ENTRY_MASK != 0;
    let battle_game_over = field == 3
        && (ffx_battle::battle_end::bridge::END_GAME_OVER.get(&mem) != 0
            || ffx_battle::menu::bridge::END_FORCED.get(&mem) == 1);
    load_rule(LoadPlace {
        jump_queued: mem.read::<u32>(JUMP_REQUEST) != 0,
        screen,
        save_screen,
        name_entry,
        blitz_match: map == BLITZ_MATCH_MAP,
        battle_game_over,
        field,
        title: map == TITLE,
        booted: map != 0 && event != 0,
    })
}

/// What [`load_eligibility`] reads, apart from the game (testable).
#[derive(Clone, Copy)]
struct LoadPlace {
    jump_queued: bool,
    screen: i32,
    save_screen: bool,
    name_entry: bool,
    blitz_match: bool,
    battle_game_over: bool,
    field: i32,
    title: bool,
    booted: bool,
}

fn load_rule(p: LoadPlace) -> i32 {
    if p.jump_queued {
        return 5;
    }
    if p.screen == screen::LOAD {
        return 1;
    }
    if p.save_screen {
        return 8;
    }
    if p.name_entry {
        return 9;
    }
    if p.blitz_match {
        return 10;
    }
    if p.battle_game_over {
        return 11;
    }
    match p.field {
        1 | 4 => 1,
        3 => 3,
        _ if p.title => 6,
        _ if p.booted => 7,
        _ => 2,
    }
}

/// Lane B418: whether "Quit to Start Screen" may jump to the title now, for a
/// place's [`load_eligibility`] code. The jump takes the place of a load, so
/// it goes where a load goes (1 free, 7 leaving a scene, movie or menu, which
/// the frontend closes first); a battle is left first (3, not here). Refused at
/// the title itself and wherever a load is refused (a save being written, name
/// entry, a blitzball match, a game over, boot). Refused too while the game's
/// own pause (Start) is on or fading: `AtelJumpGameOver` neither clears
/// `g_PauseOn` nor resumes the timers and sounds `Pause_Enter` paused, so the
/// title would start under a paused game.
fn title_rule(load: i32, at_title: bool, game_paused: bool) -> bool {
    !at_title && !game_paused && matches!(load, 1 | 7)
}

pub(crate) fn observe(exec: &mut Exec) {
    crate::save_borrow::observe(exec); // lane B601
    let field = eligibility(exec).unwrap_or(0);
    let load = if field == 0 {
        0
    } else {
        load_eligibility(exec, field)
    };
    // A blocked field is a cutscene to save in, or names what blocks (the calls are made only there).
    let save = if field == 2 {
        save_rule(SavePlace { scene: scene(exec).unwrap_or(false), ..blocked_place(exec) })
    } else {
        field
    };
    AVAILABILITY.store(save, Ordering::Release);
    LOAD_AVAILABILITY.store(load, Ordering::Release);
}

/// Lane B601: free control in the field, as of the last update.
pub(crate) fn roaming() -> bool {
    AVAILABILITY.load(Ordering::Acquire) == 1
}

/// Lane B601: a save pack or a load waits for its boundary.
pub(crate) fn transfer_pending() -> Option<&'static str> {
    let lock = std::sync::PoisonError::into_inner;
    if matches!(*PACK.lock().unwrap_or_else(lock), Pack::Pending) {
        return Some("a save is being made");
    }
    let load = LOAD.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
    matches!(*load, Some(None)).then_some("a load is pending")
}

/// The pack of a save asked for from the field. A cutscene packs the live state too (lane B546);
/// the place is read again here, at the boundary, as the frontend's answer is a frame old.
fn pack(exec: &mut Exec) -> Result<(Vec<u8>, String), String> {
    if crate::save_borrow::refuses(crate::save_borrow::Writer::Pack) {
        return Err(crate::save_borrow::REFUSED.into());
    }
    if screen::current() == screen::SAVE {
        return pack_at_boundary(exec, false);
    }
    let field = eligibility(exec)?;
    if field == 2 {
        let place = SavePlace { scene: scene(exec)?, ..blocked_place(exec) };
        return match save_rule(place) {
            SCENE => pack_at_boundary(exec, true),
            8 => Err("Not while the game's save screen is open.".into()),
            9 => Err("Not during name entry.".into()),
            10 => Err("Not during a blitzball match.".into()),
            _ => Err("Save here needs free control in the field or a cutscene.".into()),
        };
    }
    match field {
        1 => (),
        3 => return Err("Not during a battle.".into()),
        _ => return Err("Save here needs free control in the field or a cutscene.".into()),
    }
    pack_at_boundary(exec, false)
}

/// `TkBackupEventJump(record)` (`0x0088e800`): what a script's return point
/// passes through. The natives that set it, `BackupEventJump` 0x016f
/// (`0x0085c430`, every save sphere's script) and 0x0170 (`0x0085c530`),
/// write +0xb8/+0xba and then call this. Hook it rather than the natives: the
/// script VM runs both natives as Rust (ffx-script's `native_016f` and
/// `native_0170`) without entering the table at their addresses, but their
/// call to this goes through it. `TkInitScene`'s autosave also calls it, with
/// the map's own entrance, which `return_point` would give anyway.
const BACKUP_EVENT_JUMP: u32 = 0x0088_e800;
/// `TkInitScene(map)`: a map entry.
const INIT_SCENE: u32 = 0x0088_e070;

/// The return point a script's `BackupEventJump` last wrote since the last
/// map entry: `1 << 32 | map << 16 | entrance`, 0 for none.
static SCRIPT_POINT: AtomicU64 = AtomicU64::new(0);

fn script_point() -> Option<(u16, u16)> {
    let v = SCRIPT_POINT.load(Ordering::Acquire);
    (v >> 32 != 0).then_some(((v & 0xffff) as u16, (v >> 16 & 0xffff) as u16))
}

fn on_backup_event_jump(
    exec: &mut Exec,
    args: &ffx_host::table::Args,
    next: ffx_host::exec::Next,
) -> ffx_host::table::Ret {
    let ret = next.call(exec, args);
    // Only the live record: FFXU's own pack calls this on a scratch copy.
    if let Ok(record) = call(exec, SAVE_EVENT, &[])
        && record != 0
        && args.arg(ffx_host::table::Conv::Cdecl, 0) == record
        && exec.arena().is_mapped(record, 0xbc)
    {
        let mem = exec.mem();
        let entrance = u64::from(mem.read::<u16>(record + 0xb8));
        let map = u64::from(mem.read::<u16>(record + 0xba));
        SCRIPT_POINT.store(1 << 32 | map << 16 | entrance, Ordering::Release);
    }
    ret
}

fn on_init_scene(
    exec: &mut Exec,
    args: &ffx_host::table::Args,
    next: ffx_host::exec::Next,
) -> ffx_host::table::Ret {
    SCRIPT_POINT.store(0, Ordering::Release);
    next.call(exec, args)
}

/// Where a packed save loads (lane B254 sphere-load): the (entrance, map)
/// written to record +0xb8/+0xba, which the load's `MapJump(-1, 0)` follows.
///
/// The game keeps that return point in the live record. Map entry
/// (`TkInitScene`) sets it to the entrance just used, and a save sphere's
/// script sets it to the sphere's own entrance before the save menu opens
/// (`BackupEventJump`, native 0x016f, in all 104 sphere scripts). The game's
/// writer (`TkMenuPreSave`) packs it unchanged, so a sphere save loads at the
/// sphere. Keep the record's point only when it is the one a script wrote
/// (`script`) on this map since the last map entry. Otherwise use the
/// current map's entrance: the record can hold a point nothing on this map
/// wrote, either the previous room's (rooms without a map-entry autosave) or
/// entrance 0 on this map (the first map entry after the title skips its
/// autosave, and `TkSetEventJump(-1)` clears +0xb8).
fn return_point(record: &[u8], script: Option<(u16, u16)>) -> (u16, u16) {
    let map = u16::from_le_bytes([record[0], record[1]]);
    let kept_entrance = u16::from_le_bytes([record[0xb8], record[0xb9]]);
    let kept_map = u16::from_le_bytes([record[0xba], record[0xbb]]);
    if kept_map == map && script == Some((kept_entrance, kept_map)) {
        (kept_entrance, map)
    } else {
        (u16::from(record[0xc]), map)
    }
}

/// A save is packed from the live state with its return point (see [`return_point`]). `in_scene`
/// (lane B546): the save is made in a cutscene, which changes nothing in the pack but its metadata:
/// it then says `scene`, and the frontend's details and prompt say the save resumes at the room's
/// entrance, where the room's event starts over.
fn pack_at_boundary(exec: &mut Exec, in_scene: bool) -> Result<(Vec<u8>, String), String> {
    let state = call(exec, SAVE_EVENT, &[])?;
    if !exec.arena().is_mapped(state, 0x68c0) || state == 0 {
        return Err("No live save data.".into());
    }
    const RECORD_SIZE: u32 = 0x68c0;
    let out = exec.alloc(SIZE + RECORD_SIZE);
    if out == 0 {
        return Err("Could not allocate the game save buffer.".into());
    }
    let result = (|| {
        // Reproduce TkInitScene's autosave preparation on a scratch event
        // record. Do not set gNeedAutoSave or touch the live return state.
        let music = call(exec, 0x0087_3b00, &[])?; // AtelGetMusicNumber
        let volume = call(exec, 0x0088_63d0, &[music])?; // SndGetMusicVolume
        let video = call(exec, 0x0064_1400, &[])?; // graphicGetTextureVideoInfo
        let scratch = out + SIZE;
        let mut copy = vec![0; RECORD_SIZE as usize];
        let mut mem = exec.mem();
        mem.read_bytes(state, &mut copy);
        mem.write_bytes(scratch, &copy);
        let (entrance, map) = return_point(&copy, script_point());
        mem.write(scratch + 0xb8, entrance);
        mem.write(scratch + 0xba, map);
        mem.write(
            scratch + 0xa8,
            (u16::from(volume as u8) << 8) | music as u16,
        );
        mem.write(scratch + 0xaa, (video as u16).wrapping_add(1));
        call(exec, 0x0088_e800, &[scratch])?; // TkBackupEventJump
        // TkMenuPreSave's SaveDataUpdateIcon copies the game's native
        // location-picture coordinates. Stage those same bytes in the
        // record before packing; they are not used for position restore.
        let mut mem = exec.mem();
        let mut location = [0u8; 12];
        mem.read_bytes(PLAYER_POS, &mut location);
        mem.write_bytes(scratch + 0x9c, &location);
        // Use the same serializer and slot as TkMenuPreSave without its
        // save-manager and menu side effects. No frontend edits to the output.
        call(exec, PACK_SAVE, &[out, scratch, 1])?;
        call(exec, WRITE_CRC, &[out])?;
        let mem = exec.mem();
        let mut bytes = vec![0; SIZE as usize];
        mem.read_bytes(out, &mut bytes);
        let u16_at = |i| u16::from_le_bytes([bytes[i], bytes[i + 1]]);
        let u32_at = |i| u32::from_le_bytes([bytes[i], bytes[i + 1], bytes[i + 2], bytes[i + 3]]);
        let pos = [0, 4, 8].map(|off| mem.read::<f32>(PLAYER_POS + off));
        let pos = pos.iter().all(|v| v.is_finite()).then_some(pos);
        let mut metadata = json!({
            "map": u16_at(0xfa), "entrance": u16_at(0xf8), "place": u16_at(0x18),
            "playSeconds": u32_at(0x10), "gil": u32_at(0x14), "party": &bytes[5..12],
            "position": pos,
        });
        if in_scene {
            metadata["scene"] = json!(true);
        }
        Ok((bytes, metadata.to_string()))
    })();
    exec.release(out);
    result
}

/// The game's own save writes since the last call (`guard::take`): a JSON
/// array. 0 when nothing happened, the text's length when some did, -2 when
/// the buffer is too small (the events are kept).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_take_save_guard(g: *mut Game, text: *mut c_char, capacity: u32) -> i32 {
    unsafe {
        with_game(g, |_| {
            let events = guard::take();
            if events == "[]" {
                return 0;
            }
            if text.is_null() || capacity as usize <= events.len() {
                guard::put_back(&events);
                return -2;
            }
            write_text(text, capacity, &events)
        })
    }
}

/// Self-checks only. The result of action 1 arrives in `ffxu_request_results`.
/// - Action 1: back to the title the way a game over goes
///   (`AtelJumpGameOver`), from free control in the field.
/// - Action 2: the next save the game writes stops the game between its open
///   (the file is emptied) and its write.
/// - Action 3: the next save the game writes fails as an open that emptied
///   the file and gave no `FILE` does; the game goes on.
/// - Action 4 (lane B601): each of the game's own save writers is called once.
/// - Action 5 (lane B601): the save writers are refused, as in a shared
///   battle, until the game stops.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_saves_test_hook(g: *mut Game, action: i32) -> i32 {
    unsafe {
        with_game(g, |g| match action {
            2 => {
                guard::stop_at_next_write();
                1
            }
            3 => {
                guard::fail_next_write();
                1
            }
            4 => i32::from(g.enqueue_boundary_job(crate::save_borrow::call_writers_for_self_check)),
            5 => {
                crate::save_borrow::hold_for_self_check();
                1
            }
            1 => i32::from(g.enqueue_boundary_job(|exec| {
                if eligibility(exec)? != 1 {
                    return Err("the title jump needs free control in the field".into());
                }
                call(exec, JUMP_GAME_OVER, &[])?;
                Ok("save test: jumped to the title as a game over does".into())
            })),
            _ => i32::from(g.fail("unknown save test action")),
        })
    }
}

/// Lane B418 (pause-menu-polish): "Quit to Start Screen", the game's own way
/// back to the title (`AtelJumpGameOver`, as after a lost battle), at the next
/// boundary. 1 queued, 0 refused or no game; the boundary job checks the place
/// again ([`title_rule`]) and its result arrives in `ffxu_request_results`.
/// The frontend leaves a battle first and waits out a map change, as for a load.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_title(g: *mut Game) -> i32 {
    unsafe {
        with_game(g, |g| {
            if !g.running() {
                return i32::from(g.fail("the game is not running"));
            }
            TITLE_RESULT.store(0, Ordering::Release);
            i32::from(g.enqueue_boundary_job(|exec| {
                let outcome = (|| {
                    let field = eligibility(exec)?;
                    let load = load_eligibility(exec, field);
                    let mem = exec.mem();
                    let at_title = mem.read::<u32>(CURRENT_MAP) == TITLE;
                    let game_paused = mem.read::<u32>(PAUSE_ON) != 0;
                    if !title_rule(load, at_title, game_paused) {
                        return Err(format!("title: refused here (place {load}, game paused {game_paused})"));
                    }
                    call(exec, JUMP_GAME_OVER, &[])?;
                    Ok("title: jumped to the title as a game over does".to_string())
                })();
                TITLE_RESULT.store(if outcome.is_ok() { 1 } else { -1 }, Ordering::Release);
                outcome
            }))
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_set_owned_save_screen(g: *mut Game, on: i32) -> i32 {
    unsafe {
        with_game(g, |_| {
            screen::enable(on != 0);
            1
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_save_screen(g: *mut Game) -> i32 {
    unsafe { with_game(g, |g| if g.running() { screen::current() } else { 0 }) }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_close_save_screen(g: *mut Game) -> i32 {
    unsafe {
        with_game(g, |g| {
            i32::from(g.enqueue_boundary_job(|exec| {
                screen::close(exec)?;
                Ok("save screen closed".into())
            }))
        })
    }
}

/// Where a save can be made, as the game's own answers give it every update: 1 free control in the
/// field or on the world map, 7 a cutscene of a playable room (lane B546: the save is packed from
/// the live state and loads at the room's entrance), 3 a battle, 4 the title's idle menu, 8 the
/// game's own save screen, 9 name entry, 10 a blitzball match, 2 anywhere else (a movie, a menu, a
/// map jump, a fade, a mini-game, the title before its menu) and 0 before the game runs.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_save_availability(g: *mut Game) -> i32 {
    unsafe {
        with_game(g, |g| {
            if g.running() {
                AVAILABILITY.load(Ordering::Acquire)
            } else {
                0
            }
        })
    }
}

/// Lane B418: the outcome of the last `ffxu_request_title` once its boundary
/// job ran: 1 jumped, -1 refused (the reason is in the request results), 0 not
/// yet (or nothing asked). Read once: a non-zero answer is cleared.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_take_title_result(g: *mut Game) -> i32 {
    unsafe { with_game(g, |_| TITLE_RESULT.swap(0, Ordering::AcqRel)) }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_load_availability(g: *mut Game) -> i32 {
    unsafe {
        with_game(g, |g| {
            if g.running() {
                LOAD_AVAILABILITY.load(Ordering::Acquire)
            } else {
                0
            }
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_save_pack(g: *mut Game) -> i32 {
    unsafe {
        with_game(g, |g| {
            if crate::save_borrow::refuses(crate::save_borrow::Writer::Pack) {
                return i32::from(g.fail(crate::save_borrow::REFUSED));
            }
            let mut pending = PACK
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            if !matches!(*pending, Pack::Idle) {
                return i32::from(g.fail("A save request is already pending."));
            }
            if !g.enqueue_boundary_job(|exec| {
                let result = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| pack(exec)))
                    .unwrap_or_else(|_| Err("Save packing stopped unexpectedly.".into()));
                *PACK
                    .lock()
                    .unwrap_or_else(std::sync::PoisonError::into_inner) = Pack::Done(result);
                Ok("save pack completed".into())
            }) {
                return 0;
            }
            *pending = Pack::Pending;
            1
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_take_save_pack(
    g: *mut Game,
    bytes: *mut u8,
    capacity: u32,
    metadata: *mut c_char,
    metadata_capacity: u32,
) -> i32 {
    unsafe {
        with_game(g, |_| {
            let mut pending = PACK
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            match &*pending {
                Pack::Idle | Pack::Pending => return 0,
                Pack::Done(Ok((packed, details))) => {
                    if bytes.is_null()
                        || capacity < SIZE
                        || metadata.is_null()
                        || metadata_capacity as usize <= details.len()
                    {
                        return -2;
                    }
                    std::ptr::copy_nonoverlapping(packed.as_ptr(), bytes, packed.len());
                    write_text(metadata, metadata_capacity, details);
                }
                Pack::Done(Err(err)) => {
                    if metadata.is_null() || metadata_capacity as usize <= err.len() {
                        return -2;
                    }
                    let outcome = write_error(metadata, metadata_capacity, err);
                    *pending = Pack::Idle;
                    return outcome;
                }
            }
            *pending = Pack::Idle;
            1
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_save_book(g: *mut Game) -> i32 {
    unsafe { with_game(g, |_| i32::from(load::active())) }
}

/// Lane B148 (review): pre-flight validation of a save pack (size, playable
/// map, CRC and target book folder) before leaving a battle for it. Returns 1
/// when loadable, 0 with the reason in `ffxu_last_error` otherwise.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_validate_save_load(
    g: *mut Game,
    bytes: *const u8,
    len: u32,
    book: i32,
) -> i32 {
    unsafe {
        with_game(g, |g| {
            if len != SIZE || bytes.is_null() || !(0..=1).contains(&book) {
                return i32::from(g.fail("Expected a PC save and a valid book."));
            }
            let slice = std::slice::from_raw_parts(bytes, SIZE as usize);
            match load::validate_load(slice, book == 1) {
                Ok(_) => 1,
                Err(e) => i32::from(g.fail(&e)),
            }
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_load_pack(
    g: *mut Game,
    bytes: *const u8,
    len: u32,
    book: i32,
) -> i32 {
    unsafe {
        with_game(g, |g| {
            if len != SIZE || bytes.is_null() || !(0..=1).contains(&book) {
                return i32::from(g.fail("Expected a PC save and a valid book."));
            }
            let mut state = LOAD
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            if state.is_some() {
                return i32::from(g.fail("A load is already pending."));
            }
            let elsewhere = book == 1;
            let directory = match load::prepare_target(elsewhere) {
                Ok(dir) => dir,
                Err(e) => return i32::from(g.fail(&e)),
            };
            let bytes = std::slice::from_raw_parts(bytes, SIZE as usize).to_vec();
            if !g.enqueue_boundary_job(move |exec| {
                let result = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
                    load::load(exec, &bytes, elsewhere, directory)
                }))
                .unwrap_or_else(|_| Err("Save loading stopped unexpectedly.".into()));
                *LOAD
                    .lock()
                    .unwrap_or_else(std::sync::PoisonError::into_inner) = Some(Some(result));
                Ok("save load completed".into())
            }) {
                return 0;
            }
            *state = Some(None);
            1
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_take_save_load(
    g: *mut Game,
    text: *mut c_char,
    capacity: u32,
) -> i32 {
    unsafe {
        with_game(g, |_| {
            let mut state = LOAD
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            let Some(Some(result)) = &*state else {
                return 0;
            };
            let message = result.as_ref().unwrap_or_else(|e| e);
            if text.is_null() || capacity as usize <= message.len() {
                return -2;
            }
            write_text(text, capacity, message);
            let code = if result.is_ok() { 1 } else { -1 };
            *state = None;
            code
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn record(map: u16, entered: u8, kept_entrance: u16, kept_map: u16) -> Vec<u8> {
        let mut r = vec![0u8; 0x100];
        r[0..2].copy_from_slice(&map.to_le_bytes());
        r[0xc] = entered;
        r[0xb8..0xba].copy_from_slice(&kept_entrance.to_le_bytes());
        r[0xba..0xbc].copy_from_slice(&kept_map.to_le_bytes());
        r
    }

    #[test]
    fn return_point_keeps_a_sphere_entrance_on_this_map() {
        // kami0300's sphere: entered by entrance 2, BackupEventJump(3).
        assert_eq!(return_point(&record(162, 2, 3, 162), Some((3, 162))), (3, 162));
        // Map-entry autosave only: the entrance used.
        assert_eq!(return_point(&record(70, 2, 2, 70), None), (2, 70));
        assert_eq!(return_point(&record(140, 0, 8, 140), Some((8, 140))), (8, 140));
    }

    #[test]
    fn return_point_drops_a_point_left_by_another_map() {
        // A room without a map-entry autosave keeps the last room's point.
        assert_eq!(return_point(&record(0x11a, 1, 3, 162), Some((3, 162))), (1, 0x11a));
        assert_eq!(return_point(&record(162, 4, 0, 0), None), (4, 162));
    }

    #[test]
    fn return_point_ignores_a_point_no_script_wrote() {
        // B254 review: the first map entry after a title load skips its
        // autosave and TkSetEventJump(-1) cleared +0xb8, so the record says
        // entrance 0 of this map. A quick save there loads where the party
        // arrived (entrance 3), not at entrance 0.
        assert_eq!(return_point(&record(162, 3, 0, 162), None), (3, 162));
        // A sphere's point from before the party left and came back by
        // another door: the map entry cleared the script's mark.
        assert_eq!(return_point(&record(162, 2, 3, 162), None), (2, 162));
        // The record no longer holds what the script wrote.
        assert_eq!(return_point(&record(162, 2, 3, 162), Some((5, 162))), (2, 162));
    }

    #[test]
    fn load_rule_allows_everywhere_but_the_save_screen_battle_and_changes() {
        let base = LoadPlace {
            jump_queued: false,
            screen: 0,
            save_screen: false,
            name_entry: false,
            blitz_match: false,
            battle_game_over: false,
            field: 2,
            title: false,
            booted: true,
        };
        assert_eq!(load_rule(LoadPlace { field: 1, ..base }), 1, "free control in the field");
        assert_eq!(load_rule(LoadPlace { field: 4, title: true, ..base }), 1, "the title's idle menu");
        assert_eq!(load_rule(LoadPlace { screen: screen::LOAD, title: true, ..base }), 1, "the game's own Load screen");
        assert_eq!(load_rule(base), 7, "a cutscene, a menu or a movie: leave it");
        assert_eq!(load_rule(LoadPlace { field: 3, ..base }), 3, "a battle: leave it first");
        assert_eq!(load_rule(LoadPlace { screen: screen::SAVE, save_screen: true, ..base }), 8, "the owned save screen is open");
        assert_eq!(load_rule(LoadPlace { save_screen: true, ..base }), 8, "an unowned save screen or active save write");
        assert_eq!(load_rule(LoadPlace { name_entry: true, ..base }), 9, "name entry is open");
        assert_eq!(load_rule(LoadPlace { blitz_match: true, ..base }), 10, "a blitzball match runs");
        assert_eq!(load_rule(LoadPlace { field: 3, battle_game_over: true, ..base }), 11, "a battle's game over runs");
        assert_eq!(load_rule(LoadPlace { field: 1, jump_queued: true, ..base }), 5, "a map change is queued");
        assert_eq!(load_rule(LoadPlace { title: true, ..base }), 6, "the title is not ready");
        assert_eq!(load_rule(LoadPlace { booted: false, ..base }), 2, "no event yet");
    }

    fn scene_facts() -> SceneFacts {
        // Besaid's arrival scene (developer save 6): an event runs and the player has no control.
        SceneFacts {
            map: 70,
            ctrl: 0x89,
            menu_enabled: true,
            menus: 0,
            minigame: 0,
            jump_queued: false,
            fade: false,
            held: false,
            movie: false,
            special: false,
        }
    }

    #[test]
    fn a_scene_is_an_event_without_control_and_nothing_else_on_the_screen() {
        assert!(scene_rule(scene_facts()), "Besaid's arrival scene");
        // the first frames of a room (0x81), before its bit 7 is set; and an event without that bit at all
        // (0x09, 0x01): a talk or a choice window, which takes the control the same way
        for ctrl in [0x81u8, 0x09, 0x01] {
            assert!(scene_rule(SceneFacts { ctrl, ..scene_facts() }), "ctrl {ctrl:#x}");
        }
        // the player has control: free control (0x8b), or an event that leaves it on (0x03, 0x0b)
        for ctrl in [0x8bu8, 0x03, 0x0b] {
            assert!(!scene_rule(SceneFacts { ctrl, ..scene_facts() }), "ctrl {ctrl:#x}");
        }
        // no event at all
        for ctrl in [0x08u8, 0x00] {
            assert!(!scene_rule(SceneFacts { ctrl, ..scene_facts() }), "ctrl {ctrl:#x}: no event on");
        }
    }

    #[test]
    fn a_scene_leaves_the_screen_to_nothing_else() {
        let f = scene_facts();
        // the menu switch a script closed, or a menu that is up, cleared
        assert!(!scene_rule(SceneFacts { menu_enabled: false, ..f }));
        // a game menu's slot (name entry here), a queued map jump, a plain movie, the Eternal Calm
        assert!(!scene_rule(SceneFacts { menus: 0x4000, ..f }), "name entry");
        assert!(!scene_rule(SceneFacts { jump_queued: true, ..f }), "a map jump is queued");
        assert!(!scene_rule(SceneFacts { movie: true, ..f }), "a plain full-screen movie");
        assert!(!scene_rule(SceneFacts { special: true, ..f }), "the Eternal Calm");
        // a black or white screen fade, and what holds any field save: a movie's fade, the game's
        // own pause, a movie, a field menu asked for
        assert!(!scene_rule(SceneFacts { fade: true, ..f }), "a screen fade");
        assert!(!scene_rule(SceneFacts { held: true, ..f }), "a movie's fade, the game's pause, a menu asked for");
    }

    #[test]
    fn a_scene_is_no_mini_game_loop_and_no_room_of_the_cutscene_skip_list() {
        let f = scene_facts();
        // the loops the cutscene skip ends on (lane B385): a raw pad, a clock, the blitzball event,
        // a challenge, a patrol, the conveyor; with the worker the marker also names
        for reason in [1u32, 5, 6, 7, 8, 9] {
            assert!(!scene_rule(SceneFacts { minigame: 0x001a_0000 | reason, ..f }), "reason {reason}");
        }
        // the markers that are no loop (an overdrive, the booster's tables, the lightning dodge)
        for reason in [2u32, 3, 4, 10] {
            assert!(scene_rule(SceneFacts { minigame: reason, ..f }), "reason {reason}");
        }
        for room in NO_SCENE_ROOMS.into_iter().chain(OPENING_ROOMS) {
            assert!(!scene_rule(SceneFacts { map: room, ..f }), "room {room}");
        }
        // the title's own map: its attract demo is never a scene to save in (4 is only its idle menu's code)
        assert!(!scene_rule(SceneFacts { map: TITLE, ..f }), "the title's own map");
        assert!(!scene_rule(SceneFacts { map: 0, ..f }), "no map");
        // a story scene in a room beside the list's (the stadium's own events, the bridge, Besaid)
        for room in [121u32, 124, 194, 267, 182] {
            assert!(scene_rule(SceneFacts { map: room, ..f }), "room {room}");
        }
    }

    #[test]
    fn a_scene_is_no_game_menu_screen_whatever_its_slot_or_room() {
        // Lane B546 review, the brief's cases by name: any active menu slot refuses a scene, the sphere
        // grid's (0x80000, distinct from name entry's 0x4000 above) and the main menu's (0x1) included, and
        // the airship's navigation screen (room 382, in NO_SCENE_ROOMS) refuses in its own room too.
        let f = scene_facts();
        for menus in [0x0008_0000u32, 0x1, 0xffff_ffff] {
            assert!(!scene_rule(SceneFacts { menus, ..f }), "menu mask {menus:#x}");
        }
        assert!(!scene_rule(SceneFacts { map: 382, ..f }), "the airship");
        // a scripted event that also leaves the control bit on (0x83: event + control + bit 7) is the
        // player's now, not a scene
        assert!(!scene_rule(SceneFacts { ctrl: 0x83, ..f }), "ctrl 0x83 has the control bit");
    }

    #[test]
    fn a_battle_never_answers_a_scene_save_code() {
        // Lane B546 review: a battle transition or a battle's game over is field 3, so save_rule never sees
        // "scene" there whatever else is true; the save names the battle (3), never 7.
        let base = SavePlace {
            field: 3,
            scene: true,
            save_screen: true,
            name_entry: true,
            blitz_match: true,
        };
        assert_eq!(save_rule(base), 3, "a battle (transition or game over alike)");
    }

    #[test]
    fn a_blocked_field_is_a_cutscene_to_save_in_or_names_what_blocks() {
        let base = SavePlace {
            field: 2,
            scene: true,
            save_screen: false,
            name_entry: false,
            blitz_match: false,
        };
        assert_eq!(save_rule(base), 7, "a cutscene: the save loads at the room's entrance");
        assert_eq!(save_rule(SavePlace { scene: false, ..base }), 2, "a movie, a menu, a map jump, a fade");
        assert_eq!(save_rule(SavePlace { save_screen: true, ..base }), 8, "the game's own save screen");
        assert_eq!(save_rule(SavePlace { name_entry: true, ..base }), 9, "name entry");
        assert_eq!(save_rule(SavePlace { blitz_match: true, ..base }), 10, "a blitzball match");
        // the field's own codes stand where it is not blocked, whatever else is true
        for field in [0, 1, 3, 4] {
            let place = SavePlace { field, save_screen: true, ..base };
            assert_eq!(save_rule(place), field, "field {field}");
        }
    }

    #[test]
    fn title_jump_goes_where_a_load_goes() {
        // free control and a scene, movie or menu the frontend closes first
        assert!(title_rule(1, false, false));
        assert!(title_rule(7, false, false));
        // already at the title, or its menu idle (code 1 there)
        assert!(!title_rule(1, true, false));
        assert!(!title_rule(6, true, false));
        // a battle is left by the frontend first; a map change is waited out
        assert!(!title_rule(3, false, false));
        assert!(!title_rule(5, false, false));
        // a save being written, name entry, blitzball, game over, boot
        for code in [8, 9, 10, 11, 2, 0] {
            assert!(!title_rule(code, false, false), "code {code}");
        }
    }

    #[test]
    fn title_jump_waits_for_the_games_own_pause_to_end() {
        // the game's Start pause reads as a blocked field (7 once booted), which a load may leave, but the jump
        // would keep g_PauseOn and the paused timers and sounds into the title
        for load in [1, 7] {
            assert!(!title_rule(load, false, true), "place {load}, paused");
            assert!(title_rule(load, false, false), "place {load}, not paused");
        }
    }

    #[test]
    fn embedded_release_host_exposes_pack_and_eligibility_calls() {
        let table = ffx_host::ports::table();
        for address in [
            MENU_ENABLED,
            FIELD_CONTROL,
            BATTLE_STATUS,
            SAVE_EVENT,
            PACK_SAVE,
            WRITE_CRC,
            JUMP_GAME_OVER,
            0x006f_0510, // the autosave's writer
            0x006f_0860, // the save menu's writer
            0x006f_0330, // SetUpDefaultSaveFolder
            MOVIE_IS_BUSY,
            ETERNAL_CALM_SCENE,
        ] {
            assert!(
                table.get(address).is_some(),
                "missing game port {address:#010x}"
            );
        }
    }
}
