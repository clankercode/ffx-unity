// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B48, sensor): C ABI of `crate::sensor`.
//
// Header block: native/include/ffx_unity_battle.h.

//! The Sensor and Scan (Libra) state of the newest battle update.
use super::{Buf, with_game};
use crate::game::Game;
use std::sync::Mutex;

/// The bytes the last `ffxu_battle_sensor` handed out.
static HELD: Mutex<Vec<u8>> = Mutex::new(Vec::new());

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sensor(g: *mut Game, out: *mut Buf) -> i32 {
    // SAFETY: the caller supplies a writable result pointer, or null.
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out = Buf::default();
    unsafe {
        with_game(g, |_| {
            let Ok(mut held) = HELD.lock() else { return 0 };
            *held = crate::sensor::encode(&crate::sensor::state());
            *out = Buf::from_slice(&held);
            i32::from(!out.ptr.is_null())
        })
    }
}

/// Enables (1) or disables (0, default) always-on Sensor (display-only, nothing
/// written to game memory). Safe with NULL `g`.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_set_always_sensor(_: *mut Game, enabled: i32) {
    crate::sensor::set_always_sensor(enabled != 0);
}

/// Returns 1 when always-on Sensor is enabled, 0 when disabled (default).
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_always_sensor() -> i32 {
    i32::from(crate::sensor::always_sensor())
}
