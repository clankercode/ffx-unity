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
//! Lane B180 (blitz-ui-3): record v2 adds what the menus need: the pass cursor's target (`v169[cursor]` while
//! window 0 shows the "Pass to:" message), the holder's equipped techniques with the HP each costs (`v310[id]` from
//! storage 4 plus the pass or shoot base cost) and whether the game would offer it, every swimmer's facing (its
//! character's `ROT`, `chr + 0x158`, through the worker's handle `+0x9c`), the message each window shows, and for the
//! team menus (`bltz0200`, room 347) the players' stats, ids and marks.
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
pub const VERSION: u16 = 3;
pub const BYTES: usize = 848;
/// The v1 record's size: every later version keeps its first 384 bytes as they were.
pub const BYTES_V1: usize = 384;
/// The v2 record's size (lane B180): v3 keeps its first 800 bytes as they were.
pub const BYTES_V2: usize = 800;
/// Equipped techniques a player can hold (`v7` caps at 5; `v6` keeps 5 a player).
pub const TECHS: usize = 5;
/// The team menus' per-slot stat rows: HP, SP, EN, AT, PA, BL, SH, CA.
pub const SETUP_STATS: usize = 8;
/// Message windows the script has.
pub const WINDOWS: usize = 8;
pub const SLOTS: usize = 16;
pub const STATS: usize = 4;

/// Header flags (`ffx_unity_blitz.h`).
pub const FLAG_ACTIVE: u16 = 0x01;
pub const FLAG_MENU: u16 = 0x02;
pub const FLAG_HALF_END: u16 = 0x04;
pub const FLAG_LATER_MATCH: u16 = 0x08;
pub const FLAG_BALL: u16 = 0x10;
pub const FLAG_TUTORIAL: u16 = 0x20;
/// Lane B180: the team menus (`bltz0200`): no match, only the set-up block of the record is filled.
pub const FLAG_SETUP: u16 = 0x40;
/// Lane B180: window 0 shows the Action Commands (Pass / Shoot / Dribble) for a holder of ours.
pub const FLAG_ACTION_MENU: u16 = 0x80;
/// Lane B180: window 0 shows "Pass to:" and `pass_target` is the swimmer its cursor is on.
pub const FLAG_PASS_MENU: u16 = 0x100;

/// Technique flags in the record.
pub const TECH_AFFORDABLE: u8 = 0x01;
pub const TECH_SHOOT: u8 = 0x02;
pub const TECH_PASS: u8 = 0x04;

/// `status[s]`: the swimmer is asleep (lane B362).
pub const STATUS_ASLEEP: u8 = 0x01;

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
    // lane B180
    /// Per slot: the swimmer's HP now (`i32`).
    pub const HP: u32 = 42;
    /// Per slot: the HP a plain pass costs (the Action Commands' "Pass n HP").
    pub const PASS_COST: u32 = 62;
    /// Per slot: the HP a plain shot costs.
    pub const SHOOT_COST: u32 = 64;
    /// The four players "Pass to:" lists, in its rows' order.
    pub const PASS_CANDIDATES: u32 = 169;
    /// Per slot: the player (an id into `v6`/`v7`).
    pub const PLAYER: u32 = 173;
    /// Per slot: the bits that bar techniques (shoot needs < 4, pass < 64).
    pub const BARRED: u32 = 281;
    /// Per slot: the ticks left asleep (800 when a sleep tech lands, 0 awake).
    pub const SLEEP: u32 = 95;
    /// Per technique id: its HP cost (storage 4, 61 entries).
    pub const TECH_COST: u32 = 310;
    /// Save: each player's techniques, 5 a player (`v6[player * 5 + k]`).
    pub const EQUIPPED: u32 = 6;
    /// Save: how many techniques each player has equipped.
    pub const EQUIPPED_COUNT: u32 = 7;
}

/// The team menus' variables (`bltz0200`'s own numbers).
mod setup {
    /// HP, SP, EN, AT, PA, BL, SH, CA per slot (`i32[16]`): the arrays the Team Data panel draws (`v62` is next EXP).
    pub const STATS: [u32; super::SETUP_STATS] = [60, 71, 65, 63, 66, 68, 67, 69];
    /// Per slot: the player id (`MacroDicText(26, id)` is his name).
    pub const PLAYER: u32 = 85;
    /// Per slot of ours: the opponent slot he marks (255 none); the save's marks.
    pub const MARKS: u32 = 23;
    /// The row picked in "Set Mark" (the marker, a slot of ours) while "Mark:" is up.
    pub const MARKER: u32 = 74;
}

/// Messages the menus are drawn from, by layout (lane B180).
mod msg {
    /// "Pass to:" (`bltz0000` 42, `bltz0002` 60).
    pub const PASS_FIRST: u32 = 42;
    pub const PASS_LATER: u32 = 60;
    /// `bltz0000`'s Action Commands (18-25) and technique picks (26-41: "Normal / {tech} n HP / Back"). The later
    /// match's own numbers aren't known (its text falls back to the `.ebp`'s), so its menus set no flag.
    pub const ACTION_FIRST: std::ops::RangeInclusive<u32> = 18..=41;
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
    /// `bltz0200`: the team menus (room 347; lane B180). Not a match: only [`setup`]'s variables, by its own numbers.
    SetUp,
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
            Layout::SetUp => Some(n),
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

    /// The layout of the match event named `name` (`bl/bltz0000`), `None` for any other event (the team menus too:
    /// see [`Layout::of_any_event`]).
    #[must_use]
    pub fn of_event(name: &[u8]) -> Option<Layout> {
        match Self::of_any_event(name) {
            Some(Layout::SetUp) | None => None,
            l => l,
        }
    }

    /// As [`Layout::of_event`], with the team menus (`bltz0200`) as [`Layout::SetUp`].
    #[must_use]
    pub fn of_any_event(name: &[u8]) -> Option<Layout> {
        let end = name.iter().position(|&b| b == 0).unwrap_or(name.len());
        let name = &name[..end];
        let base = name.rsplit(|&b| b == b'/').next().unwrap_or(name);
        match base {
            b"bltz0200" => Some(Layout::SetUp),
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
    // lane B180 (v2)
    /// The slot "Pass to:"'s cursor is on, `0xff` none.
    pub pass_target: u8,
    /// "Pass to:"'s cursor row, -1 none.
    pub pass_cursor: i8,
    /// The four slots "Pass to:" lists (`v169`), `0xff` unknown.
    pub pass_candidates: [u8; 4],
    /// Bit `s` set when `yaw[s]` is the game's.
    pub yaw_mask: u16,
    /// Each swimmer's facing, radians (`chr + 0x158`, as the field's actors' yaw).
    pub yaw: [f32; SLOTS],
    /// The holder's HP and the HP a plain pass and a plain shot cost him.
    pub holder_hp: i16,
    pub pass_base: i16,
    pub shoot_base: i16,
    pub tech_count: u8,
    /// The holder's barring bits (`v281`), clamped to 255.
    pub barred: u8,
    /// The holder's equipped techniques: `(id, flags, cost)`.
    pub techs: [(u8, u8, i16); TECHS],
    /// The team menus: the marker being set (`v74`, a slot of ours), `0xff` none.
    pub marker: u8,
    pub players: [u8; SLOTS],
    pub marks: [u8; SLOTS],
    pub setup_stats: [[i16; SLOTS]; SETUP_STATS],
    /// The message each window shows (an index into the event's table), `0xff` none or past 254.
    pub window_msg: [u8; WINDOWS],
    // lane B362 (v3)
    /// Per slot: the status bits (`STATUS_ASLEEP`).
    pub status: [u8; SLOTS],
    /// Per slot: the ticks left asleep (`v95`), 0 awake.
    pub sleep: [u16; SLOTS],
    /// Lane B283: auto Tech Copy's counters this run (bytes 788..800).
    pub techcopy: crate::blitz_techcopy::Counts,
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
            pass_target: 0xff,
            pass_cursor: -1,
            pass_candidates: [0xff; 4],
            yaw_mask: 0,
            yaw: [0.0; SLOTS],
            holder_hp: 0,
            pass_base: 0,
            shoot_base: 0,
            tech_count: 0,
            barred: 0,
            techs: [(0, 0, 0); TECHS],
            marker: 0xff,
            players: [0xff; SLOTS],
            marks: [0xff; SLOTS],
            setup_stats: [[0; SLOTS]; SETUP_STATS],
            window_msg: [0xff; WINDOWS],
            status: [0; SLOTS],
            sleep: [0; SLOTS],
            techcopy: crate::blitz_techcopy::Counts { last_player: 0xff, ..Default::default() },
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
    /// Worker 0's header (every header of a block has the same storage-4 offset: checked over `bltz0000`'s 41 and
    /// `bltz0200`'s headers).
    header0: u32,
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
        Some(Vars { layout, block: blk, table: blk.wrapping_add(table_off), storage0, header0: blk.wrapping_add(h0) })
    }

    /// Element `index` of `bltz0000` variable `n`, widened to `i32` (`f32` truncated); `None` when the
    /// script has no such variable, the index is past its length, its storage isn't 0, 4 or 6, or memory
    /// isn't mapped. Storage 4 is the header's area (`AtelGetRealVarAdrs`: header `+0x30` + the block).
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
            4 => {
                let st4: u32 = rd(src, self.header0 + header::STORAGE4)?;
                self.block.wrapping_add(st4)
            }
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
/// Ctrl work 0's worker `id` (an actor), `None` past the actors or unmapped.
fn worker_address<S: Source>(src: &S, id: u32) -> Option<u32> {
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
    Some(w)
}

fn worker_position<S: Source>(src: &S, id: u32) -> Option<[f32; 3]> {
    let w = worker_address(src, id)?;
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

/// `g_ChrArray` and its count (`fxevents::CHR_ARRAY`/`CHR_COUNT`): the field characters, 0x880 bytes each.
const CHR_ARRAY: u32 = 0x023c_44e4;
const CHR_COUNT: u32 = 0x023c_44e0;
const CHR_SIZE: u32 = 0x880;

/// Worker `id`'s facing: its character's `ROT` through the handle at `+0x9c`; `None` without a character in the
/// array or a sane angle.
fn worker_yaw<S: Source>(src: &S, id: u32) -> Option<f32> {
    let w = worker_address(src, id)?;
    let handle: u32 = rd(src, w + worker::CHAR_HANDLE)?;
    let chrs: u32 = rd(src, CHR_ARRAY)?;
    let count: u32 = rd::<u32, S>(src, CHR_COUNT)?.min(256);
    let delta = handle.checked_sub(chrs)?;
    if handle == 0 || chrs == 0 || !delta.is_multiple_of(CHR_SIZE) || delta / CHR_SIZE >= count {
        return None;
    }
    let yaw: f32 = rd(src, handle + crate::heading::ROT)?;
    (yaw.is_finite() && yaw.abs() < 1.0e3).then_some(yaw)
}

/// `g_AtelMsgWindows` (2 banks of 8 windows, 0x2c bytes: `+8` the text `Native_MsgSetText` put, `+0x14` the
/// state) and the bank in use; the event's message table is `context + 0x34` (`Msg_Text`), falling back to the
/// `.ebp`'s own (`g_EventEbpMessages`).
const MSG_WINDOWS: u32 = 0x0132_6d70;
const MSG_BANK: u32 = 0x0132_6b82;
const MSG_CONTEXT: u32 = 0x0132_6b28;
const EBP_MESSAGES: u32 = 0x023c_bd60;
/// The text boxes' records (`TOFuncPadMessageSelect`): `+2` the cursor, `+4`/`+5` the rows.
const MSG_TABLE: u32 = 0x0186_8a90;
/// Messages looked for in the table (the match scripts have about 80, the team menus about 60).
const MAX_MESSAGES: u32 = 160;

/// Message `i`'s text address as `Msg_Text(i)` gives it, `None` past the table.
fn message_address<S: Source>(src: &S, i: u32) -> Option<u32> {
    let ctx: u32 = rd(src, MSG_CONTEXT)?;
    let table: u32 = rd(src, ctx.wrapping_add(0x34))?;
    if table == 0 {
        return None;
    }
    let off: u16 = rd(src, table.wrapping_add(i * 8))?;
    if off != 0 {
        return Some(table.wrapping_add(u32::from(off)));
    }
    let ebp: u32 = rd(src, EBP_MESSAGES)?;
    let off: u16 = rd(src, ebp.wrapping_add(i * 8))?;
    (ebp != 0 && off != 0).then(|| ebp.wrapping_add(u32::from(off)))
}

/// The message each open window of the bank in use shows, by matching its text address to the table's.
fn window_messages<S: Source>(src: &S) -> [u8; WINDOWS] {
    let mut out = [0xff; WINDOWS];
    let bank = u32::from(rd::<i8, S>(src, MSG_BANK).unwrap_or(0).clamp(0, 1).cast_unsigned());
    let mut texts = [0u32; WINDOWS];
    let mut open = 0usize;
    for (w, text) in (0u32..).zip(texts.iter_mut()) {
        let at = MSG_WINDOWS + (bank * 8 + w) * 0x2c;
        if rd::<u16, S>(src, at + 0x14).unwrap_or(0) == 0 {
            continue;
        }
        *text = rd::<u32, S>(src, at + 8).unwrap_or(0);
        if *text != 0 {
            open += 1;
        }
    }
    if open == 0 {
        return out;
    }
    for i in 0..MAX_MESSAGES {
        let Some(at) = message_address(src, i) else { continue };
        for (w, &text) in texts.iter().enumerate() {
            if text == at && out[w] == 0xff {
                #[allow(clippy::cast_possible_truncation)] // below 160
                {
                    out[w] = i as u8;
                }
            }
        }
    }
    out
}

/// Window `w`'s cursor row, -1 while it lays out no rows (`ffx-state`'s `choice`).
pub(crate) fn window_cursor<S: Source>(src: &S, w: u32) -> i8 {
    let Some(rec) = rd::<u32, S>(src, MSG_TABLE + 4 * w).filter(|&r| r != 0) else { return -1 };
    let b = |o: u32| rd::<i8, S>(src, rec.wrapping_add(o));
    match (b(2), b(4), b(5)) {
        (Some(cursor), Some(first), Some(end)) if end > first && cursor >= first => cursor - first,
        _ => -1,
    }
}

/// Lane B283: a running match's variable table (`bltz0000` or `bltz0002`; not the tutorial or the team menus), for
/// readers outside this module (`crate::blitz_techcopy`). Read-only.
pub struct MatchVars(Vars);

impl MatchVars {
    /// The match running now, `None` when no match runs (one byte read then).
    pub fn find<S: Source>(src: &S) -> Option<MatchVars> {
        if rd::<u8, S>(src, BLTZ_FLAG).unwrap_or(0) == 0 {
            return None;
        }
        match event_layout(src)? {
            l @ (Layout::First | Layout::Later) => Vars::find(src, l).map(MatchVars),
            _ => None,
        }
    }

    /// Element `index` of `bltz0000` variable `n` (see `Vars::get`).
    pub fn get<S: Source>(&self, src: &S, n: u32, index: u32) -> Option<i32> {
        self.0.get(src, n, index)
    }
}

/// Lane B389: `bltz0200`'s variable table for read-only setup-menu readers (`crate::blitz_tech_menu`).
pub(crate) struct SetupVars(Vars);

impl SetupVars {
    pub(crate) fn find<S: Source>(src: &S) -> Option<SetupVars> {
        Vars::find(src, Layout::SetUp).map(SetupVars)
    }

    pub(crate) fn get<S: Source>(&self, src: &S, n: u32, index: u32) -> Option<i32> {
        self.0.get(src, n, index)
    }
}

fn event_layout<S: Source>(src: &S) -> Option<Layout> {
    let mut name = [0u8; EVENT_NAME_BYTES];
    if !src.read(EVENT_NAME, &mut name) {
        return None;
    }
    Layout::of_any_event(&name)
}

#[allow(clippy::cast_possible_truncation)] // clamped first
fn short(v: Option<i32>) -> i16 {
    v.map_or(0, |x| x.clamp(-32768, 32767) as i16)
}

/// The holder's equipped techniques, what each costs him and whether the game would list it (lane B180): the pass
/// list (`v209`, ids 14-22) and the shoot list (`v206`, ids 1-13 and 60) hold an equipped id when `v42[h] >=
/// v310[id] + base[h]` and the holder isn't barred (`v281[h]` < 64 to pass, < 4 to shoot).
fn read_techs<S: Source>(src: &S, vars: &Vars, s: &mut BlitzState, h: u32) {
    s.holder_hp = short(vars.get(src, v::HP, h));
    s.pass_base = short(vars.get(src, v::PASS_COST, h));
    s.shoot_base = short(vars.get(src, v::SHOOT_COST, h));
    let barred = vars.get(src, v::BARRED, h).unwrap_or(0);
    s.barred = byte(Some(barred), 0);
    let Some(player) = vars.get(src, v::PLAYER, h).filter(|p| (0..60).contains(p)) else { return };
    #[allow(clippy::cast_sign_loss)] // in 0..60
    let player = player as u32;
    let count = vars.get(src, v::EQUIPPED_COUNT, player).unwrap_or(0).clamp(0, TECHS as i32);
    let hp = i32::from(s.holder_hp);
    let mut n = 0usize;
    #[allow(clippy::cast_sign_loss)] // clamped to 0..5
    for k in 0..count as u32 {
        let Some(id) = vars.get(src, v::EQUIPPED, player * 5 + k).filter(|id| (1..61).contains(id)) else { continue };
        let shoot = (1..=13).contains(&id) || id == 60;
        let pass = (14..=22).contains(&id);
        #[allow(clippy::cast_sign_loss)] // in 1..61
        let own = vars.get(src, v::TECH_COST, id as u32).unwrap_or(0);
        let (base, gate) = if shoot {
            (i32::from(s.shoot_base), 4)
        } else if pass {
            (i32::from(s.pass_base), 64)
        } else {
            (0, 0)
        };
        let cost = own + base;
        let mut flags = 0u8;
        if shoot {
            flags |= TECH_SHOOT;
        }
        if pass {
            flags |= TECH_PASS;
        }
        if (shoot || pass) && hp >= cost && barred < gate {
            flags |= TECH_AFFORDABLE;
        }
        #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // in 1..61
        {
            s.techs[n] = (id as u8, flags, short(Some(cost)));
        }
        n += 1;
    }
    #[allow(clippy::cast_possible_truncation)] // at most 5
    {
        s.tech_count = n as u8;
    }
}

/// The team menus (`bltz0200`): every slot's stats, player and mark, and the marker being set.
fn read_setup<S: Source>(src: &S, vars: &Vars, s: &mut BlitzState) {
    for (k, &n) in setup::STATS.iter().enumerate() {
        for (slot, value) in (0u32..).zip(s.setup_stats[k].iter_mut()) {
            *value = short(vars.get(src, n, slot));
        }
    }
    for (slot, p) in (0u32..).zip(s.players.iter_mut()) {
        *p = byte(vars.get(src, setup::PLAYER, slot), 0xff);
    }
    for (slot, m) in (0u32..).zip(s.marks.iter_mut()) {
        *m = byte(vars.get(src, setup::MARKS, slot), 0xff);
    }
    s.marker = match vars.get(src, setup::MARKER, 0) {
        #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // in 0..6
        Some(m) if (0..6).contains(&m) => m as u8,
        _ => 0xff,
    };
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

    s.window_msg = window_messages(src);
    if layout == Layout::SetUp {
        s.flags = FLAG_SETUP;
        read_setup(src, &vars, &mut s);
        return s;
    }
    s.flags = FLAG_ACTIVE;
    match layout {
        Layout::Later => s.flags |= FLAG_LATER_MATCH,
        Layout::Tutorial => s.flags |= FLAG_TUTORIAL,
        Layout::First | Layout::SetUp => {}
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
    if s.slot_base != 0 {
        for slot in 0..layout.slots() {
            if let Some(yaw) = worker_yaw(src, u32::from(s.slot_base) + slot as u32) {
                s.yaw[slot] = yaw;
                s.yaw_mask |= 1 << slot;
            }
        }
    }
    // lane B362: `v95[s] > 0` is asleep (the game's own minimap and its control check read it so); the tutorial's
    // table has no such variable
    for (slot, (status, ticks)) in (0u32..).zip(s.status.iter_mut().zip(s.sleep.iter_mut())) {
        let left = vars.get(src, v::SLEEP, slot).unwrap_or(0).clamp(0, 800);
        *ticks = u16::try_from(left).unwrap_or(0);
        *status = if left > 0 { STATUS_ASLEEP } else { 0 };
    }
    if layout != Layout::Tutorial {
        read_menus(src, &vars, layout, &mut s);
    }
    s
}

/// The match's menus (lane B180): "Pass to:" and its cursor's target, and the holder's techniques while the
/// Action Commands are up.
fn read_menus<S: Source>(src: &S, vars: &Vars, layout: Layout, s: &mut BlitzState) {
    for (k, c) in (0u32..).zip(s.pass_candidates.iter_mut()) {
        *c = match vars.get(src, v::PASS_CANDIDATES, k) {
            #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // in 0..16
            Some(x) if (0..SLOTS as i32).contains(&x) => x as u8,
            _ => 0xff,
        };
    }
    let (pass, action) = match layout {
        Layout::Later => (msg::PASS_LATER, 0..=0),
        _ => (msg::PASS_FIRST, msg::ACTION_FIRST),
    };
    let ours = s.holder < 8;
    let shown = u32::from(s.window_msg[0]);
    if ours && shown == pass {
        s.flags |= FLAG_PASS_MENU;
        s.pass_cursor = window_cursor(src, 0);
        if let Ok(row) = usize::try_from(s.pass_cursor)
            && let Some(&target) = s.pass_candidates.get(row)
        {
            s.pass_target = target;
        }
    }
    if ours && shown != 0 && action.contains(&shown) {
        s.flags |= FLAG_ACTION_MENU;
    }
    if s.holder < 16 {
        read_techs(src, vars, s, u32::from(s.holder));
    }
}

/// Encodes `s` into the fixed 848-byte `"FXBZ"` v3 wire record (its first 384 bytes are v1's, 800 v2's).
#[must_use]
pub fn encode(s: &BlitzState) -> [u8; BYTES] {
    let mut b = [0u8; BYTES];
    b[0..4].copy_from_slice(&MAGIC);
    b[4..6].copy_from_slice(&VERSION.to_le_bytes());
    #[allow(clippy::cast_possible_truncation)] // 848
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
    encode_v2(s, &mut b);
    encode_v3(s, &mut b);
    b
}

/// The v2 block (`ffx_unity_blitz.h`): bytes 384..800.
fn encode_v2(s: &BlitzState, b: &mut [u8; BYTES]) {
    b[384] = s.pass_target;
    b[385] = s.pass_cursor.to_le_bytes()[0];
    b[386..390].copy_from_slice(&s.pass_candidates);
    b[390] = s.tech_count;
    b[391] = s.barred;
    b[392..394].copy_from_slice(&s.yaw_mask.to_le_bytes());
    for (i, y) in s.yaw.iter().enumerate() {
        b[396 + 4 * i..400 + 4 * i].copy_from_slice(&y.to_le_bytes());
    }
    b[460..462].copy_from_slice(&s.holder_hp.to_le_bytes());
    b[462..464].copy_from_slice(&s.pass_base.to_le_bytes());
    b[464..466].copy_from_slice(&s.shoot_base.to_le_bytes());
    for (i, &(id, flags, cost)) in s.techs.iter().enumerate() {
        let at = 468 + 4 * i;
        b[at] = id;
        b[at + 1] = flags;
        b[at + 2..at + 4].copy_from_slice(&cost.to_le_bytes());
    }
    b[488] = s.marker;
    b[492..508].copy_from_slice(&s.players);
    b[508..524].copy_from_slice(&s.marks);
    for (k, row) in s.setup_stats.iter().enumerate() {
        for (slot, value) in row.iter().enumerate() {
            let at = 524 + 2 * (k * SLOTS + slot);
            b[at..at + 2].copy_from_slice(&value.to_le_bytes());
        }
    }
    b[780..788].copy_from_slice(&s.window_msg);
    // lane B283: auto Tech Copy
    let t = &s.techcopy;
    b[788..790].copy_from_slice(&t.chances.to_le_bytes());
    b[790..792].copy_from_slice(&t.presses.to_le_bytes());
    b[792..794].copy_from_slice(&t.copied.to_le_bytes());
    b[794..796].copy_from_slice(&t.missed.to_le_bytes());
    b[796] = t.last_tech;
    b[797] = t.last_player;
    b[798] = t.state;
    b[799] = t.phase;
}

/// The v3 block (lane B362, `ffx_unity_blitz.h`): bytes 800..848, every slot's status and sleep ticks.
fn encode_v3(s: &BlitzState, b: &mut [u8; BYTES]) {
    b[800..816].copy_from_slice(&s.status);
    for (i, t) in s.sleep.iter().enumerate() {
        b[816 + 2 * i..818 + 2 * i].copy_from_slice(&t.to_le_bytes());
    }
}

/// `g_MacroDic` (`0x01869eb0`): the loaded macro dictionary's section pointers, as `MacroDic_Section` reads them
/// (`table - 0x4c + code * 4`; the save's English flag is 0 on PC).
const MACRO_DIC: u32 = 0x0186_9eb0;
/// `g_SaveChrNames` (`0x01132ddc`): the 18 party/aeon custom names, 0x14 bytes each, NUL-terminated.
/// Macro dictionary 26 stores Tidus (0) as `[0x13, 0x30]` and Wakka (1) as `[0x13, 0x34]`.
const SAVE_CHR_NAMES: u32 = 0x0113_2ddc;
const SAVE_CHR_NAME_STRIDE: u32 = 0x14;
const SAVE_CHR_NAME_SLOTS: u32 = 18;
/// The dictionaries the team menus and the techniques use (`Native_MacroDicText`'s first argument).
pub const DICT_PLAYERS: u32 = 26;
pub const DICT_TECHS: u32 = 27;
/// The longest name copied.
pub const MAX_NAME: usize = 64;

/// Reads party/aeon character `id`'s custom name from the save (`0x01132ddc + id * 0x14`), `None` if out of range
/// or unmapped.
fn save_chr_name<S: Source>(src: &S, id: u32) -> Option<Vec<u8>> {
    if id >= SAVE_CHR_NAME_SLOTS {
        return None;
    }
    let at = SAVE_CHR_NAMES.wrapping_add(id * SAVE_CHR_NAME_STRIDE);
    let mut out = Vec::new();
    for i in 0..SAVE_CHR_NAME_STRIDE {
        let c: u8 = rd(src, at.wrapping_add(i))?;
        if c == 0 {
            return Some(out);
        }
        out.push(c);
    }
    Some(out)
}

/// Entry `entry` of macro dictionary `dict` (`Native_MacroDicText(dict, entry)`): the game-encoded bytes up to
/// their 00, `None` when the dictionary isn't loaded or the entry isn't readable. Expands party-character name
/// codes `[0x13, 0x30 + id]` (Tidus and Wakka in dictionary 26) from `SAVE_CHR_NAMES`.
pub fn dictionary_text<S: Source>(src: &S, dict: u32, entry: u32) -> Option<Vec<u8>> {
    if !(19..=34).contains(&dict) || entry > 0x3ff {
        return None;
    }
    let table: u32 = rd(src, MACRO_DIC)?;
    if table == 0 {
        return None;
    }
    let section: u32 = rd(src, table.wrapping_sub(0x4c).wrapping_add(dict * 4))?;
    if section == 0 {
        return None;
    }
    let first: u16 = rd(src, section)?;
    if u32::from(first) / 4 <= entry {
        return None;
    }
    let off: u16 = rd(src, section.wrapping_add(entry * 4))?;
    let at = section.wrapping_add(u32::from(off));
    let mut out = Vec::new();
    let mut i = 0u32;
    while (i as usize) < MAX_NAME {
        let c: u8 = rd(src, at.wrapping_add(i))?;
        if c == 0 {
            return Some(out);
        }
        if c == 0x13 {
            let arg: u8 = rd(src, at.wrapping_add(i + 1))?;
            i += 2;
            if arg >= 0x30
                && let Some(chr) = save_chr_name(src, u32::from(arg - 0x30))
            {
                let room = MAX_NAME.saturating_sub(out.len());
                out.extend_from_slice(&chr[..chr.len().min(room)]);
                continue;
            }
            if out.len() + 2 <= MAX_NAME {
                out.push(c);
                out.push(arg);
            }
            continue;
        }
        out.push(c);
        i += 1;
    }
    Some(out)
}

/// Fast-path flag: false while no match runs, so the observer and ABI stay lock-free.
static ACTIVE: AtomicBool = AtomicBool::new(false);

fn newest() -> &'static Mutex<BlitzState> {
    static STATE: OnceLock<Mutex<BlitzState>> = OnceLock::new();
    STATE.get_or_init(|| Mutex::new(BlitzState::default()))
}

/// The players' and techniques' names, read at the update boundary while the dictionary is loaded (lane B180).
#[derive(Default)]
struct Names {
    /// `g_MacroDic`'s first table when these were read; a new table (a language switch, a reload) reads again.
    table: u32,
    /// Tidus's raw save name slot (`SAVE_CHR_NAMES`, 20 bytes): if renamed or another save loads, refresh too.
    tidus: [u8; SAVE_CHR_NAME_STRIDE as usize],
    players: Vec<Vec<u8>>,
    techs: Vec<Vec<u8>>,
}

/// The entries read per dictionary: the 60 blitzball players (dict 26) and the 61 techniques plus
/// team names 70..=75 and "Free" 76 (dict 27, lane B384).
const PLAYER_NAME_ENTRIES: u32 = 64;
const TECH_NAME_ENTRIES: u32 = 80;

fn names() -> &'static Mutex<Names> {
    static NAMES: OnceLock<Mutex<Names>> = OnceLock::new();
    NAMES.get_or_init(|| Mutex::new(Names::default()))
}

/// Set by [`request_names`] (any thread), cleared by the update-boundary observer once it has read the names.
static NAMES_WANTED: AtomicBool = AtomicBool::new(false);

/// Asks the game thread to read the players' and techniques' names at its next update boundary, also outside a
/// match (API 25's competition scorers on the field). Never reads game memory itself: `MacroDic_Load` (boot,
/// language load) sets `g_MacroDic` before it fills the 16 section pointers, so only the boundary, where the game
/// thread is between updates, sees a whole dictionary.
pub fn request_names() {
    NAMES_WANTED.store(true, Ordering::Release);
}

/// Reads both dictionaries again when the loaded table or Tidus's custom name moved: zero allocation otherwise.
/// Call only on the game thread at the update boundary.
fn refresh_names<S: Source>(src: &S) {
    let mut cache = names().lock().unwrap_or_else(PoisonError::into_inner);
    refresh_names_into(&mut cache, src);
}

fn refresh_names_into<S: Source>(cache: &mut Names, src: &S) {
    let table: u32 = rd(src, MACRO_DIC).unwrap_or(0);
    let mut tidus = [0u8; SAVE_CHR_NAME_STRIDE as usize];
    let _ = src.read(SAVE_CHR_NAMES, &mut tidus);
    if table == 0 || (table == cache.table && tidus == cache.tidus) {
        return;
    }
    let players: Vec<Vec<u8>> = (0..PLAYER_NAME_ENTRIES).map(|e| dictionary_text(src, DICT_PLAYERS, e).unwrap_or_default()).collect();
    let techs: Vec<Vec<u8>> = (0..TECH_NAME_ENTRIES).map(|e| dictionary_text(src, DICT_TECHS, e).unwrap_or_default()).collect();
    // a dictionary still loading reads empty: try again on the next update (both must be whole, or a half-filled
    // table would be kept under its final key and never read again)
    if players.iter().all(Vec::is_empty) || techs.iter().all(Vec::is_empty) {
        return;
    }
    *cache = Names { table, tidus, players, techs };
}

/// Copies entry `entry` of dictionary `dict` ([`DICT_PLAYERS`] or [`DICT_TECHS`]) into `out` (with a closing 0
/// when `out` has room for `len + 1` bytes), returning its length or 0 when not read. Zero heap allocation.
pub fn copy_name(dict: u32, entry: u32, out: Option<&mut [u8]>) -> usize {
    let cache = names().lock().unwrap_or_else(PoisonError::into_inner);
    let list = match dict {
        DICT_PLAYERS => &cache.players,
        DICT_TECHS => &cache.techs,
        _ => return 0,
    };
    let Some(bytes) = list.get(entry as usize).filter(|n| !n.is_empty()) else {
        return 0;
    };
    if let Some(buf) = out
        && buf.len() > bytes.len()
    {
        buf[..bytes.len()].copy_from_slice(bytes);
        buf[bytes.len()] = 0;
    }
    bytes.len()
}

/// Clears the cached match on game stop.
pub fn reset() {
    ACTIVE.store(false, Ordering::Release);
    *newest().lock().unwrap_or_else(PoisonError::into_inner) = BlitzState::default();
    *names().lock().unwrap_or_else(PoisonError::into_inner) = Names::default();
    NAMES_WANTED.store(false, Ordering::Release);
    crate::blitz_scorers::reset();
    crate::blitz_tech_menu::reset();
}

/// Whether a match (or the team menus) ran on the newest game update.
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
        if NAMES_WANTED.swap(false, Ordering::AcqRel) {
            let _ = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| refresh_names(&arena)));
        }
        if rd::<u8, Arc<Arena>>(&arena, BLTZ_FLAG).unwrap_or(0) == 0 {
            if ACTIVE.swap(false, Ordering::AcqRel) {
                *newest().lock().unwrap_or_else(PoisonError::into_inner) =
                    BlitzState { update: snap.update, ..BlitzState::default() };
            }
            crate::blitz_scorers::clear(snap.update);
            crate::blitz_tech_menu::clear(snap.update);
            return;
        }
        let (s, sc, tm) = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            let mut state = read(&arena, snap.update);
            if (state.flags & FLAG_ACTIVE) != 0 {
                state.techcopy = crate::blitz_techcopy::counts();
            }
            if (state.flags & (FLAG_ACTIVE | FLAG_SETUP)) != 0 {
                refresh_names(&arena);
            }
            let scorers = crate::blitz_scorers::read(&arena, &state);
            let tech_menu = crate::blitz_tech_menu::read(&arena, &state);
            (state, scorers, tech_menu)
        }))
        .unwrap_or_else(|_| {
            (
                BlitzState { update: snap.update, ..BlitzState::default() },
                crate::blitz_scorers::BlitzScorers { update: snap.update, ..Default::default() },
                crate::blitz_tech_menu::BlitzTechMenu { update: snap.update, ..Default::default() },
            )
        });
        let active = (s.flags & (FLAG_ACTIVE | FLAG_SETUP)) != 0;
        *newest().lock().unwrap_or_else(PoisonError::into_inner) = s;
        ACTIVE.store(active, Ordering::Release);
        crate::blitz_scorers::store(sc);
        crate::blitz_tech_menu::store(tm);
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

    /// Points variable `n` (`layout`'s own number) at `storage` + `off`, `kind`, `length` elements.
    fn desc(f: &Fake, n: u32, kind: u32, storage: u32, off: u32, length: u16) {
        let d = BLOCK + TABLE_OFF + n * var::SIZE;
        f.u32(d, (kind << 28) | (storage << 25) | off);
        f.u16(d + var::LENGTH, length);
    }

    const ST4_OFF: u32 = 0x0001_c2c0;
    const CHRS: u32 = 0x0700_0000;
    const CTX: u32 = 0x0800_0000;
    const MSGS: u32 = 0x0800_1000;
    const REC: u32 = 0x0800_2000;

    /// Tidus (player 0) in slot 0 holds the ball with `hp` HP; he has Jecht Shot (1), Sphere Shot (3) and the pass
    /// tech 14 equipped; the plain pass costs him 10, the plain shot 20.
    fn with_holder(f: &Fake, hp: i32, barred: u16) {
        let st6 = BLOCK + ST6_OFF;
        f.put(st6 + 0x10 * v::HOLDER, &[0]);
        desc(f, v::HP, var::I32, 6, 0x4000, 16);
        desc(f, v::PASS_COST, var::I32, 6, 0x4100, 16);
        desc(f, v::SHOOT_COST, var::I32, 6, 0x4200, 16);
        desc(f, v::PLAYER, var::U8, 6, 0x4300, 16);
        desc(f, v::BARRED, var::U16, 6, 0x4400, 16);
        desc(f, v::PASS_CANDIDATES, var::U8, 6, 0x4500, 4);
        desc(f, v::TECH_COST, var::I32, 4, 0x1_daa4, 61);
        desc(f, v::EQUIPPED, var::U8, 0, 0x1266, 300);
        desc(f, v::EQUIPPED_COUNT, var::U8, 0, 0x1392, 60);
        f.put(st6 + 0x4000, &hp.to_le_bytes());
        f.put(st6 + 0x4100, &10i32.to_le_bytes());
        f.put(st6 + 0x4200, &20i32.to_le_bytes());
        f.put(st6 + 0x4300, &[0]);
        f.u16(st6 + 0x4400, barred);
        f.put(st6 + 0x4500, &[1, 2, 3, 4]);
        f.u32(BLOCK + 0x200 + header::STORAGE4, ST4_OFF);
        let costs: [i32; 61] = core::array::from_fn(|i| if i == 1 { 120 } else if i == 3 { 90 } else { 40 });
        for (i, c) in costs.iter().enumerate() {
            f.put(BLOCK + ST4_OFF + 0x1_daa4 + 4 * i as u32, &c.to_le_bytes());
        }
        f.put(SAVE + 0x1266, &[1, 3, 14, 0, 0]);
        f.put(SAVE + 0x1392, &[3]);
    }

    /// Window 0 shows message `msg` with its cursor on row `row` (of 4).
    fn with_window(f: &Fake, msg: u32, row: i8) {
        f.put(MSG_BANK, &[0]);
        f.u32(MSG_CONTEXT, CTX);
        f.u32(CTX + 0x34, MSGS);
        for i in 0..MAX_MESSAGES {
            f.u16(MSGS + i * 8, 0x800 + 0x10 * i as u16);
        }
        f.u16(MSG_WINDOWS + 0x14, 2);
        f.u32(MSG_WINDOWS + 8, MSGS + 0x800 + 0x10 * msg);
        f.u32(MSG_TABLE, REC);
        f.put(REC + 2, &[(2 + row) as u8, 0, 2, 6]);
    }

    #[test]
    fn the_pass_menu_names_the_swimmer_its_cursor_is_on() {
        let f = fake(Layout::First, b"bl/bltz0000");
        with_holder(&f, 500, 0);
        with_window(&f, msg::PASS_FIRST, 2);
        let s = read(&f, 1);
        assert_eq!(s.window_msg[0], 42);
        assert_ne!(s.flags & FLAG_PASS_MENU, 0);
        assert_eq!(s.pass_candidates, [1, 2, 3, 4]);
        assert_eq!((s.pass_cursor, s.pass_target), (2, 3));
        // the Action Commands up instead: no pass target
        with_window(&f, 20, 0);
        let s = read(&f, 2);
        assert_eq!(s.flags & (FLAG_PASS_MENU | FLAG_ACTION_MENU), FLAG_ACTION_MENU);
        assert_eq!(s.pass_target, 0xff);
        // an opponent holds it: the menus are the AI's, never ours
        f.put(BLOCK + ST6_OFF + 0x10 * v::HOLDER, &[9]);
        with_window(&f, msg::PASS_FIRST, 1);
        let s = read(&f, 3);
        assert_eq!(s.flags & (FLAG_PASS_MENU | FLAG_ACTION_MENU), 0);
        assert_eq!(s.pass_target, 0xff);
    }

    #[test]
    fn the_holders_techniques_carry_the_games_costs_and_gates() {
        let f = fake(Layout::First, b"bl/bltz0000");
        // 119 HP: Jecht Shot costs 120 + 20, Sphere Shot 90 + 20, the pass tech 40 + 10 (owner report 1902)
        with_holder(&f, 119, 0);
        let s = read(&f, 1);
        assert_eq!((s.holder_hp, s.pass_base, s.shoot_base, s.tech_count), (119, 10, 20, 3));
        assert_eq!(s.techs[0], (1, TECH_SHOOT, 140));
        assert_eq!(s.techs[1], (3, TECH_SHOOT | TECH_AFFORDABLE, 110));
        assert_eq!(s.techs[2], (14, TECH_PASS | TECH_AFFORDABLE, 50));
        // barred from shooting techniques (4 and up), not from passing ones (under 64)
        with_holder(&f, 500, 4);
        let s = read(&f, 2);
        assert_eq!(s.techs[0].1 & TECH_AFFORDABLE, 0);
        assert_eq!(s.techs[1].1 & TECH_AFFORDABLE, 0);
        assert_ne!(s.techs[2].1 & TECH_AFFORDABLE, 0);
        assert_eq!(s.barred, 4);
        // nothing equipped
        f.put(SAVE + 0x1392, &[0]);
        assert_eq!(read(&f, 3).tech_count, 0);
    }

    #[test]
    fn every_swimmer_faces_as_its_character_does() {
        let f = fake(Layout::First, b"bl/bltz0000");
        f.u32(CHR_ARRAY, CHRS);
        f.u32(CHR_COUNT, 40);
        for slot in 0..16u32 {
            let w = WORK + (2 + slot) * 0xb58;
            let chr = CHRS + slot * CHR_SIZE;
            f.u32(w + worker::CHAR_HANDLE, chr);
            f.f32(chr + crate::heading::ROT, 0.1 * slot as f32);
        }
        // slot 5's handle points between characters, slot 6's angle isn't finite
        f.u32(WORK + 7 * 0xb58 + worker::CHAR_HANDLE, CHRS + 5 * CHR_SIZE + 4);
        f.f32(CHRS + 6 * CHR_SIZE + crate::heading::ROT, f32::NAN);
        let s = read(&f, 1);
        assert_eq!(s.yaw_mask, !((1u16 << 5) | (1 << 6)));
        assert!((s.yaw[3] - 0.3).abs() < 1e-6);
        assert_eq!(s.yaw[5], 0.0);
    }

    #[test]
    fn the_team_menus_read_stats_players_and_marks() {
        assert_eq!(Layout::of_event(b"bl/bltz0200"), None, "not a match: minigames keep ignoring it");
        assert_eq!(Layout::of_any_event(b"bl/bltz0200"), Some(Layout::SetUp));
        let f = fake(Layout::SetUp, b"bl/bltz0200");
        let st6 = BLOCK + ST6_OFF;
        for (k, &n) in setup::STATS.iter().enumerate() {
            desc(&f, n, var::I32, 6, 0x5000 + 0x40 * k as u32, 16);
            for slot in 0..16u32 {
                f.put(st6 + 0x5000 + 0x40 * k as u32 + 4 * slot, &((k as i32 + 1) * 10 + slot as i32).to_le_bytes());
            }
        }
        desc(&f, setup::PLAYER, var::I32, 6, 0x3f4, 16);
        for slot in 0..16u32 {
            f.put(st6 + 0x3f4 + 4 * slot, &(slot as i32 + 30).to_le_bytes());
        }
        desc(&f, setup::MARKS, var::U8, 0, 0x1455, 16);
        f.put(SAVE + 0x1455, &[255, 9, 255, 255, 255, 255]);
        desc(&f, setup::MARKER, var::I32, 6, 0x360, 1);
        f.put(st6 + 0x360, &1i32.to_le_bytes());
        let s = read(&f, 4);
        assert_eq!(s.flags, FLAG_SETUP);
        assert_eq!(setup::STATS[0], 60, "bltz0200 HP is v60 (v62 is next EXP)");
        assert_eq!(s.setup_stats[0][0], 10, "HP of slot 0");
        assert_eq!(s.setup_stats[2][7], 37, "EN of slot 7");
        assert_eq!(s.setup_stats[3][12], 52, "AT of slot 12");
        assert_eq!((s.players[0], s.players[15]), (30, 45));
        assert_eq!((s.marks[0], s.marks[1]), (255, 9));
        assert_eq!(s.marker, 1);
        // no match fields in the team menus
        assert_eq!((s.holder, s.slot_mask, s.tech_count), (0xff, 0, 0));
        let b = encode(&s);
        assert_eq!(u16::from_le_bytes([b[12], b[13]]), FLAG_SETUP);
        assert_eq!(b[488], 1);
        assert_eq!((b[492], b[509]), (30, 9));
        let at = 524 + 2 * (2 * SLOTS + 7);
        assert_eq!(i16::from_le_bytes([b[at], b[at + 1]]), 37);
    }

    #[test]
    fn dictionary_text_reads_the_games_section() {
        let f = Fake::default();
        let table = 0x0900_0100;
        let section = 0x0900_1000;
        f.u32(MACRO_DIC, table);
        f.u32(table - 0x4c + 26 * 4, section);
        // two entries: offsets at +0 and +4 (the hiragana halves at +2 and +6)
        f.u16(section, 8);
        f.u16(section + 4, 12);
        f.put(section + 8, &[0x50, 0x51, 0]);
        f.put(section + 12, &[0x52, 0]);
        assert_eq!(dictionary_text(&f, 26, 0), Some(vec![0x50, 0x51]));
        assert_eq!(dictionary_text(&f, 26, 1), Some(vec![0x52]));
        assert_eq!(dictionary_text(&f, 26, 2), None, "past the section's entries");
        assert_eq!(dictionary_text(&f, 27, 0), None, "a dictionary not loaded");
        assert_eq!(dictionary_text(&f, 99, 0), None);
    }

    #[test]
    fn dictionary_text_expands_tidus_and_wakka_from_save_names() {
        let f = Fake::default();
        let table = 0x0900_0100;
        let section = 0x0900_1000;
        f.u32(MACRO_DIC, table);
        f.u32(table - 0x4c + 26 * 4, section);
        // entries 0 (Tidus: [0x13, 0x30]) and 1 (Wakka: [0x13, 0x34]), as macrodic.dcp stores them
        f.u16(section, 8);
        f.u16(section + 4, 12);
        f.put(section + 8, &[0x13, 0x30, 0]);
        f.put(section + 12, &[0x13, 0x34, 0]);
        f.put(SAVE_CHR_NAMES, &[0x64, 0x78, 0x73, 0x84, 0x82, 0]);
        f.put(SAVE_CHR_NAMES + 4 * SAVE_CHR_NAME_STRIDE, &[0x67, 0x70, 0x7a, 0x7a, 0x70, 0]);
        assert_eq!(dictionary_text(&f, 26, 0), Some(vec![0x64, 0x78, 0x73, 0x84, 0x82]));
        assert_eq!(dictionary_text(&f, 26, 1), Some(vec![0x67, 0x70, 0x7a, 0x7a, 0x70]));
    }

    /// `MacroDic_Load` sets `g_MacroDic` before it writes the 16 section pointers: a read in between (players
    /// filled, techniques still 0) must not be kept under the new table, or the techniques never read again.
    #[test]
    fn names_refuse_a_half_loaded_dictionary_and_read_it_once_whole() {
        let f = Fake::default();
        let table = 0x0900_0100;
        let players = 0x0900_1000;
        let techs = 0x0900_2000;
        f.u32(MACRO_DIC, table);
        f.u32(table - 0x4c + DICT_PLAYERS * 4, players);
        f.u32(table - 0x4c + DICT_TECHS * 4, 0);
        f.u16(players, 4);
        f.put(players + 4, &[0x50, 0]);
        let mut cache = Names::default();
        refresh_names_into(&mut cache, &f);
        assert_eq!(cache.table, 0, "half-loaded dictionary kept");
        f.u32(table - 0x4c + DICT_TECHS * 4, techs);
        f.u16(techs, 4);
        f.put(techs + 4, &[0x60, 0]);
        refresh_names_into(&mut cache, &f);
        assert_eq!(cache.table, table);
        assert_eq!(cache.players[0], vec![0x50]);
        assert_eq!(cache.techs[0], vec![0x60]);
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
        // v2: nothing set reads as none
        assert_eq!((b[384], b[385] as i8), (0xff, -1));
        assert_eq!(&b[386..390], &[0xff; 4]);
        assert_eq!(b[488], 0xff);
        assert_eq!(&b[780..788], &[0xff; 8]);
        // lane B283: no auto Tech Copy counts in a record read outside the observer
        assert!(b[788..796].iter().all(|&x| x == 0));
        assert_eq!((b[796], b[797], b[798], b[799]), (0, 0xff, 0, 0));
    }

    /// Lane B362: `v95` per slot is 16 entries (the fake gives the other variables one).
    fn with_sleep(f: &Fake, layout: Layout, ticks: &[u16; SLOTS]) {
        let d = BLOCK + TABLE_OFF + layout.number(v::SLEEP).unwrap_or(0) * var::SIZE;
        f.u32(d, (var::U16 << 28) | (6u32 << 25) | 0x4600);
        f.u16(d + var::LENGTH, 16);
        for (slot, t) in (0u32..).zip(ticks.iter()) {
            f.u16(BLOCK + ST6_OFF + 0x4600 + 2 * slot, *t);
        }
    }

    #[test]
    fn a_sleeping_swimmer_is_read_and_encoded_per_slot() {
        let f = fake(Layout::First, b"bl/bltz0000");
        let mut ticks = [0u16; SLOTS];
        ticks[1] = 800;
        ticks[9] = 1;
        with_sleep(&f, Layout::First, &ticks);
        let s = read(&f, 3);
        for (slot, &status) in s.status.iter().enumerate() {
            let asleep = u8::from(slot == 1 || slot == 9);
            assert_eq!(status, STATUS_ASLEEP * asleep, "slot {slot}");
        }
        assert_eq!(s.sleep[1], 800);
        assert_eq!(s.sleep[9], 1);
        assert_eq!(s.sleep[0], 0);
        let b = encode(&s);
        assert_eq!(&b[800..816], &[0, 1, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0]);
        assert_eq!(&b[816..820], &[0, 0, 0x20, 0x03]); // slot 0 awake, slot 1 at 800
        assert_eq!(&b[834..836], &[1, 0]); // slot 9 at its last tick
    }

    #[test]
    fn a_later_match_reads_sleep_from_its_own_numbering() {
        assert_eq!(Layout::Later.number(95), Some(94));
        let f = fake(Layout::Later, b"bl/bltz0002");
        let mut ticks = [0u16; SLOTS];
        ticks[3] = 777;
        with_sleep(&f, Layout::Later, &ticks);
        let s = read(&f, 5);
        assert_ne!(s.flags & FLAG_LATER_MATCH, 0);
        assert_eq!((s.status[3], s.sleep[3]), (STATUS_ASLEEP, 777));
        assert_eq!((s.status[4], s.sleep[4]), (0, 0));
    }

    #[test]
    fn the_tutorial_has_no_sleep() {
        let f = fake(Layout::Tutorial, b"bl/bltz0005");
        assert_eq!(Layout::Tutorial.number(95), None);
        let s = read(&f, 9);
        assert_ne!(s.flags & FLAG_TUTORIAL, 0);
        assert_eq!(s.status, [0; SLOTS]);
        assert_eq!(s.sleep, [0; SLOTS]);
    }

    #[test]
    fn sleep_i32_descriptor_clamps_negative_and_overflow() {
        // Shipped bltz0000/bltz0002 declare v95/v94 as i32[16] in storage 6.
        let f = fake(Layout::First, b"bl/bltz0000");
        desc(&f, v::SLEEP, var::I32, 6, 0x4700, 16);
        let values: [i32; SLOTS] = [-5, 0, 1, 800, 1500, 0, 0, 0, -1, 42, 0, 0, 0, 800, 0, 0];
        for (slot, val) in (0u32..).zip(values.iter()) {
            f.put(BLOCK + ST6_OFF + 0x4700 + 4 * slot, &val.to_le_bytes());
        }
        let s = read(&f, 11);
        assert_eq!((s.status[0], s.sleep[0]), (0, 0), "negative clamps to awake");
        assert_eq!((s.status[1], s.sleep[1]), (0, 0));
        assert_eq!((s.status[2], s.sleep[2]), (STATUS_ASLEEP, 1));
        assert_eq!((s.status[3], s.sleep[3]), (STATUS_ASLEEP, 800));
        assert_eq!((s.status[4], s.sleep[4]), (STATUS_ASLEEP, 800), "above 800 clamps to 800");
        assert_eq!((s.status[8], s.sleep[8]), (0, 0));
        assert_eq!((s.status[9], s.sleep[9]), (STATUS_ASLEEP, 42));
        assert_eq!((s.status[13], s.sleep[13]), (STATUS_ASLEEP, 800));
    }
}
