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
