// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B290, mod-actions): C ABI for the vetted game-changing actions (grant AP).
//
// Header block: native/include/ffx_unity_cheats.h.

use std::ffi::c_char;

use super::{with_game, write_text};
use crate::cheats;
use crate::game::Game;

/// Queues `amount` AP (0: enough for each member's next sphere level) for each party member in `mask` (bit 0 Tidus ..
/// bit 6 Rikku), paid on the game thread at the
/// next frame boundary as the battle results pay AP. Returns a ticket (> 0), or 0 with `ffxu_last_error` set when
/// the request is refused at once (bad member or amount, no game running).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_grant_ap(g: *mut Game, mask: u32, amount: u32) -> i64 {
    unsafe {
        with_game(g, |g| {
            if let Err(e) = cheats::check_request(mask, amount) {
                g.fail(&e);
                return 0;
            }
            let Some(ticket) = cheats::open_ticket() else {
                g.fail("too many grants are waiting for the game");
                return 0;
            };
            let queued = g.enqueue_boundary_job(move |exec| {
                let out = cheats::run(exec, mask, amount);
                cheats::close_ticket(ticket, out.clone());
                Ok(format!("grant AP: {out}"))
            });
            if !queued {
                cheats::close_ticket(ticket, r#"{"ok":false,"error":"the game is not running"}"#.into());
                return 0;
            }
            ticket
        })
    }
}

/// The answer for `ticket`: -2 while it is pending, -1 for an unknown ticket, else the length of its JSON
/// (`{"ok":bool,"error"?:text,"members":[{chr, added, dropped, level_before, level_after, ap_before, ap_after} or
/// {chr, error}]}`), written into `buf` when it fits `cap` with its NUL.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_grant_ap_result(g: *mut Game, ticket: i64, buf: *mut c_char, cap: u32) -> i32 {
    unsafe {
        with_game(g, |_| match cheats::ticket_result(ticket) {
            None => -1,
            Some(None) => -2,
            Some(Some(json)) => write_text(buf, cap, &json),
        })
    }
}

/// Queues `count` item grants (`item_ids[i]` in `0x2000..=0x206f`, `amounts[i]` in `1..=99`, `count` in `1..=16`),
/// applied on the game thread at the next frame boundary through `MsSaveItemUse`. Returns a ticket (> 0), or 0 with
/// `ffxu_last_error` set when refused at once.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_grant_items(
    g: *mut Game,
    item_ids: *const u32,
    amounts: *const u32,
    count: u32,
) -> i64 {
    unsafe {
        with_game(g, |g| {
            let n = count as usize;
            if item_ids.is_null() || amounts.is_null() {
                g.fail("null item_ids or amounts pointer");
                return 0;
            }
            if n == 0 || n > cheats::MAX_GRANT_ITEMS {
                g.fail(&format!("item count must be 1 to {}", cheats::MAX_GRANT_ITEMS));
                return 0;
            }
            let ids = std::slice::from_raw_parts(item_ids, n);
            let amts = std::slice::from_raw_parts(amounts, n);
            let requests: Vec<(u32, u32)> = ids.iter().copied().zip(amts.iter().copied()).collect();
            if let Err(e) = cheats::check_item_request(&requests) {
                g.fail(&e);
                return 0;
            }
            let Some(ticket) = cheats::open_ticket() else {
                g.fail("too many grants are waiting for the game");
                return 0;
            };
            let queued = g.enqueue_boundary_job(move |exec| {
                let out = cheats::run_items(exec, &requests);
                cheats::close_ticket(ticket, out.clone());
                Ok(format!("grant items: {out}"))
            });
            if !queued {
                cheats::close_ticket(ticket, r#"{"ok":false,"error":"the game is not running"}"#.into());
                return 0;
            }
            ticket
        })
    }
}

/// The answer for a `ffxu_grant_items` ticket: -2 while pending, -1 for an unknown ticket, else the length of its JSON
/// (`{"ok":bool,"error"?:text,"items":[{item, asked, added, dropped, count_before, count_after} or {item, error}]}`),
/// written into `buf` when it fits `cap` with its NUL.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_grant_items_result(g: *mut Game, ticket: i64, buf: *mut c_char, cap: u32) -> i32 {
    unsafe { ffxu_grant_ap_result(g, ticket, buf, cap) }
}

/// Read-only query of the save's discoverable airship destination bits (`SaveData + 0xc81 & 0x07f5`).
/// Returns the bitmask (`0..=0x07f5`), or `-1` when no game is loaded.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_airship_destinations(g: *mut Game) -> i32 {
    unsafe {
        with_game(g, |g| match g.shared() {
            Some(shared) => cheats::read_airship_destinations(shared.arena())
                .and_then(|m| i32::try_from(m).ok())
                .unwrap_or(-1),
            None => -1,
        })
    }
}

/// Queues unlocking the discoverable airship destinations in `mask` (subset of `0x07f5`), setting the game's own
/// destination flags (`SaveData + 0xc81`) and password-deciphered flags (`SaveData + 0x451..0x452`) on the game
/// thread at the next frame boundary. Returns a ticket (> 0), or 0 with `ffxu_last_error` set when refused at once.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_unlock_airship_destinations(g: *mut Game, mask: u32) -> i64 {
    unsafe {
        with_game(g, |g| {
            if let Err(e) = cheats::check_airship_request(mask) {
                g.fail(&e);
                return 0;
            }
            let Some(ticket) = cheats::open_ticket() else {
                g.fail("too many grants are waiting for the game");
                return 0;
            };
            let queued = g.enqueue_boundary_job(move |exec| {
                let out = cheats::run_airship_unlock(exec, mask);
                cheats::close_ticket(ticket, out.clone());
                Ok(format!("unlock airship: {out}"))
            });
            if !queued {
                cheats::close_ticket(ticket, r#"{"ok":false,"error":"the game is not running"}"#.into());
                return 0;
            }
            ticket
        })
    }
}

/// The answer for a `ffxu_unlock_airship_destinations` ticket: -2 while pending, -1 for an unknown ticket, else the
/// length of its JSON (`{"ok":bool,"error"?:text,"mask_asked":u32,"mask_before":u32,"mask_after":u32,"added":u32,"already":u32}`).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_unlock_airship_destinations_result(
    g: *mut Game,
    ticket: i64,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    unsafe { ffxu_grant_ap_result(g, ticket, buf, cap) }
}

/// Read-only query of the 26 known Al Bhed letter bits (`g_SaveData + 0x3d10`, save file `+0x3d50`). Returns the mask
/// (`0..=0x03ffffff`), or `-1` when no game is loaded.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_primers_known(g: *mut Game) -> i32 {
    unsafe {
        with_game(g, |g| match g.shared() {
            Some(shared) => cheats::read_primers(shared.arena())
                .and_then(|m| i32::try_from(m).ok())
                .unwrap_or(-1),
            None => -1,
        })
    }
}

/// Queues learning the Al Bhed primers in `mask` (a non-empty subset of `0x03ffffff`): on the game thread at the next
/// frame boundary each letter not known yet is picked up as the game picks a primer up (`TkMsImportantSet(0xa004 + bit)`:
/// the primer's key item, then the letter's bit; nothing else is written). Refused at once, with `ffxu_last_error` set,
/// for a mask that is not a subset of the 26 letters or with no game loaded (lane B363: nothing is written with no game);
/// on the game thread in battle, with the sphere grid open, during a room change, or while a save is written or loaded.
/// Game menus and the compilation sphere's own screen are allowed. Returns a ticket (> 0), or 0 when refused at once.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_learn_primers(g: *mut Game, mask: u32) -> i64 {
    unsafe {
        with_game(g, |g| {
            if let Err(e) = cheats::check_primer_request(mask) {
                g.fail(&e);
                return 0;
            }
            // read before anything is queued: with no game loaded nothing reaches the game thread
            let loaded = g.shared().is_some_and(|shared| cheats::read_primers(shared.arena()).is_some());
            if !loaded {
                g.fail("no game is loaded");
                return 0;
            }
            let Some(ticket) = cheats::open_ticket() else {
                g.fail("too many grants are waiting for the game");
                return 0;
            };
            let queued = g.enqueue_boundary_job(move |exec| {
                let out = cheats::run_learn_primers(exec, mask);
                cheats::close_ticket(ticket, out.clone());
                Ok(format!("learn primers: {out}"))
            });
            if !queued {
                cheats::close_ticket(ticket, r#"{"ok":false,"error":"the game is not running"}"#.into());
                return 0;
            }
            ticket
        })
    }
}

/// The answer for a `ffxu_learn_primers` ticket: -2 while pending, -1 for an unknown ticket, else the length of its JSON
/// (`{"ok":bool,"error"?:text,"mask_asked":u32,"mask_before":u32,"mask_after":u32,"added":u32,"already":u32}`), written
/// into `buf` when it fits `cap` with its NUL.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_learn_primers_result(g: *mut Game, ticket: i64, buf: *mut c_char, cap: u32) -> i32 {
    unsafe { ffxu_grant_ap_result(g, ticket, buf, cap) }
}

/// Queues setting blitzball player `player` (`0..=59`)'s saved goals in competition `comp` (`1` league, `2` tournament)
/// to `goals` (`0..=9999`), applied on the game thread at the next frame boundary. Returns a ticket (> 0), or 0 with
/// `ffxu_last_error` set when refused at once (invalid arguments, no game loaded, too many pending grants).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_set_blitz_goals(g: *mut Game, comp: u32, player: u32, goals: u32) -> i64 {
    unsafe {
        with_game(g, |g| {
            if let Err(e) = cheats::check_blitz_goals_request(comp, player, goals) {
                g.fail(&e);
                return 0;
            }
            let loaded = g.shared().is_some_and(|shared| cheats::is_game_loaded(shared.arena()));
            if !loaded {
                g.fail("no game is loaded");
                return 0;
            }
            let Some(ticket) = cheats::open_ticket() else {
                g.fail("too many grants are waiting for the game");
                return 0;
            };
            let queued = g.enqueue_boundary_job(move |exec| {
                let out = cheats::run_set_blitz_goals(exec, comp, player, goals);
                cheats::close_ticket(ticket, out.clone());
                Ok(format!("set blitz goals: {out}"))
            });
            if !queued {
                cheats::close_ticket(ticket, r#"{"ok":false,"error":"the game is not running"}"#.into());
                return 0;
            }
            ticket
        })
    }
}

/// The answer for a `ffxu_set_blitz_goals` ticket: -2 while pending, -1 for an unknown ticket, else the length of its
/// JSON (`{"ok":bool,"error"?:text,"competition":"league"|"tournament","player":u32,"goals_before":u16,"goals_after":u16}`),
/// written into `buf` when it fits `cap` with its NUL.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_set_blitz_goals_result(g: *mut Game, ticket: i64, buf: *mut c_char, cap: u32) -> i32 {
    unsafe { ffxu_grant_ap_result(g, ticket, buf, cap) }
}

/// Dev-only test seam (not exposed to Lua mods): queues clearing the 9 discoverable airship bits so self-tests on
/// pre-unlocked developer saves (e.g. devsave 108) can test `0x000 -> 0x004 -> 0x7f5` live.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_dev_clear_airship_destinations(g: *mut Game) -> i64 {
    unsafe {
        with_game(g, |g| {
            let Some(ticket) = cheats::open_ticket() else {
                g.fail("too many grants are waiting for the game");
                return 0;
            };
            let queued = g.enqueue_boundary_job(move |exec| {
                let out = cheats::run_airship_clear_for_test(exec);
                cheats::close_ticket(ticket, out.clone());
                Ok(format!("dev clear airship: {out}"))
            });
            if !queued {
                cheats::close_ticket(ticket, r#"{"ok":false,"error":"the game is not running"}"#.into());
                return 0;
            }
            ticket
        })
    }
}
