// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane R1, fx-remaster). The footstep sound table follows ffx-rust's
// crates/ffx-sound/src/snd.rs at 0bdfabe4 (MIT OR Apache-2.0).

//! Game events for recreated effects, and which effect draws they own.
//!
//! FFXU replaces some of the game's effects with its own (the pyreflies of a
//! dying fiend, the dust of a step on sand). It needs to know **when** the
//! game starts one, and **which draws** of the effect capture
//! (`ffx_host::vfx`) are the game's own version, so the classic draws can be
//! hidden while the replacement plays. Both come from hooks on the game's
//! own functions (`Table::chain`): the hooks only read the game's memory and
//! always run the rest of the chain, so the game runs the same with them.
//!
//! - **A footstep.** `Ch_Sound`'s step events call `SndKickFoot(kind, party,
//!   kick, variation)` (`0x008866b0`: the step's sound) and then
//!   `Ch_SoundFootEffect` (`0x008338d0`), which calls
//!   `op_et_bindeff2_walk(chr, foot, 0, 0)` (`0x007fb740`) with the address
//!   of the lower foot's position (ffx-rust's chara.md, `ffx_chara::attach`).
//!   The event carries the character, the foot's position, the step sound
//!   (its kind and sound id) and the character's map id word (`+0x828`: what
//!   the ground under it says).
//! - **The walk effect's draws.** Inside `op_et_bindeff2_walk` the game makes
//!   one unit with `opus_osu_set_0080b520` (`0x0080b520`); that unit and the
//!   units it makes (their parent index, `u16 +0x1c`) are the walk effect.
//! - **A death.** `MsDeathEffectStart(i, kind)` starts actor `i`'s death
//!   effect with `op_et_eff(owner, 0, part, id)` (`0x007fc2e0`), `id =
//!   MsGetEffID(+0xe1e, group, i)` and part 0x29-0x2c or 0x39 (ffx-rust's
//!   `ffx_battle::death`). ffx-rust's `MsSetDeath` calls its own port of
//!   `MsDeathEffectStart` directly, so the hook is on `op_et_eff`, the call
//!   that goes back into the game, and the death is told by its arguments
//!   ([`death_of`]). Every unit of the effect carries the index of its
//!   `g_EtEff` record (`u16 +0x14`), whose first word is the id.
//!
//! **Which draws.** The units are the 0x100-byte parts of `g_OpusBattle`
//! (`[+0x20]`, `u16 +0x34` of them). An op-system draw's instance key is
//! `(0, hi)` (effects-draw.md, "Instance keys and makers"): `hi` is a unit,
//! or a 0x50-byte draw record whose `+0x4c` is its unit's index. A unit with
//! particles runs a ppp part (`op_part_init`: `unit +0xbc`), and a particle
//! draw's key is `(program, object)` with the object in that part's list.
//!
//! Seen on the Steam build (2026-12-04, developer save 7 and battle
//! (3, 0, 0), `FFXU_FX_TRACE=1`): each step on Besaid's beach makes one walk
//! unit whose records draw 4-vertex additive quads for about 20 updates; a
//! fiend's death (kind 3, part 0x2a) owns about 65 additive particle draws
//! an update for about 4 seconds.

use std::collections::{HashMap, VecDeque};
use std::sync::atomic::{AtomicU32, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_host::arena::Arena;
use ffx_host::exec::{Exec, Next, Shared};
use ffx_host::table::{Args, Link, Ret, Table};

/// `SndKickFoot(kind, party, kick, variation)`.
const SND_KICK_FOOT: u32 = 0x0088_66b0;
/// `op_et_bindeff2_walk(chr, foot, 0, 0)`.
const OP_ET_BINDEFF2_WALK: u32 = 0x007f_b740;
/// `opus_osu_set_0080b520(set, src, ptr, list, _)`: the new unit in `eax`.
const OPUS_OSU_SET: u32 = 0x0080_b520;
/// `op_et_eff(oef, group, part, id)`: starts an effect unit. The ported
/// `MsDeathEffectStart` (`0x0079e3d0`) is called by ffx-rust's own
/// `MsSetDeath` without going through the function table, so the death is
/// taken from the call it makes into the game.
const OP_ET_EFF: u32 = 0x007f_c2e0;
/// The battle's effect object (`MsDeathEffectStart`'s `oef`).
const BTL_EFFECT_OWNER: u32 = 0x0112_a95c;

/// `g_TkSndFootKickStay`: nonzero selects the "kick stay" sound tables.
const FOOT_KICK_STAY: u32 = 0x0132_ff4c;
/// `g_ChrArray`'s count and pointer; 0x880 bytes a character.
const CHR_COUNT: u32 = 0x023c_44e0;
const CHR_ARRAY: u32 = 0x023c_44e4;
const CHR_SIZE: u32 = 0x880;
/// A character's position (`f32` x, y, z) and its map id word.
const CHR_POS: u32 = 0x00c;
const CHR_PID: u32 = 0x828;
/// A character's motion type and flags (`Ch_IdGetEffectTable`).
const CHR_MOTION_TYPE: u32 = 0x186;
const CHR_FLAGS: u32 = 0x194;
/// `g_ChrIdEffectTable` and the index of its current set of four.
const ID_EFFECT_TABLE: u32 = 0x0130_1af8;
const ID_EFFECT_TABLE_INDEX: u32 = 0x0130_1b00;
/// The battle actors (`MsGetChrTop`): 0x1f of 0xf90 bytes.
const BTL_CHR_TOP: u32 = 0x0113_34d4;
const BTL_ACTORS: u32 = 0x1f;
const BTL_ACTOR_SIZE: u32 = 0xf90;
/// Monster battle actor slots (`0x14..0x1c`) and their `BtlChr` fields (`ffx_battle::death`).
const FIRST_MONSTER: u32 = 0x14;
const MONSTER_SLOTS: usize = 8;
const BTL_PRESENT: u32 = 0x010;
const BTL_DEATH_PATTERN: u32 = 0x3f5;
const BTL_DEATH_EFFECT_STARTED: u32 = 0x3f7;
const BTL_DEATH_LOOK: u32 = 0x701;
const BTL_DEATH_KIND: u32 = 0x702;
const BTL_KO_STATE: u32 = 0xdcc;
const BTL_ESCAPED: u32 = 0xdcd;
/// `END_FORCED` (`ffx_battle::menu`): the battle's end as a monster's script forces it
/// (`Native_7034_BtlSetEndForced`), 0 while it runs on. A boss whose death entry forces the
/// end (the Oblitzerator, Chocobo Eater, Sin, Tanker, the Magus sisters) stays on the field
/// for the cutscene that follows: it is neither faded nor given pyreflies.
const BTL_END_FORCED: u32 = 0x0112_c9f1;
/// `MsBattleProcess_Status`'s step (`ffx_battle::state::STATUS`): 1 while the battle runs, 2 once
/// its end is known, 0x17 waiting on sound, 0x18 and on closing. The game's own end
/// (`end_wait`, 0x17) also writes [`BTL_END_FORCED`] (the end status, 2 or 4 on a victory), after
/// it moves this to 0x18. A script's `BtlSetEndForced` writes it before (status 1 or 2).
const BTL_PROCESS_STATUS: u32 = 0x0112_a8e0;
/// The first [`BTL_PROCESS_STATUS`] step of the game's own end write.
const BTL_END_CLOSING: u8 = 0x18;
/// How many updates after a boss's KO the fallback waits for its death entry to force the
/// battle's end before it reports the death (the entry runs with the KO, in the same few updates).
const BOSS_DEATH_WAIT: u32 = 6;
/// `BtlChr + 0xe90`: active Firestrike (`part 0x3c`, `id_group 0x0d`) effect id started by
/// `MsSetWeaponEffectAttribute` (`0x0079ed40`) and cleared by `MsResetWeaponEffectAttribute`.
const BTL_WEAPON_FIRE_EFF: u32 = 0xe90;
/// `g_OpusBattle`: `+0x20` its units (0x100 bytes each), `u16 +0x34` how many.
const OPUS_BATTLE: u32 = 0x012a_40c0;
const UNIT_SIZE: u32 = 0x100;
/// An op draw record's unit index (seen: Besaid's walk dust, records at
/// `0x0113fe30` on, `+0x4c` 0x12 for the walk's unit 0x12).
const RECORD_UNIT: u32 = 0x4c;
/// A unit's ppp part (`op_part_init`), and those parts: 257 of 0x80 bytes.
const UNIT_PART: u32 = 0xbc;
const OP_PARTS: u32 = 0x012e_a070;
const OP_PART_COUNT: u32 = 0x100;
const OP_PART_SIZE: u32 = 0x80;
/// `g_EtEff`: 512 records of 0x20 bytes, the effect's id first.
const ET_EFF: u32 = 0x012a_4100;
const ET_EFFS: u32 = 512;

/// Event kinds.
pub const EVENT_FOOT: u32 = 1;
pub const EVENT_DEATH: u32 = 2;
/// Owner kinds, in an owner word's top byte (`fxowner` has 1 and 2).
pub const KIND_WALK: u32 = 3;
pub const KIND_DEATH: u32 = 4;
/// Lane B161: continuous Firestrike (`part 0x3c`) fire on an equipped battle weapon (`BtlChr + 0xe90`).
pub const KIND_WEAPON_FIRE: u32 = 5;
/// Hooks installed ([`hooks`]).
pub const HOOK_KICK: u32 = 1;
pub const HOOK_WALK: u32 = 2;
pub const HOOK_UNIT: u32 = 4;
pub const HOOK_DEATH: u32 = 8;
/// A step without a step sound (the battle's step sound 6).
pub const NO_SOUND: u32 = 0xff;

/// One event, 48 bytes on the wire ([`Event::encode`]).
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub struct Event {
    /// [`EVENT_FOOT`] or [`EVENT_DEATH`].
    pub kind: u32,
    /// The update it happened in: the snapshot after it has `update + 1`.
    pub update: u32,
    /// The character's slot (the snapshot's `Actor::slot`), -1 unknown.
    pub slot: i32,
    /// The character's id (`u16 +0`).
    pub id: u32,
    /// Foot: the step sound's kind (`SndKickFoot`'s, [`NO_SOUND`] none).
    /// Death: the battle actor's index.
    pub a: u32,
    /// Foot: the step's sound id (0 none). Death: the death kind (2-5 the
    /// four fades, 7 shattering, 8 a fade without sound).
    pub b: u32,
    /// Foot: the character's map id word. Death: the effect's id.
    pub c: u32,
    /// Foot: `Ch_IdGetEffectTable` in the low byte, then the kick, the
    /// variation and the party slot. Death: 0.
    pub d: u32,
    /// Foot: the foot's position. Death: the character's. Field space.
    pub position: [f32; 3],
    /// The event's number since the boot, from 1: the low 16 bits are in
    /// the owner words of the draws the event's effect makes ([`owner`]).
    pub serial: u32,
}

impl Event {
    /// Bytes of one event.
    pub const SIZE: usize = 48;

    /// Twelve little-endian words: the eight fields, x, y, z and the serial.
    pub fn encode(&self, out: &mut Vec<u8>) {
        for w in [
            self.kind,
            self.update,
            self.slot.cast_unsigned(),
            self.id,
            self.a,
            self.b,
            self.c,
            self.d,
            self.position[0].to_bits(),
            self.position[1].to_bits(),
            self.position[2].to_bits(),
            self.serial,
        ] {
            out.extend_from_slice(&w.to_le_bytes());
        }
    }
}

/// `SndGetFootSepWork`'s table for a kind: its address and whether it has
/// four variations per party slot.
#[must_use]
pub const fn foot_table(kind: u32) -> (u32, bool) {
    match kind {
        1 => (0x0132_f790, true),
        2 => (0x0132_f990, false),
        3 => (0x0132_f9d0, false),
        4 => (0x0132_fa90, false),
        5 => (0x0132_f890, true),
        6 => (0x0132_fa10, false),
        7 => (0x0132_fa50, false),
        8 => (0x0132_fad0, true),
        9 => (0x0132_fbd0, true),
        10 => (0x0132_fdd0, false),
        11 => (0x0132_fe10, false),
        12 => (0x0132_fed0, false),
        13 => (0x0132_fcd0, true),
        14 => (0x0132_fe50, false),
        15 => (0x0132_fe90, false),
        _ => (0x0132_f690, true),
    }
}

/// The address of a step sound's slot (`SndGetFootSepWork(kind, party,
/// kick)`): the party clamps to 0..15, the kick to 0..3.
#[must_use]
pub const fn foot_slot(kind: u32, party: i32, kick: i32) -> u32 {
    let party = if party < 0 {
        0
    } else if party > 15 {
        15
    } else {
        party
    }
    .cast_unsigned();
    let (base, four) = foot_table(kind);
    if !four {
        return base + party * 4;
    }
    let kick = if kick < 0 {
        0
    } else if kick > 3 {
        3
    } else {
        kick
    }
    .cast_unsigned();
    base + (kick + party * 4) * 4
}

/// `MsGetEffID(group, a, b)`: `group & 0xfff` in the high half, then the low
/// bytes of `a` and `b`.
#[cfg(test)]
#[must_use]
pub const fn eff_id(group: u32, a: u32, b: u32) -> u32 {
    ((group & 0xfff) << 16) | ((a & 0xff) << 8) | (b & 0xff)
}

/// Whether `op_et_eff(oef, group, part, id)` is a death effect
/// (`MsDeathEffectStart`): the battle's effect object, group 0, an id of
/// `MsGetEffID(count, 4 or 0xf, actor)` and one of the death parts. Gives
/// the battle actor and the death kind (2-5 the four fades, parts
/// 0x29-0x2c; 7 shattering, part 0x39; kind 8 shares part 0x2c with 5).
#[must_use]
pub fn death_of(owner: u32, oef: u32, group: u32, part: u32, id: u32) -> Option<(u32, u32)> {
    let (actor, id_group) = (id & 0xff, (id >> 8) & 0xff);
    if owner == 0 || oef != owner || group != 0 || id >> 28 != 0 || actor >= BTL_ACTORS {
        return None;
    }
    match (part, id_group) {
        (0x29..=0x2c, 4) => Some((actor, part - 0x27)),
        (0x39, 0xf) => Some((actor, 7)),
        _ => None,
    }
}

/// An owner word: the kind in bits 24..32, the low 16 bits of the event's
/// serial in bits 8..24, and the character's slot (a walk) or the battle
/// actor (a death) in the low byte.
#[must_use]
pub const fn owner(kind: u32, serial: u32, n: u32) -> u32 {
    (kind << 24) | ((serial & 0xffff) << 8) | (n & 0xff)
}

/// The game's memory, read where it is mapped (0 elsewhere).
pub trait Read {
    fn bytes(&self, at: u32, out: &mut [u8]) -> bool;

    fn u8(&self, at: u32) -> u8 {
        let mut b = [0; 1];
        self.bytes(at, &mut b);
        b[0]
    }
    fn u16(&self, at: u32) -> u16 {
        let mut b = [0; 2];
        self.bytes(at, &mut b);
        u16::from_le_bytes(b)
    }
    fn u32(&self, at: u32) -> u32 {
        let mut b = [0; 4];
        self.bytes(at, &mut b);
        u32::from_le_bytes(b)
    }
    fn f32(&self, at: u32) -> f32 {
        f32::from_bits(self.u32(at))
    }
}

struct Live<'a>(&'a Arena);

impl Read for Live<'_> {
    fn bytes(&self, at: u32, out: &mut [u8]) -> bool {
        if at == 0 || !self.0.is_mapped(at, out.len()) {
            return false;
        }
        self.0.read_bytes(at, out);
        true
    }
}

/// The slot of the character at `chr` (its index in `g_ChrArray`), -1 when
/// it is not one.
fn slot_of(m: &impl Read, chr: u32) -> i32 {
    let base = m.u32(CHR_ARRAY);
    let count = m.u32(CHR_COUNT).min(256);
    if base == 0 || chr < base || !(chr - base).is_multiple_of(CHR_SIZE) {
        return -1;
    }
    let i = (chr - base) / CHR_SIZE;
    if i < count { i.cast_signed() } else { -1 }
}

/// `Ch_IdGetEffectTable(chr)`: 8 or 9 for motion type 2, else the entry of
/// the map id word's effect field in the current set.
fn effect_table(m: &impl Read, chr: u32) -> u32 {
    if m.u8(chr + CHR_MOTION_TYPE) == 2 {
        return (!(m.u32(chr + CHR_FLAGS) >> 29) & 1) | 8;
    }
    let e = (m.u32(chr + CHR_PID) >> 9) & 3;
    let set = i32::from(m.u8(ID_EFFECT_TABLE_INDEX).cast_signed()).cast_unsigned();
    u32::from(
        m.u8(ID_EFFECT_TABLE
            .wrapping_add(e)
            .wrapping_add(set.wrapping_mul(4))),
    )
}

/// The step sound `SndKickFoot` was last asked for.
#[derive(Debug, Clone, Copy)]
struct Kick {
    update: u32,
    kind: u32,
    party: u32,
    kick: u32,
    variation: u32,
    sound: u32,
}

/// A walk effect's first unit.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct WalkUnit {
    pub update: u32,
    /// The unit's address and its number (`u16 +0x1a`) when it was made.
    pub unit: u32,
    pub serial: u16,
    pub slot: i32,
    /// The footstep event's serial.
    pub event: u32,
}

/// A death effect started.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Death {
    pub update: u32,
    pub effect: u32,
    pub actor: u32,
    /// The death event's serial.
    pub event: u32,
}

/// An active Firestrike (`part 0x3c`) weapon effect read from `BtlChr[actor] + 0xe90`.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct WeaponFire {
    pub effect: u32,
    /// The wielding character's `g_ChrArray` slot (`0..254`), or `0xff` when unknown.
    pub slot: u32,
    /// Distinct non-zero 16-bit tag combining the effect's counter and battle actor index.
    pub serial: u32,
}

/// What the hooks have seen and not yet forgotten.
#[derive(Debug, Default)]
pub struct Seen {
    pub walks: VecDeque<WalkUnit>,
    pub deaths: VecDeque<Death>,
    pub weapon_fires: Vec<WeaponFire>,
}

impl Seen {
    /// Walk units are kept for 10 seconds of updates, deaths for 60.
    const WALK_UPDATES: u32 = 300;
    const DEATH_UPDATES: u32 = 1800;

    fn forget(&mut self, now: u32) {
        while self.walks.front().is_some_and(|w| {
            now.wrapping_sub(w.update) > Self::WALK_UPDATES || self.walks.len() > 64
        }) {
            self.walks.pop_front();
        }
        while self.deaths.front().is_some_and(|d| {
            now.wrapping_sub(d.update) > Self::DEATH_UPDATES || self.deaths.len() > 32
        }) {
            self.deaths.pop_front();
        }
    }
}

/// The owners of particle draws, remembered by draw key from one update to
/// the next.
///
/// A death effect's unit ends about four seconds after the death, and the
/// particles it made are drawn for a second or so more: their objects are no
/// longer in any unit's part, so [`PartObjects`] cannot name them (seen
/// 2026-12-04: of the 237 particle keys drawn without an owner after a
/// fiend's death, 209 had the death's owner until the update its unit ended).
/// A particle draw whose object is in no unit's part keeps the owner its key
/// had, as long as the key has been drawn with gaps of at most [`Kept::GAP`]
/// updates since (an object's address is used again by later effects, but not
/// while it is still being drawn). An object a live unit's part lists is that
/// unit's, owned or not: it never inherits a kept owner.
#[derive(Debug, Default)]
pub struct Kept {
    /// draw key -> (owner, the last update it was drawn in)
    keys: HashMap<u64, (u32, u32)>,
}

impl Kept {
    /// A key not drawn for this many updates is forgotten.
    const GAP: u32 = 2;

    /// The owner of the particle draw `key` in update `update`. `listed`: its
    /// object is in a live unit's part, and `found` is that unit's owner (0 for
    /// an effect no event names); then the units decide. Not listed: the owner
    /// the key had while it has been drawn without a long break.
    pub fn name(&mut self, key: u64, update: u32, listed: bool, found: u32) -> u32 {
        if listed {
            if found == 0 {
                self.keys.remove(&key);
            } else {
                self.keys.insert(key, (found, update));
            }
            return found;
        }
        match self.keys.get_mut(&key) {
            Some((owner, last)) if update.wrapping_sub(*last) <= Self::GAP => {
                *last = update;
                *owner
            }
            _ => 0,
        }
    }

    /// Drops the keys not drawn lately (once an update, after its draws).
    pub fn forget(&mut self, update: u32) {
        self.keys
            .retain(|_, (_, last)| update.wrapping_sub(*last) <= Self::GAP);
    }
}

#[derive(Default)]
struct State {
    events: VecDeque<Event>,
    /// Events made so far.
    serial: u32,
    kick: Option<Kick>,
    seen: Seen,
    kept: Kept,
    owners: VecDeque<Arc<Owners>>,
    /// Monster slots `0x14..0x1c` whose KO state (`+0xdcc`) already reached 2 in this battle.
    boss_died: [bool; MONSTER_SLOTS],
    /// A fallback death waiting [`BOSS_DEATH_WAIT`] updates for a forced end, per monster slot.
    boss_pending: [Option<Event>; MONSTER_SLOTS],
    /// A script forced this battle's end (see [`end_forced_by_script`]).
    end_scripted: bool,
}

/// Events kept while Unity does not ask (the oldest go first).
const MAX_EVENTS: usize = 256;
/// How many updates' owners are kept: a second of them. A frontend asks for
/// the update its frame shows, and one slow frame spans several updates; with
/// too few kept its draws came back without owners and the game's own effect
/// showed for that frame (seen at 4 frames a second, 2026-12-04).
const KEPT: usize = 32;

fn state() -> std::sync::MutexGuard<'static, State> {
    static S: OnceLock<Mutex<State>> = OnceLock::new();
    S.get_or_init(Mutex::default)
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
}

static HOOKS: AtomicU32 = AtomicU32::new(0);
/// The character whose walk effect `op_et_bindeff2_walk` is making (0 none)
/// and its footstep event's serial.
static WALKING: AtomicU32 = AtomicU32::new(0);
static WALKING_EVENT: AtomicU32 = AtomicU32::new(0);

/// The hooks installed, as bits ([`HOOK_KICK`]...): all four after a boot.
#[must_use]
pub fn hooks() -> u32 {
    HOOKS.load(Ordering::Acquire)
}

/// Numbers `e` and keeps it; its serial.
fn push(s: &mut State, mut e: Event) -> u32 {
    s.serial = s.serial.wrapping_add(1).max(1);
    e.serial = s.serial;
    if trace() {
        eprintln!("fx-trace event {e:?}");
    }
    if s.events.len() >= MAX_EVENTS {
        s.events.pop_front();
    }
    s.events.push_back(e);
    e.serial
}

/// The events since the last call, encoded ([`Event::encode`]).
#[must_use]
pub fn take_events() -> Vec<u8> {
    let events = std::mem::take(&mut state().events);
    let mut out = Vec::with_capacity(events.len() * Event::SIZE);
    for e in &events {
        e.encode(&mut out);
    }
    out
}

fn arg(args: &Args, i: usize) -> u32 {
    args.stack.get(i).copied().unwrap_or(0)
}

fn trace() -> bool {
    static T: OnceLock<bool> = OnceLock::new();
    *T.get_or_init(|| std::env::var_os("FFXU_FX_TRACE").is_some())
}

/// The death-effect argument trace on its own: a run that needs the calls but not every draw.
fn death_trace() -> bool {
    static T: OnceLock<bool> = OnceLock::new();
    *T.get_or_init(|| std::env::var_os("FFXU_FX_DEATH_TRACE").is_some())
}

fn on_kick_foot(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let (kind, party, kick, variation) = (arg(args, 0), arg(args, 1), arg(args, 2), arg(args, 3));
    if kind != NO_SOUND && party <= 0xf {
        let arena = Arc::clone(e.arena());
        let m = Live(&arena);
        let stay = if m.u32(FOOT_KICK_STAY) == 0 { 0 } else { 8 };
        let sound = m.u32(foot_slot(
            kind.wrapping_add(stay),
            party.cast_signed(),
            kick.cast_signed(),
        ));
        state().kick = Some(Kick {
            update: e.shared().clock.frame(),
            kind,
            party,
            kick,
            variation,
            sound,
        });
    }
    next.call(e, args)
}

fn on_walk(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let (chr, foot) = (arg(args, 0), arg(args, 1));
    if chr != 0 && foot != 0 {
        let arena = Arc::clone(e.arena());
        let m = Live(&arena);
        let update = e.shared().clock.frame();
        let mut s = state();
        let kick = s.kick.take().filter(|k| k.update == update);
        let event = Event {
            kind: EVENT_FOOT,
            update,
            slot: slot_of(&m, chr),
            id: u32::from(m.u16(chr)),
            a: kick.map_or(NO_SOUND, |k| k.kind),
            b: kick.map_or(0, |k| k.sound),
            c: m.u32(chr + CHR_PID),
            d: (effect_table(&m, chr) & 0xff)
                | kick.map_or(0, |k| {
                    ((k.kick & 0xff) << 8) | ((k.variation & 0xff) << 16) | ((k.party & 0xff) << 24)
                }),
            position: [m.f32(foot), m.f32(foot + 4), m.f32(foot + 8)],
            serial: 0,
        };
        let serial = push(&mut s, event);
        WALKING_EVENT.store(serial, Ordering::Release);
    }
    WALKING.store(chr, Ordering::Release);
    let ret = next.call(e, args);
    WALKING.store(0, Ordering::Release);
    ret
}

fn on_unit(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    let chr = WALKING.load(Ordering::Acquire);
    if chr != 0 && ret.eax != 0 {
        let arena = Arc::clone(e.arena());
        let m = Live(&arena);
        let update = e.shared().clock.frame();
        let mut s = state();
        s.seen.forget(update);
        s.seen.walks.push_back(WalkUnit {
            update,
            unit: ret.eax,
            serial: m.u16(ret.eax + 0x1a),
            slot: slot_of(&m, chr),
            event: WALKING_EVENT.load(Ordering::Acquire),
        });
    }
    ret
}

fn on_death(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let (oef, group, part, id) = (arg(args, 0), arg(args, 1), arg(args, 2), arg(args, 3));
    let arena = Arc::clone(e.arena());
    if trace() || death_trace() {
        let m = Live(&arena);
        eprintln!(
            "fx-trace op_et_eff update={} oef={oef:#010x} owner={:#010x} group={group:#x} part={part:#x} id={id:#010x} actor={:#x} id_group={:#x}",
            e.shared().clock.frame(),
            m.u32(BTL_EFFECT_OWNER),
            id & 0xff,
            (id >> 8) & 0xff,
        );
    }
    let death = {
        let m = Live(&arena);
        death_of(m.u32(BTL_EFFECT_OWNER), oef, group, part, id)
    };
    let ret = next.call(e, args);
    if let Some((i, kind)) = death {
        let m = Live(&arena);
        let chr = m.u32(m.u32(BTL_CHR_TOP).wrapping_add(i * BTL_ACTOR_SIZE));
        let update = e.shared().clock.frame();
        let event = Event {
            kind: EVENT_DEATH,
            update,
            slot: slot_of(&m, chr),
            id: u32::from(m.u16(chr)),
            a: i,
            b: kind,
            c: id,
            d: part,
            position: [
                m.f32(chr + CHR_POS),
                m.f32(chr + CHR_POS + 4),
                m.f32(chr + CHR_POS + 8),
            ],
            serial: 0,
        };
        let mut s = state();
        s.seen.forget(update);
        let serial = push(&mut s, event);
        s.seen.deaths.push_back(Death {
            update,
            effect: id,
            actor: i,
            event: serial,
        });
    }
    ret
}

/// Hooks the four functions in `table` (before the boot). A function the
/// table has no entry for is left alone ([`hooks`] says which are in).
pub fn register(table: &mut Table) {
    let mut bits = 0;
    for (addr, link, bit) in [
        (SND_KICK_FOOT, Link::Rust(on_kick_foot), HOOK_KICK),
        (OP_ET_BINDEFF2_WALK, Link::Rust(on_walk), HOOK_WALK),
        (OPUS_OSU_SET, Link::Rust(on_unit), HOOK_UNIT),
        (OP_ET_EFF, Link::Rust(on_death), HOOK_DEATH),
    ] {
        if table.chain(addr, link) {
            bits |= bit;
        }
    }
    HOOKS.store(bits, Ordering::Release);
}

/// The owners of one frame's draws.
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct Owners {
    /// The update the frame drew.
    pub update: u32,
    /// One owner word per draw, in the frame's order (0: none of ours).
    pub draws: Vec<u32>,
}

/// The battle effect object's units: their address and how many.
fn units(m: &impl Read) -> Option<(u32, u32)> {
    let battle = m.u32(OPUS_BATTLE);
    let units = m.u32(battle.wrapping_add(0x20));
    let count = u32::from(m.u16(battle.wrapping_add(0x34)));
    (battle != 0 && units != 0 && count != 0).then_some((units, count))
}

/// Reads every active battle actor's Firestrike (`part 0x3c`, `id_group 0x0d`) weapon effect
/// directly from `BtlChr[0..BTL_ACTORS] + 0xe90` (strictly read-only).
pub fn read_weapon_fires(m: &impl Read, in_battle: bool) -> Vec<WeaponFire> {
    if !in_battle {
        return Vec::new();
    }
    let top = m.u32(BTL_CHR_TOP);
    if top == 0 {
        return Vec::new();
    }
    let mut out = Vec::new();
    for i in 0..BTL_ACTORS {
        let at = top.wrapping_add(i * BTL_ACTOR_SIZE);
        let eff = m.u32(at + BTL_WEAPON_FIRE_EFF);
        if eff == 0 || ((eff >> 8) & 0xff) != 0x0d || (eff & 0xff) != i {
            continue;
        }
        let chr = m.u32(at);
        let slot = if chr != 0 { slot_of(m, chr) } else { -1 };
        let slot_u8 = if (0..255).contains(&slot) {
            slot.cast_unsigned()
        } else {
            0xff
        };
        let serial = (((eff >> 16) & 0x3ff) << 6) | ((i & 0x1f) << 1) | 1;
        out.push(WeaponFire {
            effect: eff,
            slot: slot_u8,
            serial,
        });
    }
    out
}

/// The owner of unit `index`: a walk effect's unit or one it made (the
/// parent index, `u16 +0x1c`), or a unit of a death or weapon-fire effect's record.
fn owner_of_unit(m: &impl Read, seen: &Seen, units: u32, count: u32, index: u32) -> u32 {
    let mut at = index;
    let mut record = 0u32;
    for _ in 0..8 {
        let unit = units + at * UNIT_SIZE;
        if let Some(w) = seen
            .walks
            .iter()
            .rev()
            .find(|w| w.unit == unit && w.serial == m.u16(unit + 0x1a))
        {
            return owner(KIND_WALK, w.event, w.slot.cast_unsigned());
        }
        if record == 0 {
            let r = u32::from(m.u16(unit + 0x14));
            if r != 0 && r < ET_EFFS {
                record = r;
            }
        }
        let parent = u32::from(m.u16(unit + 0x1c));
        if parent == at || parent >= count {
            break;
        }
        at = parent;
    }
    if record == 0 || record >= ET_EFFS {
        return 0;
    }
    let effect = m.u32(ET_EFF + record * 0x20);
    if let Some(d) = seen.deaths.iter().rev().find(|d| d.effect == effect) {
        return owner(KIND_DEATH, d.event, d.actor);
    }
    seen.weapon_fires
        .iter()
        .find(|w| w.effect == effect)
        .map_or(0, |w| owner(KIND_WEAPON_FIRE, w.serial, w.slot))
}

/// The owner of the op-system draw whose key's high word is `hi` (its low
/// word is 0), 0 when it is none of the effects in `seen`. The key names a
/// unit, or one of the op system's 0x50-byte draw records, which carries
/// its unit's index (`+0x4c`).
#[must_use]
pub fn owner_of(m: &impl Read, seen: &Seen, hi: u32) -> u32 {
    let Some((units, count)) = units(m) else {
        return 0;
    };
    let index = if hi >= units && hi - units < count * UNIT_SIZE {
        (hi - units) / UNIT_SIZE
    } else {
        let i = m.u32(hi.wrapping_add(RECORD_UNIT));
        if i == 0 || i >= count {
            return 0;
        }
        i
    };
    owner_of_unit(m, seen, units, count, index)
}

/// The ppp objects of the op system's particle parts, each with the unit
/// that runs its part. A unit with particles (`op_part_init`) takes one of
/// the 257 ppp parts at `0x012ea070` (0x80 bytes each; `unit +0xbc`), and
/// the part lists its objects from `+0x30`, each linked by its first word
/// (as the field programs' parts are, `fxowner`). A particle draw's key is
/// `(program, object)`.
#[derive(Debug, Default)]
pub struct PartObjects {
    units: u32,
    count: u32,
    /// object address -> unit index
    objects: HashMap<u32, u32>,
}

impl PartObjects {
    #[must_use]
    pub fn read(m: &impl Read) -> Self {
        let Some((units, count)) = units(m) else {
            return Self::default();
        };
        let mut objects = HashMap::new();
        for index in 0..count {
            let unit = units + index * UNIT_SIZE;
            let part = m.u32(unit + UNIT_PART);
            if m.u32(unit) == 0
                || !(OP_PARTS..=OP_PARTS + OP_PART_COUNT * OP_PART_SIZE).contains(&part)
                || !(part - OP_PARTS).is_multiple_of(OP_PART_SIZE)
            {
                continue;
            }
            let mut obj = m.u32(part + 0x30);
            let mut n = 0;
            while obj != 0 && n < 4096 {
                if objects.insert(obj, index).is_some() {
                    break; // a loop, or a part two units name
                }
                obj = m.u32(obj);
                n += 1;
            }
        }
        Self {
            units,
            count,
            objects,
        }
    }

    /// Whether a live unit's part lists the object `hi`.
    #[must_use]
    pub fn lists(&self, hi: u32) -> bool {
        self.objects.contains_key(&hi)
    }

    /// The owner of the particle draw whose key's high word is `hi`.
    #[must_use]
    pub fn owner_of(&self, m: &impl Read, seen: &Seen, hi: u32) -> u32 {
        self.objects.get(&hi).map_or(0, |&index| {
            owner_of_unit(m, seen, self.units, self.count, index)
        })
    }
}

/// The owners of the frame that drew update `update`, if still kept.
#[must_use]
pub fn owners(update: u32) -> Option<Arc<Owners>> {
    state()
        .owners
        .iter()
        .rev()
        .find(|o| o.update == update)
        .cloned()
}

/// The newest update whose owners are stored.
///
/// The host publishes an update's capture when the game draws it, one step
/// before the boundary at which its owners can be named. A reader that was
/// handed the newest capture (no owners yet) asks for this update's instead.
#[must_use]
pub fn owned_update() -> Option<u32> {
    state().owners.back().map(|o| o.update)
}

/// [`Owners`] as words: the draw count, then each draw's owner.
#[must_use]
pub fn encode_owners(o: &Owners) -> Vec<u8> {
    let mut out = Vec::with_capacity(4 + 4 * o.draws.len());
    out.extend_from_slice(&u32::try_from(o.draws.len()).unwrap_or(0).to_le_bytes());
    for w in &o.draws {
        out.extend_from_slice(&w.to_le_bytes());
    }
    out
}

/// [`BTL_END_FORCED`] when a monster's script forced the battle's end, else 0.
///
/// Review (B160): the byte alone can't tell: the game's own end (`end_wait`) writes the end
/// status there too (2 or 4 on a victory) as it moves [`BTL_PROCESS_STATUS`] to 0x18, so a boss
/// killed last (Sinspawn Geneaux) was taken for a kept one. A value first seen while the battle
/// is still before its closing steps is the script's; once taken it holds until the byte clears.
fn end_forced_by_script(m: &impl Read, s: &mut State) -> u8 {
    let raw = m.u8(BTL_END_FORCED);
    if raw == 0 {
        s.end_scripted = false;
    } else if !s.end_scripted && m.u8(BTL_PROCESS_STATUS) < BTL_END_CLOSING {
        s.end_scripted = true;
    }
    if s.end_scripted { raw } else { 0 }
}

/// Detects a monster that finished `MsSetDeath` (`+0xdcc == 2`) without calling `op_et_eff`
/// (e.g. Sinspawn Geneaux, whose death pattern is 1), reading the game's `BtlChr` table strictly
/// read-only so each battle slot maps directly to its own `g_ChrArray` character slot.
///
/// The death is held [`BOSS_DEATH_WAIT`] updates and dropped when the game forces the battle's
/// end meanwhile ([`BTL_END_FORCED`]): that monster's death entry keeps its body for a cutscene.
fn observe_boss_deaths(m: &impl Read, in_battle: bool, snap_update: u32, s: &mut State) {
    if !in_battle {
        s.boss_died = [false; MONSTER_SLOTS];
        s.boss_pending = Default::default();
        s.end_scripted = false;
        return;
    }
    let top = m.u32(BTL_CHR_TOP);
    if top == 0 {
        s.boss_died = [false; MONSTER_SLOTS];
        s.boss_pending = Default::default();
        s.end_scripted = false;
        return;
    }
    let forced = end_forced_by_script(m, s);
    for offset in 0..MONSTER_SLOTS {
        let Some(e) = s.boss_pending[offset] else { continue };
        if forced != 0 {
            if trace() || death_trace() {
                eprintln!("fx-trace boss-ko actor={:#x} kept: the battle's end is forced ({forced})", e.a);
            }
            s.boss_pending[offset] = None;
        } else if snap_update.wrapping_sub(e.update) > BOSS_DEATH_WAIT {
            s.boss_pending[offset] = None;
            // review (B160): stamped with the update it is let go on, as a fresh event is: the
            // fade (`FadeActor`, `Update + 1`) would otherwise start 7 updates in the past and
            // the body would pop to about 40% gone on its first frame
            push(s, Event { update: snap_update.saturating_sub(1), ..e });
        }
    }
    let update = snap_update.saturating_sub(1);
    for offset in 0..MONSTER_SLOTS {
        let i = FIRST_MONSTER + u32::try_from(offset).unwrap_or(0);
        let at = top.wrapping_add(i * BTL_ACTOR_SIZE);
        let present = m.u8(at + BTL_PRESENT);
        let ko = m.u8(at + BTL_KO_STATE);
        if present == 0 || ko == 0 {
            s.boss_died[offset] = false;
            s.boss_pending[offset] = None;
            continue;
        }
        if ko != 2 || s.boss_died[offset] {
            continue;
        }
        s.boss_died[offset] = true;
        let pattern = m.u8(at + BTL_DEATH_PATTERN);
        let eff_started = m.u8(at + BTL_DEATH_EFFECT_STARTED);
        let look = m.u8(at + BTL_DEATH_LOOK);
        let kind = m.u8(at + BTL_DEATH_KIND);
        let escaped = m.u8(at + BTL_ESCAPED);
        let native_seen = eff_started != 0
            || s.seen
                .deaths
                .iter()
                .any(|d| d.actor == i && snap_update.wrapping_sub(d.update) <= 8);
        if trace() || death_trace() {
            eprintln!(
                "fx-trace boss-ko update={update} actor={i:#x} present={present} ko={ko} pattern={pattern} eff={eff_started} look={look} kind={kind} escaped={escaped} native={native_seen} forced={forced}"
            );
        }
        // Only genuine HP-0 deaths that disappear from the field without a native effect:
        // never escapes (`+0xdcd`), bribes/ejects/warps (`+0x701` / `+0x702 != 1`), or
        // stay-on-field story bosses (`+0x3f5 == 0`).
        if native_seen || escaped != 0 || kind != 1 || look != 0 || pattern == 0 || forced != 0 {
            continue;
        }
        let chr = m.u32(at);
        let slot = if chr != 0 { slot_of(m, chr) } else { -1 };
        if slot < 0 {
            continue;
        }
        let event = Event {
            kind: EVENT_DEATH,
            update,
            slot,
            id: u32::from(m.u16(chr)),
            a: i,
            b: u32::from(pattern),
            c: 0,
            d: 0,
            position: [
                m.f32(chr + CHR_POS),
                m.f32(chr + CHR_POS + 4),
                m.f32(chr + CHR_POS + 8),
            ],
            serial: 0,
        };
        s.boss_pending[offset] = Some(event);
    }
}

/// Registers the observer that names each update's draws on the game
/// `shared` (the boot's; only while the effect capture is on). Like
/// `fxowner`, it runs on the game's main thread at the boundary of the
/// update the frame drew, while the units the draws name still exist.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Shared> = Arc::downgrade(shared);
    shared.observers.add(Arc::new(move |snap| {
        let Some(shared) = weak.upgrade() else { return };
        let m = Live(shared.arena());
        let frame = shared
            .vfx
            .enabled()
            .then(|| shared.vfx.frame(snap.update))
            .flatten();
        let mut guard = state();
        let s = &mut *guard;
        s.seen.forget(snap.update);
        s.seen.weapon_fires = read_weapon_fires(&m, snap.world.battle);
        observe_boss_deaths(&m, snap.world.battle, snap.update, s);
        let Some(frame) = frame else {
            return;
        };
        let any = !s.seen.walks.is_empty()
            || !s.seen.deaths.is_empty()
            || !s.seen.weapon_fires.is_empty();
        let parts = if any {
            PartObjects::read(&m)
        } else {
            PartObjects::default()
        };
        let draws: Vec<u32> = frame
            .draws
            .iter()
            .map(|d| {
                #[allow(clippy::cast_possible_truncation)] // the two words
                let (lo, hi) = (d.key as u32, (d.key >> 32) as u32);
                if !any || hi == 0 {
                    0
                } else if lo == 0 {
                    owner_of(&m, &s.seen, hi)
                } else {
                    let found = parts.owner_of(&m, &s.seen, hi);
                    s.kept.name(d.key, frame.update, parts.lists(hi), found)
                }
            })
            .collect();
        s.kept.forget(frame.update);
        if trace() && any {
            for (i, (d, w)) in frame.draws.iter().zip(&draws).enumerate() {
                #[allow(clippy::cast_possible_truncation)] // the high word
                let hi = (d.key >> 32) as u32;
                let battle = m.u32(OPUS_BATTLE);
                let units = m.u32(battle.wrapping_add(0x20));
                let count = u32::from(m.u16(battle.wrapping_add(0x34)));
                let unit = (hi >= units && hi - units < count * UNIT_SIZE)
                    .then(|| (hi - units) / UNIT_SIZE);
                let effect = unit.map(|u| {
                    let r = u32::from(m.u16(units + u * UNIT_SIZE + 0x14));
                    (r, m.u32(ET_EFF + (r % ET_EFFS) * 0x20))
                });
                // a record's unit (the walk effect's draws name a draw record)
                let of_record = m.u32(hi.wrapping_add(RECORD_UNIT));
                let via = (unit.is_none() && of_record != 0 && of_record < count).then(|| {
                    let at = units + of_record * UNIT_SIZE;
                    (of_record, m.u16(at + 0x1a), m.u16(at + 0x1c), m.u32(at))
                });
                // a particle draw's unit, by its object: (unit, its effect record, the record's effect id)
                #[allow(clippy::cast_possible_truncation)] // the low word
                let part = (d.key as u32 != 0)
                    .then(|| parts.objects.get(&hi))
                    .flatten()
                    .map(|&u| {
                        let r = u32::from(m.u16(units + u * UNIT_SIZE + 0x14));
                        (u, r, m.u32(ET_EFF + (r % ET_EFFS) * 0x20))
                    });
                eprintln!(
                    "fx-trace draw u={} i={i} key={:#x} unit={unit:?} via={via:x?} eff={effect:x?} part={part:x?} owner={w:#x} flags={:#x} verts={} at={:?} colour={:?} tex={}",
                    snap.update,
                    d.key,
                    d.flags,
                    d.positions.len(),
                    d.positions.first(),
                    d.colours.first(),
                    d.texture.rsplit('/').next().unwrap_or("")
                );
            }
        }
        if s.owners.len() >= KEPT {
            s.owners.pop_front();
        }
        s.owners.push_back(Arc::new(Owners {
            update: frame.update,
            draws,
        }));
    }));
}

#[cfg(test)]
mod tests {
    use super::*;

    #[derive(Default)]
    struct Fake(HashMap<u32, u8>);

    impl Fake {
        fn put(&mut self, at: u32, bytes: &[u8]) {
            for (i, b) in bytes.iter().enumerate() {
                self.0.insert(at + u32::try_from(i).unwrap(), *b);
            }
        }
    }

    impl Read for Fake {
        fn bytes(&self, at: u32, out: &mut [u8]) -> bool {
            for (i, b) in out.iter_mut().enumerate() {
                *b = self
                    .0
                    .get(&(at + u32::try_from(i).unwrap()))
                    .copied()
                    .unwrap_or(0);
            }
            true
        }
    }

    #[test]
    fn an_event_is_twelve_words() {
        let e = Event {
            kind: EVENT_FOOT,
            update: 7,
            slot: -1,
            id: 0x1001,
            a: 1,
            b: 0x8000_0123,
            c: 0xfffe_0200,
            d: 0x0102_0304,
            position: [1.5, -2.0, 3.25],
            serial: 0x1_0002,
        };
        let mut out = Vec::new();
        e.encode(&mut out);
        assert_eq!(out.len(), Event::SIZE);
        let w = |i: usize| u32::from_le_bytes(out[4 * i..4 * i + 4].try_into().unwrap());
        assert_eq!((w(0), w(1), w(2), w(3)), (1, 7, u32::MAX, 0x1001));
        assert_eq!((w(5), w(6), w(7)), (0x8000_0123, 0xfffe_0200, 0x0102_0304));
        assert_eq!(f32::from_bits(w(9)), -2.0);
        assert_eq!(w(11), 0x1_0002);
    }

    #[test]
    fn step_sound_slots_and_effect_ids() {
        // four variations per party slot, and one
        assert_eq!(foot_slot(0, 0, 0), 0x0132_f690);
        assert_eq!(foot_slot(1, 2, 3), 0x0132_f790 + (3 + 8) * 4);
        assert_eq!(foot_slot(1, 99, -5), 0x0132_f790 + 60 * 4);
        assert_eq!(foot_slot(2, 3, 3), 0x0132_f990 + 12);
        // the "kick stay" tables are the kinds eight up
        assert_eq!(foot_table(9), (0x0132_fbd0, true));
        // MsGetEffID(counter, group, actor)
        assert_eq!(eff_id(3, 4, 0x15), 0x0003_0415);
        assert_eq!(eff_id(0x1234, 0xf, 0x114), 0x0234_0f14);
        assert_eq!(owner(KIND_DEATH, 0x1_0002, 0x15), 0x0400_0215);
        assert_eq!(owner(KIND_WALK, 3, 0x104), 0x0300_0304);
    }

    #[test]
    fn a_particle_keeps_its_owner_after_its_unit_ended() {
        let death = owner(KIND_DEATH, 37, 0x14);
        let key = 0x023b_8390_0000_000c_u64;
        let mut kept = Kept::default();
        assert_eq!(kept.name(key, 100, false, 0), 0, "never owned: the game's own");
        assert_eq!(kept.name(key, 101, true, death), death);
        kept.forget(101);
        // the unit ended: no part lists the object, the key is still drawn
        assert_eq!(kept.name(key, 102, false, 0), death);
        kept.forget(102);
        assert_eq!(kept.name(key, 103, false, 0), death);
        assert_eq!(kept.name(key + 1, 103, false, 0), 0, "another particle");
        kept.forget(103);
        // not drawn for a while: the object is another effect's now
        kept.forget(110);
        assert_eq!(kept.name(key, 110, false, 0), 0);
        // and one drawn again after a gap, without forget() in between
        let mut kept = Kept::default();
        assert_eq!(kept.name(key, 200, true, death), death);
        assert_eq!(kept.name(key, 203, false, 0), 0);
        // the object taken at once by another, untracked effect's unit: that
        // unit's (the game's own), and the death's owner is dropped for good
        let mut kept = Kept::default();
        assert_eq!(kept.name(key, 300, true, death), death);
        assert_eq!(kept.name(key, 301, true, 0), 0, "a live unit lists it: the units decide");
        assert_eq!(kept.name(key, 302, false, 0), 0, "and it does not come back");
    }

    #[test]
    fn a_death_is_the_battles_effect_with_a_death_id() {
        let owner = 0x0345_0000;
        // MsGetEffID(count 2, group 4, actor 0x14) with the four fades' parts
        assert_eq!(
            death_of(owner, owner, 0, 0x29, 0x0002_0414),
            Some((0x14, 2))
        );
        assert_eq!(
            death_of(owner, owner, 0, 0x2c, 0x0002_0415),
            Some((0x15, 5))
        );
        assert_eq!(
            death_of(owner, owner, 0, 0x39, 0x0000_0f16),
            Some((0x16, 7))
        );
        // a status effect (group 3), a bind effect, another object, a part of another kind
        assert_eq!(death_of(owner, owner, 0, 0x29, 0x0002_0314), None);
        assert_eq!(death_of(owner, owner, 0, 4, 0x4000_0403), None);
        assert_eq!(death_of(owner, owner + 0x10, 0, 0x29, 0x0002_0414), None);
        assert_eq!(death_of(owner, owner, 0, 0x39, 0x0002_0414), None);
        assert_eq!(death_of(0, 0, 0, 0x29, 0x0002_0414), None);
    }

    #[test]
    fn characters_are_named_by_their_slot() {
        let mut m = Fake::default();
        m.put(CHR_ARRAY, &0x0200_0000u32.to_le_bytes());
        m.put(CHR_COUNT, &3u32.to_le_bytes());
        assert_eq!(slot_of(&m, 0x0200_0000), 0);
        assert_eq!(slot_of(&m, 0x0200_0000 + 2 * CHR_SIZE), 2);
        assert_eq!(slot_of(&m, 0x0200_0000 + 3 * CHR_SIZE), -1);
        assert_eq!(slot_of(&m, 0x0200_0010), -1);
        assert_eq!(slot_of(&m, 0x0100_0000), -1);
    }

    /// A battle effect object with `count` units at `units`.
    fn battle(m: &mut Fake, units: u32, count: u16) {
        m.put(OPUS_BATTLE, &0x0300_0000u32.to_le_bytes());
        m.put(0x0300_0020, &units.to_le_bytes());
        m.put(0x0300_0034, &count.to_le_bytes());
    }

    #[test]
    fn a_walk_unit_owns_its_draws_and_its_units() {
        let mut m = Fake::default();
        let units = 0x0400_0000;
        battle(&mut m, units, 16);
        // unit 5 is the walk's (number 0x8003); unit 9 was made by it
        m.put(units + 5 * UNIT_SIZE + 0x1a, &0x8003u16.to_le_bytes());
        m.put(units + 5 * UNIT_SIZE + 0x1c, &5u16.to_le_bytes());
        m.put(units + 9 * UNIT_SIZE + 0x1c, &5u16.to_le_bytes());
        m.put(units + 2 * UNIT_SIZE + 0x1c, &2u16.to_le_bytes());
        let mut seen = Seen::default();
        seen.walks.push_back(WalkUnit {
            update: 1,
            unit: units + 5 * UNIT_SIZE,
            serial: 0x8003,
            slot: 4,
            event: 7,
        });
        assert_eq!(
            owner_of(&m, &seen, units + 5 * UNIT_SIZE),
            owner(KIND_WALK, 7, 4)
        );
        assert_eq!(
            owner_of(&m, &seen, units + 9 * UNIT_SIZE),
            owner(KIND_WALK, 7, 4)
        );
        assert_eq!(owner_of(&m, &seen, units + 2 * UNIT_SIZE), 0);
        // outside the units, and a unit the game has reused since
        assert_eq!(owner_of(&m, &seen, units + 16 * UNIT_SIZE), 0);
        assert_eq!(owner_of(&m, &seen, units - 4), 0);
        // a draw record outside the units names its unit
        m.put(0x0113_fe30 + RECORD_UNIT, &9u32.to_le_bytes());
        m.put(0x0113_fe80 + RECORD_UNIT, &2u32.to_le_bytes());
        m.put(0x0113_fed0 + RECORD_UNIT, &999u32.to_le_bytes());
        assert_eq!(owner_of(&m, &seen, 0x0113_fe30), owner(KIND_WALK, 7, 4));
        assert_eq!(owner_of(&m, &seen, 0x0113_fe80), 0);
        assert_eq!(owner_of(&m, &seen, 0x0113_fed0), 0);
        m.put(units + 5 * UNIT_SIZE + 0x1a, &0x8004u16.to_le_bytes());
        assert_eq!(owner_of(&m, &seen, units + 5 * UNIT_SIZE), 0);
    }

    #[test]
    fn a_death_effect_owns_the_units_of_its_record() {
        let mut m = Fake::default();
        let units = 0x0400_0000;
        battle(&mut m, units, 16);
        let effect = eff_id(2, 4, 0x14);
        m.put(ET_EFF + 7 * 0x20, &effect.to_le_bytes());
        m.put(ET_EFF + 8 * 0x20, &0x4000_0400u32.to_le_bytes());
        for (unit, record) in [(3u32, 7u16), (4, 8), (6, 0)] {
            m.put(units + unit * UNIT_SIZE + 0x14, &record.to_le_bytes());
            m.put(
                units + unit * UNIT_SIZE + 0x1c,
                &u16::try_from(unit).unwrap().to_le_bytes(),
            );
        }
        let mut seen = Seen::default();
        seen.deaths.push_back(Death {
            update: 1,
            effect,
            actor: 0x14,
            event: 9,
        });
        assert_eq!(
            owner_of(&m, &seen, units + 3 * UNIT_SIZE),
            owner(KIND_DEATH, 9, 0x14)
        );
        assert_eq!(
            owner_of(&m, &seen, units + 3 * UNIT_SIZE + 0x40),
            owner(KIND_DEATH, 9, 0x14)
        );
        assert_eq!(owner_of(&m, &seen, units + 4 * UNIT_SIZE), 0);
        assert_eq!(owner_of(&m, &seen, units + 6 * UNIT_SIZE), 0);
        let o = Owners {
            update: 9,
            draws: vec![0, owner(KIND_DEATH, 9, 0x14)],
        };
        let bytes = encode_owners(&o);
        assert_eq!(bytes.len(), 12);
        assert_eq!(bytes[..4], 2u32.to_le_bytes());
        assert_eq!(bytes[8..], 0x0400_0914u32.to_le_bytes());
    }

    #[test]
    fn a_death_effects_particles_are_its_units_parts_objects() {
        let mut m = Fake::default();
        let units = 0x0400_0000;
        battle(&mut m, units, 16);
        let effect = eff_id(1, 4, 0x14);
        m.put(ET_EFF + 5 * 0x20, &effect.to_le_bytes());
        // unit 3 (the death effect's) runs ppp part 2 with two objects;
        // unit 4 (another effect's) part 7 with one; unit 6 is free
        let part = |i: u32| OP_PARTS + i * OP_PART_SIZE;
        for (unit, record, p, first) in [(3u32, 5u16, 2u32, 0x0500_0000u32), (4, 9, 7, 0x0500_2000)]
        {
            let at = units + unit * UNIT_SIZE;
            m.put(at, &1u32.to_le_bytes());
            m.put(at + 0x14, &record.to_le_bytes());
            m.put(at + 0x1c, &u16::try_from(unit).unwrap().to_le_bytes());
            m.put(at + UNIT_PART, &part(p).to_le_bytes());
            m.put(part(p) + 0x30, &first.to_le_bytes());
        }
        m.put(0x0500_0000, &0x0500_1000u32.to_le_bytes());
        m.put(units + 6 * UNIT_SIZE + UNIT_PART, &part(2).to_le_bytes());
        let mut seen = Seen::default();
        seen.deaths.push_back(Death {
            update: 1,
            effect,
            actor: 0x14,
            event: 3,
        });
        let parts = PartObjects::read(&m);
        assert_eq!(
            parts.owner_of(&m, &seen, 0x0500_0000),
            owner(KIND_DEATH, 3, 0x14)
        );
        assert_eq!(
            parts.owner_of(&m, &seen, 0x0500_1000),
            owner(KIND_DEATH, 3, 0x14)
        );
        assert_eq!(parts.owner_of(&m, &seen, 0x0500_2000), 0);
        assert_eq!(parts.owner_of(&m, &seen, 0x0500_3000), 0);
    }

    #[test]
    fn old_walks_and_deaths_are_forgotten() {
        let mut seen = Seen::default();
        seen.walks.push_back(WalkUnit {
            update: 10,
            unit: 1,
            serial: 1,
            slot: 0,
            event: 1,
        });
        seen.deaths.push_back(Death {
            update: 10,
            effect: 1,
            actor: 0x14,
            event: 2,
        });
        seen.forget(10 + Seen::WALK_UPDATES);
        assert_eq!((seen.walks.len(), seen.deaths.len()), (1, 1));
        seen.forget(11 + Seen::WALK_UPDATES);
        assert_eq!((seen.walks.len(), seen.deaths.len()), (0, 1));
        seen.forget(11 + Seen::DEATH_UPDATES);
        assert!(seen.deaths.is_empty());
    }

    fn setup_btl_monster(
        m: &mut Fake,
        chr_base: u32,
        top: u32,
        actor: u32,
        slot: u32,
        id: u16,
        pos: [f32; 3],
    ) -> u32 {
        m.put(CHR_ARRAY, &chr_base.to_le_bytes());
        m.put(CHR_COUNT, &32u32.to_le_bytes());
        m.put(BTL_CHR_TOP, &top.to_le_bytes());
        let chr = chr_base + slot * CHR_SIZE;
        m.put(chr, &id.to_le_bytes());
        m.put(chr + CHR_POS, &pos[0].to_le_bytes());
        m.put(chr + CHR_POS + 4, &pos[1].to_le_bytes());
        m.put(chr + CHR_POS + 8, &pos[2].to_le_bytes());
        let at = top + actor * BTL_ACTOR_SIZE;
        m.put(at, &chr.to_le_bytes());
        m.put(at + BTL_PRESENT, &[1]);
        at
    }

    #[test]
    fn boss_death_without_op_et_eff_maps_exact_character_slot_even_out_of_order() {
        let mut m = Fake::default();
        let (chr_base, top) = (0x0200_0000, 0x0300_0000);
        // Multi-part / out-of-order: battler 0x14 owns slot 15, battler 0x15 owns slot 11.
        let boss = setup_btl_monster(&mut m, chr_base, top, 0x14, 15, 0x1066, [1.0, 2.0, 3.0]);
        let arm = setup_btl_monster(&mut m, chr_base, top, 0x15, 11, 0x1067, [4.0, 5.0, 6.0]);
        m.put(boss + BTL_DEATH_PATTERN, &[1]);
        m.put(boss + BTL_DEATH_KIND, &[1]);
        m.put(arm + BTL_DEATH_PATTERN, &[3]);
        m.put(arm + BTL_DEATH_KIND, &[1]);

        let mut s = State::default();
        // Alive: nothing emitted.
        observe_boss_deaths(&m, true, 100, &mut s);
        assert!(s.events.is_empty());

        // Pending KO (+0xdcc == 1): still waiting for MsSetDeath.
        m.put(boss + BTL_KO_STATE, &[1]);
        observe_boss_deaths(&m, true, 101, &mut s);
        assert!(s.events.is_empty());

        // Arm dies natively (op_et_eff sets +0x3f7 = 1); boss finishes MsSetDeath (+0xdcc = 2) with no op_et_eff.
        m.put(arm + BTL_KO_STATE, &[2]);
        m.put(arm + BTL_DEATH_EFFECT_STARTED, &[1]);
        m.put(boss + BTL_KO_STATE, &[2]);
        observe_boss_deaths(&m, true, 102, &mut s);
        // held while its death entry may still force the battle's end
        assert!(s.events.is_empty());
        for u in 103..=101 + BOSS_DEATH_WAIT {
            observe_boss_deaths(&m, true, u, &mut s);
            assert!(s.events.is_empty(), "update {u}");
        }
        observe_boss_deaths(&m, true, 102 + BOSS_DEATH_WAIT, &mut s);
        assert_eq!(s.events.len(), 1);
        let e = s.events.pop_front().unwrap();
        // stamped with the update it is let go on (the last finished one), not the KO's
        assert_eq!(
            (e.kind, e.update, e.slot, e.id, e.a, e.b, e.c, e.d),
            (EVENT_DEATH, 101 + BOSS_DEATH_WAIT, 15, 0x1066, 0x14, 1, 0, 0)
        );
        assert_eq!(e.position, [1.0, 2.0, 3.0]);

        // Subsequent updates do not fire again.
        observe_boss_deaths(&m, true, 120, &mut s);
        assert!(s.events.is_empty());

        // Reinforcement / revive reuses slot 0x14 (ko returns to 0, then dies again).
        m.put(boss + BTL_KO_STATE, &[0]);
        observe_boss_deaths(&m, true, 130, &mut s);
        m.put(boss + BTL_KO_STATE, &[2]);
        observe_boss_deaths(&m, true, 131, &mut s);
        observe_boss_deaths(&m, true, 140, &mut s);
        assert_eq!(s.events.len(), 1);
    }

    /// Review (B160): a held boss death is due on the update it is let go on, so the
    /// Remastered fade (`Update + 1`, 16 updates) starts from a whole body, at any game speed.
    #[test]
    fn a_held_boss_death_is_due_when_it_is_let_go() {
        let mut m = Fake::default();
        let (chr_base, top) = (0x0200_0000, 0x0300_0000);
        let boss = setup_btl_monster(&mut m, chr_base, top, 0x14, 15, 0x1066, [0.0; 3]);
        m.put(boss + BTL_DEATH_PATTERN, &[1]);
        m.put(boss + BTL_DEATH_KIND, &[1]);
        let mut s = State::default();
        observe_boss_deaths(&m, true, 6280, &mut s);
        m.put(boss + BTL_KO_STATE, &[2]);
        // at ×4 a snapshot can skip updates: the KO is seen at 6281, the next look at 6290
        observe_boss_deaths(&m, true, 6281, &mut s);
        observe_boss_deaths(&m, true, 6290, &mut s);
        let e = s.events.pop_front().expect("let go after the hold");
        assert_eq!(e.update, 6289, "due on the last finished update, not the KO's 6280");
        assert!(s.events.is_empty());
    }

    /// Lane B160: a boss whose death entry forces the battle's end (`BtlSetEndForced`: the
    /// Oblitzerator, whose body the next cutscene uses) is kept: no fallback death, so no fade
    /// and no pyreflies, whether the end is forced before its KO is seen or in the updates after.
    #[test]
    fn a_boss_that_forces_the_battles_end_is_kept() {
        let mut m = Fake::default();
        let (chr_base, top) = (0x0200_0000, 0x0300_0000);
        let boss = setup_btl_monster(&mut m, chr_base, top, 0x14, 15, 0x1066, [0.0; 3]);
        m.put(boss + BTL_DEATH_PATTERN, &[1]);
        m.put(boss + BTL_DEATH_KIND, &[1]);
        let mut s = State::default();
        observe_boss_deaths(&m, true, 100, &mut s);
        // KO, then the death entry forces the end two updates later
        m.put(boss + BTL_KO_STATE, &[2]);
        observe_boss_deaths(&m, true, 101, &mut s);
        observe_boss_deaths(&m, true, 102, &mut s);
        m.put(BTL_END_FORCED, &[2]);
        for u in 103..130 {
            observe_boss_deaths(&m, true, u, &mut s);
        }
        assert!(s.events.is_empty());
        assert!(s.boss_pending.iter().all(Option::is_none));

        // forced already when the KO is seen: nothing either
        let mut s = State::default();
        observe_boss_deaths(&m, true, 200, &mut s);
        for u in 201..230 {
            observe_boss_deaths(&m, true, u, &mut s);
        }
        assert!(s.events.is_empty());

        // leaving the battle drops a held death
        m.put(BTL_END_FORCED, &[0]);
        let mut s = State::default();
        m.put(boss + BTL_KO_STATE, &[0]);
        observe_boss_deaths(&m, true, 300, &mut s);
        m.put(boss + BTL_KO_STATE, &[2]);
        observe_boss_deaths(&m, true, 301, &mut s);
        observe_boss_deaths(&m, false, 302, &mut s);
        observe_boss_deaths(&m, true, 330, &mut s);
        assert!(s.events.is_empty());
    }

    /// Review (B160): the game's own victory writes its end status into `END_FORCED` too
    /// (`end_wait`, status 0x17 → 0x18). A boss killed last whose fallback death is still held
    /// (Sinspawn Geneaux, live at ×4: "kept: the battle's end is forced (2)") is let go, not
    /// kept; a script's forced end (status 1 or 2) still keeps it.
    #[test]
    fn the_games_own_battle_end_does_not_keep_a_boss() {
        let mut m = Fake::default();
        let (chr_base, top) = (0x0200_0000, 0x0300_0000);
        let boss = setup_btl_monster(&mut m, chr_base, top, 0x14, 15, 0x1066, [0.0; 3]);
        m.put(boss + BTL_DEATH_PATTERN, &[1]);
        m.put(boss + BTL_DEATH_KIND, &[1]);
        m.put(BTL_PROCESS_STATUS, &[1]);
        let mut s = State::default();
        observe_boss_deaths(&m, true, 100, &mut s);
        m.put(boss + BTL_KO_STATE, &[2]);
        observe_boss_deaths(&m, true, 101, &mut s);
        // the last foe is down: the end is known (2), then end_wait writes the victory (2)
        m.put(BTL_PROCESS_STATUS, &[2]);
        observe_boss_deaths(&m, true, 102, &mut s);
        m.put(BTL_PROCESS_STATUS, &[BTL_END_CLOSING]);
        m.put(BTL_END_FORCED, &[2]);
        for u in 103..=101 + BOSS_DEATH_WAIT {
            observe_boss_deaths(&m, true, u, &mut s);
        }
        observe_boss_deaths(&m, true, 102 + BOSS_DEATH_WAIT, &mut s);
        assert_eq!(s.events.len(), 1, "the boss's death is let go");
        assert!(!s.end_scripted);

        // the same byte written while the battle still runs (status 2) is the script's
        let mut m = Fake::default();
        let boss = setup_btl_monster(&mut m, chr_base, top, 0x14, 15, 0x1066, [0.0; 3]);
        m.put(boss + BTL_DEATH_PATTERN, &[1]);
        m.put(boss + BTL_DEATH_KIND, &[1]);
        m.put(BTL_PROCESS_STATUS, &[1]);
        let mut s = State::default();
        observe_boss_deaths(&m, true, 200, &mut s);
        m.put(boss + BTL_KO_STATE, &[2]);
        observe_boss_deaths(&m, true, 201, &mut s);
        m.put(BTL_END_FORCED, &[2]);
        m.put(BTL_PROCESS_STATUS, &[2]);
        observe_boss_deaths(&m, true, 202, &mut s);
        // and stays the script's when end_wait later rewrites it at 0x18
        m.put(BTL_PROCESS_STATUS, &[BTL_END_CLOSING]);
        for u in 203..230 {
            observe_boss_deaths(&m, true, u, &mut s);
        }
        assert!(s.events.is_empty(), "a scripted end keeps the boss");
    }

    #[test]
    fn escaped_bribed_ejected_stay_on_field_and_native_deaths_never_emit_fallback() {
        let mut m = Fake::default();
        let (chr_base, top) = (0x0200_0000, 0x0300_0000);
        // 0x14: escaped (+0xdcd = 1)
        let esc = setup_btl_monster(&mut m, chr_base, top, 0x14, 10, 0x1001, [0.0; 3]);
        m.put(esc + BTL_KO_STATE, &[2]);
        m.put(esc + BTL_DEATH_PATTERN, &[1]);
        m.put(esc + BTL_DEATH_KIND, &[1]);
        m.put(esc + BTL_ESCAPED, &[1]);
        // 0x15: bribed (+0x702 = 2, +0x701 = 2)
        let bribe = setup_btl_monster(&mut m, chr_base, top, 0x15, 11, 0x1002, [0.0; 3]);
        m.put(bribe + BTL_KO_STATE, &[2]);
        m.put(bribe + BTL_DEATH_PATTERN, &[1]);
        m.put(bribe + BTL_DEATH_KIND, &[2]);
        m.put(bribe + BTL_DEATH_LOOK, &[2]);
        // 0x16: ejected (+0x702 = 2, +0x701 = 3)
        let eject = setup_btl_monster(&mut m, chr_base, top, 0x16, 12, 0x1003, [0.0; 3]);
        m.put(eject + BTL_KO_STATE, &[2]);
        m.put(eject + BTL_DEATH_PATTERN, &[1]);
        m.put(eject + BTL_DEATH_KIND, &[2]);
        m.put(eject + BTL_DEATH_LOOK, &[3]);
        // 0x17: story boss staying on field (+0x3f5 = 0)
        let stay = setup_btl_monster(&mut m, chr_base, top, 0x17, 13, 0x1004, [0.0; 3]);
        m.put(stay + BTL_KO_STATE, &[2]);
        m.put(stay + BTL_DEATH_PATTERN, &[0]);
        m.put(stay + BTL_DEATH_KIND, &[1]);
        // 0x18: native op_et_eff already seen in seen.deaths even if +0x3f7 cleared
        let native = setup_btl_monster(&mut m, chr_base, top, 0x18, 14, 0x1005, [0.0; 3]);
        m.put(native + BTL_KO_STATE, &[2]);
        m.put(native + BTL_DEATH_PATTERN, &[3]);
        m.put(native + BTL_DEATH_KIND, &[1]);

        let mut s = State::default();
        s.seen.deaths.push_back(Death {
            update: 199,
            effect: 0x0001_0418,
            actor: 0x18,
            event: 7,
        });
        observe_boss_deaths(&m, true, 200, &mut s);
        assert!(s.events.is_empty());

        // Leaving battle resets boss_died so the next battle starts fresh.
        observe_boss_deaths(&m, false, 201, &mut s);
        assert_eq!(s.boss_died, [false; MONSTER_SLOTS]);
    }

    #[test]
    fn weapon_fire_tags_root_child_and_particle_draws_with_character_slot() {
        let mut m = Fake::default();
        let (chr_base, top) = (0x0200_0000, 0x0300_0000);
        // Lulu (battle actor 5) sits in g_ChrArray slot 4 with Firestrike effect 0x0001_0d05 at +0xe90.
        let lulu = setup_btl_monster(&mut m, chr_base, top, 5, 4, 0x0005, [0.0; 3]);
        let fire_id = eff_id(1, 0x0d, 5);
        m.put(lulu + BTL_WEAPON_FIRE_EFF, &fire_id.to_le_bytes());

        // Set up g_OpusBattle with root unit 3 (record 7 -> fire_id) and child unit 4 (parent 3, record 0).
        let (battle, units_base) = (0x0400_0000u32, 0x0410_0000u32);
        m.put(OPUS_BATTLE, &battle.to_le_bytes());
        m.put(battle + 0x20, &units_base.to_le_bytes());
        m.put(battle + 0x34, &16u16.to_le_bytes());
        m.put(ET_EFF + 7 * 0x20, &fire_id.to_le_bytes());

        let u3 = units_base + 3 * UNIT_SIZE;
        m.put(u3, &1u32.to_le_bytes());
        m.put(u3 + 0x14, &7u16.to_le_bytes());
        m.put(u3 + 0x1c, &3u16.to_le_bytes());

        let u4 = units_base + 4 * UNIT_SIZE;
        let part_addr = OP_PARTS + 2 * OP_PART_SIZE;
        let obj_addr = 0x0500_1200u32;
        m.put(u4, &1u32.to_le_bytes());
        m.put(u4 + 0x14, &0u16.to_le_bytes());
        m.put(u4 + 0x1c, &3u16.to_le_bytes());
        m.put(u4 + UNIT_PART, &part_addr.to_le_bytes());
        m.put(part_addr + 0x30, &obj_addr.to_le_bytes());

        let seen = Seen {
            weapon_fires: read_weapon_fires(&m, true),
            ..Default::default()
        };
        assert_eq!(seen.weapon_fires.len(), 1);
        assert_eq!(seen.weapon_fires[0].slot, 4);

        let w_root = owner_of(&m, &seen, u3);
        let w_child = owner_of(&m, &seen, u4);
        let parts = PartObjects::read(&m);
        let w_part = parts.owner_of(&m, &seen, obj_addr);
        assert_eq!(w_root >> 24, KIND_WEAPON_FIRE);
        assert_eq!(w_root & 0xff, 4);
        assert_eq!(w_child, w_root);
        assert_eq!(w_part, w_root);

        // Outside battle or after MsResetWeaponEffectAttribute clears +0xe90, no weapon fires are reported.
        assert!(read_weapon_fires(&m, false).is_empty());
        m.put(lulu + BTL_WEAPON_FIRE_EFF, &0u32.to_le_bytes());
        assert!(read_weapon_fires(&m, true).is_empty());
    }
}
