// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B418, pause-menu-polish): the game's own pause transition, for the frontend's pause card.
//
// Header block: native/include/ffx_unity_core.h.

//! The game's pause (Start) fades its screen over a fixed number of updates:
//! `Pause_Enter` sets `g_PauseOn` = 1, `g_PauseFade` = 0x80 and the step to -4;
//! each `Pause_Update` adds the step and clamps at 0x40, so the pause is in
//! full after 16 updates. At 0x40 a Start press hides the screen and sets the
//! step to +4; 16 updates later the fade is back at 0x80 and `g_PauseOn` is
//! cleared. (ffx-rust `tolib::pause_enter` / `pause_update`.)
//!
//! The frontend draws its own card and glass over that transition. It takes
//! the game's value, published once per update at the frame boundary, rather
//! than timing a fade of its own, so the two match at every game speed.
use std::sync::atomic::{AtomicU32, Ordering};

use ffx_bridge::Mem as _;
use ffx_host::exec::Exec;

use super::with_game;
use crate::game::Game;

/// `g_PauseOn` (`0x01340828`): the game is paused (or still fading back out).
const PAUSE_ON: u32 = 0x0134_0828;
/// `g_PauseFade` (`0x01340838`): 0x80 none, 0x40 in full.
const PAUSE_FADE: u32 = 0x0134_0838;

/// The fade with nothing paused and in full (the game's own bounds).
const FADE_NONE: u32 = 0x80;
const FADE_FULL: u32 = 0x40;
/// How far the pause is in ([`depth`]), as last published (0 before the
/// first update).
static DEPTH: AtomicU32 = AtomicU32::new(0);

/// How far the pause is in, 0..=64: `0x80 - fade` while paused, 0 otherwise.
/// A fade outside the game's 0x40..=0x80 is clamped.
fn depth(on: u32, fade: u32) -> u32 {
    if on == 0 {
        return 0;
    }
    FADE_NONE - fade.clamp(FADE_FULL, FADE_NONE)
}

pub(crate) fn observe(exec: &mut Exec) {
    let mem = exec.mem();
    let on = u32::from(mem.read::<u32>(PAUSE_ON) != 0);
    let fade = mem.read::<u32>(PAUSE_FADE) & 0xff;
    DEPTH.store(depth(on, fade), Ordering::Release);
}

/// The newest update's pause depth, for the pause card's fade: 0 (none) to
/// 64 (in full), `0x80 - g_PauseFade` while `g_PauseOn`; the game steps it by
/// 4 an update, 16 updates each way. 0 without a running game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_pause_fade(g: *mut Game) -> u32 {
    unsafe {
        with_game(g, |g| {
            if g.running() {
                DEPTH.load(Ordering::Acquire)
            } else {
                0
            }
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn depth_follows_the_games_fade() {
        assert_eq!(depth(0, 0x80), 0);
        assert_eq!(depth(1, 0x80), 0);
        assert_eq!(depth(1, 0x7c), 4);
        assert_eq!(depth(1, 0x40), 64);
        // fading back out: g_PauseOn stays set until the fade is back at 0x80
        assert_eq!(depth(1, 0x44), 60);
        // not paused: nothing, whatever the stale fade
        assert_eq!(depth(0, 0x40), 0);
        // clamped to the game's bounds
        assert_eq!(depth(1, 0x20), 64);
        assert_eq!(depth(1, 0xff), 0);
    }

    /// The game's step per update (`g_PauseFadeStep` is -4 or +4).
    const FADE_STEP: u32 = 4;

    #[test]
    fn the_transition_is_sixteen_updates_each_way() {
        assert_eq!((FADE_NONE - FADE_FULL) / FADE_STEP, 16);
        // in: Pause_Enter's 0x80, then -4 an update to the 0x40 clamp
        let mut fade = FADE_NONE;
        let mut updates = 0;
        while depth(1, fade) < 64 {
            fade -= FADE_STEP;
            updates += 1;
        }
        assert_eq!(updates, 16);
    }
}
