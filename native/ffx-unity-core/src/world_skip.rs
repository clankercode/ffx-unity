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

use std::sync::atomic::{AtomicBool, AtomicU32, AtomicU64, Ordering};

use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `PRenderer::renderWorldCulledSorted(renderer; world, camera, ctx, pass)`
/// (thiscall, `ret 0x10`) -> 0.
pub const CULLED_SORTED: u32 = 0x009f_3c30;

static SKIP: AtomicBool = AtomicBool::new(true);
static SKIPPED: AtomicU64 = AtomicU64::new(0);

/// `PhyreScene_DrawMostVFX(scene)`: the host's effect capture reads the
/// frame at its entry (`ffx_host::vfx`), then the effects' meshes are drawn
/// between their draw events.
pub const DRAW_MOST_VFX: u32 = 0x0065_0670;
/// `PRendererBase::renderMeshInstance(renderer; instance, contexts, x, y)`
/// (thiscall, `ret 0x10`) -> 0 or an error: one mesh drawn.
pub const RENDER_MESH_INSTANCE: u32 = 0x005b_9a90;

/// The effects' mesh draws skipped (`FFXU_SKIP_VFX_DRAW=1`; off unless asked
/// for): an experiment, under its own audit (docs/performance.md).
static SKIP_VFX: AtomicBool = AtomicBool::new(false);
/// How deep the main thread is in `DrawMostVFX` (0: outside).
static IN_VFX: AtomicU32 = AtomicU32::new(0);
static VFX_SKIPPED: AtomicU64 = AtomicU64::new(0);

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
    let vfx = std::env::var_os("FFXU_SKIP_VFX_DRAW").is_some_and(|v| v == "1");
    SKIP_VFX.store(vfx, Ordering::Relaxed);
    if vfx {
        assert!(table.chain(DRAW_MOST_VFX, Link::Rust(draw_most_vfx)));
        assert!(table.chain(RENDER_MESH_INSTANCE, Link::Rust(render_mesh_instance)));
    }
}

/// How many effect mesh draws were skipped so far (diagnostics).
#[must_use]
pub fn vfx_skipped() -> u64 {
    VFX_SKIPPED.load(Ordering::Relaxed)
}

/// Marks the main thread inside `DrawMostVFX`. This hook runs first and
/// calls through the host's capture wrapper (`ffx_host::vfx`), which reads
/// the frame before the original draws any mesh. The mark is a guard, so
/// an unwind out of the call drops it too: the skip never outlives the call.
fn draw_most_vfx(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !e.is_main() {
        return next.call(e, args);
    }
    let _inside = InVfx::enter();
    next.call(e, args)
}

/// One level of `IN_VFX`, given back when dropped.
struct InVfx;

impl InVfx {
    fn enter() -> Self {
        IN_VFX.fetch_add(1, Ordering::Relaxed);
        Self
    }
}

impl Drop for InVfx {
    fn drop(&mut self) {
        IN_VFX.fetch_sub(1, Ordering::Relaxed);
    }
}

/// Inside `DrawMostVFX` on the main thread, a mesh is not drawn (the
/// original's success, 0): every `renderMeshInstance` while it runs, which
/// would include any mesh a draw event drew. The draw events still run.
fn render_mesh_instance(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if SKIP_VFX.load(Ordering::Relaxed) && e.is_main() && IN_VFX.load(Ordering::Relaxed) > 0 {
        VFX_SKIPPED.fetch_add(1, Ordering::Relaxed);
        return Ret::eax(0);
    }
    next.call(e, args)
}

/// Whether the world draw is skipped now.
#[must_use]
pub fn skipping() -> bool {
    SKIP.load(Ordering::Relaxed)
}

/// Skips the world draw (or keeps it) from the next frame on: the audit's
/// switch (`crate::world_audit`, `FFXU_AUDIT_SKIP_FROM`), so a run can keep
/// the game's draw until a chosen update.
pub fn set_skipping(on: bool) {
    SKIP.store(on, Ordering::Relaxed);
}

/// Skips the effects' mesh draws (or keeps them) from the next frame on, when
/// `FFXU_SKIP_VFX_DRAW=1` chained their hooks: the audit's switch
/// (`FFXU_AUDIT_VFX_FROM`), as `set_skipping` is for the world draw.
pub fn set_vfx_skipping(on: bool) {
    SKIP_VFX.store(on, Ordering::Relaxed);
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
    fn the_effect_mesh_hooks_chain_onto_ported_entries() {
        // registered only with FFXU_SKIP_VFX_DRAW=1, which the tests never set: chained here by hand
        let mut table = ffx_host::ports::table();
        for addr in [DRAW_MOST_VFX, RENDER_MESH_INSTANCE] {
            assert!(
                table.get(addr).is_some(),
                "{addr:#x} is in ffx-host's table"
            );
        }
        assert!(table.chain(DRAW_MOST_VFX, Link::Rust(draw_most_vfx)));
        assert!(table.chain(RENDER_MESH_INSTANCE, Link::Rust(render_mesh_instance)));
        for addr in [DRAW_MOST_VFX, RENDER_MESH_INSTANCE] {
            let entry = table.get(addr).expect("still registered");
            assert!(
                matches!(entry.port, ffx_host::table::Port::Chain(_)),
                "{addr:#x}"
            );
        }
        assert_eq!(vfx_skipped(), 0, "off unless asked for");
    }

    #[test]
    fn the_effect_mark_is_given_back_on_an_unwind() {
        let before = IN_VFX.load(Ordering::Relaxed);
        let r = std::panic::catch_unwind(|| {
            let _inside = InVfx::enter();
            assert_eq!(IN_VFX.load(Ordering::Relaxed), before + 1);
            panic!("out of the draw");
        });
        assert!(r.is_err());
        assert_eq!(IN_VFX.load(Ordering::Relaxed), before);
    }

    #[test]
    fn the_hook_goes_on_the_ported_world_draw() {
        let mut table = ffx_host::ports::table();
        assert!(
            table.get(CULLED_SORTED).is_some(),
            "ffx-host ports renderWorldCulledSorted"
        );
        register(&mut table);
        let entry = table.get(CULLED_SORTED).expect("still registered");
        assert!(
            matches!(entry.port, ffx_host::table::Port::Chain(_)),
            "the world draw is a hook chain now"
        );
    }
}
