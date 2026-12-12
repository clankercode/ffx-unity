// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B163, small-fixes).

//! Whether one of the game's timed mini-games runs, from the game's own markers, so FFXU can run it at ×1
//! (the owner, 2026-12-08: "game speed should be 1x when doing the jecht shot (and other minigames)").
//!
//! The PC port already has a list of where its own speed booster stays off (`SpdCtrl_ScaleElapsedTime`,
//! `0x006f7340`): the maps of `g_SpdCtrlExcludedMaps` (the blitzball pool, map 62; its other match map 355; the
//! chase of Sin under water, 385; Home's corridor during its timed escape) and the battle magic that waits on the
//! player's timing (`ffx_pcui::spdctrl::BLOCKING_MAGIC`). Overdrive mini-games show their window
//! ([`crate::overdrive`]). The field mini-games that the booster leaves alone poll the pad without its repeat and
//! menu filters, through `PadIsHeldRaw` / `PadIsPressedRaw` (natives `0x0050` / `0x0051`): a census of all 329
//! event scripts finds them only in the Jecht Shot (swin00, swin02) and the Thunder Plains' lightning (kami00,
//! kami03), each inside a loop that polls them once an update. So the field marker is a worker whose PC is inside
//! such a loop. Nothing is written to the game.
//!
//! Lane B170 (minigames-1x) adds the field games that run against a clock, and blitzball match/drill events outside
//! the booster's map table. Every timed field game shows its clock the same way: one worker loops setting a window's
//! digits (`MsgSetValue`, native `0x009e`, and no other native) and then waiting 3 frames. The census finds that loop
//! in exactly ten workers of the 329 events: the Calm Lands trainer (nagi00), the Remiem race (lmyt00), the butterfly
//! hunt (mcfr01, mcfr02) and the cactuar hunt (bika00-03, hiku15, ssbt03). Real blitzball matches play in map 62
//! (`bltz0000`, already in the booster's table), and the tutorial starts in map 355 (`bltz0005`, also in the table),
//! but its interactive drills jump to map 356 (`bltz0006`), which the booster's table leaves out (as is `bltz0002`,
//! map 352, an unused copy). Matching those events by name covers all of them.
//!
//! Lane B190 (speed-fixes) takes blitzball back out (the owner, 2026-12-10: "blitzball is one of the minigames where
//! it changes to 1x, but we shouldn't do that for blitzball. the player probably wants it fast"). Matches and the
//! tutorial drills run at the player's speed: while the game's blitzball flag (`g_AtelEventBltzFlag`) is set, a map of
//! the booster's table (62, 355) is not a hold, and [`BLITZ`] stays defined but off ([`BLITZ_HOLDS`]). FFXU's speed
//! is the host clock, not the PC booster, so the booster's own table never forced x1 by itself: only this rule
//! followed it. The chase of Sin (385) and Home's escape keep their x1.
//!
//! Lane B248 (thunder-plains) gives the lightning dodge its own reason ([`LIGHTNING`], 10): the owner, 2026-12-11, wants
//! it to keep the player's speed. A raw-pad loop is the dodge when the running event is `ka/kami0000` or `ka/kami0300`
//! (by `g_EventName`, as the blitzball matches are); the Jecht Shot's loops stay [`RAW_PAD`]. The frontend's setting
//! "Lightning dodge" decides whether reason 10 holds the speed: off (the default) leaves it at the player's.

//! Lane B177 (minigames-1x-3) adds the timed scenes with neither a clock nor a raw-pad loop. Two shapes, from a
//! census of the 329 events and 361 monster scripts:
//! - a challenge loop ([`CHALLENGE`]): a loop that waits a frame, reads the player live (the held pad, the stick or
//!   the player's distance) and can start a battle inside the loop (`BtlLabelExe`, native `0x7002`), with no
//!   `WaitForever` in it. Exactly two scenes: Gagazet's First Trial ring throw (mtgz0700 w22: miss and a battle
//!   starts) and the falling icicles inside Sin (sins0500 w7-w22: one under you starts a battle).
//! - a patrol ([`PATROL`]): a character worker whose touch entry (e5) starts a battle, while it runs an entry that
//!   walks it (`MoveStart`, native `0x0018`). Exactly one scene: the guards of the Macalania Temple escape (mcyt0000
//!   w11-w16), who walk their routes once and are parked on `WaitForever` the rest of the time. (B170's review named
//!   maca0100/0200; those are the cutscenes before and after.)
//!
//! - a conveyor ride ([`CONVEYOR`], the owner, 2026-12-09: "yes to bevelle conveyor"): the Bevelle Cloister's moving
//!   floor (bvyt1100). Stepping on (hold a direction 20 frames, w38 e8-e15) is not timed, the same as the cloister
//!   pedestals; the ride is. A director entry (w15 e7) arms the junction triggers (`WorkerTriggerSetActive`, native
//!   `0x0133`, `(T, 1)`) and moves the player (w0 e6) and the platform (w14 e6-e8) in frame-counted segments
//!   (`MoveSetFrames`); a junction is a trigger worker whose touch entry (e5) reads the held pad (`PadIsHeld` /
//!   `PadHeld`) and stops another worker's moves (`WorkerStopMoveAll`, native `0x0036`), so the player turns only by
//!   holding the direction while the platform crosses it (five of the eleven also only while their lamp, a blinker
//!   loop of w19-w25 e1 every 12 frames, is lit). At x2 each crossing lasts half as long. The marker is the director
//!   entry from its first junction-arming call to its end, without its idle loops (loops whose only native is
//!   `WaitFrames`: the wait for the ride's start at the station, the park after the last stop). The census finds the
//!   junction in no other event (the cloister pedestals and the other cloisters read the pad in a worker's own push
//!   entries and arm no other trigger).

use std::collections::HashMap;
use std::ops::Range;
use std::sync::atomic::{AtomicU32, Ordering};
use std::sync::{Arc, Mutex, PoisonError};

use ffx_bridge::Mem;
use ffx_host::arena::{Arena, ArenaMem};
use ffx_host::exec::Shared;
use ffx_script::Script;
use ffx_script::opcode::{OPCODES, Operand, by_name};
use ffx_script::vm::{block, bridge, ctrl, worker};

use crate::atel_view::{LiveWorker, read_workers_arena};

/// No mini-game.
pub const NONE: u8 = 0;
/// A field worker polls the raw pad in a loop (the Jecht Shot, the Thunder Plains' lightning).
pub const RAW_PAD: u8 = 1;
/// An Overdrive mini-game's window is open.
pub const OVERDRIVE: u8 = 2;
/// The room is one where the game's own speed booster stays off (blitzball, the chase of Sin, Home's escape).
pub const BOOSTER_MAP: u8 = 3;
/// In battle, the magic on show is one where the booster stays off (a timed command's reels or gauge).
pub const BOOSTER_MAGIC: u8 = 4;
/// A field worker runs a game clock: a loop that sets a window's digits and waits (chocobo races, butterflies,
/// cactuars).
pub const CLOCK: u8 = 5;
/// A blitzball match or tutorial drill event runs (covers maps outside the booster's table, such as `bltz0006` map 356).
/// Off since lane B190 ([`BLITZ_HOLDS`]); the number stays reserved.
pub const BLITZ: u8 = 6;
/// Whether blitzball holds x1 (lane B170) or runs at the player's speed (lane B190, the owner, 2026-12-10).
pub const BLITZ_HOLDS: bool = false;
/// A field worker runs a challenge loop: it reads the player each frame and starts a battle on a fail (Gagazet's
/// ring throw, the icicles inside Sin).
pub const CHALLENGE: u8 = 7;
/// A guard that starts a battle on touch walks its route (the Macalania Temple escape).
pub const PATROL: u8 = 8;
/// A conveyor ride runs: a director arms junction triggers that take the held pad only while the floor crosses them
/// (the Bevelle Cloister's moving floor).
pub const CONVEYOR: u8 = 9;
/// The Thunder Plains' lightning dodge (lane B248): a raw-pad loop of the `ka/kami0000` or `ka/kami0300`
/// event. Its own reason so that the setting can leave it at the player's speed.
pub const LIGHTNING: u8 = 10;

/// `PadIsHeldRaw` and `PadIsPressedRaw`.
pub const RAW_PAD_NATIVES: [u16; 2] = [0x0050, 0x0051];
/// `WaitFrames`.
pub const WAIT_FRAMES: u16 = 0x0000;
/// `MsgSetValue` (window, slot, kind, value): a number shown in a message window.
pub const MSG_SET_VALUE: u16 = 0x009e;
/// The natives that read the player live: `PadHeld`, `PadIsHeld`, `PadGetBindFlag` (stick), `PadGetAnalog`,
/// `WorkerDistanceXZ` and `DistanceXZ`. (`PadIsPressed`, `0x004d`, the confirm press, is not one of them.)
pub const PLAYER_READS: [u16; 6] = [0x0044, 0x004c, 0x0121, 0x0122, 0x00a5, 0x101a];
/// `BtlLabelExe`: starts a battle.
pub const BATTLE_START: u16 = 0x7002;
/// `WaitForever`.
pub const WAIT_FOREVER: u16 = 0x005f;
/// `MoveStart`: a worker starts walking to its move target.
pub const MOVE_START: u16 = 0x0018;
/// `PadIsHeld` and `PadHeld`: the held pad (not the stick, not the confirm press).
pub const HELD_PAD: [u16; 2] = [0x004c, 0x0044];
/// `WorkerStopMoveAll` (worker): stops every move of a worker.
pub const STOP_MOVE_ALL: u16 = 0x0036;
/// `WorkerTriggerSetActive` (worker, on): arms or disarms a trigger worker.
pub const TRIGGER_SET_ACTIVE: u16 = 0x0133;
/// The entry the game runs when the player touches a character worker.
const TOUCH_ENTRY: usize = 5;
/// `Worker::kind` of a character (actor) worker.
const CHARACTER_WORKER: u16 = 1;

/// `g_CurrentMapNo`, the map the booster checks.
const CURRENT_MAP_NO: u32 = 0x012f_bc40;

/// One update's inputs to [`reason`], read from the game.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct Inputs {
    pub map: u32,
    pub in_battle: bool,
    pub story: u16,
    /// `g_SpdCtrlExcludedMaps`, read live (the exe's table).
    pub excluded_maps: [u32; 3],
    /// `MagicFile_GetMagicId` while a magic file is loaded.
    pub magic: Option<u32>,
    pub battle_window_open: bool,
    pub window_control: u32,
    /// [`crate::overdrive::Window::kind`].
    pub overdrive: u8,
    pub raw_pad: bool,
    /// A worker is inside a game-clock loop ([`clock_loops`]).
    pub clock: bool,
    /// A blitzball match's event runs.
    pub blitz: bool,
    /// The game's blitzball flag is set (`g_AtelEventBltzFlag`: a `bltz*` event is loaded).
    pub blitz_loaded: bool,
    /// A worker is inside a challenge loop ([`challenge_loops`]).
    pub challenge: bool,
    /// A guard that starts a battle on touch is walking ([`patrol_ranges`]).
    pub patrol: bool,
    /// A worker is inside a conveyor ride ([`conveyor_rides`]).
    pub conveyor: bool,
}

/// Which mini-game runs ([`NONE`] for none): the game's own markers, in this order.
#[must_use]
pub fn reason(i: &Inputs) -> u8 {
    if i.raw_pad {
        return RAW_PAD;
    }
    if i.overdrive != crate::overdrive::NONE {
        return OVERDRIVE;
    }
    // blitzball's maps are in the booster's table; since B190 they run at the player's speed
    if ffx_pcui::spdctrl::map_excluded(i.map, i.in_battle, i.excluded_maps, || i.story) && (BLITZ_HOLDS || !i.blitz_loaded)
    {
        return BOOSTER_MAP;
    }
    if i.in_battle
        && ffx_pcui::spdctrl::magic_excluded_eax(i.magic, i.battle_window_open, || i.window_control) & 0xff != 0
    {
        return BOOSTER_MAGIC;
    }
    if i.clock {
        return CLOCK;
    }
    if BLITZ_HOLDS && i.blitz {
        return BLITZ;
    }
    if i.challenge {
        return CHALLENGE;
    }
    if i.patrol {
        return PATROL;
    }
    if i.conveyor {
        return CONVEYOR;
    }
    NONE
}

/// Every backward branch of every worker as a loop: its decoded code and the loop's first and last instruction
/// indexes, handed to `keep`; the kept loops' code ranges (code offsets, end exclusive) come back.
fn loops_where(script: &Script, mut keep: impl FnMut(&[ffx_script::Instr]) -> bool) -> Vec<Range<u32>> {
    let mut out = Vec::new();
    for w in script.workers() {
        let Ok(code) = script.decode(w.range.clone()) else {
            continue;
        };
        for (k, ins) in code.iter().enumerate() {
            let Some(v) = ins.operand else { continue };
            if OPCODES[usize::from(ins.opcode)].operand != Operand::Label {
                continue;
            }
            let Some(&target) = w.labels.get(usize::from(v)) else {
                continue;
            };
            if target > ins.offset {
                continue;
            }
            let start = code.partition_point(|i| i.offset < target);
            if keep(&code[start..=k]) {
                out.push(target..ins.offset + ins.len());
            }
        }
    }
    out
}

/// The native an instruction calls (`func` / `func_facc`), if any.
fn native_of(ins: &ffx_script::Instr) -> Option<u16> {
    let func = by_name("func").unwrap_or(0xff);
    let func_facc = by_name("func_facc").unwrap_or(0xff);
    if ins.opcode == func || ins.opcode == func_facc { ins.operand } else { None }
}

/// The code ranges (code offsets, end exclusive) of every loop that calls a raw-pad native: a backward branch to
/// one of its worker's labels, from the label to the branch's end.
#[must_use]
pub fn raw_pad_loops(script: &Script) -> Vec<Range<u32>> {
    loops_where(script, |body| body.iter().any(|i| native_of(i).is_some_and(|n| RAW_PAD_NATIVES.contains(&n))))
}

/// The code ranges of every game-clock loop: a loop whose head, from its label to its first `WaitFrames`, calls
/// `MsgSetValue` at least once and no other native (it draws the clock, then waits).
#[must_use]
pub fn clock_loops(script: &Script) -> Vec<Range<u32>> {
    loops_where(script, |body| {
        let mut digits = false;
        for n in body.iter().filter_map(native_of) {
            match n {
                WAIT_FRAMES => return digits,
                MSG_SET_VALUE => digits = true,
                _ => return false,
            }
        }
        false
    })
}

/// The code ranges of every challenge loop: a loop that waits ([`WAIT_FRAMES`]), reads the player
/// ([`PLAYER_READS`]) and can start a battle ([`BATTLE_START`]), and never parks ([`WAIT_FOREVER`]; an outer loop
/// that parks once its round is over would hold x1 for good).
#[must_use]
pub fn challenge_loops(script: &Script) -> Vec<Range<u32>> {
    loops_where(script, |body| {
        let (mut wait, mut reads, mut battle) = (false, false, false);
        for n in body.iter().filter_map(native_of) {
            match n {
                WAIT_FOREVER => return false,
                WAIT_FRAMES => wait = true,
                BATTLE_START => battle = true,
                n if PLAYER_READS.contains(&n) => reads = true,
                _ => {}
            }
        }
        wait && reads && battle
    })
}

/// The code ranges of every entry that walks a guard: in a character worker whose touch entry starts a battle, each
/// other entry that calls `MoveStart` (from the entry's start to the next entry's).
#[must_use]
pub fn patrol_ranges(script: &Script) -> Vec<Range<u32>> {
    let mut out = Vec::new();
    for w in script.workers() {
        if w.kind != CHARACTER_WORKER || w.entries.len() <= TOUCH_ENTRY {
            continue;
        }
        let Ok(code) = script.decode(w.range.clone()) else {
            continue;
        };
        let calls = |r: &Range<u32>, native: u16| {
            code.iter().any(|i| r.contains(&i.offset) && native_of(i) == Some(native))
        };
        let touch = entry_range(w, w.entries[TOUCH_ENTRY]);
        if !calls(&touch, BATTLE_START) {
            continue;
        }
        for (k, &e) in w.entries.iter().enumerate() {
            let r = entry_range(w, e);
            if k == TOUCH_ENTRY || r == touch || r.is_empty() || out.contains(&r) {
                continue;
            }
            if calls(&r, MOVE_START) {
                out.push(r);
            }
        }
    }
    out
}

/// The code range of each of a worker's entries: from its start to the next entry's (entries share an offset when
/// they are empty), within the worker.
fn entry_range(w: &ffx_script::Worker, start: u32) -> Range<u32> {
    let end = w.entries.iter().copied().filter(|&e| e > start).min().unwrap_or(w.range.end).min(w.range.end);
    start..end
}

/// The value a `pushimm` pushes.
fn imm(ins: &ffx_script::Instr) -> Option<i16> {
    if ins.opcode != by_name("pushimm")? {
        return None;
    }
    #[allow(clippy::cast_possible_wrap)] // the operand is a signed 16-bit immediate
    let v = ins.operand? as i16;
    Some(v)
}

/// `r` without the parts in `holes`.
fn subtract(r: Range<u32>, holes: &[Range<u32>]) -> Vec<Range<u32>> {
    let mut cut: Vec<&Range<u32>> = holes.iter().filter(|h| h.start < r.end && h.end > r.start).collect();
    cut.sort_by_key(|h| h.start);
    let mut out = Vec::new();
    let mut at = r.start;
    for h in cut {
        if h.start > at {
            out.push(at..h.start);
        }
        at = at.max(h.end);
    }
    if at < r.end {
        out.push(at..r.end);
    }
    out
}

/// The code ranges of every conveyor ride: in a worker's entry that arms a junction (`WorkerTriggerSetActive(T, 1)`,
/// T another worker), from that call to the entry's end, without its idle loops (loops whose only native is
/// [`WAIT_FRAMES`]: the wait at a station, with the player in control). A junction is a worker whose touch entry (e5)
/// reads the held pad ([`HELD_PAD`]) and stops another worker's moves (`WorkerStopMoveAll(N)`, N another worker).
#[must_use]
pub fn conveyor_rides(script: &Script) -> Vec<Range<u32>> {
    let workers = script.workers();
    let codes: Vec<Option<Vec<ffx_script::Instr>>> =
        workers.iter().map(|w| script.decode(w.range.clone()).ok()).collect();
    let other = |of: usize, t: i16| usize::try_from(t).ok().filter(|&t| t < workers.len() && t != of);
    let junction: Vec<bool> = workers
        .iter()
        .zip(&codes)
        .enumerate()
        .map(|(k, (w, code))| {
            let (Some(code), Some(&start)) = (code, w.entries.get(TOUCH_ENTRY)) else { return false };
            let touch = entry_range(w, start);
            let body: Vec<&ffx_script::Instr> = code.iter().filter(|i| touch.contains(&i.offset)).collect();
            let held = body.iter().any(|i| native_of(i).is_some_and(|n| HELD_PAD.contains(&n)));
            let stops = body.windows(2).any(|p| {
                native_of(p[1]) == Some(STOP_MOVE_ALL) && imm(p[0]).and_then(|t| other(k, t)).is_some()
            });
            held && stops
        })
        .collect();
    if !junction.contains(&true) {
        return Vec::new();
    }
    let idle = loops_where(script, |body| {
        let mut natives = body.iter().filter_map(native_of).peekable();
        natives.peek().is_some() && natives.all(|n| n == WAIT_FRAMES)
    });
    let mut out: Vec<Range<u32>> = Vec::new();
    for (k, (w, code)) in workers.iter().zip(&codes).enumerate() {
        let Some(code) = code else { continue };
        for &e in &w.entries {
            let r = entry_range(w, e);
            let body: Vec<&ffx_script::Instr> = code.iter().filter(|i| r.contains(&i.offset)).collect();
            let arm = body.windows(3).find(|p| {
                native_of(p[2]) == Some(TRIGGER_SET_ACTIVE)
                    && imm(p[1]) == Some(1)
                    && imm(p[0]).and_then(|t| other(k, t)).is_some_and(|t| junction[t])
            });
            let Some(p) = arm else { continue };
            for piece in subtract(p[2].offset..r.end, &idle) {
                if !out.contains(&piece) {
                    out.push(piece);
                }
            }
        }
    }
    out
}

/// A worker inside one of `loops` (its PC as a code offset).
#[must_use]
pub fn inside(loops: &[Range<u32>], pc_offset: u32) -> bool {
    loops.iter().any(|r| r.contains(&pc_offset))
}

/// The newest update's [`reason`] (low byte) and, for [`RAW_PAD`], [`CLOCK`], [`CHALLENGE`], [`PATROL`] and
/// [`CONVEYOR`], the controller (bits 8..15) and worker (bits 16..31) found in the loop.
static STATE: AtomicU32 = AtomicU32::new(0);

/// The newest update's mini-game: [`reason`] in the low byte; see [`STATE`].
#[must_use]
pub fn state() -> u32 {
    STATE.load(Ordering::Acquire)
}

/// One script block's loops, parsed once.
#[derive(Default)]
struct BlockLoops {
    raw_pad: Box<[Range<u32>]>,
    clock: Box<[Range<u32>]>,
    challenge: Box<[Range<u32>]>,
    patrol: Box<[Range<u32>]>,
    conveyor: Box<[Range<u32>]>,
}

#[derive(Default)]
struct Watch {
    /// Each script block's marker loops by (address, length), parsed once.
    loops: HashMap<(u32, u32), Arc<BlockLoops>>,
    workers: Vec<LiveWorker>,
    last: u32,
    /// Diagnostics (`FFXU_MINIGAME_PROFILE=b163|b170|b177`): only the markers of that lane and before, for a cost's
    /// before/after; [`LANE_NOW`] otherwise.
    upto: u16,
}

/// The newest markers ([`Watch::upto`]): 178 is lane B177's second part (the conveyor, after its reasons 7 and 8).
const LANE_NOW: u16 = 178;

/// The block a worker runs and its length, as `atel_view` measures it.
fn worker_block(mem: &ArenaMem, arena: &Arena, address: u32) -> Option<(u32, u32)> {
    if !arena.is_mapped(address, 8) {
        return None;
    }
    let blk: u32 = mem.read(address + worker::BLOCK);
    if blk == 0 || !arena.is_mapped(blk, 0x38) {
        return None;
    }
    let code_len: u32 = mem.read(blk);
    let hdr_len: u32 = mem.read(blk + 0x10);
    let code_off: u32 = mem.read(blk + block::CODE);
    Some((blk, hdr_len.max(code_off.saturating_add(code_len))))
}

/// `g_EventName`: the running event's name (`bl/bltz0000`).
const EVENT_NAME: u32 = 0x023c_bc60;

/// Whether `name` (`g_EventName`, NUL-terminated ASCII) is a blitzball match or tutorial drill event
/// (`bltz0000`, `bltz0002`, `bltz0005`, `bltz0006`; excludes `bltz0200` team menus and `bltz0201` result screens).
fn is_blitz_match_event(name: &[u8]) -> bool {
    if crate::blitz::Layout::of_event(name).is_some() {
        return true;
    }
    let end = name.iter().position(|&b| b == 0).unwrap_or(name.len());
    let base = name[..end].rsplit(|&b| b == b'/').next().unwrap_or(&name[..end]);
    base == b"bltz0006"
}

/// Whether `name` (`g_EventName`) is a Thunder Plains event whose raw-pad loop is the lightning dodge
/// (`ka/kami0000`, the south plains; `ka/kami0300`, the north): the Jecht Shot's `sw/swin0000` and `sw/swin0200`
/// poll the pad the same way (lane B248).
fn is_lightning_event(name: &[u8]) -> bool {
    let end = name.iter().position(|&b| b == 0).unwrap_or(name.len());
    let base = name[..end].rsplit(|&b| b == b'/').next().unwrap_or(&name[..end]);
    base == b"kami0000" || base == b"kami0300"
}

/// Whether the lightning dodge's event runs: `g_EventName` names one of the two plains' events.
fn lightning_event<S: crate::battle::Source>(src: &S) -> bool {
    let mut name = [0u8; 32];
    src.read(EVENT_NAME, &mut name) && is_lightning_event(&name)
}

/// Whether the game's blitzball flag is set (a `bltz*` event is loaded).
fn blitz_loaded<S: crate::battle::Source>(src: &S) -> bool {
    let mut flag = [0u8; 1];
    src.read(crate::blitz::BLTZ_FLAG, &mut flag) && flag[0] != 0
}

/// Whether a blitzball match's event runs: the game's `bltz` flag and a match/drill event's name.
fn blitz_event<S: crate::battle::Source>(src: &S) -> bool {
    if !blitz_loaded(src) {
        return false;
    }
    let mut name = [0u8; 32];
    src.read(EVENT_NAME, &mut name) && is_blitz_match_event(&name)
}

/// Whether `Script_Run` (`0x008641e0`) runs a worker on this update: its run flag (`+0x34` bit 1) is set, a battle
/// does not suspend it (`+0x34` bit 2 / `+0x36` `0x40`), and its controller is not paused (`ctrl::MODE`).
#[must_use]
fn worker_runs(flags: u16, flags2: u16, ctrl_mode: u8, in_battle: bool) -> bool {
    if flags & 2 == 0 {
        return false;
    }
    if in_battle && flags & 4 == 0 && flags2 & 0x40 == 0 {
        return false;
    }
    match ctrl_mode & 3 {
        1 => false,
        2 => flags2 & 0x8000 != 0,
        _ => true,
    }
}

/// Whether `Script_Run` runs worker `address` on controller `controller` during this update.
fn is_worker_running(mem: &ArenaMem, arena: &Arena, controller: u32, address: u32, in_battle: bool) -> bool {
    if !arena.is_mapped(address, (worker::FLAGS2 + 2) as usize) {
        return false;
    }
    let c = bridge::atel_get_ctrl_work(mem, controller);
    if !arena.is_mapped(c, (ctrl::MODE + 1) as usize) {
        return false;
    }
    let flags: u16 = mem.read(address + worker::FLAGS);
    let flags2: u16 = mem.read(address + worker::FLAGS2);
    let mode: u8 = mem.read(c + ctrl::MODE);
    worker_runs(flags, flags2, mode, in_battle)
}

/// The first running worker inside each marker's loops: (controller, index).
#[derive(Debug, Default, Clone, Copy)]
struct Found {
    raw: Option<(u32, u16)>,
    clock: Option<(u32, u16)>,
    challenge: Option<(u32, u16)>,
    patrol: Option<(u32, u16)>,
    conveyor: Option<(u32, u16)>,
}

impl Watch {
    fn scan(&mut self, arena: &Arc<Arena>, in_battle: bool) -> Found {
        self.workers.clear();
        read_workers_arena(arena, &mut self.workers);
        let mem = ArenaMem {
            arena: Arc::clone(arena),
        };
        let mut f = Found::default();
        for w in &self.workers {
            let Some(off) = w.pc_offset else { continue };
            if !is_worker_running(&mem, arena, w.controller, w.address, in_battle) {
                continue;
            }
            let Some(key) = worker_block(&mem, arena, w.address) else {
                continue;
            };
            if !self.loops.contains_key(&key) {
                if self.loops.len() >= 32 {
                    self.loops.clear();
                }
                let found = crate::atel_view::parse_script_from_arena(arena, key.0, key.1)
                    .map(|s| BlockLoops {
                        raw_pad: raw_pad_loops(&s).into(),
                        clock: clock_loops(&s).into(),
                        challenge: challenge_loops(&s).into(),
                        patrol: patrol_ranges(&s).into(),
                        conveyor: conveyor_rides(&s).into(),
                    })
                    .unwrap_or_default();
                self.loops.insert(key, Arc::new(found));
            }
            let Some(l) = self.loops.get(&key) else { continue };
            let at = Some((w.controller, w.index));
            if inside(&l.raw_pad, off) {
                f.raw = at;
                break;
            }
            if self.upto >= 170 && f.clock.is_none() && inside(&l.clock, off) {
                f.clock = at;
            }
            if self.upto >= 177 && f.challenge.is_none() && inside(&l.challenge, off) {
                f.challenge = at;
            }
            if self.upto >= 177 && f.patrol.is_none() && inside(&l.patrol, off) {
                f.patrol = at;
            }
            if self.upto >= 178 && f.conveyor.is_none() && inside(&l.conveyor, off) {
                f.conveyor = at;
            }
        }
        f
    }

    fn step(&mut self, arena: &Arc<Arena>) -> u32 {
        let mem = ArenaMem {
            arena: Arc::clone(arena),
        };
        let in_battle = ffx_battle::state::bridge::STATUS.get(&mem) == 1;
        let f = self.scan(arena, in_battle);
        let handle = ffx_system::instance::bridge::MAGIC_HANDLE.get(&mem);
        let inputs = Inputs {
            map: mem.read(CURRENT_MAP_NO),
            in_battle,
            story: ffx_battle::save::bridge::SCENARIO.get(&mem),
            excluded_maps: ffx_pcui::spdctrl::bridge::EXCLUDED_MAPS.get(&mem),
            magic: (handle != u32::MAX).then(|| ffx_system::instance::bridge::MAGIC_ID.get(&mem)),
            battle_window_open: ffx_system::btl::bridge::BTL_WINDOW_OPEN.get(&mem) != 0,
            window_control: ffx_system::btl::bridge::WINDOW_CONTROL.get(&mem),
            overdrive: crate::overdrive::window().kind,
            raw_pad: f.raw.is_some(),
            clock: f.clock.is_some(),
            blitz: BLITZ_HOLDS && self.upto >= 170 && blitz_event(arena),
            blitz_loaded: blitz_loaded(arena),
            challenge: f.challenge.is_some(),
            patrol: f.patrol.is_some(),
            conveyor: f.conveyor.is_some(),
        };
        let r = reason(&inputs);
        let r = if r == RAW_PAD && lightning_event(arena) { LIGHTNING } else { r };
        let at = match r {
            RAW_PAD | LIGHTNING => f.raw,
            CLOCK => f.clock,
            CHALLENGE => f.challenge,
            PATROL => f.patrol,
            CONVEYOR => f.conveyor,
            _ => None,
        };
        let (ctrl, index) = at.unwrap_or((0, 0));
        u32::from(r) | (ctrl & 0xff) << 8 | u32::from(index) << 16
    }
}

/// Registers the observer that reads each update's mini-game, after [`crate::overdrive::observe`].
///
/// Diagnostics: `FFXU_MINIGAME_PROFILE` (Unity's `--minigame-profile[=b163]`) logs the observer's mean and p99 time
/// per update every 600 updates; `b163` keeps only B163's markers (the "before" of lane B170's cost), `b170` only
/// B163's and B170's (the "before" of lane B177's), `b177` all but the conveyor (the "before" of its cost).
pub fn observe(shared: &Arc<Shared>) {
    STATE.store(0, Ordering::Release);
    let weak = Arc::downgrade(shared.arena());
    let profile = std::env::var("FFXU_MINIGAME_PROFILE").ok();
    let watch = Mutex::new(Watch {
        upto: match profile.as_deref() {
            Some("b163") => 163,
            Some("b170") => 170,
            Some("b177") => 177,
            _ => LANE_NOW,
        },
        ..Watch::default()
    });
    let times = Mutex::new(Vec::<u32>::with_capacity(if profile.is_some() { 600 } else { 0 }));
    shared.observers.add(Arc::new(move |_| {
        let Some(arena) = weak.upgrade() else { return };
        let start = profile.as_ref().map(|_| std::time::Instant::now());
        let mut w = watch.lock().unwrap_or_else(PoisonError::into_inner);
        let s = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| w.step(&arena))).unwrap_or(0);
        if let (Some(start), Ok(mut t)) = (start, times.lock()) {
            t.push(u32::try_from(start.elapsed().as_nanos()).unwrap_or(u32::MAX));
            if t.len() == 600 {
                let mean = t.iter().map(|&x| u64::from(x)).sum::<u64>() / 600;
                t.sort_unstable();
                ffx_host::log::note(&format!(
                    "ffxu minigame profile (b{}): updates 600 mean_ns {mean} p50_ns {} p99_ns {} max_ns {}",
                    w.upto,
                    t[300],
                    t[594],
                    t[599]
                ));
                t.clear();
            }
        }
        if s != w.last {
            let map: u32 = ArenaMem {
                arena: Arc::clone(&arena),
            }
            .read(CURRENT_MAP_NO);
            ffx_host::log::note(&format!(
                "ffxu minigame: reason {} (ctrl {} worker {}) map {map}",
                s & 0xff,
                (s >> 8) & 0xff,
                s >> 16
            ));
            w.last = s;
        }
        STATE.store(s, Ordering::Release);
    }));
}

#[cfg(test)]
mod tests {
    use super::*;

    /// A script block with one worker whose entries and labels are given code offsets into `code`.
    fn block(code: &[u8], entries: &[u32], labels: &[u32]) -> Vec<u8> {
        block_of(4, code, entries, labels)
    }

    /// [`block`] with the worker's kind (1: a character).
    fn block_of(kind: u16, code: &[u8], entries: &[u32], labels: &[u32]) -> Vec<u8> {
        let header = 0x40u32;
        let entries_at = header + 0x34;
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
        put(&mut b, h, &kind.to_le_bytes());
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

    /// A script block with several workers sharing `code`: each worker's kind, entries and labels (code offsets).
    fn block_many(code: &[u8], workers: &[(u16, Vec<u32>, Vec<u32>)]) -> Vec<u8> {
        let n = workers.len() as u32;
        let headers_at = (0x38 + 4 * n + 0xf) & !0xf;
        let mut tables_at = headers_at + 0x34 * n;
        let mut layout = Vec::new();
        for (_, entries, labels) in workers {
            let e_at = tables_at;
            let l_at = e_at + 4 * entries.len() as u32;
            tables_at = l_at + 4 * labels.len() as u32;
            layout.push((e_at, l_at));
        }
        let code_at = (tables_at + 0xf) & !0xf;
        let len = code_at as usize + code.len();
        let mut b = vec![0u8; len];
        let put = |b: &mut Vec<u8>, at: usize, v: &[u8]| b[at..at + v.len()].copy_from_slice(v);
        put(&mut b, 0x00, &(code.len() as u32).to_le_bytes());
        put(&mut b, 0x10, &(len as u32).to_le_bytes());
        put(&mut b, 0x30, &code_at.to_le_bytes());
        put(&mut b, 0x34, &(n as u16).to_le_bytes());
        for (k, ((kind, entries, labels), (e_at, l_at))) in workers.iter().zip(&layout).enumerate() {
            let h = headers_at + 0x34 * k as u32;
            put(&mut b, 0x38 + 4 * k, &h.to_le_bytes());
            let h = h as usize;
            put(&mut b, h, &kind.to_le_bytes());
            put(&mut b, h + 0x08, &(entries.len() as u16).to_le_bytes());
            put(&mut b, h + 0x0a, &(labels.len() as u16).to_le_bytes());
            put(&mut b, h + 0x20, &e_at.to_le_bytes());
            put(&mut b, h + 0x24, &l_at.to_le_bytes());
            for (i, e) in entries.iter().enumerate() {
                put(&mut b, *e_at as usize + 4 * i, &e.to_le_bytes());
            }
            for (i, l) in labels.iter().enumerate() {
                put(&mut b, *l_at as usize + 4 * i, &l.to_le_bytes());
            }
        }
        put(&mut b, code_at as usize, code);
        b
    }

    #[derive(Default)]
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

    /// The Jecht Shot's shape: e0 ends; e1 waits, then loops polling the raw pad once a frame, then parks.
    fn jecht_shape(native: u16) -> (Vec<u8>, Range<u32>, u32, u32) {
        let mut a = Asm::default();
        a.op("end", None);
        let e1 = a.at();
        a.op("pushimm", Some(20)).op("func_facc", Some(0x0000));
        let l0 = a.at();
        a.op("pushimm", Some(5)).op("func", Some(native)).op("popa_jz", Some(1));
        a.op("pushimm", Some(1)).op("popv", Some(0));
        let l1 = a.at();
        a.op("pushimm", Some(1)).op("func_facc", Some(0x0000));
        let wait_pc = a.at();
        a.op("jmp", Some(0));
        let end = a.at();
        a.op("func_facc", Some(0x005f)).op("end", None);
        let after = a.at() - 1;
        (block(&a.0, &[0, e1], &[l0, l1]), l0..end, wait_pc, after)
    }

    #[test]
    fn a_loop_that_polls_the_raw_pad_is_found_and_only_its_body() {
        for native in RAW_PAD_NATIVES {
            let (bytes, body, wait_pc, after) = jecht_shape(native);
            let s = Script::parse(bytes).expect("script");
            let loops = raw_pad_loops(&s);
            assert_eq!(loops, vec![body.clone()], "native {native:#06x}");
            assert!(inside(&loops, wait_pc), "a worker waiting a frame in the loop is in the mini-game");
            assert!(inside(&loops, body.start));
            assert!(!inside(&loops, body.end), "after the loop it is over");
            assert!(!inside(&loops, after), "parked after the loop (WaitForever) is not");
            assert!(!inside(&loops, 0));
        }
    }

    #[test]
    fn a_loop_on_the_ordinary_pad_or_a_forward_branch_is_not_a_mini_game() {
        // PadIsPressed (0x004d) is how ~85 events read a confirm: not the marker
        let (bytes, ..) = jecht_shape(0x004d);
        assert!(raw_pad_loops(&Script::parse(bytes).unwrap()).is_empty());
        // a raw-pad poll with only a forward branch (no loop)
        let mut a = Asm::default();
        a.op("pushimm", Some(5)).op("func", Some(0x0051)).op("popa_jz", Some(0));
        a.op("pushimm", Some(1)).op("popv", Some(0));
        let l0 = a.at();
        a.op("end", None);
        let s = Script::parse(block(&a.0, &[0], &[l0])).unwrap();
        assert!(raw_pad_loops(&s).is_empty());
    }

    /// Every event script of the game: only the Jecht Shot's and the Thunder Plains' have a raw-pad loop (the census
    /// the rule rests on; butterflies, chocobos, Remiem and the cactuars use none).
    #[test]
    fn only_the_jecht_shot_and_the_thunder_plains_poll_the_raw_pad_in_a_loop() {
        let test = "minigame::only_the_jecht_shot_and_the_thunder_plains_poll_the_raw_pad_in_a_loop";
        let Some(game_dir) = crate::test_support::game_dir(test) else { return };
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");
        let table = importer.map_table();
        let mut found: Vec<String> = Vec::new();
        let mut events = 0;
        for e in table.levels.iter().flat_map(|l| l.events.iter()) {
            let Ok(raw) = importer.read(&e.script) else { continue };
            let Ok(c) = ffx_script::Container::parse(raw) else { continue };
            events += 1;
            if !raw_pad_loops(&c.script).is_empty() {
                found.push(e.name.to_ascii_lowercase());
            }
        }
        found.sort();
        found.dedup();
        assert!(events > 300, "read {events} event scripts");
        assert_eq!(found, ["kami0000", "kami0300", "swin0000", "swin0200"]);
    }

    /// The cactuar hunt's clock (bika00 w30 e8): sets three digits, waits 3 frames, counts down, loops.
    fn clock_shape(head_native: Option<u16>) -> (Vec<u8>, Range<u32>, u32) {
        let mut a = Asm::default();
        a.op("end", None);
        let e1 = a.at();
        a.op("pushimm", Some(2)).op("func_facc", Some(0x006a));
        let l0 = a.at();
        if let Some(n) = head_native {
            a.op("pushimm", Some(2)).op("func_facc", Some(n));
        }
        for slot in 0..3 {
            a.op("pushimm", Some(2)).op("pushimm", Some(slot)).op("pushimm", Some(44)).op("pushv", Some(slot));
            a.op("func_facc", Some(MSG_SET_VALUE));
        }
        a.op("pushimm", Some(3)).op("func_facc", Some(WAIT_FRAMES));
        let wait_pc = a.at();
        a.op("pushv", Some(0)).op("pushimm", Some(1)).op("sub", None).op("popv", Some(0));
        a.op("pushv", Some(0)).op("popa_jz", Some(1));
        a.op("jmp", Some(0));
        let end = a.at();
        let l1 = a.at();
        a.op("pushimm", Some(2)).op("func_facc", Some(0x006b)).op("end", None);
        (block(&a.0, &[0, e1], &[l0, l1]), l0..end, wait_pc)
    }

    #[test]
    fn a_loop_that_draws_a_clock_and_waits_is_a_game_clock() {
        let (bytes, body, wait_pc) = clock_shape(None);
        let s = Script::parse(bytes).expect("script");
        // B163's marker misses it: the cactuar, butterfly and chocobo games never poll the raw pad
        assert!(raw_pad_loops(&s).is_empty());
        let loops = clock_loops(&s);
        assert_eq!(loops, vec![body.clone()]);
        assert!(inside(&loops, wait_pc), "a worker waiting out the clock's 3 frames is in the game");
        assert!(!inside(&loops, body.end), "the window's close after the loop is not");
        assert!(!inside(&loops, 0));
    }

    #[test]
    fn a_loop_that_does_more_than_draw_digits_before_it_waits_is_not_a_clock() {
        // MsgOpen, a pad read or a motion call ahead of the wait: an ordinary script loop
        for other in [0x006a, 0x004d, 0x005f] {
            let (bytes, ..) = clock_shape(Some(other));
            assert!(clock_loops(&Script::parse(bytes).unwrap()).is_empty(), "native {other:#06x}");
        }
        // a loop that only waits draws nothing
        let mut a = Asm::default();
        let l0 = a.at();
        a.op("pushimm", Some(1)).op("func_facc", Some(WAIT_FRAMES)).op("jmp", Some(0));
        assert!(clock_loops(&Script::parse(block(&a.0, &[0], &[l0])).unwrap()).is_empty());
        // digits drawn only after the wait (a counter shown once a tick, head is just the wait)
        let mut a = Asm::default();
        let l0 = a.at();
        a.op("pushimm", Some(1)).op("func_facc", Some(WAIT_FRAMES));
        a.op("pushimm", Some(2)).op("pushimm", Some(0)).op("pushimm", Some(44)).op("pushimm", Some(0));
        a.op("func_facc", Some(MSG_SET_VALUE)).op("jmp", Some(0));
        assert!(clock_loops(&Script::parse(block(&a.0, &[0], &[l0])).unwrap()).is_empty());
    }

    /// Every event script of the game: the clock loop is in exactly these ten workers (the census the rule rests on).
    #[test]
    fn only_the_timed_field_games_run_a_clock_loop() {
        let test = "minigame::only_the_timed_field_games_run_a_clock_loop";
        let Some(game_dir) = crate::test_support::game_dir(test) else { return };
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");
        let table = importer.map_table();
        let mut found: Vec<String> = Vec::new();
        let mut events = 0;
        for e in table.levels.iter().flat_map(|l| l.events.iter()) {
            let Ok(raw) = importer.read(&e.script) else { continue };
            let Ok(c) = ffx_script::Container::parse(raw) else { continue };
            events += 1;
            let loops = clock_loops(&c.script);
            for (k, w) in c.script.workers().iter().enumerate() {
                if loops.iter().any(|r| w.range.contains(&r.start)) {
                    found.push(format!("{} w{k}", e.name.to_ascii_lowercase()));
                }
            }
        }
        found.sort();
        found.dedup();
        assert!(events > 300, "read {events} event scripts");
        assert_eq!(
            found,
            [
                "bika0000 w30", "bika0100 w35", "bika0200 w45", "bika0300 w48", "hiku1500 w34", "lmyt0000 w35",
                "mcfr0100 w37", "mcfr0200 w26", "nagi0000 w82", "ssbt0300 w30",
            ]
        );
    }

    #[derive(Default)]
    struct Mem(HashMap<u32, u8>);
    impl crate::battle::Source for Mem {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            for (i, b) in out.iter_mut().enumerate() {
                *b = self.0.get(&(addr + i as u32)).copied().unwrap_or(0);
            }
            true
        }
    }
    fn event(flag: u8, name: &[u8]) -> Mem {
        let mut m = Mem::default();
        m.0.insert(crate::blitz::BLTZ_FLAG, flag);
        for (i, &b) in name.iter().enumerate() {
            m.0.insert(EVENT_NAME + i as u32, b);
        }
        m
    }

    #[test]
    fn a_blitzball_match_is_its_event_not_the_bltz_flag_alone() {
        assert!(blitz_event(&event(1, b"bl/bltz0000")), "real matches (map 62)");
        assert!(blitz_event(&event(1, b"bl/bltz0002")), "unused match copy (map 352)");
        assert!(blitz_event(&event(1, b"bl/bltz0005")), "the tutorial (map 355)");
        assert!(blitz_event(&event(1, b"bl/bltz0006")), "the tutorial drills (map 356, outside booster table)");
        assert!(!blitz_event(&event(0, b"bl/bltz0006")), "flag down: the event is unloading");
        assert!(!blitz_event(&event(1, b"bl/bltz0200")), "the team menus are not a match");
        assert!(!blitz_event(&event(1, b"bl/bltz0201")), "the result screens are not a match");
        // the game sets the flag for a few other events too (maps 0x17, 0x5d, 0x123)
        assert!(!blitz_event(&event(1, b"kino/kino0400")));
        assert!(!blitz_event(&event(1, b"genk/genk1000")));
    }

    #[test]
    fn the_lightning_dodge_is_its_own_reason_only_in_the_plains() {
        assert!(lightning_event(&event(0, b"ka/kami0000")), "the south plains");
        assert!(lightning_event(&event(0, b"ka/kami0300")), "the north plains");
        // the Jecht Shot polls the pad in a loop the same way: it stays a raw-pad loop
        assert!(!lightning_event(&event(0, b"sw/swin0000")));
        assert!(!lightning_event(&event(0, b"sw/swin0200")));
        // the agency and the other rooms of the plains have no dodge loop
        assert!(!lightning_event(&event(0, b"ka/kami0100")));
        assert!(!lightning_event(&event(0, b"")));
        assert!(!lightning_event(&Mem::default()));
        assert_eq!(LIGHTNING, 10);
    }

    fn base() -> Inputs {
        Inputs {
            map: 94,
            excluded_maps: [62, 355, 385],
            ..Inputs::default()
        }
    }

    #[test]
    fn the_rule_follows_the_games_markers() {
        assert_eq!(reason(&base()), NONE, "swin02 outside the Jecht Shot");
        assert_eq!(reason(&Inputs { raw_pad: true, ..base() }), RAW_PAD);
        assert_eq!(reason(&Inputs { overdrive: crate::overdrive::BUSHIDO, in_battle: true, ..base() }), OVERDRIVE);
        // the booster's maps, read from the exe's table, not a list of ours
        assert_eq!(reason(&Inputs { map: 62, ..base() }), BOOSTER_MAP, "the blitzball pool");
        assert_eq!(reason(&Inputs { map: 385, ..base() }), BOOSTER_MAP, "the chase of Sin");
        assert_eq!(reason(&Inputs { map: 62, excluded_maps: [0; 3], ..base() }), NONE, "the table decides");
        // Home's corridor only outside battle during its escape
        let home = Inputs { map: 0x118, story: 0x71e, ..base() };
        assert_eq!(reason(&home), BOOSTER_MAP);
        assert_eq!(reason(&Inputs { story: 0x722, ..home }), NONE);
        assert_eq!(reason(&Inputs { in_battle: true, ..home }), NONE);
        // timed battle magic, only while the battle window does not hand the player control
        let magic = Inputs { in_battle: true, magic: Some(0x186), ..base() };
        assert_eq!(reason(&magic), BOOSTER_MAGIC);
        assert_eq!(reason(&Inputs { battle_window_open: true, window_control: 1, ..magic }), NONE);
        assert_eq!(reason(&Inputs { in_battle: false, ..magic }), NONE);
        assert_eq!(reason(&Inputs { magic: Some(0x100), ..magic }), NONE);
    }

    #[test]
    fn game_clocks_and_blitzball_matches_are_mini_games() {
        // lane B190: blitzball runs at the player's speed (matches in map 62, the tutorial in 355, its drills in 356)
        let drill = Inputs { map: 356, blitz_loaded: true, ..base() };
        assert_eq!(reason(&drill), NONE, "the drills");
        assert_eq!(reason(&Inputs { blitz: true, ..drill }), NONE, "the marker is kept but off");
        let pool = Inputs { map: 62, blitz_loaded: true, ..base() };
        assert_eq!(reason(&pool), NONE, "a match: the booster's table no longer holds x1 here");
        assert_eq!(reason(&Inputs { map: 355, ..pool }), NONE, "the tutorial's first room");
        // the booster's other maps keep x1 (the flag is set only while a bltz* event is loaded, never there)
        assert_eq!(reason(&Inputs { map: 385, ..base() }), BOOSTER_MAP, "the chase of Sin");
        assert_eq!(reason(&Inputs { map: 0x118, story: 0x71e, ..base() }), BOOSTER_MAP, "Home's escape");
        // a timed game in the pool still holds (none exists; the older reasons keep their order)
        assert_eq!(reason(&Inputs { raw_pad: true, ..pool }), RAW_PAD);
        // the Calm Lands (map 0xdf) with the trainer's clock running
        let calm = Inputs { map: 0xdf, ..base() };
        assert_eq!(reason(&calm), NONE, "walking the Calm Lands");
        assert_eq!(reason(&Inputs { clock: true, ..calm }), CLOCK);
        // the older reasons come first
        assert_eq!(reason(&Inputs { clock: true, raw_pad: true, ..calm }), RAW_PAD);
        assert_eq!(reason(&Inputs { clock: true, blitz: true, ..calm }), CLOCK);
    }

    #[test]
    fn blitzball_runs_at_the_players_speed() {
        // the owner's report (2026-12-10): map 62, event bl/bltz0000, x2; the log said "x1 for a booster map"
        assert_eq!(reason(&Inputs { map: 62, blitz: true, blitz_loaded: true, ..base() }), NONE);
        // the flag is the game's own, read from memory: set means a bltz* event is loaded
        assert!(blitz_loaded(&event(1, b"bl/bltz0000")));
        assert!(!blitz_loaded(&event(0, b"bl/bltz0000")));
        // without the flag, map 62 is still the booster's map (no blitzball event loaded)
        assert_eq!(reason(&Inputs { map: 62, ..base() }), BOOSTER_MAP);
    }

    /// The icicles' shape (sins0500 w7 e1): each frame, the player's distance; close enough starts a battle; wait a
    /// frame; loop. `extra` goes into the loop's body.
    fn challenge_shape(read: u16, battle: bool, extra: Option<u16>) -> (Vec<u8>, Range<u32>, u32) {
        let mut a = Asm::default();
        a.op("end", None);
        let e1 = a.at();
        a.op("pushimm", Some(30)).op("func_facc", Some(WAIT_FRAMES));
        let l0 = a.at();
        a.op("pushimm", Some(0)).op("func", Some(read)).op("pushimm", Some(10)).op("lt", None);
        a.op("popa_jz", Some(1));
        if battle {
            a.op("pushimm", Some(7)).op("pushimm", Some(0)).op("func_facc", Some(BATTLE_START));
        }
        let l1 = a.at();
        if let Some(n) = extra {
            a.op("func_facc", Some(n));
        }
        a.op("pushimm", Some(1)).op("func_facc", Some(WAIT_FRAMES));
        let wait_pc = a.at();
        a.op("jmp", Some(0));
        let end = a.at();
        a.op("func_facc", Some(WAIT_FOREVER)).op("end", None);
        (block(&a.0, &[0, e1], &[l0, l1]), l0..end, wait_pc)
    }

    #[test]
    fn a_loop_that_reads_the_player_and_can_start_a_battle_is_a_challenge() {
        for read in PLAYER_READS {
            let (bytes, body, wait_pc) = challenge_shape(read, true, None);
            let s = Script::parse(bytes).expect("script");
            // neither older marker sees it: no raw pad, no clock
            assert!(raw_pad_loops(&s).is_empty() && clock_loops(&s).is_empty());
            let loops = challenge_loops(&s);
            assert_eq!(loops, vec![body.clone()], "native {read:#06x}");
            assert!(inside(&loops, wait_pc), "waiting its frame inside the loop is the challenge");
            assert!(!inside(&loops, body.end), "parked after the loop is not");
            assert!(!inside(&loops, 0));
        }
    }

    #[test]
    fn a_loop_without_a_battle_a_player_read_or_a_wait_or_that_parks_is_not_a_challenge() {
        let none = |b: Vec<u8>| challenge_loops(&Script::parse(b).unwrap()).is_empty();
        // a push trigger (Bevelle's moving floor, the cloister pedestals): reads the stick, never fights
        assert!(none(challenge_shape(0x0121, false, None).0));
        // the confirm press is not a live read of the player
        assert!(none(challenge_shape(0x004d, true, None).0));
        // a loop that can park forever (an outer respawn loop that stops after its last round)
        assert!(none(challenge_shape(0x00a5, true, Some(WAIT_FOREVER)).0));
        // no wait in the loop
        let mut a = Asm::default();
        let l0 = a.at();
        a.op("pushimm", Some(0)).op("func", Some(0x004c)).op("popa_jz", Some(0));
        a.op("pushimm", Some(7)).op("pushimm", Some(0)).op("func_facc", Some(BATTLE_START)).op("jmp", Some(0));
        assert!(none(block(&a.0, &[0], &[l0])));
    }

    /// The temple guards' shape (mcyt0000 w11): e1 parks; e5 (touch) starts a battle; e6 sets up; e7 walks the route.
    fn patrol_shape(kind: u16, touch_battle: bool) -> (Vec<u8>, Range<u32>, u32, u32) {
        let mut a = Asm::default();
        a.op("end", None);
        let e1 = a.at();
        a.op("func_facc", Some(WAIT_FOREVER));
        let e1_pc = a.at() - 1;
        let e5 = a.at();
        a.op("pushimm", Some(3)).op("func_facc", Some(0x0035));
        if touch_battle {
            a.op("pushimm", Some(7)).op("pushimm", Some(0)).op("func_facc", Some(BATTLE_START));
        }
        a.op("end", None);
        let e6 = a.at();
        a.op("pushimm", Some(1)).op("func_facc", Some(0x5008)).op("end", None);
        let e7 = a.at();
        a.op("pushimm", Some(0)).op("pushimm", Some(0)).op("pushimm", Some(0)).op("func_facc", Some(MOVE_START));
        a.op("func_facc", Some(0x001a));
        let walk_pc = a.at();
        a.op("pushimm", Some(0)).op("pushimm", Some(0)).op("pushimm", Some(0)).op("func_facc", Some(MOVE_START));
        a.op("func_facc", Some(0x001a)).op("end", None);
        let end = a.at();
        let entries = [0, e1, e5, e5, e5, e5, e6, e7];
        (block_of(kind, &a.0, &entries, &[]), e7..end, walk_pc, e1_pc)
    }

    #[test]
    fn a_guard_that_fights_on_touch_is_a_patrol_only_while_it_walks() {
        let (bytes, walk, walk_pc, parked_pc) = patrol_shape(1, true);
        let s = Script::parse(bytes).expect("script");
        let ranges = patrol_ranges(&s);
        assert_eq!(ranges, vec![walk.clone()]);
        assert!(inside(&ranges, walk_pc), "walking its route");
        assert!(inside(&ranges, walk.start));
        assert!(!inside(&ranges, parked_pc), "parked on WaitForever before and after the escape");
        assert!(!inside(&ranges, 0));
        // no other marker sees the guard
        assert!(raw_pad_loops(&s).is_empty() && clock_loops(&s).is_empty() && challenge_loops(&s).is_empty());
    }

    #[test]
    fn a_walker_that_does_not_fight_on_touch_or_is_not_a_character_is_not_a_patrol() {
        // a townsperson who walks and talks on touch
        assert!(patrol_ranges(&Script::parse(patrol_shape(1, false).0).unwrap()).is_empty());
        // a non-character worker (kind 4; its e5 is not a touch entry)
        assert!(patrol_ranges(&Script::parse(patrol_shape(4, true).0).unwrap()).is_empty());
    }

    /// How the conveyor's shape differs in a test: the junction's touch read, whom it stops, what the director arms.
    #[derive(Clone, Copy)]
    struct Belt {
        /// The junction's touch entry read (`PadIsHeld`; `PadIsPressed` for the start trigger).
        read: u16,
        /// The worker the junction stops (`WorkerStopMoveAll`): 0 the player, 1 itself.
        stops: i16,
        /// `WorkerTriggerSetActive`'s second argument in the director (1 arms, 0 disarms).
        arm: i16,
    }

    const BELT: Belt = Belt { read: 0x004c, stops: 0, arm: 1 };

    /// The conveyor's shape (bvyt1100): w0 the player; w1 a junction trigger whose touch entry (e5) takes the held
    /// direction and stops the player's moves; w2 the director: e1 waits at the station for the start, arms the
    /// junction, moves the player a frame-counted segment, waits at a station, loops. Returns the block, the ride's
    /// code ranges, a PC in the moving segment, a PC in the station wait, a PC in the wait before the start.
    fn belt_shape(b: Belt) -> (Vec<u8>, Vec<Range<u32>>, u32, u32, u32) {
        let mut a = Asm::default();
        // w0: e0 ends
        let w0 = a.at();
        a.op("end", None);
        // w1: e0-e4 end, e5 the touch entry
        let w1 = a.at();
        a.op("end", None);
        let w1_e5 = a.at();
        a.op("pushimm", Some(5)).op("func", Some(b.read)).op("popa_jz", Some(0));
        a.op("pushimm", Some(1)).op("popv", Some(38));
        a.op("pushimm", Some(b.stops as u16)).op("func_facc", Some(STOP_MOVE_ALL));
        let w1_l0 = a.at();
        a.op("end", None);
        // w2: e0 ends; e1 the director
        let w2 = a.at();
        a.op("end", None);
        let w2_e1 = a.at();
        let l_start = a.at();
        a.op("pushv", Some(15)).op("pushimm", Some(0)).op("eq", None).op("popa_jz", Some(1));
        a.op("pushimm", Some(1)).op("func_facc", Some(WAIT_FRAMES));
        let start_pc = a.at();
        a.op("jmp", Some(0));
        let l_go = a.at();
        let arm_at = a.at() + 6;
        a.op("pushimm", Some(1)).op("pushimm", Some(b.arm as u16)).op("func_facc", Some(TRIGGER_SET_ACTIVE));
        let l_ride = a.at();
        a.op("pushimm", Some(0)).op("pushimm", Some(30)).op("func_facc", Some(0x001c));
        a.op("pushimm", Some(0)).op("pushimm", Some(0)).op("pushimm", Some(0)).op("func_facc", Some(MOVE_START));
        a.op("func_facc", Some(0x001a));
        let ride_pc = a.at() - 3;
        let l_station = a.at();
        a.op("pushv", Some(38)).op("pushimm", Some(1)).op("eq", None).op("popa_jz", Some(4));
        a.op("pushimm", Some(1)).op("func_facc", Some(WAIT_FRAMES));
        let station_pc = a.at();
        a.op("jmp", Some(3));
        let station_end = a.at();
        let l_out = a.at();
        a.op("jmp", Some(2));
        a.op("end", None);
        let end = a.at();
        let workers = [
            (1, vec![w0], vec![]),
            (3, vec![w1, w1, w1, w1, w1, w1_e5], vec![w1_l0]),
            (4, vec![w2, w2_e1], vec![l_start, l_go, l_ride, l_station, l_out]),
        ];
        let ride = vec![arm_at..l_station, station_end..end];
        (block_many(&a.0, &workers), ride, ride_pc, station_pc, start_pc)
    }

    #[test]
    fn a_director_that_arms_held_pad_junctions_is_a_conveyor_ride_but_not_at_its_stations() {
        let (bytes, ride, ride_pc, station_pc, start_pc) = belt_shape(BELT);
        let s = Script::parse(bytes).expect("script");
        let rides = conveyor_rides(&s);
        assert_eq!(rides, ride);
        assert!(inside(&rides, ride_pc), "waiting out a frame-counted segment is the ride");
        assert!(!inside(&rides, station_pc), "waiting at a station with the player in control is not");
        assert!(!inside(&rides, start_pc), "waiting for the start (or after a fall-off restart) is not");
        assert!(!inside(&rides, 0), "another worker or parked entry before the director is not");
        assert!(!inside(&rides, ride.last().unwrap().end), "after the director entry ends it is over");
        // no older marker sees the conveyor
        for m in [raw_pad_loops, clock_loops, challenge_loops, patrol_ranges] {
            assert!(m(&s).is_empty());
        }
    }

    #[test]
    fn a_trigger_that_stops_only_itself_takes_the_confirm_press_or_is_disarmed_is_not_a_conveyor() {
        let none = |b: Belt| conveyor_rides(&Script::parse(belt_shape(b).0).unwrap()).is_empty();
        // a push trigger that stops only its own moves (the cloister pedestals push themselves)
        assert!(none(Belt { stops: 1, ..BELT }));
        // the start trigger: a confirm press (PadIsPressed) is not a held direction
        assert!(none(Belt { read: 0x004d, ..BELT }));
        // the stick alone (PadGetBindFlag) is how the step-on hold reads; the junction takes the held pad
        assert!(none(Belt { read: 0x0121, ..BELT }));
        // a worker that only disarms a junction (a dialog around the step-on trigger) runs no ride
        assert!(none(Belt { arm: 0, ..BELT }));
    }

    #[test]
    fn short_and_odd_scripts_do_not_panic_in_any_marker() {
        let markers: [Marker; 5] = [raw_pad_loops, clock_loops, challenge_loops, patrol_ranges, conveyor_rides];
        assert!(Script::parse(block(&[], &[0], &[])).is_err());
        // single-instruction, two-instruction, and out-of-range label/worker operands
        let cases: Vec<Vec<u8>> = vec![
            block(&[by_name("end").unwrap()], &[0], &[]),
            {
                let mut a = Asm::default();
                a.op("pushimm", Some(0)).op("func_facc", Some(STOP_MOVE_ALL));
                block_of(3, &a.0, &[0, 0, 0, 0, 0, 0], &[])
            },
            {
                let mut a = Asm::default();
                a.op("pushimm", Some((-1i16) as u16))
                    .op("func_facc", Some(STOP_MOVE_ALL))
                    .op("pushimm", Some(999))
                    .op("pushimm", Some(1))
                    .op("func_facc", Some(TRIGGER_SET_ACTIVE))
                    .op("jmp", Some(99))
                    .op("end", None);
                block_of(1, &a.0, &[0, 0, 0, 0, 0, 0], &[])
            },
        ];
        for bytes in cases {
            let s = Script::parse(bytes).expect("script");
            for m in markers {
                assert!(m(&s).is_empty());
            }
        }
    }

    /// Real bvyt1100 bytecode check: w15 e1 (parked before stepping on), w15 e7's start/restart wait before the first
    /// junction arm, and every station/finish ControlEnable wait loop are outside the ride ranges, while the armed
    /// segments are inside.
    #[test]
    fn bevelle_conveyor_ride_excludes_start_stations_and_finish_park() {
        let test = "minigame::bevelle_conveyor_ride_excludes_start_stations_and_finish_park";
        let Some(game_dir) = crate::test_support::game_dir(test) else { return };
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");
        let table = importer.map_table();
        let ev = table
            .levels
            .iter()
            .flat_map(|l| l.events.iter())
            .find(|e| e.name.eq_ignore_ascii_case("bvyt1100"))
            .expect("bvyt1100 in map table");
        let c = ffx_script::Container::parse(importer.read(&ev.script).expect("read bvyt1100")).expect("parse");
        let rides = conveyor_rides(&c.script);
        assert!(!rides.is_empty());
        let w15 = &c.script.workers()[15];
        let code = c.script.decode(w15.range.clone()).expect("decode w15");
        // e1 parks on WaitForever before the player approaches the conveyor
        let e1 = entry_range(w15, w15.entries[1]);
        let e1_wait = code.iter().find(|i| e1.contains(&i.offset) && native_of(i) == Some(WAIT_FOREVER)).unwrap();
        assert!(!inside(&rides, e1_wait.offset), "parked w15 e1 must stay outside the ride");
        // e7: pre-arm wait loop (where fall-off/restart also returns via jmp l0) is before the first junction arm
        let e7 = entry_range(w15, w15.entries[7]);
        let e7_code: Vec<&ffx_script::Instr> = code.iter().filter(|i| e7.contains(&i.offset)).collect();
        let first_wait = e7_code.iter().position(|i| native_of(i) == Some(WAIT_FRAMES)).unwrap();
        assert!(!inside(&rides, e7_code[first_wait + 1].offset), "start/restart wait must stay outside the ride");
        // every ControlEnable in e7 (7 intermediate stations + final-floor park) immediately enters a WaitFrames loop
        // whose wait PC must be cut out of the ride
        let mut stations = 0;
        for (idx, ins) in e7_code.iter().enumerate() {
            if native_of(ins) == Some(0x005d) {
                stations += 1;
                let wait = e7_code[idx + 1..]
                    .iter()
                    .position(|i| native_of(i) == Some(WAIT_FRAMES))
                    .expect("WaitFrames after ControlEnable");
                let wait_pc = e7_code[idx + 1 + wait + 1].offset;
                assert!(!inside(&rides, wait_pc), "station/finish wait after ControlEnable #{stations} must be outside");
            }
        }
        assert_eq!(stations, 8, "7 intermediate stations + final-floor park");
        // moving segment after the first WaitFrames(20) post-arm is inside the ride
        let first_ride_wait = e7_code.iter().skip(first_wait + 1).position(|i| native_of(i) == Some(WAIT_FRAMES)).unwrap();
        let ride_pc = e7_code[first_wait + 1 + first_ride_wait + 1].offset;
        assert!(inside(&rides, ride_pc), "active moving segment after first arm must be inside the ride");
    }

    /// One marker's code ranges in a script.
    type Marker = fn(&Script) -> Vec<Range<u32>>;

    /// Every event script's workers matched by `marker` (`name wN`).
    fn census(importer: &ffx_import::Importer, marker: Marker) -> (usize, Vec<String>) {
        let mut found: Vec<String> = Vec::new();
        let mut events = 0;
        for e in importer.map_table().levels.iter().flat_map(|l| l.events.iter()) {
            let Ok(raw) = importer.read(&e.script) else { continue };
            let Ok(c) = ffx_script::Container::parse(raw) else { continue };
            events += 1;
            let hits = marker(&c.script);
            for (k, w) in c.script.workers().iter().enumerate() {
                if hits.iter().any(|r| w.range.contains(&r.start)) {
                    found.push(format!("{} w{k}", e.name.to_ascii_lowercase()));
                }
            }
        }
        found.sort();
        found.dedup();
        (events, found)
    }

    /// Every event script of the game: the challenge loop is in exactly Gagazet's First Trial and the 16 icicles
    /// inside Sin, the patrol in exactly the six Macalania Temple guards (the census the rules rest on).
    #[test]
    fn only_the_ring_throw_the_icicles_and_the_temple_guards_are_challenges_or_patrols() {
        let test = "minigame::only_the_ring_throw_the_icicles_and_the_temple_guards_are_challenges_or_patrols";
        let Some(game_dir) = crate::test_support::game_dir(test) else { return };
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");
        let (events, challenge) = census(&importer, challenge_loops);
        assert!(events > 300, "read {events} event scripts");
        let mut want: Vec<String> = vec!["mtgz0700 w22".into()];
        want.extend((7..=22).map(|k| format!("sins0500 w{k}")));
        want.sort();
        assert_eq!(challenge, want);
        let (_, patrol) = census(&importer, patrol_ranges);
        assert_eq!(patrol, (11..=16).map(|k| format!("mcyt0000 w{k}")).collect::<Vec<_>>());
    }

    /// Every event script of the game: the conveyor ride is in exactly one worker, the Bevelle Cloister's director
    /// (bvyt1100 w15), and no other cloister, shop, save sphere or cutscene arms a held-pad junction.
    #[test]
    fn only_the_bevelle_conveyor_is_a_conveyor_ride() {
        let test = "minigame::only_the_bevelle_conveyor_is_a_conveyor_ride";
        let Some(game_dir) = crate::test_support::game_dir(test) else { return };
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");
        let (events, conveyor) = census(&importer, conveyor_rides);
        assert!(events > 300, "read {events} event scripts");
        assert_eq!(conveyor, ["bvyt1100 w15"]);
    }

    /// Every monster script of the game: no marker matches a battle's own scripts.
    #[test]
    fn no_monster_script_matches_a_field_marker() {
        let test = "minigame::no_monster_script_matches_a_field_marker";
        let Some(game_dir) = crate::test_support::game_dir(test) else { return };
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");
        let mut read = 0;
        let mut found: Vec<String> = Vec::new();
        for path in importer.list("battle/mon/_m") {
            let Some(name) = path.rsplit('/').next().filter(|n| n.starts_with('m') && n.ends_with(".bin")) else {
                continue;
            };
            let Ok(raw) = importer.read(&path) else { continue };
            let Ok(c) = ffx_script::Container::parse(raw) else { continue };
            read += 1;
            let markers: [(&str, Marker); 5] = [
                ("raw_pad", raw_pad_loops),
                ("clock", clock_loops),
                ("challenge", challenge_loops),
                ("patrol", patrol_ranges),
                ("conveyor", conveyor_rides),
            ];
            for (m, f) in markers {
                if !f(&c.script).is_empty() {
                    found.push(format!("{name} {m}"));
                }
            }
        }
        assert!(read > 300, "read {read} monster scripts");
        assert_eq!(found, Vec::<String>::new());
    }

    #[test]
    fn challenges_and_patrols_are_mini_games_after_the_older_reasons() {
        let gagazet = Inputs { map: 0x103, ..base() };
        assert_eq!(reason(&gagazet), NONE, "the cave outside the trial");
        assert_eq!(reason(&Inputs { challenge: true, ..gagazet }), CHALLENGE);
        assert_eq!(reason(&Inputs { patrol: true, ..gagazet }), PATROL);
        assert_eq!(reason(&Inputs { challenge: true, patrol: true, ..gagazet }), CHALLENGE);
        // every older reason keeps its number and comes first
        assert_eq!(reason(&Inputs { challenge: true, raw_pad: true, ..gagazet }), RAW_PAD);
        assert_eq!(reason(&Inputs { challenge: true, clock: true, ..gagazet }), CLOCK);
        assert_eq!(reason(&Inputs { patrol: true, blitz: true, ..gagazet }), PATROL, "blitzball no longer holds (B190)");
        assert_eq!([RAW_PAD, OVERDRIVE, BOOSTER_MAP, BOOSTER_MAGIC, CLOCK, BLITZ, CHALLENGE, PATROL], [1, 2, 3, 4, 5, 6, 7, 8]);
    }

    #[test]
    fn a_conveyor_ride_is_a_mini_game_after_every_older_reason() {
        // the Bevelle Cloister (map 306)
        let bevelle = Inputs { map: 306, ..base() };
        assert_eq!(reason(&bevelle), NONE, "the cloister outside the ride");
        assert_eq!(reason(&Inputs { conveyor: true, ..bevelle }), CONVEYOR);
        assert_eq!(CONVEYOR, 9);
        assert_eq!(reason(&Inputs { conveyor: true, patrol: true, ..bevelle }), PATROL);
        assert_eq!(reason(&Inputs { conveyor: true, challenge: true, ..bevelle }), CHALLENGE);
        assert_eq!(reason(&Inputs { conveyor: true, raw_pad: true, ..bevelle }), RAW_PAD);
    }

    #[test]
    fn subtract_cuts_holes_out_of_a_range() {
        assert_eq!(subtract(0..10, &[]), vec![0..10]);
        assert_eq!(subtract(0..10, &[2..4, 6..8]), vec![0..2, 4..6, 8..10]);
        assert_eq!(subtract(0..10, &[0..3, 8..12]), vec![3..8]);
        assert_eq!(subtract(0..10, &[5..7, 4..6]), vec![0..4, 7..10]);
        assert_eq!(subtract(2..4, std::slice::from_ref(&(0..10))), Vec::<Range<u32>>::new());
        assert_eq!(subtract(2..4, std::slice::from_ref(&(10..12))), vec![2..4]);
    }

    #[test]
    fn stopped_paused_and_battle_suspended_workers_do_not_hold_x1() {
        // normal running field worker (flag bit 1 set)
        assert!(worker_runs(0x0002, 0x0000, 0, false));
        // stopped via WorkerClearFlag34Bit1 (kami00 w12 / kami03 w18 in safe zones or cutscenes)
        assert!(!worker_runs(0x0000, 0x0000, 0, false));
        // suspended during battle (Thunder Plains random battle, Macalania red-butterfly battle)
        assert!(!worker_runs(0x0002, 0x0000, 0, true));
        // battle-enabled workers still run in battle (+0x34 bit 2 or +0x36 0x40)
        assert!(worker_runs(0x0006, 0x0000, 0, true));
        assert!(worker_runs(0x0002, 0x0040, 0, true));
        // paused controller (mode 1 skips all; mode 2 runs only +0x36 0x8000)
        assert!(!worker_runs(0x0002, 0x8000, 1, false));
        assert!(!worker_runs(0x0002, 0x0000, 2, false));
        assert!(worker_runs(0x0002, 0x8000, 2, false));
    }

    #[test]
    fn wakka_slots_overdrive_locks_speed_for_all_localized_overlays() {
        assert_eq!(OVERDRIVE, 2);
        // ffx-pcui's BLOCKING_MAGIC only includes EN Slots overlays (0x2b9 = 697, 0x2ba = 698)
        // and omits JP (565, 644) and DE/FR/IT/ES (691..=696). Overdrive detection (`SLOTS`)
        // must engage the 1x speed lock (`OVERDRIVE = 2`) for every Slots overlay.
        for magic_id in [565u32, 644, 691, 692, 693, 694, 695, 696] {
            let without_overdrive = Inputs {
                in_battle: true,
                magic: Some(magic_id),
                ..base()
            };
            assert_eq!(
                reason(&without_overdrive),
                NONE,
                "magic_{magic_id:04} is omitted from ffx-pcui BLOCKING_MAGIC"
            );
            assert_eq!(
                reason(&Inputs {
                    overdrive: crate::overdrive::SLOTS,
                    ..without_overdrive
                }),
                OVERDRIVE,
                "overdrive::SLOTS engages 1x speed lock for magic_{magic_id:04}"
            );
        }
        // EN land/underwater overlays (697, 698) are in BLOCKING_MAGIC, and overdrive::SLOTS
        // takes precedence with OVERDRIVE (2) even if the battle window reports control enabled.
        for magic_id in [697u32, 698] {
            let en = Inputs {
                in_battle: true,
                magic: Some(magic_id),
                ..base()
            };
            assert_eq!(reason(&en), BOOSTER_MAGIC, "magic_{magic_id:04} is in BLOCKING_MAGIC");
            assert_eq!(
                reason(&Inputs {
                    overdrive: crate::overdrive::SLOTS,
                    battle_window_open: true,
                    window_control: 1,
                    ..en
                }),
                OVERDRIVE,
                "overdrive::SLOTS holds 1x speed lock for magic_{magic_id:04}"
            );
        }
    }
}
