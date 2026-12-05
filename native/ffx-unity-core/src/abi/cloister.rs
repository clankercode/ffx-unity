// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B33, cloister-skip): C ABI of `crate::cloister`.
//
// Header block: native/include/ffx_unity_cloister.h.

//! Cloister of Trials skip state and requests.
use super::with_game;
use crate::game::Game;

/// Copies the latest Cloister of Trials record ("FXCL", 64 bytes) into `out`
/// (`cap` at least 64). Returns 64, or 0 without a game or buffer.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_cloister_state(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::cloister::BYTES {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            let b = crate::cloister::encode(&crate::cloister::record());
            // SAFETY: the caller passes at least `cap` writable bytes.
            std::ptr::copy_nonoverlapping(b.as_ptr(), out, b.len());
            i32::try_from(b.len()).unwrap_or(0)
        })
    }
}

/// Queues a Cloister of Trials skip on the game thread at the next update boundary.
/// `take_prize != 0` opens the Destruction Sphere chest first. Returns 1 when queued.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_cloister_start(g: *mut Game, take_prize: i32) -> i32 {
    unsafe {
        with_game(g, |g| {
            let take = take_prize != 0;
            i32::from(g.enqueue_boundary_job(move |exec| {
                crate::cloister::start_on_boundary(exec, take)
            }))
        })
    }
}

/// Cancels an active Cloister of Trials skip. Returns 1 if one was running.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_cloister_cancel(g: *mut Game) -> i32 {
    unsafe { with_game(g, |_| i32::from(crate::cloister::cancel())) }
}

/// Clears a completed or stopped cloister skip status back to Idle.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_cloister_clear(g: *mut Game) -> i32 {
    unsafe {
        with_game(g, |_| {
            crate::cloister::clear_result();
            1
        })
    }
}
