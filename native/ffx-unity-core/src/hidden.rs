// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane B69 (`hidden-power`): while the player's window is minimized, the
//! game's own picture work stops; the game itself never does.
//!
//! Unity sets the flag (`ffxu_set_hidden`) when `BackgroundPower` sees the
//! window minimized and clears it on restore. It takes effect at the game's
//! frame boundary (`FFXApplication_animate`, `0x0042f520`): the frame that
//! follows (its update and its draw) is either all hidden or all shown,
//! never switched mid-update.
//!
//! FFXU runs the game on the null graphics device: every draw the game
//! records goes nowhere (Unity draws the world, the characters, the effects
//! and the menus from the snapshots, its own imports and the captures).
//! While hidden, Unity draws one picture a second and reads none of the
//! per-update captures, so the draw work that only feeds the null device
//! is skipped. Only leaves that draw are skipped; everything around them
//! (`PhyreScene_render`'s bookkeeping: the map objects' rebuild, the draw
//! arrays' clear, the cluster releases, the loading screen, the Iggy
//! menus, the menu capture's state, the cameras' matrices) runs as before.
//!
//! **Skipped on a hidden frame:**
//! - `JobSchedule_pppPart_fillBuffer_Kick` (`0x0071edb0`), the tail call of
//!   `updateFFX` (its result is `updateFFX`'s, which `FFXApplication_animate`
//!   drops): the particle fill jobs the job workers run
//!   (`JobSchedule_pppPart_fillBuffer_draw*`), which write the effects'
//!   dynamic vertex buffers (each part's render data geometry) for the
//!   draw. The game's logic never reads them; the next update clears the
//!   requests (`JobSchedule_pppPart_fillBuffer_clearRequest`) and the
//!   dynamic geometry (`graphicDynamicGeometryClear`) before refilling, so
//!   nothing carries over. `JobScheduleWait_pppPart_fillBuffer` in
//!   `graphicRender` then finds no job and returns.
//! - `PRendererBase::renderMeshInstance` (`0x005b9a90`) on the main thread:
//!   one mesh's draw (joint matrices, skin and parameter buffers, draw
//!   commands), the skip lane N3 audited for the effects' meshes
//!   (`world_skip`, docs/performance.md), here for every pass. A cloth
//!   instance's submit goes into the staging copy only the render thread's
//!   stage reads; the simulation and the cloth capture read the live
//!   buffer (`+0x4c`), in `graphicCharacterInstanceSetClothVertexBuffers`,
//!   which still runs. The original's success, 0, is returned.
//! - `PhyreScene_RenderShadow` (`0x00653600`): the shadow casters'
//!   visibility, the cascades and the shadow maps' draws. The shadow
//!   manager's state only feeds the shadow draw of the same and the next
//!   frame (its kept rectangles are the next frame's clear), and the next
//!   shown frame recomputes it. Returns 0, as the original always does.
//!
//! **Effect capture while hidden and on restore:** while a frame is hidden
//! (unless `FFXU_HIDDEN_KEEP_DRAW=1`), `ffx_host::vfx` is disabled at the
//! boundary so `PhyreScene_DrawMostVFX` does not waste CPU reading cleared
//! dynamic vertex buffers or push empty particle draws into `vfx`. When
//! `ffxu_set_hidden(g, 0)` clears the flag on restore, it waits briefly (at
//! most 50 ms) for the first shown frame to run `FILL_KICK` and publish its
//! fresh `DrawMostVFX` capture so the first restored picture never draws
//! missing effects.
//!
//! `FFXU_HIDDEN_KEEP_DRAW=1` (Unity's `--hidden-keep-draw`) keeps every
//! skipped call while hidden (an A/B).

use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::time::{Duration, Instant};

use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `FFXApplication_animate(app)`: the frame boundary, then the update.
pub const ANIMATE: u32 = 0x0042_f520;
/// `JobSchedule_pppPart_fillBuffer_Kick(inline)` (cdecl).
pub const FILL_KICK: u32 = 0x0071_edb0;
/// `PRendererBase::renderMeshInstance(renderer; instance, contexts, x, y)`.
pub const RENDER_MESH_INSTANCE: u32 = crate::world_skip::RENDER_MESH_INSTANCE;
/// `PhyreScene_RenderShadow(scene)` (thiscall) -> 0.
pub const RENDER_SHADOW: u32 = 0x0065_3600;
/// `PhyreScene_DrawMostVFX(scene)` (thiscall): counts fresh shown captures.
pub const DRAW_MOST_VFX: u32 = crate::world_skip::DRAW_MOST_VFX;

/// Maximum time a restore waits for one shown frame to publish fresh effects.
const RESTORE_WAIT: Duration = Duration::from_millis(50);

/// What Unity asked for (`ffxu_set_hidden`), at any time.
static ASKED: AtomicBool = AtomicBool::new(false);
/// What this frame does, latched at the boundary (`ANIMATE`'s entry).
static FRAME_HIDDEN: AtomicBool = AtomicBool::new(false);
/// Whether a hidden frame keeps its draw (`FFXU_HIDDEN_KEEP_DRAW=1`).
static KEEP_DRAW: AtomicBool = AtomicBool::new(false);
/// Whether `ffx_host::vfx` is enabled in this run (false with `FFX_NO_VFX`).
static VFX_ALLOWED: AtomicBool = AtomicBool::new(true);
static HIDDEN_FRAMES: AtomicU64 = AtomicU64::new(0);
static SKIPPED_FILLS: AtomicU64 = AtomicU64::new(0);
static SKIPPED_MESHES: AtomicU64 = AtomicU64::new(0);
static SKIPPED_SHADOWS: AtomicU64 = AtomicU64::new(0);
static FRESH_VFX_FRAMES: AtomicU64 = AtomicU64::new(0);
static SHOWN_BOUNDARIES: AtomicU64 = AtomicU64::new(0);

/// Hooks the boundary and the skipped calls (before the boot).
pub fn register(table: &mut Table) {
    reset();
    KEEP_DRAW.store(
        keeps_draw(std::env::var_os("FFXU_HIDDEN_KEEP_DRAW").as_deref()),
        Ordering::Relaxed,
    );
    VFX_ALLOWED.store(std::env::var_os("FFX_NO_VFX").is_none(), Ordering::Relaxed);
    assert!(table.chain(ANIMATE, Link::Rust(boundary)));
    assert!(table.chain(FILL_KICK, Link::Rust(fill_kick)));
    assert!(table.chain(RENDER_MESH_INSTANCE, Link::Rust(render_mesh_instance)));
    assert!(table.chain(RENDER_SHADOW, Link::Rust(render_shadow)));
    assert!(table.chain(DRAW_MOST_VFX, Link::Rust(draw_most_vfx)));
}

/// Whether `ffx_host::vfx` capture should be enabled on this frame.
#[must_use]
pub(crate) fn vfx_enabled_for(allowed: bool, frame_hidden: bool, keep_draw: bool) -> bool {
    allowed && !(frame_hidden && !keep_draw)
}

/// `FFXU_HIDDEN_KEEP_DRAW`: `1` keeps the game's draw while hidden.
#[must_use]
pub fn keeps_draw(v: Option<&std::ffi::OsStr>) -> bool {
    v.is_some_and(|v| v == "1")
}

/// Clears the asked and latched hidden flags (on boot and game stop so the
/// process-wide atomics can never stick across runs).
pub fn reset() {
    ASKED.store(false, Ordering::Release);
    FRAME_HIDDEN.store(false, Ordering::Release);
}

/// Unity's word: the window is minimized (true) or shown again (false).
/// Takes effect at the next frame boundary.
pub fn set_hidden(on: bool) {
    ASKED.store(on, Ordering::Release);
}

/// Sets the hidden flag; when restoring from a hidden frame while the game is
/// running and unpaused, waits up to [`RESTORE_WAIT`] for the first shown
/// frame to publish its effect capture so the first restored picture never
/// draws missing particle effects.
pub fn set_hidden_wait(on: bool, can_wait: bool) {
    let vfx0 = FRESH_VFX_FRAMES.load(Ordering::Acquire);
    let shown0 = SHOWN_BOUNDARIES.load(Ordering::Acquire);
    let was_frame = FRAME_HIDDEN.load(Ordering::Acquire);
    let was = ASKED.swap(on, Ordering::AcqRel);
    if on || !was || !was_frame || !can_wait || KEEP_DRAW.load(Ordering::Relaxed) {
        return;
    }
    let deadline = Instant::now() + RESTORE_WAIT;
    while Instant::now() < deadline {
        if FRESH_VFX_FRAMES.load(Ordering::Acquire) > vfx0
            || SHOWN_BOUNDARIES.load(Ordering::Acquire) >= shown0.saturating_add(2)
        {
            break;
        }
        std::thread::sleep(Duration::from_millis(1));
    }
}

/// What Unity last asked for.
#[must_use]
pub fn asked() -> bool {
    ASKED.load(Ordering::Acquire)
}

/// Whether the frame running now is a hidden one.
#[must_use]
pub fn frame_hidden() -> bool {
    FRAME_HIDDEN.load(Ordering::Acquire)
}

/// What was skipped so far (diagnostics, the self-check's line).
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Counts {
    /// Frames run hidden.
    pub frames: u64,
    /// Particle fill kicks skipped.
    pub fills: u64,
    /// Mesh draws skipped.
    pub meshes: u64,
    /// Shadow passes skipped.
    pub shadows: u64,
}

/// What was skipped so far.
#[must_use]
pub fn counts() -> Counts {
    Counts {
        frames: HIDDEN_FRAMES.load(Ordering::Relaxed),
        fills: SKIPPED_FILLS.load(Ordering::Relaxed),
        meshes: SKIPPED_MESHES.load(Ordering::Relaxed),
        shadows: SKIPPED_SHADOWS.load(Ordering::Relaxed),
    }
}

/// The boundary: this frame's state from what was asked, read once, so
/// the update and the draw after it follow the same answer.
fn boundary(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        let hidden = latch();
        let vfx_on = vfx_enabled_for(
            VFX_ALLOWED.load(Ordering::Relaxed),
            hidden,
            KEEP_DRAW.load(Ordering::Relaxed),
        );
        e.shared().vfx.set_enabled(vfx_on);
    }
    next.call(e, args)
}

/// Copies the asked state to the frame's (the boundary's step).
fn latch() -> bool {
    let hidden = ASKED.load(Ordering::Acquire);
    FRAME_HIDDEN.store(hidden, Ordering::Release);
    if hidden {
        HIDDEN_FRAMES.fetch_add(1, Ordering::Relaxed);
    } else {
        SHOWN_BOUNDARIES.fetch_add(1, Ordering::Release);
    }
    hidden
}

/// Whether a skippable call is skipped now: a hidden frame, on the main
/// thread, unless the A/B keeps the draw.
fn skips(main: bool) -> bool {
    main && FRAME_HIDDEN.load(Ordering::Acquire) && !KEEP_DRAW.load(Ordering::Relaxed)
}

fn fill_kick(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if skips(e.is_main()) {
        SKIPPED_FILLS.fetch_add(1, Ordering::Relaxed);
        // `updateFFX`'s result, which its caller drops
        return Ret::eax(0);
    }
    next.call(e, args)
}

fn render_mesh_instance(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if skips(e.is_main()) {
        SKIPPED_MESHES.fetch_add(1, Ordering::Relaxed);
        // the original's success
        return Ret::eax(0);
    }
    next.call(e, args)
}

fn render_shadow(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if skips(e.is_main()) {
        SKIPPED_SHADOWS.fetch_add(1, Ordering::Relaxed);
        // the original's only result
        return Ret::eax(0);
    }
    next.call(e, args)
}

fn draw_most_vfx(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let r = next.call(e, args);
    if e.is_main() && !FRAME_HIDDEN.load(Ordering::Acquire) {
        FRESH_VFX_FRAMES.fetch_add(1, Ordering::Release);
    }
    r
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ffi::OsStr;
    use std::sync::Mutex;

    /// The flag is process-wide: the tests that move it take turns.
    static TURN: Mutex<()> = Mutex::new(());

    #[test]
    fn nothing_is_skipped_while_shown() {
        let _t = TURN.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
        set_hidden(false);
        latch();
        assert!(!frame_hidden());
        assert!(!skips(true), "nothing is skipped while the window is shown");
        assert!(!skips(false));
    }

    #[test]
    fn hidden_takes_effect_at_the_boundary_and_only_on_the_main_thread() {
        let _t = TURN.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
        set_hidden(false);
        latch();
        let before = counts().frames;
        set_hidden(true);
        assert!(asked());
        assert!(!skips(true), "not mid-frame: the frame running now was shown");
        latch();
        assert!(frame_hidden());
        assert_eq!(counts().frames, before + 1);
        assert!(skips(true));
        assert!(!skips(false), "other threads' calls are never skipped");
        // restore: the hidden frame ends at the next boundary, not mid-frame
        set_hidden(false);
        assert!(skips(true));
        latch();
        assert!(!skips(true));
        assert_eq!(counts().frames, before + 1, "a shown frame isn't counted");
    }

    #[test]
    fn reset_clears_asked_and_frame_hidden() {
        let _t = TURN.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
        set_hidden(true);
        latch();
        assert!(asked());
        assert!(frame_hidden());
        reset();
        assert!(!asked());
        assert!(!frame_hidden());
        assert!(!skips(true));
    }

    #[test]
    fn the_keep_draw_switch() {
        assert!(!keeps_draw(None));
        assert!(!keeps_draw(Some(OsStr::new("0"))));
        assert!(keeps_draw(Some(OsStr::new("1"))));
    }

    #[test]
    fn vfx_capture_pauses_only_on_skipped_hidden_frames() {
        assert!(vfx_enabled_for(true, false, false));
        assert!(!vfx_enabled_for(true, true, false));
        assert!(vfx_enabled_for(true, true, true));
        assert!(!vfx_enabled_for(false, false, false));
        assert!(!vfx_enabled_for(false, true, true));
    }

    #[test]
    fn the_hooks_go_on_ported_entries() {
        let mut table = ffx_host::ports::table();
        let hooked = [
            ANIMATE,
            FILL_KICK,
            RENDER_MESH_INSTANCE,
            RENDER_SHADOW,
            DRAW_MOST_VFX,
        ];
        for addr in hooked {
            assert!(table.get(addr).is_some(), "{addr:#x} is in ffx-host's table");
        }
        register(&mut table);
        for addr in hooked {
            let entry = table.get(addr).expect("still registered");
            assert!(
                matches!(entry.port, ffx_host::table::Port::Chain(_)),
                "{addr:#x} is a hook chain"
            );
        }
    }
}
