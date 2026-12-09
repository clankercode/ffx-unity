// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU: C ABI for optional full-party AP share.
//
// Header block: native/include/ffx_unity_ap_share.h.

use crate::game::Game;

/// Enables (1) or disables (0, default) AP share. Safe with NULL `g`.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_set_ap_share(_: *mut Game, enabled: i32) {
    crate::ap_share::set_enabled(enabled != 0);
}

/// Returns 1 when AP share is enabled, 0 when disabled (default).
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_ap_share() -> i32 {
    i32::from(crate::ap_share::enabled())
}
