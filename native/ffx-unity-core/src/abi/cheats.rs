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
