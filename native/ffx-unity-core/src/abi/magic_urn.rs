// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B516, magic-urn-helper): the C ABI of `crate::magic_urn`.
//
// Header block: native/include/ffx_unity_core.h.

//! The Magic Urn battles' shared pick and outcome (`crate::magic_urn`), read live from the monster ctrl work's
//! storage 1 (pick at +0x24, outcome at +0x28) in the urn formations `nagi05_06` and `nagi05_50`. Returns 1 and fills
//! `out` with a game running, in an urn battle and its shared variables read, else 0 (`out` is left alone).
use super::with_game;
use crate::game::Game;

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_magic_urn_record(g: *mut Game, out: *mut crate::magic_urn::Record) -> u32 {
    if out.is_null() {
        return 0;
    }
    let record = unsafe {
        with_game(g, |g| match g.shared() {
            Some(shared) => {
                let view = crate::battle::view();
                crate::magic_urn::read(shared.arena(), view.scene, view.in_battle)
            }
            None => crate::magic_urn::Record::default(),
        })
    };
    if record.known == 0 {
        return 0;
    }
    // SAFETY: the caller passes a writable ffxu_magic_urn.
    unsafe { out.write(record) };
    1
}
