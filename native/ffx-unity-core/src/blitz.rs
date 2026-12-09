// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B154, blitz-ui).

//! Read-only reader for a blitzball match: the score, the clock, the holder, the
//! decision bytes and where every swimmer and the ball are.
//!
//! A match is one Atel event script (`bltz0000`, room 62; `bltz0002` for later
//! matches) run by the field's script VM. There is no blitzball engine: the state
//! is the script's variables. Most of them are in storage 6 of the event's script
//! block (`ctrl work 0 + 0x48`, the block `g_AtelEventEbpAddr64` `0x013270f8`
//! points into); the score is in the save (storage 0). `AtelEventSetUp`
//! (`0x00872ef0`) sets `g_AtelEventBltzFlag` (`0x01327100`) for `bltz*` events.
//!
//! Variables are found the way the VM finds them (`AtelGetRealVarAdrs`): through
//! the block's variable table (worker 0's header `+0x14`), each 8-byte
//! descriptor giving the type, the storage and the offset. Numbers are
//! `bltz0000`'s; `bltz0002` has the same table without `v40` and `v106`
//! (ff33 `notes/mp-blitz/l4-results.md`), so its numbers are shifted.
//!
//! The Luca tutorial (`bltz0005`, room 355 `lchb08`) is a smaller script with its own table: the
//! holder is `v69`, the worker of slot 0 is `v80`, six swimmers (workers 2-7, slot 5 the keeper)
//! and the ball is worker 8 (`ChrAttach(v69 + v80, 14)`); it keeps no score, clock or menu.
//!
//! Workers 2.. are the swimmers by slot (`v175` = worker of slot 0; slots 0-7
//! the player's team, 8-15 the opponents), worker 18 the ball. Positions are the
//! workers' position blocks (`AtelGetPosWorkAdrs`: `+0x558`, `+0x284` for types
//! 5 and 6, none for type 4).
//!
//! Runs as an update-boundary observer on the game's thread. While no match runs
//! it reads one byte and allocates nothing. Never writes to guest memory.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_host::arena::Arena;
use ffx_host::exec::Shared;
use ffx_script::vm::{Classes, block, ctrl, header, is_small, var, worker, worker_offset};

use crate::battle::Source;

/// `g_AtelEventBltzFlag` (`u8`): 1 while a `bltz*` event is loaded.
pub const BLTZ_FLAG: u32 = 0x0132_7100;
/// The ctrl works (`ffx_script::vm::bridge::CTRL_WORKS`); 0 runs the field's event.
const CTRL_WORKS: u32 = 0x0132_5ba0;
/// `g_EventName`: the running event's name (NUL-terminated ASCII, e.g. `bl/bltz0000`).
const EVENT_NAME: u32 = 0x023c_bc60;
const EVENT_NAME_BYTES: usize = 32;
/// Upper bound on a variable number (both match scripts have about 607).
const MAX_VARS: u32 = 2048;

/// Wire format constants (`native/include/ffx_unity_blitz.h`).
pub const MAGIC: [u8; 4] = *b"FXBZ";
pub const VERSION: u16 = 1;
pub const BYTES: usize = 384;
pub const SLOTS: usize = 16;
pub const STATS: usize = 4;

/// Header flags (`ffx_unity_blitz.h`).
pub const FLAG_ACTIVE: u16 = 0x01;
pub const FLAG_MENU: u16 = 0x02;
pub const FLAG_HALF_END: u16 = 0x04;
pub const FLAG_LATER_MATCH: u16 = 0x08;
pub const FLAG_BALL: u16 = 0x10;
pub const FLAG_TUTORIAL: u16 = 0x20;

/// The match variables, by `bltz0000` number (findings §1.1, l4-results).
mod v {
    pub const SCORE_A: u32 = 11;
    pub const SCORE_B: u32 = 12;
    pub const CLOCK: u32 = 52;
    pub const HALF_LENGTH: u32 = 53;
    /// Per-slot arrays the Action Commands window reads (`{12:30}`); which is HP is checked live.
    pub const STATS: [u32; super::STATS] = [59, 61, 63, 69];
    pub const AIM_X: u32 = 125;
    pub const AIM_Y: u32 = 126;
    pub const KEEPER: u32 = 135;
    pub const HOLDER: u32 = 166;
    pub const SLOT_BASE: u32 = 175;
    pub const MET: u32 = 191;
    pub const MENU: u32 = 203;
    pub const HALF_END: u32 = 214;
    pub const MOVEMENT: u32 = 215;
    pub const BREAKTHROUGH: u32 = 257;
    pub const ACTION: u32 = 258;
    pub const PASS_TO: u32 = 259;
}

/// Which match script runs.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Layout {
    /// `bltz0000`: the story match and exhibitions.
    First,
    /// `bltz0002`: the later matches (`v40` and `v106` removed).
    Later,
    /// `bltz0005`: the Luca tutorial (its own table: only the holder and the slot base).
    Tutorial,
}

impl Layout {
    /// `bltz0000`'s variable `n` in this script, `None` where it has none.
    #[must_use]
    pub fn number(self, n: u32) -> Option<u32> {
        match self {
            Layout::First => Some(n),
            Layout::Later => match n {
                40 | 106 => None,
                n if n > 106 => Some(n - 2),
                n if n > 40 => Some(n - 1),
                n => Some(n),
            },
            Layout::Tutorial => match n {
                v::HOLDER => Some(69),
                v::SLOT_BASE => Some(80),
                _ => None,
            },
        }
    }

    /// How many slots the script has swimmers in.
    #[must_use]
    pub fn slots(self) -> usize {
        match self {
            Layout::Tutorial => 6,
            _ => SLOTS,
        }
    }

    /// The ball's worker.
    #[must_use]
    pub fn ball_worker(self) -> u32 {
        match self {
            Layout::Tutorial => 8,
            _ => 18,
        }
    }

    /// The layout of the event named `name` (`bl/bltz0000`), `None` for any other event.
    #[must_use]
    pub fn of_event(name: &[u8]) -> Option<Layout> {
        let end = name.iter().position(|&b| b == 0).unwrap_or(name.len());
        let name = &name[..end];
        let base = name.rsplit(|&b| b == b'/').next().unwrap_or(name);
        match base {
            b"bltz0000" => Some(Layout::First),
            b"bltz0002" => Some(Layout::Later),
            b"bltz0005" => Some(Layout::Tutorial),
            _ => None,
        }
    }
}

/// Read-only snapshot of a blitzball match (fixed size, zero allocation).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct BlitzState {
    pub update: u32,
    pub flags: u16,
    /// The ball holder's slot (0-7 the player's team, 8-15 the opponents), `0xff` unknown.
    pub holder: u8,
    pub slot_base: u8,
    pub score_a: u8,
    pub score_b: u8,
    /// 0 Auto, 1 Manual A, 2 Manual B.
    pub movement: u8,
    pub met: u8,
    /// Ticks (600 a displayed minute).
    pub clock: i32,
    pub half_length: i32,
    pub breakthrough: i8,
    pub action: i8,
    pub pass_to: i8,
    pub aim_x: i32,
    pub aim_y: i32,
    pub keeper: i32,
    /// Bit `s` set when slot `s` has a position.
    pub slot_mask: u16,
    pub ball: [f32; 3],
    pub slots: [[f32; 3]; SLOTS],
    pub stats: [[i16; SLOTS]; STATS],
}

impl Default for BlitzState {
    fn default() -> Self {
        Self {
            update: 0,
            flags: 0,
            holder: 0xff,
            slot_base: 0,
            score_a: 0,
            score_b: 0,
            movement: 0,
            met: 0,
            clock: 0,
            half_length: 0,
            breakthrough: -1,
            action: -1,
            pass_to: -1,
            aim_x: 0,
            aim_y: 0,
            keeper: 0,
            slot_mask: 0,
            ball: [0.0; 3],
            slots: [[0.0; 3]; SLOTS],
            stats: [[0; SLOTS]; STATS],
        }
    }
}

fn rd<T: FromLe, S: Source>(src: &S, addr: u32) -> Option<T> {
    let mut b = [0u8; 8];
    let n = T::SIZE;
    if addr == 0 || !src.read(addr, &mut b[..n]) {
        return None;
    }
    Some(T::from_le(&b[..n]))
}

/// Little-endian decode of the few types the reader needs.
pub trait FromLe: Sized {
    const SIZE: usize;
    fn from_le(b: &[u8]) -> Self;
}

macro_rules! from_le {
    ($($t:ty),*) => {$(
        impl FromLe for $t {
            const SIZE: usize = std::mem::size_of::<$t>();
            fn from_le(b: &[u8]) -> Self {
                let mut a = [0u8; std::mem::size_of::<$t>()];
                a.copy_from_slice(&b[..std::mem::size_of::<$t>()]);
                <$t>::from_le_bytes(a)
            }
        }
    )*};
}
from_le!(u8, i8, u16, i16, u32, i32, f32);

/// The event's script block and what the variable lookup needs.
struct Vars {
    layout: Layout,
    block: u32,
    table: u32,
    storage0: u32,
}

impl Vars {
    fn find<S: Source>(src: &S, layout: Layout) -> Option<Vars> {
        let c = CTRL_WORKS;
        let blk: u32 = rd(src, c + ctrl::BLOCK)?;
        let workers: u16 = rd(src, blk + block::WORKERS)?;
        if workers == 0 {
            return None;
        }
        let h0: u32 = rd(src, blk + block::HEADERS)?;
        let table_off: u32 = rd(src, blk.wrapping_add(h0) + header::VARS)?;
        let storage0: u32 = rd(src, c + ctrl::STORAGE0)?;
        Some(Vars { layout, block: blk, table: blk.wrapping_add(table_off), storage0 })
    }

    /// Element `index` of `bltz0000` variable `n`, widened to `i32` (`f32` truncated); `None` when the
    /// script has no such variable, the index is past its length, its storage isn't 0 or 6, or memory
    /// isn't mapped.
    fn get<S: Source>(&self, src: &S, n: u32, index: u32) -> Option<i32> {
        let n = self.layout.number(n)?;
        if n >= MAX_VARS {
            return None;
        }
        let d = self.table.wrapping_add(n * var::SIZE);
        let word: u32 = rd(src, d + var::WORD)?;
        let length: u16 = rd(src, d + var::LENGTH)?;
        if index >= u32::from(length.max(1)) {
            return None;
        }
        let kind = var::kind(word);
        let size = match kind {
            var::U8 | var::I8 => 1,
            var::U16 | var::I16 => 2,
            var::U32 | var::I32 | var::F32 => 4,
            _ => return None,
        };
        let base = match var::storage(word) {
            0 => self.storage0,
            6 => {
                let st6: u32 = rd(src, self.block + block::STORAGE6)?;
                self.block.wrapping_add(st6)
            }
            _ => return None,
        };
        let at = base.wrapping_add(var::offset(word)).wrapping_add(index * size);
        Some(match kind {
            var::U8 => i32::from(rd::<u8, S>(src, at)?),
            var::I8 => i32::from(rd::<i8, S>(src, at)?),
            var::U16 => i32::from(rd::<u16, S>(src, at)?),
            var::I16 => i32::from(rd::<i16, S>(src, at)?),
            #[allow(clippy::cast_possible_wrap)] // the script's own reinterpretation
            var::U32 => rd::<u32, S>(src, at)? as i32,
            var::I32 => rd::<i32, S>(src, at)?,
            #[allow(clippy::cast_possible_truncation)] // the script truncates too
            _ => {
                let f: f32 = rd(src, at)?;
                if f.is_finite() { f as i32 } else { 0 }
            }
        })
    }
}

/// Worker `id`'s position in ctrl work 0, `None` when it has none or it isn't sane.
fn worker_position<S: Source>(src: &S, id: u32) -> Option<[f32; 3]> {
    let c = CTRL_WORKS;
    let count: u16 = rd(src, c + ctrl::WORKERS)?;
    let classes = Classes {
        actors: rd(src, c + ctrl::ACTORS)?,
        c5b8: rd(src, c + ctrl::CLASS_5B8)?,
        c558: rd(src, c + ctrl::CLASS_558)?,
        c2e8: rd(src, c + ctrl::CLASS_2E8)?,
    };
    let base: u32 = rd(src, c + ctrl::WORK)?;
    if base == 0 || id >= u32::from(count) || id >= u32::from(classes.actors) {
        return None;
    }
    #[allow(clippy::cast_possible_wrap)] // below the worker count
    let w = base.wrapping_add(worker_offset(id as i32, classes));
    let h: u32 = rd(src, w + worker::HEADER)?;
    let kind: u8 = rd(src, h)?;
    let pos = match kind {
        4 => return None,
        k if is_small(k) => w + worker::POS_SMALL,
        _ => w + worker::POS,
    };
    let p = [rd::<f32, S>(src, pos)?, rd::<f32, S>(src, pos + 4)?, rd::<f32, S>(src, pos + 8)?];
    (p.iter().all(|x| x.is_finite() && x.abs() < 1.0e6)).then_some(p)
}

fn event_layout<S: Source>(src: &S) -> Option<Layout> {
    let mut name = [0u8; EVENT_NAME_BYTES];
    if !src.read(EVENT_NAME, &mut name) {
        return None;
    }
    Layout::of_event(&name)
}

#[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // clamped first
fn byte(v: Option<i32>, none: u8) -> u8 {
    v.map_or(none, |x| x.clamp(0, 255) as u8)
}

/// A decision byte: 0.. the row picked, -1 none (the scripts keep them in `u8`s, 255 when unset).
#[allow(clippy::cast_possible_truncation)] // in 0..128
fn signed(v: Option<i32>) -> i8 {
    match v {
        Some(x) if (0..128).contains(&x) => x as i8,
        _ => -1,
    }
}

/// Reads the running match from guest memory (read-only); `flags == 0` when no match runs.
#[must_use]
pub fn read<S: Source>(src: &S, update: u32) -> BlitzState {
    let mut s = BlitzState { update, ..BlitzState::default() };
    if rd::<u8, S>(src, BLTZ_FLAG).unwrap_or(0) == 0 {
        return s;
    }
    let Some(layout) = event_layout(src) else { return s };
    let Some(vars) = Vars::find(src, layout) else { return s };
    let get = |n: u32| vars.get(src, n, 0);

    s.flags = FLAG_ACTIVE;
    match layout {
        Layout::Later => s.flags |= FLAG_LATER_MATCH,
        Layout::Tutorial => s.flags |= FLAG_TUTORIAL,
        Layout::First => {}
    }
    if get(v::MENU).unwrap_or(0) != 0 {
        s.flags |= FLAG_MENU;
    }
    if get(v::HALF_END).unwrap_or(0) != 0 {
        s.flags |= FLAG_HALF_END;
    }
    s.holder = match get(v::HOLDER) {
        #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // in 0..16
        Some(h) if (0..layout.slots() as i32).contains(&h) => h as u8,
        _ => 0xff,
    };
    s.slot_base = byte(get(v::SLOT_BASE), 0);
    s.score_a = byte(get(v::SCORE_A), 0);
    s.score_b = byte(get(v::SCORE_B), 0);
    s.movement = byte(get(v::MOVEMENT), 0);
    s.met = byte(get(v::MET), 0);
    s.clock = get(v::CLOCK).unwrap_or(0);
    s.half_length = get(v::HALF_LENGTH).unwrap_or(0);
    s.breakthrough = signed(get(v::BREAKTHROUGH));
    s.action = signed(get(v::ACTION));
    s.pass_to = signed(get(v::PASS_TO));
    s.aim_x = get(v::AIM_X).unwrap_or(0);
    s.aim_y = get(v::AIM_Y).unwrap_or(0);
    s.keeper = get(v::KEEPER).unwrap_or(0);
    for (k, &n) in v::STATS.iter().enumerate() {
        for (slot, value) in (0u32..).zip(s.stats[k].iter_mut()) {
            #[allow(clippy::cast_possible_truncation)] // clamped first
            let v = vars.get(src, n, slot).map_or(0, |x| x.clamp(-32768, 32767) as i16);
            *value = v;
        }
    }
    if s.slot_base != 0 {
        for slot in 0..layout.slots() {
            if let Some(p) = worker_position(src, u32::from(s.slot_base) + slot as u32) {
                s.slots[slot] = p;
                s.slot_mask |= 1 << slot;
            }
        }
    }
    if let Some(p) = worker_position(src, layout.ball_worker()) {
        s.ball = p;
        s.flags |= FLAG_BALL;
    }
    s
}

/// Encodes `s` into the fixed 384-byte `"FXBZ"` v1 wire record.
#[must_use]
pub fn encode(s: &BlitzState) -> [u8; BYTES] {
    let mut b = [0u8; BYTES];
    b[0..4].copy_from_slice(&MAGIC);
    b[4..6].copy_from_slice(&VERSION.to_le_bytes());
    #[allow(clippy::cast_possible_truncation)] // 384
    b[6..8].copy_from_slice(&(BYTES as u16).to_le_bytes());
    b[8..12].copy_from_slice(&s.update.to_le_bytes());
    b[12..14].copy_from_slice(&s.flags.to_le_bytes());
    b[14] = s.holder;
    b[15] = s.slot_base;
    b[16] = s.score_a;
    b[17] = s.score_b;
    b[18] = s.movement;
    b[19] = s.met;
    b[20..24].copy_from_slice(&s.clock.to_le_bytes());
    b[24..28].copy_from_slice(&s.half_length.to_le_bytes());
    b[28..31].copy_from_slice(&[s.breakthrough.to_le_bytes()[0], s.action.to_le_bytes()[0], s.pass_to.to_le_bytes()[0]]);
    b[32..36].copy_from_slice(&s.aim_x.to_le_bytes());
    b[36..40].copy_from_slice(&s.aim_y.to_le_bytes());
    b[40..44].copy_from_slice(&s.keeper.to_le_bytes());
    b[44..46].copy_from_slice(&s.slot_mask.to_le_bytes());
    for (i, f) in s.ball.iter().enumerate() {
        b[48 + 4 * i..52 + 4 * i].copy_from_slice(&f.to_le_bytes());
    }
    for (slot, p) in s.slots.iter().enumerate() {
        for (i, f) in p.iter().enumerate() {
            let at = 60 + 12 * slot + 4 * i;
            b[at..at + 4].copy_from_slice(&f.to_le_bytes());
        }
    }
    for (k, row) in s.stats.iter().enumerate() {
        for (slot, value) in row.iter().enumerate() {
            let at = 256 + 2 * (k * SLOTS + slot);
            b[at..at + 2].copy_from_slice(&value.to_le_bytes());
        }
    }
    b
}

/// Fast-path flag: false while no match runs, so the observer and ABI stay lock-free.
static ACTIVE: AtomicBool = AtomicBool::new(false);

fn newest() -> &'static Mutex<BlitzState> {
    static STATE: OnceLock<Mutex<BlitzState>> = OnceLock::new();
    STATE.get_or_init(|| Mutex::new(BlitzState::default()))
}

/// Clears the cached match on game stop.
pub fn reset() {
    ACTIVE.store(false, Ordering::Release);
    *newest().lock().unwrap_or_else(PoisonError::into_inner) = BlitzState::default();
}

/// Whether a match ran on the newest game update.
#[must_use]
pub fn is_active() -> bool {
    ACTIVE.load(Ordering::Acquire)
}

/// The newest update's match state.
#[must_use]
pub fn state() -> BlitzState {
    *newest().lock().unwrap_or_else(PoisonError::into_inner)
}

/// Registers the update-boundary observer: one byte read while no match runs.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        if rd::<u8, Arc<Arena>>(&arena, BLTZ_FLAG).unwrap_or(0) == 0 {
            if ACTIVE.swap(false, Ordering::AcqRel) {
                *newest().lock().unwrap_or_else(PoisonError::into_inner) =
                    BlitzState { update: snap.update, ..BlitzState::default() };
            }
            return;
        }
        let s = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| read(&arena, snap.update)))
            .unwrap_or_else(|_| BlitzState { update: snap.update, ..BlitzState::default() });
        let active = (s.flags & FLAG_ACTIVE) != 0;
        *newest().lock().unwrap_or_else(PoisonError::into_inner) = s;
        ACTIVE.store(active, Ordering::Release);
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;
    use std::collections::HashMap;

    #[derive(Default)]
    struct Fake(RefCell<HashMap<u32, u8>>);

    impl Fake {
        fn put(&self, at: u32, bytes: &[u8]) {
            let mut m = self.0.borrow_mut();
            for (i, b) in (0u32..).zip(bytes) {
                m.insert(at + i, *b);
            }
        }
        fn u16(&self, at: u32, v: u16) {
            self.put(at, &v.to_le_bytes());
        }
        fn u32(&self, at: u32, v: u32) {
            self.put(at, &v.to_le_bytes());
        }
        fn f32(&self, at: u32, v: f32) {
            self.put(at, &v.to_le_bytes());
        }
    }

    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let m = self.0.borrow();
            for (i, slot) in out.iter_mut().enumerate() {
                match m.get(&addr.wrapping_add(i as u32)) {
                    Some(b) => *slot = *b,
                    None => return false,
                }
            }
            true
        }
    }

    const BLOCK: u32 = 0x0400_0040;
    const TABLE_OFF: u32 = 0x1000;
    const ST6_OFF: u32 = 0x0004_8ef0;
    const SAVE: u32 = 0x0112_ca90;
    const WORK: u32 = 0x0500_0000;
    const KIND_FULL: u8 = 1;
    const HEADER_FULL: u32 = 0x0600_0000;
    const HEADER_LOGIC: u32 = 0x0600_0100;

    /// A fake match: the variable table holds descriptors for every variable the reader asks for,
    /// laid out with `layout`'s numbers; storage 6 values at `+0x10 * n`.
    fn fake(layout: Layout, event: &[u8]) -> Fake {
        let f = Fake::default();
        f.put(BLTZ_FLAG, &[1]);
        let mut name = [0u8; EVENT_NAME_BYTES];
        name[..event.len()].copy_from_slice(event);
        f.put(EVENT_NAME, &name);
        let c = CTRL_WORKS;
        f.u32(c + ctrl::BLOCK, BLOCK);
        f.u32(c + ctrl::STORAGE0, SAVE);
        f.u16(BLOCK + block::WORKERS, 41);
        f.u32(BLOCK + block::HEADERS, 0x200);
        f.u32(BLOCK + 0x200 + header::VARS, TABLE_OFF);
        f.u32(BLOCK + block::STORAGE6, ST6_OFF);
        // descriptors for 0..620 (bltz0000 numbering → this layout's)
        for n in 0..620u32 {
            let Some(m) = layout.number(n) else { continue };
            let d = BLOCK + TABLE_OFF + m * var::SIZE;
            let (kind, storage, length) = match n {
                11 | 12 => (var::U8, 0u32, 1u16),
                52 | 53 | 125 | 126 | 135 => (var::I32, 6, 1),
                59 | 61 | 63 | 69 => (var::I32, 6, 16),
                _ => (var::U8, 6, 1),
            };
            let off = if storage == 0 { 0x1452 + (n - 11) } else { 0x10 * n };
            f.u32(d, (kind << 28) | (storage << 25) | off);
            f.u16(d + var::LENGTH, length);
        }
        let st6 = BLOCK + ST6_OFF;
        f.put(SAVE + 0x1452, &[3, 2]); // score
        f.put(st6 + 0x10 * 52, &1234i32.to_le_bytes()); // clock
        f.put(st6 + 0x10 * 53, &3000i32.to_le_bytes());
        for n in [125u32, 126, 135] {
            f.put(st6 + 0x10 * n, &(n as i32).to_le_bytes());
        }
        for n in [59u32, 61, 63, 69] {
            for slot in 0..16u32 {
                f.put(st6 + 0x10 * n + 4 * slot, &((n * 100 + slot) as i32).to_le_bytes());
            }
        }
        f.put(st6 + 0x10 * 166, &[9]); // holder: an opponent
        f.put(st6 + 0x10 * 175, &[2]); // slot 0 = worker 2
        f.put(st6 + 0x10 * 191, &[1]);
        f.put(st6 + 0x10 * 203, &[1]); // a menu is up
        f.put(st6 + 0x10 * 214, &[0]);
        f.put(st6 + 0x10 * 215, &[1]); // Manual A
        f.put(st6 + 0x10 * 257, &[0]);
        f.put(st6 + 0x10 * 258, &[1]); // Shoot
        f.put(st6 + 0x10 * 259, &[0xff]); // unset: 255 reads as -1
        // ctrl 0's workers: 20 actors, all full-size; worker 4 is a logic worker (type 4, no position)
        f.u16(c + ctrl::WORKERS, 41);
        f.u16(c + ctrl::ACTORS, 20);
        f.u16(c + ctrl::CLASS_5B8, 0);
        f.u16(c + ctrl::CLASS_558, 0);
        f.u16(c + ctrl::CLASS_2E8, 0);
        f.u32(c + ctrl::WORK, WORK);
        f.put(HEADER_FULL, &[KIND_FULL]);
        f.put(HEADER_LOGIC, &[4]);
        for id in 0..20u32 {
            let w = WORK + id * 0xb58;
            f.u32(w + worker::HEADER, if id == 4 { HEADER_LOGIC } else { HEADER_FULL });
            let p = w + worker::POS;
            f.f32(p, id as f32);
            f.f32(p + 4, -1.0);
            f.f32(p + 8, 10.0 * id as f32);
        }
        f
    }

    #[test]
    fn no_match_reads_nothing() {
        let f = Fake::default();
        let s = read(&f, 7);
        assert_eq!(s.flags, 0);
        assert_eq!(s.update, 7);
        assert_eq!(s.holder, 0xff);
        // the flag is up but the event is the result screen: no match variables
        let f = fake(Layout::First, b"bl/bltz0201");
        assert_eq!(read(&f, 8).flags, 0);
    }

    #[test]
    fn reads_the_first_match_through_its_variable_table() {
        let f = fake(Layout::First, b"bl/bltz0000");
        let s = read(&f, 42);
        assert_eq!(s.flags & (FLAG_ACTIVE | FLAG_MENU | FLAG_LATER_MATCH | FLAG_BALL), FLAG_ACTIVE | FLAG_MENU | FLAG_BALL);
        assert_eq!((s.score_a, s.score_b), (3, 2));
        assert_eq!((s.clock, s.half_length), (1234, 3000));
        assert_eq!(s.holder, 9);
        assert_eq!(s.slot_base, 2);
        assert_eq!(s.movement, 1);
        assert_eq!((s.breakthrough, s.action, s.pass_to), (0, 1, -1));
        assert_eq!((s.aim_x, s.aim_y, s.keeper), (125, 126, 135));
        assert_eq!(s.stats[1][3], 6103);
        assert_eq!(s.stats[3][15], 6915);
        // slots 0..16 = workers 2..18; worker 4 (slot 2) has no position block
        assert_eq!(s.slot_mask, !(1u16 << 2));
        assert_eq!(s.slots[0], [2.0, -1.0, 20.0]);
        assert_eq!(s.slots[15], [17.0, -1.0, 170.0]);
        assert_eq!(s.ball, [18.0, -1.0, 180.0]);
    }

    #[test]
    fn the_later_match_shifts_the_numbers() {
        assert_eq!(Layout::Later.number(166), Some(164));
        assert_eq!(Layout::Later.number(52), Some(51));
        assert_eq!(Layout::Later.number(258), Some(256));
        assert_eq!(Layout::Later.number(285), Some(283));
        assert_eq!(Layout::Later.number(11), Some(11));
        assert_eq!(Layout::Later.number(40), None);
        assert_eq!(Layout::Later.number(106), None);
        let f = fake(Layout::Later, b"bl/bltz0002");
        let s = read(&f, 1);
        assert_ne!(s.flags & FLAG_LATER_MATCH, 0);
        assert_eq!(s.holder, 9);
        assert_eq!(s.clock, 1234);
        assert_eq!(s.stats[0][1], 5901);
    }

    #[test]
    fn reads_the_tutorial_through_its_own_table() {
        assert_eq!(Layout::of_event(b"bl/bltz0005\0junk"), Some(Layout::Tutorial));
        assert_eq!(Layout::Tutorial.number(166), Some(69));
        assert_eq!(Layout::Tutorial.number(175), Some(80));
        assert_eq!(Layout::Tutorial.number(52), None);
        assert_eq!(Layout::Tutorial.number(11), None);
        let f = fake(Layout::Tutorial, b"bl/bltz0005");
        f.put(BLOCK + ST6_OFF + 0x10 * 166, &[3]); // Tidus's partner holds it
        let s = read(&f, 5);
        assert_eq!(s.flags & (FLAG_ACTIVE | FLAG_TUTORIAL | FLAG_MENU | FLAG_BALL), FLAG_ACTIVE | FLAG_TUTORIAL | FLAG_BALL);
        assert_eq!(s.holder, 3);
        assert_eq!((s.score_a, s.score_b, s.clock, s.half_length), (0, 0, 0, 0), "no score or clock");
        // six swimmers, workers 2-7 (worker 4 has no position); the ball is worker 8
        assert_eq!(s.slot_mask, 0b11_1011);
        assert_eq!(s.slots[5], [7.0, -1.0, 70.0]);
        assert_eq!(s.ball, [8.0, -1.0, 80.0]);
        // the script parks v69 at 100 and 11 between drills: no holder
        f.put(BLOCK + ST6_OFF + 0x10 * 166, &[11]);
        assert_eq!(read(&f, 6).holder, 0xff);
    }

    #[test]
    fn unmapped_or_bad_memory_gives_no_values_not_garbage() {
        let f = fake(Layout::First, b"bl/bltz0000");
        // a worker position that isn't finite is dropped
        f.f32(WORK + 3 * 0xb58 + worker::POS, f32::NAN);
        // a holder out of range reads as unknown
        f.put(BLOCK + ST6_OFF + 0x10 * 166, &[40]);
        let s = read(&f, 2);
        assert_eq!(s.holder, 0xff);
        assert_eq!(s.slot_mask & (1 << 1), 0);
        // the variable table gone: the match isn't readable
        f.0.borrow_mut().retain(|&a, _| !(BLOCK + TABLE_OFF..BLOCK + TABLE_OFF + 0x2000).contains(&a));
        let s = read(&f, 3);
        assert_eq!(s.score_a, 0);
        assert_eq!(s.holder, 0xff);
    }

    #[test]
    fn encodes_the_wire_record() {
        let f = fake(Layout::First, b"bl/bltz0000");
        let s = read(&f, 99);
        let b = encode(&s);
        assert_eq!(&b[0..4], b"FXBZ");
        assert_eq!(u16::from_le_bytes([b[4], b[5]]), VERSION);
        assert_eq!(u16::from_le_bytes([b[6], b[7]]), BYTES as u16);
        assert_eq!(u32::from_le_bytes([b[8], b[9], b[10], b[11]]), 99);
        assert_eq!(u16::from_le_bytes([b[12], b[13]]), s.flags);
        assert_eq!((b[14], b[15], b[16], b[17], b[18], b[19]), (9, 2, 3, 2, 1, 1));
        assert_eq!(i32::from_le_bytes([b[20], b[21], b[22], b[23]]), 1234);
        assert_eq!(i32::from_le_bytes([b[24], b[25], b[26], b[27]]), 3000);
        assert_eq!((b[28] as i8, b[29] as i8, b[30] as i8), (0, 1, -1));
        assert_eq!(i32::from_le_bytes([b[40], b[41], b[42], b[43]]), 135);
        assert_eq!(u16::from_le_bytes([b[44], b[45]]), s.slot_mask);
        assert_eq!(f32::from_le_bytes([b[48], b[49], b[50], b[51]]), 18.0);
        let at = 60 + 12 * 15 + 8;
        assert_eq!(f32::from_le_bytes([b[at], b[at + 1], b[at + 2], b[at + 3]]), 170.0);
        let at = 256 + 2 * (3 * SLOTS + 15);
        assert_eq!(i16::from_le_bytes([b[at], b[at + 1]]), 6915);
    }
}
