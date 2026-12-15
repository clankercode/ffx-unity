// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lanes B110 (`kilika-road`) & B393 (`desert-sand`): keeps field effects working
//! cleanly while an FFXU camera mode (Third person, First person or Free) is drawing.
//!
//! FFX culls, fades, anchors, billboards and backface-culls field effects against
//! its own fixed game camera in five places:
//! 1. `pppCheckViewCylinder` (`0x00728f10`) in `pppFpLoop`: skips whole field
//!    programs (`entry + 0x44 == 0`) outside the game camera's view cylinder.
//! 2. `updateVFXRenderDataShapeField` (`0x0071a4e0`): fades quads to RGBA 0
//!    behind/within 4 u of the game camera (`obj + 2` bit `0x400`) and Z-clips
//!    quads behind the game camera (`obj + 0x1c` second matrix ->
//!    `VertexGroupApplyZMatZClip`). Clearing `0x400` and `obj + 0x1c` for the
//!    call draws the quad cleanly in world/view space via `obj + 0x10` without
//!    touching `VertexGroupApplyZMatZClip`'s `1/w` path.
//! 3. `JobSchedule_pppPart_fillBuffer_drawShp_00727110` (`0x00727110`, runs on
//!    job worker threads): same near-game-camera fade (`part + 0x44` bit
//!    `0x400`) and Z-clip (`part + 1` flag).
//! 4. `updateVFXRenderDataShp_OShapeVu1` (`0x0071c0b0`): same `obj + 0x1c`
//!    Z-matrix clip for `OShapeVu1` shapes.
//! 5. Lane B393 (`pppFpLoop` `0x00729ab0` + `MsCopyCameraMatrix` `0x007c0070`):
//!    supplies FFXU's drawn camera view matrix to `g_pppCameraMatrix`
//!    (`0x0230ff60`) for the duration of `pppFpLoop` (and restores both
//!    `g_pppCameraMatrix` and `g_pppFillMatrix` on return). `pppFpLoop` then
//!    computes `g_pppFillMatrix = inv(g_pppCameraMatrix)` and `g_pppFpWoodMatrix`
//!    from the drawn camera, so:
//!    - camera-attached effects (`pppDrawMdlCameraDraw`, `pppDrawMdlCameraLoopDraw`,
//!      `pppDrawMdlInfDraw`, `pppDrawShapeCameraDraw`, `pppDrawShapeCameraDisPosDraw`,
//!      `pppDrawRainDraw`) anchor around the drawn camera instead of floating around
//!      the invisible game camera (e.g. Sanubia's faceted sand sphere `bika03-fp14`);
//!    - billboarded field particles face the drawn camera while `inv(V) * (V * W)`
//!      keeps world-space effects at their exact world positions;
//!    - `drawMdl` (`0x0071f320`) flag `0x10` CPU winding tests (`front()`) cull
//!      against the drawn camera instead of dropping the half of the mesh facing
//!      away from the invisible game camera.
//!
//!    `MsCopyCameraMatrix` calls whose destination is not `g_pppCameraMatrix`
//!    (such as `UpdatePhyreViewProjectionMatrix`'s stack matrix) pass straight
//!    through untouched.
//!
//! In Game camera mode (`BYPASS == false`), every hook passes straight through
//! with zero memory writes so the game's own visibility tests and effects stay
//! bit-identical.

use std::cell::Cell;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::{Arc, Mutex};

use ffx_bridge::Global;
use ffx_host::arena::{Arena, ArenaMem};
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `pppCheckViewCylinder(m, v, far, radius, height)` (`0x00728f10`, cdecl).
pub const PPP_CHECK_VIEW_CYLINDER: u32 = 0x0072_8f10;
/// `updateVFXRenderDataShapeField(lo, hi, shape, obj)` (`0x0071a4e0`, cdecl).
pub const UPDATE_SHAPE_FIELD: u32 = 0x0071_a4e0;
/// `JobSchedule_pppPart_fillBuffer_drawShp_00727110(part)` (`0x00727110`, cdecl).
pub const DRAW_SHP_JOB: u32 = 0x0072_7110;
/// `updateVFXRenderDataShp_OShapeVu1(lo, hi, shape, obj)` (`0x0071c0b0`, cdecl).
pub const UPDATE_OSHAPE_VU1: u32 = 0x0071_c0b0;
/// `pppFpLoop()` (`0x00729ab0`, cdecl).
pub const PPP_FP_LOOP: u32 = 0x0072_9ab0;
/// `MsCopyCameraMatrix(out)` (`0x007c0070`, cdecl).
pub const MS_COPY_CAMERA_MATRIX: u32 = 0x007c_0070;

/// `g_pppCameraMatrix` (`0x0230ff60`, 4x4 row-vector view matrix).
const PPP_CAMERA_MATRIX: Global<u32> = Global::new(0x0230_ff60);
/// `g_pppFillMatrix` (`0x0230fca0`, inverse of `g_pppCameraMatrix`).
const PPP_FILL_MATRIX: Global<u32> = Global::new(0x0230_fca0);

const FLAG_CAMERA_FADE: u16 = 0x400;

static BYPASS: AtomicBool = AtomicBool::new(false);
static BYPASSED: AtomicU64 = AtomicU64::new(0);
static OWN_CAMERA: Mutex<Option<[f32; 16]>> = Mutex::new(None);
static OWN_CAMERA_APPLIED: AtomicU64 = AtomicU64::new(0);

thread_local! {
    static IN_FP_LOOP: Cell<bool> = const { Cell::new(false) };
}

/// Chains the field-effect visibility and own-camera hooks before boot (starts off for Game camera).
pub fn register(table: &mut Table) {
    reset();
    assert!(table.chain(PPP_CHECK_VIEW_CYLINDER, Link::Rust(check_view_cylinder)));
    assert!(table.chain(UPDATE_SHAPE_FIELD, Link::Rust(update_shape_field)));
    assert!(table.chain(DRAW_SHP_JOB, Link::Rust(draw_shp_job)));
    assert!(table.chain(UPDATE_OSHAPE_VU1, Link::Rust(update_oshape_vu1)));
    assert!(table.chain(PPP_FP_LOOP, Link::Rust(ppp_fp_loop)));
    assert!(table.chain(MS_COPY_CAMERA_MATRIX, Link::Rust(ms_copy_camera_matrix)));
}

/// Turns the field-effect camera-frustum cull bypass on (own cameras) or off (Game camera).
pub fn set_bypass(on: bool) {
    BYPASS.store(on, Ordering::Relaxed);
}

/// Whether the field-effect cull bypass is currently active.
#[cfg(test)]
#[must_use]
pub fn bypass() -> bool {
    BYPASS.load(Ordering::Relaxed)
}

/// How many game-camera effect cull/fade checks were bypassed since boot (diagnostics).
#[must_use]
pub fn bypassed() -> u64 {
    BYPASSED.load(Ordering::Relaxed)
}

/// Lane B393: sets or clears FFXU's drawn camera view matrix (16 floats, FFX field-space
/// `g_pppCameraMatrix` layout) used inside `pppFpLoop` while `BYPASS` is active. Any
/// non-finite element clears the override so a broken camera never corrupts VFX memory.
pub fn set_own_camera(view: Option<[f32; 16]>) {
    let valid = view.filter(|m| m.iter().all(|v| v.is_finite()));
    let mut slot = OWN_CAMERA
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner);
    *slot = valid;
}

/// The currently stored own-camera view matrix, if any.
#[cfg(test)]
#[must_use]
pub fn own_camera() -> Option<[f32; 16]> {
    *OWN_CAMERA
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
}

fn read_own_camera() -> Option<[f32; 16]> {
    *OWN_CAMERA
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
}

/// Lane B393: how many `pppFpLoop` camera-matrix copies used FFXU's drawn camera since boot.
#[must_use]
pub fn own_camera_applied() -> u64 {
    OWN_CAMERA_APPLIED.load(Ordering::Relaxed)
}

/// Resets the bypass state, own-camera view matrix, and diagnostic counters on boot or stop.
pub fn reset() {
    BYPASS.store(false, Ordering::Relaxed);
    BYPASSED.store(0, Ordering::Relaxed);
    OWN_CAMERA_APPLIED.store(0, Ordering::Relaxed);
    set_own_camera(None);
}

/// Pure decision helper: `MsCopyCameraMatrix(out)` is replaced with FFXU's drawn camera
/// only while own-camera bypass is active, inside `pppFpLoop`, and only when writing
/// directly to `g_pppCameraMatrix` (`0x0230ff60`).
#[must_use]
pub const fn should_override_camera_copy(
    bypass_on: bool,
    in_fp_loop: bool,
    out_addr: u32,
    ppp_camera_addr: u32,
) -> bool {
    bypass_on && in_fp_loop && out_addr != 0 && out_addr == ppp_camera_addr
}

struct RestoreU16 {
    arena: Arc<Arena>,
    addr: u32,
    saved: u16,
}

impl Drop for RestoreU16 {
    fn drop(&mut self) {
        self.arena.write_bytes(self.addr, &self.saved.to_le_bytes());
    }
}

struct RestoreU32 {
    arena: Arc<Arena>,
    addr: u32,
    saved: u32,
}

impl Drop for RestoreU32 {
    fn drop(&mut self) {
        self.arena.write_bytes(self.addr, &self.saved.to_le_bytes());
    }
}

struct RestoreU8 {
    arena: Arc<Arena>,
    addr: u32,
    saved: u8,
}

impl Drop for RestoreU8 {
    fn drop(&mut self) {
        self.arena.write_bytes(self.addr, &[self.saved]);
    }
}

struct RestoreBytes64 {
    arena: Arc<Arena>,
    addr: u32,
    saved: [u8; 64],
}

impl Drop for RestoreBytes64 {
    fn drop(&mut self) {
        self.arena.write_bytes(self.addr, &self.saved);
    }
}

struct InFpLoopGuard {
    prev: bool,
}

impl Drop for InFpLoopGuard {
    fn drop(&mut self) {
        IN_FP_LOOP.with(|c| c.set(self.prev));
    }
}

fn read_u16(arena: &Arena, addr: u32) -> Option<u16> {
    if !arena.is_mapped(addr, 2) {
        return None;
    }
    let mut b = [0u8; 2];
    arena.read_bytes(addr, &mut b);
    Some(u16::from_le_bytes(b))
}

fn read_u32(arena: &Arena, addr: u32) -> Option<u32> {
    if !arena.is_mapped(addr, 4) {
        return None;
    }
    let mut b = [0u8; 4];
    arena.read_bytes(addr, &mut b);
    Some(u32::from_le_bytes(b))
}

fn read_u8(arena: &Arena, addr: u32) -> Option<u8> {
    if !arena.is_mapped(addr, 1) {
        return None;
    }
    let mut b = [0u8; 1];
    arena.read_bytes(addr, &mut b);
    Some(b[0])
}

fn save_bytes64(arena: &Arc<Arena>, addr: u32) -> Option<RestoreBytes64> {
    if !arena.is_mapped(addr, 64) {
        return None;
    }
    let mut saved = [0u8; 64];
    arena.read_bytes(addr, &mut saved);
    Some(RestoreBytes64 {
        arena: Arc::clone(arena),
        addr,
        saved,
    })
}

fn ppp_fp_loop(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !BYPASS.load(Ordering::Relaxed) || !e.is_main() || read_own_camera().is_none() {
        return next.call(e, args);
    }
    let arena = Arc::clone(e.arena());
    let mem = ArenaMem {
        arena: Arc::clone(&arena),
    };
    let cam_addr = PPP_CAMERA_MATRIX.ptr(&mem).addr;
    let fill_addr = PPP_FILL_MATRIX.ptr(&mem).addr;
    let restore_cam = save_bytes64(&arena, cam_addr);
    let restore_fill = save_bytes64(&arena, fill_addr);
    let prev = IN_FP_LOOP.with(|c| c.replace(true));
    let guard = InFpLoopGuard { prev };
    let ret = next.call(e, args);
    drop(guard);
    drop(restore_fill);
    drop(restore_cam);
    ret
}

fn ms_copy_camera_matrix(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !IN_FP_LOOP.with(Cell::get) {
        return next.call(e, args);
    }
    let out = args.stack.first().copied().unwrap_or(0);
    let mem = ArenaMem {
        arena: Arc::clone(e.arena()),
    };
    let cam_addr = PPP_CAMERA_MATRIX.ptr(&mem).addr;
    if should_override_camera_copy(BYPASS.load(Ordering::Relaxed), true, out, cam_addr)
        && let Some(view) = read_own_camera()
        && e.arena().is_mapped(out, 64)
    {
        let mut bytes = [0u8; 64];
        for (i, v) in view.iter().enumerate() {
            bytes[4 * i..4 * i + 4].copy_from_slice(&v.to_le_bytes());
        }
        e.arena().write_bytes(out, &bytes);
        OWN_CAMERA_APPLIED.fetch_add(1, Ordering::Relaxed);
        return Ret::eax(out);
    }
    next.call(e, args)
}

fn check_view_cylinder(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if BYPASS.load(Ordering::Relaxed) && e.is_main() {
        BYPASSED.fetch_add(1, Ordering::Relaxed);
        return Ret::eax(0);
    }
    next.call(e, args)
}

fn update_shape_field(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !BYPASS.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    let obj = args.stack.get(3).copied().unwrap_or(0);
    if obj == 0 {
        return next.call(e, args);
    }
    let arena = Arc::clone(e.arena());
    let mut restore_flags = None;
    let mut restore_second = None;
    let mut touched = false;

    let flags_addr = obj.wrapping_add(2);
    if let Some(flags) = read_u16(&arena, flags_addr)
        && (flags & FLAG_CAMERA_FADE) != 0
    {
        let cleared = flags & !FLAG_CAMERA_FADE;
        arena.write_bytes(flags_addr, &cleared.to_le_bytes());
        restore_flags = Some(RestoreU16 {
            arena: Arc::clone(&arena),
            addr: flags_addr,
            saved: flags,
        });
        touched = true;
    }

    let second_addr = obj.wrapping_add(0x1c);
    if let Some(second) = read_u32(&arena, second_addr)
        && second != 0
    {
        arena.write_bytes(second_addr, &0u32.to_le_bytes());
        restore_second = Some(RestoreU32 {
            arena,
            addr: second_addr,
            saved: second,
        });
        touched = true;
    }

    if touched {
        BYPASSED.fetch_add(1, Ordering::Relaxed);
    }
    let ret = next.call(e, args);
    drop(restore_second);
    drop(restore_flags);
    ret
}

fn draw_shp_job(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !BYPASS.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    let part = args.stack.first().copied().unwrap_or(0);
    if part == 0 {
        return next.call(e, args);
    }
    let arena = Arc::clone(e.arena());
    let mut restore_zflag = None;
    let mut restore_flags = None;
    let mut touched = false;

    let zflag_addr = part.wrapping_add(1);
    if let Some(zflag) = read_u8(&arena, zflag_addr)
        && zflag != 0
    {
        arena.write_bytes(zflag_addr, &[0u8]);
        restore_zflag = Some(RestoreU8 {
            arena: Arc::clone(&arena),
            addr: zflag_addr,
            saved: zflag,
        });
        touched = true;
    }

    let flags_addr = part.wrapping_add(0x44);
    if let Some(flags) = read_u16(&arena, flags_addr)
        && (flags & FLAG_CAMERA_FADE) != 0
    {
        let cleared = flags & !FLAG_CAMERA_FADE;
        arena.write_bytes(flags_addr, &cleared.to_le_bytes());
        restore_flags = Some(RestoreU16 {
            arena,
            addr: flags_addr,
            saved: flags,
        });
        touched = true;
    }

    if touched {
        BYPASSED.fetch_add(1, Ordering::Relaxed);
    }
    let ret = next.call(e, args);
    drop(restore_flags);
    drop(restore_zflag);
    ret
}

fn update_oshape_vu1(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !BYPASS.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    let obj = args.stack.get(3).copied().unwrap_or(0);
    if obj == 0 {
        return next.call(e, args);
    }
    let arena = Arc::clone(e.arena());
    let second_addr = obj.wrapping_add(0x1c);
    let restore_second = read_u32(&arena, second_addr).filter(|&s| s != 0).map(|saved| {
        arena.write_bytes(second_addr, &0u32.to_le_bytes());
        BYPASSED.fetch_add(1, Ordering::Relaxed);
        RestoreU32 {
            arena,
            addr: second_addr,
            saved,
        }
    });
    let ret = next.call(e, args);
    drop(restore_second);
    ret
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_hooks_chain_onto_ported_effect_cull_entries() {
        let mut table = ffx_host::ports::table();
        for addr in [
            PPP_CHECK_VIEW_CYLINDER,
            UPDATE_SHAPE_FIELD,
            DRAW_SHP_JOB,
            UPDATE_OSHAPE_VU1,
            PPP_FP_LOOP,
            MS_COPY_CAMERA_MATRIX,
        ] {
            assert!(
                table.get(addr).is_some(),
                "ffx-host ports effect cull entry {addr:#x}"
            );
        }
        register(&mut table);
        for addr in [
            PPP_CHECK_VIEW_CYLINDER,
            UPDATE_SHAPE_FIELD,
            DRAW_SHP_JOB,
            UPDATE_OSHAPE_VU1,
            PPP_FP_LOOP,
            MS_COPY_CAMERA_MATRIX,
        ] {
            let entry = table.get(addr).expect("still registered");
            assert!(
                matches!(entry.port, ffx_host::table::Port::Chain(_)),
                "{addr:#x} is a hook chain now"
            );
        }
        assert!(!bypass(), "starts off so Game camera keeps exact culling");
        assert_eq!(bypassed(), 0);
        set_bypass(true);
        assert!(bypass());
        reset();
        assert!(!bypass());
    }

    #[test]
    fn fp_loop_and_camera_copy_hooks_are_chained_for_own_camera_vfx() {
        // Lane B393 (desert-sand): own cameras must supply their view matrix to
        // pppFpLoop's g_pppCameraMatrix copy so camera-attached VFX (like
        // bika03-fp14's sand sphere) and drawMdl 0x10 backface culling use the
        // drawn camera instead of the invisible game camera.
        let mut table = ffx_host::ports::table();
        register(&mut table);
        for addr in [PPP_FP_LOOP, MS_COPY_CAMERA_MATRIX] {
            let entry = table.get(addr).expect("ported in ffx-host");
            assert!(
                matches!(entry.port, ffx_host::table::Port::Chain(_)),
                "{addr:#x} must be chained by vfx_cull::register"
            );
        }
    }

    #[test]
    fn own_camera_matrix_roundtrips_rejects_non_finite_and_resets() {
        reset();
        assert_eq!(own_camera(), None);
        assert_eq!(own_camera_applied(), 0);
        let ident = [
            1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 10.0, -20.0, 30.0, 1.0,
        ];
        set_own_camera(Some(ident));
        assert_eq!(own_camera(), Some(ident));

        // Non-finite elements must clear the override rather than corrupt game memory.
        let mut bad = ident;
        bad[12] = f32::NAN;
        set_own_camera(Some(bad));
        assert_eq!(own_camera(), None);

        set_own_camera(Some(ident));
        assert_eq!(own_camera(), Some(ident));
        reset();
        assert_eq!(own_camera(), None);
        assert_eq!(own_camera_applied(), 0);
    }

    #[test]
    fn camera_copy_override_triggers_only_for_ppp_camera_matrix_inside_fp_loop() {
        let cam = 0x0230_ff60;
        let stack_local = 0x0019_f000;
        assert!(
            !should_override_camera_copy(false, true, cam, cam),
            "Game camera mode never overrides"
        );
        assert!(
            !should_override_camera_copy(true, false, cam, cam),
            "outside pppFpLoop (e.g. battle/scripts) never overrides"
        );
        assert!(
            !should_override_camera_copy(true, true, stack_local, cam),
            "UpdatePhyreViewProjectionMatrix local matrix copy stays on game camera"
        );
        assert!(
            !should_override_camera_copy(true, true, 0, cam),
            "null destination never overrides"
        );
        assert!(
            should_override_camera_copy(true, true, cam, cam),
            "pppFpLoop's copy into g_pppCameraMatrix uses FFXU's drawn camera"
        );
    }
}
