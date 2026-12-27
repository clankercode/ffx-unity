// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B476, menu-cursor-sound): C ABI for the game's cursor sound.
//
// Header block: native/include/ffx_unity_cursor_sound.h.

use super::{boundary, with_game};
use crate::game::Game;

/// Lane B476: the game's cursor sound is not started for the next few game updates
/// (`cursor_sound::QUIET_UPDATES`): FFXU has begun to feed a tap that is an extra one of a walk it makes for
/// the player. The window ends by itself, whether or not FFXU says anything more, so nothing stays muted.
/// Safe with NULL `g`.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_cursor_sound_quiet(g: *mut Game) {
    unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared() else {
                return;
            };
            crate::cursor_sound::ask_quiet(shared.clock.frame());
        });
    }
}

/// Lane B476: since the game started, the cursor sounds queued (`played`), the ones not queued inside a quiet
/// window (`dropped`), and the quiet windows asked (`asks`). Each pointer may be NULL. Safe with NULL `g`.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_cursor_sound_stats(
    _: *mut Game,
    played: *mut u32,
    dropped: *mut u32,
    asks: *mut u32,
) {
    boundary((), || {
        let (p, d, a) = crate::cursor_sound::stats();
        let clamp = |v: u64| u32::try_from(v).unwrap_or(u32::MAX);
        // SAFETY: each pointer is null or the caller's writable `uint32_t`.
        unsafe {
            if !played.is_null() {
                played.write(clamp(p));
            }
            if !dropped.is_null() {
                dropped.write(clamp(d));
            }
            if !asks.is_null() {
                asks.write(clamp(a));
            }
        }
    });
}
