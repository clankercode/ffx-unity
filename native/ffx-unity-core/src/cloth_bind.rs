// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane B209 (`load-prefetch`): the cloth bind of a room's characters off the executor's call path.
//!
//! After B206 the largest main-thread stall left in a heavy room load was `Ch_Allocate2`
//! (`0x00825650`): 20-105 ms per cloth character (save 90: six of them, 300+ ms in one update).
//! The trace probes (`FFXU_LOAD_STALLS_TRACE=1`) put all of it in
//! `Ch_OnCharacterInstanceLoaded` -> `Ch_PreCalcActiveClothMesh` (`0x00827e90`), which places every
//! cloth vertex on a triangle of its model with `InsideTriangle` (`0x00828c10`). That port loops
//! over up to 768 triangles per vertex and, per triangle, calls `passThisTriangle`,
//! `FFXVu0ApplyMatrix` (three times), `Sg_VecSub` (twice), `Sg_VecCross` and `Sg_VecDot` (three
//! times) through `Exec::call`, then up to 50 passes that call `passThisTriangle` again: millions
//! of executor round trips per character for a few microseconds of arithmetic each.
//!
//! The hook below runs the same upstream port (`ffx_chara::cloth::bridge::inside_triangle`) over
//! the arena, but hands those pure helpers straight to their own upstream ports
//! (`ffx_sg::vec::bridge`, `ffx_sg::triangle`, `ffx_ps2::vu0::bridge`; the memset thunk is a plain
//! fill). Those are the very functions the executor's table would run for them, so every byte and
//! every x87 rounding is the same; anything else the port calls (`dbgPrintf` for "no points") still
//! goes through `Exec::call`. The helpers are only taken directly when the table holds their plain
//! ports (nothing chained or wrapped onto them); otherwise the hook stays out of the way.
//!
//! `FFXU_FAST_LOAD=0` (the player's `--no-fast-load`) turns it off with the other load fixes;
//! `FFXU_FAST_LOAD_VERIFY=1` (`--fast-load-verify`) runs both and compares the three candidate tables,
//! the outputs and `eax` (`verify=N/M`, see `load_stalls`).

use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};

use ffx_bridge::route::{Conv, Router as _};
use ffx_host::arena::Arena;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Port, Ret, Table};

/// `InsideTriangle(chr, pos, model, code, &u, &v, &w, &dist)` (cdecl, 8 words).
pub const INSIDE_TRIANGLE: u32 = 0x0082_8c10;

const MEMSET_THUNK: u32 = 0x0094_964c;
const PASS_THIS_TRIANGLE: u32 = 0x0082_9870;
const VU0_APPLY_MATRIX: u32 = 0x006e_d2e0;
const VEC_SUB: u32 = 0x0082_4da0;
const VEC_CROSS: u32 = 0x0082_95a0;
const VEC_DOT: u32 = 0x0082_4d40;

/// The port's candidate tables (`TRI_BARY` 0x3000 bytes, `TRI_DIST` and `TRI_SIGNED` 0xc00 each).
const TRI_TABLES: [(u32, usize); 3] = [(0x023c_5d00, 0x3000), (0x023c_5100, 0xc00), (0x023c_4500, 0xc00)];

/// The scratch frame the port needs (the original's locals below `ebp`).
const SCRATCH_BYTES: u32 = 0x148;

/// Largest memset the direct path does itself (the port's are 0x3000 and 0xc00).
const MAX_FILL: u32 = 0x4000;

static ENABLED: AtomicBool = AtomicBool::new(false);
static FAST_CALLS: AtomicU64 = AtomicU64::new(0);
static DIRECT_HELPERS: AtomicU64 = AtomicU64::new(0);
static ROUTED_HELPERS: AtomicU64 = AtomicU64::new(0);

/// Chains the fast path onto `InsideTriangle` when the table holds plain ports for every helper it
/// takes directly; returns whether it is on.
pub fn register(table: &mut Table, fast: bool) -> bool {
    let helpers_plain = [PASS_THIS_TRIANGLE, VU0_APPLY_MATRIX, VEC_SUB, VEC_CROSS, VEC_DOT]
        .iter()
        .all(|&a| matches!(table.get(a).map(|e| &e.port), Some(Port::Routed(_))));
    let target_ok = table.get(INSIDE_TRIANGLE).is_some();
    let on = fast && helpers_plain && target_ok;
    ENABLED.store(on, Ordering::Relaxed);
    if on {
        assert!(table.chain(INSIDE_TRIANGLE, Link::Rust(hook)), "no port at InsideTriangle");
    } else if fast {
        eprintln!(
            "ffxu cloth-bind: off (helpers plain {helpers_plain}, InsideTriangle ported {target_ok})"
        );
    }
    on
}

/// Calls the fast path took, helper calls it made directly and through the executor (diagnostics).
#[must_use]
pub fn counts() -> (u64, u64, u64) {
    (
        FAST_CALLS.load(Ordering::Relaxed),
        DIRECT_HELPERS.load(Ordering::Relaxed),
        ROUTED_HELPERS.load(Ordering::Relaxed),
    )
}

/// Game memory straight from the arena, for the upstream ports.
struct ArenaMem<'a>(&'a Arena);

impl ffx_bridge::Mem for ArenaMem<'_> {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) {
        self.0.read_bytes(addr, out);
    }

    fn write_bytes(&mut self, addr: u32, data: &[u8]) {
        self.0.write_bytes(addr, data);
    }

    fn image_base(&self) -> u32 {
        ffx_bridge::IMAGE_BASE
    }
}

/// One of the pure helpers, run by its own port; `None` for anything else.
fn direct(mem: &mut ArenaMem<'_>, f: u32, a: &[u32]) -> Option<u32> {
    let arg = |i: usize| a.get(i).copied().unwrap_or(0);
    match f {
        VEC_SUB => ffx_sg::vec::bridge::sub(mem, arg(0), arg(1), arg(2)),
        VEC_CROSS => ffx_sg::vec::bridge::cross(mem, arg(0), arg(1), arg(2)),
        VEC_DOT => ffx_sg::vec::bridge::dot(mem, arg(0), arg(1), arg(2)),
        VU0_APPLY_MATRIX => {
            return Some(ffx_ps2::vu0::bridge::apply_matrix(mem, arg(0), arg(1), arg(2)));
        }
        PASS_THIS_TRIANGLE => {
            use ffx_sg::lo16;
            return Some(ffx_sg::triangle::pass_this_triangle(
                lo16(arg(0)),
                lo16(arg(1)),
                lo16(arg(2)),
                lo16(arg(3)),
                lo16(arg(4)),
            ));
        }
        MEMSET_THUNK => {
            let (dst, n) = (arg(0), arg(2));
            if n > MAX_FILL || !mem.0.is_mapped(dst, n as usize) {
                return None;
            }
            #[allow(clippy::cast_possible_truncation)] // memset stores the low byte
            let fill = vec![arg(1) as u8; n as usize];
            mem.0.write_bytes(dst, &fill);
            return Some(dst);
        }
        _ => return None,
    }
    Some(0)
}

/// Runs the upstream `InsideTriangle` port with the pure helpers called directly; `eax`.
fn run_fast(e: &mut Exec, a: &[u32; 8]) -> u32 {
    let arena = std::sync::Arc::clone(e.arena());
    let mut mem = ArenaMem(&arena);
    let scratch = e.frame_alloc(SCRATCH_BYTES);
    let out = ffx_chara::cloth::bridge::TriangleOut { u: a[4], v: a[5], w: a[6], dist: a[7] };
    let mut call = |m: &mut ArenaMem<'_>, f: u32, args: &[u32]| -> u32 {
        if let Some(v) = direct(m, f, args) {
            DIRECT_HELPERS.fetch_add(1, Ordering::Relaxed);
            return v;
        }
        ROUTED_HELPERS.fetch_add(1, Ordering::Relaxed);
        let args = Args { ecx: 0, edx: 0, stack: args.to_vec(), slots: 0 };
        e.call(f, Conv::Cdecl, &args).map_or(0, |r| r.eax)
    };
    let r = ffx_chara::cloth::bridge::inside_triangle(
        &mut mem, a[0], a[1], a[2], a[3], out, scratch, &mut call,
    );
    e.frame_free(scratch);
    r
}

fn hook(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ENABLED.load(Ordering::Relaxed) || !crate::load_stalls::fast_enabled() {
        return next.call(e, args);
    }
    let a: [u32; 8] = std::array::from_fn(|i| args.arg(Conv::Cdecl, i));
    if crate::load_stalls::verify_enabled() {
        return verify(e, args, next, &a);
    }
    FAST_CALLS.fetch_add(1, Ordering::Relaxed);
    Ret::eax(run_fast(e, &a))
}

/// Every span `InsideTriangle` writes: the three candidate tables and the four outputs.
fn spans(arena: &Arena, a: &[u32; 8]) -> crate::fast_verify::Spans {
    let mut s = crate::fast_verify::Spans::default();
    for (addr, len) in TRI_TABLES {
        s.add(arena, addr, len);
    }
    for &out in &a[4..8] {
        s.add(arena, out, 4);
    }
    s
}

/// Verify mode: the fast run first (its bytes kept), every span put back, then the game's port;
/// the game's result stays.
fn verify(e: &mut Exec, args: &Args, next: Next, a: &[u32; 8]) -> Ret {
    let mut s = spans(e.arena(), a);
    s.save(e.arena());
    let fast_eax = run_fast(e, a);
    FAST_CALLS.fetch_add(1, Ordering::Relaxed);
    let mut fast = Vec::new();
    s.read(e.arena(), &mut fast);
    s.restore(e.arena());
    let ret = next.call(e, args);
    let mut game = Vec::new();
    s.read(e.arena(), &mut game);
    let diff = s.diff(&fast, &game);
    let ok = diff.is_none() && ret.eax == fast_eax;
    crate::load_stalls::verify_record(ok, || {
        format!(
            "InsideTriangle chr={:#x} model={} code={} eax={fast_eax:#x}/{:#x} diff={diff:?}",
            a[0], a[2], a[3], ret.eax
        )
    });
    ret
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn helpers_outside_the_list_are_not_taken() {
        let arena = Arena::new().expect("arena");
        let mut mem = ArenaMem(&arena);
        assert_eq!(direct(&mut mem, 0x0062_f500, &[0, 0, 0]), None);
        assert_eq!(direct(&mut mem, INSIDE_TRIANGLE, &[0; 8]), None);
    }

    #[test]
    fn pass_this_triangle_is_the_ports_answer() {
        let arena = Arena::new().expect("arena");
        let mut mem = ArenaMem(&arena);
        for args in [[3u32, 2, 2, 0, 100], [3, 2, 2, 0, 200], [7, 1, 6, 0, 5], [2, 2, 0xc, 2, 300]] {
            let want = ffx_sg::triangle::pass_this_triangle(
                args[0] as u16,
                args[1] as u16,
                args[2] as u16,
                args[3] as u16,
                args[4] as u16,
            );
            assert_eq!(direct(&mut mem, PASS_THIS_TRIANGLE, &args), Some(want));
        }
    }

    #[test]
    fn an_unmapped_or_huge_memset_goes_to_the_executor() {
        let arena = Arena::new().expect("arena");
        let mut mem = ArenaMem(&arena);
        assert_eq!(direct(&mut mem, MEMSET_THUNK, &[0x1000, 0, 0x10]), None);
        assert_eq!(direct(&mut mem, MEMSET_THUNK, &[0x1000, 0, MAX_FILL + 1]), None);
    }
}
