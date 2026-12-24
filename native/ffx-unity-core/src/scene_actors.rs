// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane mp-scene-actors): field characters lent to a mod, posed by it and given back; the leader hidden.
//
// Header block: native/include/ffx_unity_core.h (ffxu_scene_actor*).

//! A multiplayer mod shows what a friend's game shows: the same person at the same place with the same motion (the scene
//! mirror), or a person of the room who walks as the friend does (Possess), whose own character is then not seen. So a
//! mod may **borrow** characters of the room, **pose** them, and **hide the leader**. It names a slot of the game's
//! character table and the model it expects there; it never names an address, and nothing else is written.
//!
//! **Two sides.** Unity's thread only leaves wishes in [`Asked`]. The game's thread takes them up around its own step
//! of the characters (`Ch_CalcMain`, once a world tick, after the scripts ran): a pose is written right before it, so it
//! is what the step animates and what is drawn, whatever the character's script did in the same tick.
//!
//! **What is changed, and for how long.**
//!
//! | | |
//! | --- | --- |
//! | only during the step | speed 0, motion type 1 (the step then picks no walk or stand of its own), no ground, no collision |
//! | while lent | place, facing, the hide bit of the event scripts, the motion; the step of its script's worker (`Atel_WorkerFrame`: walking, turning, the talk and touch checks) waits |
//! | the hidden leader | that hide bit, and `+0x181`, which keeps the step running for who is hidden: he walks, and doors, triggers and encounters find him. What he carries is hidden with him |
//!
//! **Given back is what the game wants now**, not what it was at the start: before every pose the values are held against
//! the ones left there last, and one that differs is the script's own newer wish, kept for the end. A wish equal to ours
//! cannot be told that way, so the two calls that hide a character are hooked too. A motion starts again from its
//! beginning.
//!
//! **Everything goes back by itself** when the field stops being the player's: a room change, a battle, a cutscene
//! (the player's control or character goes, or a movie; a talk and the game's menus are the same), the title, and
//! [`SILENCE`] without a word from the frontend. The hooks on `AtelUcOff`, the battle's set-up and the characters'
//! disposal do it before the game goes on, so a scene or a battle never finds a lent character or saves a hidden one.
//! A slot that was freed or holds another model by then is not touched.
//!
//! With nothing lent and nobody hidden each hook costs one atomic load.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, MutexGuard, PoisonError};
use std::time::{Duration, Instant};

use ffx_bridge::{Host, Mem, Value};
use ffx_chara::layout as l;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

use crate::battle::Source;
use crate::heading::wrap;
use crate::map_jump::{
    ATTRACT_MAP, BATTLE, BATTLE_PENDING, CURRENT_MAP, JUMP_REQUEST, MOVIE_PLAYING, OPENING_MAP, TITLE_MAP,
};

/// The highest slot a scene message can name.
pub const MAX_SLOT: u32 = 127;
/// Characters lent at once.
pub const MAX_LENT: usize = 48;
/// Without a word from the frontend for this long, everything is given back.
pub const SILENCE: Duration = Duration::from_secs(10);
/// The farthest place from the room's origin a pose may name, on each axis.
const MAX_PLACE: f32 = 1e5;
const MAX_YAW: f32 = 4.0 * std::f32::consts::PI;
/// A step this long is no walk: the cloth starts anew there, as when a script places a character.
const JUMP: f32 = 60.0;
/// Ticks before a motion the room did not have is looked for again.
const LOOK_AGAIN: u8 = 30;

/// `Ch_CalcMain(dt)`: the characters' step of one world tick.
const CALC_MAIN: u32 = 0x0083_2e10;
/// `Atel_WorkerFrame(worker, level)`: a script worker's own step (moves, turns, talk and touch).
const WORKER_FRAME: u32 = 0x0086_66e0;
/// `Ch_SetHideEvent(chr, on)` and `Ch_SetHideCalc(chr, value)`.
const SET_HIDE_EVENT: u32 = 0x0082_b2c0;
const SET_HIDE_CALC: u32 = 0x0082_b280;
/// `AtelUcOff()`: the player loses the control.
const UC_OFF: u32 = 0x0087_19e0;
/// `AtelEventSetUpForBattleMusic` (it saves every character's work) and `AtelEventRemoveForBattle` (it frees them).
const SET_UP_FOR_BATTLE: u32 = 0x0086_6240;
const REMOVE_FOR_BATTLE: u32 = 0x0086_5dc0;
/// `Ch_Dispose(chr)` and `Ch_DisposeAll()`.
const DISPOSE: u32 = 0x0082_66f0;
const DISPOSE_ALL: u32 = 0x0082_68e0;
/// `Ch_SetSequence(chr, motion)`, `Ch_ResetMotion(chr)`, `Ch_MotionSetNull(chr)` (none at all), `Ch_ClothReset(chr)`.
const SET_SEQUENCE: u32 = 0x0083_7ac0;
const RESET_MOTION: u32 = 0x0082_b080;
const NO_MOTION: u32 = 0x0083_7540;
const CLOTH_RESET: u32 = 0x0082_4650;
/// `Ch_MoveMotion(chr)`: the stand, walk or run of a character by its speed, looping.
const MOVE_MOTION: u32 = 0x0083_5bb0;
/// `JobScheduleWait_Ch_CalcMiddle_Batch()`: until the jobs the step queued are done. They read a character's hide bytes
/// and write its flags on other threads, so nothing here changes either before. `Ch_CalcMiddle` waits for them itself
/// right after the step.
const STEP_JOBS_WAIT: u32 = 0x00a4_4b80;

const CHR_COUNT: u32 = 0x023c_44e0;
const CHR_ARRAY: u32 = 0x023c_44e4;
const MOST_SLOTS: u32 = 256;
/// `Sg_SetPlayer`'s character.
const PLAYER: u32 = 0x0130_0788;
/// Ctrl work 0 runs the field's event: bit 0 in use, bit 1 the player has the control.
const CTRL_WORK_0: u32 = 0x0132_5ba0;
/// The motion sequences that are loaded: the first of the first character (`Ch_SeqLink`).
const SEQUENCE_HEAD: u32 = 0x0130_11d8;
const MOST_SEQUENCES: u32 = 100;
/// A worker's character, and how it is bound (1: to a character).
const WORKER_CHR: u32 = 0x9c;
const WORKER_BOUND: u32 = 0xaa;

/// Of a character: the clip's first and last frame, whether a new motion has not reached its first clip yet, the
/// motion's program, the fall rate.
const CLIP_START: u32 = 0x718;
const CLIP_LAST: u32 = 0x71c;
const MOTION_NEW: u32 = 0x73e;
const MOTION_PROGRAM: u32 = 0x714;
/// `i16` 8.8: how far the clip goes in a tick; 0 once its rounds are over.
const CLIP_SPEED: u32 = 0x754;
const CLIP_RUNS: u16 = 0x100;
/// [`l::FLAGS`]: it plays a clip of its own, outside the motion sequences.
const F_RAW_CLIP: u32 = 1 << 6;
/// [`l::DIRTY`]: draw it anew without a blend, as the game sets when it shows a character.
const D_REDRAW: u32 = 1 << 2;
/// A motion type the step does nothing for.
const MOTION_TYPE_NONE: u8 = 1;

/// Hide the character.
pub const POSE_HIDE: u32 = 1;
/// Show it, also when its script hides it.
pub const POSE_SHOW: u32 = 2;
/// `frame` is given.
pub const POSE_FRAME: u32 = 4;
/// `clip_start` and `clip_end` are given.
pub const POSE_CLIP: u32 = 8;
/// `loops` is given.
pub const POSE_LOOPS: u32 = 16;
/// `gait` is given.
pub const POSE_GAIT: u32 = 32;
const POSE_ALL: u32 = POSE_HIDE | POSE_SHOW | POSE_FRAME | POSE_CLIP | POSE_LOOPS | POSE_GAIT;
/// The fastest gait a pose may name (a full run is about 37.7).
const MAX_GAIT: f32 = 200.0;

/// One pose (`ffxu_actor_pose`).
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct Pose {
    pub slot: u32,
    /// The game's own coordinates.
    pub x: f32,
    pub y: f32,
    pub z: f32,
    /// Radians.
    pub yaw: f32,
    /// `character << 16 | number`; 0: the one it has.
    pub motion: u32,
    /// 8.8 fixed, as the two ends of the clip (`clip_end` is one past the last value, as `Ch_SetMotionSeq` takes it).
    pub frame: i32,
    pub clip_start: i32,
    pub clip_end: i32,
    /// Rounds left; 0 for ever.
    pub loops: i32,
    /// Its own stand, walk or run for this motion speed (the leader's `+0x154`), where `motion` is 0 or not loaded.
    pub gait: f32,
    /// `POSE_*`.
    pub flags: u32,
}

/// Why everything was given back without being asked.
#[repr(u32)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum End {
    #[default]
    None = 0,
    RoomChange = 1,
    Battle = 2,
    Control = 3,
    NoField = 4,
    Silence = 5,
}

impl End {
    /// The refusal of a call made meanwhile.
    const fn refusal(self) -> &'static str {
        match self {
            Self::RoomChange => "the room is changing",
            Self::Battle => "not in a battle",
            Self::Control => "the player has no control now (a scene, a talk or a menu)",
            _ => "no field room is loaded",
        }
    }
}

/// One lent character (`ffxu_scene_actor`).
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Row {
    pub slot: u32,
    pub key: u32,
    /// `ROW_*`.
    pub flags: u32,
}
/// The game's thread has it (else it is asked for).
pub const ROW_HELD: u32 = 1;
/// It was posed.
pub const ROW_POSED: u32 = 2;
/// The motion last asked for is not loaded here: it keeps the one it had.
pub const ROW_NO_MOTION: u32 = 4;

/// `ffxu_scene_actors`.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Status {
    /// Characters lent.
    pub count: u32,
    pub leader_hidden: u32,
    /// The last [`End`].
    pub ended: u32,
    /// How many there were.
    pub ends: u32,
}

/// The game, as its own thread sees it: checked reads, writes, and calls.
trait Field: Source + Host {}
impl<T: Source + Host> Field for T {}

/// A value in mapped memory.
fn peek<T: Value>(src: &impl Source, at: u32) -> Option<T> {
    let mut b = [0u8; 16];
    let b = &mut b[..T::SIZE];
    src.read(at, b).then(|| T::from_bytes(b))
}

/// A value of a record [`present`] vouched for.
fn get<T: Value>(h: &impl Mem, at: u32) -> T {
    Mem::read(h, at)
}

/// The room, when it is the player's to walk in.
fn field(src: &impl Source) -> Result<u32, End> {
    let Some(map) = peek::<u32>(src, CURRENT_MAP).filter(|m| !matches!(*m, 0 | TITLE_MAP | OPENING_MAP | ATTRACT_MAP))
    else {
        return Err(End::NoField);
    };
    if [BATTLE, BATTLE_PENDING].iter().any(|&at| peek::<u8>(src, at) != Some(0)) {
        return Err(End::Battle);
    }
    if peek::<u32>(src, JUMP_REQUEST) != Some(0) {
        return Err(End::RoomChange);
    }
    if peek::<u32>(src, CHR_ARRAY).unwrap_or(0) == 0 {
        return Err(End::NoField);
    }
    let control = peek::<u8>(src, CTRL_WORK_0).is_some_and(|f| f & 3 == 3);
    if !control || player(src) == 0 || peek::<u32>(src, MOVIE_PLAYING).unwrap_or(0) != 0 {
        return Err(End::Control);
    }
    Ok(map)
}

fn player(src: &impl Source) -> u32 {
    peek(src, PLAYER).unwrap_or(0)
}

/// The record of `slot` and its model key, when a character lives there.
fn living(src: &impl Source, slot: u32) -> Option<(u32, u32)> {
    let count = peek::<i32>(src, CHR_COUNT).and_then(|n| u32::try_from(n).ok())?;
    let array = peek::<u32>(src, CHR_ARRAY).filter(|&a| a != 0)?;
    if slot >= count.min(MOST_SLOTS) {
        return None;
    }
    let chr = array.checked_add(slot * l::SIZE)?;
    peek::<u32>(src, chr.checked_add(l::SIZE - 4)?)?;
    (peek::<u8>(src, chr + l::ACTIVE)? != 0).then_some((chr, u32::from(peek::<u16>(src, chr + l::ID)?)))
}

/// Whether the character `key` still lives at `chr`.
fn present(src: &impl Source, slot: u32, key: u32, chr: u32) -> bool {
    living(src, slot) == Some((chr, key))
}

/// The record of the character `key` in `slot`, when it is one that can be lent.
fn lendable(src: &impl Source, slot: u32, key: u32) -> Result<u32, String> {
    let Some((chr, id)) = living(src, slot) else {
        return Err(format!("nobody is in slot {slot}"));
    };
    if id != key {
        return Err(format!("another character is in slot {slot} (model {id:#x}, not {key:#x})"));
    }
    if key >> 12 > 2 {
        return Err("only the party's models, people and monsters can be borrowed".into());
    }
    if chr == player(src) {
        return Err("the player's own character cannot be borrowed".into());
    }
    if peek::<u32>(src, chr + l::BIND_PARENT) != Some(0) {
        return Err(format!("the character in slot {slot} is carried by another"));
    }
    if peek::<u32>(src, chr + l::FLAGS).is_none_or(|f| f & F_RAW_CLIP != 0) {
        return Err(format!("the game animates the character in slot {slot} by itself now"));
    }
    Ok(chr)
}

fn check_pose(p: &Pose) -> Result<(), &'static str> {
    if ![p.x, p.y, p.z].iter().all(|v| v.is_finite() && v.abs() <= MAX_PLACE) {
        return Err("the place is out of range");
    }
    if !p.yaw.is_finite() || p.yaw.abs() > MAX_YAW {
        return Err("the yaw is out of range");
    }
    if p.flags & !POSE_ALL != 0 || p.flags & (POSE_HIDE | POSE_SHOW) == POSE_HIDE | POSE_SHOW {
        return Err("unknown flags");
    }
    if p.flags & POSE_FRAME != 0 && p.frame < 0 {
        return Err("the frame is out of range");
    }
    if p.flags & POSE_CLIP != 0 && (p.clip_start < 0 || p.clip_end <= p.clip_start) {
        return Err("the clip is out of range");
    }
    if p.flags & POSE_LOOPS != 0 && !(0..=0x7fff).contains(&p.loops) {
        return Err("the loops are out of range");
    }
    if p.flags & POSE_GAIT != 0 && !(0.0..=MAX_GAIT).contains(&p.gait) {
        return Err("the gait is out of range");
    }
    Ok(())
}

/// Whether `Ch_SetSequence(chr, motion)` would find the motion: asked first, since a miss marks the character.
fn has_motion(src: &impl Source, chr: u32, motion: u32) -> bool {
    let (key, number) = (motion >> 16, motion & 0xffff);
    let is_key = |at: u32| peek::<i16>(src, at).is_some_and(|k| u32::try_from(k) == Ok(key));
    // another character's motions need this one's bone list for them
    let foreign = || -> Option<bool> {
        let block = peek::<u32>(src, chr + l::BLK)?;
        let (list, count) = if peek::<u8>(src, block.checked_add(0x70)?)? & 1 == 0 {
            let t = peek::<u32>(src, block + 0x10c).filter(|&t| t != 0)?;
            (t.checked_add(0x10)?, peek::<i32>(src, t + 4)?)
        } else {
            let list = peek::<u32>(src, block + 0x114).filter(|&t| t != 0)?;
            (list, i32::from(peek::<i16>(src, block + 0x110)?))
        };
        let count = u32::try_from(count).unwrap_or(0).min(4096);
        Some((0..count).any(|i| peek::<u32>(src, list.wrapping_add(4 * i)).is_some_and(is_key)))
    };
    if peek::<u16>(src, chr + l::ID).map(u32::from) != Some(key) && foreign() != Some(true) {
        return false;
    }
    let next = |at: u32| peek::<u32>(src, at).unwrap_or(0);
    let mut s = next(SEQUENCE_HEAD);
    let mut left = MOST_SEQUENCES;
    while s != 0 && left > 0 && !is_key(s.wrapping_add(4)) {
        s = next(s.wrapping_add(0xc));
        left -= 1;
    }
    while s != 0 && left > 0 {
        let data = next(s);
        let count = peek::<i16>(src, data.wrapping_add(8)).and_then(|n| u32::try_from(n).ok()).unwrap_or(0);
        let list = next(data.wrapping_add(0xc));
        if (0..count).any(|i| peek::<u16>(src, list.wrapping_add(16 * i)).map(u32::from) == Some(number)) {
            return true;
        }
        s = next(s.wrapping_add(8));
        left -= 1;
    }
    false
}

/// Whether the motion that was just started plays at most one clip: a count of rounds is for that clip then.
fn one_clip(src: &impl Source, chr: u32) -> bool {
    let mut at = peek::<u32>(src, chr + MOTION_PROGRAM).unwrap_or(0);
    let mut clips = 0;
    for _ in 0..32 {
        let Some(op) = peek::<u8>(src, at) else { return false };
        at = at.wrapping_add(match op {
            0 | 5 => return clips <= 1,
            1 => {
                clips += 1;
                9
            }
            2 => 1,
            3 | 6 => 3,
            _ => return false,
        });
    }
    false
}

// ---- what is asked

#[derive(Clone, Copy)]
struct Loan {
    /// Tells a loan from an earlier one of the same slot.
    id: u64,
    slot: u32,
    key: u32,
    pose: Option<Pose>,
    /// Counts the poses.
    serial: u32,
    held: bool,
    no_motion: bool,
}

/// What the frontend asked for. Never locked while the game's code runs.
struct Asked {
    loans: Vec<Loan>,
    leader: bool,
    last_id: u64,
    /// The room it was asked in.
    map: u32,
    heard: Option<Instant>,
    ended: End,
    ends: u32,
}

impl Asked {
    const fn new() -> Self {
        Self { loans: Vec::new(), leader: false, last_id: 0, map: 0, heard: None, ended: End::None, ends: 0 }
    }
    fn wants_nothing(&self) -> bool {
        self.loans.is_empty() && !self.leader
    }
    fn loan(&mut self, slot: u32) -> Result<&mut Loan, String> {
        if slot > MAX_SLOT {
            return Err(format!("the slot must be 0 to {MAX_SLOT}"));
        }
        self.loans.iter_mut().find(|l| l.slot == slot).ok_or_else(|| format!("slot {slot} is not borrowed"))
    }
    fn by_id(&mut self, id: u64) -> Option<&mut Loan> {
        self.loans.iter_mut().find(|l| l.id == id)
    }
    fn drop_loan(&mut self, id: u64) {
        self.loans.retain(|l| l.id != id);
    }
}

// ---- what the game's thread holds

/// The values of a character that a loan changes.
#[derive(Clone, Copy, PartialEq)]
struct Values {
    place: [u32; 3],
    rot: u32,
    dir: u32,
    hide: bool,
    motion: u32,
}

impl Values {
    fn read(h: &impl Mem, chr: u32) -> Self {
        Self {
            place: get(h, chr + l::POS),
            rot: get(h, chr + l::ROT),
            dir: get(h, chr + l::DIR),
            hide: hidden(h, chr),
            motion: get(h, chr + l::MOTION_ID),
        }
    }
}

/// How a motion goes on after it was started again.
#[derive(Clone, Copy)]
struct Playing {
    /// `Ch_MoveMotion` leaves it alone.
    scripted: u8,
    loops: u16,
}

impl Playing {
    fn read(h: &impl Mem, chr: u32) -> Self {
        // the count asked for, until the clip has it
        let asked: u16 = get(h, chr + l::MOTION_LOOP);
        let left: u16 = get(h, chr + l::MOTION_LOOPS_LEFT);
        let loops = match (asked, left) {
            (0xffff, 0) if get::<u16>(h, chr + CLIP_SPEED) == 0 => 1, // over, not endless
            (0xffff, left) => left,
            (asked, _) => asked,
        };
        Self { scripted: get(h, chr + l::MOTION_SCRIPTED), loops }
    }
}

/// What the characters' step must not see of a lent one; the script's own again right after.
#[derive(Clone, Copy)]
struct Aside {
    speed: u32,
    fall: u32,
    motion_type: u8,
    ground: u8,
    flags: u32,
}

const ASIDE_FLAGS: u32 = l::F_MAP_ID | l::F_NO_BODY_HIT;

impl Aside {
    fn put(h: &mut impl Mem, chr: u32) -> Self {
        let flags: u32 = get(h, chr + l::FLAGS);
        let old = Self {
            speed: get(h, chr + l::SP),
            fall: get(h, chr + l::GRAV),
            motion_type: get(h, chr + l::MOTION_TYPE),
            ground: get(h, chr + l::GRAV_MODE),
            flags: flags & ASIDE_FLAGS,
        };
        h.write(chr + l::SP, 0f32);
        h.write(chr + l::VEL_Y, 0f32); // the step uses it up
        h.write(chr + l::MOTION_TYPE, MOTION_TYPE_NONE);
        h.write(chr + l::GRAV_MODE, 0u8);
        h.write(chr + l::FLAGS, flags | ASIDE_FLAGS);
        old
    }
    fn back(self, h: &mut impl Mem, chr: u32) {
        h.write(chr + l::SP, self.speed);
        h.write(chr + l::GRAV, self.fall);
        h.write(chr + l::MOTION_TYPE, self.motion_type);
        h.write(chr + l::GRAV_MODE, self.ground);
        let flags: u32 = get(h, chr + l::FLAGS);
        h.write(chr + l::FLAGS, flags & !ASIDE_FLAGS | self.flags);
    }
}

struct Held {
    loan: u64,
    slot: u32,
    key: u32,
    chr: u32,
    /// The game's own values, for the end.
    own: Values,
    playing: Playing,
    /// What was there when this module last looked: anything else since is the game's.
    left: Values,
    aside: Option<Aside>,
    /// The last pose taken up, and whether its frame is still to be set.
    serial: u32,
    seek: bool,
    /// The game's own motion runs with a pose's rounds.
    rounds: bool,
    /// A pose played something: how the motion goes on is no longer the script's, even where it is the same one again.
    played: bool,
    /// A motion the room did not have, and the ticks until it is looked for again.
    missing: Option<(u32, u8)>,
}

fn hidden(h: &impl Mem, chr: u32) -> bool {
    get::<u8>(h, chr + l::HIDE) & l::HIDE_EVENT != 0
}

fn set_hidden(h: &mut impl Mem, chr: u32, on: bool) {
    let hide: u8 = get(h, chr + l::HIDE);
    if (hide & l::HIDE_EVENT != 0) == on {
        return;
    }
    if !on {
        let dirty: u32 = get(h, chr + l::DIRTY);
        h.write(chr + l::DIRTY, dirty | D_REDRAW);
    }
    h.write(chr + l::HIDE, hide ^ l::HIDE_EVENT);
}

/// What `Ch_SetPos3` does, without its one-time skip.
fn set_place(h: &mut impl Host, chr: u32, place: [u32; 3]) {
    let old: [u32; 3] = get(h, chr + l::POS);
    if old == place {
        return;
    }
    h.write(chr + l::POS, place);
    let whole: [u32; 4] = get(h, chr + l::POS);
    h.write(chr + l::POS_NEXT, whole);
    let flags: u32 = get(h, chr + l::FLAGS);
    h.write(chr + l::FLAGS, flags | l::F_POS_SET);
    h.write(chr + l::PNUM, -1i16);
    let far = old.iter().zip(place).any(|(a, b)| (f32::from_bits(*a) - f32::from_bits(b)).abs() > JUMP);
    if far {
        h.call(CLOTH_RESET, &[chr]);
    }
}

impl Held {
    fn take(h: &impl Mem, loan: &Loan, chr: u32) -> Self {
        let now = Values::read(h, chr);
        Self {
            loan: loan.id,
            slot: loan.slot,
            key: loan.key,
            chr,
            own: now,
            playing: Playing::read(h, chr),
            left: now,
            aside: None,
            serial: 0,
            seek: false,
            rounds: false,
            played: false,
            missing: None,
        }
    }

    fn present(&self, src: &impl Source) -> bool {
        present(src, self.slot, self.key, self.chr)
    }

    /// Still one that can be lent.
    fn stays(&self, src: &impl Source) -> bool {
        self.present(src) && self.chr != player(src) && peek::<u32>(src, self.chr + l::BIND_PARENT) == Some(0)
    }

    /// What the game changed since the last look is what it wants back.
    fn learn(&mut self, h: &impl Mem) {
        let now = Values::read(h, self.chr);
        if now.place != self.left.place {
            self.own.place = now.place;
        }
        if now.rot != self.left.rot {
            self.own.rot = now.rot;
        }
        if now.dir != self.left.dir {
            self.own.dir = now.dir;
        }
        if now.hide != self.left.hide {
            self.own.hide = now.hide;
        }
        if now.motion != self.left.motion {
            self.own.motion = now.motion;
            self.playing = Playing::read(h, self.chr);
            self.rounds = false;
            self.played = false;
        } else if !self.played && !self.rounds {
            self.playing = Playing::read(h, self.chr); // still its own: how far it is by now
        }
        self.left = now;
    }

    fn apply<H: Field>(&mut self, h: &mut H, p: &Pose, serial: u32) {
        let chr = self.chr;
        set_place(h, chr, [p.x, p.y, p.z].map(f32::to_bits));
        let yaw = wrap(p.yaw);
        h.write(chr + l::ROT, yaw);
        h.write(chr + l::DIR, yaw);
        set_hidden(h, chr, p.flags & POSE_HIDE != 0 || p.flags & POSE_SHOW == 0 && self.own.hide);
        if self.serial != serial {
            self.serial = serial;
            self.seek = p.flags & (POSE_FRAME | POSE_LOOPS) != 0;
        }
        let plays = |h: &H| (get::<u32>(h, chr + l::MOTION_ID), get::<u8>(h, chr + l::MOTION_SCRIPTED));
        let before = plays(h);
        self.start(h, p.motion);
        if p.flags & POSE_GAIT != 0 && (p.motion == 0 || self.missing.is_some()) {
            // the step's own speed is 0 (see `Aside`), or it would walk away from the pose
            let speed: u32 = get(h, chr + l::SP);
            h.write(chr + l::SP, p.gait);
            h.write(chr + l::MOTION_SCRIPTED, 0u8);
            h.call(MOVE_MOTION, &[chr]);
            h.write(chr + l::SP, speed);
        }
        self.played |= plays(h) != before;
        if self.seek && self.missing.is_none() && get::<u8>(h, chr + MOTION_NEW) == 0 {
            self.seek = false;
            self.rounds |= seek(h, chr, p) && self.own.motion == get::<u32>(h, chr + l::MOTION_ID);
        }
    }

    /// Starts `motion` unless it plays or the room does not have it.
    fn start<H: Field>(&mut self, h: &mut H, motion: u32) {
        let chr = self.chr;
        if motion == 0 || get::<u32>(h, chr + l::MOTION_ID) == motion {
            self.missing = None;
            return;
        }
        if let Some((m, left @ 1..)) = self.missing
            && m == motion
        {
            self.missing = Some((m, left - 1));
            return;
        }
        if has_motion(h, chr, motion) {
            h.call(SET_SEQUENCE, &[chr, motion]);
        }
        self.missing = (get::<u32>(h, chr + l::MOTION_ID) != motion).then_some((motion, LOOK_AGAIN));
    }

    fn give_back<H: Field>(mut self, h: &mut H) {
        if !self.present(h) {
            return;
        }
        if let Some(aside) = self.aside.take() {
            aside.back(h, self.chr);
        }
        self.learn(h);
        let (chr, own) = (self.chr, self.own);
        set_place(h, chr, own.place);
        h.write(chr + l::ROT, own.rot);
        h.write(chr + l::DIR, own.dir);
        set_hidden(h, chr, own.hide);
        if self.played {
            h.call(RESET_MOTION, &[chr]);
            if own.motion == 0 {
                // one that waits unseen never played anything
                h.call(NO_MOTION, &[chr]);
                h.write(chr + l::MOTION_SCRIPTED, self.playing.scripted);
            } else if has_motion(h, chr, own.motion) {
                // without it the step after picks a stand or a walk by itself
                h.call(SET_SEQUENCE, &[chr, own.motion]);
                if one_clip(h, chr) {
                    h.write(chr + l::MOTION_LOOP, self.playing.loops);
                }
                h.write(chr + l::MOTION_SCRIPTED, self.playing.scripted);
            }
        } else if self.rounds {
            h.write(chr + l::MOTION_LOOPS_LEFT, self.playing.loops);
            h.write(chr + CLIP_SPEED, CLIP_RUNS);
        }
    }
}

/// Puts the pose's frame and rounds into the clip that plays, when it is the pose's own. Whether the rounds were set.
fn seek(h: &mut impl Mem, chr: u32, p: &Pose) -> bool {
    let (start, last): (i32, i32) = (get(h, chr + CLIP_START), get(h, chr + CLIP_LAST));
    if p.flags & POSE_CLIP != 0 && (p.clip_start, p.clip_end) != (start, last.wrapping_add(1)) {
        return false;
    }
    let mut rounds = false;
    if p.flags & POSE_LOOPS != 0
        && let Ok(loops) = u16::try_from(p.loops)
    {
        h.write(chr + l::MOTION_LOOPS_LEFT, loops);
        h.write(chr + CLIP_SPEED, CLIP_RUNS); // one that was over plays again
        rounds = true;
    }
    if p.flags & POSE_FRAME != 0 && (start..=last).contains(&p.frame) {
        h.write(chr + l::MOTION_FRAME, p.frame);
    }
    rounds
}

/// One hidden character: the leader, or what he carries.
struct Veiled {
    slot: u32,
    key: u32,
    chr: u32,
    /// Whether the game hides it too.
    own: bool,
}

impl Veiled {
    fn unveil(&self, h: &mut impl Field) {
        if !self.own && present(h, self.slot, self.key, self.chr) {
            set_hidden(h, self.chr, false);
        }
    }
}

fn carried_by(src: &impl Source, chr: u32, by: u32) -> bool {
    peek::<u32>(src, chr + l::BIND_PARENT) == Some(by)
}

struct Leader {
    who: Veiled,
    /// The game's own `+0x181`.
    calc: u8,
    carried: Vec<Veiled>,
}

impl Leader {
    fn slot_of(src: &impl Source, chr: u32) -> Option<u32> {
        let array = peek::<u32>(src, CHR_ARRAY)?;
        let slot = chr.checked_sub(array)? / l::SIZE;
        (slot < MOST_SLOTS && array + slot * l::SIZE == chr).then_some(slot)
    }

    fn take(h: &impl Field, chr: u32) -> Option<Self> {
        let slot = Self::slot_of(h, chr)?;
        let (_, key) = living(h, slot)?;
        let who = Veiled { slot, key, chr, own: hidden(h, chr) };
        Some(Self { who, calc: get(h, chr + l::HIDE_CALC), carried: Vec::new() })
    }

    fn present(&self, src: &impl Source) -> bool {
        present(src, self.who.slot, self.who.key, self.who.chr)
    }

    /// `first`: nothing was hidden yet, so what is seen says nothing about the game's newer wish.
    fn veil(&mut self, h: &mut impl Field, first: bool) {
        let chr = self.who.chr;
        if !first {
            if !hidden(h, chr) {
                self.who.own = false;
            }
            let calc: u8 = get(h, chr + l::HIDE_CALC);
            if calc != 1 {
                self.calc = calc;
            }
        }
        set_hidden(h, chr, true);
        h.write(chr + l::HIDE_CALC, 1u8);
        self.carried.retain(|v| {
            let still = present(h, v.slot, v.key, v.chr) && carried_by(h, v.chr, chr);
            if !still {
                v.unveil(h);
            }
            still
        });
        for v in &mut self.carried {
            if !hidden(h, v.chr) {
                v.own = false;
                set_hidden(h, v.chr, true);
            }
        }
        let count = peek::<i32>(h, CHR_COUNT).and_then(|n| u32::try_from(n).ok()).unwrap_or(0).min(MOST_SLOTS);
        for slot in 0..count {
            if let Some((c, key)) = living(h, slot)
                && carried_by(h, c, chr)
                && self.carried.iter().all(|v| v.chr != c)
            {
                self.carried.push(Veiled { slot, key, chr: c, own: hidden(h, c) });
                set_hidden(h, c, true);
            }
        }
    }

    fn unveil(self, h: &mut impl Field) {
        if self.present(h) && get::<u8>(h, self.who.chr + l::HIDE_CALC) == 1 {
            h.write(self.who.chr + l::HIDE_CALC, self.calc);
        }
        for v in std::iter::once(&self.who).chain(&self.carried) {
            v.unveil(h);
        }
    }
}

struct Kept {
    held: Vec<Held>,
    leader: Option<Leader>,
    /// The loans of this tick (kept for its memory).
    loans: Vec<Loan>,
}

impl Kept {
    const fn new() -> Self {
        Self { held: Vec::new(), leader: None, loans: Vec::new() }
    }
}

/// Everything this module knows.
pub struct Desk {
    /// Something is asked for or held: the hooks' one load otherwise. Changed only under `asked`.
    active: AtomicBool,
    asked: Mutex<Asked>,
    /// The game thread's; Unity's thread locks it only to forget it, with the game stopped.
    kept: Mutex<Kept>,
}

fn lock<T>(m: &Mutex<T>) -> MutexGuard<'_, T> {
    m.lock().unwrap_or_else(PoisonError::into_inner)
}

impl Desk {
    pub const fn new() -> Self {
        Self { active: AtomicBool::new(false), asked: Mutex::new(Asked::new()), kept: Mutex::new(Kept::new()) }
    }

    pub fn active(&self) -> bool {
        self.active.load(Ordering::Acquire)
    }

    // ---- Unity's thread

    /// Asks for the character `key` in `slot`.
    ///
    /// # Errors
    /// Why it cannot be lent.
    pub fn borrow(&self, src: &impl Source, slot: u32, key: u32, now: Instant) -> Result<(), String> {
        if slot > MAX_SLOT {
            return Err(format!("the slot must be 0 to {MAX_SLOT}"));
        }
        let map = field(src).map_err(End::refusal)?;
        let mut asked = lock(&self.asked);
        if asked.loans.iter().any(|l| l.slot == slot) {
            return Err(format!("slot {slot} is borrowed already"));
        }
        if asked.loans.len() >= MAX_LENT {
            return Err(format!("at most {MAX_LENT} characters can be borrowed at once"));
        }
        lendable(src, slot, key)?;
        if asked.wants_nothing() {
            asked.map = map;
        }
        asked.last_id += 1;
        let id = asked.last_id;
        asked.loans.push(Loan { id, slot, key, pose: None, serial: 0, held: false, no_motion: false });
        asked.heard = Some(now);
        self.active.store(true, Ordering::Release);
        Ok(())
    }

    /// The pose a lent character has from the next world tick on.
    ///
    /// # Errors
    /// When it is not lent, or a value is out of range (the last pose stays).
    pub fn pose(&self, p: &Pose, now: Instant) -> Result<(), String> {
        let mut asked = lock(&self.asked);
        let loan = asked.loan(p.slot)?;
        check_pose(p)?;
        loan.pose = Some(*p);
        loan.serial = loan.serial.wrapping_add(1).max(1);
        asked.heard = Some(now);
        Ok(())
    }

    /// Gives one back (the game's thread does it at its next step or frame).
    ///
    /// # Errors
    /// When it is not lent.
    pub fn release(&self, slot: u32, now: Instant) -> Result<(), String> {
        let mut asked = lock(&self.asked);
        let id = asked.loan(slot)?.id;
        asked.drop_loan(id);
        asked.heard = Some(now);
        Ok(())
    }

    /// Gives every character back, and with `leader` shows him too.
    pub fn release_all(&self, leader: bool, now: Instant) {
        let mut asked = lock(&self.asked);
        asked.loans.clear();
        asked.leader &= !leader;
        asked.heard = Some(now);
    }

    /// Hides or shows the leader.
    ///
    /// # Errors
    /// Hiding only: outside a field the player walks in.
    pub fn hide_leader(&self, src: &impl Source, hide: bool, now: Instant) -> Result<(), String> {
        let map = if hide { Some(field(src).map_err(End::refusal)?) } else { None };
        let mut asked = lock(&self.asked);
        if let Some(map) = map {
            if asked.wants_nothing() {
                asked.map = map;
            }
            self.active.store(true, Ordering::Release);
        }
        asked.leader = hide;
        asked.heard = Some(now);
        Ok(())
    }

    /// The frontend is there (see [`SILENCE`]).
    pub fn beat(&self, now: Instant) {
        if self.active() {
            lock(&self.asked).heard = Some(now);
        }
    }

    /// Where things stand; the lent characters into `rows`, as many as fit.
    pub fn status(&self, rows: &mut [Row]) -> Status {
        let asked = lock(&self.asked);
        for (row, l) in rows.iter_mut().zip(&asked.loans) {
            let flag = |on: bool, bit: u32| if on { bit } else { 0 };
            let flags = flag(l.held, ROW_HELD) | flag(l.pose.is_some(), ROW_POSED) | flag(l.no_motion, ROW_NO_MOTION);
            *row = Row { slot: l.slot, key: l.key, flags };
        }
        Status {
            count: u32::try_from(asked.loans.len()).unwrap_or(0),
            leader_hidden: u32::from(asked.leader),
            ended: asked.ended as u32,
            ends: asked.ends,
        }
    }

    /// Forgets everything (`Game::stop`: there is no game to give it back to).
    pub fn reset(&self) {
        let mut asked = lock(&self.asked);
        let last_id = asked.last_id;
        *asked = Asked { last_id, ..Asked::new() };
        self.active.store(false, Ordering::Release);
        drop(asked);
        *lock(&self.kept) = Kept::new();
    }

    // ---- the game's thread

    /// Runs `f` on what is held, with no lock over the game's code.
    fn with_kept<R>(&self, f: impl FnOnce(&mut Kept) -> R) -> R {
        let mut kept = std::mem::replace(&mut *lock(&self.kept), Kept::new());
        let r = f(&mut kept);
        *lock(&self.kept) = kept;
        r
    }

    /// Gives back what is no longer asked for, or everything when the field is not the player's any more.
    fn boundary(&self, h: &mut impl Field, now: Instant) {
        if !self.active() {
            return;
        }
        h.call(STEP_JOBS_WAIT, &[]);
        let (silent, map) = {
            let asked = lock(&self.asked);
            (asked.heard.is_none_or(|t| now.saturating_duration_since(t) > SILENCE), asked.map)
        };
        let wanted = !lock(&self.asked).wants_nothing();
        let end = match field(h) {
            Err(end) => end,
            Ok(m) if m != map && wanted => End::RoomChange,
            Ok(_) if silent && wanted => End::Silence,
            Ok(_) => End::None,
        };
        if end != End::None {
            self.give_all_back(h, end);
            return;
        }
        self.with_kept(|kept| {
            let mut i = 0;
            while i < kept.held.len() {
                let held = &kept.held[i];
                let lent = lock(&self.asked).by_id(held.loan).is_some();
                if lent && held.stays(h) {
                    i += 1;
                    continue;
                }
                let held = kept.held.swap_remove(i);
                lock(&self.asked).drop_loan(held.loan);
                held.give_back(h);
            }
            let hide = lock(&self.asked).leader;
            if kept.leader.as_ref().is_some_and(|k| !hide || k.who.chr != player(h) || !k.present(h))
                && let Some(leader) = kept.leader.take()
            {
                leader.unveil(h);
            }
            let asked = lock(&self.asked);
            if asked.wants_nothing() && kept.held.is_empty() && kept.leader.is_none() {
                self.active.store(false, Ordering::Release);
            }
        });
    }

    /// Before the characters' step: the poses.
    fn before(&self, h: &mut impl Field, now: Instant) {
        self.boundary(h, now);
        if !self.active() {
            return;
        }
        self.with_kept(|kept| {
            let hide = {
                let asked = lock(&self.asked);
                kept.loans.clear();
                kept.loans.extend_from_slice(&asked.loans);
                asked.leader
            };
            for loan in &kept.loans {
                let at = kept.held.iter().position(|a| a.loan == loan.id).or_else(|| {
                    // looked at again here: the ask was made beside a running game
                    let chr = lendable(h, loan.slot, loan.key).ok()?;
                    kept.held.push(Held::take(h, loan, chr));
                    Some(kept.held.len() - 1)
                });
                let Some(at) = at else {
                    lock(&self.asked).drop_loan(loan.id);
                    continue;
                };
                let held = &mut kept.held[at];
                held.learn(h);
                if let Some(p) = &loan.pose {
                    held.apply(h, p, loan.serial);
                }
                held.aside = Some(Aside::put(h, held.chr));
                let no_motion = held.missing.is_some();
                if (loan.held, loan.no_motion) != (true, no_motion)
                    && let Some(l) = lock(&self.asked).by_id(loan.id)
                {
                    (l.held, l.no_motion) = (true, no_motion);
                }
            }
            if hide {
                let first = kept.leader.is_none();
                if first {
                    kept.leader = Leader::take(h, player(h));
                }
                if let Some(leader) = &mut kept.leader {
                    leader.veil(h, first);
                }
            }
        });
    }

    /// After it: the script's own values back in place.
    fn after(&self, h: &mut impl Field) {
        if !self.active() {
            return;
        }
        self.with_kept(|kept| {
            if !kept.held.is_empty() || kept.leader.is_some() {
                h.call(STEP_JOBS_WAIT, &[]);
            }
            for held in &mut kept.held {
                if held.present(h) {
                    if let Some(aside) = held.aside.take() {
                        aside.back(h, held.chr);
                    }
                    held.left = Values::read(h, held.chr);
                }
            }
        });
    }

    fn give_all_back(&self, h: &mut impl Field, why: End) {
        if !self.active() {
            return;
        }
        h.call(STEP_JOBS_WAIT, &[]); // a second tick in a frame begins while the first one's jobs still run
        {
            let mut asked = lock(&self.asked);
            if !asked.wants_nothing() {
                asked.ended = why;
                asked.ends = asked.ends.wrapping_add(1);
            }
            asked.loans.clear();
            asked.leader = false;
        }
        self.with_kept(|kept| {
            for held in kept.held.drain(..) {
                held.give_back(h);
            }
            if let Some(leader) = kept.leader.take() {
                leader.unveil(h);
            }
        });
        let asked = lock(&self.asked);
        if asked.wants_nothing() {
            self.active.store(false, Ordering::Release);
        }
    }

    /// The game frees `chr`: it is lent no more, and not touched again.
    fn disposed(&self, chr: u32) {
        self.with_kept(|kept| {
            if let Some(i) = kept.held.iter().position(|a| a.chr == chr) {
                let held = kept.held.swap_remove(i);
                lock(&self.asked).drop_loan(held.loan);
            }
            if kept.leader.as_ref().is_some_and(|k| k.who.chr == chr) {
                kept.leader = None;
            } else if let Some(leader) = &mut kept.leader {
                leader.carried.retain(|v| v.chr != chr);
            }
        });
    }

    /// The game just hid or showed `chr` for a script.
    fn game_hides(&self, chr: u32, on: bool) {
        let mut kept = lock(&self.kept);
        if let Some(held) = kept.held.iter_mut().find(|a| a.chr == chr) {
            held.own.hide = on;
            held.left.hide = on;
        }
        if let Some(leader) = &mut kept.leader {
            for v in std::iter::once(&mut leader.who).chain(&mut leader.carried) {
                if v.chr == chr {
                    v.own = on;
                }
            }
        }
    }

    /// The game just set `+0x181` of `chr`.
    fn game_hides_calc(&self, chr: u32, value: u8) {
        if let Some(leader) = lock(&self.kept).leader.as_mut().filter(|k| k.who.chr == chr) {
            leader.calc = value;
        }
    }

    /// Whether `worker` runs a lent character.
    fn holds_worker(&self, src: &impl Source, worker: u32) -> bool {
        let kept = lock(&self.kept);
        !kept.held.is_empty()
            && peek::<u8>(src, worker.wrapping_add(WORKER_BOUND)) == Some(1)
            && peek::<u32>(src, worker.wrapping_add(WORKER_CHR)).is_some_and(|c| kept.held.iter().any(|a| a.chr == c))
    }
}

pub static DESK: Desk = Desk::new();

// ---- the hooks

/// The executor as a [`Field`].
struct Live<'a>(&'a mut Exec);

impl Mem for Live<'_> {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) {
        self.0.arena().read_bytes(addr, out);
    }
    fn write_bytes(&mut self, addr: u32, data: &[u8]) {
        self.0.arena().write_bytes(addr, data);
    }
    fn image_base(&self) -> u32 {
        ffx_bridge::IMAGE_BASE
    }
}

impl Host for Live<'_> {
    fn call(&mut self, addr: u32, args: &[u32]) -> u32 {
        // a stop of the game ends the frame by itself
        self.0.call_cdecl(addr, args).unwrap_or(0)
    }
}

impl Source for Live<'_> {
    fn read(&self, addr: u32, out: &mut [u8]) -> bool {
        Source::read(self.0.arena(), addr, out)
    }
}

type Hook = fn(&mut Exec, &Args, Next) -> Ret;

/// Hooks the characters' step and what must not find one lent (before the boot).
pub fn register(table: &mut Table) {
    let hooks: [(u32, Hook); 9] = [
        (CALC_MAIN, on_calc_main),
        (WORKER_FRAME, on_worker_frame),
        (SET_HIDE_EVENT, on_set_hide_event),
        (SET_HIDE_CALC, on_set_hide_calc),
        (UC_OFF, on_uc_off),
        (SET_UP_FOR_BATTLE, on_battle),
        (REMOVE_FOR_BATTLE, on_battle),
        (DISPOSE_ALL, on_dispose_all),
        (DISPOSE, on_dispose),
    ];
    for (addr, hook) in hooks {
        assert!(table.chain(addr, Link::Rust(hook)), "missing scene_actors port {addr:#x}");
    }
}

fn busy(e: &Exec) -> bool {
    DESK.active() && e.is_main()
}

fn on_calc_main(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !busy(e) {
        return next.call(e, args);
    }
    DESK.before(&mut Live(e), Instant::now());
    let ret = next.call(e, args);
    DESK.after(&mut Live(e));
    ret
}

fn on_worker_frame(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if busy(e) && DESK.holds_worker(&Live(e), args.arg(Conv::Cdecl, 0)) {
        return Ret::eax(0); // its caller drops it
    }
    next.call(e, args)
}

fn on_set_hide_event(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if busy(e) {
        let chr = args.arg(Conv::Cdecl, 0);
        let on = hidden(&Live(e), chr); // what the game made of it
        DESK.game_hides(chr, on);
    }
    ret
}

fn on_set_hide_calc(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if busy(e) {
        let chr = args.arg(Conv::Cdecl, 0);
        let value = get(&Live(e), chr + l::HIDE_CALC);
        DESK.game_hides_calc(chr, value);
    }
    ret
}

fn give_back_first(e: &mut Exec, args: &Args, next: Next, why: End) -> Ret {
    if busy(e) {
        DESK.give_all_back(&mut Live(e), why);
    }
    next.call(e, args)
}

fn on_uc_off(e: &mut Exec, args: &Args, next: Next) -> Ret {
    give_back_first(e, args, next, End::Control)
}

fn on_battle(e: &mut Exec, args: &Args, next: Next) -> Ret {
    give_back_first(e, args, next, End::Battle)
}

fn on_dispose_all(e: &mut Exec, args: &Args, next: Next) -> Ret {
    give_back_first(e, args, next, End::RoomChange)
}

fn on_dispose(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if busy(e) {
        DESK.disposed(args.arg(Conv::Cdecl, 0));
    }
    next.call(e, args)
}

/// The frame boundary (`crate::game::run_frame_jobs`): while the characters' step does not run (a menu), what is
/// released still goes back.
pub fn observe(exec: &mut Exec) {
    if busy(exec) {
        DESK.boundary(&mut Live(exec), Instant::now());
    }
}

#[cfg(test)]
mod tests;
