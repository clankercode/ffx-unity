// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B445, room-flags): the running room's save-byte flags that open, close, move or hide its map objects.

//! Room flags: the `g_SaveData` bytes a room's event script tests before it moves, opens, closes, hides or
//! blocks something (gates, doors, lifts, walk-mesh switches, triggers).
//!
//! Event scripts keep room progress in storage 0 variables, which live in the save block at
//! `g_SaveData + 0x1ec + offset` (`docs/formats/save.md`). Some are set once and never cleared in that room: Via
//! Purifico (`bvyt0900`, map 198) slams its first gate (worker 21, map group 8) when the player crosses line sensor
//! 65, sets `v9` (`save + 0x1f8`) to 1, and from then on worker 21 (map group 8) places the gate closed
//! (`SetPos y -0.1`, `IdSetMapTable(48, 1)`) every time the room loads. A player warped back to entrance 0 (B66
//! room warp) is then outside a gate the game never reopens. That is the game's own state, not an FFXU write; this
//! module finds every such flag in any room so a cheat page can show and set it.
//!
//! [`scan`] reads a script: for every scalar byte variable in storage 0 it records the blocks guarded by a test of
//! that variable against a constant (`pushv vN; push K; eq|ne; popa_jz|popa_jnz L`, or `pushv vN; popa_jz L`) that
//! call a "door" native ([`DOOR_NATIVES`]), and every `push K; popv vN` that writes it. A flag is listed when at
//! least one guarded block has a door effect and no other room's script uses the byte ([`SHARED_STORY_BYTES`]:
//! story counters such as Mi'ihen's are left out). Edits are limited to listed flags ([`find`]).

use std::collections::BTreeMap;
use std::ops::Range;
use std::sync::{Arc, Mutex, OnceLock, PoisonError};

use ffx_script::opcode::by_name;
use ffx_script::vm::ctrl;
use ffx_script::{Instr, Script};
use serde_json::{Value, json};

use crate::battle::Source;

/// Storage 0 starts at `g_SaveData + 0x1ec` (`docs/formats/save.md`, "Script variables").
pub const STORAGE0_IN_SAVE: u32 = 0x1ec;
/// `g_AtelCtrlWorks[0]`: the field event's ctrl work.
const CTRL_WORK0: u32 = 0x0132_5ba0;
/// `g_EventName`: the running event's name (NUL-terminated ASCII).
const EVENT_NAME: u32 = 0x023c_bc60;
/// Save block `+0x0c`: the entrance the player came in by (`TkSetEventJump`).
pub const SAVE_ENTRANCE: u32 = 0x0c;
/// Block header: `+0x00` code length, `+0x10` header length, `+0x30` code start.
const BLOCK_CODE_LEN: u32 = 0x00;
const BLOCK_HDR_LEN: u32 = 0x10;
const BLOCK_CODE: u32 = 0x30;
/// Never read more than this from a live script block.
const MAX_BLOCK_BYTES: u32 = 4 * 1024 * 1024;
/// Variable types the edit may write: 0 `u8`, 1 `i8` (`AtelGetRealVarAdrs`).
const BYTE_TYPES: [u32; 2] = [0, 1];
/// `Native_0004_WorkerSetType4(id)`: binds a worker to map group `id` (the meshes' `m_groupID`).
const NATIVE_MAP_OBJECT: u16 = 0x0004;

/// Natives whose call under a flag test makes the flag a room flag: they move, open, close, hide or block things.
pub const DOOR_NATIVES: &[(u16, &str)] = &[
    (0x0012, "SetPosXZ"),
    (0x0015, "MoveSetTarget"),
    (0x0034, "EnableTrigger"),
    (0x0035, "DisableTrigger"),
    (0x0056, "TriggerSetActive"),
    (0x005c, "TriggerSetActive2"),
    (0x0125, "SetPosXZ"),
    (0x0126, "SetPos"),
    (0x0132, "WorkerTriggerSetActive"),
    (0x0133, "WorkerTriggerSetActive"),
    (0x4017, "IdSetMapTable"),
    (0x5008, "ChrHide"),
    (0x500f, "ChrSetBodyHit"),
];

fn door_native(id: u16) -> Option<&'static str> {
    DOOR_NATIVES.iter().find(|(n, _)| *n == id).map(|(_, name)| *name)
}

/// What a scanner needs from a script, so the rules are unit-tested on hand-built workers.
pub trait ScriptView {
    fn worker_count(&self) -> usize;
    fn worker_kind(&self, w: usize) -> u16;
    /// The worker's whole code, decoded.
    fn code(&self, w: usize) -> Option<Vec<Instr>>;
    /// Entry 0's code range (up to the next entry).
    fn entry0(&self, w: usize) -> Option<Range<u32>>;
    /// Jump label `i` as a code offset.
    fn label(&self, w: usize, i: u16) -> Option<u32>;
    /// Variable `i`'s location word and array length.
    fn variable(&self, w: usize, i: u16) -> Option<(u32, u16)>;
    fn int_const(&self, w: usize, i: u16) -> Option<i32>;
}

impl ScriptView for Script {
    fn worker_count(&self) -> usize {
        self.workers().len()
    }
    fn worker_kind(&self, w: usize) -> u16 {
        self.workers().get(w).map_or(u16::MAX, |x| x.kind)
    }
    fn code(&self, w: usize) -> Option<Vec<Instr>> {
        self.decode(self.workers().get(w)?.range.clone()).ok()
    }
    fn entry0(&self, w: usize) -> Option<Range<u32>> {
        let wk = self.workers().get(w)?;
        let e0 = *wk.entries.first()?;
        let end = wk.entries.iter().copied().filter(|&e| e > e0).min().unwrap_or(wk.range.end);
        Some(e0..end)
    }
    fn label(&self, w: usize, i: u16) -> Option<u32> {
        self.workers().get(w)?.labels.get(usize::from(i)).copied()
    }
    fn variable(&self, w: usize, i: u16) -> Option<(u32, u16)> {
        Script::variable(self, w, i)
    }
    fn int_const(&self, w: usize, i: u16) -> Option<i32> {
        Script::int_const(self, w, i)
    }
}

struct Ops {
    pushv: u8,
    popv: u8,
    popv_1: u8,
    pushimm: u8,
    pushc: u8,
    eq: u8,
    ne: u8,
    popa_jz: u8,
    popa_jnz: u8,
    func: u8,
    func_facc: u8,
}

fn ops() -> &'static Ops {
    static OPS: OnceLock<Ops> = OnceLock::new();
    OPS.get_or_init(|| {
        let o = |n: &str| by_name(n).unwrap_or(0x7f);
        Ops {
            pushv: o("pushv"),
            popv: o("popv"),
            popv_1: o("popv_1"),
            pushimm: o("pushimm"),
            pushc: o("pushc"),
            eq: o("eq"),
            ne: o("ne"),
            popa_jz: o("popa_jz"),
            popa_jnz: o("popa_jnz"),
            func: o("func"),
            func_facc: o("func_facc"),
        }
    })
}

/// A test that guards a block: the block runs when the flag `==` or `!=` `value`.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Reader {
    pub worker: u16,
    pub kind: u16,
    /// The map group the worker is bound to (`WorkerSetType4` in entry 0; the meshes' `m_groupID`).
    pub object: Option<i32>,
    pub equal: bool,
    pub value: i32,
    /// Door natives called in the guarded block, in order, without repeats (`IdSetMapTable` with its arguments).
    pub effects: Vec<String>,
}

/// A `push K; popv` (or a computed store, `value: None`) into the flag.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Writer {
    pub worker: u16,
    pub kind: u16,
    pub value: Option<i32>,
}

/// One save byte a room's script tests before a door effect.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct RoomFlag {
    /// Offset in `g_SaveData` (`0x1ec` + the variable's storage 0 offset).
    pub save_offset: u32,
    /// Storage 0 offset (what the script's variable table holds).
    pub var_offset: u32,
    pub signed: bool,
    pub readers: Vec<Reader>,
    pub writers: Vec<Writer>,
}

impl RoomFlag {
    /// Set in this room and never cleared here: once set, only an edit puts it back.
    #[must_use]
    pub fn one_way(&self) -> bool {
        !self.writers.is_empty() && self.writers.iter().all(|w| w.value.is_some_and(|v| v != 0))
    }

    /// The values the room's script compares or stores, plus 0, sorted: the choices a page offers.
    #[must_use]
    pub fn values(&self) -> Vec<i32> {
        let mut v: Vec<i32> = std::iter::once(0)
            .chain(self.readers.iter().map(|r| r.value))
            .chain(self.writers.iter().filter_map(|w| w.value))
            .filter(|v| (-128..=255).contains(v))
            .collect();
        v.sort_unstable();
        v.dedup();
        v
    }

    /// A short name: the map groups it moves (`WorkerSetType4(id)` binds a worker to map group `id`, the meshes'
    /// `m_groupID`, not their object id), else the workers that test it.
    #[must_use]
    pub fn label(&self) -> String {
        let mut objects: Vec<i32> = self.readers.iter().filter(|r| !r.effects.is_empty()).filter_map(|r| r.object).collect();
        objects.sort_unstable();
        objects.dedup();
        if !objects.is_empty() {
            let list: Vec<String> = objects.iter().map(i32::to_string).collect();
            return format!("{} {}", if objects.len() == 1 { "Map group" } else { "Map groups" }, list.join(", "));
        }
        let mut workers: Vec<u16> = self.readers.iter().filter(|r| !r.effects.is_empty()).map(|r| r.worker).collect();
        workers.sort_unstable();
        workers.dedup();
        let list: Vec<String> = workers.iter().map(|w| format!("w{w}")).collect();
        format!("Switch ({})", list.join(", "))
    }
}

fn int_of(s: &impl ScriptView, w: usize, i: &Instr) -> Option<i32> {
    let o = ops();
    if i.opcode == o.pushimm {
        Some(i32::from(i.operand?.cast_signed()))
    } else if i.opcode == o.pushc {
        s.int_const(w, i.operand?)
    } else {
        None
    }
}

fn native_of(i: &Instr) -> Option<u16> {
    let o = ops();
    (i.opcode == o.func || i.opcode == o.func_facc).then_some(i.operand).flatten()
}

/// The storage 0 scalar byte variable `pushv`/`popv` operand `var` names, as `(storage 0 offset, signed)`.
fn byte_flag(s: &impl ScriptView, w: usize, var: u16) -> Option<(u32, bool)> {
    let (word, _len) = s.variable(w, var)?;
    let kind = word >> 28;
    let storage = (word >> 25) & 7;
    let array = word & (1 << 24) != 0;
    (storage == 0 && !array && BYTE_TYPES.contains(&kind)).then_some((word & 0x00ff_ffff, kind == 1))
}

fn map_object(s: &impl ScriptView, w: usize) -> Option<i32> {
    let range = s.entry0(w)?;
    let code = s.code(w)?;
    let e0: Vec<&Instr> = code.iter().filter(|i| range.contains(&i.offset)).collect();
    e0.windows(2)
        .find(|p| native_of(p[1]) == Some(NATIVE_MAP_OBJECT))
        .and_then(|p| int_of(s, w, p[0]))
}

/// Storage 0 offsets that a room's scan would list but that other rooms' scripts also read or write: story
/// counters and story flags such as Mi'ihen's `+0x99` (save + 0x285, set 1-8 across Mi'ihen, Mushroom Rock and
/// Djose), Bikanel's `+0xa97`/`+0xa98` and Macalania's `+0x131`. Setting one here could break the story in those
/// rooms, so [`scan`] leaves them out and no edit can reach them. The game-gated census
/// `shared_story_bytes_match_every_shipped_script` rebuilds this list from every room script.
pub const SHARED_STORY_BYTES: &[u32] = &[0x99, 0x131, 0xa11, 0xa31, 0xa3d, 0xa4c, 0xa97, 0xa98];

/// True when `save_offset` is one of [`SHARED_STORY_BYTES`].
#[must_use]
pub fn is_shared_story_byte(save_offset: u32) -> bool {
    save_offset.checked_sub(STORAGE0_IN_SAVE).is_some_and(|v| SHARED_STORY_BYTES.contains(&v))
}

/// The room's own door, gate and lift flags, sorted by save offset: [`scan_all`] without the story bytes other
/// rooms share ([`SHARED_STORY_BYTES`]).
#[must_use]
pub fn scan(s: &impl ScriptView) -> Vec<RoomFlag> {
    let mut flags = scan_all(s);
    flags.retain(|f| !SHARED_STORY_BYTES.contains(&f.var_offset));
    flags
}

/// Every flag that guards a door effect in `s`, sorted by save offset, including story bytes other rooms share.
#[must_use]
pub fn scan_all(s: &impl ScriptView) -> Vec<RoomFlag> {
    let o = ops();
    let mut flags: BTreeMap<u32, RoomFlag> = BTreeMap::new();
    let mut flag = |off: u32, signed: bool| -> u32 {
        flags.entry(off).or_insert_with(|| RoomFlag {
            save_offset: STORAGE0_IN_SAVE + off,
            var_offset: off,
            signed,
            readers: Vec::new(),
            writers: Vec::new(),
        });
        off
    };
    let mut readers: Vec<(u32, Reader)> = Vec::new();
    let mut writers: Vec<(u32, Writer)> = Vec::new();
    for w in 0..s.worker_count() {
        let Some(code) = s.code(w) else { continue };
        let kind = s.worker_kind(w);
        let worker = u16::try_from(w).unwrap_or(u16::MAX);
        let mut object = None;
        let mut object_read = false;
        for (at, ins) in code.iter().enumerate() {
            // writers: `push K; popv vN` (computed stores keep `value: None`)
            if ins.opcode == o.popv || ins.opcode == o.popv_1 {
                if let Some((off, signed)) = ins.operand.and_then(|v| byte_flag(s, w, v)) {
                    let value = at.checked_sub(1).and_then(|p| int_of(s, w, &code[p]));
                    writers.push((flag(off, signed), Writer { worker, kind, value }));
                }
                continue;
            }
            if ins.opcode != o.pushv {
                continue;
            }
            let Some((off, signed)) = ins.operand.and_then(|v| byte_flag(s, w, v)) else { continue };
            // `pushv; push K; eq|ne; popa_jz|popa_jnz` or `pushv; popa_jz|popa_jnz` (truthy)
            let (equal_on_true, value, jump_at) = match (code.get(at + 1), code.get(at + 2), code.get(at + 3)) {
                (Some(k), Some(cmp), Some(_)) if int_of(s, w, k).is_some() && (cmp.opcode == o.eq || cmp.opcode == o.ne) => {
                    (cmp.opcode == o.eq, int_of(s, w, k).unwrap_or(0), at + 3)
                }
                (Some(_), _, _) => (false, 0, at + 1),
                _ => continue,
            };
            let Some(jump) = code.get(jump_at) else { continue };
            let taken_when_false = if jump.opcode == o.popa_jz {
                true
            } else if jump.opcode == o.popa_jnz {
                false
            } else {
                continue;
            };
            let Some(target) = jump.operand.and_then(|l| s.label(w, l)) else { continue };
            if target <= jump.offset {
                continue;
            }
            // the block after the jump runs when the test is true (popa_jz) or false (popa_jnz)
            let equal = equal_on_true == taken_when_false;
            let mut effects: Vec<String> = Vec::new();
            let block: Vec<&Instr> = code.iter().filter(|i| i.offset > jump.offset && i.offset < target).collect();
            for (bi, bins) in block.iter().enumerate() {
                let Some(name) = native_of(bins).and_then(door_native) else { continue };
                let text = if name == "IdSetMapTable" && bi >= 2 {
                    match (int_of(s, w, block[bi - 2]), int_of(s, w, block[bi - 1])) {
                        (Some(id), Some(v)) => format!("IdSetMapTable {id}={v}"),
                        _ => name.to_string(),
                    }
                } else {
                    name.to_string()
                };
                if !effects.contains(&text) {
                    effects.push(text);
                }
            }
            if !object_read {
                object = map_object(s, w);
                object_read = true;
            }
            readers.push((flag(off, signed), Reader { worker, kind, object, equal, value, effects }));
        }
    }
    for (off, r) in readers {
        if let Some(f) = flags.get_mut(&off) {
            f.readers.push(r);
        }
    }
    for (off, wr) in writers {
        if let Some(f) = flags.get_mut(&off)
            && !f.writers.contains(&wr)
        {
            f.writers.push(wr);
        }
    }
    flags
        .into_values()
        .filter(|f| f.readers.iter().any(|r| !r.effects.is_empty()))
        .collect()
}

/// The listed flag at `save_offset`, if the scan found it.
#[must_use]
pub fn find(flags: &[RoomFlag], save_offset: u32) -> Option<&RoomFlag> {
    flags.iter().find(|f| f.save_offset == save_offset)
}

fn read_u8(src: &impl Source, at: u32) -> Option<u8> {
    let mut b = [0u8; 1];
    src.read(at, &mut b).then_some(b[0])
}

fn read_u16(src: &impl Source, at: u32) -> Option<u16> {
    let mut b = [0u8; 2];
    src.read(at, &mut b).then(|| u16::from_le_bytes(b))
}

fn read_u32(src: &impl Source, at: u32) -> Option<u32> {
    let mut b = [0u8; 4];
    src.read(at, &mut b).then(|| u32::from_le_bytes(b))
}

fn event_name(src: &impl Source) -> String {
    let mut b = [0u8; 32];
    if !src.read(EVENT_NAME, &mut b) {
        return String::new();
    }
    let end = b.iter().position(|&c| c == 0).unwrap_or(b.len());
    String::from_utf8_lossy(&b[..end]).into_owned()
}

/// The field event's live script block (ctrl work 0) as `(address, length)`.
fn live_block(src: &impl Source) -> Result<(u32, u32), String> {
    let flags = read_u8(src, CTRL_WORK0 + ctrl::FLAGS).ok_or("the event's script is not in memory")?;
    if flags & 1 == 0 {
        return Err("no event script is running".into());
    }
    let block = read_u32(src, CTRL_WORK0 + ctrl::BLOCK).filter(|&b| b != 0).ok_or("no event script is running")?;
    let code_len = read_u32(src, block + BLOCK_CODE_LEN).ok_or("the event's script is not in memory")?;
    let hdr_len = read_u32(src, block + BLOCK_HDR_LEN).ok_or("the event's script is not in memory")?;
    let code = read_u32(src, block + BLOCK_CODE).ok_or("the event's script is not in memory")?;
    let len = hdr_len.max(code.saturating_add(code_len));
    if !(0x38..=MAX_BLOCK_BYTES).contains(&len) {
        return Err(format!("the event's script block length {len:#x} is out of range"));
    }
    Ok((block, len))
}

type CacheKey = (u16, u32, u32);
type Cached = Option<(CacheKey, Arc<Vec<RoomFlag>>)>;

fn cache() -> &'static Mutex<Cached> {
    static CACHE: OnceLock<Mutex<Cached>> = OnceLock::new();
    CACHE.get_or_init(|| Mutex::new(None))
}

/// The running room's flags: `(map, flags)`, scanned once per room script (cached by map, block and length).
///
/// # Errors
/// No field event is running or its block can't be read or parsed.
pub fn current(src: &impl Source) -> Result<(u16, Arc<Vec<RoomFlag>>), String> {
    let map = read_u16(src, crate::save_editor::SAVE_DATA_BASE).ok_or("the game is not running")?;
    let (block, len) = live_block(src)?;
    let key = (map, block, len);
    if let Some((k, flags)) = cache().lock().unwrap_or_else(PoisonError::into_inner).as_ref()
        && *k == key
    {
        return Ok((map, Arc::clone(flags)));
    }
    let mut bytes = vec![0u8; len as usize];
    if !src.read(block, &mut bytes) {
        return Err("the event's script is not in memory".into());
    }
    crate::atel_breaks::mask_breakpoints_in_copy(block, &mut bytes);
    let script = Script::parse(bytes).map_err(|e| format!("the event's script did not parse: {e}"))?;
    let flags = Arc::new(scan(&script));
    *cache().lock().unwrap_or_else(PoisonError::into_inner) = Some((key, Arc::clone(&flags)));
    Ok((map, flags))
}

fn kind_name(kind: u16) -> &'static str {
    crate::atel_view::worker_kind_name(kind, false)
}

/// One flag as JSON, with its current value when `value` is known.
#[must_use]
pub fn flag_json(f: &RoomFlag, value: Option<u8>) -> Value {
    let readers: Vec<Value> = f
        .readers
        .iter()
        .map(|r| {
            json!({
                "worker": r.worker,
                "kind": kind_name(r.kind),
                "object": r.object,
                "when": format!("{} {}", if r.equal { "==" } else { "!=" }, r.value),
                "effects": r.effects,
            })
        })
        .collect();
    let writers: Vec<Value> = f
        .writers
        .iter()
        .map(|w| json!({ "worker": w.worker, "kind": kind_name(w.kind), "value": w.value }))
        .collect();
    let value = value.map(|b| if f.signed { i32::from(b.cast_signed()) } else { i32::from(b) });
    json!({
        "save_offset": f.save_offset,
        "var_offset": f.var_offset,
        "label": f.label(),
        "value": value,
        "values": f.values(),
        "one_way": f.one_way(),
        "readers": readers,
        "writers": writers,
    })
}

/// The `room_flags` save-editor section: `None` with no game loaded, else the room's flags and their values, or
/// `ready: false` with the reason.
#[must_use]
pub fn read_json(src: &impl Source) -> Option<Value> {
    if !crate::save_editor::game_loaded(src) {
        return None;
    }
    let entrance = read_u8(src, crate::save_editor::SAVE_DATA_BASE + SAVE_ENTRANCE);
    let event = event_name(src);
    Some(match current(src) {
        Ok((map, flags)) => {
            let rows: Vec<Value> = flags
                .iter()
                .map(|f| flag_json(f, read_u8(src, crate::save_editor::SAVE_DATA_BASE + f.save_offset)))
                .collect();
            json!({ "ready": true, "map": map, "event": event, "entrance": entrance, "flags": rows })
        }
        Err(reason) => json!({
            "ready": false,
            "map": read_u16(src, crate::save_editor::SAVE_DATA_BASE),
            "event": event,
            "entrance": entrance,
            "reason": reason,
            "flags": [],
        }),
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    /// A hand-built worker: its code (offsets filled in), labels, variable words and integer constants.
    #[derive(Default)]
    struct FakeWorker {
        kind: u16,
        code: Vec<Instr>,
        e0_end: u32,
        labels: Vec<u32>,
    }

    struct Fake {
        workers: Vec<FakeWorker>,
        /// Variable table shared by every worker (as in `bvyt0900`).
        vars: Vec<(u32, u16)>,
    }

    impl ScriptView for Fake {
        fn worker_count(&self) -> usize {
            self.workers.len()
        }
        fn worker_kind(&self, w: usize) -> u16 {
            self.workers[w].kind
        }
        fn code(&self, w: usize) -> Option<Vec<Instr>> {
            Some(self.workers.get(w)?.code.clone())
        }
        fn entry0(&self, w: usize) -> Option<Range<u32>> {
            Some(0..self.workers.get(w)?.e0_end)
        }
        fn label(&self, w: usize, i: u16) -> Option<u32> {
            self.workers.get(w)?.labels.get(usize::from(i)).copied()
        }
        fn variable(&self, _w: usize, i: u16) -> Option<(u32, u16)> {
            self.vars.get(usize::from(i)).copied()
        }
        fn int_const(&self, _w: usize, _i: u16) -> Option<i32> {
            None
        }
    }

    /// Assembles `(mnemonic, operand)` pairs; `label:N` lines mark label `N` at the next instruction.
    fn asm(lines: &[(&str, Option<i32>)]) -> (Vec<Instr>, Vec<u32>) {
        let mut code = Vec::new();
        let mut labels = vec![0u32; 8];
        let mut pc = 0u32;
        for &(m, operand) in lines {
            if let Some(n) = m.strip_prefix("label:") {
                labels[n.parse::<usize>().unwrap()] = pc;
                continue;
            }
            let opcode = by_name(m).unwrap_or_else(|| panic!("no opcode {m}"));
            let operand = operand.map(|v| (v as i16).cast_unsigned());
            let i = Instr { offset: pc, opcode, operand };
            pc += i.len();
            code.push(i);
        }
        (code, labels)
    }

    fn var(storage: u32, kind: u32, off: u32) -> (u32, u16) {
        ((kind << 28) | (storage << 25) | off, 1)
    }

    /// Via Purifico's first two gates and the line sensor that slams the first one, as `bvyt0900` has them.
    fn via_purifico() -> Fake {
        let pushimm = |v: i32| ("pushimm", Some(v));
        // worker 0: gate in map group 8, closed when v1 (storage 0 +0xc) == 1
        let (gate8, gate8_labels) = asm(&[
            pushimm(8),
            ("func_facc", Some(0x0004)),
            pushimm(0),
            pushimm(-40),
            pushimm(0),
            ("func_facc", Some(0x0126)),
            ("pushv", Some(1)),
            pushimm(1),
            ("eq", None),
            ("popa_jz", Some(0)),
            pushimm(0),
            pushimm(0),
            pushimm(0),
            ("func_facc", Some(0x0126)),
            pushimm(48),
            pushimm(1),
            ("func_facc", Some(0x4017)),
            ("label:0", None),
            ("end", None),
        ]);
        // worker 1: gate object 9, opened when v0 (storage 0 +0xb) == 1
        let (gate9, gate9_labels) = asm(&[
            pushimm(9),
            ("func_facc", Some(0x0004)),
            ("end", None),
            ("pushv", Some(0)),
            pushimm(1),
            ("eq", None),
            ("popa_jz", Some(0)),
            pushimm(0),
            pushimm(-40),
            pushimm(0),
            ("func_facc", Some(0x0126)),
            ("label:0", None),
            ("end", None),
        ]);
        // worker 2: line sensor; when v1 != 1 slam the gate and set v1 = 1
        let (sensor, sensor_labels) = asm(&[
            ("func", Some(0x008b)),
            ("pushv", Some(1)),
            pushimm(1),
            ("eq", None),
            ("popa_jnz", Some(0)),
            pushimm(48),
            pushimm(1),
            ("func_facc", Some(0x4017)),
            pushimm(1),
            ("popv", Some(1)),
            ("label:0", None),
            ("end", None),
        ]);
        // worker 3: puzzle solved, v0 = 1; also writes room-local v2 (storage 6) and story v3 (u16)
        let (solve, solve_labels) = asm(&[
            pushimm(1),
            ("popv", Some(0)),
            pushimm(1),
            ("popv", Some(2)),
            pushimm(5),
            ("popv", Some(3)),
            ("end", None),
        ]);
        // worker 4: tests v4 (storage 0 +0x20) but only plays a sound: not a room flag
        let (talk, talk_labels) = asm(&[
            ("pushv", Some(4)),
            ("popa_jz", Some(0)),
            pushimm(1),
            ("func_facc", Some(0x00df)),
            ("label:0", None),
            ("end", None),
        ]);
        let e0 = |code: &[Instr], n: usize| {
            code.get(n).map_or_else(|| code.last().map_or(0, |i| i.offset + i.len()), |i| i.offset)
        };
        Fake {
            workers: vec![
                FakeWorker { kind: 1, e0_end: e0(&gate8, 18), code: gate8, labels: gate8_labels },
                FakeWorker { kind: 1, e0_end: e0(&gate9, 3), code: gate9, labels: gate9_labels },
                FakeWorker { kind: 5, e0_end: 0, code: sensor, labels: sensor_labels },
                FakeWorker { kind: 4, e0_end: 0, code: solve, labels: solve_labels },
                FakeWorker { kind: 1, e0_end: 0, code: talk, labels: talk_labels },
            ],
            vars: vec![var(0, 0, 0xb), var(0, 0, 0xc), var(6, 0, 0x0), var(0, 2, 0xa00), var(0, 0, 0x20)],
        }
    }

    #[test]
    fn scan_lists_door_flags_with_their_objects_tests_and_writers() {
        let flags = scan(&via_purifico());
        let offsets: Vec<u32> = flags.iter().map(|f| f.save_offset).collect();
        assert_eq!(offsets, vec![0x1ec + 0xb, 0x1ec + 0xc], "only the two gate flags: {flags:#?}");

        let slam = find(&flags, 0x1f8).expect("gate 8 flag");
        assert_eq!(slam.label(), "Map group 8");
        let gate = slam.readers.iter().find(|r| r.worker == 0).expect("gate 8 reads it");
        assert_eq!((gate.object, gate.equal, gate.value), (Some(8), true, 1));
        assert_eq!(gate.effects, vec!["SetPos".to_string(), "IdSetMapTable 48=1".to_string()]);
        let sensor = slam.readers.iter().find(|r| r.worker == 2).expect("the sensor reads it");
        assert_eq!((sensor.equal, sensor.value, sensor.object), (false, 1, None), "popa_jnz: runs when != 1");
        assert_eq!(slam.writers, vec![Writer { worker: 2, kind: 5, value: Some(1) }]);
        assert!(slam.one_way(), "set by the sensor and never cleared");
        assert_eq!(slam.values(), vec![0, 1]);

        let open = find(&flags, 0x1f7).expect("gate 9 flag");
        assert_eq!(open.label(), "Map group 9");
        assert_eq!(open.writers, vec![Writer { worker: 3, kind: 4, value: Some(1) }]);
        assert!(find(&flags, 0x1ec + 0x20).is_none(), "a flag without a door effect is not listed");
    }

    #[test]
    fn a_flag_cleared_somewhere_in_the_room_is_not_one_way() {
        let mut fake = via_purifico();
        let (clear, labels) = asm(&[("pushimm", Some(0)), ("popv", Some(1)), ("end", None)]);
        fake.workers.push(FakeWorker { kind: 4, e0_end: 0, code: clear, labels });
        let flags = scan(&fake);
        assert!(!find(&flags, 0x1f8).unwrap().one_way());
    }

    #[test]
    fn a_flag_other_rooms_share_is_not_listed() {
        // Review B445: Mi'ihen's story counter (storage 0 +0x99, save + 0x285) moves a door in mihn0500 but is
        // written by a dozen other rooms; setting it here could break the story there, so the scan leaves it out.
        let mut fake = via_purifico();
        fake.vars[0] = var(0, 0, 0x99);
        let flags = scan(&fake);
        assert!(find(&flags, STORAGE0_IN_SAVE + 0x99).is_none(), "{flags:?}");
        assert!(find(&flags, 0x1f8).is_some(), "the room's own gate flag stays listed");
    }

    #[test]
    fn flag_json_reports_value_label_choices_and_direction() {
        let flags = scan(&via_purifico());
        let j = flag_json(find(&flags, 0x1f8).unwrap(), Some(1));
        assert_eq!(j["save_offset"], 0x1f8);
        assert_eq!(j["var_offset"], 0xc);
        assert_eq!(j["value"], 1);
        assert_eq!(j["one_way"], true);
        assert_eq!(j["label"], "Map group 8");
        assert_eq!(j["values"], json!([0, 1]));
        assert_eq!(j["readers"][0]["when"], "== 1");
        assert_eq!(j["readers"][0]["kind"], "Actor");
        assert_eq!(j["writers"][0]["kind"], "LineSensor");
    }

    /// Game-gated census: the shipped Via Purifico script (`bvyt0900`, map 198) lists its first gate's flag at
    /// `save + 0x1f8` (worker 21, map group 8, closed while it is 1, set once by line sensor 65) and the second gate's
    /// at `save + 0x1f7` (worker 22, object 9, opened while it is 1, set by worker 43).
    #[test]
    fn via_purifico_census_matches_the_shipped_script() {
        let test = "room_flags::via_purifico_census_matches_the_shipped_script";
        let Some(game_dir) = crate::test_support::game_dir(test) else { return };
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");
        let raw = importer.read("ffx_ps2/ffx/master/jppc/event/obj/bv/bvyt0900/bvyt0900.ebp").expect("read bvyt0900");
        let script = ffx_script::Container::parse(raw).expect("parse bvyt0900").script;
        let flags = scan(&script);

        let slam = find(&flags, 0x1f8).expect("save+0x1f8 is listed");
        let gate = slam.readers.iter().find(|r| r.worker == 21).expect("worker 21 tests it");
        assert_eq!((gate.object, gate.equal, gate.value), (Some(8), true, 1));
        assert!(gate.effects.iter().any(|e| e == "SetPos"), "{gate:?}");
        assert!(gate.effects.iter().any(|e| e == "IdSetMapTable 48=1"), "{gate:?}");
        assert_eq!(slam.writers, vec![Writer { worker: 65, kind: 5, value: Some(1) }]);
        assert!(slam.one_way());
        assert_eq!(slam.label(), "Map group 8");

        let open = find(&flags, 0x1f7).expect("save+0x1f7 is listed");
        let gate9 = open.readers.iter().find(|r| r.worker == 22).expect("worker 22 tests it");
        assert_eq!((gate9.object, gate9.equal, gate9.value), (Some(9), true, 1));
        assert!(open.writers.iter().any(|w| w.worker == 43 && w.value == Some(1)), "{:?}", open.writers);
        assert!(flags.iter().all(|f| f.save_offset >= STORAGE0_IN_SAVE));
    }

    /// Every storage 0 byte a script touches through any variable opcode (scalars, arrays, references).
    fn storage0_bytes(s: &Script) -> std::collections::BTreeSet<u32> {
        let var_ops: Vec<u8> = ["pushv", "popv", "popv_1", "pushva", "popva", "popva_1", "pushvref"]
            .iter()
            .map(|n| by_name(n).unwrap_or_else(|| panic!("no opcode {n}")))
            .collect();
        let mut out = std::collections::BTreeSet::new();
        for w in 0..s.worker_count() {
            let Some(code) = ScriptView::code(s, w) else { continue };
            for ins in code.iter().filter(|i| var_ops.contains(&i.opcode)) {
                let Some((word, len)) = ins.operand.and_then(|v| ScriptView::variable(s, w, v)) else { continue };
                if (word >> 25) & 7 != 0 {
                    continue;
                }
                let size: u32 = match word >> 28 {
                    0 | 1 => 1,
                    2 | 3 => 2,
                    _ => 4,
                };
                let base = word & 0x00ff_ffff;
                out.extend(base..base + u32::from(len.max(1)) * size);
            }
        }
        out
    }

    /// Game-gated census for [`SHARED_STORY_BYTES`]: rebuilt from every room script the map table loads, it is
    /// exactly the set of bytes a room's scan would list that any other room's script also reads or writes.
    #[test]
    fn shared_story_bytes_match_every_shipped_script() {
        let test = "room_flags::shared_story_bytes_match_every_shipped_script";
        let Some(game_dir) = crate::test_support::game_dir(test) else { return };
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");
        // every room the map table can load, each script once (developer `test*.ebp` copies are unreachable)
        let table = importer.map_table();
        let mut paths: Vec<String> = table.levels.iter().flat_map(|l| l.events.iter().map(|e| e.script.clone())).collect();
        paths.sort();
        paths.dedup();
        let mut rooms: Vec<(String, Script)> = Vec::new();
        for path in paths {
            let Ok(raw) = importer.read(&path) else { continue };
            let Ok(c) = ffx_script::Container::parse(raw) else { continue };
            rooms.push((path, c.script));
        }
        assert!(rooms.len() > 300, "{} event scripts", rooms.len());
        let touched: Vec<_> = rooms.iter().map(|(_, s)| storage0_bytes(s)).collect();
        let mut shared = std::collections::BTreeSet::new();
        for (i, (_, s)) in rooms.iter().enumerate() {
            for f in scan_all(s) {
                let others: Vec<&str> = rooms
                    .iter()
                    .enumerate()
                    .filter(|&(j, _)| j != i && touched[j].contains(&f.var_offset))
                    .map(|(_, (p, _))| p.rsplit('/').next().unwrap_or(p))
                    .collect();
                if !others.is_empty() {
                    eprintln!("shared: var+{:#x} (save+{:#x}) also in {}", f.var_offset, f.save_offset, others.join(" "));
                    shared.insert(f.var_offset);
                }
            }
        }
        let shared: Vec<u32> = shared.into_iter().collect();
        assert_eq!(shared, SHARED_STORY_BYTES.to_vec(), "SHARED_STORY_BYTES is out of date: {shared:#x?}");
    }

    /// Game-gated sweep over every shipped field event: the scan never panics, and every listed flag has a door
    /// effect under a test and lives in the save block's script area.
    #[test]
    fn every_field_room_scans() {
        let test = "room_flags::every_field_room_scans";
        let Some(game_dir) = crate::test_support::game_dir(test) else { return };
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");
        let table = importer.map_table();
        let (mut rooms, mut listed, mut one_way) = (0usize, 0usize, 0usize);
        for level in &table.levels {
            for ev in &level.events {
                let Ok(raw) = importer.read(&ev.script) else { continue };
                let Ok(c) = ffx_script::Container::parse(raw) else { continue };
                let flags = scan(&c.script);
                rooms += 1;
                listed += flags.len();
                one_way += flags.iter().filter(|f| f.one_way()).count();
                for f in &flags {
                    assert!(f.readers.iter().any(|r| !r.effects.is_empty()), "{} {f:?}", ev.name);
                    assert!((STORAGE0_IN_SAVE..STORAGE0_IN_SAVE + 0x1000).contains(&f.save_offset), "{} {f:?}", ev.name);
                }
            }
        }
        eprintln!("room_flags census: {rooms} rooms, {listed} flags, {one_way} one-way");
        assert!(rooms > 300, "{rooms} rooms scanned");
        assert!(listed > 0);
    }
}
