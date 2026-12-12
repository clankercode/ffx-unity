// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B248, thunder-plains): the C ABI of `crate::lightning`.
//
// Header block: native/include/ffx_unity_core.h.

//! The Thunder Plains' lightning dodge counters, as the game's own event scripts keep them (`crate::lightning`):
//! `strikes` (every bolt), `dodged` (every bolt dodged), `best` (the longest run) and `streak` (the run in progress).
//! Returns 1 and fills `out` with a game running and its variables read, else 0 (`out` is left alone).
use super::with_game;
use crate::game::Game;

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_lightning_record(g: *mut Game, out: *mut crate::lightning::Record) -> u32 {
    if out.is_null() {
        return 0;
    }
    let record = unsafe {
        with_game(g, |g| match g.shared() {
            Some(shared) => crate::lightning::read(shared.arena()),
            None => crate::lightning::Record::default(),
        })
    };
    if record.known == 0 {
        return 0;
    }
    // SAFETY: the caller passes a writable ffxu_lightning.
    unsafe { out.write(record) };
    1
}
