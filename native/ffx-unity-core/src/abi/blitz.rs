// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B154, blitz-ui): the C ABI of `crate::blitz`.
//
// Header block: native/include/ffx_unity_blitz.h.

use super::with_game;
use crate::game::Game;

/// Copies the newest update's blitzball record ("FXBZ" v3, 848 bytes) into
/// `out` (`cap` at least 848) and returns 848 while a match or the team menus
/// (`bltz0200`, lane B180) run, or 0 without a game, without enough room, or
/// otherwise.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_blitz_state(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::blitz::BYTES {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            if !crate::blitz::is_active() {
                return 0;
            }
            let s = crate::blitz::state();
            if (s.flags & (crate::blitz::FLAG_ACTIVE | crate::blitz::FLAG_SETUP)) == 0 {
                return 0;
            }
            let encoded = crate::blitz::encode(&s);
            // SAFETY: the caller passes at least `cap` writable bytes.
            std::ptr::copy_nonoverlapping(encoded.as_ptr(), out, encoded.len());
            i32::try_from(encoded.len()).unwrap_or(0)
        })
    }
}

/// Lane B180: entry `entry` of the game's macro dictionary `dict` (26 the
/// blitzball players, 27 the techniques) as the game's encoded bytes, copied
/// with a closing 0 into `buf` when `cap` exceeds its length. Returns the
/// length, 0 when the dictionary isn't loaded or the entry is out of range, or
/// -1 without a game. Read at the update boundary like the record (both
/// dictionaries once, again when the game loads another); a miss asks the game
/// thread to read them at its next boundary (API 25, also outside a match).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_blitz_name(g: *mut Game, dict: u32, entry: u32, buf: *mut u8, cap: u32) -> i32 {
    if g.is_null() {
        return -1;
    }
    unsafe {
        with_game(g, |g| {
            let out = (!buf.is_null() && cap > 0).then(|| {
                // SAFETY: the caller passes at least `cap` writable bytes.
                std::slice::from_raw_parts_mut(buf, cap as usize)
            });
            let len = crate::blitz::copy_name(dict, entry, out);
            if len == 0 && g.shared().is_some() {
                // read at the next update boundary on the game thread, never here (the game may be loading it)
                crate::blitz::request_names();
            }
            i32::try_from(len).unwrap_or(-1)
        })
    }
}

// Lane B180: the wire record is the bytes `ffx_unity_blitz.h` and `BlitzState.WireBytes` (C#) read; v1's
// 384 bytes stay at its start and v2's 800 (lane B362: v3 adds the sleep block 800..848).
const _: () = assert!(crate::blitz::BYTES == 848 && crate::blitz::BYTES_V1 == 384 && crate::blitz::BYTES_V2 == 800);
// Lane B384: the blitz scorers wire record ("FXBS" v1) is fixed at 96 bytes.
const _: () = assert!(crate::blitz_scorers::BYTES == 96);
// Lane B389: the Set Techs menu wire record ("FXBT" v1) is fixed at 172 bytes.
const _: () = assert!(crate::blitz_tech_menu::BYTES == 172);

/// Lane B384: copies the newest update's blitzball top-scorers record ("FXBS" v1, 96 bytes) into
/// `out` (`cap` at least 96) and returns 96 while a Spira League or Yevon Cup tournament match or
/// team setup runs, or 0 without a game, without enough room, or outside a league/tournament.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_blitz_scorers(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::blitz_scorers::BYTES {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            if !crate::blitz_scorers::is_active() {
                return 0;
            }
            let s = crate::blitz_scorers::state();
            if s.competition == crate::blitz_scorers::COMP_NONE {
                return 0;
            }
            let encoded = crate::blitz_scorers::encode(&s);
            // SAFETY: the caller passes at least `cap` writable bytes.
            std::ptr::copy_nonoverlapping(encoded.as_ptr(), out, encoded.len());
            i32::try_from(encoded.len()).unwrap_or(0)
        })
    }
}

/// API 25: reads the save's Spira League or Yevon Cup top scorers on demand ("FXBS" v1, 96 bytes) into
/// `out` (`cap` at least 96) and returns 96, including on the main stadium menu and on the field whenever a
/// post-Luca save is loaded. `comp`: 0 auto, 1 league, 2 tournament. Returns 0 when unavailable or invalid.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_blitz_competition_scorers(g: *mut Game, comp: u32, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::blitz_scorers::BYTES || comp > 2 {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared() else {
                return 0;
            };
            let blitz = crate::blitz::is_active().then(crate::blitz::state);
            #[allow(clippy::cast_possible_truncation)] // checked <= 2
            let Some(s) = crate::blitz_scorers::read_competition(shared.arena(), comp as u8, blitz.as_ref()) else {
                return 0;
            };
            let encoded = crate::blitz_scorers::encode(&s);
            // SAFETY: the caller passes at least `cap` writable bytes.
            std::ptr::copy_nonoverlapping(encoded.as_ptr(), out, encoded.len());
            i32::try_from(encoded.len()).unwrap_or(0)
        })
    }
}

/// Lane B389: copies the newest update's Set Techs menu record ("FXBT" v1, 172 bytes) into `out`
/// (`cap` at least 172) and returns 172 while `bltz0200`'s Set Techs screens run, or 0 without a
/// game, without enough room, or outside Set Techs.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_blitz_tech_menu(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::blitz_tech_menu::BYTES {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            if !crate::blitz_tech_menu::is_active() {
                return 0;
            }
            let s = crate::blitz_tech_menu::state();
            if (s.flags & crate::blitz_tech_menu::FLAG_ACTIVE) == 0 {
                return 0;
            }
            let encoded = crate::blitz_tech_menu::encode(&s);
            // SAFETY: the caller passes at least `cap` writable bytes.
            std::ptr::copy_nonoverlapping(encoded.as_ptr(), out, encoded.len());
            i32::try_from(encoded.len()).unwrap_or(0)
        })
    }
}

/// Lane B283: turns auto Tech Copy on (1) or off (0, the default). With it on, FFXU holds the game's Confirm (the C key
/// in the keyboard state the game reads) while a blitzball Tech Copy window is in its second half, until the game
/// takes the press; it writes no guest memory. Safe with NULL `g` and at any time.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_set_blitz_auto_techcopy(_: *mut Game, enabled: i32) {
    crate::blitz_techcopy::set_enabled(enabled != 0);
}

/// Returns 1 while auto Tech Copy is on, 0 otherwise.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_blitz_auto_techcopy() -> i32 {
    i32::from(crate::blitz_techcopy::enabled())
}

/// Lane B283, developer runs (`--blitz-techcopy-watch`): 1 counts the Tech Copy windows and their results with auto
/// Tech Copy off too (read-only; nothing is pressed unless it is on). 0 (the default) reads nothing while it is off.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_set_blitz_techcopy_watch(_: *mut Game, watch: i32) {
    crate::blitz_techcopy::set_watch(watch != 0);
}

#[cfg(test)]
mod tests {
    use super::ffxu_blitz_state;
    use crate::blitz::{encode, BlitzState, BYTES};

    #[test]
    fn the_wire_record_is_848_bytes() {
        assert_eq!(BYTES, 848);
        assert_eq!(std::mem::size_of::<[u8; BYTES]>(), 848);
        let b = encode(&BlitzState::default());
        assert_eq!(std::mem::size_of_val(&b), 848);
        // the record says its own size and version, as the C# decoder checks them
        assert_eq!(usize::from(u16::from_le_bytes([b[6], b[7]])), std::mem::size_of_val(&b));
        assert_eq!(u16::from_le_bytes([b[4], b[5]]), 3);
        // v1's last field (the stat rows, i16[4][16] at 256) ends where v2's block starts
        assert_eq!(256 + std::mem::size_of::<[[i16; 16]; 4]>(), 384);
        // v2's set-up stats (i16[8][16] at 524) end before the window messages (780..788)
        assert_eq!(524 + std::mem::size_of::<[[i16; 16]; 8]>(), 780);
        // v3's status bytes (800..816) and sleep ticks end where the record does
        assert_eq!(800 + std::mem::size_of::<[u8; 16]>() + std::mem::size_of::<[u16; 16]>(), 848);
    }

    #[test]
    fn a_name_without_a_game_is_refused() {
        let mut out = [0u8; 8];
        // SAFETY: a null game is refused before anything is read.
        let n = unsafe { super::ffxu_blitz_name(std::ptr::null_mut(), 26, 0, out.as_mut_ptr(), 8) };
        assert_eq!(n, -1);
    }

    #[test]
    fn a_short_buffer_is_refused() {
        let mut out = [0u8; BYTES];
        let cap = u32::try_from(BYTES - 1).unwrap_or(0);
        // SAFETY: a null game is accepted; `out` has `cap` writable bytes.
        let n = unsafe { ffxu_blitz_state(std::ptr::null_mut(), out.as_mut_ptr(), cap) };
        assert_eq!(n, 0);
    }

    #[test]
    fn refuses_v2_buffer_null_out_and_null_game() {
        let mut out = [0u8; BYTES];
        let v2_cap = u32::try_from(crate::blitz::BYTES_V2).unwrap_or(0);
        let v3_cap = u32::try_from(BYTES).unwrap_or(0);
        // SAFETY: null game and null out are refused cleanly; `out` has `v3_cap` writable bytes.
        assert_eq!(unsafe { ffxu_blitz_state(std::ptr::null_mut(), out.as_mut_ptr(), v2_cap) }, 0);
        assert_eq!(unsafe { ffxu_blitz_state(std::ptr::null_mut(), std::ptr::null_mut(), v3_cap) }, 0);
        assert_eq!(unsafe { ffxu_blitz_state(std::ptr::null_mut(), out.as_mut_ptr(), v3_cap) }, 0);
    }

    #[test]
    fn scorers_abi_refuses_null_and_short_buffers() {
        let mut out = [0u8; crate::blitz_scorers::BYTES];
        let cap = u32::try_from(crate::blitz_scorers::BYTES).unwrap_or(0);
        // SAFETY: null game / null out / short buffer are refused before writing.
        assert_eq!(unsafe { super::ffxu_blitz_scorers(std::ptr::null_mut(), out.as_mut_ptr(), cap - 1) }, 0);
        assert_eq!(unsafe { super::ffxu_blitz_scorers(std::ptr::null_mut(), std::ptr::null_mut(), cap) }, 0);
        assert_eq!(unsafe { super::ffxu_blitz_scorers(std::ptr::null_mut(), out.as_mut_ptr(), cap) }, 0);
        assert_eq!(unsafe { super::ffxu_blitz_competition_scorers(std::ptr::null_mut(), 0, out.as_mut_ptr(), cap - 1) }, 0);
        assert_eq!(unsafe { super::ffxu_blitz_competition_scorers(std::ptr::null_mut(), 3, out.as_mut_ptr(), cap) }, 0);
        assert_eq!(unsafe { super::ffxu_blitz_competition_scorers(std::ptr::null_mut(), 0, out.as_mut_ptr(), cap) }, 0);
    }

    #[test]
    fn tech_menu_abi_refuses_null_and_short_buffers() {
        let mut out = [0u8; crate::blitz_tech_menu::BYTES];
        let cap = u32::try_from(crate::blitz_tech_menu::BYTES).unwrap_or(0);
        // SAFETY: null game / null out / short buffer are refused before writing.
        assert_eq!(unsafe { super::ffxu_blitz_tech_menu(std::ptr::null_mut(), out.as_mut_ptr(), cap - 1) }, 0);
        assert_eq!(unsafe { super::ffxu_blitz_tech_menu(std::ptr::null_mut(), std::ptr::null_mut(), cap) }, 0);
        assert_eq!(unsafe { super::ffxu_blitz_tech_menu(std::ptr::null_mut(), out.as_mut_ptr(), cap) }, 0);
    }
}
