// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B517, soundtrack-toggle): C ABI for the save's Arranged/Original soundtrack switch
// (native/include/ffx_unity_soundtrack.h).

use std::ffi::c_char;

use super::{with_game, write_text};
use crate::game::Game;
use crate::{cheats, media, soundtrack};

/// Read-only JSON state of the running game's soundtrack setting:
/// `{"value":0|1,"available":bool,"reason":null|"..."}`. Returns -1 when `g` is NULL or no game is running,
/// else the JSON byte length (written into `buf` when it fits `cap` with its NUL terminator).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_soundtrack_state(g: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
    unsafe {
        if g.is_null() {
            return -1;
        }
        with_game(g, |g| {
            let Some(shared) = g.shared() else {
                return -1;
            };
            write_text(buf, cap, &soundtrack::state(shared.arena()).to_string())
        })
    }
}

/// Queues the soundtrack switch (`original` nonzero: Original, 0: Arranged) on the game thread at the next frame
/// boundary: writes the exact save byte (`g_SaveData + 0x5ec`) and calls `iMusicRefreshBgmType` once.
/// Shares the cheat ticket queue. Returns a ticket (> 0), or 0 with `ffxu_last_error` set when refused at once
/// (no game, title, loading, movie, too many waiting).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_soundtrack_apply(g: *mut Game, original: i32) -> i64 {
    unsafe {
        with_game(g, |g| {
            let gate = g.shared().and_then(|shared| soundtrack::gate(shared.arena()));
            if let Some(why) = gate {
                g.fail(why);
                return 0;
            }
            if g.shared().is_none() {
                g.fail("the game is not running");
                return 0;
            }
            let Some(ticket) = cheats::open_ticket() else {
                g.fail("too many grants are waiting for the game");
                return 0;
            };
            let queued = g.enqueue_boundary_job(move |exec| {
                let out = soundtrack::run(exec, original != 0);
                cheats::close_ticket(ticket, out.clone());
                Ok(format!("soundtrack: {out}"))
            });
            if !queued {
                g.fail("the game is not running");
                cheats::close_ticket(
                    ticket,
                    r#"{"ok":false,"save_byte":-1,"error":"the game is not running"}"#.into(),
                );
                return 0;
            }
            ticket
        })
    }
}

/// The answer for a `ffxu_soundtrack_apply` ticket: -2 while pending, -1 for an unknown ticket or NULL game,
/// else the length of its JSON answer written into `buf` when it fits `cap` with its NUL.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_soundtrack_result(g: *mut Game, ticket: i64, buf: *mut c_char, cap: u32) -> i32 {
    unsafe {
        if g.is_null() {
            return -1;
        }
        with_game(g, |_| match cheats::ticket_result(ticket) {
            None => -1,
            Some(None) => -2,
            Some(Some(json)) => write_text(buf, cap, &json),
        })
    }
}

/// The music bank the game's last soundtrack switch asked FMOD for: 0 arranged, 1 original, -1 none yet.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_soundtrack_bank(g: *mut Game) -> i32 {
    unsafe {
        if g.is_null() {
            return -1;
        }
        with_game(g, |_| media::music_bank())
    }
}
