//! FFX-format saves at an executor boundary. The UI owns storage and thumbnails.
use std::ffi::c_char;
use std::sync::Mutex;
use std::sync::atomic::{AtomicI32, Ordering};

use ffx_bridge::Mem as _;
use ffx_host::exec::Exec;
use serde_json::json;

use super::{with_game, write_error, write_text};
use crate::game::Game;

mod load;
mod screen;
pub(crate) fn register(table: &mut ffx_host::table::Table, classic: &std::path::Path) {
    load::register(table, classic);
    screen::register(table);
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

static AVAILABILITY: AtomicI32 = AtomicI32::new(0);
static PACK: Mutex<Pack> = Mutex::new(Pack::Idle);

enum Pack {
    Idle,
    Pending,
    Done(Result<(Vec<u8>, String), String>),
}

fn call(exec: &mut Exec, target: u32, args: &[u32]) -> Result<u32, String> {
    exec.call_cdecl(target, args).map_err(|e| e.to_string())
}

fn eligibility(exec: &mut Exec) -> Result<i32, String> {
    let mem = exec.mem();
    // No field at the title or before initialization. A movie, game pause,
    // an open menu or a queued field menu also precludes a boundary save.
    let map = mem.read::<u32>(CURRENT_MAP);
    if map == 0 || map == 0x17 {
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

pub(crate) fn observe(exec: &mut Exec) {
    AVAILABILITY.store(eligibility(exec).unwrap_or(0), Ordering::Release);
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
        mem.write(scratch + 0xb8, u16::from(copy[0xc]));
        mem.write(scratch + 0xba, u16::from_le_bytes([copy[0], copy[1]]));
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
        ] {
            assert!(
                table.get(address).is_some(),
                "missing game port {address:#010x}"
            );
        }
    }
}
