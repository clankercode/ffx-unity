// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane N3 (`host-cost`): the game's own draw of the 3D world, which nothing
//! in FFXU ever shows, is skipped on the game's main thread.
//!
//! FFXU runs ffx-host on the null graphics back end (`platform.rs`,
//! `graphics`): the game records its draws and they go nowhere, because
//! Unity draws the world from the snapshots and its own import of the maps
//! and models. Measured on test-box (docs/performance.md), the game's render
//! pass (`FFXApplication_render`) took 53-67% of a field frame, more than
//! the game's update. Most of it is `PRenderer::renderWorldCulledSorted`
//! (`0x009f3c30`): the visibility jobs, the sort and each mesh instance's
//! draw (`renderMeshInstance`: joint matrices, skin and parameter buffers,
//! draw commands), 54% of a frame in Kilika's woods.
//!
//! What it writes is the renderer's own state: its preprocess ring (taken
//! and given back in the call), the visibility jobs (freed in the call), the
//! command buffers, each drawn instance's skin buffers and `+0x80`, and a
//! cloth instance's submit (`ClothInstancingDynamicMesh` slot 2, through
//! `allocateAndFillParameterBuffers`) into the staging copy only the render
//! thread's stage reads (the simulation and the capture use `+0x4c`). The
//! game's logic never reads those, and neither does anything FFXU reads:
//! the snapshot's bones are the game's element records (`ffx_state`, not
//! Phyre's joint matrices), the effect capture runs in `PhyreScene_DrawMostVFX`
//! and the cloth capture in `graphicCharacterInstanceSetClothVertexBuffers`,
//! both outside this call. `PhyreScene_Draw3DWorld` around it still runs, so
//! the camera's view matrices are updated as before.
//!
//! `FFXU_GAME_WORLD_RENDER=1` (Unity's `--game-world-render`) keeps the
//! game's draw, for an A/B.

use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};

use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `PRenderer::renderWorldCulledSorted(renderer; world, camera, ctx, pass)`
/// (thiscall, `ret 0x10`) -> 0.
pub const CULLED_SORTED: u32 = 0x009f_3c30;

static SKIP: AtomicBool = AtomicBool::new(true);
static SKIPPED: AtomicU64 = AtomicU64::new(0);

/// Whether the game's world draw is skipped, from the environment's
/// `FFXU_GAME_WORLD_RENDER` (`1`: keep the game's draw).
#[must_use]
pub fn skips(game_world_render: Option<&std::ffi::OsStr>) -> bool {
    game_world_render.is_none_or(|v| v != "1")
}

/// Hooks the world draw (before the boot).
pub fn register(table: &mut Table) {
    SKIP.store(
        skips(std::env::var_os("FFXU_GAME_WORLD_RENDER").as_deref()),
        Ordering::Relaxed,
    );
    assert!(table.chain(CULLED_SORTED, Link::Rust(culled_sorted)));
}

/// How many world draws were skipped so far (diagnostics).
#[must_use]
pub fn skipped() -> u64 {
    SKIPPED.load(Ordering::Relaxed)
}

fn culled_sorted(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if SKIP.load(Ordering::Relaxed) && e.is_main() {
        SKIPPED.fetch_add(1, Ordering::Relaxed);
        // the original's only result
        return Ret::eax(0);
    }
    next.call(e, args)
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ffi::OsStr;

    #[test]
    fn the_world_draw_is_skipped_unless_asked_for() {
        assert!(skips(None));
        assert!(skips(Some(OsStr::new("0"))));
        assert!(skips(Some(OsStr::new(""))));
        assert!(!skips(Some(OsStr::new("1"))));
    }

    #[test]
    fn the_hook_goes_on_the_ported_world_draw() {
        let mut table = ffx_host::ports::table();
        assert!(table.get(CULLED_SORTED).is_some(), "ffx-host ports renderWorldCulledSorted");
        register(&mut table);
        let entry = table.get(CULLED_SORTED).expect("still registered");
        assert!(
            matches!(entry.port, ffx_host::table::Port::Chain(_)),
            "the world draw is a hook chain now"
        );
    }
}
