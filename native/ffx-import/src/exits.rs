// Copyright (c) 2026 the gd-ffx contributors (Yutamago et al.)
// SPDX-License-Identifier: MIT OR Apache-2.0
// Copied from gd-ffx at dc64581; ffx-unity uses pinned local dependencies.

//! A map's exits, for loading the next map ahead (docs/architecture.md,
//! "Map transitions"): the event of each map number (`eventid.bin`, as the
//! game's `initEventList` reads it) and the maps an event's script can jump
//! to with constant arguments (the map change natives `0x0011`
//! `Native_MapChange`, `0x00ab` `Native_00ab_MapChange` and `0x010c`
//! `Native_010c_MapChangeDefault`: map, entrance; ffx-rust's
//! docs/formats/script.md).

use std::collections::{BTreeMap, HashMap, HashSet, VecDeque};

use ffx_script::opcode::{OPCODES, Operand};

/// The map change natives: map, entrance.
const MAP_CHANGES: [u16; 3] = [0x0011, 0x00ab, 0x010c];

/// Storage-0 offset of `story_progress` (`g_SaveData + 0x0bec = STORAGE0 (0x01ec) + 0x0a00`, `u16`).
const STORY_PROGRESS_OFFSET: u32 = 0x0a00;

/// Maximum basic-block visits per worker entry during static exit-condition analysis.
const MAX_CFG_STEPS: usize = 2048;

/// The event names by map number from `eventid.bin`: a table of `(offset,
/// _)` pairs whose first offset, over 8, is the count; each name a
/// zero-terminated string at its offset (`initEventList`, `0x00907f50`).
#[must_use]
pub fn event_names(file: &[u8]) -> Vec<String> {
    let word = |at: usize| {
        file.get(at..at + 4)
            .map(|b| u32::from_le_bytes([b[0], b[1], b[2], b[3]]) as usize)
    };
    let Some(first) = word(0) else {
        return Vec::new();
    };
    (0..first / 8)
        .map(|i| {
            word(i * 8)
                .and_then(|o| file.get(o..))
                .map(|s| {
                    let end = s.iter().position(|&b| b == 0).unwrap_or(s.len());
                    String::from_utf8_lossy(&s[..end]).into_owned()
                })
                .unwrap_or_default()
        })
        .collect()
}

/// The maps (and entrances) `script` jumps to with constant arguments: each
/// call of a map change native whose two arguments are pushed just before
/// it as constants (`pushimm` or `pushc`), in code order, without repeats.
#[must_use]
pub fn exits(script: &ffx_script::Script) -> Vec<(u16, u8)> {
    let op = |name: &str| OPCODES.iter().position(|o| o.name == name);
    let (Some(pushimm), Some(pushc)) = (op("pushimm"), op("pushc")) else {
        return Vec::new();
    };
    let mut out = Vec::new();
    for (w, worker) in script.workers().iter().enumerate() {
        let Ok(code) = script.decode(worker.range.clone()) else {
            continue;
        };
        let constant = |i: &ffx_script::Instr| -> Option<i32> {
            let v = i.operand?;
            match usize::from(i.opcode) {
                o if o == pushimm => Some(i32::from(v.cast_signed())),
                o if o == pushc => script.int_const(w, v),
                _ => None,
            }
        };
        for k in 2..code.len() {
            let call = &code[k];
            if OPCODES[usize::from(call.opcode)].operand != Operand::Func
                || !call.operand.is_some_and(|f| MAP_CHANGES.contains(&f))
            {
                continue;
            }
            let (Some(map), Some(entrance)) = (constant(&code[k - 2]), constant(&code[k - 1]))
            else {
                continue;
            };
            let (Ok(map), Ok(entrance)) = (u16::try_from(map), u8::try_from(entrance)) else {
                continue;
            };
            if !out.contains(&(map, entrance)) {
                out.push((map, entrance));
            }
        }
    }
    out
}

/// Sorted, disjoint inclusive intervals over `story_progress` (`0..=65535`).
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct StoryRanges(Vec<(u16, u16)>);

impl StoryRanges {
    #[must_use]
    pub fn empty() -> Self {
        Self(Vec::new())
    }

    #[must_use]
    pub fn all() -> Self {
        Self(vec![(0, u16::MAX)])
    }

    #[must_use]
    pub fn from_intervals(mut raw: Vec<(u16, u16)>) -> Self {
        raw.retain(|&(lo, hi)| lo <= hi);
        raw.sort_unstable();
        let mut merged: Vec<(u16, u16)> = Vec::with_capacity(raw.len());
        for (lo, hi) in raw {
            if let Some(last) = merged.last_mut()
                && u32::from(lo) <= u32::from(last.1) + 1
            {
                if hi > last.1 {
                    last.1 = hi;
                }
                continue;
            }
            merged.push((lo, hi));
        }
        Self(merged)
    }

    #[must_use]
    pub fn intervals(&self) -> &[(u16, u16)] {
        &self.0
    }

    #[must_use]
    pub fn is_empty(&self) -> bool {
        self.0.is_empty()
    }

    #[must_use]
    pub fn is_all(&self) -> bool {
        self.0.len() == 1 && self.0[0] == (0, u16::MAX)
    }

    #[must_use]
    pub fn contains(&self, story: u16) -> bool {
        self.0.iter().any(|&(lo, hi)| story >= lo && story <= hi)
    }

    #[must_use]
    pub fn complement(&self) -> Self {
        let mut out = Vec::new();
        let mut cur: u32 = 0;
        for &(lo, hi) in &self.0 {
            let lo32 = u32::from(lo);
            if cur < lo32 {
                out.push((
                    u16::try_from(cur).unwrap_or(u16::MAX),
                    u16::try_from(lo32 - 1).unwrap_or(0),
                ));
            }
            cur = u32::from(hi) + 1;
        }
        if let Ok(start) = u16::try_from(cur) {
            out.push((start, u16::MAX));
        }
        Self(out)
    }

    #[must_use]
    pub fn union(&self, other: &Self) -> Self {
        if self.is_empty() {
            return other.clone();
        }
        if other.is_empty() {
            return self.clone();
        }
        if self.is_all() || other.is_all() {
            return Self::all();
        }
        let mut combined = Vec::with_capacity(self.0.len() + other.0.len());
        combined.extend_from_slice(&self.0);
        combined.extend_from_slice(&other.0);
        Self::from_intervals(combined)
    }

    #[must_use]
    pub fn intersect(&self, other: &Self) -> Self {
        if self.is_empty() || other.is_empty() {
            return Self::empty();
        }
        if self.is_all() {
            return other.clone();
        }
        if other.is_all() {
            return self.clone();
        }
        let mut out = Vec::new();
        let (mut i, mut j) = (0, 0);
        while i < self.0.len() && j < other.0.len() {
            let (a0, a1) = self.0[i];
            let (b0, b1) = other.0[j];
            let lo = a0.max(b0);
            let hi = a1.min(b1);
            if lo <= hi {
                out.push((lo, hi));
            }
            if a1 < b1 {
                i += 1;
            } else {
                j += 1;
            }
        }
        Self(out)
    }

    /// Interval set for `story <op> rhs` where `story` is `u16` (`0..=65535`).
    #[must_use]
    pub fn from_cmp(op: CmpOp, rhs: i32) -> Self {
        match op {
            CmpOp::Eq => u16::try_from(rhs).map_or_else(|_| Self::empty(), |v| Self(vec![(v, v)])),
            CmpOp::Ne => Self::from_cmp(CmpOp::Eq, rhs).complement(),
            CmpOp::Lt => {
                if rhs <= 0 {
                    Self::empty()
                } else {
                    let hi = u16::try_from((rhs - 1).min(i32::from(u16::MAX))).unwrap_or(u16::MAX);
                    Self(vec![(0, hi)])
                }
            }
            CmpOp::Le => {
                if rhs < 0 {
                    Self::empty()
                } else {
                    let hi = u16::try_from(rhs.min(i32::from(u16::MAX))).unwrap_or(u16::MAX);
                    Self(vec![(0, hi)])
                }
            }
            CmpOp::Gt => {
                if rhs >= i32::from(u16::MAX) {
                    Self::empty()
                } else {
                    let lo = u16::try_from((rhs + 1).max(0)).unwrap_or(0);
                    Self(vec![(lo, u16::MAX)])
                }
            }
            CmpOp::Ge => {
                if rhs > i32::from(u16::MAX) {
                    Self::empty()
                } else {
                    let lo = u16::try_from(rhs.max(0)).unwrap_or(0);
                    Self(vec![(lo, u16::MAX)])
                }
            }
            CmpOp::Ltu => {
                let u = rhs.cast_unsigned();
                if u == 0 {
                    Self::empty()
                } else if u > u32::from(u16::MAX) {
                    Self::all()
                } else {
                    Self(vec![(0, u16::try_from(u - 1).unwrap_or(u16::MAX))])
                }
            }
            CmpOp::Leu => {
                let u = rhs.cast_unsigned();
                if u >= u32::from(u16::MAX) {
                    Self::all()
                } else {
                    Self(vec![(0, u16::try_from(u).unwrap_or(u16::MAX))])
                }
            }
            CmpOp::Gtu => {
                let u = rhs.cast_unsigned();
                if u >= u32::from(u16::MAX) {
                    Self::empty()
                } else {
                    Self(vec![(u16::try_from(u + 1).unwrap_or(u16::MAX), u16::MAX)])
                }
            }
            CmpOp::Geu => {
                let u = rhs.cast_unsigned();
                if u > u32::from(u16::MAX) {
                    Self::empty()
                } else {
                    Self(vec![(u16::try_from(u).unwrap_or(0), u16::MAX)])
                }
            }
        }
    }
}

/// Comparison operator between `story_progress` and an integer constant.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum CmpOp {
    Eq,
    Ne,
    Lt,
    Le,
    Gt,
    Ge,
    Ltu,
    Leu,
    Gtu,
    Geu,
}

impl CmpOp {
    const fn flip(self) -> Self {
        match self {
            Self::Eq => Self::Eq,
            Self::Ne => Self::Ne,
            Self::Lt => Self::Gt,
            Self::Le => Self::Ge,
            Self::Gt => Self::Lt,
            Self::Ge => Self::Le,
            Self::Ltu => Self::Gtu,
            Self::Leu => Self::Geu,
            Self::Gtu => Self::Ltu,
            Self::Geu => Self::Leu,
        }
    }
}

/// Sound story-progress condition for an exit from one room to a destination map.
///
/// Invariant: `open` is a subset of `possible`.
/// - `story` in `open` -> exit is provably **open** (a reaching path requires only satisfied story checks).
/// - `story` not in `possible` -> exit is provably **locked** (every reaching path's story check fails).
/// - `story` in `possible \ open` -> exit is **unknown** (story allows it, but a non-story script check also gates it).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ExitCondition {
    pub open: StoryRanges,
    pub possible: StoryRanges,
}

impl ExitCondition {
    #[must_use]
    pub fn unknown() -> Self {
        Self {
            open: StoryRanges::empty(),
            possible: StoryRanges::all(),
        }
    }

    #[must_use]
    pub fn always() -> Self {
        Self {
            open: StoryRanges::all(),
            possible: StoryRanges::all(),
        }
    }

    #[must_use]
    pub fn empty() -> Self {
        Self {
            open: StoryRanges::empty(),
            possible: StoryRanges::empty(),
        }
    }

    #[must_use]
    pub fn join(&self, other: &Self) -> Self {
        Self {
            open: self.open.union(&other.open),
            possible: self.possible.union(&other.possible),
        }
    }

    #[must_use]
    pub fn kind_name(&self) -> &'static str {
        if self.open.is_all() {
            "always"
        } else if self.open == self.possible {
            "story"
        } else if self.open.is_empty() && self.possible.is_all() {
            "unknown"
        } else {
            "story_partial"
        }
    }
}

/// Abstract value on the worker's operand stack during intra-block symbolic evaluation.
#[derive(Debug, Clone)]
enum SymVal {
    Story,
    Const(i32),
    /// Pure story-progress predicate: true iff `story` in `ranges`.
    StoryPred(StoryRanges),
    /// `story in req && unknown_flag`: if TRUE then `story in req`; if FALSE unknown.
    StoryAndUnknown(StoryRanges),
    /// `story in req || unknown_flag`: if FALSE then `story not in req`; if TRUE unknown.
    StoryOrUnknown(StoryRanges),
    Unknown,
}

impl SymVal {
    fn not(self) -> Self {
        match self {
            Self::StoryPred(r) => Self::StoryPred(r.complement()),
            Self::StoryAndUnknown(r) => Self::StoryOrUnknown(r.complement()),
            Self::StoryOrUnknown(r) => Self::StoryAndUnknown(r.complement()),
            _ => Self::Unknown,
        }
    }

    fn land(a: Self, b: Self) -> Self {
        match (a, b) {
            (Self::StoryPred(x), Self::StoryPred(y)) => Self::StoryPred(x.intersect(&y)),
            (Self::StoryPred(x) | Self::StoryAndUnknown(x), Self::StoryAndUnknown(y))
            | (Self::StoryAndUnknown(y), Self::StoryPred(x)) => {
                Self::StoryAndUnknown(x.intersect(&y))
            }
            (Self::StoryPred(x) | Self::StoryAndUnknown(x), _)
            | (_, Self::StoryPred(x) | Self::StoryAndUnknown(x)) => Self::StoryAndUnknown(x),
            _ => Self::Unknown,
        }
    }

    fn lor(a: Self, b: Self) -> Self {
        match (a, b) {
            (Self::StoryPred(x), Self::StoryPred(y)) => Self::StoryPred(x.union(&y)),
            (Self::StoryPred(x) | Self::StoryOrUnknown(x), Self::StoryOrUnknown(y))
            | (Self::StoryOrUnknown(y), Self::StoryPred(x)) => Self::StoryOrUnknown(x.union(&y)),
            (Self::StoryPred(x) | Self::StoryOrUnknown(x), _)
            | (_, Self::StoryPred(x) | Self::StoryOrUnknown(x)) => Self::StoryOrUnknown(x),
            _ => Self::Unknown,
        }
    }

    /// Returns `(true_branch_story_filter, true_has_other_guard, false_branch_story_filter, false_has_other_guard)`.
    fn branch_effects(&self) -> (Option<StoryRanges>, bool, Option<StoryRanges>, bool) {
        match self {
            Self::StoryPred(r) => (Some(r.clone()), false, Some(r.complement()), false),
            Self::StoryAndUnknown(r) => (Some(r.clone()), true, None, true),
            Self::StoryOrUnknown(r) => (None, true, Some(r.complement()), true),
            _ => (None, true, None, true),
        }
    }
}

/// Abstract path condition entering a basic block:
/// `open` is the story-progress domain reachable with NO non-story guard on the path;
/// `possible` is the story-progress domain reachable along ANY path (including non-story guards).
#[derive(Debug, Clone, PartialEq, Eq)]
struct PathState {
    open: StoryRanges,
    possible: StoryRanges,
}

impl PathState {
    fn entry() -> Self {
        Self {
            open: StoryRanges::all(),
            possible: StoryRanges::all(),
        }
    }

    /// Entry whose caller/init may have gated it on an unanalyzed condition: never claims `open`,
    /// while still tracking provable `possible` story bounds inside the entry itself.
    fn guarded() -> Self {
        Self {
            open: StoryRanges::empty(),
            possible: StoryRanges::all(),
        }
    }

    fn is_empty(&self) -> bool {
        self.open.is_empty() && self.possible.is_empty()
    }

    fn refine(&self, filter: Option<&StoryRanges>, other_guard: bool) -> Self {
        let possible = match filter {
            Some(f) => self.possible.intersect(f),
            None => self.possible.clone(),
        };
        let open = if other_guard {
            StoryRanges::empty()
        } else {
            match filter {
                Some(f) => self.open.intersect(f),
                None => self.open.clone(),
            }
        };
        Self { open, possible }
    }

    fn join_in_place(&mut self, other: &Self) -> bool {
        let next_open = self.open.union(&other.open);
        let next_poss = self.possible.union(&other.possible);
        let changed = next_open != self.open || next_poss != self.possible;
        self.open = next_open;
        self.possible = next_poss;
        changed
    }
}

fn is_story_var(script: &ffx_script::Script, worker: usize, var_idx: u16) -> bool {
    let Some((loc, _len)) = script.variable(worker, var_idx) else {
        return false;
    };
    let storage = (loc >> 25) & 7;
    let offset = loc & 0x00ff_ffff;
    // Only a `u16`/`i16` read of the whole value is the live story progress.
    storage == 0 && offset == STORY_PROGRESS_OFFSET && matches!(loc >> 28, 2 | 3)
}

/// Whether variable `var_idx` of `worker` covers any byte of `story_progress` (a `u16` at storage-0
/// offset `0x0a00`): the variable itself, or a storage-0 array or wider value that overlaps it.
fn var_covers_story(script: &ffx_script::Script, worker: usize, var_idx: u16) -> bool {
    let Some((loc, len)) = script.variable(worker, var_idx) else {
        return false;
    };
    if (loc >> 25) & 7 != 0 {
        return false;
    }
    let offset = loc & 0x00ff_ffff;
    let size: u32 = match loc >> 28 {
        0 | 1 => 1,
        2 | 3 => 2,
        _ => 4,
    };
    let count = if (loc >> 24) & 1 != 0 {
        u32::from(len.max(1))
    } else {
        1
    };
    let end = offset.saturating_add(size.saturating_mul(count));
    offset < STORY_PROGRESS_OFFSET + 2 && end > STORY_PROGRESS_OFFSET
}

/// Trigger natives (ffx-rust `docs/formats/script.md`, "Trigger entries" and the native table):
/// `0x0035` `Native_DisableTrigger` (clears a trigger kind's bit; `0x0034` sets it again),
/// `0x0056`/`0x005c` `Native_TriggerSetActive`/`2` (the worker's own trigger on or off) and
/// `0x0132` `Native_0132_WorkerTriggerSetActive` (another worker's trigger: worker, on).
const TRIGGER_DISABLE: u16 = 0x0035;
const TRIGGER_SET_ACTIVE: [u16; 2] = [0x0056, 0x005c];
const WORKER_TRIGGER_SET_ACTIVE: u16 = 0x0132;

/// What the whole script says about each worker's soundness for story-guard analysis.
struct ScriptFacts {
    /// Workers whose own code (or a worker they `call`) can write `story_progress`: a later story
    /// check in them may test a value the event itself just set, not the live one.
    story_written: Vec<bool>,
    /// Workers whose trigger another worker may switch on or off (`0x0132` with that worker, or
    /// with a worker that isn't a constant).
    trigger_switched_elsewhere: Vec<bool>,
}

fn script_facts(script: &ffx_script::Script, pushimm: usize, pushc: usize) -> ScriptFacts {
    let n = script.workers().len();
    let mut writes = vec![false; n];
    let mut calls: Vec<Vec<usize>> = vec![Vec::new(); n];
    let mut switched = vec![false; n];
    for (w, worker) in script.workers().iter().enumerate() {
        let Ok(code) = script.decode(worker.range.clone()) else {
            // Unreadable code: assume the worst for both facts.
            writes[w] = true;
            switched.fill(true);
            continue;
        };
        let constant = |i: &ffx_script::Instr| -> Option<i32> {
            let v = i.operand?;
            match usize::from(i.opcode) {
                o if o == pushimm => Some(i32::from(v.cast_signed())),
                o if o == pushc => script.int_const(w, v),
                _ => None,
            }
        };
        for (k, ins) in code.iter().enumerate() {
            let op = &OPCODES[usize::from(ins.opcode)];
            match op.name {
                "popv" | "popv_1" | "popva" | "popva_1" | "pushvref"
                    if ins.operand.is_some_and(|v| var_covers_story(script, w, v)) =>
                {
                    writes[w] = true;
                }
                "call" => {
                    if let Some(callee) = ins.operand {
                        calls[w].push(usize::from(callee));
                    }
                }
                _ => {}
            }
            if op.operand == Operand::Func && ins.operand == Some(WORKER_TRIGGER_SET_ACTIVE) {
                match k.checked_sub(2).and_then(|at| constant(&code[at])) {
                    Some(target) => {
                        if let Some(s) = usize::try_from(target)
                            .ok()
                            .and_then(|t| switched.get_mut(t))
                        {
                            *s = true;
                        }
                    }
                    None => switched.fill(true),
                }
            }
        }
    }
    // A worker that calls a story writer writes too (calls nest up to three deep).
    loop {
        let mut changed = false;
        for w in 0..n {
            if !writes[w] && calls[w].iter().any(|&c| c >= n || writes[c]) {
                writes[w] = true;
                changed = true;
            }
        }
        if !changed {
            break;
        }
    }
    ScriptFacts {
        story_written: writes,
        trigger_switched_elsewhere: switched,
    }
}

fn cmp_op_for(name: &str) -> Option<CmpOp> {
    match name {
        "eq" => Some(CmpOp::Eq),
        "ne" => Some(CmpOp::Ne),
        "lt" => Some(CmpOp::Lt),
        "le" => Some(CmpOp::Le),
        "gt" => Some(CmpOp::Gt),
        "ge" => Some(CmpOp::Ge),
        "ltu" => Some(CmpOp::Ltu),
        "leu" => Some(CmpOp::Leu),
        "gtu" => Some(CmpOp::Gtu),
        "geu" => Some(CmpOp::Geu),
        _ => None,
    }
}

enum BlockTerm {
    Fallthrough(Option<usize>),
    Jump(Option<usize>),
    Branch {
        taken: Option<usize>,
        fallthrough: Option<usize>,
        jump_if_zero: bool,
        cond: SymVal,
    },
    Stop,
}

struct BlockInfo {
    map_changes: Vec<u16>,
    term: BlockTerm,
}

fn is_req_opcode(name: &str) -> bool {
    name.starts_with("req")
}

/// Collects `(worker_idx, entry_idx)` pairs explicitly invoked via `req*`/`reqw*`/`reqe*`
/// opcodes anywhere in `script`. Those entries are cutscene/helper callbacks whose activation
/// depends on their caller's guards rather than running unconditionally.
fn collect_requested_entries(
    script: &ffx_script::Script,
    pushimm: usize,
    pushc: usize,
) -> HashSet<(usize, usize)> {
    let mut requested = HashSet::new();
    for (w, worker) in script.workers().iter().enumerate() {
        let Ok(code) = script.decode(worker.range.clone()) else {
            continue;
        };
        let constant = |i: &ffx_script::Instr| -> Option<i32> {
            let v = i.operand?;
            match usize::from(i.opcode) {
                o if o == pushimm => Some(i32::from(v.cast_signed())),
                o if o == pushc => script.int_const(w, v),
                _ => None,
            }
        };
        for k in 2..code.len() {
            let name = OPCODES[usize::from(code[k].opcode)].name;
            if !is_req_opcode(name) {
                continue;
            }
            if let (Some(target_w), Some(target_e)) =
                (constant(&code[k - 2]), constant(&code[k - 1]))
                && let (Ok(tw), Ok(te)) = (usize::try_from(target_w), usize::try_from(target_e))
            {
                requested.insert((tw, te));
            }
        }
    }
    requested
}

/// Returns true if any conditional branch is reachable from `start_block` (used to detect
/// workers whose `init` entry conditionally enables or disables triggers).
fn has_reachable_branch(blocks: &[BlockInfo], start_block: usize) -> bool {
    let mut visited = vec![false; blocks.len()];
    let mut queue = VecDeque::new();
    visited[start_block] = true;
    queue.push_back(start_block);
    while let Some(b) = queue.pop_front() {
        match &blocks[b].term {
            BlockTerm::Branch { .. } => return true,
            BlockTerm::Fallthrough(Some(n)) | BlockTerm::Jump(Some(n)) => {
                if !visited[*n] {
                    visited[*n] = true;
                    queue.push_back(*n);
                }
            }
            BlockTerm::Fallthrough(None) | BlockTerm::Jump(None) | BlockTerm::Stop => {}
        }
    }
    false
}

/// Analyzes every constant-argument map-change exit in `script` and returns the per-destination
/// [`ExitCondition`] derived from each worker's `story_progress` (Storage 0, offset `0x0a00`)
/// branch guards.
///
/// Never guesses: exits guarded by non-story checks, `req`-called helper entries, or triggers
/// whose `init` entry branches remain `unknown` (or `story_partial`, where story values outside
/// `possible` are still provably locked).
#[must_use]
#[allow(clippy::too_many_lines)]
pub fn exit_conditions(script: &ffx_script::Script) -> BTreeMap<u16, ExitCondition> {
    let mut out: BTreeMap<u16, ExitCondition> = BTreeMap::new();
    let op = |name: &str| OPCODES.iter().position(|o| o.name == name);
    let (Some(pushimm), Some(pushc)) = (op("pushimm"), op("pushc")) else {
        return out;
    };
    let requested_entries = collect_requested_entries(script, pushimm, pushc);
    let facts = script_facts(script, pushimm, pushc);

    for (w, worker) in script.workers().iter().enumerate() {
        let Ok(code) = script.decode(worker.range.clone()) else {
            continue;
        };
        if code.is_empty() {
            continue;
        }
        let constant = |i: &ffx_script::Instr| -> Option<i32> {
            let v = i.operand?;
            match usize::from(i.opcode) {
                o if o == pushimm => Some(i32::from(v.cast_signed())),
                o if o == pushc => script.int_const(w, v),
                _ => None,
            }
        };

        // Fast skip: workers without any constant-argument map change call need no CFG pass.
        let mut has_map_change = false;
        for k in 2..code.len() {
            let call = &code[k];
            if OPCODES[usize::from(call.opcode)].operand == Operand::Func
                && call.operand.is_some_and(|f| MAP_CHANGES.contains(&f))
                && let (Some(map), Some(ent)) = (constant(&code[k - 2]), constant(&code[k - 1]))
                && u16::try_from(map).is_ok()
                && u8::try_from(ent).is_ok()
            {
                has_map_change = true;
                break;
            }
        }
        if !has_map_change {
            continue;
        }
        // A worker that writes story_progress itself may test its own write: no story checks.
        let story_readable = !facts.story_written[w];
        // Can this worker's trigger be off when the player reaches it? Its own code switching it
        // (a kind's bit off, active off or not a constant 1, or its trigger-entry table rewritten
        // by opcode 79), or another worker switching it (0x0132).
        let trigger_switchable = facts.trigger_switched_elsewhere[w]
            || code.iter().enumerate().any(|(k, ins)| {
                let op = &OPCODES[usize::from(ins.opcode)];
                if op.name == "op_79" {
                    return true;
                }
                if op.operand != Operand::Func {
                    return false;
                }
                match ins.operand {
                    Some(TRIGGER_DISABLE) => true,
                    Some(f) if TRIGGER_SET_ACTIVE.contains(&f) => {
                        k.checked_sub(1).and_then(|at| constant(&code[at])) != Some(1)
                    }
                    _ => false,
                }
            });

        // Map code offset -> instruction index.
        let mut offset_to_idx: HashMap<u32, usize> = HashMap::with_capacity(code.len());
        for (idx, ins) in code.iter().enumerate() {
            offset_to_idx.insert(ins.offset, idx);
        }

        // Identify basic-block leaders: entry points, jump targets, and instructions after terminators.
        let mut is_leader = vec![false; code.len()];
        is_leader[0] = true;
        for &e in &worker.entries {
            if let Some(&idx) = offset_to_idx.get(&e) {
                is_leader[idx] = true;
            }
        }
        for &lbl in &worker.labels {
            if let Some(&idx) = offset_to_idx.get(&lbl) {
                is_leader[idx] = true;
            }
        }
        for (idx, ins) in code.iter().enumerate() {
            let name = OPCODES[usize::from(ins.opcode)].name;
            let terminator = matches!(
                name,
                "jmp"
                    | "jnz"
                    | "jz"
                    | "popa_jmp"
                    | "popa_jnz"
                    | "popa_jz"
                    | "end"
                    | "endp"
                    | "end_1"
                    | "endp_1"
                    | "ret"
                    | "op_54"
            );
            if terminator && idx + 1 < code.len() {
                is_leader[idx + 1] = true;
            }
        }

        let mut block_starts: Vec<usize> = Vec::new();
        let mut idx_to_block = vec![0usize; code.len()];
        for (idx, &lead) in is_leader.iter().enumerate() {
            if lead {
                block_starts.push(idx);
            }
            idx_to_block[idx] = block_starts.len().saturating_sub(1);
        }
        let block_count = block_starts.len();

        // Precompute each block's end index, contained constant map changes, and outgoing edges.
        let mut blocks: Vec<BlockInfo> = Vec::with_capacity(block_count);
        for b in 0..block_count {
            let start = block_starts[b];
            let end = if b + 1 < block_count {
                block_starts[b + 1]
            } else {
                code.len()
            };
            let mut map_changes = Vec::new();
            let mut stack: Vec<SymVal> = Vec::new();
            let mut reg_a = SymVal::Unknown;
            let mut reg_b = SymVal::Unknown;
            let mut reg_i = [
                SymVal::Unknown,
                SymVal::Unknown,
                SymVal::Unknown,
                SymVal::Unknown,
            ];
            let mut term = BlockTerm::Fallthrough((b + 1 < block_count).then_some(b + 1));

            for k in start..end {
                let ins = &code[k];
                let name = OPCODES[usize::from(ins.opcode)].name;
                if OPCODES[usize::from(ins.opcode)].operand == Operand::Func
                    && ins.operand.is_some_and(|f| MAP_CHANGES.contains(&f))
                    && k >= 2
                    && let (Some(map), Some(ent)) = (constant(&code[k - 2]), constant(&code[k - 1]))
                    && let (Ok(map), Ok(_ent)) = (u16::try_from(map), u8::try_from(ent))
                {
                    map_changes.push(map);
                }

                let resolve_label = |operand: Option<u16>| -> Option<usize> {
                    let lbl_idx = usize::from(operand?);
                    let off = *worker.labels.get(lbl_idx)?;
                    offset_to_idx.get(&off).map(|&i| idx_to_block[i])
                };

                if let Some(cmp) = cmp_op_for(name) {
                    let rhs = stack.pop().unwrap_or(SymVal::Unknown);
                    let lhs = stack.pop().unwrap_or(SymVal::Unknown);
                    let res = match (lhs, rhs) {
                        (SymVal::Story, SymVal::Const(c)) => {
                            SymVal::StoryPred(StoryRanges::from_cmp(cmp, c))
                        }
                        (SymVal::Const(c), SymVal::Story) => {
                            SymVal::StoryPred(StoryRanges::from_cmp(cmp.flip(), c))
                        }
                        _ => SymVal::Unknown,
                    };
                    stack.push(res);
                    continue;
                }

                match name {
                    "pushimm" => {
                        let v = ins.operand.map_or(0, |o| i32::from(o.cast_signed()));
                        stack.push(SymVal::Const(v));
                    }
                    "pushc" => {
                        let val = ins
                            .operand
                            .and_then(|o| script.int_const(w, o))
                            .map_or(SymVal::Unknown, SymVal::Const);
                        stack.push(val);
                    }
                    "pushv" => {
                        let val = if story_readable
                            && ins.operand.is_some_and(|v| is_story_var(script, w, v))
                        {
                            SymVal::Story
                        } else {
                            SymVal::Unknown
                        };
                        stack.push(val);
                    }
                    "not" => {
                        let a = stack.pop().unwrap_or(SymVal::Unknown);
                        stack.push(a.not());
                    }
                    "land" => {
                        let b_val = stack.pop().unwrap_or(SymVal::Unknown);
                        let a_val = stack.pop().unwrap_or(SymVal::Unknown);
                        stack.push(SymVal::land(a_val, b_val));
                    }
                    "lor" => {
                        let b_val = stack.pop().unwrap_or(SymVal::Unknown);
                        let a_val = stack.pop().unwrap_or(SymVal::Unknown);
                        stack.push(SymVal::lor(a_val, b_val));
                    }
                    "popa" => {
                        reg_a = stack.pop().unwrap_or(SymVal::Unknown);
                    }
                    "pusha" => stack.push(reg_a.clone()),
                    "popb" => {
                        reg_b = stack.pop().unwrap_or(SymVal::Unknown);
                    }
                    "pushb" => stack.push(reg_b.clone()),
                    "popi0" => reg_i[0] = stack.pop().unwrap_or(SymVal::Unknown),
                    "popi1" => reg_i[1] = stack.pop().unwrap_or(SymVal::Unknown),
                    "popi2" => reg_i[2] = stack.pop().unwrap_or(SymVal::Unknown),
                    "popi3" => reg_i[3] = stack.pop().unwrap_or(SymVal::Unknown),
                    "pushi0" => stack.push(reg_i[0].clone()),
                    "pushi1" => stack.push(reg_i[1].clone()),
                    "pushi2" => stack.push(reg_i[2].clone()),
                    "pushi3" => stack.push(reg_i[3].clone()),
                    "popv" | "popv_1" => {
                        let _ = stack.pop();
                        if ins.operand.is_some_and(|v| is_story_var(script, w, v)) {
                            reg_a = SymVal::Unknown;
                            reg_b = SymVal::Unknown;
                            reg_i = [
                                SymVal::Unknown,
                                SymVal::Unknown,
                                SymVal::Unknown,
                                SymVal::Unknown,
                            ];
                        }
                    }
                    "popfacc" | "popf0" | "popf1" | "popf2" | "popf3" | "popf4" | "popf5"
                    | "popf6" | "popf7" | "popf8" | "popf9" => {
                        let _ = stack.pop();
                    }
                    "popva" | "popva_1" | "op_77" | "op_78" => {
                        let _ = stack.pop();
                        let _ = stack.pop();
                    }
                    "op_39" | "op_3a" | "op_3b" | "op_79" => {
                        let _ = stack.pop();
                        let _ = stack.pop();
                        let _ = stack.pop();
                    }
                    "or" | "xor" | "and" | "btst" | "btstn" | "shl" | "sar" | "add" | "sub"
                    | "mul" | "div" | "mod" | "op_7a" => {
                        let _ = stack.pop();
                        let _ = stack.pop();
                        stack.push(SymVal::Unknown);
                    }
                    "neg" | "bnot" | "pushva" | "pushvref" => {
                        let _ = stack.pop();
                        stack.push(SymVal::Unknown);
                    }
                    "pushfc" | "pushfacc" | "pushg" | "op_2b" | "pushf0" | "pushf1" | "pushf2"
                    | "pushf3" | "pushf4" | "pushf5" | "pushf6" | "pushf7" | "pushf8"
                    | "pushf9" => {
                        stack.push(SymVal::Unknown);
                    }
                    "func" => {
                        // Native calls pop variable arity and push 1 result.
                        stack.clear();
                        stack.push(SymVal::Unknown);
                    }
                    "func_facc" => {
                        stack.clear();
                    }
                    "jmp" => {
                        term = BlockTerm::Jump(resolve_label(ins.operand));
                    }
                    "popa_jmp" => {
                        reg_a = stack.pop().unwrap_or(SymVal::Unknown);
                        term = BlockTerm::Jump(resolve_label(ins.operand));
                    }
                    "jz" => {
                        term = BlockTerm::Branch {
                            taken: resolve_label(ins.operand),
                            fallthrough: (b + 1 < block_count).then_some(b + 1),
                            jump_if_zero: true,
                            cond: reg_a.clone(),
                        };
                    }
                    "jnz" => {
                        term = BlockTerm::Branch {
                            taken: resolve_label(ins.operand),
                            fallthrough: (b + 1 < block_count).then_some(b + 1),
                            jump_if_zero: false,
                            cond: reg_a.clone(),
                        };
                    }
                    "popa_jz" => {
                        reg_a = stack.pop().unwrap_or(SymVal::Unknown);
                        term = BlockTerm::Branch {
                            taken: resolve_label(ins.operand),
                            fallthrough: (b + 1 < block_count).then_some(b + 1),
                            jump_if_zero: true,
                            cond: reg_a.clone(),
                        };
                    }
                    "popa_jnz" => {
                        reg_a = stack.pop().unwrap_or(SymVal::Unknown);
                        term = BlockTerm::Branch {
                            taken: resolve_label(ins.operand),
                            fallthrough: (b + 1 < block_count).then_some(b + 1),
                            jump_if_zero: false,
                            cond: reg_a.clone(),
                        };
                    }
                    "call" => {
                        // Subroutine call can mutate stack and registers arbitrarily.
                        stack.clear();
                        reg_a = SymVal::Unknown;
                        reg_b = SymVal::Unknown;
                        reg_i = [
                            SymVal::Unknown,
                            SymVal::Unknown,
                            SymVal::Unknown,
                            SymVal::Unknown,
                        ];
                    }
                    "end" | "endp" | "end_1" | "endp_1" | "ret" | "op_54" => {
                        term = BlockTerm::Stop;
                    }
                    "nop" => {}
                    _ => {
                        // Conservatively reset operand stack on unhandled opcodes (e.g., req*/reqw*/reqe*)
                        // so a preceding value can never misalign into a later comparison or branch.
                        stack.clear();
                    }
                }
            }
            blocks.push(BlockInfo { map_changes, term });
        }

        // Check whether this worker's init entry (entries[0]) has any conditional branch.
        // If so, secondary entries (touch/cross/talk) may only be armed conditionally, so we must
        // not assume they are unconditionally open.
        let init_has_branch = worker
            .entries
            .first()
            .and_then(|e| offset_to_idx.get(e).map(|&i| idx_to_block[i]))
            .is_some_and(|b0| has_reachable_branch(&blocks, b0));

        // Run monotone forward dataflow from every entry point of this worker.
        let mut states: Vec<Option<PathState>> = vec![None; block_count];
        let mut queue: VecDeque<usize> = VecDeque::new();
        for (entry_idx, entry_off) in worker.entries.iter().enumerate() {
            let Some(&ins_idx) = offset_to_idx.get(entry_off) else {
                continue;
            };
            let eb = idx_to_block[ins_idx];
            // Entries 0 (init) and 1 (main) run when the room loads. Higher entries run only
            // when asked: a trigger (types 1-3, 5, 6) whose state this worker or another may
            // change, or a request (`req*`, also with arguments that aren't constants), so
            // they are open only for an always-armed trigger nobody requests.
            let trigger_kind = matches!(worker.kind, 1 | 2 | 3 | 5 | 6);
            // Type 0 (function workers) run only through another worker's `call`.
            let seed = if worker.kind == 0 {
                PathState::guarded()
            } else if entry_idx <= 1 && !(entry_idx == 1 && init_has_branch) {
                PathState::entry()
            } else if !trigger_kind
                || init_has_branch
                || trigger_switchable
                || requested_entries.contains(&(w, entry_idx))
            {
                PathState::guarded()
            } else {
                PathState::entry()
            };
            match &mut states[eb] {
                None => {
                    states[eb] = Some(seed);
                    queue.push_back(eb);
                }
                Some(existing) => {
                    if existing.join_in_place(&seed) {
                        queue.push_back(eb);
                    }
                }
            }
        }

        let mut steps = 0usize;
        let mut overflowed = false;
        while let Some(b) = queue.pop_front() {
            steps += 1;
            if steps > MAX_CFG_STEPS {
                overflowed = true;
                break;
            }
            let Some(st) = states[b].clone() else {
                continue;
            };
            let mut propagate = |target: Option<usize>, next: PathState| {
                let Some(t) = target else { return };
                if next.is_empty() {
                    return;
                }
                match &mut states[t] {
                    None => {
                        states[t] = Some(next);
                        queue.push_back(t);
                    }
                    Some(existing) => {
                        if existing.join_in_place(&next) {
                            queue.push_back(t);
                        }
                    }
                }
            };

            match &blocks[b].term {
                BlockTerm::Fallthrough(next) | BlockTerm::Jump(next) => {
                    propagate(*next, st);
                }
                BlockTerm::Branch {
                    taken,
                    fallthrough,
                    jump_if_zero,
                    cond,
                } => {
                    let (t_filter, t_other, f_filter, f_other) = cond.branch_effects();
                    let true_st = st.refine(t_filter.as_ref(), t_other);
                    let false_st = st.refine(f_filter.as_ref(), f_other);
                    if *jump_if_zero {
                        propagate(*taken, false_st);
                        propagate(*fallthrough, true_st);
                    } else {
                        propagate(*taken, true_st);
                        propagate(*fallthrough, false_st);
                    }
                }
                BlockTerm::Stop => {}
            }
        }

        // Collect conditions at every constant-argument map-change block.
        for (b, info) in blocks.iter().enumerate() {
            if info.map_changes.is_empty() {
                continue;
            }
            let cond = if overflowed {
                ExitCondition::unknown()
            } else if let Some(st) = &states[b] {
                ExitCondition {
                    open: st.open.clone(),
                    possible: st.possible.clone(),
                }
            } else {
                // Dead / unreachable from any declared entry point: treat conservatively as unknown.
                ExitCondition::unknown()
            };
            for &map in &info.map_changes {
                out.entry(map)
                    .and_modify(|cur| *cur = cur.join(&cond))
                    .or_insert_with(|| cond.clone());
            }
        }
    }

    out
}

/// The level a map's event most likely shows: an event name `bsil0200` is
/// map `bsil02` of area `bsil` (`/map/bsil/bsil02/`, the scene's level name).
/// `None` for a name too short to hold one.
#[must_use]
pub fn event_level(event: &str) -> Option<String> {
    let e = event.trim().to_ascii_lowercase();
    if e.len() < 6 || !e.is_char_boundary(6) || !e.chars().all(|c| c.is_ascii_alphanumeric()) {
        return None;
    }
    Some(format!("/map/{}/{}/", &e[..4], &e[..6]))
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Builds a minimal valid `ffx_script::Script` with one worker for unit tests.
    fn build_single_worker_script(
        vars: &[(u32, u16)],
        int_consts: &[i32],
        instrs: &[ffx_script::Instr],
        entry_indices: &[usize],
        label_indices: &[usize],
    ) -> ffx_script::Script {
        build_worker_script(4, vars, int_consts, instrs, entry_indices, label_indices)
    }

    /// As [`build_single_worker_script`], with the worker type (`kind`) given.
    fn build_worker_script(
        kind: u16,
        vars: &[(u32, u16)],
        int_consts: &[i32],
        instrs: &[ffx_script::Instr],
        entry_indices: &[usize],
        label_indices: &[usize],
    ) -> ffx_script::Script {
        let mut code = Vec::new();
        let mut offsets = Vec::with_capacity(instrs.len());
        for ins in instrs {
            offsets.push(u32::try_from(code.len()).unwrap());
            ins.encode(&mut code);
        }
        let code_len = u32::try_from(code.len()).unwrap();

        // Layout:
        // 0x00..0x3c: block header (1 worker pointer at 0x38)
        // 0x40..0x74: worker header (0x34 bytes)
        // followed by var table, int_const table, entries table, labels table, then code.
        let mut buf = vec![0u8; 0x74];
        let write_u16 =
            |b: &mut [u8], at: usize, v: u16| b[at..at + 2].copy_from_slice(&v.to_le_bytes());
        let write_u32 =
            |b: &mut [u8], at: usize, v: u32| b[at..at + 4].copy_from_slice(&v.to_le_bytes());

        let var_off = u32::try_from(buf.len()).unwrap();
        for &(loc, arr_len) in vars {
            buf.extend_from_slice(&loc.to_le_bytes());
            buf.extend_from_slice(&arr_len.to_le_bytes());
            buf.extend_from_slice(&0u16.to_le_bytes());
        }
        let int_off = u32::try_from(buf.len()).unwrap();
        for &c in int_consts {
            buf.extend_from_slice(&c.to_le_bytes());
        }
        let entry_off = u32::try_from(buf.len()).unwrap();
        for &ei in entry_indices {
            buf.extend_from_slice(&offsets[ei].to_le_bytes());
        }
        let label_off = u32::try_from(buf.len()).unwrap();
        for &li in label_indices {
            buf.extend_from_slice(&offsets[li].to_le_bytes());
        }
        let code_off = u32::try_from(buf.len()).unwrap();
        buf.extend_from_slice(&code);
        let total_len = u32::try_from(buf.len()).unwrap();

        write_u32(&mut buf, 0x00, code_len);
        write_u32(&mut buf, 0x10, total_len);
        write_u32(&mut buf, 0x30, code_off);
        write_u16(&mut buf, 0x34, 1);
        write_u32(&mut buf, 0x38, 0x40);

        let wh = 0x40;
        write_u16(&mut buf, wh, kind);
        write_u16(&mut buf, wh + 0x02, u16::try_from(vars.len()).unwrap());
        write_u16(
            &mut buf,
            wh + 0x04,
            u16::try_from(int_consts.len()).unwrap(),
        );
        write_u16(
            &mut buf,
            wh + 0x08,
            u16::try_from(entry_indices.len()).unwrap(),
        );
        write_u16(
            &mut buf,
            wh + 0x0a,
            u16::try_from(label_indices.len()).unwrap(),
        );
        write_u32(&mut buf, wh + 0x14, var_off);
        write_u32(&mut buf, wh + 0x18, int_off);
        write_u32(&mut buf, wh + 0x20, entry_off);
        write_u32(&mut buf, wh + 0x24, label_off);

        ffx_script::Script::parse(buf).expect("valid synthetic script")
    }

    /// `story_progress` as the game declares it: a `u16` (type 2) at storage 0, offset `0x0a00`.
    const STORY_U16: u32 = (2 << 28) | STORY_PROGRESS_OFFSET;

    fn ins(name: &str, operand: Option<u16>) -> ffx_script::Instr {
        ffx_script::Instr {
            offset: 0,
            opcode: ffx_script::opcode::by_name(name).expect(name),
            operand,
        }
    }

    #[test]
    fn event_names_from_the_table() {
        // two entries: offsets 16 and 25
        let mut f = Vec::new();
        for (o, x) in [(16u32, 0u32), (25, 0)] {
            f.extend(o.to_le_bytes());
            f.extend(x.to_le_bytes());
        }
        f.extend(b"bsil0000\0bsil0200\0");
        assert_eq!(event_names(&f), ["bsil0000", "bsil0200"]);
        assert_eq!(event_names(&[]), Vec::<String>::new());
    }

    #[test]
    fn levels_of_event_names() {
        assert_eq!(
            event_level("bsil0200").as_deref(),
            Some("/map/bsil/bsil02/")
        );
        assert_eq!(
            event_level("KAMI0100").as_deref(),
            Some("/map/kami/kami01/")
        );
        assert_eq!(event_level("abc"), None);
    }

    #[test]
    fn story_ranges_algebra_handles_bounds_and_complements() {
        let lt200 = StoryRanges::from_cmp(CmpOp::Lt, 200);
        assert_eq!(lt200.intervals(), &[(0, 199)]);
        assert!(lt200.contains(0));
        assert!(lt200.contains(199));
        assert!(!lt200.contains(200));

        let ge100 = StoryRanges::from_cmp(CmpOp::Ge, 100);
        let mid = lt200.intersect(&ge100);
        assert_eq!(mid.intervals(), &[(100, 199)]);
        assert_eq!(mid.complement().intervals(), &[(0, 99), (200, u16::MAX)]);
        assert!(mid.union(&mid.complement()).is_all());

        let ne50 = StoryRanges::from_cmp(CmpOp::Ne, 50);
        assert_eq!(ne50.intervals(), &[(0, 49), (51, u16::MAX)]);
    }

    #[test]
    fn exit_conditions_extract_always_story_partial_and_unknown() {
        // Var 0: story_progress (storage 0, offset 0x0a00); Var 1: some other save flag (storage 0, offset 0x0200).
        let vars = [(STORY_U16, 1), (0x0200, 1)];
        let instrs = [
            // Entry 0 (idx 0): unconditional map change to 17
            ins("pushimm", Some(17)),
            ins("pushimm", Some(0)),
            ins("func", Some(0x0011)),
            ins("end", None),
            // Entry 1 (idx 4): if story >= 100 && story < 200 -> map 45
            ins("pushv", Some(0)),
            ins("pushimm", Some(100)),
            ins("ge", None),
            ins("pushv", Some(0)),
            ins("pushimm", Some(200)),
            ins("lt", None),
            ins("land", None),
            ins("popa_jz", Some(0)), // label 0 -> idx 15 (end)
            ins("pushimm", Some(45)),
            ins("pushimm", Some(1)),
            ins("func", Some(0x0011)),
            ins("end", None),
            // Entry 2 (idx 16): if story >= 300 && other_flag != 0 -> map 77 (story_partial)
            ins("pushv", Some(0)),
            ins("pushimm", Some(300)),
            ins("ge", None),
            ins("pushv", Some(1)),
            ins("pushimm", Some(0)),
            ins("ne", None),
            ins("land", None),
            ins("popa_jz", Some(1)), // label 1 -> idx 27 (end)
            ins("pushimm", Some(77)),
            ins("pushimm", Some(0)),
            ins("func", Some(0x0011)),
            ins("end", None),
            // Entry 3 (idx 28): if other_flag == 1 -> map 88 (unknown)
            ins("pushv", Some(1)),
            ins("pushimm", Some(1)),
            ins("eq", None),
            ins("popa_jz", Some(2)), // label 2 -> idx 35 (end)
            ins("pushimm", Some(88)),
            ins("pushimm", Some(0)),
            ins("func", Some(0x0011)),
            ins("end", None),
        ];
        let script =
            build_single_worker_script(&vars, &[], &instrs, &[0, 4, 16, 28], &[15, 27, 35]);
        let conds = exit_conditions(&script);

        assert_eq!(conds[&17].kind_name(), "always");
        assert!(conds[&17].open.is_all());

        assert_eq!(conds[&45].kind_name(), "story");
        assert_eq!(conds[&45].open.intervals(), &[(100, 199)]);
        assert_eq!(conds[&45].possible.intervals(), &[(100, 199)]);

        assert_eq!(conds[&77].kind_name(), "story_partial");
        assert!(conds[&77].open.is_empty());
        assert_eq!(conds[&77].possible.intervals(), &[(300, u16::MAX)]);

        assert_eq!(conds[&88].kind_name(), "unknown");
        assert!(conds[&88].open.is_empty());
        assert!(conds[&88].possible.is_all());
    }

    #[test]
    fn branched_init_req_entries_and_unhandled_opcodes_never_overclaim_always() {
        let op = |name: &str| {
            u8::try_from(OPCODES.iter().position(|o| o.name == name).unwrap()).unwrap()
        };
        let ins = |name: &str, operand: Option<u16>| ffx_script::Instr {
            offset: 0,
            opcode: op(name),
            operand,
        };
        let vars = [(STORY_U16, 1), (0x0100, 1)];
        let instrs = [
            // Entry 0 (init, idx 0): branches on other_flag (e.g. conditionally enables trigger)
            ins("pushv", Some(1)),
            ins("pushimm", Some(1)),
            ins("eq", None),
            ins("popa_jz", Some(0)), // label 0 -> idx 5 (end)
            ins("nop", None),
            ins("end", None),
            // Entry 1 (touch, idx 6): unconditional map change to 19 -> must NOT claim "always"
            // because init branched.
            ins("pushimm", Some(19)),
            ins("pushimm", Some(0)),
            ins("func", Some(0x0011)),
            ins("end", None),
            // Entry 2 (idx 10): story >= 500 -> map 20; still proves locked for <500 via story_partial
            // while never claiming open since init branched.
            ins("pushv", Some(0)),
            ins("pushimm", Some(500)),
            ins("ge", None),
            ins("popa_jz", Some(1)), // label 1 -> idx 17 (end)
            ins("pushimm", Some(20)),
            ins("pushimm", Some(0)),
            ins("func", Some(0x0011)),
            ins("end", None),
            // Entry 3 (idx 18): push story, then req0 (unhandled stack opcode), then eq -> must NOT
            // falsely associate the stale story value with the branch!
            ins("pushv", Some(0)),
            ins("pushimm", Some(0)),
            ins("pushimm", Some(1)),
            ins("req0", None),
            ins("pushimm", Some(10)),
            ins("eq", None),
            ins("popa_jz", Some(2)), // label 2 -> idx 28 (end)
            ins("pushimm", Some(21)),
            ins("pushimm", Some(0)),
            ins("func", Some(0x0011)),
            ins("end", None),
        ];
        let script = build_single_worker_script(&vars, &[], &instrs, &[0, 6, 10, 18], &[5, 17, 28]);
        let conds = exit_conditions(&script);

        assert_eq!(conds[&19].kind_name(), "unknown");
        assert!(conds[&19].open.is_empty());

        assert_eq!(conds[&20].kind_name(), "story_partial");
        assert!(conds[&20].open.is_empty());
        assert_eq!(conds[&20].possible.intervals(), &[(500, u16::MAX)]);

        assert_eq!(conds[&21].kind_name(), "unknown");
        assert!(conds[&21].open.is_empty());
        assert!(conds[&21].possible.is_all());
    }

    /// Review of B137: an exit is open only when nothing the scan can't see may stop it.
    #[test]
    fn switchable_triggers_story_writes_and_function_workers_are_never_open() {
        // Entry 0 (init, idx 0): end. Entry 1 (main, idx 1): end.
        // Entry 2 (touch, idx 2): story >= 100 -> map 30, else map 31.
        let touch = |extra: &[ffx_script::Instr]| {
            let mut v = vec![ins("end", None), ins("end", None)];
            v.extend_from_slice(extra);
            v.extend([
                ins("pushv", Some(0)),
                ins("pushimm", Some(100)),
                ins("ge", None),
                ins("popa_jz", Some(0)),
                ins("pushimm", Some(30)),
                ins("pushimm", Some(0)),
                ins("func", Some(0x0011)),
                ins("end", None),
                ins("pushimm", Some(31)), // label 0
                ins("pushimm", Some(0)),
                ins("func", Some(0x0011)),
                ins("end", None),
            ]);
            v
        };
        let vars = [(STORY_U16, 1)];

        // A line trigger nothing switches off: the story guard decides.
        let plain = touch(&[]);
        let label = plain.len() - 4;
        let c = exit_conditions(&build_worker_script(
            2,
            &vars,
            &[],
            &plain,
            &[0, 1, 2],
            &[label],
        ));
        assert_eq!(c[&30].kind_name(), "story");
        assert_eq!(c[&30].open.intervals(), &[(100, u16::MAX)]);
        assert_eq!(c[&31].kind_name(), "story");

        // The same trigger switching itself off (0x0056 with 0): never open, story bounds kept.
        let off = touch(&[ins("pushimm", Some(0)), ins("func", Some(0x0056))]);
        let label = off.len() - 4;
        let c = exit_conditions(&build_worker_script(
            2,
            &vars,
            &[],
            &off,
            &[0, 1, 2],
            &[label],
        ));
        assert_eq!(c[&30].kind_name(), "story_partial");
        assert!(c[&30].open.is_empty());
        assert_eq!(c[&30].possible.intervals(), &[(100, u16::MAX)]);

        // A worker that writes story_progress: its own checks may test its write.
        let mut writes = touch(&[]);
        writes.extend([
            ins("pushimm", Some(5)),
            ins("popv", Some(0)),
            ins("end", None),
        ]);
        let label = writes.len() - 7;
        let c = exit_conditions(&build_worker_script(
            2,
            &vars,
            &[],
            &writes,
            &[0, 1, 2],
            &[label],
        ));
        assert_eq!(c[&30].kind_name(), "unknown");
        assert_eq!(c[&31].kind_name(), "unknown");

        // A function worker (type 0) runs only through `call`: never open.
        let f = [
            ins("pushimm", Some(40)),
            ins("pushimm", Some(0)),
            ins("func", Some(0x0011)),
            ins("end", None),
        ];
        let c = exit_conditions(&build_worker_script(0, &vars, &[], &f, &[0], &[]));
        assert_eq!(c[&40].kind_name(), "unknown");

        // A logic worker's (type 4) entry 2 runs only on request: never open.
        let l = [
            ins("end", None),
            ins("end", None),
            ins("pushimm", Some(41)),
            ins("pushimm", Some(0)),
            ins("func", Some(0x0011)),
            ins("end", None),
        ];
        let c = exit_conditions(&build_worker_script(4, &vars, &[], &l, &[0, 1, 2], &[]));
        assert_eq!(c[&41].kind_name(), "unknown");
    }
}
