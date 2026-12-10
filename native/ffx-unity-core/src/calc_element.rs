// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane B195 (`cutscene-smooth`): native fast path for `Ch_CalcElement`
//! (`0x00832760`).
//!
//! Profiled on Mushroom Rock Ridge (`kino02`, devsave 41-42) and across the
//! cutscene census after `skeleton_bounds` eliminated `0x004f96a0`,
//! `JobScheduleWait_Ch_CalcMiddle_Batch` (`0x00a44b80`) became the single
//! largest remaining host bottleneck: 34-44% of `FFXApplication_animate`
//! (~7-13 ms per update) while the main thread waited on the 4 worker threads.
//!
//! Inside `Ch_CalcElement`, every bone of every character (up to ~2,500 bones
//! per update in crowded cutscenes) dispatched 12+ emulated `Exec::call`s into
//! `FFXVu0UnitMatrix`, `FFXVu0RotMatrixX`/`Y`/`Z` (each making two more calls
//! to `_CIcos`/`_CIsin`), `FFXVu0MulMatrix` -> `cdc_Mul4x4`, `FFXVu0CopyMatrix`
//! and `graphicCharacterInstanceSetSkeletonMatrices`.
//!
//! This module executes the exact same world-matrix, per-element matrix and
//! skeleton-upload steps directly over the arena using `ffx_system::math` and
//! `ffx_host::crt_math` (the host's own bit-exact MSVCR110 `_CIcos`/`_CIsin`),
//! calling back through `Exec::call` only for the rare per-character / blending
//! helpers (`0x00835f80`, `Ch_CheckRadian`, `Ch_ElemCalcQuaternion`,
//! `graphicCharacterInstanceSetSkeletonMatricesRestoreDefault`). Any unusual
//! layout, non-finite angle, unmapped memory or `FFXU_FAST_CALC_ELEMENT=0`
//! falls back cleanly to `next` before modifying arena memory; a failed
//! mid-run game call (quaternion, model 0x66's restore) puts back every byte
//! written so far before falling back (B205).

use std::cell::RefCell;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};

use ffx_bridge::route::Conv;
use ffx_bridge::{Mem as _, x87};
use ffx_host::arena::Arena;
use ffx_host::crt_math::{self, X87Fn};
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};
use ffx_system::math::{self, Matrix};

/// `Ch_CalcElement(chr)` (`0x00832760`, cdecl, void).
pub const CH_CALC_ELEMENT: u32 = 0x0083_2760;

/// Rare callees kept on `Exec::call`.
const PITCH_APPROACH: u32 = 0x0083_5f80;
const CHECK_RADIAN: u32 = 0x0083_6790;
const ELEM_CALC_QUATERNION: u32 = 0x0083_3960;
const RESTORE_SKELETON_MATRIX: u32 = 0x0063_bfc0;

/// `.rdata` constants and global flags read by `Ch_CalcElement`.
const K1000_ADDR: u32 = 0x00b0_dba0;
const K001_ADDR: u32 = 0x00b1_f2b8;
const KPI_HALF_ADDR: u32 = 0x00b5_82e8;
const NO_SKELETON_UPLOAD: u32 = 0x012f_b7d8;
const RESTORE_66: u32 = 0x0130_08e0;

/// Size of the original stack matrix buffer (`512` matrices).
const MAX_BONES: usize = 512;
const ELEM_STRIDE: u32 = 0x160;
const MAX_MESHES: u32 = 1024;
const MAX_UPLOAD_JOINTS: u32 = 4096;

const IDENTITY: Matrix = [
    1.0, 0.0, 0.0, 0.0,
    0.0, 1.0, 0.0, 0.0,
    0.0, 0.0, 1.0, 0.0,
    0.0, 0.0, 0.0, 1.0,
];

static ENABLED: AtomicBool = AtomicBool::new(true);
static FAST_CALLS: AtomicU64 = AtomicU64::new(0);
static FALLBACK_CALLS: AtomicU64 = AtomicU64::new(0);

struct Scratch {
    buf: [Matrix; MAX_BONES],
    written: [bool; MAX_BONES],
    upload: Vec<u8>,
}

impl Default for Scratch {
    fn default() -> Self {
        Self {
            buf: [IDENTITY; MAX_BONES],
            written: [false; MAX_BONES],
            upload: Vec::new(),
        }
    }
}

thread_local! {
    static SCRATCH: RefCell<Scratch> = RefCell::new(Scratch::default());
}

/// Whether the fast path is enabled, from `FFXU_FAST_CALC_ELEMENT` (`0` disables for A/B).
#[must_use]
pub fn enabled_for(env: Option<&std::ffi::OsStr>) -> bool {
    env.is_none_or(|v| v != "0")
}

/// Chains the fast path onto `Ch_CalcElement` (`0x00832760`) before boot.
pub fn register(table: &mut Table) {
    ENABLED.store(
        enabled_for(std::env::var_os("FFXU_FAST_CALC_ELEMENT").as_deref()),
        Ordering::Relaxed,
    );
    FAST_CALLS.store(0, Ordering::Relaxed);
    FALLBACK_CALLS.store(0, Ordering::Relaxed);
    assert!(table.chain(CH_CALC_ELEMENT, Link::Rust(hook)));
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
    let chr = args.arg(Conv::Cdecl, 0);
    if crate::fast_verify::enabled() {
        return verify(e, args, next, chr);
    }
    if try_calc_element(e, chr) == Fast::Done {
        FAST_CALLS.fetch_add(1, Ordering::Relaxed);
        return Ret::VOID;
    }
    FALLBACK_CALLS.fetch_add(1, Ordering::Relaxed);
    next.call(e, args)
}

/// Verify mode (`FFXU_FAST_VERIFY=1`, review of B195): what the fast path writes is compared with
/// what the game's own `Ch_CalcElement` writes on the same input (`crate::fast_verify`).
pub static VERIFY: crate::fast_verify::Stats = crate::fast_verify::Stats::new(
    "calc_element",
    [
        "parent", "given_world", "own_world", "pitch", "elements", "given", "angles", "quat",
        "skip_upload", "uploads", "restore_66", "id_206a", "", "", "", "",
    ],
);

/// Every span `Ch_CalcElement` (or the fast path) may write for `chr`: the character's angle and
/// matrices (`+0x150..+0x290`), all its elements (`0x160` bytes each, with their matrices, the given
/// matrix word `+0xc8` and what `Ch_ElemCalcQuaternion` writes), and each skinned mesh's uploaded
/// joint matrices under both instance lists (`+0x830`, `+0x838`).
fn verify_spans(arena: &Arena, chr: u32, spans: &mut crate::fast_verify::Spans) {
    if chr == 0 || !arena.is_mapped(chr, 0x840) {
        return;
    }
    spans.add(arena, chr.wrapping_add(0x150), 0x140);
    let hdr = read_u32(arena, chr.wrapping_add(0x1c0));
    let elems = read_u32(arena, chr.wrapping_add(0x328));
    if hdr != 0 && arena.is_mapped(hdr, 0x10) {
        let n = usize::from(read_u16(arena, hdr.wrapping_add(0xa)));
        spans.add(arena, elems, n * ELEM_STRIDE as usize);
    }
    for off in [0x830u32, 0x838] {
        let list = read_u32(arena, chr.wrapping_add(off));
        if list == 0 || !arena.is_mapped(list, 0x14) {
            continue;
        }
        let meshes = read_u32(arena, list) & 0x7fff_ffff;
        let items = read_u32(arena, list.wrapping_add(4));
        if meshes > MAX_MESHES || !arena.is_mapped(items, meshes as usize * 4) {
            continue;
        }
        for i in 0..meshes {
            let inst = read_u32(arena, items.wrapping_add(4 * i));
            if inst == 0 || !arena.is_mapped(inst, 0x10) {
                continue;
            }
            let skel = read_u32(arena, inst);
            if skel == 0 || !arena.is_mapped(skel.wrapping_add(0x18), 4) {
                continue;
            }
            let count = read_u32(arena, skel.wrapping_add(0x18)) & 0x7fff_ffff;
            if count <= MAX_UPLOAD_JOINTS {
                spans.add(arena, read_u32(arena, inst.wrapping_add(0xc)), count as usize * 0x40);
            }
        }
    }
}

/// Which of the original's branches this call takes (for the verify counts), read before either run.
fn verify_branches(e: &Exec, chr: u32) {
    let arena = e.arena();
    let parent = read_u32(arena, chr.wrapping_add(0x19c));
    let given_world = read_u32(arena, chr.wrapping_add(0x10c));
    let own = parent == 0 && given_world == 0;
    VERIFY.branch(0, u64::from(parent != 0));
    VERIFY.branch(1, u64::from(parent == 0 && given_world != 0));
    VERIFY.branch(2, u64::from(own));
    VERIFY.branch(3, u64::from(own && read_f32(arena, chr.wrapping_add(0x160)) != 0.0));
    let hdr = read_u32(arena, chr.wrapping_add(0x1c0));
    let elems = read_u32(arena, chr.wrapping_add(0x328));
    let n = u32::from(read_u16(arena, hdr.wrapping_add(0xa)));
    let skip = read_u32(arena, e.mem().rebase(NO_SKELETON_UPLOAD)) != 0;
    let (mut given, mut angles, mut quat) = (0u64, 0u64, 0u64);
    for k in 0..n {
        let el = elems.wrapping_add(k.wrapping_mul(ELEM_STRIDE));
        if read_u32(arena, el.wrapping_add(0xc8)) != 0 {
            given += 1;
        } else {
            angles += 1;
            quat += u64::from(read_u32(arena, el.wrapping_add(0xcc)) != 0);
        }
    }
    VERIFY.branch(4, u64::from(n));
    VERIFY.branch(5, given);
    VERIFY.branch(6, angles);
    VERIFY.branch(7, quat);
    VERIFY.branch(8, u64::from(skip));
    let uploads = !skip && read_u16(arena, hdr.wrapping_add(8)) != 0;
    VERIFY.branch(9, u64::from(uploads));
    let id = read_u16(arena, chr);
    let restore = uploads && id == 0x66 && read_u32(arena, e.mem().rebase(RESTORE_66)) != 0;
    VERIFY.branch(10, u64::from(restore));
    VERIFY.branch(11, u64::from(id == 0x206a));
}

fn verify(e: &mut Exec, args: &Args, next: Next, chr: u32) -> Ret {
    use crate::fast_verify::Spans;
    // Plant mode (B205, tests only): every calc_element call runs under one lock, so a planted
    // global or a planted parent is never seen by another character's Ch_CalcElement; then this
    // call's input is planted, compared and put back before the real call below. Other functions
    // on other job threads are not under the lock: a planted NO_SKELETON_UPLOAD (DRAW_DETACHED) can
    // make a concurrent Ch_IdShadeCalc skip one frame's shade work (a test-mode-only perturbation).
    let _plant_lock = crate::fast_verify::plant().then(|| {
        let held = plant::LOCK.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
        plant::maybe_plant(e, args, next, chr);
        held
    });
    let mut spans = Spans::default();
    verify_spans(e.arena(), chr, &mut spans);
    spans.save(e.arena());
    if try_calc_element(e, chr) == Fast::Refused {
        let (mut after, mut before) = (Vec::new(), Vec::new());
        spans.read(e.arena(), &mut after);
        spans.restore(e.arena());
        spans.read(e.arena(), &mut before);
        if let Some(d) = spans.diff(&after, &before) {
            // a refusal must leave memory as it was
            VERIFY.record(&format!("chr {chr:#010x} refused but wrote"), Some(d), spans.len());
        }
        FALLBACK_CALLS.fetch_add(1, Ordering::Relaxed);
        VERIFY.fallbacks.fetch_add(1, Ordering::Relaxed);
        return next.call(e, args);
    }
    FAST_CALLS.fetch_add(1, Ordering::Relaxed);
    let mut fast = Vec::new();
    spans.read(e.arena(), &mut fast);
    spans.restore(e.arena());
    verify_branches(e, chr);
    let ret = next.call(e, args);
    let mut game = Vec::new();
    spans.read(e.arena(), &mut game);
    let id = read_u16(e.arena(), chr);
    VERIFY.record(&format!("chr {chr:#010x} id {id:#06x}"), spans.diff(&fast, &game), spans.len());
    ret
}

#[inline]
fn round_trip(v: f32) -> f32 {
    x87::round_trip(v)
}

#[inline]
#[allow(clippy::cast_possible_truncation)]
fn r32(x: f64) -> f32 {
    x as f32
}

#[inline]
fn read_u16(arena: &Arena, addr: u32) -> u16 {
    let mut b = [0u8; 2];
    arena.read_bytes(addr, &mut b);
    u16::from_le_bytes(b)
}

#[inline]
fn read_u32(arena: &Arena, addr: u32) -> u32 {
    let mut b = [0u8; 4];
    arena.read_bytes(addr, &mut b);
    u32::from_le_bytes(b)
}

#[inline]
fn read_f32(arena: &Arena, addr: u32) -> f32 {
    f32::from_bits(read_u32(arena, addr))
}

#[inline]
fn read_f64(arena: &Arena, addr: u32) -> f64 {
    let mut b = [0u8; 8];
    arena.read_bytes(addr, &mut b);
    f64::from_le_bytes(b)
}

#[inline]
fn write_u32(arena: &Arena, addr: u32, v: u32) {
    arena.write_bytes(addr, &v.to_le_bytes());
}

#[inline]
fn write_f32(arena: &Arena, addr: u32, v: f32) {
    write_u32(arena, addr, v.to_bits());
}

#[inline]
fn read_matrix(arena: &Arena, addr: u32) -> Matrix {
    let mut raw = [0u8; 64];
    arena.read_bytes(addr, &mut raw);
    std::array::from_fn(|i| {
        f32::from_le_bytes([raw[4 * i], raw[4 * i + 1], raw[4 * i + 2], raw[4 * i + 3]])
    })
}

#[inline]
fn write_matrix(arena: &Arena, addr: u32, m: &Matrix) {
    let mut raw = [0u8; 64];
    for (i, &v) in m.iter().enumerate() {
        raw[4 * i..4 * i + 4].copy_from_slice(&v.to_le_bytes());
    }
    arena.write_bytes(addr, &raw);
}

#[inline]
fn rot_x(m: &mut Matrix, s: f32, c: f32) {
    for row in 0..4 {
        let base = 4 * row + 1;
        let (x, y) = math::rotate(m[base], m[base + 1], s, c);
        m[base] = x;
        m[base + 1] = y;
    }
}

#[inline]
fn rot_y(m: &mut Matrix, s: f32, c: f32) {
    for row in 0..4 {
        let base = 4 * row;
        let (z, x) = math::rotate(m[base + 2], m[base], s, c);
        m[base] = x;
        m[base + 2] = z;
    }
}

#[inline]
fn rot_z(m: &mut Matrix, s: f32, c: f32) {
    for row in 0..4 {
        let base = 4 * row;
        let (x, y) = math::rotate(m[base], m[base + 1], s, c);
        m[base] = x;
        m[base + 1] = y;
    }
}

#[inline]
fn invers_matrix4x4(m: &Matrix) -> Matrix {
    if m.chunks(4).any(|row| row.iter().all(|&e| e == 0.0)) {
        IDENTITY
    } else {
        math::inverse4x4(m)
    }
}

#[inline]
fn apply_matrix(m: &Matrix, v: [f32; 4]) -> [f32; 4] {
    std::array::from_fn(|i| {
        #[allow(clippy::cast_possible_truncation)]
        let i_u32 = i as u32;
        let col = [m[i], m[4 + i], m[8 + i], m[12 + i]];
        math::mul4x4_component(i_u32, v, col)
    })
}

#[inline]
fn trig_pair(e: &Exec, cos_fn: X87Fn, sin_fn: X87Fn, angle: f32) -> Option<(f32, f32)> {
    let x = f64::from(angle);
    let c = crt_math::ext_to_f32(cos_fn(e, &[x])?);
    let s = crt_math::ext_to_f32(sin_fn(e, &[x])?);
    Some((s, c))
}

#[inline]
fn fcall_cdecl(e: &mut Exec, addr: u32, words: &[u32]) -> Option<f64> {
    let args = Args {
        ecx: 0,
        edx: 0,
        stack: words.to_vec(),
        slots: 0,
    };
    e.call(addr, Conv::Cdecl, &args).ok()?.st0
}

#[inline]
fn call_cdecl(e: &mut Exec, addr: u32, words: &[u32]) -> Option<Ret> {
    let args = Args {
        ecx: 0,
        edx: 0,
        stack: words.to_vec(),
        slots: 0,
    };
    e.call(addr, Conv::Cdecl, &args).ok()
}

/// Validates every mesh upload table up front so `try_calc_element` never fails
/// after mutating arena state.
fn validate_upload_list(arena: &Arena, chr_id: u32, list: u32, written: &[bool; MAX_BONES]) -> bool {
    if list == 0 {
        return true;
    }
    if !arena.is_mapped(list, 0x14) {
        return false;
    }
    let mesh_count = read_u32(arena, list) & 0x7fff_ffff;
    if mesh_count == 0 {
        return true;
    }
    if mesh_count > MAX_MESHES {
        return false;
    }
    let items = read_u32(arena, list.wrapping_add(4));
    let tables_outer = read_u32(arena, list.wrapping_add(0x10));
    if items == 0
        || tables_outer == 0
        || !arena.is_mapped(items, (mesh_count as usize) * 4)
        || !arena.is_mapped(tables_outer.wrapping_add(0x14), 4)
    {
        return false;
    }
    let tables = read_u32(arena, tables_outer.wrapping_add(0x14));
    if tables == 0 || !arena.is_mapped(tables, (mesh_count as usize) * 4) {
        return false;
    }
    for i in 0..mesh_count {
        let inst = read_u32(arena, items.wrapping_add(4 * i));
        let index = read_u32(arena, tables.wrapping_add(4 * i));
        if inst == 0 || index == 0 || !arena.is_mapped(inst, 0x10) {
            return false;
        }
        let skel = read_u32(arena, inst);
        let out = read_u32(arena, inst.wrapping_add(0xc));
        if skel == 0 || !arena.is_mapped(skel.wrapping_add(0x18), 4) {
            return false;
        }
        let count = read_u32(arena, skel.wrapping_add(0x18)) & 0x7fff_ffff;
        if count == 0 {
            continue;
        }
        if count > MAX_UPLOAD_JOINTS
            || out == 0
            || !arena.is_mapped(index, (count as usize) * 4)
            || !arena.is_mapped(out, (count as usize) * 0x40)
        {
            return false;
        }
        for j in 0..count {
            let bone = read_u32(arena, index.wrapping_add(4 * j));
            #[allow(clippy::cast_possible_wrap)]
            if chr_id != 0x206a || (bone as i32) < 0x42 {
                let idx = bone as usize;
                if idx >= MAX_BONES || !written[idx] {
                    return false;
                }
            }
        }
    }
    true
}

/// Bit-exact `graphicCharacterInstanceSetSkeletonMatrices` (`0x0063be60`) over
/// our local matrix buffer.
fn upload_skeleton_matrices(
    arena: &Arena,
    chr_id: u32,
    list: u32,
    buf: &[Matrix; MAX_BONES],
    upload: &mut Vec<u8>,
) {
    if list == 0 {
        return;
    }
    let mesh_count = read_u32(arena, list) & 0x7fff_ffff;
    if mesh_count == 0 {
        return;
    }
    let items = read_u32(arena, list.wrapping_add(4));
    let tables_outer = read_u32(arena, list.wrapping_add(0x10));
    let tables = read_u32(arena, tables_outer.wrapping_add(0x14));
    for i in 0..mesh_count {
        let inst = read_u32(arena, items.wrapping_add(4 * i));
        let skel = read_u32(arena, inst);
        let out = read_u32(arena, inst.wrapping_add(0xc));
        let count = read_u32(arena, skel.wrapping_add(0x18)) & 0x7fff_ffff;
        if count == 0 {
            continue;
        }
        let index = read_u32(arena, tables.wrapping_add(4 * i));
        let byte_len = (count as usize) * 0x40;
        upload.resize(byte_len, 0);
        if chr_id == 0x206a {
            arena.read_bytes(out, upload);
        }
        for j in 0..count {
            let bone = read_u32(arena, index.wrapping_add(4 * j));
            #[allow(clippy::cast_possible_wrap)]
            if chr_id != 0x206a || (bone as i32) < 0x42 {
                let m = &buf[bone as usize];
                let dst = (j as usize) * 0x40;
                for (w, &v) in m.iter().enumerate() {
                    let bits = round_trip(v).to_bits();
                    upload[dst + 4 * w..dst + 4 * w + 4].copy_from_slice(&bits.to_le_bytes());
                }
            }
        }
        arena.write_bytes(out, upload);
    }
}

/// What one fast run did.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum Fast {
    /// The fast path wrote the whole result.
    Done,
    /// The fast path wrote nothing (or put back everything it wrote): the game's function must run.
    Refused,
}

/// Whether `Ch_CalcElement` on this character calls back into the game part way through (an element
/// with a quaternion matrix and no given matrix, `any_quat`, found by the pre-validation pass; or model
/// 0x66's restore while uploading): a failed call there comes after writes, so the fast path saves what
/// it may write first and puts it back before refusing (B205). Ordinary characters pay no extra pass.
fn calls_mid_run(chr_id: u32, any_quat: bool, uploads: bool, restore: bool) -> bool {
    any_quat || (uploads && restore && chr_id == 0x66)
}

/// A game call the fast path makes after it has written (`Ch_ElemCalcQuaternion`,
/// `...RestoreDefault`); `None` when it failed (or a test made it fail, `plant::fail_now`).
fn mid_run_call(e: &mut Exec, addr: u32, words: &[u32]) -> Option<Ret> {
    if plant::fail_now() {
        return None;
    }
    call_cdecl(e, addr, words)
}

/// Puts back what the fast path wrote before a failed mid-run call, then refuses.
fn give_back(arena: &Arena, guard: Option<&crate::fast_verify::Spans>) -> Fast {
    if let Some(spans) = guard {
        spans.restore(arena);
    }
    Fast::Refused
}

fn try_calc_element(e: &mut Exec, chr: u32) -> Fast {
    let Some(cos_fn) = crt_math::intrinsic("MSVCR110.dll!_CIcos") else {
        return Fast::Refused;
    };
    let Some(sin_fn) = crt_math::intrinsic("MSVCR110.dll!_CIsin") else {
        return Fast::Refused;
    };
    // Probe SSE2/x87 trig support before mutating anything.
    if trig_pair(e, cos_fn, sin_fn, 0.0).is_none() {
        return Fast::Refused;
    }

    let k1000_addr = e.mem().rebase(K1000_ADDR);
    let k001_addr = e.mem().rebase(K001_ADDR);
    let kpi_half_addr = e.mem().rebase(KPI_HALF_ADDR);
    let no_upload_addr = e.mem().rebase(NO_SKELETON_UPLOAD);
    let restore_66_addr = e.mem().rebase(RESTORE_66);

    let (
        parent,
        given_world,
        model,
        hdr,
        elem_count,
        mesh_flag,
        elems_base,
        skip_upload,
        inst0,
        inst1,
        chr_id,
        restore_66,
        any_quat,
    ) = {
        let arena = e.arena();
        if chr == 0
            || !arena.is_mapped(chr, 0x840)
            || !arena.is_mapped(k1000_addr, 8)
            || !arena.is_mapped(k001_addr, 8)
            || !arena.is_mapped(kpi_half_addr, 8)
            || !arena.is_mapped(no_upload_addr, 4)
            || !arena.is_mapped(restore_66_addr, 4)
        {
            return Fast::Refused;
        }
        let parent = read_u32(arena, chr.wrapping_add(0x19c));
        let given_world = read_u32(arena, chr.wrapping_add(0x10c));
        let model = read_u32(arena, chr.wrapping_add(0x1c4));
        let hdr = read_u32(arena, chr.wrapping_add(0x1c0));
        let elems_base = read_u32(arena, chr.wrapping_add(0x328));
        if model == 0
            || hdr == 0
            || !arena.is_mapped(model, 0x40)
            || !arena.is_mapped(hdr, 0x10)
        {
            return Fast::Refused;
        }
        let elem_count = usize::from(read_u16(arena, hdr.wrapping_add(0xa)));
        let mesh_flag = read_u16(arena, hdr.wrapping_add(8));
        let skip_upload = read_u32(arena, no_upload_addr) != 0;
        // read once: the guard below and the restore call at the end must agree (B205 review)
        let restore_66 = read_u32(arena, restore_66_addr) != 0;
        let inst0 = read_u32(arena, chr.wrapping_add(0x830));
        let inst1 = read_u32(arena, chr.wrapping_add(0x838));
        let chr_id = u32::from(read_u16(arena, chr));

        if parent != 0 {
            if !arena.is_mapped(parent, 0x330) {
                return Fast::Refused;
            }
            let pm = read_u32(arena, parent.wrapping_add(0x1c4));
            let pe = read_u32(arena, parent.wrapping_add(0x328));
            let ei = read_u32(arena, chr.wrapping_add(0x1a0));
            let em_addr = pe.wrapping_add(ei.wrapping_mul(ELEM_STRIDE)).wrapping_add(0x88);
            if pm == 0
                || pe == 0
                || !arena.is_mapped(pm.wrapping_add(0x30), 4)
                || !arena.is_mapped(em_addr, 0x40)
            {
                return Fast::Refused;
            }
        } else if given_world != 0 && !arena.is_mapped(given_world, 0x40) {
            return Fast::Refused;
        }

        if elem_count > 0 {
            let Some(elems_bytes) = elem_count.checked_mul(ELEM_STRIDE as usize) else {
                return Fast::Refused;
            };
            if elems_base == 0 || !arena.is_mapped(elems_base, elems_bytes) {
                return Fast::Refused;
            }
        }

        // Pre-validate every element's pointers, angles and upload slots before writing anything;
        // note on the way whether one takes `Ch_ElemCalcQuaternion` (the guard below).
        let mut any_quat = false;
        let ok = SCRATCH.with(|cell| {
            let mut s = cell.borrow_mut();
            s.written.fill(false);
            for k in 0..elem_count {
                #[allow(clippy::cast_possible_truncation)]
                let el = elems_base.wrapping_add((k as u32).wrapping_mul(ELEM_STRIDE));
                let bone_owner = read_u32(arena, el);
                let bone_mat = bone_owner.wrapping_add(0x88);
                if bone_owner == 0 || !arena.is_mapped(bone_mat, 0x40) {
                    return false;
                }
                let given = read_u32(arena, el.wrapping_add(0xc8));
                if given != 0 {
                    if !arena.is_mapped(given, 0x40) {
                        return false;
                    }
                } else {
                    any_quat |= read_u32(arena, el.wrapping_add(0xcc)) != 0;
                    for off in [0xe4u32, 0xe8, 0xec] {
                        let a = read_f32(arena, el.wrapping_add(off));
                        if !a.is_finite()
                            || (a.abs() >= 65536.0
                                && trig_pair(e, cos_fn, sin_fn, round_trip(a)).is_none())
                        {
                            return false;
                        }
                    }
                }
                if !skip_upload {
                    let slot = read_u32(arena, el.wrapping_add(4)) as usize;
                    if slot >= MAX_BONES {
                        return false;
                    }
                    s.written[slot] = true;
                }
            }
            mesh_flag == 0
                || skip_upload
                || (validate_upload_list(arena, chr_id, inst0, &s.written)
                    && validate_upload_list(arena, chr_id, inst1, &s.written))
        });
        if !ok {
            return Fast::Refused;
        }
        (
            parent,
            given_world,
            model,
            hdr,
            elem_count,
            mesh_flag,
            elems_base,
            skip_upload,
            inst0,
            inst1,
            chr_id,
            restore_66,
            any_quat,
        )
    };
    let _ = hdr;

    // A character whose run calls back into the game after writing gets its spans saved first, so a
    // failed call can put everything back and refuse (the game's function then runs on the same input).
    let guard = {
        let arena = e.arena();
        if calls_mid_run(chr_id, any_quat, mesh_flag != 0 && !skip_upload, restore_66) {
            let mut spans = crate::fast_verify::Spans::default();
            verify_spans(arena, chr, &mut spans);
            spans.save(arena);
            Some(spans)
        } else {
            None
        }
    };

    // Step 1: character world matrices (+0x250 unit, +0x1d0 world, +0x210 scaled world).
    let k1000 = read_f64(e.arena(), k1000_addr);
    let world_addr = chr.wrapping_add(0x1d0);
    let world = if parent != 0 {
        let arena = e.arena();
        write_matrix(arena, chr.wrapping_add(0x250), &IDENTITY);
        write_matrix(arena, world_addr, &IDENTITY);
        write_matrix(arena, chr.wrapping_add(0x210), &IDENTITY);

        let mut s4 = IDENTITY;
        let ei = read_u32(arena, chr.wrapping_add(0x1a0));
        let pm = read_u32(arena, parent.wrapping_add(0x1c4));
        let s = r32(1.0 / f64::from(read_f32(arena, pm.wrapping_add(0x30))));
        let s = r32(f64::from(s) * f64::from(read_f32(arena, chr.wrapping_add(0x1b4))));
        s4[0] = s;
        s4[5] = s;
        s4[10] = s;
        let em_addr = read_u32(arena, parent.wrapping_add(0x328))
            .wrapping_add(ei.wrapping_mul(ELEM_STRIDE))
            .wrapping_add(0x88);
        let em = read_matrix(arena, em_addr);
        let mut t = math::mul4x4(&em, &s4);
        let mut v = [0.0f32; 4];
        for (k, slot) in v.iter_mut().enumerate() {
            #[allow(clippy::cast_possible_truncation)]
            let off = 0x1a4 + 4 * (k as u32);
            *slot = read_f32(arena, chr.wrapping_add(off));
        }
        let pm_scale = f64::from(read_f32(arena, pm.wrapping_add(0x30)));
        for slot in v.iter_mut().take(3) {
            *slot = r32(pm_scale * f64::from(*slot));
        }
        for k in 0..3 {
            t[12 + k] = r32(f64::from(t[12 + k]) * k1000);
        }
        let v_out = apply_matrix(&t, v);
        for k in 0..3 {
            t[12 + k] = round_trip(v_out[k]);
        }
        let pw = read_matrix(arena, parent.wrapping_add(0x1d0));
        let w = math::mul4x4(&pw, &t);
        write_matrix(arena, world_addr, &w);
        w
    } else if given_world != 0 {
        let arena = e.arena();
        write_matrix(arena, chr.wrapping_add(0x250), &IDENTITY);
        write_matrix(arena, world_addr, &IDENTITY);
        write_matrix(arena, chr.wrapping_add(0x210), &IDENTITY);
        let w = read_matrix(arena, given_world);
        write_matrix(arena, world_addr, &w);
        w
    } else {
        // Compute pitch/yaw via Exec::call (once per character) before finalizing world matrix.
        let (d, pitch_target, pitch_args, raw_yaw, trans) = {
            let arena = e.arena();
            let k001 = read_f64(arena, k001_addr);
            let kpi_half = read_f64(arena, kpi_half_addr);
            let d = r32(
                f64::from(read_f32(arena, model.wrapping_add(0x30)))
                    / f64::from(read_f32(arena, model.wrapping_add(0x38)))
                    * k001,
            );
            let pitch_target = f64::from(read_f32(arena, chr.wrapping_add(0x160)));
            let pitch_args = [
                round_trip(read_f32(arena, chr.wrapping_add(0x15c))).to_bits(),
                round_trip(read_f32(arena, chr.wrapping_add(0x160))).to_bits(),
                round_trip(read_f32(arena, chr.wrapping_add(0x164))).to_bits(),
            ];
            let raw_yaw = r32(-f64::from(read_f32(arena, chr.wrapping_add(0x158))) - kpi_half);
            let trans = [
                r32(
                    f64::from(read_f32(arena, chr.wrapping_add(0x6c)))
                        + f64::from(read_f32(arena, chr.wrapping_add(0xc))),
                ),
                r32(
                    f64::from(read_f32(arena, chr.wrapping_add(0x70)))
                        + f64::from(read_f32(arena, chr.wrapping_add(0x10))),
                ),
                r32(
                    f64::from(read_f32(arena, chr.wrapping_add(0x74)))
                        + f64::from(read_f32(arena, chr.wrapping_add(0x14))),
                ),
            ];
            (d, pitch_target, pitch_args, raw_yaw, trans)
        };

        let pitch = if pitch_target != 0.0 {
            let addr = e.mem().rebase(PITCH_APPROACH);
            let Some(st0) = fcall_cdecl(e, addr, &pitch_args) else {
                return Fast::Refused;
            };
            let a = r32(st0);
            if !a.is_finite() {
                return Fast::Refused;
            }
            Some(a)
        } else {
            None
        };
        let yaw = {
            let addr = e.mem().rebase(CHECK_RADIAN);
            let Some(st0) = fcall_cdecl(e, addr, &[raw_yaw.to_bits()]) else {
                return Fast::Refused;
            };
            let y = r32(st0);
            if !y.is_finite() {
                return Fast::Refused;
            }
            y
        };
        let pitch_sc = match pitch {
            Some(a) => match trig_pair(e, cos_fn, sin_fn, a) {
                Some(pair) => Some(pair),
                None => return Fast::Refused,
            },
            None => None,
        };
        let Some((sy, cy)) = trig_pair(e, cos_fn, sin_fn, yaw) else {
            return Fast::Refused;
        };

        let arena = e.arena();
        write_matrix(arena, chr.wrapping_add(0x250), &IDENTITY);
        write_matrix(arena, chr.wrapping_add(0x210), &IDENTITY);

        let mut s4 = IDENTITY;
        s4[0] = r32(f64::from(read_f32(arena, chr.wrapping_add(0x5c))) * f64::from(d));
        s4[5] = r32(f64::from(read_f32(arena, chr.wrapping_add(0x60))) * f64::from(d));
        s4[10] = r32(f64::from(read_f32(arena, chr.wrapping_add(0x64))) * f64::from(d));
        if let (Some(a), Some((sx, cx))) = (pitch, pitch_sc) {
            write_f32(arena, chr.wrapping_add(0x15c), a);
            rot_x(&mut s4, sx, cx);
        }
        rot_y(&mut s4, sy, cy);
        s4[12] = trans[0];
        s4[13] = trans[1];
        s4[14] = trans[2];
        write_matrix(arena, world_addr, &s4);
        s4
    };

    // Scaled world matrix (+0x210).
    {
        let arena = e.arena();
        let mut u = IDENTITY;
        let sc = f64::from(round_trip(read_f32(arena, model.wrapping_add(0x3c))));
        let scale_inv = f64::from(read_f32(arena, chr.wrapping_add(0x110)));
        u[0] = r32(sc / (f64::from(read_f32(arena, chr.wrapping_add(0x5c))) * scale_inv));
        u[5] = r32(sc / (f64::from(read_f32(arena, chr.wrapping_add(0x60))) * scale_inv));
        u[10] = r32(sc / (f64::from(read_f32(arena, chr.wrapping_add(0x64))) * scale_inv));
        let scaled = math::mul4x4(&world, &u);
        write_matrix(arena, chr.wrapping_add(0x210), &scaled);
    }

    // Step 2: per-element matrices and local skin buffer (never hold SCRATCH borrow across Exec::call).
    let quat_addr = e.mem().rebase(ELEM_CALC_QUATERNION);
    for k in 0..elem_count {
        #[allow(clippy::cast_possible_truncation)]
        let el = elems_base.wrapping_add((k as u32).wrapping_mul(ELEM_STRIDE));
        let em_addr = el.wrapping_add(0x88);
        let given = read_u32(e.arena(), el.wrapping_add(0xc8));
        let res_opt = if given != 0 {
            let arena = e.arena();
            let mut em = read_matrix(arena, given);
            if skip_upload {
                write_matrix(arena, em_addr, &em);
                None
            } else {
                for v in &mut em[12..15] {
                    *v = r32(f64::from(*v) / k1000);
                }
                write_matrix(arena, em_addr, &em);
                let bone_addr = read_u32(arena, el).wrapping_add(0x88);
                let bone_mat = read_matrix(arena, bone_addr);
                let inv = invers_matrix4x4(&bone_mat);
                Some(math::mul4x4(&inv, &em))
            }
        } else {
            let (mut s4, rx, ry, rz, bone_addr, has_quat) = {
                let arena = e.arena();
                let mut m = IDENTITY;
                m[0] = round_trip(read_f32(arena, el.wrapping_add(0x104)));
                m[5] = round_trip(read_f32(arena, el.wrapping_add(0x108)));
                m[10] = round_trip(read_f32(arena, el.wrapping_add(0x10c)));
                let rx = round_trip(read_f32(arena, el.wrapping_add(0xe4)));
                let ry = round_trip(read_f32(arena, el.wrapping_add(0xe8)));
                let rz = round_trip(read_f32(arena, el.wrapping_add(0xec)));
                let bone_addr = read_u32(arena, el).wrapping_add(0x88);
                let has_quat = read_u32(arena, el.wrapping_add(0xcc)) != 0;
                (m, rx, ry, rz, bone_addr, has_quat)
            };
            if let Some((sx, cx)) = trig_pair(e, cos_fn, sin_fn, rx) {
                rot_x(&mut s4, sx, cx);
            }
            if let Some((sy, cy)) = trig_pair(e, cos_fn, sin_fn, ry) {
                rot_y(&mut s4, sy, cy);
            }
            if let Some((sz, cz)) = trig_pair(e, cos_fn, sin_fn, rz) {
                rot_z(&mut s4, sz, cz);
            }
            {
                let arena = e.arena();
                s4[12] = round_trip(read_f32(arena, el.wrapping_add(0xf4)));
                s4[13] = round_trip(read_f32(arena, el.wrapping_add(0xf8)));
                s4[14] = round_trip(read_f32(arena, el.wrapping_add(0xfc)));
                let bone_mat = read_matrix(arena, bone_addr);
                let em = math::mul4x4(&bone_mat, &s4);
                write_matrix(arena, em_addr, &em);
            }
            if has_quat {
                if mid_run_call(e, quat_addr, &[el]).is_none() {
                    return give_back(e.arena(), guard.as_ref());
                }
                if skip_upload {
                    None
                } else {
                    let arena = e.arena();
                    let bone_addr2 = read_u32(arena, el).wrapping_add(0x88);
                    let bone_mat = read_matrix(arena, bone_addr2);
                    let em = read_matrix(arena, em_addr);
                    let inv = invers_matrix4x4(&bone_mat);
                    Some(math::mul4x4(&inv, &em))
                }
            } else if skip_upload {
                None
            } else {
                Some(s4)
            }
        };
        if let Some(res) = res_opt {
            let arena = e.arena();
            let slot = read_u32(arena, el.wrapping_add(4)) as usize;
            SCRATCH.with(|cell| {
                cell.borrow_mut().buf[slot] = res;
            });
            if given != 0 {
                write_u32(arena, el.wrapping_add(0xc8), 0);
            }
        }
    }

    // Step 3: upload skin matrices to both character instances (+0x830, +0x838).
    if mesh_flag != 0 && !skip_upload {
        let arena = e.arena();
        SCRATCH.with(|cell| {
            let mut s = cell.borrow_mut();
            let Scratch { buf, upload, .. } = &mut *s;
            upload_skeleton_matrices(arena, chr_id, inst0, buf, upload);
            upload_skeleton_matrices(arena, chr_id, inst1, buf, upload);
        });
    }

    if mesh_flag != 0 && !skip_upload && restore_66 && chr_id == 0x66 {
        let restore_addr = e.mem().rebase(RESTORE_SKELETON_MATRIX);
        for bone in [0x6bu32, 0x6c] {
            let inst = read_u32(e.arena(), chr.wrapping_add(0x830));
            if mid_run_call(e, restore_addr, &[inst, bone]).is_none() {
                return give_back(e.arena(), guard.as_ref());
            }
        }
    }

    Fast::Done
}


/// Plant mode (B205, `FFXU_FAST_VERIFY=plant`, tests only): the branches no developer save reaches
/// (a given world matrix, a given element matrix, a quaternion matrix, model 0x66's restore, model
/// 0x206a's kept bones, and a game call that fails part way) are forced onto live characters'
/// real inputs. Each planted call runs the fast path, puts every span back, runs the game's own
/// `Ch_CalcElement` on the same input, compares the bytes, then puts the spans and the planted
/// words back, so the real call after it sees the game's own input.
pub(crate) mod plant {
    use std::cell::Cell;
    use std::sync::Mutex;
    use std::sync::atomic::{AtomicU32, AtomicU64, Ordering};

    use ffx_bridge::Mem as _;
    use ffx_host::exec::{Exec, Next};
    use ffx_host::table::Args;
    use ffx_system::math::Matrix;

    use super::{
        ELEM_STRIDE, Fast, IDENTITY, NO_SKELETON_UPLOAD, RESTORE_66, read_matrix, read_u16, read_u32,
        rot_x, rot_y, try_calc_element, verify_spans, write_matrix, write_u32,
    };
    use crate::fast_verify::{Diff, Spans, Stats};

    /// Held across a whole verify call in plant mode.
    pub(crate) static LOCK: Mutex<()> = Mutex::new(());
    static TURN: AtomicU64 = AtomicU64::new(0);
    /// One 0x100-byte heap block for the planted matrices, taken once (no per-call heap traffic).
    static BLOCK: AtomicU32 = AtomicU32::new(0);

    thread_local! {
        static FAIL: Cell<bool> = const { Cell::new(false) };
        static FAILED: Cell<u32> = const { Cell::new(0) };
    }

    /// Whether the next mid-run game call should fail (the planted failure variants).
    #[inline]
    pub(super) fn fail_now() -> bool {
        let fail = FAIL.with(Cell::get);
        if fail {
            FAILED.with(|n| n.set(n.get().wrapping_add(1)));
        }
        fail
    }

    /// The planted variants, in turn order (also the `PLANTED` branch names).
    pub(crate) const VARIANTS: [&str; 13] = [
        "given_world", "given", "given_skip", "quat_1", "quat_half", "quat_0", "quat_skip",
        "restore_66", "id_206a", "fail_quat", "fail_restore", "restore_66_bone", "id_206a_kept",
    ];

    pub static PLANTED: Stats = Stats::new(
        "calc_element_planted",
        [
            VARIANTS[0], VARIANTS[1], VARIANTS[2], VARIANTS[3], VARIANTS[4], VARIANTS[5], VARIANTS[6],
            VARIANTS[7], VARIANTS[8], VARIANTS[9], VARIANTS[10], VARIANTS[11], VARIANTS[12], "", "", "",
        ],
    );

    /// Plants one variant on every 4th call (the first that fits this character).
    pub(super) fn maybe_plant(e: &mut Exec, args: &Args, next: Next, chr: u32) {
        let turn = TURN.fetch_add(1, Ordering::Relaxed);
        if !turn.is_multiple_of(4) || chr == 0 || !e.arena().is_mapped(chr, 0x840) {
            return;
        }
        let first = (turn / 4) as usize;
        for k in 0..11 {
            if plant_one(e, args, next, chr, (first + k) % 11, turn) {
                return;
            }
        }
    }

    fn block(e: &Exec) -> u32 {
        let b = BLOCK.load(Ordering::Relaxed);
        if b != 0 {
            return b;
        }
        let b = e.alloc(0x100);
        BLOCK.store(b, Ordering::Relaxed);
        b
    }

    /// A rotation about x then y by angles from `turn`, moved to `at`.
    fn planted_matrix(turn: u64, at: [f32; 3]) -> Matrix {
        #[allow(clippy::cast_precision_loss)]
        let a = (turn % 997) as f32 * 0.0137 + 0.21;
        let mut m = IDENTITY;
        rot_x(&mut m, a.sin(), a.cos());
        rot_y(&mut m, (a * 1.7).sin(), (a * 1.7).cos());
        m[12] = at[0];
        m[13] = at[1];
        m[14] = at[2];
        m
    }

    /// Whether the character's `n` elements at `elems` are mapped (`plant_one` never reads or writes
    /// an unmapped element array on a fallback character).
    pub(super) fn elems_mapped(arena: &ffx_host::arena::Arena, elems: u32, n: u32) -> bool {
        n > 0
            && elems != 0
            && (n as usize)
                .checked_mul(ELEM_STRIDE as usize)
                .is_some_and(|len| arena.is_mapped(elems, len))
    }

    #[allow(clippy::too_many_lines)]
    fn plant_one(e: &mut Exec, args: &Args, next: Next, chr: u32, variant: usize, turn: u64) -> bool {
        let skip_addr = e.mem().rebase(NO_SKELETON_UPLOAD);
        let restore_addr = e.mem().rebase(RESTORE_66);
        let (parent, elems, n, elems_ok, uploads) = {
            let arena = e.arena();
            let hdr = read_u32(arena, chr.wrapping_add(0x1c0));
            if hdr == 0
                || !arena.is_mapped(hdr, 0x10)
                || !arena.is_mapped(skip_addr, 4)
                || !arena.is_mapped(restore_addr, 4)
            {
                return false;
            }
            let n = u32::from(read_u16(arena, hdr.wrapping_add(0xa)));
            let elems = read_u32(arena, chr.wrapping_add(0x328));
            let elems_ok = elems_mapped(arena, elems, n);
            let uploads = read_u16(arena, hdr.wrapping_add(8)) != 0 && read_u32(arena, skip_addr) == 0;
            (read_u32(arena, chr.wrapping_add(0x19c)), elems, n, elems_ok, uploads)
        };
        let elem = |k: u32| elems.wrapping_add(k.wrapping_mul(ELEM_STRIDE));
        #[allow(clippy::cast_possible_truncation)]
        let pick = (turn / 4 % u64::from(n.max(1))) as u32;
        // an element without a given matrix (the quaternion is read only on those)
        let quat_elem = elems_ok.then(|| {
            (0..n)
                .map(|k| elem((pick + k) % n))
                .find(|&el| read_u32(e.arena(), el.wrapping_add(0xc8)) == 0)
        }).flatten();
        let fits = match variant {
            0 => parent == 0,
            1 | 2 => elems_ok,
            3..=6 | 9 => quat_elem.is_some(),
            7 | 8 | 10 => uploads,
            _ => false,
        };
        if !fits {
            return false;
        }
        let mat = block(e);
        if mat == 0 {
            return false;
        }
        // planted words and their old values, put back in reverse
        let mut undo: Vec<(u32, u32)> = Vec::new();
        let set = |undo: &mut Vec<(u32, u32)>, arena: &ffx_host::arena::Arena, addr: u32, v: u32| {
            undo.push((addr, read_u32(arena, addr)));
            write_u32(arena, addr, v);
        };
        let restore_bone;
        {
            let arena = e.arena();
            match variant {
                0 => {
                    let w = read_matrix(arena, chr.wrapping_add(0x1d0));
                    write_matrix(arena, mat, &planted_matrix(turn, [w[12] + 1.5, w[13], w[14] - 0.75]));
                    set(&mut undo, arena, chr.wrapping_add(0x10c), mat);
                }
                1 | 2 => {
                    let el = elem(pick);
                    let m = read_matrix(arena, el.wrapping_add(0x88));
                    write_matrix(arena, mat, &planted_matrix(turn, [m[12] * 1000.0, m[13] * 1000.0, m[14] * 1000.0 + 250.0]));
                    set(&mut undo, arena, el.wrapping_add(0xc8), mat);
                    if variant == 2 {
                        set(&mut undo, arena, skip_addr, 1);
                    }
                }
                3..=6 | 9 => {
                    let el = quat_elem.unwrap_or(0);
                    let m = read_matrix(arena, el.wrapping_add(0x88));
                    write_matrix(arena, mat, &planted_matrix(turn, [m[12], m[13] + 0.1, m[14]]));
                    let w: f32 = match variant {
                        3 => 1.0,
                        5 => 0.0,
                        _ => 0.375,
                    };
                    set(&mut undo, arena, el.wrapping_add(0xcc), mat);
                    set(&mut undo, arena, el.wrapping_add(0xe0), w.to_bits());
                    if variant == 6 {
                        set(&mut undo, arena, skip_addr, 1);
                    }
                }
                7 | 10 => {
                    let w0 = read_u32(arena, chr);
                    set(&mut undo, arena, chr, (w0 & 0xffff_0000) | 0x66);
                    set(&mut undo, arena, restore_addr, 1);
                }
                8 => {
                    let w0 = read_u32(arena, chr);
                    set(&mut undo, arena, chr, (w0 & 0xffff_0000) | 0x206a);
                }
                _ => {}
            }
            // whether the planted run really takes the branch's distinct path: a held bone for the restore,
            // a bone at or past 0x42 (kept, not uploaded) for model 0x206a
            let list0 = read_u32(arena, chr.wrapping_add(0x830));
            let list1 = read_u32(arena, chr.wrapping_add(0x838));
            restore_bone = (variant == 7 && holds_bone(arena, list0, |b| b == 0x6b || b == 0x6c))
                || (variant == 8
                    && (holds_bone(arena, list0, kept_206a) || holds_bone(arena, list1, kept_206a)));
        }
        let mut spans = Spans::default();
        verify_spans(e.arena(), chr, &mut spans);
        spans.save(e.arena());
        let id = read_u16(e.arena(), chr);
        let what = format!("planted {} chr {chr:#010x} id {id:#06x}", VARIANTS[variant]);
        if variant == 9 || variant == 10 {
            // a failed game call part way: the fast path must refuse and leave every byte as it was
            let mut before = Vec::new();
            spans.read(e.arena(), &mut before);
            let failed = FAILED.with(Cell::get);
            FAIL.with(|f| f.set(true));
            let got = try_calc_element(e, chr);
            FAIL.with(|f| f.set(false));
            // counted only when the run got as far as the failing call (after its writes)
            let reached = FAILED.with(Cell::get) != failed;
            let mut after = Vec::new();
            spans.read(e.arena(), &mut after);
            spans.restore(e.arena());
            let mut diff = spans.diff(&after, &before);
            if diff.is_none() && got != Fast::Refused {
                diff = Some(Diff { addr: 0, span: 0, offset: 0, count: 1, fast: [1, 0, 0, 0], game: [0; 4] });
            }
            if reached {
                PLANTED.branch(variant, 1);
                PLANTED.record(&what, diff, spans.len());
            } else {
                PLANTED.fallbacks.fetch_add(1, Ordering::Relaxed);
            }
        } else if try_calc_element(e, chr) == Fast::Done {
            let mut fast = Vec::new();
            spans.read(e.arena(), &mut fast);
            spans.restore(e.arena());
            let _ = next.call(e, args);
            let mut game = Vec::new();
            spans.read(e.arena(), &mut game);
            spans.restore(e.arena());
            PLANTED.branch(variant, 1);
            if restore_bone {
                PLANTED.branch(if variant == 8 { 12 } else { 11 }, 1);
            }
            PLANTED.record(&what, spans.diff(&fast, &game), spans.len());
        } else {
            spans.restore(e.arena());
            PLANTED.fallbacks.fetch_add(1, Ordering::Relaxed);
        }
        for &(addr, v) in undo.iter().rev() {
            write_u32(e.arena(), addr, v);
        }
        true
    }

    /// A bone model 0x206a's upload keeps (`(bone as i32) >= 0x42`, as `SetSkeletonMatrices`).
    #[allow(clippy::cast_possible_wrap)]
    fn kept_206a(bone: u32) -> bool {
        bone as i32 >= 0x42
    }

    /// Whether any mesh of the instance list holds a bone `wanted` accepts in its index table (entry
    /// 1 on, as `...RestoreDefault` looks; entry 0 is a root, never one of these bones in practice).
    fn holds_bone(arena: &ffx_host::arena::Arena, list: u32, wanted: impl Fn(u32) -> bool) -> bool {
        if list == 0 || !arena.is_mapped(list, 0x14) {
            return false;
        }
        let meshes = read_u32(arena, list) & 0x7fff_ffff;
        let items = read_u32(arena, list.wrapping_add(4));
        let outer = read_u32(arena, list.wrapping_add(0x10));
        if meshes > super::MAX_MESHES
            || !arena.is_mapped(items, meshes as usize * 4)
            || !arena.is_mapped(outer.wrapping_add(0x14), 4)
        {
            return false;
        }
        let tables = read_u32(arena, outer.wrapping_add(0x14));
        if !arena.is_mapped(tables, meshes as usize * 4) {
            return false;
        }
        (0..meshes).any(|i| {
            let inst = read_u32(arena, items.wrapping_add(4 * i));
            let index = read_u32(arena, tables.wrapping_add(4 * i));
            if !arena.is_mapped(inst, 4) {
                return false;
            }
            let skel = read_u32(arena, inst);
            if !arena.is_mapped(skel.wrapping_add(0x18), 4) {
                return false;
            }
            let count = read_u32(arena, skel.wrapping_add(0x18)) & 0x7fff_ffff;
            count <= super::MAX_UPLOAD_JOINTS
                && arena.is_mapped(index, count as usize * 4)
                && (1..count).any(|j| wanted(read_u32(arena, index.wrapping_add(4 * j))))
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn enabled_by_default_and_disabled_by_zero() {
        assert!(enabled_for(None));
        assert!(enabled_for(Some(std::ffi::OsStr::new("1"))));
        assert!(!enabled_for(Some(std::ffi::OsStr::new("0"))));
    }

    #[test]
    fn the_hook_chains_onto_the_ported_entry() {
        let mut table = ffx_host::ports::table();
        assert!(
            table.get(CH_CALC_ELEMENT).is_some(),
            "Ch_CalcElement (0x00832760) must be registered"
        );
        assert!(table.chain(CH_CALC_ELEMENT, Link::Rust(hook)));
    }

    #[test]
    fn rotation_and_inverse_helpers_match_ffx_system_bridge() {
        let arena = Arena::new().unwrap();
        let base = 0x2000_0000u32;
        arena.map(base, 0x4000, "calc_element_test").unwrap();

        let mut seed = 0x1234_5678u32;
        let mut next_f32 = || -> f32 {
            seed = seed.wrapping_mul(1664525).wrapping_add(1013904223);
            ((seed >> 8) as f32 / ((1u32 << 24) as f32)) * 4.0 - 2.0
        };

        for _ in 0..64 {
            let mut m: Matrix = std::array::from_fn(|_| next_f32());
            let b: Matrix = std::array::from_fn(|_| next_f32());
            let (sx, cx) = (0.37f32, 0.929f32);
            let (sy, cy) = (-0.61f32, 0.792f32);
            let (sz, cz) = (0.83f32, -0.557f32);

            write_matrix(&arena, base, &m);
            write_matrix(&arena, base + 0x40, &b);

            // Compare local rot_x/rot_y/rot_z against ffx_system::math::bridge directly.
            let mut mem = ArenaMem(&arena);
            ffx_system::math::bridge::rotate(&mut mem, base, 1, sx, cx);
            ffx_system::math::bridge::rotate_y(&mut mem, base, sy, cy);
            ffx_system::math::bridge::rotate(&mut mem, base, 0, sz, cz);
            let expected_rot = read_matrix(&arena, base);

            rot_x(&mut m, sx, cx);
            rot_y(&mut m, sy, cy);
            rot_z(&mut m, sz, cz);
            assert_eq!(
                m.map(f32::to_bits),
                expected_rot.map(f32::to_bits),
                "rotation mismatch"
            );

            // Compare inverse4x4 + mul4x4 against bridge.
            ffx_system::math::bridge::invers_matrix4x4(&mut mem, base + 0x80, base + 0x40);
            ffx_system::math::bridge::mul4x4(&mut mem, base + 0xc0, base + 0x80, base);
            let expected_mul = read_matrix(&arena, base + 0xc0);

            let inv = invers_matrix4x4(&b);
            let got_mul = math::mul4x4(&inv, &m);
            assert_eq!(
                got_mul.map(f32::to_bits),
                expected_mul.map(f32::to_bits),
                "inverse/mul mismatch"
            );
        }

        // Zero-row matrix yields identity in invers_matrix4x4.
        let mut z = IDENTITY;
        z[4] = 0.0;
        z[5] = 0.0;
        z[6] = 0.0;
        z[7] = 0.0;
        assert_eq!(invers_matrix4x4(&z).map(f32::to_bits), IDENTITY.map(f32::to_bits));
    }

    #[test]
    fn upload_skeleton_matrices_matches_ffx_graphic_including_206a_guard() {
        let arena = Arena::new().unwrap();
        let base = 0x2100_0000u32;
        arena.map(base, 0x8000, "upload_test").unwrap();

        let list = base;
        let items = base + 0x100;
        let inst = base + 0x200;
        let skel = base + 0x300;
        let tables_outer = base + 0x400;
        let tables = base + 0x500;
        let index = base + 0x600;
        let out_fast = base + 0x1000;
        let out_ref = base + 0x2000;
        let bones_arena = base + 0x3000;

        // 1 mesh with 3 joints: bone 0, bone 0x41 (< 0x42), bone 0x42 (>= 0x42).
        write_u32(&arena, list, 1);
        write_u32(&arena, list + 4, items);
        write_u32(&arena, list + 0x10, tables_outer);
        write_u32(&arena, items, inst);
        write_u32(&arena, inst, skel);
        write_u32(&arena, skel + 0x18, 3);
        write_u32(&arena, tables_outer + 0x14, tables);
        write_u32(&arena, tables, index);
        write_u32(&arena, index, 0);
        write_u32(&arena, index + 4, 0x41);
        write_u32(&arena, index + 8, 0x42);

        let mut buf = [IDENTITY; MAX_BONES];
        let mut written = [false; MAX_BONES];
        for (slot, scale) in [(0usize, 2.0f32), (0x41, 3.0), (0x42, 4.0)] {
            let mut m = IDENTITY;
            m[0] = scale;
            m[12] = scale * 10.0;
            buf[slot] = m;
            written[slot] = true;
            write_matrix(&arena, bones_arena + ((slot as u32) << 6), &m);
        }

        // Sentinel in both output buffers so untouched bones on chr_id == 0x206a are verified.
        let mut sentinel = IDENTITY;
        sentinel[0] = 99.0;
        for j in 0..3u32 {
            write_matrix(&arena, out_fast + j * 0x40, &sentinel);
            write_matrix(&arena, out_ref + j * 0x40, &sentinel);
        }

        let mut scratch = Vec::new();
        for chr_id in [0x0001u32, 0x206a] {
            for j in 0..3u32 {
                write_matrix(&arena, out_fast + j * 0x40, &sentinel);
                write_matrix(&arena, out_ref + j * 0x40, &sentinel);
            }
            write_u32(&arena, inst + 0xc, out_fast);
            assert!(validate_upload_list(&arena, chr_id, list, &written));
            upload_skeleton_matrices(&arena, chr_id, list, &buf, &mut scratch);

            write_u32(&arena, inst + 0xc, out_ref);
            let mut mem = ArenaMem(&arena);
            ffx_graphic::state::bridge::character_set_skeleton_matrices(
                &mut mem,
                chr_id,
                list,
                bones_arena,
            );

            for j in 0..3u32 {
                let got = read_matrix(&arena, out_fast + j * 0x40);
                let exp = read_matrix(&arena, out_ref + j * 0x40);
                assert_eq!(
                    got.map(f32::to_bits),
                    exp.map(f32::to_bits),
                    "upload mismatch for chr_id={chr_id:#x} joint={j}"
                );
            }
            if chr_id == 0x206a {
                // Bone 0x42 must keep sentinel untouched.
                assert_eq!(read_matrix(&arena, out_fast + 2 * 0x40)[0], 99.0);
            }
        }
    }

    /// B205: a character whose run calls back into the game after writing (an element with a
    /// quaternion matrix and no given matrix, or model 0x66 with the restore flag while uploading)
    /// is one the fast path guards; the others need no snapshot.
    #[test]
    fn calls_mid_run_names_the_characters_that_need_a_guard() {
        // an ordinary character: no guard, whatever the flags
        assert!(!calls_mid_run(0x0001, false, true, true));
        // an element taking `Ch_ElemCalcQuaternion` (the pre-validation pass found it)
        assert!(calls_mid_run(0x0001, true, true, false));
        assert!(calls_mid_run(0x0001, true, false, false));
        // model 0x66 restores only while uploading with the flag set
        assert!(calls_mid_run(0x0066, false, true, true));
        assert!(!calls_mid_run(0x0066, false, false, true));
        assert!(!calls_mid_run(0x0066, false, true, false));
    }

    /// B205: a failed mid-run call puts back every byte the fast path wrote and refuses, so the
    /// hook runs the game's function on the same input (calc_element.rs used to report "handled").
    #[test]
    fn a_failed_mid_run_call_restores_and_refuses() {
        let arena = Arena::new().unwrap();
        let base = 0x2300_0000u32;
        arena.map(base, 0x4000, "give_back_test").unwrap();
        let chr = base;
        let hdr = base + 0x900;
        let elems = base + 0x1000;
        #[allow(clippy::cast_possible_truncation)]
        for k in 0..0x140u32 {
            arena.write_bytes(chr + 0x150 + k, &[k as u8]);
        }
        write_u32(&arena, chr + 0x1c0, hdr);
        write_u32(&arena, chr + 0x328, elems);
        arena.write_bytes(hdr + 0xa, &2u16.to_le_bytes());
        let mut guard = crate::fast_verify::Spans::default();
        verify_spans(&arena, chr, &mut guard);
        assert_eq!(guard.len(), 0x140 + 2 * ELEM_STRIDE as usize);
        guard.save(&arena);
        let mut before = Vec::new();
        guard.read(&arena, &mut before);
        // what a run writes before its quaternion call fails
        write_matrix(&arena, chr + 0x1d0, &IDENTITY);
        write_matrix(&arena, elems + 0x88, &IDENTITY);
        write_u32(&arena, elems + ELEM_STRIDE + 0xc8, 0);
        assert_eq!(give_back(&arena, Some(&guard)), Fast::Refused);
        let mut after = Vec::new();
        guard.read(&arena, &mut after);
        assert_eq!(guard.diff(&before, &after), None);
        // no guard (nothing written yet): still a refusal
        assert_eq!(give_back(&arena, None), Fast::Refused);
        assert!(!plant::fail_now());
    }

    #[test]
    fn plant_elems_mapped_rejects_null_zero_and_unmapped() {
        let arena = Arena::new().unwrap();
        let base = 0x2400_0000u32;
        arena.map(base, 0x1000, "plant_elems_mapped_test").unwrap();
        assert!(!plant::elems_mapped(&arena, base, 0));
        assert!(!plant::elems_mapped(&arena, 0, 2));
        assert!(!plant::elems_mapped(&arena, 0x7000_0000, 2));
        // 2 elements fit in 0x1000 (2 * 0x160 = 0x2c0); 12 elements (0x1080) spill past the mapping.
        assert!(plant::elems_mapped(&arena, base, 2));
        assert!(!plant::elems_mapped(&arena, base, 12));
    }

    #[test]
    fn give_back_restores_uploaded_skeleton_matrices_too() {
        let arena = Arena::new().unwrap();
        let base = 0x2500_0000u32;
        arena.map(base, 0x4000, "give_back_uploads_test").unwrap();
        let chr = base;
        let hdr = base + 0x900;
        let elems = base + 0x1000;
        let list0 = base + 0x1800;
        let items0 = base + 0x1900;
        let inst0 = base + 0x1a00;
        let skel0 = base + 0x1b00;
        let out0 = base + 0x2000;
        write_u32(&arena, chr + 0x1c0, hdr);
        write_u32(&arena, chr + 0x328, elems);
        arena.write_bytes(hdr + 0xa, &1u16.to_le_bytes());
        write_u32(&arena, chr + 0x830, list0);
        write_u32(&arena, list0, 1);
        write_u32(&arena, list0 + 4, items0);
        write_u32(&arena, items0, inst0);
        write_u32(&arena, inst0, skel0);
        write_u32(&arena, inst0 + 0xc, out0);
        write_u32(&arena, skel0 + 0x18, 2);
        for k in 0..0x80u32 {
            #[allow(clippy::cast_possible_truncation)]
            arena.write_bytes(out0 + k, &[(k ^ 0x5a) as u8]);
        }
        let mut guard = crate::fast_verify::Spans::default();
        verify_spans(&arena, chr, &mut guard);
        assert_eq!(guard.len(), 0x140 + ELEM_STRIDE as usize + 2 * 0x40);
        guard.save(&arena);
        let mut before = Vec::new();
        guard.read(&arena, &mut before);
        // Simulate Step 3 upload + bone 0x6b restore before bone 0x6c fails.
        write_matrix(&arena, out0, &IDENTITY);
        write_matrix(&arena, out0 + 0x40, &IDENTITY);
        assert_eq!(give_back(&arena, Some(&guard)), Fast::Refused);
        let mut after = Vec::new();
        guard.read(&arena, &mut after);
        assert_eq!(guard.diff(&before, &after), None);
    }

    struct ArenaMem<'a>(&'a Arena);

    impl ffx_bridge::Mem for ArenaMem<'_> {
        fn read_bytes(&self, addr: u32, out: &mut [u8]) {
            self.0.read_bytes(addr, out);
        }

        fn write_bytes(&mut self, addr: u32, data: &[u8]) {
            self.0.write_bytes(addr, data);
        }

        fn image_base(&self) -> u32 {
            0x0040_0000
        }

        fn rebase(&self, addr: u32) -> u32 {
            addr
        }
    }
}
