//! Lane B601 (mp-save-borrow): the C ABI of `crate::save_borrow`.
use std::ffi::c_char;

use crate::abi::{with_game, write_text};
use crate::game::Game;
use crate::save_borrow;

/// Whose save the live block is: 0 the player's own, 1 borrowed (every save writer is refused). The answer is the
/// library's, not a game's: a null handle asks too, after `ffxu_stop` for one.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_save_borrow_state(_g: *mut Game) -> i32 {
    i32::from(save_borrow::borrowed())
}

/// What happened since the last call, as a UTF-8 JSON array (`docs/multiplayer-save-borrow.md`). 0 when nothing
/// did, the text's length, or -2 when the buffer is too small (the events are kept).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_take_save_borrow_events(g: *mut Game, text: *mut c_char, capacity: u32) -> i32 {
    unsafe {
        with_game(g, |_| {
            save_borrow::take_events(|events| {
                if text.is_null() || capacity as usize <= events.len() {
                    return (false, -2);
                }
                (true, write_text(text, capacity, events))
            })
            .unwrap_or(0)
        })
    }
}

/// Borrows the live save block for a shared battle at the next boundary: the player's own is kept natively,
/// `block` (exactly 0x68c0 bytes) is written over it, and every save writer is refused until the player's own is
/// back. `keep`: 1 the player's config word (without its grid kind bits), 2 the player's names. 1 queued, 0
/// refused (`ffxu_last_error`); the outcome is a request result ("save borrow: ..." or "err save borrow ...").
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_save_borrow(g: *mut Game, block: *const u8, len: u32, keep: u32) -> i32 {
    unsafe {
        with_game(g, |g| {
            if block.is_null() || len as usize != save_borrow::SIZE {
                return i32::from(g.fail("save borrow refused: the block must be 26816 bytes"));
            }
            if keep & !(save_borrow::KEEP_CONFIG | save_borrow::KEEP_NAMES) != 0 {
                return i32::from(g.fail("save borrow refused: unknown keep bits"));
            }
            let host = std::slice::from_raw_parts(block, save_borrow::SIZE).to_vec();
            i32::from(g.enqueue_boundary_job(move |exec| save_borrow::borrow(exec, &host, keep)))
        })
    }
}

/// The characters this player commands in the shared battle (bit 0 Tidus .. bit 6 Rikku); calls add up. Their AP
/// are the player's after a win; nobody commanded brings no spoils at all. Runs after the requests made before it,
/// so it may follow `ffxu_request_save_borrow` at once. 1 queued, 0 no game; the outcome is a request result ("save
/// commanded: ..." or "err save commanded refused: ..." when nothing is borrowed).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_save_borrow_commanded(g: *mut Game, characters: u32) -> i32 {
    unsafe {
        with_game(g, |g| i32::from(g.enqueue_boundary_job(move |_| save_borrow::commanded(characters & 0x7f))))
    }
}

/// Asks for the player's own block back without spoils: at the next boundary, or once a running battle is over
/// and every game menu is closed. The guard stays on until then. After the battle's end it changes nothing: the block
/// goes back by itself, with what was won. 1 queued, 0 no game; "save abort: ..." in the request results.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_save_abort(g: *mut Game) -> i32 {
    unsafe { with_game(g, |g| i32::from(g.enqueue_boundary_job(save_borrow::abort))) }
}

/// As `ffxu_request_save_abort`, and pays these spoils instead of the measured ones: `gil`, `count` items of two
/// words each (id, amount 1..=99) and `ap` for the seven party members (null: none). 1 queued, 0 refused.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_save_restore(
    g: *mut Game,
    gil: u32,
    items: *const u32,
    count: u32,
    ap: *const u32,
) -> i32 {
    unsafe {
        with_game(g, |g| {
            if count > 0x70 || (items.is_null() && count != 0) {
                return i32::from(g.fail("spoils: at most 112 items"));
            }
            let mut spoils = save_borrow::Spoils { gil, ..save_borrow::Spoils::default() };
            if count != 0 {
                for &[id, n] in std::slice::from_raw_parts(items, 2 * count as usize).as_chunks::<2>().0 {
                    let (Ok(id), Ok(n)) = (u16::try_from(id), u8::try_from(n)) else {
                        return i32::from(g.fail("spoils: no such item or amount"));
                    };
                    spoils.items.push((id, n));
                }
            }
            if !ap.is_null() {
                spoils.ap[..7].copy_from_slice(std::slice::from_raw_parts(ap, 7));
            }
            if let Err(e) = spoils.check() {
                return i32::from(g.fail(&e));
            }
            i32::from(g.enqueue_boundary_job(move |exec| save_borrow::restore(exec, spoils)))
        })
    }
}
