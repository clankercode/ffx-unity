// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane B110 (`kilika-road`): bypasses the game's game-camera visibility tests
//! and near-game-camera fades on field effects while an FFXU camera mode
//! (Third person, First person or Free) is drawing.
//!
//! FFX culls or extinguishes field effects against its own fixed game camera in
//! four places:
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
//!
//! In Game camera mode (`BYPASS == false`), every hook passes straight through
//! with zero memory writes so the game's own visibility tests stay untouched.

use std::sync::Arc;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};

use ffx_host::arena::Arena;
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

const FLAG_CAMERA_FADE: u16 = 0x400;

static BYPASS: AtomicBool = AtomicBool::new(false);
static BYPASSED: AtomicU64 = AtomicU64::new(0);

/// Chains the field-effect visibility hooks before boot (starts off for Game camera).
pub fn register(table: &mut Table) {
    reset();
    assert!(table.chain(PPP_CHECK_VIEW_CYLINDER, Link::Rust(check_view_cylinder)));
    assert!(table.chain(UPDATE_SHAPE_FIELD, Link::Rust(update_shape_field)));
    assert!(table.chain(DRAW_SHP_JOB, Link::Rust(draw_shp_job)));
    assert!(table.chain(UPDATE_OSHAPE_VU1, Link::Rust(update_oshape_vu1)));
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

/// Resets the bypass state and diagnostic counter on boot or stop.
pub fn reset() {
    BYPASS.store(false, Ordering::Relaxed);
    BYPASSED.store(0, Ordering::Relaxed);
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
}
