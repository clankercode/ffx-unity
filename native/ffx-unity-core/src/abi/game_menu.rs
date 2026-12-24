// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane menu-instant-select): the C ABI of `crate::menu_select`.
//
// Header block: native/include/ffx_unity_game_menu.h.

use std::ffi::c_char;

use super::{with_game, write_text};
use crate::game::Game;
use crate::menu_select::{self, Menu, Outcome, Request};

/// Reads the supported game menu that is up into `out`; 1 with one, 0 without (`out` is the empty menu then).
/// Nothing is written to the game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_game_menu_state(g: *mut Game, out: *mut Menu) -> i32 {
    if out.is_null() {
        return 0;
    }
    unsafe {
        let menu = with_game(g, |g| {
            g.shared().filter(|_| g.running()).map_or_else(Menu::default, |s| menu_select::state(s.arena()))
        });
        // SAFETY: the caller passes a writable ffxu_game_menu.
        out.write(menu);
        i32::from(menu.kind != menu_select::KIND_NONE)
    }
}

/// Asks for the menu's cursor on `row` (0-based), and with `trigger` for a Confirm there. A ticket (> 0), or 0 with
/// `ffxu_last_error` when it is refused at once.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_game_menu_select(g: *mut Game, kind: u32, row: i32, trigger: i32) -> i64 {
    unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared().filter(|_| g.running()) else {
                g.fail("the game is not running");
                return 0;
            };
            if g.is_pause_held() {
                g.fail("the game is paused");
                return 0;
            }
            let req = Request { kind, row, trigger: trigger != 0 };
            let asked = menu_select::check_request(shared.arena(), &req)
                .and_then(|()| menu_select::ask(req, shared.clock.frame()));
            asked.unwrap_or_else(|why| {
                g.fail(&why);
                0
            })
        })
    }
}

/// How a ticket's request went: 0 on its way, 1 done, -1 refused (the reason into `buf`), -2 not the last request's.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_game_menu_select_result(g: *mut Game, ticket: i64, buf: *mut c_char, cap: u32) -> i32 {
    if g.is_null() {
        return -2;
    }
    unsafe {
        with_game(g, |g| {
            let frame = g.shared().map_or(0, |s| s.clock.frame());
            match menu_select::outcome(ticket, frame) {
                None => -2,
                Some(Outcome::Pending) => 0,
                Some(Outcome::Done) => 1,
                Some(Outcome::Refused(why)) => {
                    write_text(buf, cap, &why);
                    -1
                }
            }
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ptr;

    #[test]
    fn without_a_game_there_is_no_menu_and_nothing_is_selected() {
        assert_eq!(std::mem::size_of::<Menu>(), 28, "ffxu_game_menu");
        unsafe {
            let mut menu = Menu { kind: 9, row: 9, count: 9, top: 9, visible: 9, picked: 9, selectable: 9 };
            assert_eq!(ffxu_game_menu_state(ptr::null_mut(), &raw mut menu), 0);
            assert_eq!(menu, Menu::default(), "cleared, not left as it was");
            assert_eq!(ffxu_game_menu_state(ptr::null_mut(), ptr::null_mut()), 0);
            assert_eq!(ffxu_game_menu_select(ptr::null_mut(), 0, 0, 1), 0);
            assert_eq!(ffxu_game_menu_select_result(ptr::null_mut(), 1, ptr::null_mut(), 0), -2);
        }
    }
}
