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
//! | while lent | place, facing, the hide bit of the event scripts; the step of its script's worker (`Atel_WorkerFrame`: walking, turning, the talk and touch checks) waits |
//! | except while the room's scripts run | the motion: they find their own ([`Tracks`]) |
//! | the hidden leader | that hide bit, and `+0x181`, which keeps the step running for who is hidden: he walks, and doors, triggers and encounters find him. What he carries is hidden with him |
//!
//! **Two motions.** A script waits for its motion's end (`Native_ChrWaitMotion`: `+0x736`), asks for its number and frame
//! and starts the next. So what says which motion plays, and how far it is, exists twice for one who is posed: the
//! script's own is in the record while the scripts run (`AtelExec`), the pose's at any other time. The script's own stands
//! still meanwhile, so whoever waits for its end waits until the character is given back.
//!
//! **Given back is what the game wants now**, not what it was at the start: before every pose the values are held against
//! the ones left there last, and one that differs is the script's own newer wish, kept for the end. A wish equal to ours
//! cannot be told that way, so the two calls that hide a character are hooked too. The motion is the script's own one, at
//! the frame, in the part of it and with the rounds it had.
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
/// `AtelExec()`: the field's scripts, some time before the characters' step of the same tick.
const ATEL_EXEC: u32 = 0x0086_66d0;
/// `Ch_MgrpMove(new, old)` and `SG_DisposeMotionGroup(a, b, key)`: a motion group moves in memory, or goes.
const GROUP_MOVE: u32 = 0x0083_70c0;
const GROUP_DISPOSE: u32 = 0x0083_6e20;
/// `SG_FindMotionGroup(a, b, key)`: the one that is loaded, or 0.
const GROUP_FIND: u32 = 0x0083_6f10;
/// `Ch_SetSequence(chr, motion)`, `Ch_ResetMotion(chr)`, `Ch_ClothReset(chr)`.
const SET_SEQUENCE: u32 = 0x0083_7ac0;
const RESET_MOTION: u32 = 0x0082_b080;
const CLOTH_RESET: u32 = 0x0082_4650;
/// `Ch_SeqGetFastMotion(chr)`: the first clip a motion's program plays. `Ch_SetMotionSeq(chr, clip, loops, start, end)`
/// plays a part of a clip (8.8 fixed, the end one past the last value); `Ch_MotionSetupFcurve(chr, clip)` alone makes the
/// character's channels for it. `Chr_PlayMotion*`, which scripts play a part of a motion with, are made of the first two.
const FAST_MOTION: u32 = 0x0083_7860;
const SET_MOTION_SEQ: u32 = 0x0083_9b80;
const SETUP_CHANNELS: u32 = 0x0083_9980;
/// The program `Chr_PlayMotion*` leave a character with: at its end already.
const NO_PROGRAM: u32 = 0x00c4_9789;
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

/// Of a character: the clip's first and last value, whether a new motion has not reached its first clip yet, whether it
/// plays a part of a motion (`Chr_PlayMotion*`: its program does not move with its group then).
const CLIP_START: u32 = 0x718;
const CLIP_LAST: u32 = 0x71c;
const MOTION_NEW: u32 = 0x73e;
const MOTION_PART: u32 = 0x738;
/// `i16` 8.8: how far the clip goes in a tick; 0 once its rounds are over.
const CLIP_SPEED: u32 = 0x754;
const CLIP_RUNS: u16 = 0x100;
/// The motion's entry in its sequences, those, its program, and the group they are all in.
const MOTION_ENTRY: u32 = 0x70c;
const MOTION_SEQ: u32 = 0x710;
const MOTION_PROGRAM: u32 = 0x714;
const MOTION_GROUP: u32 = 0x7e8;
/// The ticks left of the blend from the last motion, and what `Ch_SetSequence` gives one.
const BLEND_LEFT: u32 = 0x752;
const BLEND: u16 = 4;
/// The bone list for another character's motion.
const BONE_LIST: u32 = 0x758;
/// The clip's frame rate, its events (footsteps), their count with the frame they are heard up to (`i16` each).
const FRAME_RATE: u32 = 0x7e0;
const EVENTS: u32 = 0x7f4;
const EVENTS_COUNT: u32 = 0x7f0;
/// The frame the channels were run to (`i32`): only the character's step reads it, and whoever makes channels sets it.
const CHANNELS_AT: u32 = 0x7dc;
const UNTOUCHED: i32 = i32::MIN;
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
/// `clip_start` and `clip_end` are given: only that part of the motion plays.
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
    /// 8.8 fixed, as the two ends of the part that plays (`clip_end` is one past the last value, as `Ch_SetMotionSeq` takes
    /// it).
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

/// The leader is to be hidden.
pub const LEADER_ASKED: u32 = 1;
/// The game's thread hides him, and the game itself would show him (a moment longer than he is asked to be hidden).
pub const LEADER_BY_US: u32 = 2;

/// `ffxu_scene_actors`.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Status {
    /// Characters lent.
    pub count: u32,
    /// `LEADER_*`.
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

/// The list by which `chr` plays the motions of the character `key`, of those in its model.
fn bone_list(src: &impl Source, chr: u32, key: u32) -> Option<u32> {
    let block = peek::<u32>(src, chr + l::BLK)?;
    let (list, count) = if peek::<u8>(src, block.checked_add(0x70)?)? & 1 == 0 {
        let t = peek::<u32>(src, block + 0x10c).filter(|&t| t != 0)?;
        (t.checked_add(0x10)?, peek::<i32>(src, t + 4)?)
    } else {
        let list = peek::<u32>(src, block + 0x114).filter(|&t| t != 0)?;
        (list, i32::from(peek::<i16>(src, block + 0x110)?))
    };
    let count = u32::try_from(count).unwrap_or(0).min(4096);
    (0..count)
        .filter_map(|i| peek::<u32>(src, list.wrapping_add(4 * i)))
        .find(|&at| peek::<i16>(src, at).is_some_and(|k| u32::try_from(k) == Ok(key)))
}

/// Whether `Ch_SetSequence(chr, motion)` would find the motion: asked first, since a miss marks the character.
fn has_motion(src: &impl Source, chr: u32, motion: u32) -> bool {
    let (key, number) = (motion >> 16, motion & 0xffff);
    let is_key = |at: u32| peek::<i16>(src, at).is_some_and(|k| u32::try_from(k) == Ok(key));
    // another character's motions need this one's bone list for them
    if peek::<u16>(src, chr + l::ID).map(u32::from) != Some(key) && bone_list(src, chr, key).is_none() {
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
}

impl Values {
    fn read(h: &impl Mem, chr: u32) -> Self {
        Self {
            place: get(h, chr + l::POS),
            rot: get(h, chr + l::ROT),
            dir: get(h, chr + l::DIR),
            hide: hidden(h, chr),
        }
    }
}

/// Which motion a character plays and how far it is. Not in here is how (its speed `+0x750`, the moves of its gaits), which
/// is the script's to say while a pose plays too, and the bones of the picture, which go on from where they are.
#[derive(Clone, Copy)]
struct Track {
    /// `+0x70c`: the group of the motion and the program that plays it, the clip's ends and rounds, the motion's number,
    /// "still playing", how it blends in, the frame and what was seen of it.
    main: [u8; Self::MAIN],
    /// `+0x752`: the rest of the blend, the clip's speed and step, the bone list for another character's motion.
    rest: [u8; Self::REST],
    /// `+0x7e0`: the clip's frame rate, the motion's group, and `+0x7ed`.
    group: [u8; Self::GROUP],
    /// `+0x7f0`: the clip's events, and the frame they are heard up to.
    events: [u8; Self::EVENTS],
}

impl Track {
    const MAIN: usize = 0x3c;
    const REST: usize = 0xa;
    const GROUP: usize = 0xf;
    const EVENTS: usize = 8;
    /// Where the four are in the record; `+0x748` and `+0x74c` (its channels) are not copied but made anew.
    const AT: [u32; 4] = [0x70c, 0x752, 0x7e0, 0x7f0];

    fn read(h: &impl Mem, chr: u32) -> Self {
        let [main, rest, group, events] = Self::AT.map(|o| chr + o);
        Self { main: get(h, main), rest: get(h, rest), group: get(h, group), events: get(h, events) }
    }
    fn write<H: Field>(&self, h: &mut H, chr: u32) {
        let [main, rest, group, events] = Self::AT.map(|o| chr + o);
        h.write(main, self.main);
        h.write(rest, self.rest);
        h.write(group, self.group);
        h.write(events, self.events);
        if get::<u32>(h, chr + BONE_LIST) != 0 {
            // it is in the character's model, which may have moved in memory
            let motion: u32 = get(h, chr + l::MOTION_ID);
            h.write(chr + BONE_LIST, bone_list(h, chr, motion >> 16).unwrap_or(0));
        }
    }
    /// The word at `+offset` of the record, which is inside the copy.
    fn word(&mut self, offset: u32) -> &mut [u8] {
        let (part, at): (&mut [u8], u32) = match offset {
            0x70c..0x748 => (&mut self.main, Self::AT[0]),
            0x752..0x75c => (&mut self.rest, Self::AT[1]),
            0x7e0..0x7ef => (&mut self.group, Self::AT[2]),
            _ => (&mut self.events, Self::AT[3]),
        };
        &mut part[(offset - at) as usize..][..4]
    }
    fn u(&mut self, offset: u32) -> u32 {
        u32::from_bytes(self.word(offset))
    }
    fn set(&mut self, offset: u32, value: u32) {
        value.to_bytes(self.word(offset));
    }
    /// Whether it plays a part of a motion.
    const fn part(&self) -> bool {
        self.main[(MOTION_PART - Self::AT[0]) as usize] != 0
    }

    /// What `Ch_MoveMgrp` does in the record. (The channels are made anew when this is put back.)
    fn group_moved(&mut self, new: u32, old: u32) {
        if self.u(MOTION_GROUP) != old {
            return;
        }
        let by = new.wrapping_sub(old);
        let program = if self.part() { None } else { Some(MOTION_PROGRAM) };
        for at in [Some(MOTION_GROUP), Some(MOTION_ENTRY), Some(MOTION_SEQ), program, Some(EVENTS)].into_iter().flatten() {
            let v = self.u(at);
            if v != 0 {
                self.set(at, v.wrapping_add(by));
            }
        }
    }
    /// And `Ch_MotionSetNull`.
    fn none(&mut self) {
        for at in [MOTION_PROGRAM, l::MOTION_ID, MOTION_GROUP] {
            self.set(at, 0);
        }
    }
}

/// Puts a motion into the record, its channels with it: they read the clip's data as a stream, and the next step of the
/// character runs them from the clip's beginning to its frame. False when it is no motion. (With the step's jobs done: they
/// write the flags too.)
fn put_track<H: Field>(h: &mut H, chr: u32, track: &mut Track) -> bool {
    track.write(h, chr);
    let Some(clip) = clip_of(h, chr) else { return false };
    h.call(SETUP_CHANNELS, &[chr, clip]);
    // it took these from the clip, too: a motion that waits for its first clip still has the last one's
    for at in [FRAME_RATE, EVENTS, EVENTS_COUNT] {
        h.write(chr + at, track.u(at));
    }
    // as for a motion that starts: what stands still in a clip is put on the bones once more
    let flags: u32 = get(h, chr + l::FLAGS);
    h.write(chr + l::FLAGS, flags & !l::F_HOKAN_16);
    true
}

/// The clip of the motion the record has, wherever its program is by now: the first one it plays. (All clips a motion
/// plays are parts of one: so it is for the 1,024 motions of ten rooms.)
fn clip_of<H: Field>(h: &mut H, chr: u32) -> Option<u32> {
    if get::<u32>(h, chr + l::MOTION_ID) == 0 {
        return None;
    }
    let entry = peek::<u32>(h, chr + MOTION_ENTRY).filter(|&e| e != 0)?;
    let program = peek::<u32>(h, entry.wrapping_add(0xc)).filter(|&p| p != 0)?;
    let now: u32 = get(h, chr + MOTION_PROGRAM);
    h.write(chr + MOTION_PROGRAM, program);
    let clip = h.call(FAST_MOTION, &[chr]);
    h.write(chr + MOTION_PROGRAM, now);
    peek::<u32>(h, clip.wrapping_add(0xc)).filter(|&c| clip != 0 && c != 0)
}

/// The part of a motion that plays, when it is only a part.
fn part_of(h: &impl Mem, chr: u32) -> Option<Part> {
    let last: i32 = get(h, chr + CLIP_LAST);
    (get::<u8>(h, chr + MOTION_PART) != 0).then(|| (get(h, chr + CLIP_START), last.wrapping_add(1)))
}

/// The two motions of a lent character: one is in its record, the other one here.
#[derive(Default)]
struct Tracks {
    /// The script's own, and while the scripts run the pose's. `None` until a pose needs a motion: there is one then.
    other: Option<Track>,
    /// While the scripts run: the channels, which stay the pose's.
    channels: Option<Channels>,
}

#[derive(Clone, Copy)]
struct Channels {
    /// The frame they are at. Meanwhile the record has [`UNTOUCHED`], to see whether a script makes its own.
    at: i32,
    /// A motion group moved: they may read where nothing is any more.
    moved: bool,
}

impl Tracks {
    /// The scripts are about to run (`on`), or have run.
    fn scripts<H: Field>(&mut self, h: &mut H, chr: u32, on: bool) {
        if on == self.channels.is_some() {
            return;
        }
        let Some(mut next) = self.other.take() else { return };
        if on {
            self.other = Some(Track::read(h, chr));
            self.channels = Some(Channels { at: get(h, chr + CHANNELS_AT), moved: false });
            next.write(h, chr);
            h.write(chr + CHANNELS_AT, UNTOUCHED);
            return;
        }
        let good = self.settle(h, chr) == Some(false);
        self.other = Some(Track::read(h, chr));
        if good {
            next.write(h, chr);
        } else {
            h.call(STEP_JOBS_WAIT, &[]);
            put_track(h, chr, &mut next);
        }
    }

    /// After the scripts: whether the channels are the pose's no more (else they are as they were). `None` at another time.
    fn settle(&mut self, h: &mut impl Mem, chr: u32) -> Option<bool> {
        let channels = self.channels.take()?;
        let untouched = get::<i32>(h, chr + CHANNELS_AT) == UNTOUCHED;
        if untouched {
            h.write(chr + CHANNELS_AT, channels.at);
        }
        Some(!untouched || channels.moved)
    }

    /// The script's own motion into the record, for good.
    fn give_back<H: Field>(&mut self, h: &mut H, chr: u32) {
        let moved = self.channels.is_some_and(|c| c.moved);
        let Some(mut own) = self.other.take() else { return };
        if let Some(changed) = self.settle(h, chr) {
            // a script that runs just now has it in the record
            if changed && !moved {
                return; // with channels it has just made
            }
            own = Track::read(h, chr);
        }
        if put_track(h, chr, &mut own) {
            let left: u16 = get(h, chr + BLEND_LEFT);
            h.write(chr + BLEND_LEFT, left.max(BLEND)); // from the picture that is seen into this one
        }
    }

    fn group_moved(&mut self, new: u32, old: u32) {
        if let Some(track) = &mut self.other {
            track.group_moved(new, old);
        }
        if let Some(channels) = &mut self.channels {
            channels.moved = true;
        }
    }

    fn group_freed(&mut self, group: u32) {
        if let Some(track) = &mut self.other
            && track.u(MOTION_GROUP) == group
        {
            track.none();
        }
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

/// A part of a motion: its first value, and one past the last.
type Part = (i32, i32);

struct Held {
    loan: u64,
    slot: u32,
    key: u32,
    chr: u32,
    /// The game's own values, for the end.
    own: Values,
    tracks: Tracks,
    /// What was there when this module last looked: anything else since is the game's.
    left: Values,
    aside: Option<Aside>,
    /// The last pose taken up, and whether its frame and rounds are still to be set.
    serial: u32,
    seek: bool,
    /// The part of the motion the pose plays, as it was asked for; `None` for all of it.
    part: Option<Part>,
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
            tracks: Tracks::default(),
            left: now,
            aside: None,
            serial: 0,
            seek: false,
            part: None,
            missing: None,
        }
    }

    fn present(&self, src: &impl Source) -> bool {
        present(src, self.slot, self.key, self.chr)
    }

    /// Still one that can be lent.
    fn stays(&self, src: &impl Source) -> bool {
        self.present(src)
            && self.chr != player(src)
            && peek::<u32>(src, self.chr + l::BIND_PARENT) == Some(0)
            && peek::<u32>(src, self.chr + l::FLAGS).is_some_and(|f| f & F_RAW_CLIP == 0)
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
        self.left = now;
    }

    fn apply<H: Field>(&mut self, h: &mut H, p: &Pose, serial: u32) {
        let chr = self.chr;
        set_place(h, chr, [p.x, p.y, p.z].map(f32::to_bits));
        let yaw = wrap(p.yaw);
        h.write(chr + l::ROT, yaw);
        h.write(chr + l::DIR, yaw);
        set_hidden(h, chr, p.flags & POSE_HIDE != 0 || p.flags & POSE_SHOW == 0 && self.own.hide);
        self.play(h, p, serial);
    }

    /// The pose's motion, beside the script's own.
    fn play<H: Field>(&mut self, h: &mut H, p: &Pose, serial: u32) {
        let chr = self.chr;
        if self.tracks.other.is_none() {
            if p.motion == 0 && p.flags & (POSE_GAIT | POSE_FRAME | POSE_CLIP | POSE_LOOPS) == 0 {
                return; // it goes on with its own
            }
            self.tracks.other = Some(Track::read(h, chr));
            self.part = part_of(h, chr);
        }
        if self.serial != serial {
            self.serial = serial;
            self.seek = p.flags & (POSE_FRAME | POSE_LOOPS) != 0;
        }
        self.start(h, p.motion);
        if p.flags & POSE_GAIT != 0 && (p.motion == 0 || self.missing.is_some()) {
            self.whole(h);
            // the step's own speed is 0 (see `Aside`), or it would walk away from the pose
            let speed: u32 = get(h, chr + l::SP);
            h.write(chr + l::SP, p.gait);
            h.write(chr + l::MOTION_SCRIPTED, 0u8);
            h.call(MOVE_MOTION, &[chr]);
            h.write(chr + l::SP, speed);
        } else if self.missing.is_none() {
            if p.flags & POSE_CLIP != 0 {
                self.play_part(h, (p.clip_start, p.clip_end), p);
            } else if p.motion != 0 {
                self.whole(h);
            }
        }
        // a motion that starts has no clip before the character's next step, one that plays in part has it at once
        let waits = get::<u8>(h, chr + MOTION_NEW) != 0 && get::<u8>(h, chr + MOTION_PART) == 0;
        if self.seek && self.missing.is_none() && !waits {
            self.seek = false;
            seek(h, chr, p);
        }
    }

    /// Plays `part` of the motion the record has, unless it does already. What lies past the clip's end is left out, and a
    /// part with none of its frames is the whole motion.
    fn play_part<H: Field>(&mut self, h: &mut H, part: Part, p: &Pose) {
        let chr = self.chr;
        if self.part.replace(part) == Some(part) {
            return;
        }
        let Some(clip) = clip_of(h, chr) else { return };
        let length = peek::<i16>(h, clip).map_or(0, |n| i32::from(n) << 8);
        let (start, end) = (part.0, part.1.min(length));
        if start >= end {
            if get::<u8>(h, chr + MOTION_PART) != 0 {
                self.restart(h);
            }
            return;
        }
        let loops = if p.flags & POSE_LOOPS != 0 { p.loops } else { 0 };
        h.write(chr + l::MOTION_LOOP, 0xffffu16); // else a gait's count would win
        h.call(SET_MOTION_SEQ, &[chr, clip, loops.cast_unsigned(), start.cast_unsigned(), end.cast_unsigned()]);
        // as `Chr_PlayMotion*` leave it
        h.write(chr + MOTION_PROGRAM, NO_PROGRAM);
        h.write(chr + MOTION_PART, 1u8);
    }

    /// All of the motion the record has, where only a part of it plays.
    fn whole<H: Field>(&mut self, h: &mut H) {
        if self.part.take().is_some() && get::<u8>(h, self.chr + MOTION_PART) != 0 {
            self.restart(h);
        }
    }

    /// The motion the record has, from its beginning, as its program plays it.
    fn restart<H: Field>(&mut self, h: &mut H) {
        let motion: u32 = get(h, self.chr + l::MOTION_ID);
        if motion != 0 && has_motion(h, self.chr, motion) {
            h.call(RESET_MOTION, &[self.chr]);
            h.call(SET_SEQUENCE, &[self.chr, motion]);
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
            self.part = None;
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
        self.tracks.give_back(h, chr);
    }
}

/// Puts the pose's frame and rounds into the clip that plays; a frame outside of it is left out.
fn seek(h: &mut impl Mem, chr: u32, p: &Pose) {
    let (start, last): (i32, i32) = (get(h, chr + CLIP_START), get(h, chr + CLIP_LAST));
    if p.flags & POSE_LOOPS != 0
        && let Ok(loops) = u16::try_from(p.loops)
    {
        h.write(chr + l::MOTION_LOOPS_LEFT, loops);
        h.write(chr + CLIP_SPEED, CLIP_RUNS); // one that was over plays again
    }
    if p.flags & POSE_FRAME != 0 && (start..=last).contains(&p.frame) {
        h.write(chr + l::MOTION_FRAME, p.frame);
    }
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

/// What a re-entrant dispose or group-move did while [`Desk::with_kept`] had the desk out.
enum During {
    Dispose(u32),
    DisposeAll(End),
    GroupMove(u32, u32),
    GroupFree(u32),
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
    /// Only this module hides the leader (see [`LEADER_BY_US`]).
    by_us: AtomicBool,
    /// The game thread's; Unity's thread locks it only to forget it, with the game stopped.
    kept: Mutex<Kept>,
    /// Dispose and group-move notes taken while [`with_kept`] has the desk out.
    during: Mutex<Vec<During>>,
    /// A leader taken out of the desk without a field to unveil with. The next [`honor`] does.
    unveil_later: Mutex<Vec<Leader>>,
    /// [`with_kept`] has the real desk: hooks must not see the empty stand-in.
    out: AtomicBool,
}

fn lock<T>(m: &Mutex<T>) -> MutexGuard<'_, T> {
    m.lock().unwrap_or_else(PoisonError::into_inner)
}

impl Desk {
    pub const fn new() -> Self {
        Self {
            active: AtomicBool::new(false),
            asked: Mutex::new(Asked::new()),
            by_us: AtomicBool::new(false),
            kept: Mutex::new(Kept::new()),
            during: Mutex::new(Vec::new()),
            unveil_later: Mutex::new(Vec::new()),
            out: AtomicBool::new(false),
        }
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
            leader_hidden: if asked.leader { LEADER_ASKED } else { 0 }
                | if self.by_us.load(Ordering::Acquire) { LEADER_BY_US } else { 0 },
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
        *lock(&self.during) = Vec::new();
        *lock(&self.unveil_later) = Vec::new();
        self.out.store(false, Ordering::Release);
        self.by_us.store(false, Ordering::Release);
    }

    // ---- the game's thread

    /// Runs `f` on what is held, with no lock over the game's code.
    ///
    /// The mutex holds an empty desk while `f` runs, so a re-entrant dispose or group-move must not read it.
    /// Those hooks [`note`] instead, and `f` (or the fold after it) applies the notes to this desk before it is
    /// written back. A nested call does not swap or write back: the outer call owns the desk.
    fn with_kept<R>(&self, f: impl FnOnce(&mut Kept) -> R) -> R {
        if self.out.swap(true, Ordering::AcqRel) {
            let mut ignored = Kept::new();
            return f(&mut ignored);
        }
        let mut kept = std::mem::replace(&mut *lock(&self.kept), Kept::new());
        let r = f(&mut kept);
        self.fold_without_field(&mut kept);
        self.by_us.store(kept.leader.as_ref().is_some_and(|k| !k.who.own), Ordering::Release);
        *lock(&self.kept) = kept;
        self.out.store(false, Ordering::Release);
        r
    }

    fn note(&self, d: During) {
        lock(&self.during).push(d);
    }

    /// Applies notes a game call queued, and unveils a leader an earlier fold could not.
    fn honor(&self, kept: &mut Kept, h: &mut impl Field) {
        for leader in std::mem::take(&mut *lock(&self.unveil_later)) {
            leader.unveil(h);
        }
        for _ in 0..8 {
            let notes = std::mem::take(&mut *lock(&self.during));
            if notes.is_empty() {
                break;
            }
            for note in notes {
                self.apply_note(kept, h, note);
            }
        }
    }

    fn apply_note(&self, kept: &mut Kept, h: &mut impl Field, note: During) {
        match note {
            During::Dispose(chr) => self.drop_disposed(kept, h, chr),
            During::DisposeAll(why) => {
                {
                    let mut asked = lock(&self.asked);
                    if !asked.wants_nothing() {
                        asked.ended = why;
                        asked.ends = asked.ends.wrapping_add(1);
                    }
                    asked.loans.clear();
                    asked.leader = false;
                }
                for held in kept.held.drain(..) {
                    held.give_back(h);
                }
                if let Some(leader) = kept.leader.take() {
                    leader.unveil(h);
                }
                self.active.store(false, Ordering::Release);
            }
            During::GroupMove(new, old) => {
                kept.held.iter_mut().for_each(|a| a.tracks.group_moved(new, old));
            }
            During::GroupFree(group) => {
                kept.held.iter_mut().for_each(|a| a.tracks.group_freed(group));
            }
        }
    }

    /// Notes that do not need a field, applied before the desk is written back. A dispose-all waits for [`honor`].
    fn fold_without_field(&self, kept: &mut Kept) {
        let notes = std::mem::take(&mut *lock(&self.during));
        let mut again = Vec::new();
        for note in notes {
            match note {
                During::Dispose(chr) => {
                    if let Some(i) = kept.held.iter().position(|a| a.chr == chr) {
                        let held = kept.held.swap_remove(i);
                        lock(&self.asked).drop_loan(held.loan);
                    }
                    if let Some(leader) = kept.leader.take_if(|k| k.who.chr == chr) {
                        lock(&self.unveil_later).push(leader);
                    } else if let Some(leader) = &mut kept.leader {
                        leader.carried.retain(|v| v.chr != chr);
                    }
                }
                During::GroupMove(new, old) => {
                    kept.held.iter_mut().for_each(|a| a.tracks.group_moved(new, old));
                }
                During::GroupFree(group) => {
                    kept.held.iter_mut().for_each(|a| a.tracks.group_freed(group));
                }
                other => again.push(other),
            }
        }
        if !again.is_empty() {
            lock(&self.during).extend(again);
        }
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
            self.honor(kept, h);
        });
    }

    /// Before the characters' step: the poses.
    fn before(&self, h: &mut impl Field, now: Instant) {
        self.boundary(h, now);
        if !self.active() {
            return;
        }
        self.with_kept(|kept| {
            self.honor(kept, h);
            let hide = {
                let asked = lock(&self.asked);
                kept.loans.clear();
                kept.loans.extend_from_slice(&asked.loans);
                asked.leader
            };
            let n = kept.loans.len();
            for i in 0..n {
                self.honor(kept, h);
                let loan = kept.loans[i];
                if lock(&self.asked).by_id(loan.id).is_none() {
                    continue;
                }
                let at = kept.held.iter().position(|a| a.loan == loan.id).or_else(|| {
                    // looked at again here: the ask was made beside a running game
                    let chr = lendable(h, loan.slot, loan.key).ok()?;
                    kept.held.push(Held::take(h, &loan, chr));
                    Some(kept.held.len() - 1)
                });
                let Some(at) = at else {
                    lock(&self.asked).drop_loan(loan.id);
                    continue;
                };
                if !kept.held[at].present(h) {
                    let held = kept.held.swap_remove(at);
                    lock(&self.asked).drop_loan(held.loan);
                    continue;
                }
                kept.held[at].learn(h);
                if let Some(p) = loan.pose {
                    // a motion started for an earlier loan may have freed this record
                    if !kept.held[at].present(h) {
                        let held = kept.held.swap_remove(at);
                        lock(&self.asked).drop_loan(held.loan);
                        continue;
                    }
                    kept.held[at].apply(h, &p, loan.serial);
                }
                self.honor(kept, h);
                let Some(at) = kept.held.iter().position(|a| a.loan == loan.id) else { continue };
                if !kept.held[at].present(h) {
                    continue;
                }
                let chr = kept.held[at].chr;
                kept.held[at].aside = Some(Aside::put(h, chr));
                let no_motion = kept.held[at].missing.is_some();
                if (loan.held, loan.no_motion) != (true, no_motion)
                    && let Some(l) = lock(&self.asked).by_id(loan.id)
                {
                    (l.held, l.no_motion) = (true, no_motion);
                }
            }
            self.honor(kept, h);
            if hide && lock(&self.asked).leader {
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
            self.honor(kept, h);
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
        if self.out.load(Ordering::Acquire) {
            self.note(During::DisposeAll(why));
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
            self.honor(kept, h);
        });
        let asked = lock(&self.asked);
        if asked.wants_nothing() {
            self.active.store(false, Ordering::Release);
        }
    }

    /// The room's scripts are about to run (`on`), or have run: they find their own motions. (They change a motion themselves
    /// without a wait for the step's jobs, which read nothing of it.)
    fn scripts(&self, h: &mut impl Field, on: bool) {
        if !self.active() {
            return;
        }
        self.with_kept(|kept| {
            for held in &mut kept.held {
                if held.tracks.other.is_some() && held.present(h) {
                    held.tracks.scripts(h, held.chr, on);
                }
            }
            self.honor(kept, h);
        });
    }

    /// The game moves a motion group. It looks after what is in the records by itself.
    fn group_moved(&self, new: u32, old: u32) {
        if self.out.load(Ordering::Acquire) {
            self.note(During::GroupMove(new, old));
            return;
        }
        lock(&self.kept).held.iter_mut().for_each(|a| a.tracks.group_moved(new, old));
    }

    /// The game frees a motion group: who played from it has no motion.
    fn group_freed(&self, group: u32) {
        if self.out.load(Ordering::Acquire) {
            self.note(During::GroupFree(group));
            return;
        }
        lock(&self.kept).held.iter_mut().for_each(|a| a.tracks.group_freed(group));
    }

    /// The game frees `chr`: it is lent no more, and not touched again. What a hidden leader carried is seen again.
    fn disposed(&self, h: &mut impl Field, chr: u32) {
        if self.out.load(Ordering::Acquire) {
            self.note(During::Dispose(chr));
            return;
        }
        self.with_kept(|kept| {
            self.drop_disposed(kept, h, chr);
            self.honor(kept, h);
        });
    }

    fn drop_disposed(&self, kept: &mut Kept, h: &mut impl Field, chr: u32) {
        if let Some(i) = kept.held.iter().position(|a| a.chr == chr) {
            let held = kept.held.swap_remove(i);
            lock(&self.asked).drop_loan(held.loan);
        }
        if let Some(leader) = kept.leader.take_if(|k| k.who.chr == chr) {
            h.call(STEP_JOBS_WAIT, &[]);
            leader.carried.iter().for_each(|v| v.unveil(h));
        } else if let Some(leader) = &mut kept.leader {
            leader.carried.retain(|v| v.chr != chr);
        }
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
    let hooks: [(u32, Hook); 12] = [
        (CALC_MAIN, on_calc_main),
        (ATEL_EXEC, on_atel_exec),
        (GROUP_MOVE, on_group_move),
        (GROUP_DISPOSE, on_group_dispose),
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

fn on_atel_exec(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !busy(e) {
        return next.call(e, args);
    }
    DESK.scripts(&mut Live(e), true);
    let ret = next.call(e, args);
    DESK.scripts(&mut Live(e), false);
    ret
}

fn on_group_move(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if busy(e) {
        DESK.group_moved(args.arg(Conv::Cdecl, 0), args.arg(Conv::Cdecl, 1));
    }
    next.call(e, args)
}

fn on_group_dispose(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if busy(e) {
        let group = Live(e).call(GROUP_FIND, &[0, 1, 2].map(|i| args.arg(Conv::Cdecl, i)));
        if group != 0 {
            DESK.group_freed(group);
        }
    }
    next.call(e, args)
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
        let chr = args.arg(Conv::Cdecl, 0);
        DESK.disposed(&mut Live(e), chr);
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
