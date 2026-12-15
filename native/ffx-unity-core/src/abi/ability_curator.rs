// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B431, ability-unlearn): C ABI for the Ability Curator (native/include/ffx_unity_ability_curator.h).

use std::ffi::c_char;

use super::{string, with_game, write_text};
use crate::game::Game;
use crate::{ability_curator, cheats, save_editor};

/// Read-only JSON query of an ability section (`"selection"`, `"character:N"`, `"keep"`).
/// Returns `-1` when `g` is NULL or no game is loaded, `-2` for an unknown section or invalid UTF-8, else the JSON
/// byte length (written into `buf` when it fits `cap` with its NUL terminator).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_ability_curator_state(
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
            let arena = shared.arena();
            if !save_editor::game_loaded(arena) {
                return -1;
            }
            let page = ability_curator::page_state(arena);
            let mut backend = ability_curator::ArenaCurator(crate::battle::Overlay::new(arena));
            let kept = ability_curator::kept_snapshot();
            match ability_curator::read_section(&mut backend, &page, &kept, sec) {
                Ok(json) => write_text(buf, cap, &json.to_string()),
                Err(_) => -2,
            }
        })
    }
}

/// Validates and queues a typed JSON ability edit on the game thread at the next frame boundary.
/// Shares the cheat ticket queue (`cheats::open_ticket` / `ticket_result`). Returns a ticket (> 0), or 0 with
/// `ffxu_last_error` set when refused at once (invalid JSON/op/range, no game loaded, pending ticket cap reached).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_ability_curator_apply(g: *mut Game, request_json: *const c_char) -> i64 {
    unsafe {
        with_game(g, |g| {
            let req = match string(request_json) {
                Ok(s) => s,
                Err(e) => {
                    g.fail(e);
                    return 0;
                }
            };
            let edit = match ability_curator::parse_edit(req) {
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
                let out = ability_curator::run(exec, &edit);
                cheats::close_ticket(ticket, out.clone());
                Ok(format!("ability curator: {out}"))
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

/// The answer for a `ffxu_ability_curator_apply` ticket: -2 while pending, -1 for an unknown ticket or NULL game,
/// else the length of its JSON answer written into `buf` when it fits `cap` with its NUL.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_ability_curator_result(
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

/// Replaces the kept-unlearned set (`{"keep":[[cmd,...] x up to 7]}`): what the curator clears again whenever the
/// game gives a bit back. Works with no game loaded (the mod pushes its stored list at start). Returns the number of
/// commands kept, or -1 with `ffxu_last_error` set for invalid JSON or a NULL game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_ability_curator_keep(g: *mut Game, keep_json: *const c_char) -> i32 {
    unsafe {
        if g.is_null() {
            return -1;
        }
        with_game(g, |g| {
            let text = match string(keep_json) {
                Ok(s) => s,
                Err(e) => {
                    g.fail(e);
                    return -1;
                }
            };
            match ability_curator::set_keep(text) {
                Ok(n) => i32::try_from(n).unwrap_or(i32::MAX),
                Err(e) => {
                    g.fail(&e);
                    -1
                }
            }
        })
    }
}
