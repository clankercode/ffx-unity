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

/// Copies AP toward the next Sphere Level and required AP (`MsGetNextAP`) for all 8 playable characters into `out`
/// (`cap` at least 8). Returns 8 when the game is running and `PLY_ROM` is mapped, else 0. Allocation-free.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_party_ap_progress(
    g: *mut Game,
    out: *mut crate::status_overdrive::PartyApEntry,
    cap: u32,
) -> u32 {
    if out.is_null() || (cap as usize) < crate::status_overdrive::PARTY_AP_COUNT {
        return 0;
    }
    let entries = unsafe {
        with_game(g, |g| {
            g.shared()
                .and_then(|shared| crate::status_overdrive::read_party_ap_progress(shared.arena()))
        })
    };
    let Some(entries) = entries else {
        return 0;
    };
    // SAFETY: the caller passes at least `PARTY_AP_COUNT` writable entries.
    unsafe {
        std::ptr::copy_nonoverlapping(entries.as_ptr(), out, entries.len());
    }
    crate::status_overdrive::PARTY_AP_COUNT as u32
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn party_ap_abi_rejects_null_game_null_out_and_short_cap() {
        let mut buf = [crate::status_overdrive::PartyApEntry::default();
            crate::status_overdrive::PARTY_AP_COUNT];
        let fake_game = std::ptr::dangling_mut::<Game>();
        // SAFETY: null game is guarded by with_game; null out and short cap return 0 before touching `g`.
        unsafe {
            assert_eq!(
                ffxu_party_ap_progress(std::ptr::null_mut(), buf.as_mut_ptr(), buf.len() as u32),
                0
            );
            assert_eq!(
                ffxu_party_ap_progress(
                    fake_game,
                    std::ptr::null_mut(),
                    crate::status_overdrive::PARTY_AP_COUNT as u32,
                ),
                0
            );
            assert_eq!(
                ffxu_party_ap_progress(
                    fake_game,
                    buf.as_mut_ptr(),
                    (crate::status_overdrive::PARTY_AP_COUNT - 1) as u32,
                ),
                0
            );
            assert_eq!(ffxu_party_ap_progress(fake_game, buf.as_mut_ptr(), 0), 0);
        }
    }
}
