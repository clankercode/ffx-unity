// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane B195 (`cutscene-smooth`): native fast path for
//! `Phyre_PRendering_PMeshInstance_updateBoundsFromSkeleton` (`0x004f96a0`).
//!
//! Profiled on Mushroom Rock Ridge (`kino02`, devsave 41-43), `0x004f96a0` alone
//! took 43-50% of `FFXApplication_animate` (~14-18 ms per update) because the
//! ported implementation allocates a temporary joint array through `PhyreMalloc`
//! and dispatches ~100k emulated `Exec::call` frames per update into
//! `computeJointMatrix`, `transformPoint3`, `rotate3`, `fromAxes`,
//! `transformBox`, `Vec3Min`, `Vec3Max` and `setMinAndMax`.
//!
//! This module computes the exact same joint matrices and transformed bone AABB
//! directly over the arena with bit-exact x87 `f32` rounding and NaN rules,
//! writing the identical 6 floats (`min` at `bounds+0`, `max - min` at
//! `bounds+0x10`) with zero arena heap allocations and zero inner `Exec::call`
//! dispatches. Any unusual layout (unmapped memory, null arrays, out-of-order
//! parent, or `FFXU_FAST_SKELETON_BOUNDS=0`) falls straight through to `next`.

use std::cell::RefCell;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};

use ffx_bridge::{Mem as _, x87};
use ffx_host::arena::Arena;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `Phyre_PRendering_PMeshInstance_updateBoundsFromSkeleton(this)` (`0x004f96a0`, thiscall).
pub const UPDATE_BOUNDS_FROM_SKELETON: u32 = 0x004f_96a0;

/// `.rdata` `FLT_MAX` and `-FLT_MAX` used as initial running bounds.
const START_MIN: u32 = 0x00b1_7504;
const START_MAX: u32 = 0x00b1_f2d0;

/// Conservative upper bound on joint/bone counts handled by the fast path.
const MAX_ITEMS: u32 = 4096;

const IDENTITY_MATRIX: [u32; 16] = [
    0x3f80_0000, 0, 0, 0,
    0, 0x3f80_0000, 0, 0,
    0, 0, 0x3f80_0000, 0,
    0, 0, 0, 0x3f80_0000,
];

static ENABLED: AtomicBool = AtomicBool::new(true);
static FAST_CALLS: AtomicU64 = AtomicU64::new(0);
static FALLBACK_CALLS: AtomicU64 = AtomicU64::new(0);

#[derive(Default)]
struct Scratch {
    mats: Vec<[u32; 16]>,
    parents: Vec<u8>,
    locals: Vec<u8>,
    boxes: Vec<u8>,
}

thread_local! {
    static SCRATCH: RefCell<Scratch> = RefCell::new(Scratch::default());
}

/// Whether the fast path is enabled, from `FFXU_FAST_SKELETON_BOUNDS` (`0` disables for A/B).
#[must_use]
pub fn enabled_for(env: Option<&std::ffi::OsStr>) -> bool {
    env.is_none_or(|v| v != "0")
}

/// Chains the fast path onto `0x004f96a0` before boot.
pub fn register(table: &mut Table) {
    crate::fast_verify::configure();
    ENABLED.store(
        enabled_for(std::env::var_os("FFXU_FAST_SKELETON_BOUNDS").as_deref()),
        Ordering::Relaxed,
    );
    FAST_CALLS.store(0, Ordering::Relaxed);
    FALLBACK_CALLS.store(0, Ordering::Relaxed);
    assert!(table.chain(UPDATE_BOUNDS_FROM_SKELETON, Link::Rust(hook)));
}

/// Calls handled by the fast path since boot (diagnostics).
#[must_use]
pub fn fast_calls() -> u64 {
    FAST_CALLS.load(Ordering::Relaxed)
}

/// Calls that fell back to the original port since boot (diagnostics).
#[must_use]
pub fn fallback_calls() -> u64 {
    FALLBACK_CALLS.load(Ordering::Relaxed)
}

fn hook(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ENABLED.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    if crate::fast_verify::enabled() {
        return verify(e, args, next);
    }
    let this = args.ecx;
    let start_min_addr = e.mem().rebase(START_MIN);
    let start_max_addr = e.mem().rebase(START_MAX);
    let arena = e.arena();
    if let Some(ret) = try_update_bounds(arena, this, start_min_addr, start_max_addr) {
        FAST_CALLS.fetch_add(1, Ordering::Relaxed);
        return Ret::eax(ret);
    }
    FALLBACK_CALLS.fetch_add(1, Ordering::Relaxed);
    next.call(e, args)
}

/// Verify mode (`FFXU_FAST_VERIFY=1`, review of B195): what the fast path writes is compared with
/// what the game's own function writes on the same input (`crate::fast_verify`).
pub static VERIFY: crate::fast_verify::Stats = crate::fast_verify::Stats::new(
    "skeleton_bounds",
    [
        "early_out", "full", "joints", "boxes", "nonfinite_out", "", "", "", "", "", "", "", "", "", "", "",
    ],
);

fn verify(e: &mut Exec, args: &Args, next: Next) -> Ret {
    use crate::fast_verify::{Diff, Spans};
    let this = args.ecx;
    let start_min_addr = e.mem().rebase(START_MIN);
    let start_max_addr = e.mem().rebase(START_MAX);
    let (spans, bounds, early, joints, bones) = {
        let arena = e.arena();
        let word = |a: u32| read_u32(arena, a).unwrap_or(0);
        let mesh = word(this);
        let bounds = word(this.wrapping_add(0x1c));
        let bones = word(mesh.wrapping_add(8)) & 0x7fff_ffff;
        let joints = word(mesh.wrapping_add(0x18)) & 0x7fff_ffff;
        let early = bounds == 0 || bones == 0 || word(mesh.wrapping_add(0x14)) == 0;
        let mut spans = Spans::default();
        spans.add(arena, bounds, 0x20);
        spans.save(arena);
        (spans, bounds, early, joints, bones)
    };
    let fast_ret = try_update_bounds(e.arena(), this, start_min_addr, start_max_addr);
    let mut fast = Vec::new();
    spans.read(e.arena(), &mut fast);
    spans.restore(e.arena());
    let Some(fast_ret) = fast_ret else {
        let mut before = Vec::new();
        spans.read(e.arena(), &mut before);
        if let Some(d) = spans.diff(&fast, &before) {
            // a refusal must leave memory as it was
            VERIFY.record(&format!("instance {this:#010x} refused but wrote"), Some(d), spans.len());
        }
        FALLBACK_CALLS.fetch_add(1, Ordering::Relaxed);
        VERIFY.fallbacks.fetch_add(1, Ordering::Relaxed);
        return next.call(e, args);
    };
    FAST_CALLS.fetch_add(1, Ordering::Relaxed);
    let game_ret = next.call(e, args);
    let mut game = Vec::new();
    spans.read(e.arena(), &mut game);
    let mut diff = spans.diff(&fast, &game);
    if diff.is_none() && game_ret.eax != fast_ret {
        diff = Some(Diff {
            addr: 0,
            span: 0,
            offset: 0,
            count: 4,
            fast: fast_ret.to_le_bytes(),
            game: game_ret.eax.to_le_bytes(),
        });
    }
    VERIFY.branch(usize::from(!early), 1);
    if !early {
        VERIFY.branch(2, u64::from(joints));
        VERIFY.branch(3, u64::from(bones));
        let nonfinite = fast
            .as_chunks::<4>()
            .0
            .iter()
            .any(|w| !f32::from_le_bytes(*w).is_finite());
        VERIFY.branch(4, u64::from(nonfinite));
    }
    VERIFY.record(&format!("instance {this:#010x} bounds {bounds:#010x}"), diff, spans.len() + 4);
    game_ret
}

#[inline]
fn fpu(w: u32) -> u32 {
    x87::store(x87::load(w))
}

#[inline]
fn prod(a: u32, b: u32) -> u32 {
    x87::store(x87::mul(x87::load(a), x87::load(b)))
}

#[inline]
fn add(a: u32, b: u32) -> u32 {
    x87::store(x87::add(x87::load(a), x87::load(b)))
}

#[inline]
fn sum3(a: [u32; 3], b: [u32; 3]) -> [u32; 3] {
    [add(a[0], b[0]), add(a[1], b[1]), add(a[2], b[2])]
}

#[inline]
fn rotate3(m: &[u32; 16], v: [u32; 3]) -> [u32; 3] {
    [
        add(prod(v[2], m[8]), add(prod(v[1], m[4]), prod(v[0], m[0]))),
        add(prod(v[2], m[9]), add(prod(v[1], m[5]), prod(v[0], m[1]))),
        add(prod(v[2], m[10]), add(prod(v[1], m[6]), prod(v[0], m[2]))),
    ]
}

#[inline]
fn transform3(m: &[u32; 16], v: [u32; 3]) -> [u32; 3] {
    let r = rotate3(m, v);
    [add(m[12], r[0]), add(m[13], r[1]), add(m[14], r[2])]
}

/// Exact `Phyre_Vec3Min` (`0x004f8580`) / `Phyre_Vec3Max` (`0x004f84f0`):
/// selects `b` unless `a` strictly wins (`b > a` for min, `b < a` for max),
/// so unordered/NaN pairs pick `b`.
#[inline]
fn vec3_select(a: [u32; 3], b: [u32; 3], max: bool) -> [u32; 3] {
    std::array::from_fn(|i| {
        let x = x87::load(a[i]);
        let y = x87::load(b[i]);
        let a_wins = if max { y < x } else { y > x };
        x87::store(if a_wins { x } else { y })
    })
}

#[inline]
fn vec3_min(a: [u32; 3], b: [u32; 3]) -> [u32; 3] {
    vec3_select(a, b, false)
}

#[inline]
fn vec3_max(a: [u32; 3], b: [u32; 3]) -> [u32; 3] {
    vec3_select(a, b, true)
}

/// Exact `PBounds_transformBox_004f63d0(lo, hi, out_lo, out_hi, m)`.
#[inline]
fn transform_box(lo: [u32; 3], hi: [u32; 3], m: &[u32; 16]) -> ([u32; 3], [u32; 3]) {
    let mut axes = [[0u32; 3]; 3];
    for k in 0..3 {
        let s = x87::load(fpu(hi[k]));
        for j in 0..3 {
            let mw = x87::load(m[4 * k + j]);
            axes[k][j] = x87::store(x87::mul(mw, s));
        }
    }
    let lo_q = [fpu(lo[0]), fpu(lo[1]), fpu(lo[2])];
    let p = transform3(m, lo_q);
    let p = [fpu(p[0]), fpu(p[1]), fpu(p[2])];

    let [c0, c1, c2] = axes;
    let q0 = sum3(p, c0);
    let q1 = sum3(p, c1);
    let q01 = sum3(q0, c1);
    let q2 = sum3(p, c2);
    let q02 = sum3(q0, c2);
    let q12 = sum3(q1, c2);
    let q012 = sum3(q01, c2);

    let r1 = vec3_min(q12, q012);
    let r2 = vec3_min(q2, q02);
    let r3 = vec3_min(r2, r1);
    let r4 = vec3_min(q1, q01);
    let r5 = vec3_min(p, q0);
    let r6 = vec3_min(r5, r4);
    let out_lo = vec3_min(r6, r3);

    let m1 = vec3_max(q12, q012);
    let m2 = vec3_max(q2, q02);
    let m3 = vec3_max(m2, m1);
    let m4 = vec3_max(q1, q01);
    let m5 = vec3_max(p, q0);
    let m6 = vec3_max(m5, m4);
    let out_hi = vec3_max(m6, m3);

    (
        [fpu(out_lo[0]), fpu(out_lo[1]), fpu(out_lo[2])],
        [fpu(out_hi[0]), fpu(out_hi[1]), fpu(out_hi[2])],
    )
}

#[inline]
fn read_u32(arena: &Arena, addr: u32) -> Option<u32> {
    if !arena.is_mapped(addr, 4) {
        return None;
    }
    let mut b = [0u8; 4];
    arena.read_bytes(addr, &mut b);
    Some(u32::from_le_bytes(b))
}

#[inline]
fn u32_at(buf: &[u8], byte_off: usize) -> u32 {
    u32::from_le_bytes([
        buf[byte_off],
        buf[byte_off + 1],
        buf[byte_off + 2],
        buf[byte_off + 3],
    ])
}

/// Pure-Rust fast path for `0x004f96a0`. Returns `Some(0)` when completed, or
/// `None` to fall back to the original port.
fn try_update_bounds(
    arena: &Arena,
    this: u32,
    start_min_addr: u32,
    start_max_addr: u32,
) -> Option<u32> {
    if this == 0 || !arena.is_mapped(this, 0x20) {
        return None;
    }
    let mut inst_hdr = [0u8; 0x20];
    arena.read_bytes(this, &mut inst_hdr);
    let mesh = u32_at(&inst_hdr, 0);
    let local_m = u32_at(&inst_hdr, 0xc);
    let bounds = u32_at(&inst_hdr, 0x1c);
    if mesh == 0 || !arena.is_mapped(mesh, 0x30) {
        return None;
    }
    let mut mesh_hdr = [0u8; 0x30];
    arena.read_bytes(mesh, &mut mesh_hdr);
    let bones = u32_at(&mesh_hdr, 8) & 0x7fff_ffff;
    let boxes = u32_at(&mesh_hdr, 0x14);
    if bounds == 0 || bones == 0 || boxes == 0 {
        return Some(0);
    }
    let joint_count = u32_at(&mesh_hdr, 0x18) & 0x7fff_ffff;
    let parents = u32_at(&mesh_hdr, 0x2c);
    if joint_count == 0
        || joint_count > MAX_ITEMS
        || bones > MAX_ITEMS
        || local_m == 0
        || parents == 0
    {
        return None;
    }

    let parents_len = (joint_count as usize).checked_mul(4)?;
    let locals_len = (joint_count as usize).checked_mul(0x40)?;
    let boxes_len = (bones as usize).checked_mul(0x20)?;
    if !arena.is_mapped(parents, parents_len)
        || !arena.is_mapped(local_m, locals_len)
        || !arena.is_mapped(boxes, boxes_len)
        || !arena.is_mapped(bounds, 0x1c)
    {
        return None;
    }

    let init_lo = fpu(read_u32(arena, start_min_addr)?);
    let init_hi = fpu(read_u32(arena, start_max_addr)?);

    let (run_lo, run_hi) = SCRATCH.with(|cell| -> Option<([u32; 3], [u32; 3])> {
        let mut s = cell.borrow_mut();
        s.parents.resize(parents_len, 0);
        s.locals.resize(locals_len, 0);
        s.boxes.resize(boxes_len, 0);
        arena.read_bytes(parents, &mut s.parents);
        arena.read_bytes(local_m, &mut s.locals);
        arena.read_bytes(boxes, &mut s.boxes);

        let total_mats = (joint_count as usize) + 1;
        s.mats.resize(total_mats, IDENTITY_MATRIX);
        s.mats[0] = IDENTITY_MATRIX;

        for i in 0..(joint_count as usize) {
            let parent_idx = u32_at(&s.parents, 4 * i);
            let parent_slot = parent_idx.wrapping_add(1) as usize;
            // Parent must already be computed (identity at 0 or an earlier joint 1..=i).
            if parent_slot > i {
                return None;
            }
            let base = 0x40 * i;
            let r0 = [
                fpu(u32_at(&s.locals, base)),
                fpu(u32_at(&s.locals, base + 4)),
                fpu(u32_at(&s.locals, base + 8)),
            ];
            let r1 = [
                fpu(u32_at(&s.locals, base + 0x10)),
                fpu(u32_at(&s.locals, base + 0x14)),
                fpu(u32_at(&s.locals, base + 0x18)),
            ];
            let r2 = [
                fpu(u32_at(&s.locals, base + 0x20)),
                fpu(u32_at(&s.locals, base + 0x24)),
                fpu(u32_at(&s.locals, base + 0x28)),
            ];
            let r3 = [
                fpu(u32_at(&s.locals, base + 0x30)),
                fpu(u32_at(&s.locals, base + 0x34)),
                fpu(u32_at(&s.locals, base + 0x38)),
            ];
            let pm = s.mats[parent_slot];
            let t = transform3(&pm, r3);
            let z = rotate3(&pm, r2);
            let y = rotate3(&pm, r1);
            let x = rotate3(&pm, r0);
            s.mats[i + 1] = [
                fpu(x[0]), fpu(x[1]), fpu(x[2]), 0,
                fpu(y[0]), fpu(y[1]), fpu(y[2]), 0,
                fpu(z[0]), fpu(z[1]), fpu(z[2]), 0,
                fpu(t[0]), fpu(t[1]), fpu(t[2]), 0x3f80_0000,
            ];
        }

        let mut run_lo = [init_lo; 3];
        let mut run_hi = [init_hi; 3];

        for k in 0..(bones as usize) {
            let b = 0x20 * k;
            let min = [
                fpu(u32_at(&s.boxes, b)),
                fpu(u32_at(&s.boxes, b + 4)),
                fpu(u32_at(&s.boxes, b + 8)),
            ];
            let joint = u32_at(&s.boxes, b + 0xc);
            let max = [
                fpu(u32_at(&s.boxes, b + 0x10)),
                fpu(u32_at(&s.boxes, b + 0x14)),
                fpu(u32_at(&s.boxes, b + 0x18)),
            ];
            let joint_slot = joint.wrapping_add(1) as usize;
            if joint_slot >= total_mats {
                return None;
            }
            let (out_lo, out_hi) = transform_box(min, max, &s.mats[joint_slot]);
            run_lo = vec3_min(run_lo, out_lo);
            run_hi = vec3_max(run_hi, out_hi);
        }
        Some((run_lo, run_hi))
    })?;

    // PMeshInstanceBounds::setMinAndMax(bounds, &run_lo, &run_hi)
    let mut lo_bytes = [0u8; 12];
    let mut sz_bytes = [0u8; 12];
    for i in 0..3 {
        let hi = x87::load(run_hi[i]);
        let lo = x87::load(run_lo[i]);
        let sz = fpu(x87::store(x87::sub(hi, lo)));
        lo_bytes[4 * i..4 * i + 4].copy_from_slice(&fpu(run_lo[i]).to_le_bytes());
        sz_bytes[4 * i..4 * i + 4].copy_from_slice(&sz.to_le_bytes());
    }
    arena.write_bytes(bounds, &lo_bytes);
    arena.write_bytes(bounds.wrapping_add(0x10), &sz_bytes);
    Some(0)
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ffi::OsStr;

    #[test]
    fn enabled_unless_explicitly_disabled() {
        assert!(enabled_for(None));
        assert!(enabled_for(Some(OsStr::new("1"))));
        assert!(enabled_for(Some(OsStr::new(""))));
        assert!(!enabled_for(Some(OsStr::new("0"))));
    }

    #[test]
    fn hooks_chain_onto_ported_entry() {
        let mut table = ffx_host::ports::table();
        assert!(
            table.get(UPDATE_BOUNDS_FROM_SKELETON).is_some(),
            "missing ported entry at {UPDATE_BOUNDS_FROM_SKELETON:#010x}"
        );
        assert!(table.chain(UPDATE_BOUNDS_FROM_SKELETON, Link::Rust(hook)));
    }

    /// Reference implementation mirroring `ffx_prender::h2_more10::bridge::update_bounds_from_skeleton`
    /// step-by-step on a flat slice of memory, for bit-exact verification.
    fn reference_update_bounds(
        parents: &[u32],
        locals: &[[u32; 16]],
        boxes: &[([u32; 3], u32, [u32; 3])],
    ) -> ([u32; 3], [u32; 3]) {
        let mut mats = vec![IDENTITY_MATRIX; parents.len() + 1];
        for (i, (&p, loc)) in parents.iter().zip(locals.iter()).enumerate() {
            let ps = p.wrapping_add(1) as usize;
            let pm = mats[ps];
            let r3 = [fpu(loc[12]), fpu(loc[13]), fpu(loc[14])];
            let r2 = [fpu(loc[8]), fpu(loc[9]), fpu(loc[10])];
            let r1 = [fpu(loc[4]), fpu(loc[5]), fpu(loc[6])];
            let r0 = [fpu(loc[0]), fpu(loc[1]), fpu(loc[2])];
            let t = transform3(&pm, r3);
            let z = rotate3(&pm, r2);
            let y = rotate3(&pm, r1);
            let x = rotate3(&pm, r0);
            mats[i + 1] = [
                fpu(x[0]), fpu(x[1]), fpu(x[2]), 0,
                fpu(y[0]), fpu(y[1]), fpu(y[2]), 0,
                fpu(z[0]), fpu(z[1]), fpu(z[2]), 0,
                fpu(t[0]), fpu(t[1]), fpu(t[2]), 0x3f80_0000,
            ];
        }
        let mut run_lo = [f32::MAX.to_bits(); 3];
        let mut run_hi = [(-f32::MAX).to_bits(); 3];
        for &(min, joint, max) in boxes {
            let m = mats[joint.wrapping_add(1) as usize];
            let (lo, hi) = transform_box(min, max, &m);
            run_lo = vec3_min(run_lo, lo);
            run_hi = vec3_max(run_hi, hi);
        }
        let size = std::array::from_fn(|i| {
            fpu(x87::store(x87::sub(x87::load(run_hi[i]), x87::load(run_lo[i]))))
        });
        (run_lo, size)
    }

    #[test]
    fn fast_path_matches_reference_bit_for_bit_across_random_skeletons() {
        let arena = Arena::new().unwrap();
        let base = 0x1000_0000u32;
        arena.map(base, 0x40000, "skeleton_bounds_random").unwrap();

        let start_min_addr = base;
        let start_max_addr = base + 4;
        arena.write_bytes(start_min_addr, &f32::MAX.to_bits().to_le_bytes());
        arena.write_bytes(start_max_addr, &(-f32::MAX).to_bits().to_le_bytes());

        let this = base + 0x100;
        let mesh = base + 0x200;
        let bounds = base + 0x300;
        let parents_addr = base + 0x1000;
        let locals_addr = base + 0x2000;
        let boxes_addr = base + 0x10000;

        fn rng_u32(seed: &mut u64) -> u32 {
            *seed ^= *seed << 13;
            *seed ^= *seed >> 7;
            *seed ^= *seed << 17;
            *seed as u32
        }
        fn rng_f32(seed: &mut u64) -> u32 {
            let r = (rng_u32(seed) as i32) as f32 / (i32::MAX as f32);
            (r * 12.5).to_bits()
        }

        let mut seed = 0x9e37_79b9_7f4a_7c15u64;

        for case in 0..32u32 {
            let njoints = 1 + (rng_u32(&mut seed) % 64);
            let nbones = 1 + (rng_u32(&mut seed) % 48);
            let mut parents = Vec::with_capacity(njoints as usize);
            let mut locals = Vec::with_capacity(njoints as usize);
            for i in 0..njoints {
                let p = if i == 0 || rng_u32(&mut seed).is_multiple_of(5) {
                    u32::MAX
                } else {
                    rng_u32(&mut seed) % i
                };
                parents.push(p);
                let mut m = [0u32; 16];
                for w in &mut m {
                    *w = rng_f32(&mut seed);
                }
                // Include a few negative scales / special values on select cases
                if case == 7 && i == 0 {
                    m[0] = (-1.0f32).to_bits();
                    m[5] = (-0.5f32).to_bits();
                }
                locals.push(m);
            }
            let mut boxes = Vec::with_capacity(nbones as usize);
            for _ in 0..nbones {
                let lo = [rng_f32(&mut seed), rng_f32(&mut seed), rng_f32(&mut seed)];
                let hi = [
                    (f32::from_bits(rng_f32(&mut seed)).abs()).to_bits(),
                    (f32::from_bits(rng_f32(&mut seed)).abs()).to_bits(),
                    (f32::from_bits(rng_f32(&mut seed)).abs()).to_bits(),
                ];
                let joint = rng_u32(&mut seed) % njoints;
                boxes.push((lo, joint, hi));
            }

            // Write structures into arena
            arena.write_bytes(this, &mesh.to_le_bytes());
            arena.write_bytes(this + 0xc, &locals_addr.to_le_bytes());
            arena.write_bytes(this + 0x1c, &bounds.to_le_bytes());
            arena.write_bytes(mesh + 8, &(nbones | 0x8000_0000).to_le_bytes());
            arena.write_bytes(mesh + 0x14, &boxes_addr.to_le_bytes());
            arena.write_bytes(mesh + 0x18, &(njoints | 0x8000_0000).to_le_bytes());
            arena.write_bytes(mesh + 0x2c, &parents_addr.to_le_bytes());

            // Sentinel values at bounds+0xc and bounds+0x1c must remain untouched
            arena.write_bytes(bounds + 0xc, &0xdead_beefu32.to_le_bytes());
            arena.write_bytes(bounds + 0x1c, &0xcafe_babeu32.to_le_bytes());

            for (i, &p) in parents.iter().enumerate() {
                arena.write_bytes(parents_addr + 4 * i as u32, &p.to_le_bytes());
            }
            for (i, m) in locals.iter().enumerate() {
                for (w, &val) in m.iter().enumerate() {
                    arena.write_bytes(locals_addr + 0x40 * i as u32 + 4 * w as u32, &val.to_le_bytes());
                }
            }
            for (k, &(lo, joint, hi)) in boxes.iter().enumerate() {
                let b = boxes_addr + 0x20 * k as u32;
                for j in 0..3 {
                    arena.write_bytes(b + 4 * j as u32, &lo[j].to_le_bytes());
                    arena.write_bytes(b + 0x10 + 4 * j as u32, &hi[j].to_le_bytes());
                }
                arena.write_bytes(b + 0xc, &joint.to_le_bytes());
                arena.write_bytes(b + 0x1c, &0u32.to_le_bytes());
            }

            let ret = try_update_bounds(&arena, this, start_min_addr, start_max_addr);
            assert_eq!(ret, Some(0), "case {case} should succeed");

            let (exp_lo, exp_sz) = reference_update_bounds(&parents, &locals, &boxes);
            for j in 0..3 {
                assert_eq!(
                    read_u32(&arena, bounds + 4 * j as u32),
                    Some(exp_lo[j]),
                    "case {case} min[{j}] mismatch"
                );
                assert_eq!(
                    read_u32(&arena, bounds + 0x10 + 4 * j as u32),
                    Some(exp_sz[j]),
                    "case {case} size[{j}] mismatch"
                );
            }
            assert_eq!(read_u32(&arena, bounds + 0xc), Some(0xdead_beef));
            assert_eq!(read_u32(&arena, bounds + 0x1c), Some(0xcafe_babe));
        }
    }

    #[test]
    fn falls_back_on_out_of_order_parent_and_null_arrays() {
        let arena = Arena::new().unwrap();
        let base = 0x1000_0000u32;
        arena.map(base, 0x4000, "skeleton_bounds_fallback").unwrap();
        let start_min_addr = base;
        let start_max_addr = base + 4;
        arena.write_bytes(start_min_addr, &f32::MAX.to_bits().to_le_bytes());
        arena.write_bytes(start_max_addr, &(-f32::MAX).to_bits().to_le_bytes());

        let this = base + 0x100;
        let mesh = base + 0x200;
        let bounds = base + 0x300;
        let parents_addr = base + 0x400;
        let locals_addr = base + 0x500;
        let boxes_addr = base + 0x800;

        arena.write_bytes(this, &mesh.to_le_bytes());
        arena.write_bytes(this + 0xc, &locals_addr.to_le_bytes());
        arena.write_bytes(this + 0x1c, &bounds.to_le_bytes());
        arena.write_bytes(mesh + 8, &1u32.to_le_bytes());
        arena.write_bytes(mesh + 0x14, &boxes_addr.to_le_bytes());
        arena.write_bytes(mesh + 0x18, &2u32.to_le_bytes());
        arena.write_bytes(mesh + 0x2c, &parents_addr.to_le_bytes());

        // Joint 0 references joint 1 (forward reference -> must fall back to None)
        arena.write_bytes(parents_addr, &1u32.to_le_bytes());
        arena.write_bytes(parents_addr + 4, &u32::MAX.to_le_bytes());
        assert_eq!(try_update_bounds(&arena, this, start_min_addr, start_max_addr), None);

        // Zero bones returns Some(0) cleanly without touching bounds
        arena.write_bytes(mesh + 8, &0u32.to_le_bytes());
        assert_eq!(try_update_bounds(&arena, this, start_min_addr, start_max_addr), Some(0));
    }
}
