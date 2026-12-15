// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B416, save-editor-1): C ABI for the live save-block editor (native/include/ffx_unity_save_editor.h).

use std::ffi::c_char;

use super::{string, with_game, write_text};
use crate::game::Game;
use crate::{cheats, save_editor};

/// Read-only JSON query of a save-editor section (`"party"`, `"omega"`, ...).
/// Returns `-1` when `g` is NULL or no game is loaded, `-2` for an unknown section or invalid UTF-8, else the JSON
/// byte length (written into `buf` when it fits `cap` with its NUL terminator).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_save_editor_state(
    g: *mut Game,
    section: *const c_char,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    unsafe {
        if g.is_null() {
            return -1;
        }
        with_game(g, |g| {
            let Ok(sec) = string(section) else {
                return -2;
            };
            let Some(shared) = g.shared() else {
                return -1;
            };
            match save_editor::read_section(shared.arena(), sec) {
                Ok(Some(json)) => write_text(buf, cap, &json.to_string()),
                Ok(None) => -1,
                Err(_) => -2,
            }
        })
    }
}

/// Validates and queues a typed JSON save-block edit on the game thread at the next frame boundary.
/// Shares the cheat ticket queue (`cheats::open_ticket` / `ticket_result`). Returns a ticket (> 0), or 0 with
/// `ffxu_last_error` set when refused at once (invalid JSON/op/range, no game loaded, pending ticket cap reached).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_save_editor_apply(g: *mut Game, request_json: *const c_char) -> i64 {
    unsafe {
        with_game(g, |g| {
            let req = match string(request_json) {
                Ok(s) => s,
                Err(e) => {
                    g.fail(e);
                    return 0;
                }
            };
            let edit = match save_editor::parse_edit(req) {
                Ok(e) => e,
                Err(e) => {
                    g.fail(&e);
                    return 0;
                }
            };
            let loaded = g.shared().is_some_and(|shared| save_editor::game_loaded(shared.arena()));
            if !loaded {
                g.fail("no game is loaded");
                return 0;
            }
            let Some(ticket) = cheats::open_ticket() else {
                g.fail("too many grants are waiting for the game");
                return 0;
            };
            let queued = g.enqueue_boundary_job(move |exec| {
                let out = save_editor::run(exec, &edit);
                cheats::close_ticket(ticket, out.clone());
                Ok(format!("save editor: {out}"))
            });
            if !queued {
                g.fail("the game is not running");
                cheats::close_ticket(ticket, r#"{"ok":false,"error":"the game is not running"}"#.into());
                return 0;
            }
            ticket
        })
    }
}

/// The answer for a `ffxu_save_editor_apply` ticket: -2 while pending, -1 for an unknown ticket or NULL game, else
/// the length of its JSON answer written into `buf` when it fits `cap` with its NUL.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_save_editor_result(
    g: *mut Game,
    ticket: i64,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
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
