// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B68, atel-view): read-only Atel script disassembly and live worker sampling.

//! Disassembles the current room's (or a named map/monster/controller's) Atel script into structured
//! JSON with native function names from `FFX.exe` + `symbols/ffx.sym`, and shares the VM worker
//! reader with [`crate::atel_stall`].

use std::collections::HashMap;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError};
use std::time::Instant;

use ffx_bridge::Mem;
use ffx_host::arena::{Arena, ArenaMem};
use ffx_host::exec::Shared;
use ffx_script::opcode::{OPCODES, Operand};
use ffx_script::vm::{Classes, block, bridge, ctrl, exec, level, worker, worker_offset};
use ffx_script::{Container, Instr, Natives, Script};
use serde_json::{Map, Value, json};

/// Binary header magic for `ffxu_atel_workers`.
pub const WORKERS_MAGIC: [u8; 4] = *b"ATLW";
/// Encoded header byte size (`magic[4] + seq[8] + count[4]`).
pub const WORKERS_HEADER_LEN: usize = 16;
/// Encoded byte size per worker row.
pub const WORKER_RECORD_LEN: usize = 24;

pub const FLAG_HAS_INSTRUCTION: u8 = 1 << 0;
pub const FLAG_PC_MOVED: u8 = 1 << 1;
pub const FLAG_IS_ACTOR: u8 = 1 << 2;
pub const FLAG_HAS_PC_OFFSET: u8 = 1 << 3;
/// Worker is polling a multi-frame native function (`level + 0x1e != 0`, e.g. `Native_WaitForever`).
pub const FLAG_NATIVE_WAIT: u8 = 1 << 4;

/// Level field `+0x1e`: native call poll state (`Script_Run`, opcodes `0x35` / `0x58`: 1 while waiting).
const LEVEL_NATIVE_WAIT: u32 = 0x1e;

/// `g_SaveData + 0x00`: current field map number (`u16`).
const SAVE_MAP: u32 = 0x0112_ca90;
/// `g_EventName`: current running event name (NUL-terminated ASCII, up to 32 bytes).
const EVENT_NAME: u32 = 0x023c_bc60;
/// Battle status byte (`!= 0` while a battle is running).
const BTL_STATUS: u32 = 0x0112_a8e0;
/// Hard cap when reading a script block directly from game memory (4 MiB).
const MAX_BLOCK_BYTES: usize = 4 * 1024 * 1024;
/// How long the frame-boundary sampler keeps publishing after the last `ffxu_atel_workers` poll (ms).
const LIVE_KEEPALIVE_MS: u64 = 1000;

/// One sampled worker from an active Atel controller, shared by [`crate::atel_stall`] and `ffxu_atel_workers`.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct LiveWorker {
    pub controller: u32,
    pub index: u16,
    pub address: u32,
    pub entry: u16,
    pub level: u8,
    pub pc: u32,
    pub pc_offset: Option<u32>,
    pub instruction: Option<(u8, u16)>,
    pub wait: u8,
    pub native_wait: bool,
    pub is_actor: bool,
}

/// Summary of an active Atel controller in memory.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ControllerSummary {
    pub controller: u32,
    pub workers: u16,
    pub actors: u16,
    pub block: u32,
    pub block_len: u32,
}

fn lock<T>(m: &Mutex<T>) -> std::sync::MutexGuard<'_, T> {
    m.lock().unwrap_or_else(PoisonError::into_inner)
}

fn now_ms() -> u64 {
    static START: OnceLock<Instant> = OnceLock::new();
    let elapsed = START.get_or_init(Instant::now).elapsed().as_millis();
    u64::try_from(elapsed).unwrap_or(u64::MAX).saturating_add(1)
}

/// Last monotonic millisecond timestamp at which Unity polled `ffxu_atel_workers` (0 = never).
static LAST_POLL_MS: AtomicU64 = AtomicU64::new(0);

/// Returns true only while a caller is actively polling `ffxu_atel_workers`; costs one relaxed load
/// when the Atel view is closed.
#[inline]
pub(crate) fn live_wanted() -> bool {
    let last = LAST_POLL_MS.load(Ordering::Relaxed);
    last != 0 && now_ms().saturating_sub(last) <= LIVE_KEEPALIVE_MS
}

#[derive(Default)]
struct PublishedLive {
    seq: u64,
    /// The frame boundary (`Snapshot::update`, `Clock::frame`) `rows` were read at.
    frame: u32,
    rows: Vec<(LiveWorker, bool)>,
}

impl PublishedLive {
    /// Whether `rows` were read at the boundary of `clock_frame` or the one before it (the
    /// update between them may be running): older rows are from before the view last closed,
    /// perhaps another room, and must not be shown.
    fn fresh(&self, clock_frame: u32) -> bool {
        self.seq > 0 && clock_frame.wrapping_sub(self.frame) <= 1
    }

    /// Publishes `current`, read at boundary `frame`. A worker's PC counts as moved only against
    /// rows read at the boundary just before (`frame - 1`), never against an older sample.
    fn publish(&mut self, frame: u32, current: &[LiveWorker]) {
        let adjacent = self.seq > 0 && self.frame.wrapping_add(1) == frame;
        let mut rows = Vec::with_capacity(current.len());
        for w in current {
            let moved = adjacent
                && self
                    .rows
                    .iter()
                    .find(|(p, _)| p.controller == w.controller && p.index == w.index)
                    .is_some_and(|(p, _)| p.pc != w.pc && w.pc != 0);
            rows.push((w.clone(), moved));
        }
        self.rows = rows;
        self.frame = frame;
        self.seq = self.seq.wrapping_add(1);
    }
}

fn published_live() -> &'static Mutex<PublishedLive> {
    static LIVE: OnceLock<Mutex<PublishedLive>> = OnceLock::new();
    LIVE.get_or_init(|| Mutex::new(PublishedLive::default()))
}

/// Publishes the worker sample read at frame boundary `frame` (the observer's
/// `Snapshot::update`), with per-worker PC-movement flags against the previous boundary's sample.
pub(crate) fn publish_live(frame: u32, current: &[LiveWorker]) {
    lock(published_live()).publish(frame, current);
}

/// Shared worker reader used by both [`crate::atel_stall`] (at the frame boundary) and
/// `ffxu_atel_workers`. Uses `ffx_script::vm::worker_offset` for worker layout.
pub fn read_workers<M: Mem>(
    mem: &M,
    is_mapped: impl Fn(u32, usize) -> bool,
    out: &mut Vec<LiveWorker>,
) {
    for controller in 0..ctrl::COUNT {
        let c = bridge::atel_get_ctrl_work(mem, controller);
        if !is_mapped(c, ctrl::SIZE as usize) {
            continue;
        }
        if mem.read::<u8>(c + ctrl::FLAGS) & 1 == 0 {
            continue;
        }
        let count = mem.read::<u16>(c + ctrl::WORKERS);
        let classes = Classes {
            actors: mem.read(c + ctrl::ACTORS),
            c5b8: mem.read(c + ctrl::CLASS_5B8),
            c558: mem.read(c + ctrl::CLASS_558),
            c2e8: mem.read(c + ctrl::CLASS_2E8),
        };
        let base: u32 = mem.read(c + ctrl::WORK);
        if base == 0
            || classes.actors > count
            || u32::from(classes.actors)
                < u32::from(classes.c5b8) + u32::from(classes.c558) + u32::from(classes.c2e8)
        {
            continue;
        }
        for index in 0..count {
            let address = base.wrapping_add(worker_offset(i32::from(index), classes));
            let is_actor = index < classes.actors;
            let mut row = LiveWorker {
                controller,
                index,
                address,
                entry: 0,
                level: 0,
                pc: 0,
                pc_offset: None,
                instruction: None,
                wait: 0,
                native_wait: false,
                is_actor,
            };
            if is_actor && is_mapped(address, 0x2e8) {
                let header: u32 = mem.read(address + worker::HEADER);
                if header != 0 && is_mapped(header, 1) {
                    row.entry = mem.read(address + bridge::signal::sigwork::ENTRY);
                    row.level = mem.read(address + worker::LEVEL);
                    let l = bridge::script_worker_level(mem, address, i32::from(row.level));
                    if is_mapped(l, level::SIZE as usize) {
                        row.wait = mem.read(l + level::STATE);
                        row.native_wait = mem.read::<u8>(l + LEVEL_NATIVE_WAIT) != 0;
                        row.pc = mem.read(l + level::PC);
                        if row.pc != 0 {
                            let blk: u32 = mem.read(address + worker::BLOCK);
                            if blk != 0 && is_mapped(blk, 0x38) {
                                let code_start: u32 = mem.read(blk + block::CODE);
                                let code_len: u32 = mem.read(blk);
                                let block_len: u32 = mem.read(blk + 0x10);
                                let code_base = blk.wrapping_add(code_start);
                                let max_off = block_len
                                    .saturating_sub(code_start)
                                    .max(code_len);
                                if let Some(off) = row.pc.checked_sub(code_base)
                                    && off <= max_off
                                {
                                    row.pc_offset = Some(off);
                                }
                            }
                            if is_mapped(row.pc, 1) {
                                let raw_op: u8 = mem.read(row.pc);
                                let op = if raw_op == crate::atel_breaks::BP_OPCODE {
                                    crate::atel_breaks::original_byte_at(row.pc).unwrap_or(raw_op)
                                } else {
                                    raw_op
                                };
                                let more = if op & 0x80 != 0 && is_mapped(row.pc, 3) {
                                    mem.read::<[u8; 2]>(row.pc + 1)
                                } else {
                                    [0, 0]
                                };
                                let insn = exec::fetch(op, more[0], more[1]);
                                row.instruction =
                                    Some((insn.to_be_bytes()[0], u16::from_le_bytes(more)));
                            }
                        }
                    }
                }
            }
            out.push(row);
        }
    }
}

/// Reads all live workers directly from an [`Arena`] (shared by [`crate::atel_stall::observe`]
/// and `ffxu_atel_workers`).
pub(crate) fn read_workers_arena(arena: &Arc<Arena>, out: &mut Vec<LiveWorker>) {
    let mem = ArenaMem {
        arena: Arc::clone(arena),
    };
    read_workers(&mem, |addr, len| arena.is_mapped(addr, len), out);
}

/// Encodes worker rows into the `"ATLW"` binary format (`native/include/ffx_unity_atel.h`).
pub fn encode_workers(seq: u64, rows: &[(LiveWorker, bool)], out: &mut Vec<u8>) {
    out.clear();
    let count = u32::try_from(rows.len()).unwrap_or(u32::MAX);
    out.reserve(WORKERS_HEADER_LEN + rows.len() * WORKER_RECORD_LEN);
    out.extend_from_slice(&WORKERS_MAGIC);
    out.extend_from_slice(&seq.to_le_bytes());
    out.extend_from_slice(&count.to_le_bytes());
    for (w, moved) in rows.iter().take(count as usize) {
        let mut flags = 0u8;
        let (opcode, operand) = match w.instruction {
            Some((op, arg)) => {
                flags |= FLAG_HAS_INSTRUCTION;
                (op, arg)
            }
            None => (0, 0),
        };
        if *moved {
            flags |= FLAG_PC_MOVED;
        }
        if w.is_actor {
            flags |= FLAG_IS_ACTOR;
        }
        if w.native_wait {
            flags |= FLAG_NATIVE_WAIT;
        }
        let pc_offset = match w.pc_offset {
            Some(off) => {
                flags |= FLAG_HAS_PC_OFFSET;
                off
            }
            None => u32::MAX,
        };
        #[allow(clippy::cast_possible_truncation)] // controller is 0..7
        out.push(w.controller as u8);
        out.push(w.level);
        out.push(w.wait);
        out.push(flags);
        out.extend_from_slice(&w.index.to_le_bytes());
        out.extend_from_slice(&w.entry.to_le_bytes());
        out.extend_from_slice(&w.pc.to_le_bytes());
        out.extend_from_slice(&pc_offset.to_le_bytes());
        out.push(opcode);
        out.push(0);
        out.extend_from_slice(&operand.to_le_bytes());
        out.extend_from_slice(&w.address.to_le_bytes());
    }
}

/// Copies the live worker snapshot for `ffxu_atel_workers` into `out` (reusing its allocation).
pub(crate) fn copy_workers_into(shared: &Shared, out: &mut Vec<u8>) {
    LAST_POLL_MS.store(now_ms(), Ordering::Relaxed);
    {
        let state = lock(published_live());
        // The boundary sampler's rows when they are this boundary's or the last one's (also while
        // parked, so Step 1 keeps exact `moved` flags and a monotonic `seq`).
        if state.fresh(shared.clock.frame()) {
            encode_workers(state.seq, &state.rows, out);
            return;
        }
    }
    // No fresh sample: the view just opened (the sampler idles while nobody polls), maybe while
    // something else holds the game paused. Read the workers now and publish them as this
    // boundary's, so the next boundary's `moved` flags compare against them.
    let mut workers = Vec::new();
    read_workers_arena(shared.arena(), &mut workers);
    let frame = shared.clock.frame();
    let mut state = lock(published_live());
    if !state.fresh(frame) {
        state.publish(frame, &workers);
        for row in &mut state.rows {
            row.1 = false;
        }
    }
    encode_workers(state.seq, &state.rows, out);
}

// ---- Disassembly & caching ----------------------------------------------------------------------

const SYMBOLS_TSV: &str = include_str!(concat!(env!("OUT_DIR"), "/ffx_symbols.tsv"));

fn symbol_names() -> &'static HashMap<u32, &'static str> {
    static MAP: OnceLock<HashMap<u32, &'static str>> = OnceLock::new();
    MAP.get_or_init(|| {
        SYMBOLS_TSV
            .lines()
            .filter_map(|line| {
                let (addr_s, name) = line.split_once('\t')?;
                let addr = u32::from_str_radix(addr_s, 16).ok()?;
                Some((addr, name))
            })
            .collect()
    })
}

struct CachedNatives {
    game_dir: PathBuf,
    natives: Option<Arc<Natives>>,
}

fn natives_for(game_dir: &Path) -> Option<Arc<Natives>> {
    static CACHE: OnceLock<Mutex<Option<CachedNatives>>> = OnceLock::new();
    let mut slot = lock(CACHE.get_or_init(|| Mutex::new(None)));
    if let Some(entry) = slot.as_ref()
        && entry.game_dir == game_dir
    {
        return entry.natives.clone();
    }
    let natives = std::fs::read(game_dir.join("FFX.exe"))
        .ok()
        .and_then(Natives::from_exe)
        .map(Arc::new);
    *slot = Some(CachedNatives {
        game_dir: game_dir.to_path_buf(),
        natives: natives.clone(),
    });
    natives
}

/// Resolves an Atel native function ID to its `symbols/ffx.sym` name (or hex handler address).
pub(crate) fn resolve_native_name(native_id: u16) -> String {
    let natives = crate::classic::classic()
        .game_dir()
        .and_then(|dir| natives_for(&dir));
    if let Some(handler) = natives.as_deref().and_then(|n| n.handler(native_id)) {
        if let Some(&name) = symbol_names().get(&handler) {
            return name.to_string();
        }
        return format!("0x{handler:08x}");
    }
    format!("native 0x{native_id:04x}")
}

/// Human-readable name for a worker type byte (`docs/formats/script.md`, "Worker types").
#[must_use]
pub fn worker_kind_name(kind: u16, is_battle_or_monster: bool) -> &'static str {
    match kind {
        0 => "Function",
        1 => "Actor",
        2 if is_battle_or_monster => "BattleWorker",
        2 => "LineTrigger",
        3 => "BoxTrigger",
        4 => "Logic",
        5 => "LineSensor",
        6 => "BoxSensor",
        _ => "Unknown",
    }
}

/// Formats one instruction in the exact style of `ffx_script::text::disassemble_annotated`.
#[must_use]
pub fn format_instr(script: &Script, worker: usize, instr: &Instr) -> String {
    let op = &OPCODES[usize::from(instr.opcode)];
    let Some(v) = instr.operand else {
        return op.name.to_string();
    };
    match op.operand {
        Operand::Label => format!("{} l{v}", op.name),
        Operand::Int => match script.int_const(worker, v) {
            Some(c) => format!("{} c{v:<8} ; {c}", op.name),
            None => format!("{} c{v}", op.name),
        },
        Operand::Float => match script.float_const(worker, v) {
            Some(f) => format!("{} f{v:<8} ; {f:?}", op.name),
            None => format!("{} f{v}", op.name),
        },
        Operand::Imm => format!("{} {}", op.name, v.cast_signed()),
        Operand::Var => format!("{} v{v}", op.name),
        Operand::Worker => format!("{} w{v}", op.name),
        Operand::Func | Operand::Raw => format!("{} 0x{v:04x}", op.name),
    }
}

fn u16_at(bytes: &[u8], off: usize) -> Option<u16> {
    bytes
        .get(off..off + 2)
        .map(|s| u16::from_le_bytes([s[0], s[1]]))
}

/// Metadata accompanying a disassembled script block.
#[derive(Debug, Clone)]
pub struct DisasmMeta {
    pub battle: bool,
    pub map: u16,
    pub event: String,
    pub place: String,
    pub level: String,
    pub source: String,
    pub controller: i32,
    pub is_battle_or_monster: bool,
    pub controllers: Vec<ControllerSummary>,
}

/// Builds the structured disassembly JSON for `script`, annotating native function calls via
/// `natives` and `symbols/ffx.sym` (the full form of [`disasm_script_json_as`]).
#[cfg(test)]
pub fn disasm_script_json(
    script: &Script,
    meta: &DisasmMeta,
    natives: Option<&Natives>,
) -> Result<String, String> {
    disasm_script_json_as(script, meta, natives, false)
}

/// The structured disassembly JSON for `script`, annotating native function calls via `natives`
/// and `symbols/ffx.sym`; with `summary` each worker's `instructionCount` in place of its
/// `instructions` (no text, no native names): the shadow's `roomScript` check (lane C2), which
/// compares counts, entries and labels only.
pub fn disasm_script_json_as(
    script: &Script,
    meta: &DisasmMeta,
    natives: Option<&Natives>,
    summary: bool,
) -> Result<String, String> {
    let names = if summary { None } else { Some(symbol_names()) };
    let bytes = script.bytes();
    let camera_worker = if meta.is_battle_or_monster {
        None
    } else {
        u16_at(bytes, 0x18).filter(|&c| c != 0xffff && usize::from(c) < script.workers().len())
    };
    let actor_count = u16_at(bytes, 0x36).unwrap_or(0);

    let mut workers_json = Vec::with_capacity(script.workers().len());
    for (w_idx, w) in script.workers().iter().enumerate() {
        let decoded = script
            .decode(w.range.clone())
            .map_err(|e| format!("decode worker {w_idx}: {e}"))?;
        let entries: Vec<Value> = w
            .entries
            .iter()
            .enumerate()
            .map(|(i, &off)| json!({"index": i, "offset": off}))
            .collect();
        let labels: Vec<Value> = w
            .labels
            .iter()
            .enumerate()
            .map(|(i, &off)| json!({"index": i, "offset": off}))
            .collect();
        let is_actor = w_idx < usize::from(actor_count);
        let is_camera = camera_worker.is_some_and(|c| usize::from(c) == w_idx);
        if summary {
            workers_json.push(json!({
                "index": w_idx,
                "kind": w.kind,
                "kindName": worker_kind_name(w.kind, meta.is_battle_or_monster),
                "isActor": is_actor,
                "isCamera": is_camera,
                "entries": entries,
                "labels": labels,
                "instructionCount": decoded.len(),
            }));
            continue;
        }
        let Some(names) = names.as_ref() else {
            continue;
        };
        let mut insns = Vec::with_capacity(decoded.len());
        for insn in &decoded {
            let op = &OPCODES[usize::from(insn.opcode)];
            let mut obj = Map::new();
            obj.insert("offset".into(), json!(insn.offset));
            obj.insert("text".into(), json!(format_instr(script, w_idx, insn)));
            if let (Operand::Func, Some(id)) = (op.operand, insn.operand) {
                obj.insert("nativeId".into(), json!(id));
                if let Some(handler) = natives.and_then(|n| n.handler(id)) {
                    if let Some(&name) = names.get(&handler) {
                        obj.insert("native".into(), json!(name));
                    } else {
                        obj.insert("native".into(), json!(format!("0x{handler:08x}")));
                    }
                }
            }
            insns.push(Value::Object(obj));
        }
        workers_json.push(json!({
            "index": w_idx,
            "kind": w.kind,
            "kindName": worker_kind_name(w.kind, meta.is_battle_or_monster),
            "isActor": is_actor,
            "isCamera": is_camera,
            "entries": entries,
            "labels": labels,
            "instructions": insns,
        }));
    }

    let ctrls_json: Vec<Value> = meta
        .controllers
        .iter()
        .map(|c| {
            json!({
                "controller": c.controller,
                "workers": c.workers,
                "actors": c.actors,
            })
        })
        .collect();

    Ok(json!({
        "ready": true,
        "battle": meta.battle,
        "map": meta.map,
        "event": meta.event,
        "place": meta.place,
        "level": meta.level,
        "source": meta.source,
        "controller": meta.controller,
        "cameraWorker": camera_worker,
        "actorCount": actor_count,
        "controllers": ctrls_json,
        "workers": workers_json,
    })
    .to_string())
}

fn read_c_string(arena: &Arena, addr: u32, max_len: usize) -> String {
    let Some(bytes) = arena.slice(addr, u32::try_from(max_len).unwrap_or(0)) else {
        return String::new();
    };
    let end = bytes.iter().position(|&b| b == 0).unwrap_or(bytes.len());
    String::from_utf8_lossy(&bytes[..end]).into_owned()
}

fn active_controllers(arena: &Arc<Arena>) -> Vec<ControllerSummary> {
    let mem = ArenaMem {
        arena: Arc::clone(arena),
    };
    let mut out = Vec::new();
    for controller in 0..ctrl::COUNT {
        let c = bridge::atel_get_ctrl_work(&mem, controller);
        if !arena.is_mapped(c, ctrl::SIZE as usize) {
            continue;
        }
        if mem.read::<u8>(c + ctrl::FLAGS) & 1 == 0 {
            continue;
        }
        let workers = mem.read::<u16>(c + ctrl::WORKERS);
        let actors = mem.read::<u16>(c + ctrl::ACTORS);
        let mut blk: u32 = mem.read(c + ctrl::BLOCK);
        if blk == 0 && actors > 0 {
            let base: u32 = mem.read(c + ctrl::WORK);
            if base != 0 && arena.is_mapped(base, 0x2e8) {
                blk = mem.read(base + worker::BLOCK);
            }
        }
        let block_len = if blk != 0 && arena.is_mapped(blk, 0x38) {
            let code_len: u32 = mem.read(blk);
            let hdr_len: u32 = mem.read(blk + 0x10);
            let code_off: u32 = mem.read(blk + block::CODE);
            hdr_len.max(code_off.saturating_add(code_len))
        } else {
            0
        };
        out.push(ControllerSummary {
            controller,
            workers,
            actors,
            block: blk,
            block_len,
        });
    }
    out
}

pub(crate) fn parse_script_from_arena(arena: &Arena, block: u32, block_len: u32) -> Result<Script, String> {
    if block == 0 || block_len < 0x38 {
        return Err("script block is not mapped in memory".into());
    }
    if (block_len as usize) > MAX_BLOCK_BYTES {
        return Err(format!("script block length {block_len:#x} exceeds cap"));
    }
    let bytes = arena
        .slice(block, block_len)
        .ok_or_else(|| format!("script block {block:#x} ({block_len} bytes) is not mapped"))?;
    let mut copy = bytes.to_vec();
    crate::atel_breaks::mask_breakpoints_in_copy(block, &mut copy);
    Script::parse(copy).map_err(|e| format!("parse in-memory script block: {e}"))
}

#[derive(Debug, Clone, PartialEq, Eq)]
struct RoomKey {
    map: u16,
    battle: bool,
    event: String,
}

#[derive(Debug, Clone, PartialEq, Eq, Hash)]
struct DisasmKey {
    which: String,
    block: u32,
    block_len: u32,
}

#[derive(Default)]
struct DisasmCache {
    room: Option<RoomKey>,
    entries: HashMap<DisasmKey, String>,
}

fn disasm_cache() -> &'static Mutex<DisasmCache> {
    static CACHE: OnceLock<Mutex<DisasmCache>> = OnceLock::new();
    CACHE.get_or_init(|| Mutex::new(DisasmCache::default()))
}

fn not_ready(battle: bool, map: u16, event: &str, reason: &str, ctrls: &[ControllerSummary]) -> String {
    let ctrls_json: Vec<Value> = ctrls
        .iter()
        .map(|c| json!({"controller": c.controller, "workers": c.workers, "actors": c.actors}))
        .collect();
    json!({
        "ready": false,
        "battle": battle,
        "map": map,
        "event": event,
        "controllers": ctrls_json,
        "reason": reason,
    })
    .to_string()
}

fn resolve_named_archive_script(
    which: &str,
) -> Result<(String, String, String, u16, String, bool), String> {
    let trimmed = which.trim();
    // Monster shorthand: "m001"
    if let Some(num_s) = trimmed
        .strip_prefix('m')
        .or_else(|| trimmed.strip_prefix('M'))
        && !num_s.is_empty()
        && let Ok(id) = num_s.parse::<u16>()
    {
        let path = format!("ffx_ps2/ffx/master/jppc/battle/mon/_m{id:03}/m{id:03}.bin");
        return Ok((path, format!("m{id:03}"), String::new(), 0, String::new(), true));
    }
    // Map number shorthand: "70" or "map:70"
    let map_str = trimmed.strip_prefix("map:").unwrap_or(trimmed);
    if !map_str.is_empty()
        && map_str.chars().all(|c| c.is_ascii_digit())
        && let Ok(map) = map_str.parse::<u16>()
        && let Some((path, ev, level, m, place)) =
            crate::classic::classic().resolve_event_script(map, "")
    {
        return Ok((path, ev, level, m, place, false));
    }
    // Event name shorthand: "bsil0200" or "bsil0200.ebp"
    if !trimmed.contains('/')
        && let Some((path, ev, level, m, place)) =
            crate::classic::classic().resolve_event_script(0, trimmed)
    {
        return Ok((path, ev, level, m, place, false));
    }
    // Direct archive path or suffix match
    let path = if trimmed.contains('/') {
        trimmed.to_string()
    } else {
        crate::classic::classic()
            .find_script_path(trimmed)
            .ok_or_else(|| format!("script not found in archive: {trimmed}"))?
    };
    let is_battle = path.contains("/battle/");
    let name = Path::new(&path)
        .file_stem()
        .and_then(|s| s.to_str())
        .unwrap_or(trimmed)
        .to_string();
    Ok((path, name, String::new(), 0, String::new(), is_battle))
}

/// Disassembles the current running script (when `which` is empty) or a named script (`bsil0200`,
/// `70`, `map:70`, `m001`, `ctrl:N`, or archive path), caching per script and dropping the cache on
/// room changes.
pub(crate) fn disasm_for_game(shared: Option<&Arc<Shared>>, which: &str) -> String {
    // `summary:` before any of the forms: counts in place of instructions (disasm_script_json_as)
    let (summary, which) = match which.trim().strip_prefix("summary:") {
        Some(rest) => (true, rest),
        None => (false, which),
    };
    let which_trimmed = which.trim();
    let (map, battle, event, ctrls) = match shared {
        Some(s) => {
            let arena = s.arena();
            let mem = ArenaMem {
                arena: Arc::clone(arena),
            };
            let map = if arena.is_mapped(SAVE_MAP, 2) {
                mem.read::<u16>(SAVE_MAP)
            } else {
                0
            };
            let battle = arena.is_mapped(BTL_STATUS, 1) && mem.read::<u8>(BTL_STATUS) != 0;
            let event = read_c_string(arena, EVENT_NAME, 32);
            let ctrls = active_controllers(arena);
            (map, battle, event, ctrls)
        }
        None => (0, false, String::new(), Vec::new()),
    };

    let room = RoomKey {
        map,
        battle,
        event: event.clone(),
    };

    // Resolve which controller block (if live) contributes to the cache key.
    let target_ctrl: Option<&ControllerSummary> = if let Some(rest) = which_trimmed.strip_prefix("ctrl:") {
        rest.parse::<u32>()
            .ok()
            .and_then(|id| ctrls.iter().find(|c| c.controller == id))
    } else if which_trimmed.is_empty() {
        if battle {
            // Prefer an active battle controller (ctrl >= 1 with a mapped block), else ctrl 0.
            ctrls
                .iter()
                .find(|c| c.controller >= 1 && c.block != 0)
                .or_else(|| ctrls.iter().find(|c| c.controller == 0))
        } else {
            ctrls.iter().find(|c| c.controller == 0)
        }
    } else {
        None
    };

    let cache_key = DisasmKey {
        which: if summary {
            format!("summary:{which_trimmed}")
        } else {
            which_trimmed.to_string()
        },
        block: target_ctrl.map_or(0, |c| c.block),
        block_len: target_ctrl.map_or(0, |c| c.block_len),
    };

    {
        let mut cache = lock(disasm_cache());
        if cache.room.as_ref() != Some(&room) {
            cache.entries.clear();
            cache.room = Some(room.clone());
        }
        if let Some(hit) = cache.entries.get(&cache_key) {
            return hit.clone();
        }
    }

    let natives = if summary {
        None
    } else {
        crate::classic::classic()
            .game_dir()
            .and_then(|dir| natives_for(&dir))
    };

    let built = build_disasm(
        shared,
        which_trimmed,
        map,
        battle,
        &event,
        &ctrls,
        target_ctrl,
        natives.as_deref(),
        summary,
    );

    // Cache successful disassemblies (and stable named lookups); room change drops the cache.
    if built.contains("\"ready\":true") {
        let mut cache = lock(disasm_cache());
        if cache.room.as_ref() == Some(&room) {
            cache.entries.insert(cache_key, built.clone());
        }
    }
    built
}

#[allow(clippy::too_many_arguments)]
fn build_disasm(
    shared: Option<&Arc<Shared>>,
    which: &str,
    map: u16,
    battle: bool,
    event: &str,
    ctrls: &[ControllerSummary],
    target_ctrl: Option<&ControllerSummary>,
    natives: Option<&Natives>,
    summary: bool,
) -> String {
    // Explicit live controller request: "ctrl:N"
    if let Some(rest) = which.strip_prefix("ctrl:") {
        let Some(s) = shared else {
            return not_ready(battle, map, event, "game is not running yet", ctrls);
        };
        let Ok(id) = rest.parse::<u32>() else {
            return not_ready(battle, map, event, "invalid controller number", ctrls);
        };
        let Some(c) = ctrls.iter().find(|c| c.controller == id) else {
            return not_ready(
                battle,
                map,
                event,
                &format!("controller {id} is not active"),
                ctrls,
            );
        };
        return match parse_script_from_arena(s.arena(), c.block, c.block_len) {
            Ok(script) => {
                let meta = DisasmMeta {
                    battle,
                    map,
                    event: if id == 0 && !event.is_empty() {
                        event.to_string()
                    } else {
                        format!("ctrl:{id}")
                    },
                    place: String::new(),
                    level: String::new(),
                    source: format!("memory:ctrl:{id}@{:#010x}", c.block),
                    controller: i32::try_from(id).unwrap_or(-1),
                    is_battle_or_monster: battle && id != 0,
                    controllers: ctrls.to_vec(),
                };
                disasm_script_json_as(&script, &meta, natives, summary)
                    .unwrap_or_else(|e| not_ready(battle, map, event, &e, ctrls))
            }
            Err(e) => not_ready(battle, map, event, &e, ctrls),
        };
    }

    // Named map / monster / archive path
    if !which.is_empty() {
        let (path, ev_name, level, resolved_map, place, is_battle) =
            match resolve_named_archive_script(which) {
                Ok(v) => v,
                Err(e) => return not_ready(battle, map, event, &e, ctrls),
            };
        let bytes = match crate::classic::classic().read_archive(&path) {
            Ok(b) => b,
            Err(e) => return not_ready(battle, map, event, &e, ctrls),
        };
        let container = match Container::parse(bytes) {
            Ok(c) => c,
            Err(e) => {
                return not_ready(
                    battle,
                    map,
                    event,
                    &format!("parse {path}: {e}"),
                    ctrls,
                );
            }
        };
        let meta = DisasmMeta {
            battle: is_battle,
            map: resolved_map,
            event: ev_name,
            place,
            level,
            source: path,
            controller: -1,
            is_battle_or_monster: is_battle,
            controllers: ctrls.to_vec(),
        };
        return disasm_script_json_as(&container.script, &meta, natives, summary)
            .unwrap_or_else(|e| not_ready(battle, map, event, &e, ctrls));
    }

    // Current running script (which is empty)
    let Some(s) = shared else {
        return not_ready(false, 0, "", "game is not running yet", ctrls);
    };

    if battle {
        // Try parsing an active battle controller block directly from game memory.
        for c in ctrls.iter().filter(|c| c.controller >= 1 && c.block != 0) {
            if let Ok(script) = parse_script_from_arena(s.arena(), c.block, c.block_len) {
                let meta = DisasmMeta {
                    battle: true,
                    map,
                    event: format!("battle (ctrl {})", c.controller),
                    place: String::new(),
                    level: String::new(),
                    source: format!("memory:ctrl:{}@{:#010x}", c.controller, c.block),
                    controller: i32::try_from(c.controller).unwrap_or(-1),
                    is_battle_or_monster: true,
                    controllers: ctrls.to_vec(),
                };
                if let Ok(json) = disasm_script_json_as(&script, &meta, natives, summary) {
                    return json;
                }
            }
        }
        return not_ready(
            true,
            map,
            event,
            "battle scripts are not available as a single contiguous script block in this battle",
            ctrls,
        );
    }

    // Field event script: prefer the classic archive (gives source path and level name).
    if let Some((path, ev_name, level, resolved_map, place)) =
        crate::classic::classic().resolve_event_script(map, event)
        && let Ok(bytes) = crate::classic::classic().read_archive(&path)
        && let Ok(container) = Container::parse(bytes)
    {
        let meta = DisasmMeta {
            battle: false,
            map: resolved_map,
            event: ev_name,
            place,
            level,
            source: path,
            controller: 0,
            is_battle_or_monster: false,
            controllers: ctrls.to_vec(),
        };
        return disasm_script_json_as(&container.script, &meta, natives, summary)
            .unwrap_or_else(|e| not_ready(false, map, event, &e, ctrls));
    }

    // Fallback: parse controller 0 directly from arena memory (works even before archive open or for modded scripts).
    if let Some(c) = target_ctrl
        && let Ok(script) = parse_script_from_arena(s.arena(), c.block, c.block_len)
    {
        let meta = DisasmMeta {
            battle: false,
            map,
            event: event.to_string(),
            place: String::new(),
            level: String::new(),
            source: format!("memory:ctrl:{}@{:#010x}", c.controller, c.block),
            controller: i32::try_from(c.controller).unwrap_or(0),
            is_battle_or_monster: false,
            controllers: ctrls.to_vec(),
        };
        return disasm_script_json_as(&script, &meta, natives, summary)
            .unwrap_or_else(|e| not_ready(false, map, event, &e, ctrls));
    }

    not_ready(
        false,
        map,
        event,
        "no event script is loaded for the current room yet",
        ctrls,
    )
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::BTreeMap;

    struct TestMem {
        bytes: BTreeMap<u32, u8>,
    }

    impl TestMem {
        fn new() -> Self {
            Self {
                bytes: BTreeMap::new(),
            }
        }

        fn map_zero(&mut self, addr: u32, len: usize) {
            for i in 0..len {
                self.bytes.entry(addr.wrapping_add(i as u32)).or_insert(0);
            }
        }

        fn put_bytes(&mut self, addr: u32, data: &[u8]) {
            for (i, &b) in data.iter().enumerate() {
                self.bytes.insert(addr.wrapping_add(i as u32), b);
            }
        }

        fn put_u8(&mut self, addr: u32, v: u8) {
            self.bytes.insert(addr, v);
        }

        fn put_u16(&mut self, addr: u32, v: u16) {
            self.put_bytes(addr, &v.to_le_bytes());
        }

        fn put_u32(&mut self, addr: u32, v: u32) {
            self.put_bytes(addr, &v.to_le_bytes());
        }

        fn is_mapped(&self, addr: u32, len: usize) -> bool {
            (0..len).all(|i| self.bytes.contains_key(&addr.wrapping_add(i as u32)))
        }
    }

    impl Mem for TestMem {
        fn image_base(&self) -> u32 {
            0x0040_0000
        }

        fn read_bytes(&self, addr: u32, out: &mut [u8]) {
            for (i, slot) in out.iter_mut().enumerate() {
                *slot = *self
                    .bytes
                    .get(&addr.wrapping_add(i as u32))
                    .unwrap_or(&0);
            }
        }

        fn write_bytes(&mut self, addr: u32, data: &[u8]) {
            self.put_bytes(addr, data);
        }
    }

    #[test]
    fn worker_reader_layout_matches_worker_offset() {
        let mut mem = TestMem::new();
        // Controller 0 sits at AtelGetCtrlWork(0) = 0x0132_5ba0.
        let ctrl0 = bridge::atel_get_ctrl_work(&mem, 0);
        mem.map_zero(ctrl0, ctrl::SIZE as usize);

        // One worker in each size class: 1 x 0x5b8, 1 x 0x558, 1 x 0x2e8, 1 x 0x558/tail actor, 1 non-actor (0x30).
        let classes = Classes {
            actors: 4,
            c5b8: 1,
            c558: 1,
            c2e8: 1,
        };
        let count: u16 = 5;
        let base: u32 = 0x0500_0000;
        let block_addr: u32 = 0x0600_0000;
        let code_off: u32 = 0x80;
        let code_len: u32 = 0x40;

        mem.put_u8(ctrl0 + ctrl::FLAGS, 1);
        mem.put_u16(ctrl0 + ctrl::WORKERS, count);
        mem.put_u16(ctrl0 + ctrl::ACTORS, classes.actors);
        mem.put_u16(ctrl0 + ctrl::CLASS_5B8, classes.c5b8);
        mem.put_u16(ctrl0 + ctrl::CLASS_558, classes.c558);
        mem.put_u16(ctrl0 + ctrl::CLASS_2E8, classes.c2e8);
        mem.put_u32(ctrl0 + ctrl::WORK, base);

        // Script block header + code bytes: 0xb5 = 0x80 | 0x35 (func), operand 0x0064.
        mem.map_zero(block_addr, 0x100);
        mem.put_u32(block_addr, code_len);
        mem.put_u32(block_addr + 0x10, 0x100);
        mem.put_u32(block_addr + block::CODE, code_off);
        mem.put_bytes(block_addr + code_off + 0x10, &[0xb5, 0x64, 0x00]);
        mem.put_bytes(block_addr + code_off + 0x18, &[0x3c]); // ret/end without operand

        // Populate each worker at base + worker_offset(index, classes).
        for idx in 0..count {
            let addr = base + worker_offset(i32::from(idx), classes);
            let size = if idx < classes.actors { 0x5b8 } else { 0x30 };
            mem.map_zero(addr, size);
            if idx < classes.actors {
                let hdr = block_addr + 0x40;
                mem.put_u32(addr + worker::HEADER, hdr);
                mem.put_u32(addr + worker::BLOCK, block_addr);
                mem.put_u16(addr + bridge::signal::sigwork::ENTRY, idx + 1);
                let lv = (idx % 3) as u8;
                mem.put_u8(addr + worker::LEVEL, lv);
                let l = bridge::script_worker_level(&mem, addr, i32::from(lv));
                mem.map_zero(l, level::SIZE as usize);
                mem.put_u8(l + level::STATE, if idx == 2 { 3 } else { 0 });
                mem.put_u8(l + LEVEL_NATIVE_WAIT, u8::from(idx == 1));
                let pc = if idx % 2 == 0 {
                    block_addr + code_off + 0x10
                } else {
                    block_addr + code_off + 0x18
                };
                mem.put_u32(l + level::PC, pc);
            }
        }

        let mut workers = Vec::new();
        read_workers(&mem, |a, l| mem.is_mapped(a, l), &mut workers);
        assert_eq!(workers.len(), usize::from(count));

        for (i, w) in workers.iter().enumerate() {
            let expected_addr = base + worker_offset(i as i32, classes);
            assert_eq!(w.controller, 0);
            assert_eq!(w.index, i as u16);
            assert_eq!(w.address, expected_addr, "worker {i} offset mismatch");
            if i < usize::from(classes.actors) {
                assert!(w.is_actor);
                assert_eq!(w.entry, (i + 1) as u16);
                assert_eq!(w.level, (i % 3) as u8);
                assert_eq!(w.wait, if i == 2 { 3 } else { 0 });
                assert_eq!(w.native_wait, i == 1);
                if i % 2 == 0 {
                    assert_eq!(w.pc_offset, Some(0x10));
                    assert_eq!(w.instruction, Some((0x35, 0x0064)));
                } else {
                    assert_eq!(w.pc_offset, Some(0x18));
                    assert_eq!(w.instruction, Some((0x3c, 0x0000)));
                }
            } else {
                assert!(!w.is_actor);
                assert_eq!(w.pc, 0);
                assert_eq!(w.pc_offset, None);
                assert_eq!(w.instruction, None);
            }
        }

        // Verify binary "ATLW" encoding matches header + record layout.
        let mut encoded = Vec::new();
        let pairs: Vec<(LiveWorker, bool)> = workers
            .iter()
            .enumerate()
            .map(|(i, w)| (w.clone(), i == 0))
            .collect();
        encode_workers(42, &pairs, &mut encoded);
        assert_eq!(
            encoded.len(),
            WORKERS_HEADER_LEN + usize::from(count) * WORKER_RECORD_LEN
        );
        assert_eq!(&encoded[0..4], &WORKERS_MAGIC);
        assert_eq!(u64::from_le_bytes(encoded[4..12].try_into().unwrap()), 42);
        assert_eq!(
            u32::from_le_bytes(encoded[12..16].try_into().unwrap()),
            u32::from(count)
        );
        let rec0 = &encoded[WORKERS_HEADER_LEN..WORKERS_HEADER_LEN + WORKER_RECORD_LEN];
        assert_eq!(rec0[0], 0); // controller
        assert_eq!(rec0[1], 0); // level
        assert_eq!(rec0[2], 0); // wait
        assert_eq!(
            rec0[3],
            FLAG_HAS_INSTRUCTION | FLAG_PC_MOVED | FLAG_IS_ACTOR | FLAG_HAS_PC_OFFSET
        );
        assert_eq!(u32::from_le_bytes(rec0[12..16].try_into().unwrap()), 0x10);
        assert_eq!(rec0[16], 0x35);
        assert_eq!(u16::from_le_bytes(rec0[18..20].try_into().unwrap()), 0x0064);
    }

    #[test]
    fn besaid_beach_disassembly_round_trips_byte_exact_and_annotates_natives() {
        let Some(game_dir) = std::env::var_os("FFX_GAME_DIR") else {
            crate::test_support::skipped("atel_view::besaid_beach_disassembly_round_trips_byte_exact_and_annotates_natives");
            return;
        };
        let game_dir = PathBuf::from(game_dir);
        let importer = ffx_import::Importer::open(&game_dir).expect("open classic importer");
        // Besaid beach (map 70 -> bsil0200.ebp).
        let table = importer.map_table();
        let event = table
            .levels
            .iter()
            .flat_map(|l| l.events.iter().map(move |e| (l, e)))
            .find(|(_, e)| e.map == 70 || e.name.eq_ignore_ascii_case("bsil0200"))
            .expect("Besaid beach event in map table");
        let raw = importer.read(&event.1.script).expect("read Besaid beach .ebp");
        let container = Container::parse(raw.clone()).expect("parse Besaid beach .ebp");
        let natives = Natives::from_exe(std::fs::read(game_dir.join("FFX.exe")).expect("FFX.exe"))
            .expect("parse FFX.exe PE32");
        let names = symbol_names();
        assert!(
            names.len() > 10_000,
            "expected compact ffx.sym function table to be populated"
        );

        let annotate = |id: u16| {
            let handler = natives.handler(id)?;
            Some(match names.get(&handler) {
                Some(&name) => format!("{name} 0x{handler:08x}"),
                None => format!("0x{handler:08x}"),
            })
        };
        let disasm = ffx_script::disassemble_annotated(&container.script, &annotate)
            .expect("disassemble Besaid beach");
        let reassembled =
            ffx_script::assemble(&container.script, &disasm).expect("reassemble Besaid beach");
        assert_eq!(
            reassembled.bytes(),
            container.script.bytes(),
            "script block must round-trip byte-exact"
        );
        let rebuilt_container = container
            .replace_script(&reassembled)
            .expect("replace_script in .ebp container");
        assert_eq!(
            rebuilt_container.bytes(),
            raw.as_slice(),
            ".ebp container must round-trip byte-exact"
        );

        // Also check our JSON output matches workers, entries, and resolves native names.
        let meta = DisasmMeta {
            battle: false,
            map: event.1.map,
            event: event.1.name.clone(),
            place: String::new(),
            level: event.0.level.clone(),
            source: event.1.script.clone(),
            controller: 0,
            is_battle_or_monster: false,
            controllers: vec![ControllerSummary {
                controller: 0,
                workers: event.1.entrances,
                actors: 0,
                block: 0,
                block_len: 0,
            }],
        };
        let json_text =
            disasm_script_json(&container.script, &meta, Some(&natives)).expect("disasm JSON");
        let parsed: Value = serde_json::from_str(&json_text).expect("valid JSON");
        assert_eq!(parsed["ready"], json!(true));
        let workers = parsed["workers"].as_array().expect("workers array");
        assert_eq!(workers.len(), container.script.workers().len());
        assert!(!workers.is_empty());
        let named_natives: usize = workers
            .iter()
            .flat_map(|w| w["instructions"].as_array().unwrap())
            .filter(|ins| {
                ins.get("native")
                    .and_then(Value::as_str)
                    .is_some_and(|s| !s.starts_with("0x"))
            })
            .count();
        assert!(
            named_natives > 20,
            "expected Besaid beach disassembly to annotate native function names, got {named_natives}"
        );

        // lane C2: the summary has the same workers, entries and labels, and each worker's count
        let t = std::time::Instant::now();
        let summary_text = disasm_script_json_as(&container.script, &meta, None, true).expect("summary JSON");
        let summary_ms = t.elapsed().as_secs_f64() * 1e3;
        let summary: Value = serde_json::from_str(&summary_text).expect("valid JSON");
        let sw = summary["workers"].as_array().expect("workers array");
        assert_eq!(sw.len(), workers.len());
        for (s, f) in sw.iter().zip(workers) {
            assert_eq!(s["entries"], f["entries"]);
            assert_eq!(s["labels"], f["labels"]);
            assert_eq!(s["kind"], f["kind"]);
            assert_eq!(
                s["instructionCount"].as_u64(),
                f["instructions"].as_array().map(|a| a.len() as u64)
            );
            assert!(s.get("instructions").is_none());
        }
        assert!(summary_text.len() * 4 < json_text.len(), "summary {} vs full {}", summary_text.len(), json_text.len());
        eprintln!("summary disassembly: {summary_ms:.2} ms, {} bytes (full {} bytes)", summary_text.len(), json_text.len());
    }

    #[test]
    fn sampler_detects_worker_pc_movement_across_updates() {
        let mut watch = crate::atel_stall::Watch::default();
        let base_t = Instant::now();
        let w = |index: u16, pc: u32, pc_offset: u32, wait: u8| LiveWorker {
            controller: 0,
            index,
            address: 0x0500_0000 + u32::from(index) * 0x5b8,
            entry: 0,
            level: 0,
            pc,
            pc_offset: Some(pc_offset),
            instruction: Some((0x35, 0x0064)),
            wait,
            native_wait: wait != 0,
            is_actor: true,
        };

        let seq0 = lock(published_live()).seq;
        // Update 1: initial sample (worker 0 at 0x10, worker 1 waiting at 0x20).
        let stalled1 = watch.step(base_t, 100, true, true, |out| {
            out.push(w(0, 0x0600_0090, 0x10, 0));
            out.push(w(1, 0x0600_00a0, 0x20, 2));
        });
        assert!(!stalled1);
        let seq1 = lock(published_live()).seq;
        assert!(seq1 > seq0, "expected seq to advance after update 1");

        // Update 2: worker 0's PC moves to 0x13; worker 1 stays waiting at 0x20.
        let stalled2 = watch.step(
            base_t + std::time::Duration::from_secs(1),
            101,
            true,
            true,
            |out| {
                out.push(w(0, 0x0600_0093, 0x13, 0));
                out.push(w(1, 0x0600_00a0, 0x20, 2));
            },
        );
        assert!(!stalled2, "movement must reset the stall check");

        let state = lock(published_live());
        assert!(state.seq > seq1, "expected seq to advance after update 2");
        assert_eq!(state.rows.len(), 2);
        assert_eq!(state.rows[0].0.pc_offset, Some(0x13));
        assert!(state.rows[0].1, "worker 0 PC moved across updates");
        assert_eq!(state.rows[1].0.wait, 2);
        assert!(!state.rows[1].1, "worker 1 PC did not move");
    }

    #[test]
    fn published_rows_go_stale_and_never_move_against_an_old_sample() {
        let w = |pc: u32| LiveWorker {
            controller: 0,
            index: 0,
            address: 0x0500_0000,
            entry: 0,
            level: 0,
            pc,
            pc_offset: Some(pc & 0xff),
            instruction: None,
            wait: 0,
            native_wait: false,
            is_actor: true,
        };
        let mut live = PublishedLive::default();
        assert!(!live.fresh(0), "nothing published yet");

        live.publish(10, &[w(0x0600_0010)]);
        assert!(!live.rows[0].1, "the first sample has nothing to move against");
        assert!(live.fresh(10), "parked at the boundary it was read at");
        assert!(live.fresh(11), "the update after it ran; the next boundary has not yet");
        assert!(!live.fresh(12), "a boundary went by unsampled (view closed)");

        live.publish(11, &[w(0x0600_0013)]);
        assert!(live.rows[0].1, "PC moved across adjacent boundaries");

        // The view closed for a while, the game ran on (maybe another room), the view reopened.
        live.publish(500, &[w(0x0600_0040)]);
        assert!(
            !live.rows[0].1,
            "a PC compared against a sample from before the view closed is not a move"
        );
        assert_eq!(live.frame, 500);
    }
}
