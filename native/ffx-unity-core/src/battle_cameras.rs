// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B52, battle-cameras): the battle's idle camera shots, read.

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
//! ([`SCENE_SCRIPT`], with the handler table at [`SECTION1`]): the site where the entry asks for the actor's id
//! (`pushimm -5; func 0x7021; popb`) and the switch's cases in the order it tests them, grouped by the label each
//! jumps to (one shot per label, the default last). Nothing of the game is written, and nothing is read while
//! nobody looks ([`encoded`]). Which shot the game shows now is *learned* from the live camera: where it stands
//! while the game waits for a command, with nothing running and no move under way, is the place of the game's own
//! shot, so no camera maths is needed and the polar shots work too.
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
/// What [`quiet`] reads (`ffx_battle`'s names): the camera lock and the script camera's state (`atel`), the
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
/// Boundaries a still camera with nothing running takes to be a shot's place.
const STILL: u32 = 60;
/// How close (game units) the live camera must be to a shot's place to be showing it.
const NEAR: f32 = 1.0;
/// Boundaries the camera may move in and still count as still.
const JITTER: f32 = 0.02;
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
    /// The formation's block address (its identity within a battle).
    pub block: u32,
    /// The decoded idle entry, or why there is none.
    pub idle: Option<Idle>,
    pub why: Option<NoShots>,
    /// Every case and its label (to name the game's own shot).
    pub cases: Vec<(i16, u32)>,
    /// The shot the game's own switch picks now (the lowest present actor's id).
    pub game_shot: usize,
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
    /// The camera has a move under way.
    pub moving: bool,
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

static STATE: Mutex<Option<State>> = Mutex::new(None);
/// The battles seen so far.
static SERIAL: Mutex<u32> = Mutex::new(0);
/// Boundaries since the wire form was last asked for.
static READER: Mutex<u32> = Mutex::new(READER_IDLE);
/// The lowest present battle actor's id (`Battle_FirstSelectedActor(-5)`'s actor `+0xe`), -1 for none.
fn first_present_id(mem: &impl Mem) -> i16 {
    let i = ffx_battle::body::bridge::battle_first_selected_actor(mem, 0, 0xffff_fffb, 0, 1);
    if i < 0 {
        return -1;
    }
    let a = ffx_battle::actor::bridge::ms_get_chr(mem, i.cast_unsigned());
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

/// One boundary: whether the wire form was asked for since [`READER_IDLE`] boundaries (somebody is looking),
/// which is the only time anything is read.
fn looking() -> bool {
    let mut since = READER.lock().unwrap_or_else(PoisonError::into_inner);
    let awake = *since < READER_IDLE;
    *since = since.saturating_add(1);
    awake
}

/// One frame boundary on the game thread: reads the battle's shots (once a battle), and where the game's own
/// shot stands while the game waits. Nothing of the game is written (its memory is only borrowed).
pub fn apply(mem: &impl Mem, prev: Option<State>, moving: bool) -> Option<State> {
    let in_battle = STATUS.get(mem) != 0;
    let block = SCENE_SCRIPT.get(mem);
    if !in_battle || block == 0 {
        return None;
    }
    let mut s = match prev {
        Some(p) if p.block == block => p,
        _ => {
            *SERIAL.lock().unwrap_or_else(PoisonError::into_inner) += 1;
            let name = SCENE_NAME.get(mem);
            let name: String = name.iter().take_while(|&&c| c != 0).map(|&c| char::from(c)).collect();
            State {
                name,
                block,
                serial: *SERIAL.lock().unwrap_or_else(PoisonError::into_inner),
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
    let Some(idle) = s.idle.clone() else {
        return Some(s);
    };
    s.game_shot = shot_for(&idle.shots, first_present_id(mem), &s.cases);
    s.request = live_request(mem);
    s.eye = live_point(mem, 1);
    s.look_at = live_point(mem, 0);
    // where the game's own shot stands, learned from the live camera: a camera that stands still for two
    // seconds with the command window open, nothing running and no move under way
    if s.places.len() != idle.shots.len() {
        s.places = vec![None; idle.shots.len()];
    }
    let calm = quiet(mem) && ACTION_DEPTH.get(mem) >= 0 && !moving && s.eye != [0.0; 3];
    s.still = if calm && still(s.eye, s.last_eye) { s.still.saturating_add(1) } else { 0 };
    s.last_eye = s.eye;
    s.moving = moving;
    if calm && s.still >= STILL && s.places[s.game_shot].is_none() {
        s.places[s.game_shot] = Some(s.eye);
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
    if !looking() {
        return;
    }
    let prev = STATE.lock().unwrap_or_else(PoisonError::into_inner).clone();
    if prev.is_none() && STATUS.get(&exec.mem()) == 0 {
        return;
    }
    // a battle's opening eases its camera in: nothing is learned from a move under way
    let handle = live_request(&exec.mem());
    let moving = exec.call_cdecl(CAM_IS_MOVING, &[handle, 1]).is_ok_and(|r| r != 0);
    let mem = exec.mem();
    let next = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| apply(&mem, prev, moving)))
        .unwrap_or(None);
    *STATE.lock().unwrap_or_else(PoisonError::into_inner) = next;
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
/// | 10 | `u8` | reserved (0xff) |
/// | 11 | `u8` | reserved (0) |
/// | 12 | `u8` | the camera worker |
/// | 13 | `u8` | reserved (0) |
/// | 14 | `u16` | the idle entry |
/// | 16 | `u32[3]` | reserved (0) |
/// | 28 | `u32` | the live camera slot's request id, as the game keeps it (byte 2 its level; 0 none) |
/// | 32 | `f32[3]` | the live camera's eye |
/// | 44 | `f32[3]` | the live camera's look-at |
/// | 56 | `[u8; 12]` | the battle file's name, 0-padded |
/// | 68 | `u32` | the battle's serial (1 for the first the native side saw) |
/// | 72 | `u32` | frame boundaries seen in this battle |
/// | 76 | `u8` | the shot the live camera stands at (0xff: another camera, or none seen yet) |
/// | 77 | `u8` | reserved (0) |
/// | 78 | `u8` | 1 while the camera has a move under way (`Cam_IsMoving`) |
/// | 79 | `u8` | 0 |
/// | 80 | per shot | `i16` case id (`i16::MIN` the default), `u8` ids reaching it, `u8` 1 where its place is known, `u32` its label, `f32[3]` where it puts the camera, `u32` 0 |
#[must_use]
pub fn encode(s: &State, in_battle: bool) -> Vec<u8> {
    let shots = s.idle.as_ref().map_or(&[][..], |i| &i.shots[..]);
    let mut b = Vec::with_capacity(HEADER + SHOT_BYTES * shots.len());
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
    b.push(0xff);
    b.push(0);
    b.push(s.idle.as_ref().map_or(0, |i| i.worker));
    b.push(0);
    b.extend_from_slice(&s.idle.as_ref().map_or(0, |i| i.entry).to_le_bytes());
    b.extend_from_slice(&[0u8; 12]);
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
    b.push(0);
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
    b
}

/// The newest state's wire form. Asking for it is what keeps the module reading at the game thread's boundaries
/// ([`observe`]); after a pause of [`READER_IDLE`] boundaries the battle is read afresh.
#[must_use]
pub fn encoded() -> Vec<u8> {
    {
        let mut since = READER.lock().unwrap_or_else(PoisonError::into_inner);
        if *since >= READER_IDLE {
            *STATE.lock().unwrap_or_else(PoisonError::into_inner) = None;
        }
        *since = 0;
    }
    let s = STATE.lock().unwrap_or_else(PoisonError::into_inner).clone();
    let in_battle = s.is_some();
    encode(&s.unwrap_or_default(), in_battle)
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

    /// A battle waiting for a command: the formation's block and table, and one present actor (0, a party
    /// member, or 2 for an aeon) with the id `id`.
    fn game(block_bytes: &[u8], table_bytes: &[u8], actor: u32, id: u16) -> Fake {
        let mut m = Fake::default();
        m.write_bytes(BLOCK, block_bytes);
        let t = BLOCK + 0x8000;
        m.write_bytes(t, table_bytes);
        STATUS.set(&mut m, 1);
        SCENE_SCRIPT.set(&mut m, BLOCK);
        SECTION1.set(&mut m, t);
        SCENE_NAME.set(&mut m, *b"bsil07_00");
        ffx_battle::actor::bridge::CHR_TOP.set(&mut m, TOP);
        ffx_battle::camera::bridge::CAMERA.set(&mut m, CAM);
        let a = TOP + actor * ffx_battle::actor::ACTOR_SIZE;
        m.write_bytes(a + 0xdc8, &[1]);
        m.write_bytes(a + 0xe, &id.to_le_bytes());
        m
    }

    #[test]
    fn a_battle_is_read_again_until_its_file_is_there_then_once() {
        let _l = TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        let (b, ..) = besaid();
        // the formation's table is not in memory yet: the read is tried again every 15 boundaries
        let mut m = game(&b, &[], 0, 0);
        let mut s = apply(&m, None, false).unwrap();
        assert_eq!((s.age, s.name.as_str(), s.why), (1, "bsil07_00", Some(NoShots::Malformed)));
        s = apply(&m, Some(s), false).unwrap();
        assert_eq!((s.age, s.why), (2, Some(NoShots::Malformed)), "not at every boundary");
        m.write_bytes(BLOCK + 0x8000, &table());
        while s.idle.is_none() {
            s = apply(&m, Some(s), false).unwrap();
        }
        assert_eq!((s.age, s.why.is_none()), (16, true), "the 15th boundary after the first try");
        assert_eq!(s.idle.as_ref().unwrap().shots.len(), 3);
        assert_eq!((s.showing, s.places.len()), (None, 3), "nothing is known about the camera yet");
        // the list is not read again within the battle
        let age = s.age;
        m.write_bytes(BLOCK + 0x10, &[0; 4]);
        s = apply(&m, Some(s), false).unwrap();
        assert_eq!((s.age, s.idle.is_some(), s.why), (age + 1, true, None));
        // another block is another battle: its list is read at once, and nothing of the old one is kept
        let second = BLOCK + 0x1_0000;
        m.write_bytes(second, &b);
        SCENE_SCRIPT.set(&mut m, second);
        let old_serial = s.serial;
        let s = apply(&m, Some(s), false).unwrap();
        assert_eq!((s.block, s.age, s.serial), (second, 1, old_serial + 1));
        assert!(s.idle.is_some() && s.places == vec![None; 3]);
        // the battle's end: nothing is kept
        STATUS.set(&mut m, 0);
        assert_eq!(apply(&m, Some(s), false), None);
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
    fn a_still_camera_names_the_shot_showing() {
        let _l = TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        let (b, ..) = besaid();
        let mut m = game(&b, &table(), 0, 0);
        let a = [10.0, 20.0, 30.0];
        let c = [-5.0, 2.0, 7.0];
        eye(&mut m, a);
        // the game's own shot: a camera that stands still for two seconds is its place, but not while a
        // move is under way (an opening easing in), the command window is shut or a command runs
        let mut s = apply(&m, None, false).unwrap();
        assert_eq!((s.showing, s.game_shot), (None, 2), "nothing is known yet");
        for _ in 0..STILL - 1 {
            s = apply(&m, Some(s), false).unwrap();
        }
        assert_eq!((s.still, s.showing), (STILL - 1, None), "not yet two seconds");
        s = apply(&m, Some(s), false).unwrap();
        assert_eq!((s.showing, &s.places), (Some(2), &vec![None, None, Some(a)]), "the party's default");
        eye(&mut m, c);
        for _ in 0..STILL {
            s = apply(&m, Some(s), true).unwrap();
        }
        assert_eq!(s.places, vec![None, None, Some(a)], "nothing is learned from a move under way");
        ACTION_DEPTH.set(&mut m, -1);
        for _ in 0..STILL {
            s = apply(&m, Some(s), false).unwrap();
        }
        assert_eq!(s.places, vec![None, None, Some(a)], "nor while no command window is open");
        ACTION_DEPTH.set(&mut m, 0);
        COMMAND_RUNNING.set(&mut m, 1);
        for _ in 0..STILL {
            s = apply(&m, Some(s), false).unwrap();
        }
        assert_eq!(s.places, vec![None, None, Some(a)], "nor while a command runs");
        COMMAND_RUNNING.set(&mut m, 0);
        // a camera that stands still elsewhere is no shot of the list
        for _ in 0..=STILL {
            s = apply(&m, Some(s), false).unwrap();
        }
        assert_eq!((s.showing, &s.places), (None, &vec![None, None, Some(a)]));
        // an aeon called in (actor 2, id 8, now the lowest present actor): its shot is learned the same way
        m.write_bytes(TOP + 0xdc8, &[0]);
        let aeon = TOP + 2 * ffx_battle::actor::ACTOR_SIZE;
        m.write_bytes(aeon + 0xdc8, &[1]);
        m.write_bytes(aeon + 0xe, &8u16.to_le_bytes());
        let d = [1.0, -2.0, 3.5];
        eye(&mut m, d);
        s = apply(&m, Some(s), false).unwrap();
        assert_eq!((s.game_shot, s.showing), (0, None));
        for _ in 0..STILL - 1 {
            s = apply(&m, Some(s), false).unwrap();
        }
        assert_eq!(s.places[0], None, "not yet two seconds");
        s = apply(&m, Some(s), false).unwrap();
        assert_eq!((s.showing, &s.places), (Some(0), &vec![Some(d), None, Some(a)]));
        // the aeon dismissed: the party's shot is known at once
        m.write_bytes(TOP + 0xdc8, &[1]);
        eye(&mut m, a);
        s = apply(&m, Some(s), false).unwrap();
        assert_eq!((s.game_shot, s.showing), (2, Some(2)));
    }

    #[test]
    fn the_wire_form() {
        let (b, ..) = besaid();
        let s = State {
            name: "bsil07_00".into(),
            idle: Some(decode(&b, &table()).unwrap()),
            serial: 3,
            age: 133,
            request: 0x0505_0200,
            eye: [1.0, 2.0, 3.0],
            look_at: [-1.0, 0.0, 4.5],
            places: vec![None, Some([5.0, 6.0, 7.0]), None],
            showing: Some(1),
            moving: true,
            ..State::default()
        };
        let w = encode(&s, true);
        assert_eq!(&w[..4], b"FXBC");
        assert_eq!(w.len(), HEADER + SHOT_BYTES * 3);
        assert_eq!((w[6], w[7], w[8], w[9], w[12]), (1, 0, 3, 0, 0));
        // reserved until a pick is made: auto, and all zero
        assert_eq!((w[10], w[11], w[13], w[77]), (0xff, 0, 0, 0));
        assert!(w[16..28].iter().all(|&v| v == 0));
        assert_eq!(u32::from_le_bytes(w[28..32].try_into().unwrap()), 0x0505_0200);
        let f = |o: usize| f32::from_le_bytes(w[o..o + 4].try_into().unwrap());
        assert_eq!((f(32), f(36), f(40), f(44), f(48), f(52)), (1.0, 2.0, 3.0, -1.0, 0.0, 4.5));
        assert_eq!(&w[56..65], b"bsil07_00");
        let at = |o: usize| u32::from_le_bytes(w[o..o + 4].try_into().unwrap());
        assert_eq!((at(68), at(72)), (3, 133));
        assert_eq!((w[76], w[78], w[79]), (1, 1, 0));
        // per shot: the case id, the ids reaching it, whether its place is known, its label, its place
        assert_eq!((i16::from_le_bytes([w[80], w[81]]), w[82], w[83]), (8, 2, 0));
        assert_eq!((i16::from_le_bytes([w[104], w[105]]), w[106], w[107]), (9, 1, 1));
        assert_eq!((f(112), f(116), f(120)), (5.0, 6.0, 7.0));
        assert_eq!(i16::from_le_bytes([w[128], w[129]]), i16::MIN);
        assert_eq!(at(144), 0, "the spare");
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
        let _ = encoded();
        for _ in 0..READER_IDLE {
            assert!(looking(), "read while somebody looks");
        }
        assert!(!looking(), "nobody has asked for four seconds");
    }

    static TEST_LOCK: Mutex<()> = Mutex::new(());
}
