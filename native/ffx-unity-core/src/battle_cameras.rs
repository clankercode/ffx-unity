// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B52, battle-cameras): the battle's idle camera shots, read and picked.

//! The battle's idle camera shots (`unity/FFXUnity/Assets/FFXU/Runtime/UI/Battle/BattleCameras.md`).
//!
//! The battle asks its formation file for camera `0x18` (the start), `0x19` (the target window) and `0x1c` (a
//! command has played) through `MsAtelRequestCamera`; in nearly every formation the three run one entry of the
//! formation's camera worker (the worker of signal 0 in its handler table). That entry reads
//! `Native_ActorGetId(-5)` (the lowest present actor's id), switches on it (`pushimm N`, `pushb`, `eq`,
//! `popa_jnz`) and cuts to one static shot: a default for the party and one per aeon id. Those shots are the
//! battle's cameras.
//!
//! [`decode`] finds them in the formation's script block as the game keeps it in memory
//! ([`SCENE_SCRIPT`], with the handler table at [`SECTION1`]): the idle entry's `pushimm -5; func 0x7021`
//! (the "site", 6 bytes), and the switch's cases in the order it tests them, grouped by the label each jumps to
//! (one shot per label, the default last). A pick is applied where the game already reads it: the site becomes
//! `pushimm <the shot's case id>; nop; nop; nop`, so the game's own entry sets the picked shot every time it
//! runs (the interpreter runs the block in place). Auto writes the original six bytes back. The site is written
//! only while FFXU holds a pick; with none (the default) nothing of the game is written. Nothing is read at a
//! boundary while nobody looks ([`encoded_into`]), and a pick held for a reader that stopped looking is given back
//! before the module sleeps.
use std::sync::{Mutex, PoisonError};

use ffx_bridge::{Global, Mem};
use ffx_script::opcode::by_name;

/// `g_BtlStatus` (`i8`): 0 outside a battle.
pub const STATUS: Global<i8> = Global::new(0x0112_a8e0);
/// The formation file's script block (`MsBtlReadSetScene`, `ffx_battle::read::bridge::SCENE_SCRIPT`).
pub const SCENE_SCRIPT: Global<u32> = Global::new(0x0112_a9ac);
/// The formation file's handler table (its section 1, `ffx_battle::read::bridge::SECTION1`).
pub const SECTION1: Global<u32> = Global::new(0x0112_a9b4);
/// The battle file's name, `<map>_<nn>` (`ffx_battle::exe::bridge::SCENE_NAME`).
pub const SCENE_NAME: Global<[u8; 9]> = Global::new(0x0112_c25a);
/// The battle party (`ffx_battle::save::bridge::BATTLE_PARTY`: three `u8` slots, 0xff empty).
pub const BATTLE_PARTY: Global<[u8; 3]> = Global::new(0x0112_c895);
/// What [`idle_now`] reads (`ffx_battle`'s names): the camera lock and the script camera's state (`atel`), the
/// effect camera (`minor`), a command's camera started (`parse::COMMAND_STARTED`), a command running
/// (`parse::COMMAND_RUNNING`), the command cue (`state::COMMAND_CUE_COUNT`), the battle's message window
/// (`battle_end::MESSAGE_WINDOW`) and the command window's level (`g_BtlActionDepth`, -1 none; `crate::battle`).
pub const CAMERA_LOCK: Global<u8> = Global::new(0x0112_a8fe);
pub const CAMERA_STATE: Global<u8> = Global::new(0x0112_a8e4);
pub const EFFECT_CAMERA_MODE: Global<u8> = Global::new(0x0112_c9d7);
pub const COMMAND_STARTED: Global<u8> = Global::new(0x0112_c023);
pub const COMMAND_RUNNING: Global<u8> = Global::new(0x0112_ca0f);
pub const COMMAND_CUE_COUNT: Global<i8> = Global::new(0x0112_bde1);
pub const MESSAGE_WINDOW: Global<i32> = Global::new(0x0112_c910);
pub const ACTION_DEPTH: Global<i8> = Global::new(0x023c_c092);
/// `MsAtelRequestCamera(i, monster, a, b, show, flags, actor, &same)`.
pub const MS_ATEL_REQUEST_CAMERA: u32 = 0x0079_7bc0;
/// `Cam_IsMoving(camera, side)`: non-zero while the camera's side has a move under way (what `Native_CamWait`
/// polls).
pub const CAM_IS_MOVING: u32 = 0x007b_dd20;

/// The camera requests that run the idle entry.
pub const IDLE_REQUESTS: [u16; 3] = [0x1c, 0x19, 0x18];
/// `Native_ActorGetId`.
pub const NATIVE_ACTOR_GET_ID: u16 = 0x7021;
/// `Native_CamSetPos`, `Native_CamSetPolar`, `Native_CamRefSetPos`: a shot sets one of the first two.
pub const NATIVE_CAM_SET_POS: u16 = 0x6002;
pub const NATIVE_CAM_SET_POLAR: u16 = 0x6004;
/// The most shots kept.
pub const MAX_SHOTS: usize = 16;
/// The most bytes of a script block read (the largest shipped formation block is under 0x8000).
pub const MAX_BLOCK: u32 = 0x1_0000;
/// The wire form's bytes per shot.
pub const SHOT_BYTES: usize = 24;
/// The wire form's header, in bytes ([`encode`]).
pub const HEADER: usize = 80;
/// Boundaries the camera must stand still after FFXU's idle request before its shot's place is taken.
const SETTLE: u32 = 6;
/// Boundaries a still camera with nothing running takes to be a shot's place.
const STILL: u32 = 60;
/// How close (game units) the live camera must be to a shot's place to be showing it.
const NEAR: f32 = 1.0;
/// Boundaries the camera may move in and still count as still.
const JITTER: f32 = 0.02;
/// No idle request of FFXU's has run yet in this battle.
const STALE: u32 = u32::MAX;
/// Boundaries without anybody asking for the wire form before the module goes back to sleep: four seconds at
/// the game's 30 Hz.
const READER_IDLE: u32 = 120;

/// One shot of the idle switch.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct Shot {
    /// The first case id that reaches it (`pushimm` of its `eq`), or `None` for the default.
    pub id: Option<i16>,
    /// How many case ids reach it.
    pub ids: u8,
    /// Its label (the code offset the switch jumps to; the default's is where the switch's last `jmp` goes).
    pub at: u32,
}

/// What a formation's idle entry holds.
#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct Idle {
    /// The camera worker and its idle entry.
    pub worker: u8,
    pub entry: u16,
    /// The site's code offset (`pushimm -5`) in the block's code.
    pub site: u32,
    /// The shots, in the order the switch tests them; the default last.
    pub shots: Vec<Shot>,
}

/// Why a formation offers no shots.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum NoShots {
    /// No handler for signal 0 or for camera `0x1c`.
    NoIdleEntry,
    /// The block or the table can't be read.
    Malformed,
    /// The idle entry has no `pushimm -5; func 0x7021; popb` before its first shot.
    NoSite,
    /// The switch has fewer than two shots.
    OneShot,
}

/// Decodes the idle entry from a script block (`block`, as the game keeps it) and its handler table
/// (`table`: section 1, starting with the work count).
///
/// # Errors
/// [`NoShots`] when there is nothing to pick from.
pub fn decode(block: &[u8], table: &[u8]) -> Result<Idle, NoShots> {
    let (worker, entry) = idle_handler(table).ok_or(NoShots::NoIdleEntry)?;
    let script = ffx_script::Script::parse(block.to_vec()).map_err(|_| NoShots::Malformed)?;
    let w = script.workers().get(usize::from(worker)).ok_or(NoShots::Malformed)?;
    let start = *w.entries.get(usize::from(entry)).ok_or(NoShots::Malformed)?;
    let code = script.decode(w.range.clone()).map_err(|_| NoShots::Malformed)?;
    let op = |n: &str| by_name(n).unwrap_or(0xff);
    let (pushimm, func, func_facc, popb, pushb, eq, jnz, jmp) = (
        op("pushimm"),
        op("func"),
        op("func_facc"),
        op("popb"),
        op("pushb"),
        op("eq"),
        op("popa_jnz"),
        op("jmp"),
    );
    let label = |i: u16| w.labels.get(usize::from(i)).copied();
    let at = code.iter().position(|i| i.offset == start).ok_or(NoShots::Malformed)?;
    // the site: within the entry's first instructions, before any shot
    let mut site = None;
    for k in at..code.len().min(at + 12) {
        let i = code[k];
        if i.opcode == func_facc && matches!(i.operand, Some(NATIVE_CAM_SET_POS | NATIVE_CAM_SET_POLAR)) {
            break;
        }
        if i.opcode == pushimm
            && i.operand == Some(0xfffb)
            && code.get(k + 1).is_some_and(|n| n.opcode == func && n.operand == Some(NATIVE_ACTOR_GET_ID))
            && code.get(k + 2).is_some_and(|n| n.opcode == popb)
        {
            site = Some(k);
            break;
        }
    }
    let k = site.ok_or(NoShots::NoSite)?;
    // the switch: `popb`, `jmp` to the tests, then `pushimm N; pushb; eq; popa_jnz L` up to a `jmp` (the default)
    let tests = match code.get(k + 3) {
        Some(i) if i.opcode == jmp => label(i.operand.ok_or(NoShots::Malformed)?).ok_or(NoShots::Malformed)?,
        _ => return Err(NoShots::OneShot),
    };
    let mut t = code.iter().position(|i| i.offset == tests).ok_or(NoShots::Malformed)?;
    let mut shots: Vec<Shot> = Vec::new();
    while let Some(i) = code.get(t) {
        if i.opcode == pushimm
            && code.get(t + 1).is_some_and(|n| n.opcode == pushb)
            && code.get(t + 2).is_some_and(|n| n.opcode == eq)
            && let Some(j) = code.get(t + 3).filter(|n| n.opcode == jnz)
        {
            let id = i16::from_le_bytes(i.operand.unwrap_or(0).to_le_bytes());
            let to = label(j.operand.ok_or(NoShots::Malformed)?).ok_or(NoShots::Malformed)?;
            if let Some(s) = shots.iter_mut().find(|s| s.at == to) {
                s.ids = s.ids.saturating_add(1);
            } else if shots.len() < MAX_SHOTS - 1 {
                shots.push(Shot { id: Some(id), ids: 1, at: to });
            }
            t += 4;
            continue;
        }
        if i.opcode == jmp {
            let to = label(i.operand.ok_or(NoShots::Malformed)?).ok_or(NoShots::Malformed)?;
            if !shots.iter().any(|s| s.at == to) {
                shots.push(Shot { id: None, ids: 0, at: to });
            }
        }
        break;
    }
    if shots.len() < 2 || !shots.iter().any(|s| s.id.is_none()) {
        return Err(NoShots::OneShot);
    }
    Ok(Idle {
        worker,
        entry,
        site: code[k].offset,
        shots,
    })
}

/// The camera worker and the idle entry from a handler table (section 1): signal 0's slot, its worker and
/// entry list, the entry for camera `0x1c`, and only when `0x18` and `0x19` share it.
#[must_use]
pub fn idle_handler(table: &[u8]) -> Option<(u8, u16)> {
    let n = usize::from(*table.get(1)?);
    let slot = *table.get(2)?;
    if n == 0 || slot == 0xff {
        return None;
    }
    let base = 2 + n.div_ceil(2) * 2;
    let rec = table.get(base + 4 * usize::from(slot)..base + 4 * usize::from(slot) + 4)?;
    let worker = rec[0];
    let list = usize::try_from(i16::from_le_bytes([rec[2], rec[3]])).ok()?;
    let count = usize::from(u16::from_le_bytes([*table.get(list)?, *table.get(list + 1)?]));
    let entry = |k: u16| -> Option<u16> {
        let k = usize::from(k);
        if k >= count {
            return None;
        }
        let at = list + 2 + 2 * k;
        let e = u16::from_le_bytes([*table.get(at)?, *table.get(at + 1)?]);
        (e != 0xffff).then_some(e)
    };
    let idle = entry(IDLE_REQUESTS[0])?;
    Some((worker, idle))
}

/// The six bytes a pick writes at the site: `pushimm <id>`, then three `nop`s (`func`'s three bytes), so `popb`
/// takes the id as the game's `ActorGetId` would have left it.
#[must_use]
pub fn site_bytes(id: i16) -> [u8; 6] {
    let push = by_name("pushimm").unwrap_or(0) | 0x80;
    let nop = by_name("nop").unwrap_or(0);
    let v = id.to_le_bytes();
    [push, v[0], v[1], nop, nop, nop]
}

/// The site's six original bytes: `pushimm -5`, `func 0x7021`.
#[must_use]
pub fn original_site() -> [u8; 6] {
    let push = by_name("pushimm").unwrap_or(0) | 0x80;
    let func = by_name("func").unwrap_or(0) | 0x80;
    let n = NATIVE_ACTOR_GET_ID.to_le_bytes();
    [push, 0xfb, 0xff, func, n[0], n[1]]
}

/// Whether six bytes at the site are a pick of FFXU's ([`site_bytes`]: `pushimm <id>`, three `nop`s).
#[must_use]
pub fn is_pick(b: &[u8; 6]) -> bool {
    let p = site_bytes(0);
    b[0] == p[0] && b[3..] == p[3..]
}

/// The id a pick of shot `shot` writes: its case id, or for the default an id no case tests.
#[must_use]
pub fn pick_id(shots: &[Shot], shot: usize) -> Option<i16> {
    let s = shots.get(shot)?;
    Some(s.id.unwrap_or_else(|| {
        let mut v: i16 = -1;
        while shots.iter().any(|s| s.id == Some(v)) {
            v -= 1;
        }
        v
    }))
}

/// Which shot the switch takes for the actor id `id` (as `ActorGetId(-5)` gives it; -1 none).
#[must_use]
pub fn shot_for(shots: &[Shot], id: i16, ids: &[(i16, u32)]) -> usize {
    ids.iter()
        .find(|(v, _)| *v == id)
        .and_then(|(_, at)| shots.iter().position(|s| s.at == *at))
        .or_else(|| shots.iter().position(|s| s.id.is_none()))
        .unwrap_or(0)
}

/// Every case of the switch, in test order, with the label it jumps to (for [`shot_for`]).
#[must_use]
pub fn cases(block: &[u8], idle: &Idle) -> Vec<(i16, u32)> {
    let Ok(script) = ffx_script::Script::parse(block.to_vec()) else {
        return Vec::new();
    };
    let Some(w) = script.workers().get(usize::from(idle.worker)) else {
        return Vec::new();
    };
    let Ok(code) = script.decode(w.range.clone()) else {
        return Vec::new();
    };
    let op = |n: &str| by_name(n).unwrap_or(0xff);
    let (pushimm, pushb, eq, jnz) = (op("pushimm"), op("pushb"), op("eq"), op("popa_jnz"));
    let mut out = Vec::new();
    for k in 0..code.len().saturating_sub(3) {
        let (a, b, c, d) = (code[k], code[k + 1], code[k + 2], code[k + 3]);
        if a.opcode == pushimm && b.opcode == pushb && c.opcode == eq && d.opcode == jnz {
            let id = i16::from_le_bytes(a.operand.unwrap_or(0).to_le_bytes());
            if let Some(to) = d.operand.and_then(|l| w.labels.get(usize::from(l)).copied())
                && idle.shots.iter().any(|s| s.at == to)
            {
                out.push((id, to));
            }
        }
    }
    out
}

/// The live state FFXU reads and keeps.
#[derive(Debug, Clone, Default, PartialEq)]
pub struct State {
    /// The battle file's name (`<map>_<nn>`), empty outside a battle.
    pub name: String,
    /// The formation's block address and the battle file's name as the game keeps it: a battle's identity (the
    /// next battle's block may land at the same address when one battle follows another with no boundary between).
    pub block: u32,
    pub scene: [u8; 9],
    /// The decoded idle entry, or why there is none.
    pub idle: Option<Idle>,
    pub why: Option<NoShots>,
    /// Every case and its label (to name the game's own shot).
    pub cases: Vec<(i16, u32)>,
    /// The shot the game's own switch picks now (the lowest present actor's id).
    pub game_shot: usize,
    /// The shot FFXU holds, if any, and whether the site carries it.
    pub pick: Option<usize>,
    pub written: bool,
    /// The battle party when the pick was made (a swap resets to auto).
    pub party: [u8; 3],
    /// How many times the site was written and put back.
    pub writes: u32,
    pub restores: u32,
    /// The shown shot is to follow a change: ask the game for its idle camera at the next idle boundary.
    pub pending: bool,
    /// How many idle requests FFXU made.
    pub requests: u32,
    /// Frame boundaries seen in this battle.
    pub age: u32,
    /// Which battle this is (1 for the first the native side saw): a new one resets to auto.
    pub serial: u32,
    /// The live camera (`g_Camera`): the request id of its running slot, as the game keeps it (byte 2 its level;
    /// 0 none), its eye and its look-at.
    pub request: u32,
    pub eye: [f32; 3],
    pub look_at: [f32; 3],
    /// Where each shot puts the camera, learned from the live camera while the game waits.
    pub places: Vec<Option<[f32; 3]>>,
    /// The shot the live camera stands at now (an action's camera or a shot not yet seen: `None`).
    pub showing: Option<usize>,
    /// The eye at the last boundary.
    pub last_eye: [f32; 3],
    /// Boundaries the camera has stood still with nothing running.
    pub still: u32,
    /// Boundaries since FFXU's last idle request ran ([`STALE`]: none has).
    pub since_request: u32,
    /// How many idle requests the game did not take.
    pub refused: u32,
    /// The camera has a move under way.
    pub moving: bool,
}

impl State {
    /// The shot the idle entry gives now: FFXU's pick while the site carries it, else the game's own.
    fn held_shot(&self) -> Option<usize> {
        if self.written { self.pick } else { Some(self.game_shot) }
    }
}

/// Whether two points are within [`JITTER`].
fn still(a: [f32; 3], b: [f32; 3]) -> bool {
    (0..3).all(|k| (a[k] - b[k]).abs() <= JITTER)
}

/// The request id of camera 0's running slot (`MsCameraGetID(0)`; 0 none).
fn live_request(mem: &impl Mem) -> u32 {
    ffx_battle::camera::bridge::ms_camera_get_id(mem, 0)
}

/// A point of the live camera (`MsCameraGetPosNow`): side 0 its look-at, side 1 its eye; zeros without one.
fn live_point(mem: &impl Mem, side: u32) -> [f32; 3] {
    let at = ffx_battle::camera::bridge::CAMERA.get(mem);
    if at == 0 {
        return [0.0; 3];
    }
    let at = at.wrapping_add((side & 1) * 0x61c).wrapping_add(0x50);
    std::array::from_fn(|k| mem.read::<f32>(at.wrapping_add(4 * k as u32)))
}

/// Nothing that owns the camera is under way: no camera lock, script camera, effect camera, command, queued
/// command or message window.
#[must_use]
pub fn quiet(mem: &impl Mem) -> bool {
    CAMERA_LOCK.get(mem) == 0
        && CAMERA_STATE.get(mem) == 0
        && EFFECT_CAMERA_MODE.get(mem) == 0
        && COMMAND_STARTED.get(mem) == 0
        && COMMAND_RUNNING.get(mem) == 0
        && COMMAND_CUE_COUNT.get(mem) == 0
        && MESSAGE_WINDOW.get(mem) == 0
}

/// Whether the game waits for a command with its idle camera: a battle runs (status 1), its command window is
/// open, and all is [`quiet`]. Then asking for camera `0x1c` runs the idle entry as the game's own end of a
/// command does.
#[must_use]
pub fn idle_now(mem: &impl Mem) -> bool {
    STATUS.get(mem) == 1
        && ACTION_DEPTH.get(mem) >= 0
        && quiet(mem)
}

static STATE: Mutex<Option<State>> = Mutex::new(None);
/// The battles seen so far.
static SERIAL: Mutex<u32> = Mutex::new(0);
/// What FFXU asks for: `None` auto, `Some(shot)` a pick. Read at the boundary.
static ASKED: Mutex<Option<usize>> = Mutex::new(None);
/// Boundaries since the wire form was last asked for.
static READER: Mutex<u32> = Mutex::new(READER_IDLE);

/// FFXU asks for shot `shot`, or (`None`) auto.
pub fn ask(shot: Option<usize>) {
    *ASKED.lock().unwrap_or_else(PoisonError::into_inner) = shot;
}

fn asked() -> Option<usize> {
    *ASKED.lock().unwrap_or_else(PoisonError::into_inner)
}

/// The lowest present battle actor's id (`Battle_FirstSelectedActor(-5)`'s actor `+0xe`), -1 for none.
///
/// It asks `MsGetChrBit` itself, under any hooks: [`observe`] holds the game's executor, and the hooked function would
/// enter it a second time. No hook changes what this selector answers.
fn first_present_id(mem: &impl Mem) -> i16 {
    let present = ffx_battle::actor::bridge::ms_get_chr_bit_unhooked(mem, 0, 0xffff_fffb, 0, 1) & 0x7fff_ffff;
    if present == 0 {
        return -1;
    }
    let a = ffx_battle::actor::bridge::ms_get_chr(mem, present.trailing_zeros());
    if a == 0 {
        return -1;
    }
    i16::from_le_bytes(mem.read::<u16>(a + 0xe).to_le_bytes())
}

fn read_block(mem: &impl Mem, at: u32) -> Option<Vec<u8>> {
    if at == 0 {
        return None;
    }
    let len = mem.read::<u32>(at + 0x10);
    if !(0x40..=MAX_BLOCK).contains(&len) {
        return None;
    }
    let mut b = vec![0u8; len as usize];
    mem.read_bytes(at, &mut b);
    Some(b)
}

/// The handler table's bytes up to the end of signal 0's entry list (all [`idle_handler`] reads), read in its
/// pieces so nothing past it is touched.
fn read_table(mem: &impl Mem, at: u32) -> Option<Vec<u8>> {
    if at == 0 {
        return None;
    }
    let n = u32::from(mem.read::<u8>(at + 1));
    let slot = mem.read::<u8>(at + 2);
    if n == 0 || slot == 0xff {
        return None;
    }
    let base = 2 + n.div_ceil(2) * 2;
    let rec = base + 4 * u32::from(slot);
    let list = u32::try_from(mem.read::<i16>(at + rec + 2)).ok()?;
    let count = u32::from(mem.read::<u16>(at + list));
    let end = (rec + 4).max(list + 2 + 2 * count);
    if end > 0x4000 {
        return None;
    }
    let mut b = vec![0u8; end as usize];
    mem.read_bytes(at, &mut b);
    Some(b)
}

/// The site's address in game memory.
fn site_addr(mem: &impl Mem, block: u32, idle: &Idle) -> u32 {
    block.wrapping_add(mem.read::<u32>(block + 0x30)).wrapping_add(idle.site)
}

/// One boundary: whether the wire form was asked for since [`READER_IDLE`] boundaries (somebody is looking),
/// which is the only time anything is read.
fn looking() -> bool {
    let mut since = READER.lock().unwrap_or_else(PoisonError::into_inner);
    let awake = *since < READER_IDLE;
    *since = since.saturating_add(1);
    awake
}

/// A boundary with nobody looking: false when the module sleeps. A pick held for the reader is given back first
/// (auto), so the game never keeps FFXU's shot without somebody looking.
fn nobody_looking(prev: Option<&State>) -> bool {
    match prev {
        Some(p) if p.written || p.pending => {
            ask(None);
            true
        }
        _ => false,
    }
}

/// One frame boundary on the game thread: reads the battle's shots (once a battle), names the game's own shot,
/// and writes or restores the site for FFXU's pick. Outside a battle, and with no pick asked, nothing is written.
pub fn apply(mem: &mut impl Mem, prev: Option<State>, moving: bool) -> Option<State> {
    let in_battle = STATUS.get(mem) != 0;
    let block = SCENE_SCRIPT.get(mem);
    if !in_battle || block == 0 {
        // a battle's end resets to auto; its block is gone, so nothing is put back
        if prev.as_ref().is_some_and(|p| p.pick.is_some()) {
            ask(None);
        }
        return None;
    }
    let scene = SCENE_NAME.get(mem);
    let mut s = match prev {
        Some(p) if p.block == block && p.scene == scene => p,
        _ => {
            // a new battle: auto
            ask(None);
            *SERIAL.lock().unwrap_or_else(PoisonError::into_inner) += 1;
            let name: String = scene.iter().take_while(|&&c| c != 0).map(|&c| char::from(c)).collect();
            State {
                name,
                block,
                scene,
                serial: *SERIAL.lock().unwrap_or_else(PoisonError::into_inner),
                since_request: STALE,
                ..State::default()
            }
        }
    };
    s.age = s.age.saturating_add(1);
    // the list is read once a battle, and again while nothing was found (a file still loading)
    if s.idle.is_none() && s.age % 15 == 1 {
        s.why = None;
        match (read_block(mem, block), read_table(mem, SECTION1.get(mem))) {
            (Some(b), Some(t)) => match decode(&b, &t) {
                Ok(idle) => {
                    s.cases = cases(&b, &idle);
                    s.idle = Some(idle);
                }
                Err(e) => s.why = Some(e),
            },
            _ => s.why = Some(NoShots::Malformed),
        }
    }
    // borrowed, not copied: the boundary makes nothing while the battle lasts
    let Some(idle) = s.idle.as_ref() else {
        return Some(s);
    };
    s.game_shot = shot_for(&idle.shots, first_present_id(mem), &s.cases);
    let party = BATTLE_PARTY.get(mem);
    let mut want = asked().filter(|&k| k < idle.shots.len());
    // a party swap resets to auto
    if s.pick.is_some() && party != s.party {
        ask(None);
        want = None;
    }
    s.request = live_request(mem);
    s.eye = live_point(mem, 1);
    s.look_at = live_point(mem, 0);
    let at = site_addr(mem, block, idle);
    match want {
        Some(k) => {
            let Some(id) = pick_id(&idle.shots, k) else { return Some(s) };
            let bytes = site_bytes(id);
            let mut now = [0u8; 6];
            mem.read_bytes(at, &mut now);
            // written only over the game's own bytes, or over FFXU's own pick while the site carries one: the
            // game's bytes back under a pick (the file read again) or anything else there (another's change)
            // drops the pick, and nothing is written
            let ours = if s.written { is_pick(&now) } else { now == original_site() };
            if ours {
                if now != bytes {
                    mem.write_bytes(at, &bytes);
                    s.writes += 1;
                    s.pending = true;
                }
                if s.pick.is_none() {
                    s.party = party;
                }
                s.pick = Some(k);
                s.written = true;
            } else {
                ask(None);
                s.pick = None;
                s.written = false;
            }
        }
        None => {
            if s.written {
                let mut now = [0u8; 6];
                mem.read_bytes(at, &mut now);
                // only FFXU's own pick is put back: the game's bytes are there already, or another's are left
                if is_pick(&now) {
                    mem.write_bytes(at, &original_site());
                    s.restores += 1;
                    s.pending = true;
                }
            }
            s.pick = None;
            s.written = false;
        }
    }
    // where each shot stands, learned from the live camera while the command window is open and no move is under
    // way: right after FFXU's own request the idle entry has just run, so the shot showing is the one held; a
    // camera that stands still for two seconds with nothing running is a shot's place too
    if s.places.len() != idle.shots.len() {
        s.places = vec![None; idle.shots.len()];
    }
    let calm = quiet(mem) && ACTION_DEPTH.get(mem) >= 0 && !moving && s.eye != [0.0; 3];
    s.still = if calm && still(s.eye, s.last_eye) { s.still.saturating_add(1) } else { 0 };
    s.last_eye = s.eye;
    s.moving = moving;
    s.since_request = s.since_request.saturating_add(1);
    // (not while a request of FFXU's still waits: the shot held is not showing yet)
    if let Some(k) = s.held_shot().filter(|_| calm && !s.pending) {
        let fresh = s.since_request <= SETTLE + 1 && s.still >= SETTLE;
        if (fresh || s.still >= STILL) && (fresh || s.places[k].is_none()) {
            s.places[k] = Some(s.eye);
        }
    }
    s.showing = s
        .places
        .iter()
        .position(|p| p.is_some_and(|p| (0..3).all(|k| (p[k] - s.eye[k]).abs() < NEAR)));
    Some(s)
}

/// The game thread's boundary (`crate::game::run_frame_jobs`). Nothing is read and no game code runs while
/// nobody looks ([`looking`]): with the toolbar's setting off and no trace, the game runs as without FFXU.
pub fn observe(exec: &mut ffx_host::exec::Exec) {
    let awake = looking();
    // The state stays behind its lock for the boundary and is worked on in place: nothing is copied per boundary,
    // and a reader that comes meanwhile waits for the new state instead of finding the battle gone.
    let mut slot = STATE.lock().unwrap_or_else(PoisonError::into_inner);
    if !awake && !nobody_looking(slot.as_ref()) {
        return;
    }
    if slot.is_none() && STATUS.get(&exec.mem()) == 0 {
        return;
    }
    let (mut next, idle) = {
        // a battle's opening eases its camera in: nothing is learned from a move under way
        let handle = live_request(&exec.mem());
        let moving = exec.call_cdecl(CAM_IS_MOVING, &[handle, 1]).is_ok_and(|r| r != 0);
        let mut mem = exec.mem();
        let next = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| apply(&mut mem, slot.take(), moving)))
            .unwrap_or(None);
        let idle = idle_now(&mem);
        (next, idle)
    };
    if let Some(s) = next.as_mut()
        && s.pending
        && idle
    {
        // the game's own request, as `MsBtlReadManage` makes it (`ffx_battle::read`): camera 0x1c, no actor
        // -1: the game refused it (a camera lock, an effect camera)
        let ran = exec
            .call_cdecl(MS_ATEL_REQUEST_CAMERA, &[0, 0xff, 0x1c, 0xffff, 0, 1, 0, 0])
            .is_ok_and(|r| r != u32::MAX);
        if ran || s.refused >= 2 {
            s.pending = false;
        }
        if ran {
            s.requests += 1;
            s.since_request = 0;
            s.still = 0;
        } else {
            s.refused += 1;
        }
    }
    *slot = next;
}

/// The wire form ("FXBC", version 1): an 80-byte header, then 24 bytes a shot.
///
/// | Offset | Type | Meaning |
/// |---|---|---|
/// | 0 | `[u8; 4]` | "FXBC" |
/// | 4 | `u16` | version 1 |
/// | 6 | `u8` | 1 in a battle |
/// | 7 | `u8` | why no shots: 0 shots, 1 no idle entry, 2 malformed, 3 no site, 4 one shot, 5 no battle |
/// | 8 | `u8` | shots |
/// | 9 | `u8` | the game's own shot (the lowest present actor's case) |
/// | 10 | `i8` | FFXU's pick, -1 auto |
/// | 11 | `u8` | 1 while the site carries the pick |
/// | 12 | `u8` | the camera worker |
/// | 13 | `u8` | 1 while an idle request waits for the game to be idle |
/// | 14 | `u16` | the idle entry |
/// | 16 | `u32` | writes so far |
/// | 20 | `u32` | restores so far |
/// | 24 | `u32` | idle requests FFXU made |
/// | 28 | `u32` | the live camera slot's request id, as the game keeps it (byte 2 its level; 0 none) |
/// | 32 | `f32[3]` | the live camera's eye |
/// | 44 | `f32[3]` | the live camera's look-at |
/// | 56 | `[u8; 12]` | the battle file's name, 0-padded |
/// | 68 | `u32` | the battle's serial (1 for the first the native side saw) |
/// | 72 | `u32` | frame boundaries seen in this battle |
/// | 76 | `u8` | the shot the live camera stands at (0xff: another camera, or none seen yet) |
/// | 77 | `u8` | idle requests the game did not take |
/// | 78 | `u8` | 1 while the camera has a move under way (`Cam_IsMoving`) |
/// | 79 | `u8` | 0 |
/// | 80 | per shot | `i16` case id (`i16::MIN` the default), `u8` ids reaching it, `u8` 1 where its place is known, `u32` its label, `f32[3]` where it puts the camera, `u32` 0 |
///
/// Into a buffer given, which is cleared first: the reader's scratch, so that a read makes nothing. The tests have
/// a helper that returns a `Vec`.
pub fn encode_into(s: &State, in_battle: bool, b: &mut Vec<u8>) {
    let shots = s.idle.as_ref().map_or(&[][..], |i| &i.shots[..]);
    b.clear();
    b.extend_from_slice(b"FXBC");
    b.extend_from_slice(&1u16.to_le_bytes());
    b.push(u8::from(in_battle));
    b.push(match (in_battle, s.why) {
        (false, _) => 5,
        (true, None) => 0,
        (true, Some(NoShots::NoIdleEntry)) => 1,
        (true, Some(NoShots::Malformed)) => 2,
        (true, Some(NoShots::NoSite)) => 3,
        (true, Some(NoShots::OneShot)) => 4,
    });
    b.push(u8::try_from(shots.len()).unwrap_or(0));
    b.push(u8::try_from(s.game_shot).unwrap_or(0));
    b.push(s.pick.and_then(|p| i8::try_from(p).ok()).unwrap_or(-1).to_le_bytes()[0]);
    b.push(u8::from(s.written));
    b.push(s.idle.as_ref().map_or(0, |i| i.worker));
    b.push(u8::from(s.pending));
    b.extend_from_slice(&s.idle.as_ref().map_or(0, |i| i.entry).to_le_bytes());
    b.extend_from_slice(&s.writes.to_le_bytes());
    b.extend_from_slice(&s.restores.to_le_bytes());
    b.extend_from_slice(&s.requests.to_le_bytes());
    b.extend_from_slice(&s.request.to_le_bytes());
    for v in s.eye.into_iter().chain(s.look_at) {
        b.extend_from_slice(&v.to_le_bytes());
    }
    let mut name = [0u8; 12];
    for (d, c) in name.iter_mut().zip(s.name.bytes()) {
        *d = c;
    }
    b.extend_from_slice(&name);
    b.extend_from_slice(&s.serial.to_le_bytes());
    b.extend_from_slice(&s.age.to_le_bytes());
    b.push(s.showing.map_or(0xff, |k| u8::try_from(k).unwrap_or(0xff)));
    b.push(u8::try_from(s.refused).unwrap_or(0xff));
    b.push(u8::from(s.moving));
    b.push(0);
    for (k, shot) in shots.iter().enumerate() {
        b.extend_from_slice(&shot.id.unwrap_or(i16::MIN).to_le_bytes());
        b.push(shot.ids);
        let place = s.places.get(k).copied().flatten();
        b.push(u8::from(place.is_some()));
        b.extend_from_slice(&shot.at.to_le_bytes());
        for v in place.unwrap_or([0.0; 3]) {
            b.extend_from_slice(&v.to_le_bytes());
        }
        b.extend_from_slice(&0u32.to_le_bytes());
    }
}

/// The reader's scratch, filled again for each read: the state is encoded where it lies, so a read makes nothing.
static WIRE: Mutex<Vec<u8>> = Mutex::new(Vec::new());

/// The newest state's wire form, copied into `out`: its length, or 0 when it does not fit. Asking for it is what
/// keeps the module reading at the game thread's boundaries ([`observe`]); after a pause of [`READER_IDLE`]
/// boundaries the battle is read afresh.
#[must_use]
pub fn encoded_into(out: &mut [u8]) -> usize {
    {
        let mut since = READER.lock().unwrap_or_else(PoisonError::into_inner);
        if *since >= READER_IDLE {
            *STATE.lock().unwrap_or_else(PoisonError::into_inner) = None;
        }
        *since = 0;
    }
    let slot = STATE.lock().unwrap_or_else(PoisonError::into_inner);
    let mut b = WIRE.lock().unwrap_or_else(PoisonError::into_inner);
    b.reserve(HEADER + SHOT_BYTES * MAX_SHOTS);
    match slot.as_ref() {
        Some(s) => encode_into(s, true, &mut b),
        None => encode_into(&State::default(), false, &mut b),
    }
    if b.len() > out.len() {
        return 0;
    }
    out[..b.len()].copy_from_slice(&b);
    b.len()
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::BTreeMap;

    /// A sparse fake of the game's memory: any address reads 0 unless written.
    #[derive(Debug, Clone, Default, PartialEq, Eq)]
    struct Fake(BTreeMap<u32, u8>);

    impl Mem for Fake {
        fn read_bytes(&self, addr: u32, out: &mut [u8]) {
            for (i, o) in (0u32..).zip(out.iter_mut()) {
                *o = self.0.get(&addr.wrapping_add(i)).copied().unwrap_or(0);
            }
        }
        fn write_bytes(&mut self, addr: u32, data: &[u8]) {
            for (i, b) in (0u32..).zip(data) {
                self.0.insert(addr.wrapping_add(i), *b);
            }
        }
        fn image_base(&self) -> u32 {
            0x0040_0000
        }
    }

    /// The wire form of a state, as the reader's scratch would hold it.
    fn encode(s: &State, in_battle: bool) -> Vec<u8> {
        let mut b = Vec::new();
        super::encode_into(s, in_battle, &mut b);
        b
    }

    /// A script block with one worker (type 2) whose entries are given code offsets into `code`, and labels.
    fn block(code: &[u8], entries: &[u32], labels: &[u32]) -> Vec<u8> {
        let header = 0x40u32;
        let tables = header + 0x34;
        let entries_at = tables;
        let labels_at = entries_at + 4 * entries.len() as u32;
        let code_at = (labels_at + 4 * labels.len() as u32 + 0xf) & !0xf;
        let len = code_at as usize + code.len();
        let mut b = vec![0u8; len];
        let put = |b: &mut Vec<u8>, at: usize, v: &[u8]| b[at..at + v.len()].copy_from_slice(v);
        put(&mut b, 0x00, &(code.len() as u32).to_le_bytes());
        put(&mut b, 0x10, &(len as u32).to_le_bytes());
        put(&mut b, 0x30, &code_at.to_le_bytes());
        put(&mut b, 0x34, &1u16.to_le_bytes());
        put(&mut b, 0x38, &header.to_le_bytes());
        let h = header as usize;
        put(&mut b, h, &2u16.to_le_bytes());
        put(&mut b, h + 0x08, &(entries.len() as u16).to_le_bytes());
        put(&mut b, h + 0x0a, &(labels.len() as u16).to_le_bytes());
        put(&mut b, h + 0x20, &entries_at.to_le_bytes());
        put(&mut b, h + 0x24, &labels_at.to_le_bytes());
        for (i, e) in entries.iter().enumerate() {
            put(&mut b, entries_at as usize + 4 * i, &e.to_le_bytes());
        }
        for (i, l) in labels.iter().enumerate() {
            put(&mut b, labels_at as usize + 4 * i, &l.to_le_bytes());
        }
        put(&mut b, code_at as usize, code);
        b
    }

    struct Asm(Vec<u8>);
    impl Asm {
        fn op(&mut self, name: &str, v: Option<u16>) -> &mut Self {
            let o = by_name(name).unwrap();
            match v {
                Some(v) => {
                    self.0.push(o | 0x80);
                    self.0.extend_from_slice(&v.to_le_bytes());
                }
                None => self.0.push(o),
            }
            self
        }
        fn at(&self) -> u32 {
            self.0.len() as u32
        }
    }

    /// The Besaid shape: entry 0 `end`, entry 1 the idle entry: finish, cut, `pushimm -5; func 0x7021; popb;
    /// jmp tests`, three shots (labels 1-3), then the tests (label 0): 8 -> shot A, 9 -> shot B, 10 -> shot A,
    /// `jmp` default (shot C). Returns the block, the site offset and the shot labels.
    fn besaid() -> (Vec<u8>, u32, [u32; 3]) {
        let mut a = Asm(Vec::new());
        let e0 = a.at();
        a.op("end", None);
        let e1 = a.at();
        a.op("func_facc", Some(0x6016)).op("func_facc", Some(0x6034));
        let site = a.at();
        a.op("pushimm", Some(0xfffb)).op("func", Some(0x7021)).op("popb", None).op("jmp", Some(0));
        let mut shots = [0u32; 3];
        for s in &mut shots {
            *s = a.at();
            a.op("pushimm", Some(2)).op("func_facc", Some(0x7099));
            a.op("func_facc", Some(NATIVE_CAM_SET_POS)).op("jmp", Some(4));
        }
        let tests = a.at();
        for (id, label) in [(8u16, 1u16), (9, 2), (10, 1)] {
            a.op("pushimm", Some(id)).op("pushb", None).op("eq", None).op("popa_jnz", Some(label));
        }
        a.op("jmp", Some(3));
        let done = a.at();
        a.op("end", None);
        let b = block(&a.0, &[e0, e1], &[tests, shots[0], shots[1], shots[2], done]);
        (b, site, shots)
    }

    /// A handler table: signal 0 in slot 0 to worker 0, the entry list giving `0x18`, `0x19`, `0x1c` entry 1.
    fn table() -> Vec<u8> {
        let mut t = vec![1u8, 1, 0, 0xff];
        let list = 8u16;
        t.extend_from_slice(&[0, 0]);
        t.extend_from_slice(&list.to_le_bytes());
        let mut entries = vec![0xffffu16; 0x1d];
        for k in IDLE_REQUESTS {
            entries[usize::from(k)] = 1;
        }
        t.extend_from_slice(&(entries.len() as u16).to_le_bytes());
        for e in entries {
            t.extend_from_slice(&e.to_le_bytes());
        }
        t
    }

    #[test]
    fn the_site_bytes_are_the_scripts() {
        // pushimm -5 (opcode 0x2e with an operand), func 0x7021 (0x35 with one): the bytes found in Besaid's file
        assert_eq!(original_site(), [0xae, 0xfb, 0xff, 0xb5, 0x21, 0x70]);
        assert_eq!(site_bytes(9), [0xae, 9, 0, 0, 0, 0]);
    }

    #[test]
    fn decodes_the_idle_switch() {
        let (b, site, shots) = besaid();
        let idle = decode(&b, &table()).unwrap();
        assert_eq!((idle.worker, idle.entry, idle.site), (0, 1, site));
        assert_eq!(
            idle.shots,
            vec![
                Shot { id: Some(8), ids: 2, at: shots[0] },
                Shot { id: Some(9), ids: 1, at: shots[1] },
                Shot { id: None, ids: 0, at: shots[2] },
            ]
        );
        let cases = cases(&b, &idle);
        assert_eq!(cases, vec![(8, shots[0]), (9, shots[1]), (10, shots[0])]);
        assert_eq!(shot_for(&idle.shots, 10, &cases), 0);
        assert_eq!(shot_for(&idle.shots, 9, &cases), 1);
        assert_eq!(shot_for(&idle.shots, 0, &cases), 2, "the party: the default");
        assert_eq!(pick_id(&idle.shots, 2), Some(-1), "the default's id is one no case tests");
        assert_eq!(pick_id(&idle.shots, 0), Some(8));
    }

    #[test]
    fn no_idle_entry_or_site_offers_nothing() {
        let (b, ..) = besaid();
        let mut t = table();
        t[2] = 0xff;
        assert_eq!(decode(&b, &t), Err(NoShots::NoIdleEntry));
        // a polar-only entry: no ActorGetId before the shot
        let mut a = Asm(Vec::new());
        a.op("end", None);
        let e1 = a.at();
        a.op("func_facc", Some(0x6016)).op("func_facc", Some(NATIVE_CAM_SET_POLAR));
        a.op("pushimm", Some(0xfffb)).op("func", Some(0x7021)).op("popb", None).op("end", None);
        let b = block(&a.0, &[0, e1], &[]);
        assert_eq!(decode(&b, &table()), Err(NoShots::NoSite));
        assert_eq!(decode(&[0u8; 8], &table()), Err(NoShots::Malformed));
    }

    const BLOCK: u32 = 0x0200_0000;
    const TOP: u32 = 0x1000_0000;
    const CAM: u32 = 0x1800_0000;

    /// The live camera's eye.
    fn eye(m: &mut Fake, at: [f32; 3]) {
        m.write_bytes(CAM + 0x61c + 0x50, &at.map(f32::to_le_bytes).concat());
    }

    /// A battle waiting for a command: the formation's block and table, the party's battle slots, and one
    /// present actor (0, a party member, or 2 for an aeon) with the id `id`.
    fn game(block_bytes: &[u8], table_bytes: &[u8], actor: u32, id: u16) -> Fake {
        let mut m = Fake::default();
        m.write_bytes(BLOCK, block_bytes);
        let t = BLOCK + 0x8000;
        m.write_bytes(t, table_bytes);
        STATUS.set(&mut m, 1);
        SCENE_SCRIPT.set(&mut m, BLOCK);
        SECTION1.set(&mut m, t);
        SCENE_NAME.set(&mut m, *b"bsil07_00");
        BATTLE_PARTY.set(&mut m, [0, 4, 5]);
        ffx_battle::actor::bridge::CHR_TOP.set(&mut m, TOP);
        ffx_battle::camera::bridge::CAMERA.set(&mut m, CAM);
        let a = TOP + actor * ffx_battle::actor::ACTOR_SIZE;
        m.write_bytes(a + 0xdc8, &[1]);
        m.write_bytes(a + 0xe, &id.to_le_bytes());
        m
    }

    fn site_now(m: &Fake, b: &[u8], site: u32) -> [u8; 6] {
        let code = u32::from_le_bytes(b[0x30..0x34].try_into().unwrap());
        let mut out = [0u8; 6];
        m.read_bytes(BLOCK + code + site, &mut out);
        out
    }

    #[test]
    fn auto_writes_nothing_a_pick_holds_and_auto_restores() {
        let _l = TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        let (b, site, _) = besaid();
        let mut m = game(&b, &table(), 0, 0);
        let before = m.0.clone();
        ask(None);
        let s = apply(&mut m, None, false).unwrap();
        assert_eq!(s.name, "bsil07_00");
        assert_eq!(s.idle.as_ref().unwrap().shots.len(), 3);
        assert_eq!((s.game_shot, s.pick, s.written), (2, None, false), "the party: the default");
        assert_eq!(m.0, before, "auto writes nothing");
        ask(Some(1));
        let s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!((s.pick, s.written, s.writes), (Some(1), true, 1));
        assert_eq!(site_now(&m, &b, site), site_bytes(9));
        // held: the next boundaries write nothing more
        let s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!(s.writes, 1);
        // another pick
        ask(Some(2));
        let s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!(site_now(&m, &b, site), site_bytes(-1));
        // auto puts the game's bytes back: memory as before
        ask(None);
        let s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!((s.pick, s.written, s.restores), (None, false, 1));
        assert_eq!(m.0, before);
    }

    #[test]
    fn the_game_shot_follows_the_lowest_present_actor() {
        let (b, ..) = besaid();
        let idle = decode(&b, &table()).unwrap();
        let cases = cases(&b, &idle);
        // an aeon (id 8) called in: actor 2 stands alone, and it is the lowest present actor
        let m = game(&b, &table(), 2, 8);
        assert_eq!(first_present_id(&m), 8);
        assert_eq!(shot_for(&idle.shots, first_present_id(&m), &cases), 0);
        // the party stands with it: the party's actor 0 is the lower
        let mut both = game(&b, &table(), 2, 8);
        both.write_bytes(TOP + 0xdc8, &[1]);
        assert_eq!((first_present_id(&both), shot_for(&idle.shots, 0, &cases)), (0, 2));
        assert_eq!(first_present_id(&game(&b, &table(), 0, 9)), 9);
        let mut none = game(&b, &table(), 0, 0);
        none.write_bytes(TOP + 0xdc8, &[0]);
        assert_eq!(first_present_id(&none), -1, "nobody stands: the default");
        assert_eq!(shot_for(&idle.shots, -1, &cases), 2);
    }

    #[test]
    fn places_are_learned_and_name_the_shot_showing() {
        let _l = TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        let (b, site, shots) = besaid();
        let mut m = game(&b, &table(), 0, 0);
        let a = [10.0, 20.0, 30.0];
        let c = [-5.0, 2.0, 7.0];
        eye(&mut m, a);
        // the battle's own shot: a camera that stands still for two seconds is its place, but not while a
        // move is under way (an opening easing in) or the command window is shut
        let mut s = apply(&mut m, None, false).unwrap();
        assert_eq!((s.showing, s.game_shot, s.since_request), (None, 2, STALE), "no request has run");
        for _ in 0..SETTLE {
            s = apply(&mut m, Some(s), false).unwrap();
        }
        assert_eq!(s.places, vec![None; 3], "a new battle's still camera is not a request's doing");
        for _ in 0..STILL {
            s = apply(&mut m, Some(s), true).unwrap();
        }
        assert_eq!(s.places, vec![None; 3], "nothing is learned from a move under way");
        ACTION_DEPTH.set(&mut m, -1);
        for _ in 0..STILL {
            s = apply(&mut m, Some(s), false).unwrap();
        }
        assert_eq!(s.places, vec![None; 3], "nor while no command window is open");
        ACTION_DEPTH.set(&mut m, 0);
        for _ in 0..STILL {
            s = apply(&mut m, Some(s), false).unwrap();
        }
        assert_eq!((s.showing, &s.places), (Some(2), &vec![None, None, Some(a)]));
        // a pick: right after FFXU's request the entry has run, and the camera stands at the shot
        ask(Some(0));
        let mut s = apply(&mut m, Some(s), false).unwrap();
        assert!(s.pending && s.showing == Some(2), "the old shot shows until the request runs");
        eye(&mut m, c);
        s.pending = false;
        s.since_request = 0;
        s.still = 0;
        // the cut, then SETTLE boundaries of standing there
        for _ in 0..=SETTLE {
            s = apply(&mut m, Some(s), false).unwrap();
        }
        assert_eq!((s.showing, &s.places), (Some(0), &vec![Some(c), None, Some(a)]));
        // an action's camera stands nowhere known; with a command running nothing is learned
        let d = [400.0, 400.0, 400.0];
        eye(&mut m, d);
        s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!(s.showing, None, "an action's camera");
        COMMAND_RUNNING.set(&mut m, 1);
        for _ in 0..2 * STILL {
            s = apply(&mut m, Some(s), false).unwrap();
        }
        assert_eq!(s.places[0], Some(c), "nothing is learned while a command runs");
        COMMAND_RUNNING.set(&mut m, 0);
        // the pick comes back after the action: the game's own request ran the idle entry
        eye(&mut m, c);
        for _ in 0..STILL {
            s = apply(&mut m, Some(s), false).unwrap();
        }
        assert_eq!((s.showing, s.pick, s.written), (Some(0), Some(0), true));
        assert_eq!(site_now(&m, &b, site), site_bytes(8));
        let _: [u32; 3] = shots;
    }

    #[test]
    fn the_idle_request_waits_for_the_game_to_wait() {
        let (b, ..) = besaid();
        let mut m = game(&b, &table(), 0, 0);
        assert!(idle_now(&m), "a battle waiting for a command");
        for (at, v) in [
            (CAMERA_LOCK, 1u8),
            (CAMERA_STATE, 1),
            (EFFECT_CAMERA_MODE, 1),
            (COMMAND_STARTED, 1),
            (COMMAND_RUNNING, 1),
        ] {
            at.set(&mut m, v);
            assert!(!idle_now(&m), "while {at:?} is set");
            at.set(&mut m, 0);
        }
        COMMAND_CUE_COUNT.set(&mut m, 1);
        assert!(!idle_now(&m), "a command is queued");
        COMMAND_CUE_COUNT.set(&mut m, 0);
        MESSAGE_WINDOW.set(&mut m, 1);
        assert!(!idle_now(&m), "a message window is up");
        MESSAGE_WINDOW.set(&mut m, 0);
        ACTION_DEPTH.set(&mut m, -1);
        assert!(!idle_now(&m), "no command window");
        ACTION_DEPTH.set(&mut m, 0);
        STATUS.set(&mut m, 0);
        assert!(!idle_now(&m), "outside a battle");
    }

    #[test]
    fn a_party_swap_a_new_battle_and_the_end_reset_to_auto() {
        let _l = TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        let (b, site, _) = besaid();
        let mut m = game(&b, &table(), 0, 0);
        ask(Some(0));
        let s = apply(&mut m, None, false).unwrap();
        // the first boundary of a battle is auto: the ask before it is dropped
        assert_eq!(s.pick, None);
        ask(Some(0));
        let s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!(s.pick, Some(0));
        BATTLE_PARTY.set(&mut m, [0, 4, 6]);
        let s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!(s.pick, None, "a party swap");
        assert_eq!(site_now(&m, &b, site), original_site());
        assert_eq!(asked(), None);
        ask(Some(0));
        let s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!(s.pick, Some(0));
        STATUS.set(&mut m, 0);
        assert_eq!(apply(&mut m, Some(s), false), None, "the battle's end");
        assert_eq!(asked(), None);
    }

    #[test]
    fn a_site_someone_else_changed_is_left_alone() {
        let _l = TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        let (b, site, _) = besaid();
        let mut m = game(&b, &table(), 0, 0);
        let s = apply(&mut m, None, false).unwrap();
        let code = u32::from_le_bytes(b[0x30..0x34].try_into().unwrap());
        m.write_bytes(BLOCK + code + site, &[0x11; 6]);
        ask(Some(1));
        let s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!(s.writes, 0);
        assert_eq!(site_now(&m, &b, site), [0x11; 6]);
        // nor at the boundaries after: the pick is dropped, not held over another's bytes
        assert_eq!((s.pick, s.written), (None, false));
        let s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!((s.writes, s.restores, s.written), (0, 0, false));
        assert_eq!(site_now(&m, &b, site), [0x11; 6]);
        // and a site changed by another under FFXU's pick is neither picked over nor "put back"
        m.write_bytes(BLOCK + code + site, &original_site());
        ask(Some(1));
        let s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!((s.writes, s.written), (1, true));
        m.write_bytes(BLOCK + code + site, &[0x22; 6]);
        ask(Some(0));
        let s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!((s.writes, s.pick, s.written), (1, None, false));
        assert_eq!(site_now(&m, &b, site), [0x22; 6]);
        ask(None);
        let s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!(s.restores, 0);
        assert_eq!(site_now(&m, &b, site), [0x22; 6]);
        ask(None);
    }

    #[test]
    fn a_battle_read_again_under_a_pick_is_never_written_over() {
        let _l = TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        let (b, site, _) = besaid();
        let mut m = game(&b, &table(), 0, 0);
        let s = apply(&mut m, None, false).unwrap();
        ask(Some(1));
        let s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!((s.writes, s.written), (1, true));
        // the same file read again into the same block (the game's bytes back): the pick is dropped, nothing
        // written, nothing "restored"
        let code = u32::from_le_bytes(b[0x30..0x34].try_into().unwrap());
        m.write_bytes(BLOCK + code + site, &original_site());
        let s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!((s.writes, s.restores, s.pick, s.written), (1, 0, None, false));
        assert_eq!(asked(), None);
        assert_eq!(site_now(&m, &b, site), original_site());
        // another battle's file at the same block address (one battle straight after another): a new battle, auto,
        // and the old one's site is not written into the new one's code
        ask(Some(1));
        let s = apply(&mut m, Some(s), false).unwrap();
        assert!(s.written);
        let serial = s.serial;
        let other = vec![0x33u8; b.len()];
        m.write_bytes(BLOCK, &other);
        SCENE_NAME.set(&mut m, *b"cdsp00_00");
        let s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!((s.serial, s.pick, s.written, s.writes), (serial + 1, None, false, 0));
        let mut now = vec![0u8; other.len()];
        m.read_bytes(BLOCK, &mut now);
        assert_eq!(now, other, "the new battle's block is untouched");
        ask(None);
    }

    #[test]
    fn the_wire_form() {
        let (b, ..) = besaid();
        let idle = decode(&b, &table()).unwrap();
        let s = State {
            name: "bsil07_00".into(),
            idle: Some(idle),
            pick: Some(1),
            written: true,
            writes: 2,
            requests: 1,
            request: 0x1c,
            eye: [1.0, 2.0, 3.0],
            look_at: [-1.0, 0.0, 4.5],
            places: vec![None, Some([5.0, 6.0, 7.0]), None],
            showing: Some(1),
            refused: 2,
            ..State::default()
        };
        let w = encode(&s, true);
        assert_eq!(&w[..4], b"FXBC");
        assert_eq!(w.len(), HEADER + SHOT_BYTES * 3);
        assert_eq!((w[6], w[7], w[8], w[10], w[11]), (1, 0, 3, 1, 1));
        assert_eq!(u32::from_le_bytes(w[24..28].try_into().unwrap()), s.requests);
        assert_eq!(u32::from_le_bytes(w[28..32].try_into().unwrap()), 0x1c);
        let f = |o: usize| f32::from_le_bytes(w[o..o + 4].try_into().unwrap());
        assert_eq!((f(32), f(36), f(40), f(44), f(48), f(52)), (1.0, 2.0, 3.0, -1.0, 0.0, 4.5));
        assert_eq!(&w[56..65], b"bsil07_00");
        assert_eq!(u32::from_le_bytes(w[68..72].try_into().unwrap()), s.serial);
        assert_eq!((w[76], w[77]), (1, 2));
        // per shot: the case id, the ids reaching it, whether its place is known, its label, its place
        assert_eq!((i16::from_le_bytes([w[80], w[81]]), w[82], w[83]), (8, 2, 0));
        assert_eq!((i16::from_le_bytes([w[104], w[105]]), w[106], w[107]), (9, 1, 1));
        assert_eq!((f(112), f(116), f(120)), (5.0, 6.0, 7.0));
        assert_eq!(i16::from_le_bytes([w[128], w[129]]), i16::MIN);
        assert_eq!(u32::from_le_bytes(w[144..148].try_into().unwrap()), 0, "the spare");
        let none = encode(&State::default(), false);
        assert_eq!((none.len(), none[6], none[7], none[10], none[76]), (HEADER, 0, 5, 0xff, 0xff));
        assert!(none[28..56].iter().all(|&b| b == 0), "no camera outside a battle");
    }

    #[test]
    fn the_module_reads_only_for_a_reader() {
        let _l = TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        // the shared statics: start asleep, as after a long time without a reader
        while looking() {}
        assert!(!looking(), "asleep until the wire form is asked for");
        *STATE.lock().unwrap_or_else(PoisonError::into_inner) = None;
        let mut wire = [0u8; HEADER];
        assert_eq!(encoded_into(&mut wire), HEADER, "no battle: the header alone");
        assert_eq!(encoded_into(&mut wire[..HEADER - 1]), 0, "it does not fit");
        for _ in 0..READER_IDLE {
            assert!(looking(), "read while somebody looks");
        }
        assert!(!looking(), "nobody has asked for four seconds");
    }

    #[test]
    fn a_reader_that_stops_looking_loses_its_pick() {
        let _l = TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        let (b, site, _) = besaid();
        let mut m = game(&b, &table(), 0, 0);
        ask(Some(1));
        let mut s = apply(&mut m, None, false).unwrap();
        ask(Some(1));
        s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!((s.pick, s.written), (Some(1), true));
        // nobody looks: the pick is given back at the boundary, and the request it makes is still waited for
        assert!(nobody_looking(Some(&s)));
        assert_eq!(asked(), None);
        s = apply(&mut m, Some(s), false).unwrap();
        assert_eq!((s.pick, s.written, s.restores), (None, false, 1));
        assert_eq!(site_now(&m, &b, site), original_site());
        assert!(s.pending);
        assert!(nobody_looking(Some(&s)), "until the request has run");
        // observe makes it once the game is idle; then the module sleeps, and never wakes for nothing
        s.pending = false;
        assert!(!nobody_looking(Some(&s)));
        assert!(!nobody_looking(None));
        assert_eq!(asked(), None);
    }

    static TEST_LOCK: Mutex<()> = Mutex::new(());
}
