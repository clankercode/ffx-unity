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
use ffx_chara::cloth::bridge as upstream;
use ffx_host::arena::Arena;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Port, Ret, Table};

/// `InsideTriangle(chr, pos, model, code, &u, &v, &w, &dist)` (cdecl, 8 words).
pub const INSIDE_TRIANGLE: u32 = upstream::INSIDE_TRIANGLE;

const MEMSET_THUNK: u32 = upstream::MEMSET_THUNK;
const PASS_THIS_TRIANGLE: u32 = upstream::PASS_THIS_TRIANGLE;
const VU0_APPLY_MATRIX: u32 = upstream::VU0_APPLY_MATRIX;
const VEC_SUB: u32 = upstream::VEC_SUB;
const VEC_CROSS: u32 = upstream::VEC_CROSS;
const VEC_DOT: u32 = upstream::VEC_DOT;

const TRI_MAX: usize = upstream::TRI_MAX.cast_unsigned() as usize;

/// The port's candidate tables (`TRI_BARY` 0x3000 bytes, `TRI_DIST` and `TRI_SIGNED` 0xc00 each).
const TRI_TABLES: [(u32, usize); 3] = [
    (upstream::TRI_BARY, TRI_MAX * 16),
    (upstream::TRI_DIST, TRI_MAX * 4),
    (upstream::TRI_SIGNED, TRI_MAX * 4),
];

/// The scratch frame the port needs (the original's locals below `ebp`).
const SCRATCH_BYTES: u32 = upstream::INSIDE_TRIANGLE_SCRATCH;

/// Largest memset the direct path does itself (the port's are 0x3000 and 0xc00).
const MAX_FILL: u32 = 0x4000;

/// Expected plain `Port::Routed` table entries (address, symbol name, cdecl stack words).
const EXPECTED_TARGET: (u32, &str, usize) = (INSIDE_TRIANGLE, "InsideTriangle", 8);
const EXPECTED_HELPERS: [(u32, &str, usize); 5] = [
    (PASS_THIS_TRIANGLE, "passThisTriangle", 5),
    (VU0_APPLY_MATRIX, "FFXVu0ApplyMatrix", 3),
    (VEC_SUB, "Sg_VecSub", 3),
    (VEC_CROSS, "Sg_VecCross", 3),
    (VEC_DOT, "Sg_VecDot", 3),
];

static ENABLED: AtomicBool = AtomicBool::new(false);
static FAST_CALLS: AtomicU64 = AtomicU64::new(0);
static DIRECT_HELPERS: AtomicU64 = AtomicU64::new(0);
static ROUTED_HELPERS: AtomicU64 = AtomicU64::new(0);

fn is_plain_port(table: &Table, addr: u32, name: &str, words: usize) -> bool {
    let Some(entry) = table.get(addr) else {
        return false;
    };
    matches!(entry.port, Port::Routed(_))
        && entry.name == name
        && entry.conv == Conv::Cdecl
        && entry.words == words
        && table.wrapped_port(addr).is_none()
        && !table.wrapped().any(|(a, _)| a == addr)
}

fn helpers_plain(table: &Table) -> bool {
    table.get(MEMSET_THUNK).is_none()
        && !table.wrapped().any(|(a, _)| a == MEMSET_THUNK)
        && EXPECTED_HELPERS
            .iter()
            .all(|&(addr, name, words)| is_plain_port(table, addr, name, words))
}

/// Chains the fast path onto `InsideTriangle` when the table holds plain ports for `InsideTriangle`
/// and every helper it takes directly; returns whether it is on.
pub fn register(table: &mut Table, fast: bool) -> bool {
    FAST_CALLS.store(0, Ordering::Relaxed);
    DIRECT_HELPERS.store(0, Ordering::Relaxed);
    ROUTED_HELPERS.store(0, Ordering::Relaxed);
    let helpers_ok = helpers_plain(table);
    let target_ok = is_plain_port(table, EXPECTED_TARGET.0, EXPECTED_TARGET.1, EXPECTED_TARGET.2);
    let on = fast && helpers_ok && target_ok;
    ENABLED.store(on, Ordering::Relaxed);
    if on {
        assert!(table.chain(INSIDE_TRIANGLE, Link::Rust(hook)), "no port at InsideTriangle");
    } else if fast {
        eprintln!(
            "ffxu cloth-bind: off (helpers plain {helpers_ok}, InsideTriangle plain {target_ok})"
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

/// Runs the upstream `InsideTriangle` port with the pure helpers called directly; `None` if the
/// guest stack cannot hold the scratch frame (caller falls back to `next`).
fn run_fast(e: &mut Exec, a: &[u32; 8]) -> Option<u32> {
    let scratch = e.frame_alloc(SCRATCH_BYTES);
    if scratch == 0 {
        return None;
    }
    let arena = std::sync::Arc::clone(e.arena());
    let mut mem = ArenaMem(&arena);
    let out = upstream::TriangleOut { u: a[4], v: a[5], w: a[6], dist: a[7] };
    let mut call = |m: &mut ArenaMem<'_>, f: u32, args: &[u32]| -> u32 {
        if let Some(v) = direct(m, f, args) {
            DIRECT_HELPERS.fetch_add(1, Ordering::Relaxed);
            return v;
        }
        ROUTED_HELPERS.fetch_add(1, Ordering::Relaxed);
        let args = Args { ecx: 0, edx: 0, stack: args.to_vec(), slots: 0 };
        e.call(f, Conv::Cdecl, &args).map_or(0, |r| r.eax)
    };
    let r = upstream::inside_triangle(&mut mem, a[0], a[1], a[2], a[3], out, scratch, &mut call);
    e.frame_free(scratch);
    Some(r)
}

fn hook(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ENABLED.load(Ordering::Relaxed)
        || !crate::load_stalls::fast_enabled()
        || !helpers_plain(e.table())
    {
        return next.call(e, args);
    }
    let a: [u32; 8] = std::array::from_fn(|i| args.arg(Conv::Cdecl, i));
    if crate::load_stalls::verify_enabled() {
        return verify(e, args, next, &a);
    }
    let Some(eax) = run_fast(e, &a) else {
        return next.call(e, args);
    };
    FAST_CALLS.fetch_add(1, Ordering::Relaxed);
    Ret::eax(eax)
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
    let Some(fast_eax) = run_fast(e, a) else {
        s.restore(e.arena());
        return next.call(e, args);
    };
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
    use ffx_bridge::Mem as _;
    use ffx_host::table::Entry;

    fn dummy_hook(e: &mut Exec, args: &Args, next: Next) -> Ret {
        next.call(e, args)
    }

    fn dummy_exec(_e: &mut Exec, _args: &Args) -> Ret {
        Ret::eax(0)
    }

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

    #[test]
    fn guard_accepts_real_table_and_rejects_chained_wrapped_or_exec_ports() {
        let base = ffx_host::ports::table();
        assert!(helpers_plain(&base));
        assert!(is_plain_port(
            &base,
            EXPECTED_TARGET.0,
            EXPECTED_TARGET.1,
            EXPECTED_TARGET.2
        ));

        // Real table registers cleanly, and a second register rejects the already-chained target.
        let mut t = base.clone();
        assert!(register(&mut t, true));
        assert!(!register(&mut t, true));

        // Chaining any helper after register is caught by helpers_plain (runtime guard in hook).
        for &(addr, _, _) in &EXPECTED_HELPERS {
            let mut t = base.clone();
            assert!(t.chain(addr, Link::Rust(dummy_hook)));
            assert!(!helpers_plain(&t), "chained helper {addr:#x} must disable fast path");
            assert!(!register(&mut t, true));
        }

        // Wrapping any helper or InsideTriangle (even keeping a Routed entry) is caught.
        for &(addr, name, words) in EXPECTED_HELPERS.iter().chain(std::iter::once(&EXPECTED_TARGET))
        {
            let mut t = base.clone();
            let orig = *t.get(addr).expect("real port");
            t.wrap(addr, orig, &[0x90]);
            assert!(!is_plain_port(&t, addr, name, words), "wrapped {addr:#x} must be rejected");
            assert!(!register(&mut t, true));
        }

        // Replacing a helper with a hand-written Port::Exec or wrong stack words is caught.
        let mut t = base.clone();
        t.register(
            VEC_SUB,
            Entry { name: "Sg_VecSub", conv: Conv::Cdecl, words: 3, port: Port::Exec(dummy_exec) },
        );
        assert!(!helpers_plain(&t));

        let mut t = base.clone();
        let mut entry = *t.get(VEC_DOT).expect("Sg_VecDot");
        entry.words = 4;
        t.register(VEC_DOT, entry);
        assert!(!helpers_plain(&t));

        // Registering a port on MEMSET_THUNK disables the direct path.
        let mut t = base.clone();
        t.register(
            MEMSET_THUNK,
            Entry { name: "memset", conv: Conv::Cdecl, words: 3, port: Port::Exec(dummy_exec) },
        );
        assert!(!helpers_plain(&t));
    }

    #[test]
    fn inside_triangle_direct_handles_bounds_nan_origin_plane_and_degenerate_triangles() {
        let arena = Arena::new().expect("arena");
        // Map the upstream .rdata constants, candidate tables (plus 16 B before TRI_BARY for found==-1),
        // and a synthetic scene/stack page.
        arena.map(0x00b3_8000, 0x60000, "rdata").expect("map rdata");
        arena.map(0x023c_4000, 0x5000, "tri_tables").expect("map tri tables");
        let base = 0x2200_0000u32;
        arena.map(base, 0x10000, "scene").expect("map scene");

        let mut mem = ArenaMem(&arena);
        upstream::K_DET_EPS.set(&mut mem, f64::from(1e-5_f32));
        upstream::K_LO.set(&mut mem, -0.1_f32);
        upstream::K_HI.set(&mut mem, 1.1_f32);
        upstream::K_FAR.set(&mut mem, (1u32 << 30) as f32);
        upstream::K_STEP.set(&mut mem, f64::from(0.2_f32));
        upstream::K_15.set(&mut mem, 15.0_f64);
        // Sentinel 16 bytes before TRI_BARY for the found == -1 copy-out path.
        mem.write(upstream::TRI_BARY - 16, [1.25f32, 2.5f32, 3.75f32, 0.0f32]);

        let chr = base;
        let hdr = base + 0x400;
        let models = base + 0x500;
        let first = base + 0x600;
        let groups = base + 0x700;
        let grp = base + 0x800;
        let vtx = base + 0x1000;
        let idx = base + 0x2000;
        let ids = base + 0x4000;
        let pos = base + 0x5000;
        let out_base = base + 0x5100;
        let scratch = base + 0x6000;

        mem.write(chr, 1u16); // character id
        mem.write(chr + 0x1bc, models);
        mem.write(chr + 0x1c0, hdr);
        mem.write(hdr + 6, 1u16); // model count = 1
        mem.write(hdr + 8, 1u16); // apply group matrix
        mem.write(models, first);
        mem.write(models + 0x2c, groups);
        mem.write(first + 8, vtx);
        mem.write(first + 0x18, 1u16); // group count = 1
        mem.write(groups, grp);
        // Identity matrix at grp + 0
        mem.write(grp, ffx_ps2::vu0::identity());

        // Vertices (i16 x, y, z):
        // 0..3: off-origin triangle (det != 0 -> Cramer's rule)
        // 3..6: origin-plane triangle (v0 = (0,0,0) -> det == 0 -> unit-normal area fallback)
        // 6..9: degenerate zero-area collinear triangle (n = 0 -> NaN t / barycentrics)
        let verts: [[i16; 3]; 9] = [
            [0, 0, 10],
            [10, 0, 10],
            [0, 10, 10],
            [0, 0, 0],
            [10, 0, 0],
            [0, 10, 0],
            [5, 5, 5],
            [10, 10, 10],
            [15, 15, 15],
        ];
        for (i, v) in verts.iter().enumerate() {
            mem.write(vtx + (i as u32) * 6, *v);
        }

        let run_both = |mem: &mut ArenaMem<'_>,
                        tri_count: i16,
                        tris: &[[i16; 3]],
                        p: [f32; 3],
                        use_dist: bool| {
            mem.write(grp + 0x40, tri_count);
            mem.write(grp + 0x44, idx);
            mem.write(grp + 0x48, ids);
            for (i, t) in tris.iter().enumerate() {
                mem.write(idx + (i as u32) * 6, *t);
                mem.write(ids + (i as u32) * 2, 0u16);
            }
            mem.write(pos, p);
            let out = upstream::TriangleOut {
                u: out_base,
                v: out_base + 4,
                w: out_base + 8,
                dist: if use_dist { out_base + 12 } else { 0 },
            };

            let mut routed_direct = 0u32;
            let r_fast = upstream::inside_triangle(
                mem,
                chr,
                pos,
                0,
                0,
                out,
                scratch,
                &mut |m, f, a| {
                    if let Some(v) = direct(m, f, a) {
                        return v;
                    }
                    routed_direct += 1;
                    0
                },
            );
            let mut fast_snap = Vec::new();
            let s = spans(
                mem.0,
                &[chr, pos, 0, 0, out.u, out.v, out.w, out.dist],
            );
            s.read(mem.0, &mut fast_snap);

            // Reference run calling the exact upstream helper ports directly without `direct()`.
            let mut routed_ref = 0u32;
            let r_ref = upstream::inside_triangle(
                mem,
                chr,
                pos,
                0,
                0,
                out,
                scratch,
                &mut |m, f, a| match f {
                    VEC_SUB => {
                        ffx_sg::vec::bridge::sub(m, a[0], a[1], a[2]);
                        0
                    }
                    VEC_CROSS => {
                        ffx_sg::vec::bridge::cross(m, a[0], a[1], a[2]);
                        0
                    }
                    VEC_DOT => {
                        ffx_sg::vec::bridge::dot(m, a[0], a[1], a[2]);
                        0
                    }
                    VU0_APPLY_MATRIX => ffx_ps2::vu0::bridge::apply_matrix(m, a[0], a[1], a[2]),
                    PASS_THIS_TRIANGLE => ffx_sg::triangle::pass_this_triangle(
                        ffx_sg::lo16(a[0]),
                        ffx_sg::lo16(a[1]),
                        ffx_sg::lo16(a[2]),
                        ffx_sg::lo16(a[3]),
                        ffx_sg::lo16(a[4]),
                    ),
                    MEMSET_THUNK => {
                        m.write_bytes(a[0], &vec![a[1] as u8; a[2] as usize]);
                        a[0]
                    }
                    _ => {
                        routed_ref += 1;
                        0
                    }
                },
            );
            let mut ref_snap = Vec::new();
            s.read(mem.0, &mut ref_snap);
            assert_eq!(r_fast, r_ref);
            assert_eq!(routed_direct, routed_ref);
            assert_eq!(s.diff(&fast_snap, &ref_snap), None);
            (r_fast, routed_direct)
        };

        // 1. Normal off-origin triangle (Cramer's rule) with dist and without dist.
        let (r, routed) = run_both(&mut mem, 1, &[[0, 1, 2]], [2.0, 2.0, 12.0], true);
        assert_eq!((r & 0xffff, routed), (0, 0));
        let (r, routed) = run_both(&mut mem, 1, &[[0, 1, 2]], [2.0, 2.0, 8.0], false);
        assert_eq!((r, routed), (0, 0));

        // 2. Origin-plane triangle (|det| <= 1e-5 -> unit-normal area branch).
        let (r, routed) = run_both(&mut mem, 1, &[[3, 4, 5]], [2.0, 2.0, 3.0], true);
        assert_eq!((r & 0xffff, routed), (0, 0));

        // 3. Degenerate zero-area triangle + NaN position (exercises NaN paths).
        let _ = run_both(&mut mem, 1, &[[6, 7, 8]], [5.0, 5.0, 5.0], true);
        let _ = run_both(&mut mem, 1, &[[0, 1, 2]], [f32::NAN, 1.0, 10.0], true);

        // 4. count == 0 and negative count -> found == -1, routes dbgPrintf, returns 0xffff.
        let (r, routed) = run_both(&mut mem, 0, &[], [0.0, 0.0, 0.0], true);
        assert_eq!((r, routed), (0xffff, 1));
        let (r, routed) = run_both(&mut mem, -5, &[], [0.0, 0.0, 0.0], true);
        assert_eq!((r, routed), (0xffff, 1));

        // 5. count > TRI_MAX clamps to TRI_MAX without writing past TRI_TABLES.
        let many = vec![[0i16, 1, 2]; TRI_MAX + 32];
        let (r, routed) = run_both(&mut mem, (TRI_MAX + 32) as i16, &many, [2.0, 2.0, 12.0], true);
        assert_eq!((r & 0xffff, routed), (0, 0));
    }
}
