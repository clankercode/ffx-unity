// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane mp-overdrive, mod API 64): the C ABI of `crate::overdrive_sync`.
//
// Header block: native/include/ffx_unity_core.h.

//! An Overdrive's mini-game in a shared battle.
use super::with_game;
use crate::game::Game;
use crate::overdrive_sync::{self as sync, BRND_WORDS, EVENTS, Event, Outcome, SYMBOLS, Status};

/// Arms the sync (`on` not 0) for battles that start from now on, a window waiting at most `timeout_ms` for its
/// result (0: 60 s), or ends it: what is held is let go of. 1 when done; 0 without a game (arming only) or for a
/// timeout outside 1 s to 10 min.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_overdrive_sync_arm(g: *mut Game, on: i32, timeout_ms: u32) -> i32 {
    if on == 0 {
        sync::disarm();
        return 1;
    }
    unsafe { with_game(g, |_| i32::from(sync::arm(timeout_ms))) }
}

/// Who plays the windows that open from now on: `FFXU_OVERDRIVE_ROLE_*`. 1, or 0 for another number.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_overdrive_sync_set_role(g: *mut Game, role: u32) -> i32 {
    unsafe { with_game(g, |_| i32::from(sync::set_role(role))) }
}

/// The characters this game's player commands, a bit each (0..=6). 1, or 0 for a bit past them.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_overdrive_sync_set_local_actors(g: *mut Game, mask: u32) -> i32 {
    unsafe { with_game(g, |_| i32::from(sync::set_local_actors(mask))) }
}

/// The frontend is there: said every frame, the paused ones too. After 10 s without it the sync ends.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_overdrive_sync_heartbeat(g: *mut Game) -> i32 {
    unsafe {
        with_game(g, |_| {
            sync::heartbeat();
            1
        })
    }
}

/// This battle is shared no longer: what is held is let go of, and the rest of it is played as ever. The sync stays
/// armed for the next one. Always 1.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_overdrive_sync_release(_g: *mut Game) -> i32 {
    sync::leave();
    1
}

/// Another player's result for window `seq` of Tidus (0), Auron (2) or Lulu (5): `FFXU_OVERDRIVE_TAKEN`, or why not.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_overdrive_sync_inject_limit(
    g: *mut Game,
    battle: u32,
    chr: u32,
    seq: i32,
    count: i32,
    x: f32,
    y: f32,
) -> i32 {
    unsafe { with_game(g, |_| sync::inject(battle, chr, seq, Outcome::limit(chr, count, x, y))) }
}

/// The same for Wakka's reels (`chr` 4): 12 symbols, the time left and the limit, 68 `brnd` words.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_overdrive_sync_inject_reel(
    g: *mut Game,
    battle: u32,
    chr: u32,
    seq: i32,
    symbols: *const u8,
    time: f32,
    start: f32,
    brnd: *const u32,
) -> i32 {
    if symbols.is_null() || brnd.is_null() {
        return sync::INVALID;
    }
    unsafe {
        // SAFETY: the caller passes 12 readable bytes and 68 readable words.
        let symbols = symbols.cast::<[u8; SYMBOLS]>().read_unaligned();
        let brnd = brnd.cast::<[u32; BRND_WORDS]>().read_unaligned();
        with_game(g, |_| sync::inject(battle, chr, seq, Outcome::reel(chr, symbols, time, start, brnd)))
    }
}

/// Where the sync stands. 1 when written, 0 without a game or for a null `out`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_overdrive_sync_status(g: *mut Game, out: *mut Status) -> i32 {
    if out.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            out.write(sync::status());
            1
        })
    }
}

/// Copies up to `max` events with `id` after `after` into `out`, oldest first, without allocating; `lost` (may be
/// null) gets how many after `after` the ring no longer has. The events copied (0: none, or no game), -1 for a null
/// `out`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_overdrive_sync_events(
    g: *mut Game,
    after: u64,
    out: *mut Event,
    max: u32,
    lost: *mut u64,
) -> i32 {
    if out.is_null() {
        return -1;
    }
    unsafe {
        with_game(g, |_| {
            let room = (max as usize).min(EVENTS);
            // SAFETY: the caller passes room for `max` events.
            let (n, gone) = sync::events_into(after, std::slice::from_raw_parts_mut(out, room));
            if !lost.is_null() {
                lost.write(gone);
            }
            n as i32
        })
    }
}
