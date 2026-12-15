//! FFX-format saves at an executor boundary. The UI owns storage and thumbnails.
use std::ffi::c_char;
use std::sync::Mutex;
use std::sync::atomic::{AtomicI32, AtomicU64, Ordering};

use ffx_bridge::Mem as _;
use ffx_host::exec::Exec;
use serde_json::json;

use super::{with_game, write_error, write_text};
use crate::game::Game;

mod guard;
mod load;
mod screen;
pub(crate) fn register(table: &mut ffx_host::table::Table, classic: &std::path::Path) {
    load::register(table, classic);
    screen::register(table);
    guard::register(table);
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
        let sample = pack_at_boundary(exec).map(|(bytes, _)| bytes);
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
/// `g_FadeActive`: a bit per running fade.
const FADE_ACTIVE: u32 = 0x0130_0704;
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
/// title with its menu idle (load only).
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
    let mem = exec.mem();
    if [0x0134_0824, 0x0134_0828, 0x025d_16c0]
        .iter()
        .any(|&a| mem.read::<u32>(a) != 0)
        || mem.read::<u32>(0x012f_bc38) != u32::MAX
    {
        return Ok(2);
    }
    // Match TOMenuTryOpen(0) without calling the opener, which changes state.
    if call(exec, MENU_ENABLED, &[])? != 0 && call(exec, FIELD_CONTROL, &[])? == 1 {
        Ok(1)
    } else {
        Ok(2)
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
    let save_machine = mem.read::<u32>(SAVE_MACHINE_STATE);
    let save_screen = screen == screen::SAVE
        || matches!(save_machine, 1..=6 | 0x15..=0x1b)
        || (mem.read::<u32>(SAVE_SCREEN_STATE) != 0 && mem.read::<u32>(SAVE_SCREEN_IS_SAVE) == 1);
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
    let field = eligibility(exec).unwrap_or(0);
    AVAILABILITY.store(field, Ordering::Release);
    let load = if field == 0 {
        0
    } else {
        load_eligibility(exec, field)
    };
    LOAD_AVAILABILITY.store(load, Ordering::Release);
}

fn pack(exec: &mut Exec) -> Result<(Vec<u8>, String), String> {
    if screen::current() == screen::SAVE {
        return pack_at_boundary(exec);
    }
    match eligibility(exec)? {
        1 => (),
        3 => return Err("Not during a battle.".into()),
        _ => return Err("Save here requires free control in the field.".into()),
    }
    pack_at_boundary(exec)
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

fn pack_at_boundary(exec: &mut Exec) -> Result<(Vec<u8>, String), String> {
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
        let metadata = json!({
            "map": u16_at(0xfa), "entrance": u16_at(0xf8), "place": u16_at(0x18),
            "playSeconds": u32_at(0x10), "gil": u32_at(0x14), "party": &bytes[5..12],
            "position": pos,
        });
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
        ] {
            assert!(
                table.get(address).is_some(),
                "missing game port {address:#010x}"
            );
        }
    }
}
