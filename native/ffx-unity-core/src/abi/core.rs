// SPDX-License-Identifier: MIT OR Apache-2.0
// Adapted from gd-ffx; see THIRD-PARTY-NOTICES.md.

//! Lifecycle, snapshot, input and audio ABI.
use super::{Buf, boundary, string, with_game, write_error, write_json, write_text};
use crate::game::{BRIDGE, Game};
use crate::platform::{PADS, Pad};
use ffx_host::requests::Request;
use serde_json::json;
use std::ffi::c_char;
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::ptr;

#[repr(C)]
pub struct Vec2i {
    pub x: i32,
    pub y: i32,
}
#[repr(C)]
pub struct Mouse {
    pub kind: i32,
    pub button: i32,
    pub dx: i32,
    pub dy: i32,
    pub x: i32,
    pub y: i32,
    pub pressed: i32,
}
#[repr(C)]
pub struct PadState {
    pub packet_number: u32,
    pub buttons: u16,
    pub left_trigger: u8,
    pub right_trigger: u8,
    pub thumbs: [i16; 4],
}

// Safety of the exports below: caller follows the pointer, lifetime and thread
// requirements in ffx_unity.h. Rust panics on the main thread are caught at the ABI.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_abi_version() -> u32 {
    3
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_version(buf: *mut c_char, cap: u32) -> i32 {
    boundary(-1, || unsafe {
        write_json(
            buf,
            cap,
            &json!({"ffx_rust_commit": env!("FFX_RUST_COMMIT"),
        "state_api_version": ffx_state::API_VERSION, "library_version": env!("CARGO_PKG_VERSION")}),
        )
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_start(
    dir: *const c_char,
    documents: *const c_char,
    error: *mut c_char,
    cap: u32,
) -> *mut Game {
    let result = catch_unwind(AssertUnwindSafe(|| unsafe {
        Game::start(string(dir)?, string(documents)?)
    }))
    .unwrap_or_else(|_| Err("panic on native start".into()));
    match result {
        Ok(g) => {
            unsafe { write_text(error, cap, "") };
            Box::into_raw(Box::new(g))
        }
        Err(e) => {
            unsafe { write_error(error, cap, &e) };
            ptr::null_mut()
        }
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_stop(g: *mut Game, timeout: f64) -> i32 {
    if g.is_null() {
        return 0;
    }
    let stopped = unsafe { with_game(g, |g| g.stop(timeout)) };
    // The execution thread retains its own Arcs. On timeout, dropping its
    // JoinHandle detaches it; guest state is not freed under live threads.
    drop(unsafe { Box::from_raw(g) });
    if stopped { 1 } else { -1 }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_is_running(g: *mut Game) -> i32 {
    unsafe { with_game(g, |g| i32::from(g.running())) }
}

macro_rules! text_export {
    ($name:ident, $f:expr) => {
        #[unsafe(no_mangle)]
        pub unsafe extern "C" fn $name(g: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
            if g.is_null() {
                return unsafe { write_error(buf, cap, "no game handle") };
            }
            unsafe { with_game(g, |g| write_text(buf, cap, &($f)(g))) }
        }
    };
}
text_export!(ffxu_last_error, |g: &Game| g.last_error());
text_export!(ffxu_state, |g: &Game| {
    g.sample();
    g.state().to_string()
});
// The host's main-thread timing since the last call (updates, update and flip ms, the main thread's busy, wait and
// sleep ms per update), then a new window: a diagnostic for what holds the game's speed back.
text_export!(ffxu_timing, |g: &Game| g.shared().map(|s| s.clock.timing()).unwrap_or_default());

fn update(bytes: Option<&std::sync::Arc<Vec<u8>>>) -> i64 {
    bytes
        .and_then(|b| b.get(8..12))
        .and_then(|b| b.try_into().ok())
        .map_or(-1, |b| i64::from(u32::from_le_bytes(b)))
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_snapshots_held(
    g: *mut Game,
    prev: *mut Buf,
    curr: *mut Buf,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    if g.is_null() || prev.is_null() || curr.is_null() {
        return unsafe { write_error(buf, cap, "missing game handle or snapshot output") };
    }
    unsafe {
        with_game(g, |g| {
            g.sample();
            let e = crate::snapshots::global().encoded();
            let u = update(e.current.as_ref());
            let p = update(e.previous.as_ref());
            let timestamp_usec = g.snapshot_timestamp_usec(e.age, u >= 0);
            let meta = json!({"update": u, "prev_update": p, "previous_update": p,
            "timestamp_usec": timestamp_usec, "age": e.age, "interval": e.interval});
            prev.write(
                e.previous
                    .as_ref()
                    .map_or_else(Buf::default, |b| Buf::from_slice(b)),
            );
            curr.write(
                e.current
                    .as_ref()
                    .map_or_else(Buf::default, |b| Buf::from_slice(b)),
            );
            g.snapshots = Some(e);
            write_json(buf, cap, &meta)
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_snapshots(
    g: *mut Game,
    prev: *mut Buf,
    curr: *mut Buf,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    unsafe { ffxu_snapshots_held(g, prev, curr, buf, cap) }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_snapshot_update(g: *mut Game) -> i64 {
    if g.is_null() {
        return -1;
    }
    unsafe { with_game(g, |_| crate::snapshots::global().update()) }
}

/// The game's ticks (`Sg_MainLoop` calls, 30 a second at 1×) so far, or -1 without a game. The same counter the
/// snapshot tick marks record (B408's FPS HUD ticks/s card reads it every display frame, so it must not parse).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_snapshot_tick(g: *mut Game) -> i64 {
    if g.is_null() {
        return -1;
    }
    unsafe { with_game(g, |_| i64::from(crate::media::updates())) }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_battle(
    g: *mut Game,
    field: i64,
    group: i64,
    formation: i64,
) -> i32 {
    unsafe {
        with_game(g, |g| {
            let (Ok(field), Ok(group), Ok(formation)) = (
                u16::try_from(field),
                u8::try_from(group),
                u8::try_from(formation),
            ) else {
                return i32::from(g.fail("battle arguments out of range"));
            };
            i32::from(g.request(Request::Battle {
                field,
                group,
                formation,
            }))
        })
    }
}
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_set_battle_party(g: *mut Game, party: *const u8, len: u32) -> i32 {
    unsafe {
        with_game(g, |g| {
            if len != 8 || party.is_null() {
                return i32::from(g.fail("expected eight battle party slots"));
            }
            i32::from(g.set_battle_party(party.cast::<[u8; 8]>().read()))
        })
    }
}
/// Lane B178: Firestrike on the equipped weapons of the `len` characters in
/// `chrs` (save indices), for the weapon-fire self-check only (refused
/// otherwise). Queued for the next update, so it is in place for a battle
/// requested after it.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_selfcheck_give_firestrike(g: *mut Game, chrs: *const u8, len: u32) -> i32 {
    unsafe {
        with_game(g, |g| {
            if chrs.is_null() || len == 0 || len > 8 {
                return i32::from(g.fail("expected one to eight characters"));
            }
            let list = std::slice::from_raw_parts(chrs, len as usize)
                .iter()
                .map(|&c| u32::from(c))
                .collect();
            i32::from(g.give_firestrike_for_self_check(list))
        })
    }
}
/// The self-check's full Overdrive gauge for party actor `actor` at the
/// battle's first turn menu (lane B21); refused outside a self-check.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_selfcheck_full_gauge(g: *mut Game, actor: u32) -> i32 {
    unsafe { with_game(g, |g| i32::from(g.fill_gauge_for_self_check(actor))) }
}
/// Self-check only: unlocks all four of Wakka's Slots commands
/// (`0x3074..=0x3077`) in `g_SaveData`; refused outside `--selftest-overdrive`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_selfcheck_unlock_wakka_reels(g: *mut Game) -> i32 {
    unsafe { with_game(g, |g| i32::from(g.unlock_wakka_reels_for_self_check())) }
}
/// Lane B383 (self-check only): sets `SAVE_MENU` bit `0x800` (Aeons: Normal) so
/// developer saves play full summon intros; refused unless both `--bench` and `--bench-full-summons` are active.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_selfcheck_full_summons(g: *mut Game) -> i32 {
    unsafe { with_game(g, |g| i32::from(g.enable_full_summons_for_self_check())) }
}
/// Development only (lane B310): enables `ffxu_request_battle_win` for the game
/// the next `ffxu_start` creates (one-shot: that start takes it). Without it
/// every request is refused, so release builds cannot force battle wins.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_enable_dev_battle_win() {
    crate::game::enable_dev_battle_win();
}
/// Developer shortcut (lane B92, gated by lane B310): ends the active battle as
/// a victory through the game's own end-of-battle path
/// (`Native_7034_BtlSetEndForced(2)`). Refused unless enabled at start.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_battle_win(g: *mut Game) -> i32 {
    unsafe { with_game(g, |g| i32::from(g.request_battle_win())) }
}
/// Lane B565: ends the active battle as the party falling (`END_FORCED` 1).
/// Refused unless development battle wins were enabled at start and the
/// process was started with `--selftest-wipe`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_battle_lose(g: *mut Game) -> i32 {
    unsafe { with_game(g, |g| i32::from(g.request_battle_lose())) }
}
/// Development only (lane B530): enables Lua-eval memory access for the game the next
/// `ffxu_start` creates (one-shot: that start takes it). Without it every eval memory
/// read/write is refused, so release builds cannot probe or poke the game.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_enable_dev_eval() {
    crate::game::enable_dev_eval();
}
/// Lua eval (lane B530): this game's image base, for rebasing `ffx.sym` addresses.
/// 0 without dev eval (fail-closed).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_eval_base(g: *mut Game) -> u32 {
    unsafe {
        with_game(g, |g| {
            if g.dev_eval_enabled() {
                ffx_bridge::IMAGE_BASE
            } else {
                0
            }
        })
    }
}
/// Lua eval (lane B530): reads up to 4096 bytes at `addr` into `buf` (cap bytes).
/// Returns the count copied, or -1 on a refusal (the reason is `ffxu_last_error`): no
/// dev eval, over 4096 bytes, outside the game image, or a range that is not mapped.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_eval_read(g: *mut Game, addr: u32, buf: *mut u8, cap: u32) -> i32 {
    if g.is_null() || buf.is_null() {
        return -1;
    }
    let n = (cap as usize).min(crate::game::EVAL_MAX_BYTES);
    let out = unsafe { std::slice::from_raw_parts_mut(buf, n) };
    match unsafe { with_game(g, |g| g.eval_memory_read(addr, out)) } {
        Some(copied) => i32::try_from(copied).unwrap_or(-1),
        None => -1,
    }
}
/// Lua eval (lane B530): queues a write of 1..4096 bytes at `addr` on the game thread
/// at its frame boundary; while a pause is asked for, the game thread applies it on the
/// parked frame and no update runs for it (lane B545). Returns 1 when queued, 0 when
/// refused now (dev eval off, the length, or the address outside the game image; see
/// `ffxu_last_error`). The outcome, a refusal of an unmapped range included, is read with
/// `ffxu_eval_write_result`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_eval_write(g: *mut Game, addr: u32, data: *const u8, len: u32) -> i32 {
    if g.is_null() || data.is_null() || (len as usize) > crate::game::EVAL_MAX_BYTES {
        return 0;
    }
    let bytes = unsafe { std::slice::from_raw_parts(data, len as usize) }.to_vec();
    unsafe { with_game(g, |g| i32::from(g.eval_memory_write(addr, bytes))) }
}
// Lua eval (lane B530): the outcome of the write `ffxu_eval_write` queued, once the game
// thread reached its frame boundary: "eval write: N bytes @0x... old=... new=..." or "eval
// write refused: ...". Empty until then, and for no write at all. Text convention, as
// ffxu_last_error, except that the outcome is taken only when `cap` holds it whole: a caller
// answered with a longer length asks again, and must find it still there.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_eval_write_result(g: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
    if g.is_null() {
        return unsafe { write_error(buf, cap, "no game handle") };
    }
    unsafe { with_game(g, |g| write_text(buf, cap, &g.take_eval_write_result(cap))) }
}
/// Lane B148 (load anywhere): ends the active battle as an escape through the
/// game's own end-of-battle path, so that a load can follow in the field. The
/// outcome arrives in `ffxu_request_results` ("battle leave: ...").
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_battle_leave(g: *mut Game) -> i32 {
    unsafe { with_game(g, |g| i32::from(g.request_battle_leave())) }
}
/// Lane B434: a load's way out of a battle that stays busy (a command that
/// never ends): ends it at once through the game's own soft-reset end path
/// with `END_KIND` 5 (back to the field) at the next frame boundary, when the
/// game's soft-reset gates allow it (`battle::force_end_rule`). The outcome
/// arrives in `ffxu_request_results` ("battle force end: ...").
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_battle_force_end(g: *mut Game) -> i32 {
    unsafe {
        with_game(g, |g| {
            crate::overdrive_sync::leave(); // lane mp-overdrive: as the leave before it
            i32::from(g.enqueue_boundary_job(|exec| {
                let still = crate::summon_trace::still_updates();
                let now = exec.shared().clock.frame();
                crate::battle_sync::leaving(&mut exec.mem(), now, |m| crate::battle::force_end_battle(m, still))
            }))
        })
    }
}
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_devsave(g: *mut Game, n: i64) -> i32 {
    unsafe {
        with_game(g, |g| {
            let Ok(n @ 1..=110) = i32::try_from(n) else {
                return i32::from(g.fail("developer save must be 1..110"));
            };
            i32::from(g.request(Request::DevSave(n)))
        })
    }
}
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_map_jump(g: *mut Game, map: i32, entrance: i32) -> i32 {
    unsafe { with_game(g, |g| i32::from(g.request_map_jump(map, entrance))) }
}
/// Cheap pre-check for `ffxu_request_map_jump` (lane B66): returns 0 (empty string) when a jump to
/// `(map, entrance)` is allowed now, or the UTF-8 byte length of the refusal reason when refused.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_map_jump_check(
    g: *mut Game,
    map: i32,
    entrance: i32,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    if g.is_null() {
        return unsafe { write_error(buf, cap, "no game handle") };
    }
    unsafe {
        with_game(g, |g| {
            let reason = g.check_map_jump(map, entrance).unwrap_or_default();
            write_text(buf, cap, &reason)
        })
    }
}
/// Static native refusal map for all room ids `0..ROOM_COUNT` as JSON `{"3":"...",...}` (lane B137).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_map_jump_refused_rooms(buf: *mut c_char, cap: u32) -> i32 {
    catch_unwind(AssertUnwindSafe(|| unsafe {
        write_text(buf, cap, &crate::map_jump::refused_rooms_json())
    }))
    .unwrap_or(-1)
}
/// Live save-file fields for the room graph (visited/current/story/airship destinations) as JSON
/// (lane B137). Returns 0 when the game has not booted yet.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_room_graph_save_state(
    g: *mut Game,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    if g.is_null() {
        return unsafe { write_error(buf, cap, "no game handle") };
    }
    unsafe {
        with_game(g, |g| {
            let text = g.room_graph_save_state().unwrap_or_default();
            write_text(buf, cap, &text)
        })
    }
}
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_results(g: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
    if g.is_null() {
        return unsafe { write_error(buf, cap, "no game handle") };
    }
    unsafe {
        with_game(g, |g| {
            let Ok(mut q) = g.results.lock() else {
                return write_error(buf, cap, "request queue is unavailable");
            };
            let text = serde_json::to_string(&*q).expect("array of strings");
            let n = write_text(buf, cap, &text);
            if n >= 0 && !buf.is_null() && (cap as usize) > text.len() {
                q.clear();
            }
            n
        })
    }
}
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_set_speed(g: *mut Game, speed: f64) -> f64 {
    unsafe { with_game(g, |g| g.set_speed(speed)) }
}
/// Allows the game mix's time-stretch at speeds other than 1× (the default) or turns it off, so the mix plays as it is
/// at every speed. Process-wide; returns the setting.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_audio_set_stretch(on: i32) -> i32 {
    crate::stretch::set_enabled(on != 0);
    i32::from(crate::stretch::enabled())
}
/// The game's mix one bus at a time (the default; B24) or summed and stretched as a whole (B18 slice 2). Process-wide;
/// returns the setting.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_audio_set_buses(on: i32) -> i32 {
    crate::buses::set_enabled(on != 0);
    // lane B470: the game's own settings levels follow the mode (100 while FFXU's mix applies the player's)
    crate::media::levels_mode_changed();
    i32::from(crate::buses::enabled())
}
/// Plays bus 0 (music) or 1 (ambience) in real time (1, the default) or at the game's speed (0); -1 for another bus.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_audio_set_realtime(bus: i32, on: i32) -> i32 {
    let Ok(b) = usize::try_from(bus) else { return -1 };
    if crate::buses::set_realtime(b, on != 0) { i32::from(crate::buses::realtime(b)) } else { -1 }
}
/// Test capture: writes `seconds` of each bus's input and the summed output, raw interleaved stereo f32 at 48 kHz,
/// into the folder `dir` (`music.f32`, ..., `out.f32`). Returns 1 when it started.
///
/// # Safety
/// `dir` is a NUL-terminated UTF-8 string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_audio_bus_dump(dir: *const c_char, seconds: f64) -> i32 {
    boundary(0, || {
        let Ok(dir) = (unsafe { string(dir) }) else { return 0 };
        i32::from(crate::buses::dump::start(std::path::Path::new(&dir), seconds).is_ok())
    })
}
/// How far the heard sound is behind the game's mixer, in seconds of the mix (the native queue and the time-stretch,
/// not Unity's own buffer), and in `rate` (when not null) the rate the mix is stretched at now (1: as it is): a stock
/// movie's picture is shown that much behind the game's movie frame, at that rate (the heard sound is its clock). Cheap
/// (no JSON); 0 and 1 before the output runs.
///
/// # Safety
/// `rate` is null or points to a writable `f64`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_audio_heard_behind(rate: *mut f64) -> f64 {
    let (behind, r) = BRIDGE
        .get()
        .map_or((0.0, 1.0), |b| (b.audio.heard_behind() / f64::from(crate::platform::AUDIO_RATE), b.audio.stretch_rate()));
    if !rate.is_null() {
        // SAFETY: the caller passes null or a writable f64
        unsafe { rate.write(r) };
    }
    behind
}
/// The player's pause (the Esc menu) holds the game's sound where it is (1) or lets it go on (0): every voice, the
/// music and a movie's stream stop in place and resume from there. Returns 1 when the output was there to hold.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_audio_set_paused(on: i32) -> i32 {
    BRIDGE.get().map_or(0, |b| {
        b.audio.set_paused(on != 0);
        1
    })
}

/// Per-bus pause mask (lane B356): bit `b` (`buses::MUSIC..buses::MOVIE`) holds bus `b` in place (5 ms fade out,
/// nothing taken or mixed while held, 5 ms fade in on resume) while unpaused buses continue without dipping.
/// Returns 1 when the audio bridge exists.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_audio_set_paused_buses(mask: u32) -> i32 {
    BRIDGE.get().map_or(0, |b| {
        b.audio.set_paused_buses(mask);
        1
    })
}

/// The manager movie's sound as heard (movie seconds; -1: no sound track, -2: not playing yet) and in `rate` (if not
/// null) the mix's stretch rate now.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_movie_heard(rate: *mut f64) -> f64 {
    let (heard, r) = BRIDGE.get().map_or((crate::media::MovieHeard::NoSound, 1.0), |b| {
        (crate::media::movie_heard(b.audio.heard_frames()), b.audio.stretch_rate())
    });
    if !rate.is_null() {
        // SAFETY: the caller passes null or a writable f64
        unsafe { rate.write(r) };
    }
    match heard {
        crate::media::MovieHeard::NoSound => -1.0,
        crate::media::MovieHeard::NotYet => -2.0,
        crate::media::MovieHeard::At(f) => f / f64::from(crate::platform::AUDIO_RATE),
    }
}
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_speed(g: *mut Game) -> f64 {
    unsafe { with_game(g, |g| g.speed()) }
}
/// The speed the game runs at now: [`ffxu_speed`] (what was asked), or a full-screen movie's cap below it (B18).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_speed_running(g: *mut Game) -> f64 {
    unsafe { with_game(g, |g| g.running_speed()) }
}

/// Process-wide menu directional hold-repeat speed preset (0 Normal, 1 Fast, 2 Fastest; lane B359).
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_set_menu_repeat_speed(preset: i32) -> i32 {
    crate::input_timing::set_repeat_speed(preset)
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_set_paused(g: *mut Game, on: i32) -> i32 {
    unsafe { with_game(g, |g| i32::from(g.set_paused(on != 0))) }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_is_paused(g: *mut Game) -> i32 {
    unsafe { with_game(g, |g| i32::from(g.is_paused())) }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_step(g: *mut Game, updates: u32) -> i32 {
    unsafe { with_game(g, |g| i32::from(g.step(updates))) }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_set_fast(g: *mut Game, on: i32) -> i32 {
    unsafe { with_game(g, |g| i32::from(g.set_fast(on != 0))) }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_scan_input(g: *mut Game, scan: i64, down: i32) {
    unsafe {
        with_game(g, |g| {
            if let Some(scan) = crate::keys::scan_code(scan) {
                g.bridge.key(scan, down != 0);
            }
        })
    }
}
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_mouse_input(g: *mut Game, event: *const Mouse) {
    unsafe {
        with_game(g, |g| {
            if let Some(e) = event.as_ref() {
                match e.kind {
                    0 => g.bridge.mouse_motion(e.dx, e.dy, e.x, e.y),
                    1 if (1..=5).contains(&e.button) => g
                        .bridge
                        .mouse_button((e.button - 1) as usize, e.pressed != 0),
                    2 => g.bridge.mouse_wheel(e.dy),
                    _ => {}
                }
            }
        })
    }
}
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_mouse_exited(g: *mut Game) {
    unsafe { with_game(g, |g| g.bridge.mouse_left()) }
}
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_set_window(
    g: *mut Game,
    size: *const Vec2i,
    screen: *const Vec2i,
    origin: *const Vec2i,
) {
    unsafe {
        with_game(g, |g| {
            if let (Some(s), Some(o)) = (screen.as_ref(), origin.as_ref()) {
                g.bridge.set_screen((s.x, s.y), (o.x, o.y));
            }
            if let Some(s) = size.as_ref() {
                g.bridge.resize(s.x, s.y);
            }
        })
    }
}
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_set_focus(g: *mut Game, focused: i32) {
    unsafe { with_game(g, |g| g.bridge.set_focus(focused != 0)) }
}
/// Lane B69: the window is minimized (1) or shown (0). From the next frame
/// boundary on, a hidden frame skips the game's draw work for the null
/// device (`crate::hidden`); the game, its clock and its sound run on.
/// Returns 1 when accepted, 0 without a game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_set_hidden(g: *mut Game, on: i32) -> i32 {
    unsafe {
        with_game(g, |g| {
            let can_wait = g.running() && !g.is_pause_held();
            crate::hidden::set_hidden_wait(on != 0, can_wait);
            1
        })
    }
}

/// Lane B129: non-blocking restore readiness (1 when fresh post-restore effects
/// are published or no restore is pending, 0 while the first shown frame is still
/// running on the game thread). Never sleeps.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_hidden_restore_ready(g: *mut Game) -> i32 {
    unsafe {
        if g.is_null() {
            return 1;
        }
        with_game(g, |g| {
            if !g.running() || g.is_pause_held() || crate::hidden::restore_ready() {
                1
            } else {
                0
            }
        })
    }
}

/// Lane B69: what the hidden flag did so far, as JSON (`asked`, `frame`:
/// whether the frame running now is hidden, `frames` run hidden, and the
/// calls skipped: `fills`, `meshes`, `shadows`).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_hidden_state(g: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
    let text = unsafe {
        with_game(g, |_| {
            let c = crate::hidden::counts();
            serde_json::json!({
                "asked": crate::hidden::asked(), "frame": crate::hidden::frame_hidden(),
                "frames": c.frames, "fills": c.fills, "meshes": c.meshes, "shadows": c.shadows,
            })
            .to_string()
        })
    };
    unsafe { write_text(buf, cap, &text) }
}
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_set_poll_pads(_g: *mut Game, _on: i32) {}
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_pad_state(g: *mut Game, index: i32, state: *const PadState) {
    unsafe {
        with_game(g, |g| {
            if let (Ok(i), Some(p)) = (usize::try_from(index), state.as_ref())
                && i < PADS
            {
                g.bridge.put_pad(
                    i,
                    p.packet_number,
                    Some(Pad {
                        buttons: p.buttons,
                        left_trigger: p.left_trigger,
                        right_trigger: p.right_trigger,
                        thumbs: p.thumbs,
                    }),
                );
            }
        })
    }
}
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_pad_removed(g: *mut Game, index: i32) {
    unsafe {
        with_game(g, |g| {
            if let Ok(i) = usize::try_from(index) {
                g.bridge.put_pad(i, 0, None);
            }
        })
    }
}
#[repr(C)]
#[derive(Default)]
pub struct PadVibration {
    pub low_frequency: u16,
    pub high_frequency: u16,
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_pad_vibration(
    g: *mut Game,
    index: i32,
    out: *mut PadVibration,
) -> i32 {
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out = PadVibration::default();
    unsafe {
        with_game(g, |g| {
            let Some([low_frequency, high_frequency]) = usize::try_from(index)
                .ok()
                .and_then(|i| g.bridge.pad_vibration(i))
            else {
                return 0;
            };
            *out = PadVibration {
                low_frequency,
                high_frequency,
            };
            1
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_audio_pull(g: *mut Game, dst: *mut f32, frames: i32) -> i32 {
    // Never dereference Game here; it may be mutably borrowed on Unity's main thread.
    unsafe { crate::audio::pull((!g.is_null()).then(|| BRIDGE.get()).flatten(), dst, frames) }
}

#[cfg(test)]
mod tests;
