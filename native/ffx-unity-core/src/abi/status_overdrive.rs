// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B162, status-page): the C ABI of `crate::status_overdrive`.
//
// Header block: native/include/ffx_unity_status_overdrive.h.

use super::{Buf, with_game};
use crate::game::Game;

/// Copies the newest update's Status page state record ("FXST", version 1) into
/// a held buffer on `g` and returns 1 while Status is open, or 0 without a game
/// or while Status is closed (`*out` is cleared).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_status_state(g: *mut Game, out: *mut Buf) -> i32 {
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out = Buf::default();
    unsafe {
        with_game(g, |g| {
            if !crate::status_overdrive::is_status_open() {
                g.status_page.clear();
                return 0;
            }
            let state = crate::status_overdrive::status_state();
            if (state.flags & crate::status_overdrive::ST_FLAG_OPEN) == 0 {
                g.status_page.clear();
                return 0;
            }
            g.status_page = crate::status_overdrive::encode_status(&state);
            *out = Buf::from_slice(&g.status_page);
            i32::from(!out.ptr.is_null())
        })
    }
}

/// Copies the newest update's Overdrive page state record ("FXOL", version 1)
/// into a held buffer on `g` and returns 1 while Overdrive is open, or 0
/// without a game or while Overdrive is closed (`*out` is cleared).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_overdrive_menu_state(g: *mut Game, out: *mut Buf) -> i32 {
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out = Buf::default();
    unsafe {
        with_game(g, |g| {
            if !crate::status_overdrive::is_overdrive_open() {
                g.overdrive_menu.clear();
                return 0;
            }
            let state = crate::status_overdrive::overdrive_state();
            if (state.flags & crate::status_overdrive::OD_FLAG_OPEN) == 0 {
                g.overdrive_menu.clear();
                return 0;
            }
            g.overdrive_menu = crate::status_overdrive::encode_overdrive(&state);
            *out = Buf::from_slice(&g.overdrive_menu);
            i32::from(!out.ptr.is_null())
        })
    }
}
