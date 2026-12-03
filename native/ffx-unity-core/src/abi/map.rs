// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B12, map): the C ABI of the map's own reads of the game.
//
// Header block: native/include/ffx_unity_map.h.

//! What the minimap and the room map read from the game's memory, besides
//! the state API's packets.
use std::sync::Arc;

use ffx_bridge::Mem as _;
use ffx_host::arena::{Arena, ArenaMem};

use super::with_game;
use crate::game::Game;

/// `g_SaveData` (`0x0112ca90`), the save event record
/// (`MsGetSaveEventAddress`; ffx-rust's docs/formats/save.md).
const SAVE_DATA: u32 = 0x0112_ca90;
/// `+0xe`: the place the running script set (`AtelSetSaveDicIndex`).
const PLACE: u32 = SAVE_DATA + 0xe;
/// `+0xd4`, `+0xd6`: the forced place and its flag (`AtelSetForcePlaceId`).
const FORCED_PLACE: u32 = SAVE_DATA + 0xd4;
const FORCED: u32 = SAVE_DATA + 0xd6;

fn read<T: ffx_bridge::Value>(arena: &Arc<Arena>, at: u32) -> Option<T> {
    arena
        .is_mapped(at, std::mem::size_of::<T>())
        .then(|| {
            ArenaMem {
                arena: Arc::clone(arena),
            }
            .read(at)
        })
}

/// The place a save made now would carry, as the game works it out
/// (`AtelGetSaveDic`, `0x0086c410`): the forced place when its flag is set,
/// else the script's.
fn save_place(arena: &Arc<Arena>) -> Option<u16> {
    let forced = read::<u8>(arena, FORCED)? != 0;
    read::<u16>(arena, if forced { FORCED_PLACE } else { PLACE })
}

/// The current place's index for `ffxu_place_name`: what the save screens
/// name a save made here. -1 before the game runs or without its memory.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_save_place(g: *mut Game) -> i32 {
    if g.is_null() {
        return -1;
    }
    unsafe {
        with_game(g, |g| {
            g.shared()
                .filter(|_| g.running())
                .and_then(|s| save_place(s.arena()))
                .map_or(-1, i32::from)
        })
    }
}
