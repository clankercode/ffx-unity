// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B579, sin-forced-paths): which event line triggers force the player's direction.
//
// Header block: native/include/ffx_unity_map.h (`ffxu_forced_lines`).

//! What the room map draws for the places where a room's event script forces the player's direction. An Atel
//! reader next to [`crate::atel_view`]: that one disassembles a room's script, this one reads the event line
//! triggers in it.
//!
//! An event line trigger is a worker of type 2 (`LineTrigger`) that sets a line (`TriggerSetLine`) and changes
//! no map (a line that does is a room exit). Crossing the line asks the worker to run its crossing entry (trigger
//! kinds 4-6: the line crossed; a touch beginning or a crossing without one; after such a crossing, or a touch
//! ending; script.md, "Trigger entries"). There the script takes control and, along at most [`REQUEST_DEPTH`] requests, asks an entry of the
//! player's worker (the one that called `SetPlayer`) to move: a `MoveSetTarget` that a `MoveStart` follows, or a
//! `SetPos`. The player is then on the floor of that place, from whichever side the line was crossed: the line
//! lets the player pass one way only, towards that floor. A request to any other worker is followed only for a
//! request back to the player's worker: an NPC's walk is not the player's carry. The line is one way when the
//! place is within [`REACH`] of the line and its floor is [`FLOOR_GAP`] clear of both ends of the line: above them
//! [`Verdict::Up`], below [`Verdict::Down`]. Anything else (a story entry, a scene taking the player elsewhere, a
//! carry along the line's own floor, code this reader cannot read) is [`Verdict::Undecided`] and draws nothing.
//!
//! The trigger must also be there to cross whenever the room runs. Most lines that carry the player are a scene's:
//! the crossing entry switches its own trigger off once it has fired, or the room's start switches it on only in
//! one story state. Such a line is off when the player walks there in free play, so it is no way over anything
//! ([`Undecided::Switched`], [`Undecided::Gated`]), whatever its carry would be.

use std::collections::HashMap;
use std::sync::{Arc, Mutex, MutexGuard, OnceLock};

use ffx_import::gamedata::MAP_CHANGES;
use ffx_script::opcode::{OPCODES, Operand};
use ffx_script::Script;

/// `TriggerSetLine`: the two ends of a line trigger.
const SET_LINE: u16 = 0x0054;
/// `MoveSetTarget`, then `MoveStart`: where a worker walks.
const SET_MOVE_TARGET: u16 = 0x0015;
const START_MOVE: u16 = 0x0018;
/// `SetPos` and `setPosition`: where a worker is put at once.
const SET_POS: [u16; 2] = [0x0126, 0x0013];
/// `SetPlayer`: takes no argument; the worker that calls it is the one the player controls.
const SET_PLAYER: u16 = 0x0043;
/// The worker type of line triggers.
const LINE_TRIGGER: u16 = 2;
/// `TriggerSetActive` and `TriggerSetActive2`: switch the worker's own trigger off (0) or on (1).
const SET_ACTIVE: [u16; 2] = [0x0056, 0x005c];
/// `WorkerTriggerSetActive`: switches another worker's trigger off or on.
const WORKER_SET_ACTIVE: [u16; 2] = [0x0132, 0x0133];
/// `DisableTrigger`: switches one trigger kind of the worker's own trigger off (`EnableTrigger`, `0x34`, only switches
/// one on, so the reader need not read it).
const DISABLE_KIND: u16 = 0x0035;
/// The entry each trigger kind asks a line trigger to run, by kind 0-7 (`None`: no request): FFX.exe's default
/// table for types 2 and 3, until `SetTriggerEntry` (opcode `79`) changes one.
const DEFAULT_ENTRIES: [Option<usize>; 8] = [Some(2), Some(3), None, Some(5), Some(4), Some(6), Some(7), Some(1)];
/// The kinds a crossing asks for (script.md, "Trigger entries").
const CROSSINGS: [usize; 3] = [4, 5, 6];
/// How many requests deep the reader follows a crossing.
const REQUEST_DEPTH: u8 = 3;
/// How far (field units, y down) a carry's floor must be from both ends of the line to be another floor.
const FLOOR_GAP: f64 = 1.0;
/// How far (field units, x and z) a carry's place may be from its line for the carry to cross the line: one
/// further away is a scene taking the player elsewhere, not a way over the line.
const REACH: f64 = 100.0;
/// The natives whose argument count this reads (script.md, "Natives", and `ffx_import`'s gamedata table); a
/// native not here leaves the stack unknown.
const ARGS: [(u16, usize); 26] = [
    (0x0013, 3), // setPosition
    (0x0014, 2), // MoveTargetXZ
    (0x0015, 3), // MoveSetTarget
    (0x0016, 1), // MoveSetSpeed
    (0x0018, 3), // MoveStart
    (0x001a, 0), // MoveWait
    (0x0034, 1), // EnableTrigger
    (0x0035, 1), // DisableTrigger
    (0x0036, 1), // WorkerStopMoveAll
    (0x0037, 1), // WorkerStopTurnAll
    (0x0054, 6), // TriggerSetLine
    (0x0056, 1), // TriggerSetActive
    (0x005c, 1), // TriggerSetActive2
    (0x005d, 0), // ControlEnable
    (0x005e, 0), // ControlDisable
    (0x005f, 0), // WaitForever
    (0x007a, 2), // LineExtend
    (0x0126, 3), // SetPos
    (0x0132, 2), // WorkerTriggerSetActive
    (0x0133, 2), // WorkerTriggerSetActive
    (0x0042, 1), // SetPartyIndex
    (0x0043, 0), // SetPlayer
    (0x0011, 2), // MapChange: map, entrance
    (0x00ab, 2), // MapChange (AtelSetEventJump2 mode 1)
    (0x010b, 2), // MapJump
    (0x010c, 2), // MapChangeDefault
];

/// Which way a line trigger lets the player pass. The values are the rows' `direction` (`ffxu_forced_line`).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord)]
pub enum Verdict {
    /// Crossing the line, from either side, leaves the player on the floor above it: the way up.
    Up,
    /// Crossing the line, from either side, leaves the player on the floor below it: the way down.
    Down,
    /// The crossing is story, a scene taking the player elsewhere, a carry along the line's own floor, could not
    /// be read, or its trigger is not on whenever the room runs: no arrow.
    Undecided,
}

/// Why a line trigger got no verdict. A line whose trigger a scene switches also has a crossing the reader may have
/// read or not: when the crossing itself says nothing (no request, one behind a condition, a carry to the same
/// floor...), that reason is kept, and the switch is named only when the crossing alone would have decided.
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord)]
pub enum Undecided {
    /// No crossing entry asks for anything.
    Nothing,
    /// The line's own script leaves its trigger off: switched off once a crossing has fired, or on only in a story
    /// state. A scene's line: off whenever the player may walk there freely.
    Switched,
    /// Another worker's script leaves the trigger off: it switches it off for good, by a condition, or to a state
    /// the script computes.
    Gated,
    /// The crossing entries ask other workers only (a scene): nothing moves the player.
    Story,
    /// The carry takes the player to a place far from the line ([`REACH`]): a scene, not a way across.
    Away,
    /// A crossing asks for its carry only past a conditional jump the reader cannot weigh.
    Conditional,
    /// A crossing asks for an entry in which the reader finds no move to a known height.
    Unread,
    /// The carry ends on the line's own floor.
    SameFloor,
    /// A crossing changes the map: a room exit whose change sits in another worker's entry.
    Exit,
}

/// One event line trigger the map draws an arrow for. The row of `ffxu_forced_line`.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct LineVerdict {
    /// The worker's index in the room's event script.
    pub worker: usize,
    /// The first carry's place (x and z, field units) from the line's middle, when the script fixes them; else zero.
    pub to: [f32; 2],
    pub verdict: Verdict,
}

/// Every event line trigger of a script, with what the reader made of it.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Line {
    /// The worker's index in the room's event script.
    pub worker: usize,
    /// The line's ends, in the game's field space (y down).
    pub ends: [[f32; 3]; 2],
    pub verdict: Verdict,
    /// Why not, when [`Verdict::Undecided`].
    pub why: Undecided,
    /// The height (y, down) the first carry the reader read goes to, when there is one.
    pub target: Option<f64>,
    /// How far (field units, x and z) the first carry's place is from the line, when the script fixes them.
    pub reach: Option<f64>,
    /// The first carry's place (x and z) less the line's middle, in field units, when the script fixes them.
    pub place: Option<[f64; 2]>,
}

/// A decided line's row: where the script's first carry takes the player, from the line's middle (x and z, field
/// units); zero when the script computes that place.
fn carry_way(line: &Line) -> [f32; 2] {
    line.place.map_or([0.0; 2], |[x, z]| [x as f32, z as f32])
}

/// The distance (x and z) from `xz` to the line segment `ends`.
fn reach_of(ends: [[f32; 3]; 2], xz: [f64; 2]) -> f64 {
    let (a, b) = ([f64::from(ends[0][0]), f64::from(ends[0][2])], [f64::from(ends[1][0]), f64::from(ends[1][2])]);
    let (d, p) = ([b[0] - a[0], b[1] - a[1]], [xz[0] - a[0], xz[1] - a[1]]);
    let length = d[0] * d[0] + d[1] * d[1];
    let t = if length > 0.0 { (p[0] * d[0] + p[1] * d[1]) / length } else { 0.0 };
    let t = t.clamp(0.0, 1.0);
    ((p[0] - t * d[0]).powi(2) + (p[1] - t * d[1]).powi(2)).sqrt()
}

/// The lines of `script` the reader decided, in worker order: what the map draws.
#[must_use]
pub fn read(script: &Script) -> Vec<LineVerdict> {
    scan(script)
        .into_iter()
        .filter(|line| line.verdict != Verdict::Undecided)
        .map(|line| LineVerdict { worker: line.worker, verdict: line.verdict, to: carry_way(&line) })
        .collect()
}

/// Every event line trigger of `script`: a worker of type 2 with a line and no map change.
#[must_use]
pub fn scan(script: &Script) -> Vec<Line> {
    let players = players(script);
    (0..script.workers().len()).filter_map(|w| line(script, w, &players)).collect()
}

/// The workers the player controls in `script`: those that call `SetPlayer`, in any entry.
fn players(script: &Script) -> Vec<usize> {
    (0..script.workers().len())
        .filter(|&w| calls(script, w).0.iter().any(|c| c.native == Some(SET_PLAYER)))
        .collect()
}

/// A native call, or a request to a worker's entry, in a worker's code: the constants it was given (`None` where
/// the script computes them), the entry it is in, and whether the entry's straight path from its start does not
/// reach it: what follows a conditional jump, a `ret` or an `end`, and what an unconditional jump skips.
#[derive(Debug, Clone, PartialEq)]
struct Call {
    /// The native; `None` for a request, whose arguments are the worker asked and its entry.
    native: Option<u16>,
    entry: usize,
    args: Vec<Option<f64>>,
    conditional: bool,
}

/// Reads a worker's code straight through, entry by entry, with a small stack of the constants pushed (`pushimm`,
/// `pushc`, `pushfc`, `neg` and the four sums of two; everything else unknown), as `ffx_import`'s gamedata reader
/// does for a worker's shape. Returns its calls and its table of the entry each trigger kind asks for. An entry's
/// straight path follows its fall-through code and its unconditional jumps that land forward inside the entry. Once
/// a conditional jump, a `ret` or an `end` is read nothing later in the entry counts as unconditional but the code
/// such a jump lands on: the rest is another block, which the entry reaches only by a jump from somewhere.
fn calls(script: &Script, w: usize) -> (Vec<Call>, [Option<usize>; 8]) {
    let mut table = DEFAULT_ENTRIES;
    // the worker a request names need not exist (an odd or modded script): nothing to read in it then
    let Some(worker) = script.workers().get(w) else {
        return (Vec::new(), table);
    };
    let Ok(code) = script.decode(worker.range.clone()) else {
        return (Vec::new(), table);
    };
    let entry_of = |offset: u32| {
        worker
            .entries
            .iter()
            .enumerate()
            .filter(|(_, start)| **start <= offset)
            .max_by_key(|(_, start)| **start)
            .map_or(0, |(i, _)| i)
    };
    let mut out = Vec::new();
    let mut stack: Vec<Option<f64>> = Vec::new();
    let (mut entry, mut conditional) = (usize::MAX, false);
    // where an unconditional jump lands inside the entry, with the stack as it was at the jump
    let mut lands: Option<(u32, Vec<Option<f64>>)> = None;
    for ins in &code {
        let here = entry_of(ins.offset);
        if here != entry {
            entry = here;
            stack.clear();
            conditional = false;
            lands = None;
        }
        if let Some((to, saved)) = lands.take() {
            if to == ins.offset {
                // the jump's landing place: the straight path goes on from here
                stack = saved;
                conditional = false;
            } else {
                lands = Some((to, saved));
            }
        }
        let op = &OPCODES[usize::from(ins.opcode)];
        let operand = ins.operand;
        match (op.name, op.operand) {
            ("pushimm", _) => stack.push(operand.map(|x| f64::from(x.cast_signed()))),
            ("pushc", _) => stack.push(operand.and_then(|x| script.int_const(w, x)).map(f64::from)),
            ("pushfc", _) => stack.push(operand.and_then(|x| script.float_const(w, x)).map(f64::from)),
            ("neg", _) => {
                if let Some(top) = stack.last_mut() {
                    *top = top.map(|v| -v);
                }
            }
            (sum @ ("add" | "sub" | "mul" | "div"), _) => {
                let rhs = stack.pop().flatten();
                let lhs = stack.pop().flatten();
                stack.push(lhs.zip(rhs).map(|(l, r)| match sum {
                    "add" => l + r,
                    "sub" => l - r,
                    "mul" => l * r,
                    _ => l / r,
                }));
            }
            (_, Operand::Label) => {
                if op.name.starts_with("popa") {
                    stack.pop();
                }
                if op.name == "jmp" && !conditional {
                    // the straight path goes on where an unconditional jump lands, when that is forward and inside
                    // the entry; the code it skips is another block's
                    let next = worker.entries.iter().copied().filter(|start| *start > ins.offset).min();
                    let target = operand.and_then(|i| worker.labels.get(usize::from(i))).copied();
                    if let Some(to) = target.filter(|to| *to > ins.offset && *to < next.unwrap_or(worker.range.end)) {
                        lands = Some((to, stack.clone()));
                    }
                }
                conditional = true;
            }
            (_, Operand::Func) => {
                let native = operand.unwrap_or(0);
                match ARGS.iter().find(|(n, _)| *n == native).map(|&(_, n)| n) {
                    // fewer than the native takes when the stack ran unknown: read as unknown arguments
                    Some(n) => {
                        let args = stack.split_off(stack.len() - n.min(stack.len()));
                        out.push(Call { native: Some(native), entry, args, conditional });
                    }
                    None => stack.clear(),
                }
                // every native pushes its result; `func_facc` pops it into the float accumulator
                if op.name == "func" {
                    stack.push(None);
                }
            }
            (name, _) if is_request(name) => {
                // pops the entry, the worker and the level
                let entry_no = stack.pop().flatten();
                let to = stack.pop().flatten();
                stack.pop();
                // `39`-`3b` ask a party member's worker: this reader does not follow those
                let args = if name.starts_with("req") { vec![to, entry_no] } else { Vec::new() };
                out.push(Call { native: None, entry, args, conditional });
                stack.push(None);
            }
            ("op_79", _) => {
                // SetTriggerEntry: pops the entry, the kind and a variable
                let entry_no = stack.pop().flatten();
                let kind = stack.pop().flatten();
                stack.pop();
                match (kind.and_then(whole), entry_no.and_then(whole)) {
                    (Some(kind), Some(entry_no)) if kind < table.len() => table[kind] = Some(entry_no),
                    _ => {}
                }
            }
            ("end" | "endp" | "end_1" | "endp_1" | "op_54", _) => {
                stack.clear();
                conditional = true;
            }
            ("ret", _) => {
                stack.clear();
                conditional = true;
            }
            ("not" | "bnot", _) => {
                if let Some(top) = stack.last_mut() {
                    *top = None;
                }
            }
            (
                "lor" | "land" | "or" | "xor" | "and" | "eq" | "ne" | "gtu" | "ltu" | "gt" | "lt" | "geu" | "leu" | "ge"
                | "le" | "btst" | "btstn" | "shl" | "sar" | "mod",
                _,
            ) => {
                stack.pop();
                if let Some(top) = stack.last_mut() {
                    *top = None;
                }
            }
            (name, _) if name.starts_with("pop") => {
                stack.pop();
            }
            (name, _) if name.starts_with("push") => stack.push(None),
            _ => stack.clear(),
        }
    }
    (out, table)
}

/// A constant the script uses as a count (an entry or a worker number), when it is a whole one.
fn whole(value: f64) -> Option<usize> {
    (value.is_finite() && value >= 0.0 && value.fract() == 0.0 && value < 1.0e6).then_some(value as usize)
}

/// Argument `i` of a call as a count (an entry or a worker number), when it is a known whole one.
fn arg(call: &Call, i: usize) -> Option<usize> {
    call.args.get(i).copied().flatten().and_then(whole)
}

/// Whether an opcode is a request to a worker's entry (`req*`, and `39`-`3b`): each pops level, worker and entry.
fn is_request(name: &str) -> bool {
    name.starts_with("req") || matches!(name, "op_39" | "op_3a" | "op_3b")
}

/// The line trigger `w` is, when it is one: its line, and what crossing it does.
fn line(script: &Script, w: usize, players: &[usize]) -> Option<Line> {
    if script.workers().get(w)?.kind != LINE_TRIGGER {
        return None;
    }
    let (calls, table) = calls(script, w);
    let switched = switched_off(script, w, &calls);
    // a line that changes the map is a room exit
    if calls.iter().any(|c| c.native.is_some_and(|n| MAP_CHANGES.contains(&n))) {
        return None;
    }
    let set = calls.iter().find(|c| c.native == Some(SET_LINE) && c.args.len() == 6)?;
    let mut ends = [[0.0f32; 3]; 2];
    for (i, value) in set.args.iter().copied().enumerate() {
        // a float constant (an f32) kept as an f64 on the stack
        #[allow(clippy::cast_possible_truncation)]
        let value = value? as f32;
        if !value.is_finite() {
            return None;
        }
        ends[i / 3][i % 3] = value;
    }
    // every carry the crossing entries ask of the player's worker must go to one other floor
    let (low, high) = (f64::from(ends[0][1].min(ends[1][1])), f64::from(ends[0][1].max(ends[1][1])));
    let mut floors: Vec<bool> = Vec::new();
    let mut target = None;
    let mut reach = None;
    let mut place = None;
    let mut why = Undecided::Nothing;
    let mut seen = vec![(w, usize::MAX)];
    let mut asked = 0;
    for entry in CROSSINGS.iter().filter_map(|kind| table[*kind]) {
        for request in calls.iter().filter(|c| c.native.is_none() && c.entry == entry) {
            let (to, entry_no) = match request.args.as_slice() {
                [Some(to), Some(entry_no)] => (whole(*to), whole(*entry_no)),
                _ => (None, None),
            };
            let carried = match (request.conditional, to, entry_no) {
                (false, Some(to), Some(entry_no)) => {
                    asked += 1;
                    carry(script, players, to, entry_no, REQUEST_DEPTH, &mut seen)
                }
                (true, _, _) => {
                    asked += 1;
                    why = why.at_least(Undecided::Conditional);
                    None
                }
                _ => {
                    asked += 1;
                    why = why.at_least(Undecided::Unread);
                    None
                }
            };
            match carried {
                Some(Carried::To { y, xz }) => {
                    target.get_or_insert(y);
                    if let Some(xz) = xz {
                        let far = reach_of(ends, xz);
                        reach.get_or_insert(far);
                        place.get_or_insert([
                            xz[0] - f64::from(ends[0][0] + ends[1][0]) * 0.5,
                            xz[1] - f64::from(ends[0][2] + ends[1][2]) * 0.5,
                        ]);
                        if far > REACH {
                            why = why.at_least(Undecided::Away);
                        }
                    }
                    if y < low - FLOOR_GAP {
                        floors.push(true);
                    } else if y > high + FLOOR_GAP {
                        floors.push(false);
                    } else {
                        why = why.at_least(Undecided::SameFloor);
                    }
                }
                Some(Carried::Exit) => why = why.at_least(Undecided::Exit),
                Some(Carried::Unread) => why = why.at_least(Undecided::Unread),
                None => {}
            }
        }
    }
    if why == Undecided::Nothing && target.is_none() && asked > 0 {
        why = Undecided::Story;
    }
    // a scene's line is no way over anything, whatever its carry would be
    if let Some(reason) = switched {
        why = why.at_least(reason);
    }
    let verdict = if why == Undecided::Nothing && !floors.is_empty() && floors.iter().all(|f| *f == floors[0]) {
        if floors[0] { Verdict::Up } else { Verdict::Down }
    } else {
        Verdict::Undecided
    };
    Some(Line { worker: w, ends, verdict, why, target, reach, place })
}

/// Why the player cannot cross line trigger `w` whenever the room runs, when its script switches the trigger itself:
/// a scene's line, off until its story state or once it has fired, is no way over anything. `None` for a trigger no
/// entry of the room leaves off.
fn switched_off(script: &Script, w: usize, own: &[Call]) -> Option<Undecided> {
    // its own `TriggerSetActive`, and a `DisableTrigger` of a crossing kind (`EnableTrigger` only switches on)
    let own_switches = || {
        own.iter().filter_map(|c| {
            match c.native {
                Some(n) if SET_ACTIVE.contains(&n) => Some(arg(c, 0)),
                Some(DISABLE_KIND) if arg(c, 0).is_none_or(|kind| CROSSINGS.contains(&kind)) => Some(Some(0)),
                _ => None,
            }
            .map(|on| (c.entry, c.conditional, on))
        })
    };
    if left_off(own_switches()) {
        return Some(Undecided::Switched);
    }
    (0..script.workers().len())
        .filter(|&other| other != w)
        .find_map(|other| {
            let (calls, _) = calls(script, other);
            let of_this = || {
                calls
                    .iter()
                    .filter(|c| c.native.is_some_and(|n| WORKER_SET_ACTIVE.contains(&n)) && arg(c, 0) == Some(w))
                    .map(|c| (c.entry, c.conditional, arg(c, 1)))
            };
            left_off(of_this()).then_some(Undecided::Gated)
        })
}

/// Whether one worker's switches of a trigger, read in code order, leave it off: an entry that ends with the trigger
/// off (the next entry need never run), or any switch a condition, a jump or the script's own sums decides.
fn left_off(switches: impl IntoIterator<Item = (usize, bool, Option<usize>)>) -> bool {
    let (mut entry, mut off) = (usize::MAX, false);
    for (at, conditional, on) in switches {
        if at != entry {
            // the entry just left ends with its trigger off: the next entry need never run
            if off {
                return true;
            }
            entry = at;
        }
        off = match if conditional { None } else { on } {
            Some(0) => true,
            Some(1) => false,
            _ => return true,
        };
    }
    off
}

/// A carry to a height, with its x and z when they are known.
fn carry_to((y, xz): (f64, Option<[f64; 2]>)) -> Carried {
    Carried::To { y, xz }
}

/// The worker entries a read already went through.
type Seen = Vec<(usize, usize)>;

/// The height (y, down) a move or a position was given, and its x and z when the script fixes them too.
fn place(args: &[Option<f64>]) -> Option<(f64, Option<[f64; 2]>)> {
    let at = |i: usize| args.get(i).copied().flatten();
    let y = at(1)?;
    Some((y, at(0).zip(at(2)).map(|(x, z)| [x, z])))
}

/// What an entry asked by a crossing does to the player.
#[derive(Debug, Clone, Copy, PartialEq)]
enum Carried {
    /// Moves the player's worker to this height (y, down); its x and z when the script fixes them too.
    To { y: f64, xz: Option<[f64; 2]> },
    /// Changes the map.
    Exit,
    /// Starts a move of the player's worker to a place the script computes.
    Unread,
}

/// What the entry `entry` of worker `w`, asked by a crossing, does to the player: a move of the player's worker
/// in it (`SetPos`, or the `MoveSetTarget` a `MoveStart` follows), else the first such move in the entries it
/// asks in turn, `depth` requests deep. `None` when none of them moves the player.
fn carry(script: &Script, players: &[usize], w: usize, entry: usize, depth: u8, seen: &mut Seen) -> Option<Carried> {
    if depth == 0 || seen.contains(&(w, entry)) {
        return None;
    }
    seen.push((w, entry));
    let (calls, _) = calls(script, w);
    let own: Vec<&Call> = calls.iter().filter(|c| c.entry == entry && !c.conditional).collect();
    if own.iter().any(|c| c.native.is_some_and(|n| MAP_CHANGES.contains(&n))) {
        return Some(Carried::Exit);
    }
    if players.contains(&w) {
        let mut target = None;
        for c in &own {
            if SET_POS.contains(&c.native.unwrap_or(0)) && c.args.len() == 3 {
                // `SetPos` jumps the worker to the place at once
                return Some(place(&c.args).map_or(Carried::Unread, carry_to));
            }
            if c.native == Some(SET_MOVE_TARGET) && c.args.len() == 3 {
                target = place(&c.args);
            }
            if c.native == Some(START_MOVE) {
                return Some(target.map_or(Carried::Unread, carry_to));
            }
        }
    }
    // another worker's entry may ask the player's worker in turn
    let mut unread = false;
    for c in own.iter().filter(|c| c.native.is_none()) {
        match (arg(c, 0), arg(c, 1)) {
            (Some(to), Some(entry_no)) => {
                if let Some(found) = carry(script, players, to, entry_no, depth - 1, seen) {
                    return Some(found);
                }
            }
            // a request of a party member's worker (`PREQ`), which may be the player's own
            _ => unread = true,
        }
    }
    unread.then_some(Carried::Unread)
}

impl Undecided {
    /// The harder reason of two (the order of the variants).
    fn at_least(self, other: Self) -> Self {
        if (other as u8) > (self as u8) { other } else { self }
    }
}

/// A room's decided lines, and whether its script could be read at all.
#[derive(Clone)]
pub(crate) struct RoomLines {
    /// False without the classic archive, or when the room has no readable event script.
    pub available: bool,
    pub lines: Arc<[LineVerdict]>,
}

enum Room {
    Reading,
    Read(RoomLines),
}

fn rooms() -> &'static Mutex<HashMap<u16, Room>> {
    static ROOMS: OnceLock<Mutex<HashMap<u16, Room>>> = OnceLock::new();
    ROOMS.get_or_init(|| Mutex::new(HashMap::new()))
}

/// The lines room `map`'s event script decides, from the classic archive: `None` on the first ask (the script is
/// then being read on a thread of its own; ask again). Read once per map.
pub(crate) fn room(map: u16) -> Option<RoomLines> {
    let mut all = lock(rooms());
    match all.get(&map) {
        Some(Room::Read(read)) => Some(read.clone()),
        Some(Room::Reading) => None,
        None => {
            all.insert(map, Room::Reading);
            drop(all);
            let spawned = std::thread::Builder::new()
                .name("ffxu forced lines".into())
                .spawn(move || {
                    // a panic in the reader must not leave the room asked for good: the map would ask again four
                    // times a second for as long as it shows
                    let read = std::panic::catch_unwind(|| read_room(map)).unwrap_or_else(|_| nothing());
                    lock(rooms()).insert(map, Room::Read(read));
                });
            if spawned.is_err() {
                lock(rooms()).insert(map, Room::Read(nothing()));
            }
            None
        }
    }
}

/// What a room whose script could not be read has: nothing to draw, and not available (the map then stops asking).
fn nothing() -> RoomLines {
    RoomLines { available: false, lines: Vec::new().into() }
}

fn read_room(map: u16) -> RoomLines {
    let classic = crate::classic::classic();
    let read = classic
        .resolve_event_script(map, "")
        .and_then(|(path, ..)| classic.read_archive(&path).ok())
        .and_then(|bytes| ffx_script::Container::parse(bytes).ok())
        .map(|container| read(&container.script));
    RoomLines { available: read.is_some(), lines: read.unwrap_or_default().into() }
}

fn lock<T>(m: &Mutex<T>) -> MutexGuard<'_, T> {
    m.lock().unwrap_or_else(std::sync::PoisonError::into_inner)
}

#[cfg(test)]
mod tests {
    use super::{
        CROSSINGS, DEFAULT_ENTRIES, REACH, SET_LINE, SET_MOVE_TARGET, SET_PLAYER, START_MOVE, Undecided, Verdict, arg,
        calls, players, read, scan,
    };
    use ffx_script::{Instr, Script};

    /// Sin (map 203, `sins0200`): the two banks the owner walked, one by the chest. Walked live on 2026-12-20
    /// (developer save 109). Field y is down: the chest floor (y -41.6) is the top of the bank and y 0 its foot.
    /// From the chest floor east, control goes at line 17 (x -183.5, y -40.0, the bank's top) and the leader is
    /// carried down to the foot (x -116.8, y 0.0); from the foot up the bank, control goes at line 18 (x -145.5,
    /// y -14.9, mid-bank) and the leader is carried back down to the foot: the bank cannot be climbed, which is why
    /// the owner could not walk to the chest the short way. Lines 19 and 20 lie on the room's other bank.
    const SINS02: u16 = 203;

    /// The room's event script the running game reads for `map`: the map table's first event of that map.
    fn room_script(test: &str, map: u16) -> Option<ffx_script::Script> {
        let game_dir = crate::test_support::game_dir(test)?;
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");
        let table = importer.map_table();
        let event = table.levels.iter().flat_map(|l| l.events.iter()).find(|e| e.map == map)?;
        Some(ffx_script::Container::parse(importer.read(&event.script).ok()?).ok()?.script)
    }

    #[test]
    fn sins02_lines_give_the_directions_seen_live() {
        let Some(script) = room_script("sins02 forced lines", SINS02) else { return };
        let lines = scan(&script);
        let of = |w: usize| lines.iter().find(|l| l.worker == w).map(|l| l.verdict);
        assert_eq!(of(17), Some(Verdict::Down), "a step off the chest floor is a drop down the bank: {lines:#?}");
        assert_eq!(of(18), Some(Verdict::Down), "climbing the bank is carried back down: {lines:#?}");
        assert_eq!(of(19), Some(Verdict::Down), "{lines:#?}");
        assert_eq!(of(20), Some(Verdict::Down), "{lines:#?}");
        // workers 21 and 22 are the room's exits, not event lines
        assert_eq!(lines.len(), 4, "{lines:#?}");
        assert_eq!(
            read(&script).iter().map(|l| (l.worker, l.verdict)).collect::<Vec<_>>(),
            [(17, Verdict::Down), (18, Verdict::Down), (19, Verdict::Down), (20, Verdict::Down)]
        );
    }

    #[test]
    fn sins02_crossings_ask_the_player_worker_to_carry() {
        let Some(script) = room_script("sins02 crossings", SINS02) else { return };
        for (line, entry, y) in [(17, 6, -0.649_891), (18, 7, -0.649_891), (19, 8, 14.116_618), (20, 9, 14.116_618)] {
            let (line_calls, table) = calls(&script, line);
            assert_eq!(table, DEFAULT_ENTRIES, "line {line} keeps the default trigger table");
            let crossing = table[CROSSINGS[0]].expect("a crossing entry");
            let request = line_calls.iter().find(|c| c.native.is_none() && c.entry == crossing).expect("a request");
            assert_eq!(request.args, [Some(0.0), Some(entry as f64)], "line {line}");
            let (carry, _) = calls(&script, 0);
            let own: Vec<_> = carry.iter().filter(|c| c.entry == entry && !c.conditional).collect();
            let target = own.iter().position(|c| c.native == Some(SET_MOVE_TARGET)).expect("a move target");
            assert!(own[target + 1..].iter().any(|c| c.native == Some(START_MOVE)), "the move starts");
            assert!((own[target].args[1].expect("a fixed height") - y).abs() < 1e-4, "line {line}");
        }
    }

    #[test]
    fn a_room_without_forced_lines_has_none() {
        let Some(script) = room_script("besaid beach", 5) else { return };
        for line in scan(&script) {
            assert_eq!(line.verdict, Verdict::Undecided, "{line:?}");
        }
        assert!(read(&script).is_empty(), "{:?}", scan(&script));
    }

    fn players_string(players: &[usize]) -> String {
        if players.is_empty() {
            "-".into()
        } else {
            players.iter().map(ToString::to_string).collect::<Vec<_>>().join("+")
        }
    }

    /// Besaid beach (map 205, `bvyt0000`): only worker 0 calls `SetPlayer`; workers 7, 10 and 12 are the other
    /// party slots, the rest NPCs. Line 49 (y 15.5-17.2) starts a scene: its crossing entry asks worker 10 entry
    /// 10 first (a walk of that worker to a place it computes), then the NPCs 43, 42, 45, 44 and 46. Before the
    /// reader told the player's worker from the others it read worker 10's walk as a climb up to y -9.5.
    #[test]
    fn a_story_trigger_gives_no_direction() {
        let Some(script) = room_script("bvyt0000 story", 205) else { return };
        assert_eq!(players(&script), [0]);
        let lines = scan(&script);
        for w in 49..=52 {
            let line = lines.iter().find(|line| line.worker == w).expect("the line");
            assert_eq!((line.verdict, line.why), (Verdict::Undecided, Undecided::Story), "worker {w}");
            assert_eq!(line.target, None, "worker {w}");
        }
        assert!(read(&script).is_empty(), "no line of the beach forces a direction");
    }

    /// Guadosalam (map 163, `guad0500`): line 19's crossing asks a Logic worker's entry 3, which asks the player's
    /// worker entry 20 among its requests, and the player is carried 127 field units from the line, 4.6 up: a scene
    /// taking the party elsewhere, not a step over the line. Read without the reach, it is a climb. (The lane's
    /// example was Besaid beach `bvyt1100` line 54: its carry lies behind the jump the player's entry takes at its
    /// start, see `a_request_behind_an_end_or_a_jump_is_not_on_the_straight_path`.)
    #[test]
    fn a_scene_that_takes_the_player_far_from_the_line_gives_no_direction() {
        let Some(script) = room_script("guad0500 scene", 163) else { return };
        assert_eq!(players(&script), [0]);
        let lines = scan(&script);
        let line = lines.iter().find(|line| line.worker == 19).expect("the line");
        assert_eq!((line.verdict, line.why), (Verdict::Undecided, Undecided::Away));
        let reach = line.reach.expect("the carry's place");
        assert!(reach > REACH, "{reach}");
        assert!((reach - 127.1).abs() < 0.5, "{reach}");
        assert!((line.target.unwrap_or(0.0) - 4.6).abs() < 0.05);
        assert!(read(&script).is_empty());
    }

    /// Moonflow, north bank (map 194, `hiku0800`): worker 1 calls `SetPlayer`, so the leader is worker 1. Lines
    /// 25 and 26 (y 12) ask worker 17 entry 6, which walks that follower up the bank (`MoveSetTarget` 0, -32, 0,
    /// relative) and turns worker 26 off: the leader climbs the bank by walking. Read before the player's worker
    /// was told apart, that was a climb to y -32.
    #[test]
    fn a_followers_walk_is_not_the_players_carry() {
        let Some(script) = room_script("hiku0800 story", 194) else { return };
        assert_eq!(players(&script), [1]);
        let lines = scan(&script);
        assert_eq!(lines.iter().map(|line| line.worker).collect::<Vec<_>>(), [25, 26]);
        for line in &lines {
            assert_eq!((line.verdict, line.why), (Verdict::Undecided, Undecided::Story), "{}", line.worker);
        }
        assert!(read(&script).is_empty());
    }

    /// The census of every room's event lines (the REPORT's table): `FFXU_FORCED_CENSUS=<file>` writes it, one
    /// row a line: map, event, the player's workers, worker, the line's ends, verdict, why, whether the gamedata
    /// reader has it, the carry's height, how far its place is from the line, and what the crossings ask.
    #[test]
    fn census() {
        let Some(game_dir) = crate::test_support::game_dir("forced lines census") else { return };
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");
        let table = importer.map_table();
        let mut rooms = std::collections::BTreeMap::new();
        for event in table.levels.iter().flat_map(|l| l.events.iter()) {
            rooms.entry(event.map).or_insert(event);
        }
        let mut rows = Vec::new();
        let mut by = std::collections::BTreeMap::<(Verdict, Undecided), usize>::new();
        let mut no_player = 0;
        // `FFXU_FORCED_DISASM=<dir>` with `FFXU_FORCED_MAPS=203,258`: those rooms' disassembly
        let dump = std::env::var("FFXU_FORCED_DISASM").ok().map(|dir| {
            let maps = std::env::var("FFXU_FORCED_MAPS")
                .unwrap_or_default()
                .split(',')
                .filter_map(|m| m.parse::<u16>().ok())
                .collect::<std::collections::HashSet<u16>>();
            (std::path::PathBuf::from(dir), maps)
        });
        for (map, event) in &rooms {
            let Ok(bytes) = importer.read(&event.script) else { continue };
            let Ok(container) = ffx_script::Container::parse(bytes) else { continue };
            if let Some(dir) = dump.as_ref().filter(|(_, maps)| maps.contains(map)) {
                // the room's disassembly (lane B68's), to read a line's script by hand
                let meta = crate::atel_view::DisasmMeta {
                    battle: false,
                    map: *map,
                    event: event.name.clone(),
                    place: String::new(),
                    level: String::new(),
                    source: String::new(),
                    controller: -1,
                    is_battle_or_monster: false,
                    controllers: Vec::new(),
                };
                let json = crate::atel_view::disasm_script_json(&container.script, &meta, None)
                    .expect("disassemble the room's script");
                std::fs::write(dir.0.join(format!("map{map}.disasm.json")), json).expect("write the disassembly");
            }
            let players = players(&container.script);
            no_player += usize::from(players.is_empty());
            for line in scan(&container.script) {
                *by.entry((line.verdict, line.why)).or_default() += 1;
                // whether `ffx_import`'s gamedata reader also gives this worker its line
                let gamedata = ffx_import::gamedata::constant_calls(&container.script, line.worker)
                    .iter()
                    .any(|c| c.native == SET_LINE);
                // what the crossing entries ask: `worker.entry`, `?` after one that comes past a jump
                let (line_calls, table) = calls(&container.script, line.worker);
                let crossings: Vec<usize> = CROSSINGS.iter().filter_map(|kind| table[*kind]).collect();
                let asks: Vec<String> = line_calls
                    .iter()
                    .filter(|c| c.native.is_none() && crossings.contains(&c.entry))
                    .map(|c| match (arg(c, 0), arg(c, 1)) {
                        (Some(to), Some(entry)) => format!("{to}.{entry}{}", if c.conditional { "?" } else { "" }),
                        _ => "party".into(),
                    })
                    .collect();
                let height = line.target.map_or_else(|| "-".to_string(), |y| format!("{y:.1}"));
                let reach = line.reach.map_or_else(|| "-".to_string(), |d| format!("{d:.0}"));
                let [[x0, y0, z0], [x1, y1, z1]] = line.ends;
                rows.push(format!(
                    "{map}\t{}\t{}\t{}\t{x0:.1},{y0:.1},{z0:.1},{x1:.1},{y1:.1},{z1:.1}\t{:?}\t{:?}\t{}\t{}\t{}\t{}",
                    event.name,
                    players_string(&players),
                    line.worker,
                    line.verdict,
                    line.why,
                    u8::from(gamedata),
                    height,
                    reach,
                    asks.join(" ")
                ));
            }
        }
        eprintln!(
            "forced lines census: {} rooms, {} lines, {by:?}, {} events without SetPlayer",
            rooms.len(),
            rows.len(),
            no_player
        );
        if let Ok(path) = std::env::var("FFXU_FORCED_CENSUS") {
            std::fs::write(&path, rows.join("\n")).expect("write the census");
        }
    }

    /// A decided line's row says where the script's first carry takes the player on the ground, from the line's
    /// middle: Omega Ruins `omeg0000` line 42 names a fixed place (a slide down); a `sins02` bank whose script
    /// computes the place names none. (`bsil0300` line 18 was the line with the fixed place until the review: its
    /// crossing switches its own trigger off, so it is a scene's, see `a_scene_that_fires_once_is_no_way`.)
    #[test]
    fn a_decided_line_says_where_the_carry_lands() {
        let Some(game_dir) = crate::test_support::game_dir("forced lines carry places") else { return };
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");
        let table = importer.map_table();
        let script = |map: u16| -> Option<ffx_script::Script> {
            let event = table.levels.iter().flat_map(|l| l.events.iter()).find(|e| e.map == map)?;
            Some(ffx_script::Container::parse(importer.read(&event.script).ok()?).ok()?.script)
        };
        let way = |script: &ffx_script::Script, w: usize| {
            read(script).into_iter().find(|l| l.worker == w).map(|l| l.to)
        };
        let far = |to: [f32; 2]| to[0] * to[0] + to[1] * to[1];
        let omeg = script(258).expect("the Omega Ruins' script");
        let sins = script(203).expect("Sin's script");
        assert!(far(way(&omeg, 42).expect("omeg0000 line 42 is decided")) > 1.0, "its carry's place is fixed");
        assert_eq!(way(&sins, 17), Some([0.0, 0.0]), "sins02 line 17's script computes its place");
        assert!(far(way(&sins, 19).expect("sins02 line 19 is decided")) > 1.0, "line 19's place is fixed");
    }

    /// The event script of `map`, for the tests that read the game's own rooms.
    fn room_by_map(test: &str, map: u16) -> Option<ffx_script::Script> {
        let game_dir = crate::test_support::game_dir(test)?;
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");
        let table = importer.map_table();
        let event = table.levels.iter().flat_map(|l| l.events.iter()).find(|e| e.map == map)?;
        Some(ffx_script::Container::parse(importer.read(&event.script).ok()?).ok()?.script)
    }

    /// The verdict and the reason of line trigger `w` of `script`.
    fn verdict_of(script: &Script, w: usize) -> (Verdict, Undecided) {
        let line = scan(script).into_iter().find(|l| l.worker == w).expect("the line trigger");
        (line.verdict, line.why)
    }

    /// The lines of `script` the map draws.
    fn drawn(script: &Script) -> Vec<(usize, Verdict)> {
        read(script).iter().map(|l| (l.worker, l.verdict)).collect()
    }

    /// A line whose crossing entry switches its own trigger off fires once: `TriggerSetActive` (`0x56`) sets the
    /// trigger's active bit. Besaid Island `bsil0300` 18 and `bsil0700` 16 (each a drop) and Omega Ruins `omeg0000`
    /// 39 and 40 (each a climb) end their crossing entries with `pushimm 0; func_facc 0x0056`: after that scene the
    /// player walks both ways there. Read before the reader looked at the switches (review of lane B579,
    /// 2026-12-20) they drew arrows: 4 of the lane's 12. `bsil0300` 18's carry lands 221 units away (a scene that
    /// takes the player elsewhere), which the reader names before the switch; for the other three the carry alone
    /// would have decided, so the switch is the reason.
    #[test]
    fn a_scene_that_fires_once_is_no_way() {
        let rooms: [(&str, u16, &[usize], Undecided); 3] = [
            ("bsil0300 once", 41, &[18], Undecided::Away),
            ("bsil0700 once", 69, &[16], Undecided::Switched),
            ("omeg0000 once", 258, &[39, 40], Undecided::Switched),
        ];
        for (test, map, lines, why) in rooms {
            let Some(script) = room_by_map(test, map) else { return };
            for &w in lines {
                let (calls, _) = calls(&script, w);
                assert!(
                    calls.iter().any(|c| c.native == Some(0x0056) && !c.conditional && CROSSINGS.contains(&c.entry)),
                    "{test} line {w} switches itself off when crossed: {calls:?}"
                );
                assert_eq!(verdict_of(&script, w), (Verdict::Undecided, why), "{test} line {w}");
            }
            let arrows: Vec<_> = drawn(&script).into_iter().filter(|(w, _)| lines.contains(w)).collect();
            assert!(arrows.is_empty(), "{test}: {arrows:?}");
        }
    }

    /// A line the room's start switches on only in a story state is no way outside it: Farplane `ikai0100` lines 16,
    /// 17 and 20 (each a climb) begin `pushv v0; pushimm 1132; eq` (1138, 1154): on while the story variable has that
    /// one value, off afterwards; their crossing entries switch them off again once fired. Read before the review
    /// they drew arrows: the lane's other 3.
    #[test]
    fn a_line_a_story_state_switches_on_is_no_way() {
        let Some(script) = room_by_map("ikai0100 story state", 257) else { return };
        for w in [16, 17, 20] {
            let (calls, _) = calls(&script, w);
            assert!(calls.iter().any(|c| c.native == Some(0x0056) && c.entry == 0), "line {w}: its start switches it");
            assert!(calls.iter().any(|c| c.native == Some(0x0056) && c.entry == 4), "line {w}: its crossing switches it");
            assert_eq!(verdict_of(&script, w), (Verdict::Undecided, Undecided::Switched), "line {w}");
        }
        assert!(drawn(&script).iter().all(|(w, _)| ![16, 17, 20].contains(w)), "{:?}", drawn(&script));
    }

    /// Omega Ruins `omeg0000` line 42 stays a way down: the box trigger beside it (worker 41) switches it off and, on
    /// the same straight path, on again while its own scene runs, as Sin's `sins02` lines 17 and 19 do to 18 and 20.
    #[test]
    fn a_line_another_scene_turns_off_and_back_stays_a_way() {
        let Some(script) = room_by_map("omeg0000 box", 258) else { return };
        let (box_calls, _) = calls(&script, 41);
        let switches: Vec<_> = box_calls.iter().filter(|c| c.native == Some(0x0132)).collect();
        assert_eq!(switches.len(), 2, "the box trigger switches one trigger off, then on");
        assert!(switches.iter().all(|c| c.entry == 4 && arg(c, 0) == Some(42) && !c.conditional), "{switches:?}");
        assert_eq!((arg(switches[0], 1), arg(switches[1], 1)), (Some(0), Some(1)), "{switches:?}");
        assert_eq!(verdict_of(&script, 42), (Verdict::Down, Undecided::Nothing));
        let Some(sins) = room_by_map("sins02 twins", 203) else { return };
        assert_eq!(drawn(&sins), [(17, Verdict::Down), (18, Verdict::Down), (19, Verdict::Down), (20, Verdict::Down)]);
    }

    /// Whether one worker's switches leave a trigger off: only an off that the same entry's straight path takes back
    /// is harmless.
    #[test]
    fn only_a_taken_back_off_leaves_a_trigger_on() {
        use super::left_off;
        let off = Some(0);
        let on = Some(1);
        assert!(!left_off([(4, false, off), (4, false, on)]), "off, then on in the same entry");
        assert!(!left_off([(4, false, on)]), "on");
        assert!(left_off([(4, false, off)]), "off, never on again");
        assert!(left_off([(4, false, off), (4, true, on)]), "the on sits behind a jump");
        assert!(left_off([(4, false, off), (5, false, on)]), "the on sits in another entry");
        assert!(left_off([(4, false, off), (4, false, None)]), "the script computes the state");
        assert!(left_off([(4, true, on)]), "a switch behind a jump");
    }

    type Code = Vec<(&'static str, Option<u16>)>;

    /// A worker of a test script: its kind, the indices in its code of its entry points and labels, its float
    /// constants and its code (names of `ffx_script`'s opcode table, each with its operand).
    type WorkerSpec = (u16, Vec<usize>, Vec<usize>, Vec<f32>, Code);

    /// A script block for the tests, laid out as `ffx_script`'s header says. No game needed.
    fn script_of(workers: &[WorkerSpec]) -> Script {
        use ffx_script::opcode::by_name;
        fn put(b: &mut [u8], at: usize, bytes: &[u8]) {
            b[at..at + bytes.len()].copy_from_slice(bytes);
        }
        // every worker's code first: its entry points and labels as code offsets
        let code: Vec<(Vec<u8>, Vec<u32>, Vec<u32>)> = workers
            .iter()
            .map(|(_, entries, labels, _, code)| {
                let mut bytes = Vec::new();
                let mut starts = Vec::new();
                for (name, operand) in code {
                    starts.push(bytes.len() as u32);
                    Instr { offset: 0, opcode: by_name(name).expect("an opcode"), operand: *operand }.encode(&mut bytes);
                }
                let at = |i: usize| starts[i];
                (bytes, entries.iter().map(|&i| at(i)).collect(), labels.iter().map(|&i| at(i)).collect())
            })
            .collect();
        let n = workers.len();
        let headers_at = 0x38 + 4 * n;
        let mut tables_at = vec![0; n];
        let mut at = headers_at + 0x34 * n;
        for (w, (_, entries, labels, floats, _)) in workers.iter().enumerate() {
            tables_at[w] = at;
            at += 4 * (entries.len() + labels.len() + floats.len());
        }
        let code_at = at;
        let code_len: usize = code.iter().map(|c| c.0.len()).sum();
        let block_len = code_at + code_len;
        let mut b = vec![0u8; block_len];
        put(&mut b, 0x00, &(code_len as u32).to_le_bytes());
        put(&mut b, 0x10, &(block_len as u32).to_le_bytes());
        put(&mut b, 0x30, &(code_at as u32).to_le_bytes());
        put(&mut b, 0x34, &(n as u16).to_le_bytes());
        let (mut header, mut start) = (headers_at, 0usize);
        for (w, (_, entries, labels, floats, _)) in workers.iter().enumerate() {
            let floats_at = tables_at[w];
            let entries_at = floats_at + 4 * floats.len();
            let labels_at = entries_at + 4 * entries.len();
            put(&mut b, 0x38 + 4 * w, &(header as u32).to_le_bytes());
            put(&mut b, header, &workers[w].0.to_le_bytes());
            put(&mut b, header + 0x06, &(floats.len() as u16).to_le_bytes());
            put(&mut b, header + 0x08, &(entries.len() as u16).to_le_bytes());
            put(&mut b, header + 0x0a, &(labels.len() as u16).to_le_bytes());
            put(&mut b, header + 0x1c, &(floats_at as u32).to_le_bytes());
            put(&mut b, header + 0x20, &(entries_at as u32).to_le_bytes());
            put(&mut b, header + 0x24, &(labels_at as u32).to_le_bytes());
            for (i, f) in floats.iter().enumerate() {
                put(&mut b, floats_at + 4 * i, &f.to_bits().to_le_bytes());
            }
            let base = start as u32;
            for (i, e) in code[w].1.iter().enumerate() {
                put(&mut b, entries_at + 4 * i, &(e + base).to_le_bytes());
            }
            for (i, l) in code[w].2.iter().enumerate() {
                put(&mut b, labels_at + 4 * i, &(l + base).to_le_bytes());
            }
            put(&mut b, code_at + start, &code[w].0);
            start += code[w].0.len();
            header += 0x34;
        }
        Script::parse(b).expect("a well-formed script")
    }

    fn pushimm(v: i16) -> (&'static str, Option<u16>) {
        ("pushimm", Some(v as u16))
    }

    fn native(n: u16) -> (&'static str, Option<u16>) {
        ("func_facc", Some(n))
    }

    const END: (&str, Option<u16>) = ("end", None);

    /// A request (`req0`) of worker `w`, entry `e`, at level 1, as a script writes it.
    fn asks(w: u16, e: u16) -> Code {
        vec![pushimm(1), pushimm(w as i16), pushimm(e as i16), ("req0", None), ("popfacc", None)]
    }

    /// The player's worker (an Actor): entry 0 takes the player (`SetPlayer`), entries 1-5 are empty, entry 6 walks
    /// it to (10, -30, 10), entry 7 is empty. Field y is down: -30 is the floor above a line at y 0.
    fn player() -> WorkerSpec {
        let mut code: Code = vec![native(SET_PLAYER), END];
        code.extend(std::iter::repeat_n(END, 5));
        let at6 = code.len();
        code.extend([pushimm(10), pushimm(-30), pushimm(10), native(SET_MOVE_TARGET), pushimm(0), pushimm(0), pushimm(1), native(START_MOVE), END]);
        let at7 = code.len();
        code.push(END);
        (1, vec![0, 2, 3, 4, 5, 6, at6, at7], vec![], vec![], code)
    }

    /// A line trigger from (0, 0, 0) to (0, 0, 40): entry 0 sets the line, then runs `start`; entries 1-3 are empty;
    /// entry 4 (the crossing) is `crossing`; entries 5-7 are empty.
    fn line(start: Code, crossing: Code) -> WorkerSpec {
        let mut code: Code = (0..6).map(|i| ("pushfc", Some(i))).collect();
        code.push(native(SET_LINE));
        code.extend(start);
        let mut entries = vec![0];
        for _ in 0..3 {
            entries.push(code.len());
            code.push(END);
        }
        entries.push(code.len());
        code.extend(crossing);
        for _ in 0..3 {
            entries.push(code.len());
            code.push(END);
        }
        (2, entries, vec![], vec![0.0, 0.0, 0.0, 0.0, 0.0, 40.0], code)
    }

    /// Another worker of the room (an Actor) whose entry 0 is `code`.
    fn actor(code: Code) -> WorkerSpec {
        let code = code.into_iter().chain([END]).collect();
        (1, vec![0], vec![], vec![], code)
    }

    /// A crossing entry that asks the player's worker for entry 6: the shape every script here has.
    fn crossing() -> Code {
        asks(0, 6).into_iter().chain([END]).collect()
    }

    #[test]
    fn a_crossing_that_carries_the_player_up_is_a_climb() {
        let script = script_of(&[player(), line(vec![], crossing())]);
        assert_eq!(verdict_of(&script, 1), (Verdict::Up, Undecided::Nothing));
        assert_eq!(drawn(&script), [(1, Verdict::Up)]);
    }

    /// A line's own script may leave its trigger off: a crossing entry that switches it off (`TriggerSetActive` 0)
    /// fires once; a start that switches it on only behind a condition has it on in one story state only; a
    /// `DisableTrigger` of a crossing kind is the same. A start that switches it on outright, or enables its
    /// crossing kinds, leaves it a way.
    #[test]
    fn a_line_whose_own_script_leaves_its_trigger_off_is_no_way() {
        let once: Code = [pushimm(0), native(0x0056)].into_iter().chain(crossing()).collect();
        let script = script_of(&[player(), line(vec![], once)]);
        assert_eq!(verdict_of(&script, 1), (Verdict::Undecided, Undecided::Switched), "off once it has fired");
        assert!(drawn(&script).is_empty());
        let with_start = |start: Code| verdict_of(&script_of(&[player(), line(start, crossing())]), 1);
        let (off, way) = ((Verdict::Undecided, Undecided::Switched), (Verdict::Up, Undecided::Nothing));
        assert_eq!(with_start(vec![pushimm(1), ("jz", Some(0)), pushimm(1), native(0x0056)]), off, "on behind a condition");
        assert_eq!(with_start(vec![pushimm(4), native(0x0035)]), off, "its crossing kinds switched off");
        assert_eq!(with_start(vec![pushimm(1), native(0x0056)]), way, "switched on outright");
        assert_eq!(with_start(vec![pushimm(4), native(0x0034)]), way, "its crossing kinds enabled");
    }

    /// Another worker may turn a line off for the time of its own scene, as long as the same entry's straight path
    /// takes it back.
    #[test]
    fn another_workers_switches_count_only_when_they_leave_the_line_off() {
        let off: Code = [pushimm(1), pushimm(0), native(0x0133)].to_vec();
        let on: Code = [pushimm(1), pushimm(1), native(0x0132)].to_vec();
        let scene: Code = asks(0, 6);
        let of = |other: &Code| verdict_of(&script_of(&[player(), line(vec![], crossing()), actor(other.clone())]), 1);
        let pair: Code = off.iter().copied().chain(scene.iter().copied().chain(on.iter().copied())).collect();
        assert_eq!(of(&pair), (Verdict::Up, Undecided::Nothing), "off, then on");
        let for_good: Code = off.iter().copied().chain(scene.iter().copied()).collect();
        assert_eq!(of(&for_good), (Verdict::Undecided, Undecided::Gated), "off for good");
        let behind: Code = off.iter().copied().chain(scene.iter().copied().chain([("jz", Some(0))]).chain(on.iter().copied())).collect();
        assert_eq!(of(&behind), (Verdict::Undecided, Undecided::Gated), "the on sits behind a jump");
    }

    /// What follows an `end`, a jump or a `ret` in an entry is another block, which the entry reaches only by a jump
    /// from somewhere: the reader takes no request there as an unconditional carry.
    #[test]
    fn a_request_behind_an_end_or_a_jump_is_not_on_the_straight_path() {
        // the straight path asks entry 5 (empty); entry 6 (the climb) is asked for only behind the first block
        for (leave, _) in [(END, "end"), (("jmp", Some(0)), "jump"), (("ret", None), "ret")] {
            let crossing: Code = asks(0, 5).into_iter().chain([leave]).chain(asks(0, 6)).chain([END]).collect();
            let script = script_of(&[player(), line(vec![], crossing)]);
            assert_eq!(verdict_of(&script, 1), (Verdict::Undecided, Undecided::Conditional), "behind an {leave:?}");
        }
        // Besaid beach `bvyt1100` line 54 asks the player's worker entry 6, which jumps away at its start; the move
        // 295 units away after that jump is another block's. Read before the review it made the line a scene
        // "taking the player far away"; the straight path moves nothing, so the line is story.
        let Some(script) = room_by_map("bvyt1100 straight path", 306) else { return };
        let line = scan(&script).into_iter().find(|line| line.worker == 54).expect("the line");
        assert_eq!((line.verdict, line.why), (Verdict::Undecided, Undecided::Story));
        assert_eq!((line.target, line.reach), (None, None));
        assert!(read(&script).is_empty());
    }

    /// The same worker with a jump label at code index `at`.
    fn with_label(mut worker: WorkerSpec, at: usize) -> WorkerSpec {
        worker.2.push(at);
        worker
    }

    /// An unconditional jump that lands forward inside the entry stays on the entry's straight path: the path goes
    /// on at the label, with the stack as it was at the jump (the code it skips is another block's, and pushes
    /// nothing). A jump back, or into another entry's code, ends the straight path at the jump. In `line()`'s
    /// crossing entry the code after `start` begins at index 10.
    #[test]
    fn a_jump_forward_inside_the_entry_stays_on_the_straight_path() {
        // over a request of entry 5 (empty) to one of entry 6 (the climb)
        let crossing: Code = [("jmp", Some(0))].into_iter().chain(asks(0, 5)).chain(asks(0, 6)).chain([END]).collect();
        let script = script_of(&[player(), with_label(line(vec![], crossing), 16)]);
        let flags: Vec<_> = calls(&script, 1).0.iter().filter(|c| c.native.is_none()).map(|c| (arg(c, 1), c.conditional)).collect();
        assert_eq!(flags, [(Some(5), true), (Some(6), false)], "forward");
        // the switch the jump lands on is given the 1 pushed before the jump, not the 0 the skipped code pushes
        let crossing: Code = asks(0, 6).into_iter().chain([pushimm(1), ("jmp", Some(0)), pushimm(0), native(0x0056), END]).collect();
        let script = script_of(&[player(), with_label(line(vec![], crossing), 18)]);
        assert_eq!(verdict_of(&script, 1), (Verdict::Up, Undecided::Nothing), "the stack at the jump");
        // back to the entry's start: what follows the jump is not on the straight path
        let crossing: Code = asks(0, 5).into_iter().chain([("jmp", Some(0))]).chain(asks(0, 6)).chain([END]).collect();
        let script = script_of(&[player(), with_label(line(vec![], crossing.clone()), 10)]);
        assert_eq!(verdict_of(&script, 1), (Verdict::Undecided, Undecided::Conditional), "back");
        // into the next entry's code
        let script = script_of(&[player(), with_label(line(vec![], crossing.clone()), 21)]);
        assert_eq!(verdict_of(&script, 1), (Verdict::Undecided, Undecided::Conditional), "out of the entry");
    }

    /// A request of a worker the script does not have is nothing to read, not a panic in the reader's thread.
    #[test]
    fn a_request_of_a_worker_that_is_not_there_is_nothing() {
        let crossing: Code = asks(9, 6).into_iter().chain([END]).collect();
        let script = script_of(&[player(), line(vec![], crossing)]);
        assert_eq!(verdict_of(&script, 1), (Verdict::Undecided, Undecided::Story));
    }

    /// A room is read once: after the first ask the answer comes, and every later ask gets it at once.
    #[test]
    fn a_room_is_read_once() {
        assert!(super::room(65000).is_none(), "the first ask starts the read");
        let answered = (0..400).find_map(|i| {
            if i > 0 {
                std::thread::sleep(std::time::Duration::from_millis(10));
            }
            super::room(65000)
        });
        assert!(answered.is_some(), "the read ends");
        assert!(super::room(65000).is_some(), "and stays answered");
    }
}
