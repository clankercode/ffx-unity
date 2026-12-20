// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B193, petrify-look).

//! Per-character HSV pass state, shade colour tint/pulse, and Petrify (stone) status.
//!
//! The HD game colours characters through two `PhyreChrLitShader` paths:
//! 1. `HSVPass` (lane B193, Petrify): `op_chara_hsv_make` / `op_chara_hsv` call
//!    `graphicEnableHSV(inst, 1)` (`0x0064_0100`) and
//!    `graphicSetHSVParam(inst, h, s, v, w)` (`0x0064_3340`) on the character's
//!    render instance (`Ch + 0x830`), cleared by `Ch_ClutDispose` / `graphicResetHSV`.
//! 2. `MaterialColour` (lane B326, Zombie / Berserk / Curse / spell & script tints):
//!    `op_et_astatus_effect_change` (`0x007f_aed0`, battle oef2 group 0 part `0x40`),
//!    `opus_chara_status_rgb_set` (`Ch_SetShadeColEffect`, `+0x0bc..+0x0c4` &
//!    fade targets `+0x334/+0x340/+0x34c`), `Ch_SetShadeCol` (`+0x330/+0x33c/+0x348`),
//!    and `Ch_SetShade` (`+0x360/+0x364`) drive the per-character RGB shade fades
//!    that `Ch_DrawMain::shade` (`0x0082_f64c`) multiplies into `MaterialColour`
//!    every update (excluding the field walkmesh light scalar at `+0x36c`).
//!
//! Both hooks are strictly read-only observers that forward straight to
//! `next.call`. At each update boundary we combine the observed HSV state,
//! live read-only `Ch` shade colour fades, live battle stone flags
//! (`BtlChr +0xdce` / `+0x606` bit 2), and VFX stone lock (`g_EtChr +0x17` bit 0)
//! into a 32-update ring buffer keyed by `g_ChrArray` slot.

use std::collections::HashMap;
use std::sync::{Arc, Mutex, MutexGuard, OnceLock, PoisonError};

use ffx_host::arena::Arena;
use ffx_host::exec::{Exec, Next, Shared};
use ffx_host::table::{Args, Link, Ret, Table};

/// `graphicEnableHSV(model, on)` (cdecl).
pub const ENABLE_HSV: u32 = 0x0064_0100;
/// `graphicSetHSVParam(model, h, s, v, w)` (cdecl).
pub const SET_HSV_PARAM: u32 = 0x0064_3340;

/// `g_ChrArray`: the first `Ch` record (`ffx-state/src/read.rs`).
const CHR_ARRAY: u32 = 0x023c_44e4;
/// `g_ChrCount`: how many records the array holds.
const CHR_COUNT: u32 = 0x023c_44e0;
const MAX_SLOTS: u32 = 256;
/// A `Ch` record's size and fields (`ffx-chara/src/layout.rs`).
const CHR_SIZE: u32 = 0x880;
const ACTIVE: u32 = 0x002;
const FADE_SHADE_COL_R: u32 = 0x330;
const FADE_SHADE_COL_G: u32 = 0x33c;
const FADE_SHADE_COL_B: u32 = 0x348;
const FADE_SHADE_CUR: u32 = 0x360;
const FADE_SHADE_TGT: u32 = 0x364;
const RENDER_INSTANCE: u32 = 0x830;

/// Battle status (`g_BtlStatus`, nonzero in battle) and battle actor array.
const BTL_STATUS: u32 = 0x0112_a8e0;
const BTL_CHR_TOP: u32 = 0x0113_34d4;
const BTL_ACTORS: u32 = 0x1f;
const BTL_ACTOR_SIZE: u32 = 0xf90;
const BTL_STATUS1: u32 = 0x606;
const BTL_IN_BATTLE: u32 = 0xdc8;
const BTL_STONE: u32 = 0xdce;
const BTL_STATUS2: u32 = 0x616;
/// Actor byte `+0x3b`: the eternal Auto-Life the final battle's script sets
/// (`MsSetEternalRelife`, `0x0078deb0`, re-applies statuses-2 bit `0x200`
/// while it is set). Clearing it is the whole of the Auto-Life option below.
const BTL_ETERNAL_AUTOLIFE: u32 = 0x3b;
/// Party actors are `0x00..=0x13`; monsters start at `0x14`.
const BTL_FIRST_MONSTER: u32 = 0x14;
/// Statuses-2 (`+0x616`) Auto-Life bit.
const BTL_STATUS2_AUTOLIFE: u16 = 0x200;

/// `g_EtChr`: 240 records of 0x20 bytes (`+0` character handle, `+0x17` bit 0 stone).
const ET_CHR: u32 = 0x012a_22c0;
const ET_CHRS: u32 = 240;
const ET_CHR_SIZE: u32 = 0x20;
const ET_CHR_STONE: u32 = 0x17;

/// Entry flag: `graphicEnableHSV(inst, 1)` is active on this slot's render instance.
pub const FLAG_HSV_ENABLED: u16 = 1;
/// Entry flag: the battle actor (`BtlChr`) is petrified (`+0xdce != 0` or `+0x606 & 4 != 0`).
pub const FLAG_STONE_BATTLE: u16 = 2;
/// Entry flag: the VFX table (`g_EtChr +0x17` bit 0) holds the stone lock.
pub const FLAG_STONE_ET: u16 = 4;
/// Entry flag: `hsv_scale.w >= 0.0` (active HSV transform in `PhyreChrLitShader`).
pub const FLAG_HSV_VALID: u16 = 8;
/// Entry flag (lane B326): character shade colour tint (`Ch +0x330/+0x33c/+0x348`,
/// scaled by active `Ch +0x360` fade) differs from neutral `(1, 1, 1)`.
pub const FLAG_TINT_ACTIVE: u16 = 16;

/// The encoding's first four bytes (`AHS2`: 32 bytes per entry with RGB shade tint).
pub const MAGIC: [u8; 4] = *b"AHS2";
/// Byte size of one encoded slot entry in `"AHS2"`.
pub const ENTRY_BYTES: usize = 32;
/// Minimum deviation from 1.0 on any RGB channel before emitting `FLAG_TINT_ACTIVE`.
const TINT_EPSILON: f32 = 1e-4;
/// Upper safety clamp for character shade tint (`Ch_SetShadeCol` caps at 1.3; allow headroom for fade combos).
const TINT_MAX: f32 = 2.0;

/// Maximum tracked render instances before refusing new entries (defensive bound).
const MAX_TRACKED: usize = 256;

/// Game memory, read-only: false when `at` is not mapped for `out`.
type Read<'a> = &'a dyn Fn(u32, &mut [u8]) -> bool;

fn u32_at(read: Read, at: u32) -> Option<u32> {
    let mut b = [0; 4];
    read(at, &mut b).then(|| u32::from_le_bytes(b))
}

fn u16_at(read: Read, at: u32) -> Option<u16> {
    let mut b = [0; 2];
    read(at, &mut b).then(|| u16::from_le_bytes(b))
}

fn f32_at(read: Read, at: u32) -> Option<f32> {
    let mut b = [0; 4];
    read(at, &mut b).then(|| f32::from_le_bytes(b))
}

/// Reads the character's dynamic shade colour (`Ch +0x330/+0x33c/+0x348`, times
/// `Ch +0x360` while `Ch +0x360 != +0x364`, matching `Ch_DrawMain::shade` without
/// the field walkmesh light scalar at `+0x36c`). Returns `(tint_active, rgb)`.
#[allow(clippy::float_cmp)] // exact compare matching Ch_DrawMain::shade (`fucompp`)
fn read_shade_tint(read: Read, chr: u32) -> (bool, [f32; 3]) {
    let (Some(mut r), Some(mut g), Some(mut b)) = (
        f32_at(read, chr.wrapping_add(FADE_SHADE_COL_R)),
        f32_at(read, chr.wrapping_add(FADE_SHADE_COL_G)),
        f32_at(read, chr.wrapping_add(FADE_SHADE_COL_B)),
    ) else {
        return (false, [1.0; 3]);
    };
    if !r.is_finite() || !g.is_finite() || !b.is_finite() {
        return (false, [1.0; 3]);
    }
    if let (Some(sh_cur), Some(sh_tgt)) = (
        f32_at(read, chr.wrapping_add(FADE_SHADE_CUR)),
        f32_at(read, chr.wrapping_add(FADE_SHADE_TGT)),
    ) && sh_cur.is_finite()
        && sh_tgt.is_finite()
        && sh_cur != sh_tgt
    {
        r *= sh_cur;
        g *= sh_cur;
        b *= sh_cur;
    }
    r = r.clamp(0.0, TINT_MAX);
    g = g.clamp(0.0, TINT_MAX);
    b = b.clamp(0.0, TINT_MAX);
    let active = (r - 1.0).abs() > TINT_EPSILON
        || (g - 1.0).abs() > TINT_EPSILON
        || (b - 1.0).abs() > TINT_EPSILON;
    if active {
        (true, [r, g, b])
    } else {
        (false, [1.0; 3])
    }
}

fn u8_at(read: Read, at: u32) -> Option<u8> {
    let mut b = [0; 1];
    read(at, &mut b).then_some(b[0])
}

#[derive(Clone, Copy, Debug, PartialEq)]
pub struct HsvRecord {
    pub enabled: bool,
    pub param: [f32; 4],
}

impl Default for HsvRecord {
    fn default() -> Self {
        Self {
            enabled: false,
            param: [0.0, 0.0, 0.0, -1.0],
        }
    }
}

fn live_map() -> MutexGuard<'static, HashMap<u32, HsvRecord>> {
    static M: OnceLock<Mutex<HashMap<u32, HsvRecord>>> = OnceLock::new();
    M.get_or_init(Mutex::default)
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
}

fn note_enable(map: &mut HashMap<u32, HsvRecord>, instance: u32, enabled: bool) {
    if instance == 0 {
        return;
    }
    if !enabled {
        map.remove(&instance);
        return;
    }
    if let Some(rec) = map.get_mut(&instance) {
        rec.enabled = true;
        return;
    }
    if map.len() < MAX_TRACKED {
        map.insert(
            instance,
            HsvRecord {
                enabled: true,
                param: [0.0, 0.0, 0.0, -1.0],
            },
        );
    }
}

fn note_param(map: &mut HashMap<u32, HsvRecord>, instance: u32, param: [f32; 4]) {
    if instance == 0 || !param.iter().all(|v| v.is_finite()) {
        return;
    }
    if let Some(rec) = map.get_mut(&instance) {
        rec.param = param;
        return;
    }
    // Skip creating a record for reset sentinels (param[3] < 0) on untracked instances.
    if param[3] < 0.0 {
        return;
    }
    if map.len() < MAX_TRACKED {
        map.insert(
            instance,
            HsvRecord {
                enabled: false,
                param,
            },
        );
    }
}

/// Hooks `graphicEnableHSV` and `graphicSetHSVParam` as read-only observers
/// before boot. Both run on whichever thread invokes them (main or render
/// delegation for `graphicResetHSV`) and forward directly to `next.call`.
pub fn register(table: &mut Table) {
    assert!(table.chain(ENABLE_HSV, Link::Rust(on_enable_hsv)));
    assert!(table.chain(SET_HSV_PARAM, Link::Rust(on_set_hsv_param)));
}

fn on_enable_hsv(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let instance = args.stack.first().copied().unwrap_or(0);
    let on = args.stack.get(1).copied().unwrap_or(0) != 0;
    if instance != 0 {
        note_enable(&mut live_map(), instance, on);
    }
    next.call(e, args)
}

fn on_set_hsv_param(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let instance = args.stack.first().copied().unwrap_or(0);
    if instance != 0 && args.stack.len() >= 5 {
        let param = [
            f32::from_bits(args.stack[1]),
            f32::from_bits(args.stack[2]),
            f32::from_bits(args.stack[3]),
            f32::from_bits(args.stack[4]),
        ];
        note_param(&mut live_map(), instance, param);
    }
    next.call(e, args)
}

fn slot_of(base: u32, count: u32, chr: u32) -> Option<usize> {
    if chr < base {
        return None;
    }
    let delta = chr - base;
    if !delta.is_multiple_of(CHR_SIZE) {
        return None;
    }
    let slot = delta / CHR_SIZE;
    (slot < count).then_some(slot as usize)
}

/// Combines observed HSV state, live `Ch` shade colour tints, and live battle/VFX
/// stone flags for active `g_ChrArray` slots, prunes stale render instances from
/// `hsv`, and encodes non-empty slots into `out` (cleared first): [`MAGIC`],
/// `update`, `count` (`u32` LE), then 32 bytes per slot (`u16 slot`, `u16 flags`,
/// 4 × `f32` HSV, 3 × `f32` tint RGB).
#[allow(clippy::too_many_lines)]
pub fn encode_into(
    read: Read,
    update: u32,
    hsv: &mut HashMap<u32, HsvRecord>,
    out: &mut Vec<u8>,
) -> bool {
    out.clear();
    let (Some(base), Some(raw_count)) = (u32_at(read, CHR_ARRAY), u32_at(read, CHR_COUNT)) else {
        hsv.clear();
        return false;
    };
    let count = raw_count.min(MAX_SLOTS);
    if base == 0 || count == 0 {
        hsv.clear();
        return false;
    }

    let n = count as usize;
    let mut slot_flags = [0u16; MAX_SLOTS as usize];
    let mut slot_tint = [[1.0f32; 3]; MAX_SLOTS as usize];
    let mut active_inst = [0u32; MAX_SLOTS as usize];

    for slot_idx in 0..n {
        #[allow(clippy::cast_possible_truncation)] // slot_idx < MAX_SLOTS <= u32::MAX
        let at = base.wrapping_add((slot_idx as u32) * CHR_SIZE);
        if u8_at(read, at.wrapping_add(ACTIVE)).unwrap_or(0) == 0 {
            continue;
        }
        active_inst[slot_idx] = u32_at(read, at.wrapping_add(RENDER_INSTANCE)).unwrap_or(0);
        let (tinted, rgb) = read_shade_tint(read, at);
        if tinted {
            slot_flags[slot_idx] |= FLAG_TINT_ACTIVE;
            slot_tint[slot_idx] = rgb;
        }
    }

    // Prune tracked render instances that no active character currently owns.
    if !hsv.is_empty() {
        hsv.retain(|&inst, _| active_inst[..n].contains(&inst));
    }

    // Battle stone status (`BtlChr +0xdce` / `+0x606` bit 2), only while a battle runs.
    let in_battle = u8_at(read, BTL_STATUS).unwrap_or(0) != 0;
    if in_battle
        && let Some(top) = u32_at(read, BTL_CHR_TOP)
        && top != 0
    {
        for i in 0..BTL_ACTORS {
            let a = top.wrapping_add(i * BTL_ACTOR_SIZE);
            if u8_at(read, a.wrapping_add(BTL_IN_BATTLE)).unwrap_or(0) == 0 {
                continue;
            }
            let stone_byte = u8_at(read, a.wrapping_add(BTL_STONE)).unwrap_or(0) != 0;
            let stone_bit = (u16_at(read, a.wrapping_add(BTL_STATUS1)).unwrap_or(0) & 4) != 0;
            if !stone_byte && !stone_bit {
                continue;
            }
            if let Some(chr) = u32_at(read, a)
                && let Some(slot) = slot_of(base, count, chr)
            {
                slot_flags[slot] |= FLAG_STONE_BATTLE;
            }
        }
    }

    // VFX stone lock (`g_EtChr +0x17` bit 0), only while a battle runs.
    if in_battle {
        for k in 0..ET_CHRS {
            let rec = ET_CHR.wrapping_add(k * ET_CHR_SIZE);
            let Some(chr) = u32_at(read, rec) else {
                break;
            };
            if chr == 0 {
                continue;
            }
            if (u8_at(read, rec.wrapping_add(ET_CHR_STONE)).unwrap_or(0) & 1) != 0
                && let Some(slot) = slot_of(base, count, chr)
            {
                slot_flags[slot] |= FLAG_STONE_ET;
            }
        }
    }

    let mut kept = 0u32;
    for slot in 0..n {
        let inst = active_inst[slot];
        let rec = if inst != 0 {
            hsv.get(&inst).copied()
        } else {
            None
        };
        let mut flags = slot_flags[slot];
        let param = if let Some(r) = rec {
            if r.enabled {
                flags |= FLAG_HSV_ENABLED;
                if r.param[3] >= 0.0 {
                    flags |= FLAG_HSV_VALID;
                }
            }
            r.param
        } else {
            [0.0, 0.0, 0.0, -1.0]
        };
        if flags == 0 {
            continue;
        }
        if kept == 0 {
            out.extend_from_slice(&MAGIC);
            out.extend_from_slice(&update.to_le_bytes());
            out.extend_from_slice(&0u32.to_le_bytes());
        }
        #[allow(clippy::cast_possible_truncation)] // slot < MAX_SLOTS <= u16::MAX
        out.extend_from_slice(&(slot as u16).to_le_bytes());
        out.extend_from_slice(&flags.to_le_bytes());
        for f in param {
            out.extend_from_slice(&f.to_le_bytes());
        }
        for c in slot_tint[slot] {
            out.extend_from_slice(&c.to_le_bytes());
        }
        kept += 1;
    }

    if kept == 0 {
        return false;
    }
    debug_assert_eq!(out.len(), 12 + (kept as usize) * ENTRY_BYTES);
    out[8..12].copy_from_slice(&kept.to_le_bytes());
    true
}

/// How many updates' records are kept (32 so ×8/×16 speed interpolation always finds
/// `view.Previous.Update` even if a render frame skips multiple game updates).
const KEPT: usize = 32;

#[derive(Default)]
struct Slot {
    update: u32,
    filled: bool,
    bytes: Vec<u8>,
}

#[derive(Default)]
struct Kept {
    slots: [Slot; KEPT],
    next: usize,
    last: Option<u32>,
}

impl Kept {
    fn record(&mut self, read: Read, update: u32, hsv: &mut HashMap<u32, HsvRecord>) {
        if self.last.is_some_and(|l| update < l) {
            for s in &mut self.slots {
                s.filled = false;
                s.bytes.clear();
            }
            hsv.clear();
        }
        self.last = Some(update);
        let slot = &mut self.slots[self.next];
        self.next = (self.next + 1) % KEPT;
        slot.update = update;
        slot.filled = true;
        encode_into(read, update, hsv, &mut slot.bytes);
    }

    fn copy_into(&self, update: Option<u32>, out: &mut Vec<u8>) -> bool {
        out.clear();
        let filled = || self.slots.iter().filter(|s| s.filled);
        let pick = match update {
            Some(u) => filled()
                .filter(|s| s.update <= u)
                .max_by_key(|s| s.update)
                .or_else(|| filled().min_by_key(|s| s.update)),
            None => filled().max_by_key(|s| s.update),
        };
        let Some(slot) = pick else { return false };
        out.extend_from_slice(&slot.bytes);
        true
    }
}

fn kept() -> MutexGuard<'static, Kept> {
    static K: OnceLock<Mutex<Kept>> = OnceLock::new();
    K.get_or_init(Mutex::default)
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
}

/// Copies the actor HSV and stone state as of `update` (the snapshot drawn;
/// `None`: the newest) into `out`. Empty when no character had HSV or stone
/// state on that update.
pub fn copy_into(update: Option<u32>, out: &mut Vec<u8>) {
    kept().copy_into(update, out);
}

fn reader(arena: &Arena) -> impl Fn(u32, &mut [u8]) -> bool + '_ {
    move |at, out| {
        if !arena.is_mapped(at, out.len()) {
            return false;
        }
        arena.read_bytes(at, out);
        true
    }
}

/// Registers the update-boundary observer before `snapshots::observe` so every
/// decoded snapshot sees its matching actor HSV / tint / stone state.
pub fn observe(shared: &Arc<Shared>) {
    let weak = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        let mut hsv = live_map();
        kept().record(&reader(&arena), snap.update, &mut hsv);
    }));
}

/// True when the status-tint live self-check (`--selftest-status-tint`) is running.
pub fn status_tint_check_running(args: impl IntoIterator<Item = impl AsRef<std::ffi::OsStr>>) -> bool {
    args.into_iter().any(|a| {
        let s = a.as_ref().to_string_lossy();
        s == "--selftest-status-tint" || s.starts_with("--selftest-status-tint=")
    })
}

/// `op_et_astatus_effect_off(chr)` (`0x007f_b000`) and `MsStatusEffectCheck(actor)` (`0x0079_eff0`).
const OP_ET_ASTATUS_OFF: u32 = 0x007f_b000;
const MS_STATUS_EFFECT_CHECK: u32 = 0x0079_eff0;

/// Development self-test only (lane B326): sets battle actor `actor_index`'s
/// status flags (`+0x606`, `+0xdce`, `+0x616`) on the game main thread and calls
/// `op_et_astatus_effect_off` + `MsStatusEffectCheck` so the game's own status
/// colour/VFX programs run. Fail-closed unless both `dev_allowed` (latched at
/// start by dev builds) and `--selftest-status-tint` are active.
pub fn set_battle_status_for_self_check(
    exec: &mut Exec,
    dev_allowed: bool,
    check_running: bool,
    actor_index: u32,
    status1: u16,
    stone: u8,
    status2: u16,
) -> Result<String, String> {
    if !dev_allowed || !check_running {
        return Err("status set refused: development status-tint self-check only".into());
    }
    if actor_index >= BTL_ACTORS {
        return Err(format!("status set: actor {actor_index} out of range"));
    }
    let (actor, chr) = {
        let arena = exec.arena();
        let read = reader(arena);
        if u8_at(&read, BTL_STATUS).unwrap_or(0) == 0 {
            return Err("status set: not in battle".into());
        }
        let Some(top) = u32_at(&read, BTL_CHR_TOP).filter(|&p| p != 0) else {
            return Err("status set: no battle actors".into());
        };
        let actor = top.wrapping_add(actor_index * BTL_ACTOR_SIZE);
        if !arena.is_mapped(actor, BTL_ACTOR_SIZE as usize) {
            return Err(format!("status set: actor {actor_index} record not mapped"));
        }
        if u8_at(&read, actor.wrapping_add(BTL_IN_BATTLE)).unwrap_or(0) == 0 {
            return Err(format!("status set: actor {actor_index} not in battle"));
        }
        let Some(chr) = u32_at(&read, actor).filter(|&p| p != 0) else {
            return Err(format!("status set: actor {actor_index} has no character handle"));
        };
        (actor, chr)
    };
    let arena = exec.arena();
    arena.write_bytes(actor.wrapping_add(BTL_STATUS1), &0u16.to_le_bytes());
    arena.write_bytes(actor.wrapping_add(0x608), &[0u8; 13]);
    arena.write_bytes(actor.wrapping_add(0x616), &0u16.to_le_bytes());
    arena.write_bytes(actor.wrapping_add(BTL_STONE), &[0u8]);
    arena.write_bytes(actor.wrapping_add(0x6fc), &0xffff_ffffu32.to_le_bytes());
    let call_args = |w: u32| Args {
        ecx: 0,
        edx: 0,
        stack: vec![w],
        slots: 0,
    };
    let _ = exec.call(OP_ET_ASTATUS_OFF, ffx_host::table::Conv::Cdecl, &call_args(chr));
    let _ = exec.call(
        MS_STATUS_EFFECT_CHECK,
        ffx_host::table::Conv::Cdecl,
        &call_args(actor_index),
    );
    let arena = exec.arena();
    arena.write_bytes(actor.wrapping_add(BTL_STATUS1), &status1.to_le_bytes());
    arena.write_bytes(actor.wrapping_add(BTL_STONE), &[stone]);
    arena.write_bytes(actor.wrapping_add(0x616), &status2.to_le_bytes());
    let _ = exec.call(
        MS_STATUS_EFFECT_CHECK,
        ffx_host::table::Conv::Cdecl,
        &call_args(actor_index),
    );
    Ok(format!(
        "status set actor={actor_index} s1={status1:#06x} stone={stone} s2={status2:#06x}"
    ))
}

/// Clears one battle actor record's eternal Auto-Life in `actor` (a
/// `BTL_ACTOR_SIZE` slice): the `+0x3b` byte and, only while that byte was
/// set, the statuses-2 Auto-Life bit `0x200`. An actor whose Auto-Life came
/// from the spell, gear or an auto-ability (`+0x3b` clear) keeps its bit:
/// only the script's eternal grant is removed. Returns whether the eternal
/// grant was there to clear.
pub fn clear_eternal_autolife_in(actor: &mut [u8]) -> bool {
    let Some(mark) = actor.get_mut(BTL_ETERNAL_AUTOLIFE as usize) else {
        return false;
    };
    if *mark == 0 {
        return false;
    }
    *mark = 0;
    let at = BTL_STATUS2 as usize;
    if let Some(bytes) = actor.get_mut(at..at + 2) {
        let status2 = u16::from_le_bytes(bytes.try_into().expect("two status bytes"));
        let cleared = (status2 & !BTL_STATUS2_AUTOLIFE).to_le_bytes();
        bytes.copy_from_slice(&cleared);
    }
    true
}

/// Lane B580 (endgame-battle-ui): clears the party's eternal Auto-Life on the
/// game main thread (the Auto-Life option for the final battle). Refused
/// outside a battle. Only allies `0x00..=0x13` are touched: Yu Yevon's own
/// auto-revive and the pagodas' Auto-Life on it belong to the battle script
/// and stay. Returns how many actors held the eternal grant.
pub fn clear_party_eternal_autolife(exec: &mut Exec) -> Result<usize, String> {
    let arena = exec.arena();
    let read = reader(arena);
    if u8_at(&read, BTL_STATUS).unwrap_or(0) == 0 {
        return Err("clear eternal Auto-Life: not in battle".into());
    }
    let Some(top) = u32_at(&read, BTL_CHR_TOP).filter(|&p| p != 0) else {
        return Err("clear eternal Auto-Life: no battle actors".into());
    };
    let mut cleared = 0;
    for index in 0..BTL_FIRST_MONSTER {
        let actor = top.wrapping_add(index * BTL_ACTOR_SIZE);
        if !arena.is_mapped(actor, BTL_ACTOR_SIZE as usize) {
            continue;
        }
        // The mod asks on every update while the option is on, and after the first
        // clear no actor holds the grant: read the one-byte mark first and copy a
        // record only where there is something to clear, so an ask that changes
        // nothing allocates nothing.
        if u8_at(&read, actor.wrapping_add(BTL_ETERNAL_AUTOLIFE)).unwrap_or(0) == 0 {
            continue;
        }
        let mut record = vec![0u8; BTL_ACTOR_SIZE as usize];
        arena.read_bytes(actor, &mut record);
        if !clear_eternal_autolife_in(&mut record) {
            continue;
        }
        arena.write_bytes(actor.wrapping_add(BTL_ETERNAL_AUTOLIFE), &[0]);
        arena.write_bytes(
            actor.wrapping_add(BTL_STATUS2),
            &record[BTL_STATUS2 as usize..BTL_STATUS2 as usize + 2],
        );
        cleared += 1;
    }
    Ok(cleared)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[derive(Default)]
    struct Fake(HashMap<u32, u8>);

    impl Fake {
        fn put(&mut self, at: u32, bytes: &[u8]) {
            for (i, b) in (0u32..).zip(bytes) {
                self.0.insert(at + i, *b);
            }
        }
        fn u32(&mut self, at: u32, v: u32) {
            self.put(at, &v.to_le_bytes());
        }
        fn u16(&mut self, at: u32, v: u16) {
            self.put(at, &v.to_le_bytes());
        }
        fn f32(&mut self, at: u32, v: f32) {
            self.put(at, &v.to_le_bytes());
        }
        fn read(&self, at: u32, out: &mut [u8]) -> bool {
            for (i, b) in (0u32..).zip(out.iter_mut()) {
                match self.0.get(&at.wrapping_add(i)) {
                    Some(v) => *b = *v,
                    None => return false,
                }
            }
            true
        }
    }

    const BASE: u32 = 0x1000_0000;
    const BTL_TOP: u32 = 0x2000_0000;

    fn game(slots: u32, in_battle: bool) -> Fake {
        let mut m = Fake::default();
        m.u32(CHR_ARRAY, BASE);
        m.u32(CHR_COUNT, slots);
        for s in 0..slots {
            m.put(BASE + s * CHR_SIZE + ACTIVE, &[0]);
        }
        m.put(BTL_STATUS, &[u8::from(in_battle)]);
        m.u32(BTL_CHR_TOP, BTL_TOP);
        for i in 0..BTL_ACTORS {
            m.put(BTL_TOP + i * BTL_ACTOR_SIZE + BTL_IN_BATTLE, &[0]);
        }
        // First ET_CHR record is zero so scan stops cleanly when unmapped beyond
        for k in 0..4 {
            m.u32(ET_CHR + k * ET_CHR_SIZE, 0);
            m.put(ET_CHR + k * ET_CHR_SIZE + ET_CHR_STONE, &[0]);
        }
        m
    }

    fn character(m: &mut Fake, slot: u32, instance: u32) -> u32 {
        let at = BASE + slot * CHR_SIZE;
        m.put(at + ACTIVE, &[1]);
        m.u32(at + RENDER_INSTANCE, instance);
        m.f32(at + FADE_SHADE_COL_R, 1.0);
        m.f32(at + FADE_SHADE_COL_G, 1.0);
        m.f32(at + FADE_SHADE_COL_B, 1.0);
        m.f32(at + FADE_SHADE_CUR, 1.0);
        m.f32(at + FADE_SHADE_TGT, 1.0);
        at
    }

    #[test]
    fn hooks_chain_onto_ported_entries() {
        let mut table = ffx_host::ports::table();
        for addr in [ENABLE_HSV, SET_HSV_PARAM] {
            assert!(table.get(addr).is_some(), "{addr:#x} is in ffx-host's table");
        }
        register(&mut table);
        for addr in [ENABLE_HSV, SET_HSV_PARAM] {
            let entry = table.get(addr).expect("still registered");
            assert!(
                matches!(entry.port, ffx_host::table::Port::Chain(_)),
                "{addr:#x} chained"
            );
        }
    }

    #[test]
    fn encodes_hsv_and_stone_and_prunes_stale_instances() {
        let mut m = game(8, true);
        let chr3 = character(&mut m, 3, 0xaaaa_0003);
        let chr4 = character(&mut m, 4, 0xaaaa_0004);
        // Battler 2 -> chr3 petrified via +0xdce
        let b2 = BTL_TOP + 2 * BTL_ACTOR_SIZE;
        m.u32(b2, chr3);
        m.put(b2 + BTL_IN_BATTLE, &[1]);
        m.put(b2 + BTL_STONE, &[1]);
        m.u16(b2 + BTL_STATUS1, 4);
        // g_EtChr[0] -> chr3 has stone lock
        m.u32(ET_CHR, chr3);
        m.put(ET_CHR + ET_CHR_STONE, &[1]);
        // chr4 has HSV enabled only (e.g. non-stone HSV tint), no stone flag
        let _ = chr4;

        let mut hsv = HashMap::new();
        note_enable(&mut hsv, 0xaaaa_0003, true);
        note_param(&mut hsv, 0xaaaa_0003, [0.0, -256.0, -16.0, 256.0]);
        note_enable(&mut hsv, 0xaaaa_0004, true);
        note_param(&mut hsv, 0xaaaa_0004, [120.0, 40.0, 0.0, 128.0]);
        note_enable(&mut hsv, 0xdead_beef, true); // stale instance, must be pruned

        let mut out = Vec::new();
        assert!(encode_into(&|a, b| m.read(a, b), 42, &mut hsv, &mut out));
        assert!(!hsv.contains_key(&0xdead_beef), "stale instance pruned");
        assert_eq!(&out[0..4], &MAGIC);
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 42);
        assert_eq!(u32::from_le_bytes(out[8..12].try_into().unwrap()), 2);
        assert_eq!(out.len(), 12 + 2 * ENTRY_BYTES);

        // Slot 3: all 4 HSV/stone flags + neutral tint (1,1,1)
        assert_eq!(u16::from_le_bytes(out[12..14].try_into().unwrap()), 3);
        assert_eq!(
            u16::from_le_bytes(out[14..16].try_into().unwrap()),
            FLAG_HSV_ENABLED | FLAG_STONE_BATTLE | FLAG_STONE_ET | FLAG_HSV_VALID
        );
        assert_eq!(f32::from_le_bytes(out[20..24].try_into().unwrap()), -256.0);
        assert_eq!(f32::from_le_bytes(out[24..28].try_into().unwrap()), -16.0);
        assert_eq!(f32::from_le_bytes(out[28..32].try_into().unwrap()), 256.0);
        assert_eq!(f32::from_le_bytes(out[32..36].try_into().unwrap()), 1.0);

        // Slot 4: HSV only
        let s4 = 12 + ENTRY_BYTES;
        assert_eq!(u16::from_le_bytes(out[s4..s4 + 2].try_into().unwrap()), 4);
        assert_eq!(
            u16::from_le_bytes(out[s4 + 2..s4 + 4].try_into().unwrap()),
            FLAG_HSV_ENABLED | FLAG_HSV_VALID
        );
    }

    #[test]
    fn encodes_zombie_berserk_curse_shade_tints_and_active_shade_fade() {
        let mut m = game(6, true);
        let zombie = character(&mut m, 0, 0x1000);
        m.f32(zombie + FADE_SHADE_COL_R, 0.5625);
        m.f32(zombie + FADE_SHADE_COL_G, 1.0);
        m.f32(zombie + FADE_SHADE_COL_B, 0.5625);

        let berserk = character(&mut m, 1, 0x1001);
        m.f32(berserk + FADE_SHADE_COL_R, 1.0);
        m.f32(berserk + FADE_SHADE_COL_G, 0.5625);
        m.f32(berserk + FADE_SHADE_COL_B, 0.5625);

        let curse = character(&mut m, 2, 0x1002);
        m.f32(curse + FADE_SHADE_COL_R, 0.125);
        m.f32(curse + FADE_SHADE_COL_G, 0.125);
        m.f32(curse + FADE_SHADE_COL_B, 0.125);

        // Slot 3: neutral (1,1,1) with steady shade cur==tgt==0.5 (Ch_DrawMain ignores cur==tgt!)
        let steady = character(&mut m, 3, 0x1003);
        m.f32(steady + FADE_SHADE_CUR, 0.5);
        m.f32(steady + FADE_SHADE_TGT, 0.5);

        // Slot 4: neutral col but actively fading shade cur!=tgt (0.5 -> 1.0)
        let fading = character(&mut m, 4, 0x1004);
        m.f32(fading + FADE_SHADE_CUR, 0.5);
        m.f32(fading + FADE_SHADE_TGT, 1.0);

        let mut hsv = HashMap::new();
        let mut out = Vec::new();
        assert!(encode_into(&|a, b| m.read(a, b), 77, &mut hsv, &mut out));
        assert_eq!(u32::from_le_bytes(out[8..12].try_into().unwrap()), 4);
        assert_eq!(out.len(), 12 + 4 * ENTRY_BYTES);

        let entry = |idx: usize| {
            let at = 12 + idx * ENTRY_BYTES;
            let slot = u16::from_le_bytes(out[at..at + 2].try_into().unwrap());
            let flags = u16::from_le_bytes(out[at + 2..at + 4].try_into().unwrap());
            let r = f32::from_le_bytes(out[at + 20..at + 24].try_into().unwrap());
            let g = f32::from_le_bytes(out[at + 24..at + 28].try_into().unwrap());
            let b = f32::from_le_bytes(out[at + 28..at + 32].try_into().unwrap());
            (slot, flags, [r, g, b])
        };

        assert_eq!(entry(0), (0, FLAG_TINT_ACTIVE, [0.5625, 1.0, 0.5625]));
        assert_eq!(entry(1), (1, FLAG_TINT_ACTIVE, [1.0, 0.5625, 0.5625]));
        assert_eq!(entry(2), (2, FLAG_TINT_ACTIVE, [0.125, 0.125, 0.125]));
        // Slot 3 omitted (neutral), Slot 4 emitted with active shade fade 0.5
        assert_eq!(entry(3), (4, FLAG_TINT_ACTIVE, [0.5, 0.5, 0.5]));
    }

    #[test]
    fn disabling_hsv_and_clearing_stone_emits_empty() {
        let mut m = game(4, true);
        let chr1 = character(&mut m, 1, 0xbbbb_0001);
        let b1 = BTL_TOP + BTL_ACTOR_SIZE;
        m.u32(b1, chr1);
        m.put(b1 + BTL_IN_BATTLE, &[1]);
        m.put(b1 + BTL_STONE, &[0]);
        m.u16(b1 + BTL_STATUS1, 0);

        let mut hsv = HashMap::new();
        note_enable(&mut hsv, 0xbbbb_0001, true);
        note_param(&mut hsv, 0xbbbb_0001, [0.0, -256.0, 0.0, 256.0]);
        note_enable(&mut hsv, 0xbbbb_0001, false);
        assert!(hsv.is_empty(), "disabling HSV removes map entry");
        note_param(&mut hsv, 0xbbbb_0002, [0.0, 0.0, 0.0, -1.0]);
        assert!(hsv.is_empty(), "reset sentinel on untracked instance is not inserted");

        let mut out = Vec::new();
        assert!(!encode_into(&|a, b| m.read(a, b), 50, &mut hsv, &mut out));
        assert!(out.is_empty());
    }

    #[test]
    fn battle_stone_ignored_outside_battle() {
        let mut m = game(4, false);
        let chr1 = character(&mut m, 1, 0xcccc_0001);
        let b1 = BTL_TOP + BTL_ACTOR_SIZE;
        m.u32(b1, chr1);
        m.put(b1 + BTL_IN_BATTLE, &[1]);
        m.put(b1 + BTL_STONE, &[1]);
        m.u16(b1 + BTL_STATUS1, 4);
        m.u32(ET_CHR, chr1);
        m.put(ET_CHR + ET_CHR_STONE, &[1]);

        let mut hsv = HashMap::new();
        let mut out = Vec::new();
        assert!(!encode_into(&|a, b| m.read(a, b), 60, &mut hsv, &mut out));
        assert!(out.is_empty());
    }

    #[test]
    fn ring_buffer_keeps_thirty_two_updates_for_fast_speed_interpolation() {
        let mut m = game(2, true);
        let chr0 = character(&mut m, 0, 0x2000);
        let mut hsv = HashMap::new();
        let mut ring = Kept::default();
        for u in 10u32..42u32 {
            let v = 1.0 - (u - 10) as f32 * 0.01;
            m.f32(chr0 + FADE_SHADE_COL_R, v);
            ring.record(&|a, b| m.read(a, b), u, &mut hsv);
        }
        let mut buf = Vec::new();
        assert!(ring.copy_into(Some(11), &mut buf));
        assert_eq!(u32::from_le_bytes(buf[4..8].try_into().unwrap()), 11);
        let r11 = f32::from_le_bytes(buf[32..36].try_into().unwrap());
        assert!((r11 - 0.99).abs() < 1e-5, "got {r11}");
    }

    #[test]
    fn non_finite_and_out_of_range_shade_tints_are_clamped_safely() {
        let mut m = game(3, true);
        let nan_chr = character(&mut m, 0, 0x3000);
        m.f32(nan_chr + FADE_SHADE_COL_R, f32::NAN);

        let hi_chr = character(&mut m, 1, 0x3001);
        m.f32(hi_chr + FADE_SHADE_COL_R, 5.0);
        m.f32(hi_chr + FADE_SHADE_COL_G, -2.0);
        m.f32(hi_chr + FADE_SHADE_COL_B, 1.0);

        let mut hsv = HashMap::new();
        let mut out = Vec::new();
        assert!(encode_into(&|a, b| m.read(a, b), 99, &mut hsv, &mut out));
        assert_eq!(u32::from_le_bytes(out[8..12].try_into().unwrap()), 1);
        assert_eq!(u16::from_le_bytes(out[12..14].try_into().unwrap()), 1);
        assert_eq!(f32::from_le_bytes(out[32..36].try_into().unwrap()), 2.0);
        assert_eq!(f32::from_le_bytes(out[36..40].try_into().unwrap()), 0.0);
        assert_eq!(f32::from_le_bytes(out[40..44].try_into().unwrap()), 1.0);
    }

    #[test]
    fn clear_eternal_autolife_removes_only_the_scripts_grant() {
        // The final battle's grant: +0x3b set, statuses-2 Auto-Life bit set
        // beside other bits (0x100 blown away stays).
        let mut actor = vec![0u8; BTL_ACTOR_SIZE as usize];
        actor[BTL_ETERNAL_AUTOLIFE as usize] = 1;
        actor[BTL_STATUS2 as usize..BTL_STATUS2 as usize + 2]
            .copy_from_slice(&(BTL_STATUS2_AUTOLIFE | 0x100).to_le_bytes());
        assert!(clear_eternal_autolife_in(&mut actor));
        assert_eq!(actor[BTL_ETERNAL_AUTOLIFE as usize], 0);
        assert_eq!(
            u16::from_le_bytes(
                actor[BTL_STATUS2 as usize..BTL_STATUS2 as usize + 2]
                    .try_into()
                    .unwrap()
            ),
            0x100
        );
        // Clearing again is a no-op (the mod asks every update).
        assert!(!clear_eternal_autolife_in(&mut actor));

        // Auto-Life from the spell or gear (+0x3b clear) keeps its bit.
        let mut spell = vec![0u8; BTL_ACTOR_SIZE as usize];
        spell[BTL_STATUS2 as usize..BTL_STATUS2 as usize + 2]
            .copy_from_slice(&BTL_STATUS2_AUTOLIFE.to_le_bytes());
        assert!(!clear_eternal_autolife_in(&mut spell));
        assert_eq!(
            u16::from_le_bytes(
                spell[BTL_STATUS2 as usize..BTL_STATUS2 as usize + 2]
                    .try_into()
                    .unwrap()
            ),
            BTL_STATUS2_AUTOLIFE
        );

        // Too short for the mark: nothing to clear, no panic.
        assert!(!clear_eternal_autolife_in(&mut [0u8; 8]));
    }

    #[test]
    fn status_tint_self_check_flag_detects_exact_and_parameterized() {
        assert!(!status_tint_check_running(["ffxu", "--devsave=7"]));
        assert!(status_tint_check_running(["ffxu", "--selftest-status-tint"]));
        assert!(status_tint_check_running(["ffxu", "--selftest-status-tint=all"]));
    }
}
