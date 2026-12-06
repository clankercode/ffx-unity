// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B70, click-to-move): C ABI for reading active Atel talk targets.
//
// Header block: native/include/ffx_unity_talk.h.

use std::sync::Arc;

use ffx_bridge::Mem as _;
use ffx_host::arena::{Arena, ArenaMem};

use super::with_game;
use crate::game::Game;
use crate::talk_targets::{self, SafeRead, TalkTarget};

struct ArenaSafeRead<'a>(&'a Arc<Arena>);

impl SafeRead for ArenaSafeRead<'_> {
    fn read_checked<T: ffx_bridge::Value>(&self, at: u32) -> Option<T> {
        self.0
            .is_mapped(at, std::mem::size_of::<T>())
            .then(|| {
                ArenaMem {
                    arena: Arc::clone(self.0),
                }
                .read(at)
            })
    }
}

/// Copies up to `cap` active talkable targets from the running Atel script
/// context into `out` and returns the total number found (0 before the game
/// runs, without player control, or on error). Read-only; never writes game
/// memory.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_talk_targets(
    g: *mut Game,
    out: *mut TalkTarget,
    cap: u32,
) -> i32 {
    if g.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared().filter(|_| g.running()) else {
                return 0;
            };
            let slice = if out.is_null() || cap == 0 {
                &mut []
            } else {
                std::slice::from_raw_parts_mut(out, cap as usize)
            };
            let reader = ArenaSafeRead(shared.arena());
            i32::try_from(talk_targets::collect(&reader, slice)).unwrap_or(0)
        })
    }
}
