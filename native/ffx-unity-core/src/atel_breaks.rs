// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B73, atel-breaks): story-progress / storage-0 watches and opcode 0x40 instruction breakpoints.

//! Live Atel debugging seam over [`ffx_script::vm::bridge::debug_hook`]:
//! - **Memory watch:** watches story progress (`g_SaveData + 0x0bec` = `STORAGE0 + 0x0a00`, `u16`) or
//!   any storage-0 offset (`0x0000..0x0fff`, width 1/2/4), with optional target value (`becomes N`).
//!   Catches writes from Atel store opcodes (`0x20`/`0x21`/`0x23`/`0x24`), script native calls
//!   (`0x35`/`0x58`, resolving the native handler name), and non-Atel engine writes via a frame-boundary diff.
//! - **Instruction breakpoints:** uses the game's native opcode `0x40` breakpoint table at `ctrl + 0x64`
//!   (4 slots per controller). Every byte replaced with `0x40` is tracked with its block address and
//!   restored byte-exact on clear, clear-all, room change (`atel_remove_ctrl_work` + boundary check),
//!   view close, and shutdown.
//! - **Zero cost when unarmed:** exits after relaxed atomic loads with zero memory reads and zero locks.

use std::collections::VecDeque;
use std::sync::atomic::{AtomicBool, AtomicU32, AtomicU64, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError};

use ffx_bridge::Mem;
use ffx_host::arena::{Arena, ArenaMem};
use ffx_host::exec::Shared;
use ffx_script::vm::bridge::debug_hook::{self, DebugEvent, MemAccess};
use ffx_script::vm::{block, bridge, ctrl, worker};
use serde_json::{Value, json};

/// `g_SaveData` guest address.
pub const SAVE_DATA: u32 = 0x0112_ca90;
/// `g_SaveData + 0x01ec`: default base of Atel storage 0 (4 KiB event/save variable block).
pub const STORAGE0_DEFAULT_BASE: u32 = SAVE_DATA + 0x01ec;
/// Size of the storage-0 variable region in bytes.
pub const STORAGE0_SIZE: u32 = 0x1000;
/// Storage-0 offset of story progress (`g_SaveData + 0x0bec = STORAGE0 + 0x0a00`, `u16`).
pub const STORY_PROGRESS_STORAGE0_OFFSET: u32 = 0x0a00;
/// Direct guest address of story progress (`g_SaveData + 0x0bec`).
pub const STORY_PROGRESS_ADDR: u32 = SAVE_DATA + 0x0bec;

/// Maximum opcode-`0x40` breakpoint slots per controller (the game's `ctrl + 0x64` table).
pub const MAX_SLOTS_PER_CTRL: usize = 4;
/// Offset of the 4-entry breakpoint table inside a ctrl work (`4 * 0x10` bytes).
pub const CTRL_BP_TABLE: u32 = 0x64;
/// Size of one entry in `ctrl + 0x64`.
pub const CTRL_BP_ENTRY_SIZE: u32 = 0x10;
/// Offset of the debugger run state byte inside a ctrl work (0 = run, 3 = halted on BP).
pub const CTRL_DEBUG_STATE: u32 = 0x08;
/// Atel breakpoint opcode written over the first byte of a breakpointed instruction.
pub const BP_OPCODE: u8 = 0x40;

const SAVE_MAP: u32 = 0x0112_ca90;
const BTL_STATUS: u32 = 0x0112_a8e0;
const EVENT_NAME: u32 = 0x023c_bc60;
const MAX_BLOCK_BYTES: usize = 4 * 1024 * 1024;

static PENDING_OPS: AtomicBool = AtomicBool::new(false);
static STATE_GENERATION: AtomicU32 = AtomicU32::new(1);
static HIT_SEQ: AtomicU64 = AtomicU64::new(0);
/// Set when a developer save load is requested so the bulk save-file memcpy into `g_SaveData`
/// re-baselines the boundary watch without firing a spurious engine-native hit (Atel script
/// writes in the loaded room still fire immediately via `Script_Run`).
static DEVSAVE_REBASELINE_FRAMES: std::sync::atomic::AtomicU8 = std::sync::atomic::AtomicU8::new(0);

#[derive(Debug, Clone, PartialEq, Eq)]
struct RoomKey {
    map: u16,
    battle: bool,
    event: String,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct WatchConfig {
    pub storage0_offset: u32,
    pub addr: u32,
    pub width: u8,
    pub target: Option<u32>,
    pub last_boundary_val: Option<u32>,
}

impl WatchConfig {
    fn matches(&self, old_val: u32, new_val: u32) -> bool {
        old_val != new_val && self.target.is_none_or(|t| new_val == t)
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Breakpoint {
    pub controller: u32,
    pub slot: u8,
    pub block: u32,
    pub code_offset: u32,
    pub pc: u32,
    pub orig_byte: u8,
    pub applied: bool,
    /// The `ctrl + 0x64` entry as it was before FFXU wrote it, put back byte for byte on clear.
    pub saved_entry: [u8; CTRL_BP_ENTRY_SIZE as usize],
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum HitKind {
    Watch,
    Breakpoint,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum HitSource {
    Store,
    ScriptNative,
    EngineNative,
    Breakpoint,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct BreakHit {
    pub seq: u64,
    pub kind: HitKind,
    pub source: HitSource,
    pub update: u32,
    pub controller: u32,
    pub worker: i32,
    pub entry: i32,
    pub level: u8,
    pub pc: u32,
    pub pc_offset: Option<u32>,
    pub old_value: u32,
    pub new_value: u32,
    pub storage0_offset: u32,
    pub width: u8,
    pub native_id: Option<u16>,
    pub native_name: String,
}

#[derive(Debug, Clone)]
enum FrameHit {
    Watch {
        controller: u32,
        worker: u16,
        entry: u16,
        level: u8,
        pc: u32,
        pc_offset: Option<u32>,
        storage0_offset: u32,
        width: u8,
        old_value: u32,
        new_value: u32,
        native_id: Option<u16>,
    },
    Breakpoint {
        controller: u32,
        worker: u16,
        entry: u16,
        level: u8,
        pc: u32,
        pc_offset: Option<u32>,
    },
}

#[derive(Debug, Clone)]
enum PendingOp {
    Apply(u32, u32), // (controller, code_offset)
    Remove(Breakpoint),
    ClearAll(Vec<Breakpoint>),
}

#[derive(Default)]
struct BreakState {
    watch: Option<WatchConfig>,
    breakpoints: Vec<Breakpoint>,
    pending_ops: VecDeque<PendingOp>,
    pending_frame_hit: Option<FrameHit>,
    halted_ctrl_mask: u8,
    last_hit: Option<BreakHit>,
    last_room: Option<RoomKey>,
}

fn state_mutex() -> &'static Mutex<BreakState> {
    static STATE: OnceLock<Mutex<BreakState>> = OnceLock::new();
    STATE.get_or_init(|| Mutex::new(BreakState::default()))
}

fn lock_state() -> std::sync::MutexGuard<'static, BreakState> {
    state_mutex().lock().unwrap_or_else(PoisonError::into_inner)
}

fn bump_generation() {
    STATE_GENERATION.fetch_add(1, Ordering::Release);
}

fn sync_hook_flags(st: &BreakState) {
    match &st.watch {
        Some(w) => debug_hook::set_watch(Some((w.addr, w.width))),
        None => debug_hook::set_watch(None),
    }
    let has_bps = st.breakpoints.iter().any(|b| b.applied) || !st.breakpoints.is_empty();
    debug_hook::set_breaks_active(has_bps);
    PENDING_OPS.store(!st.pending_ops.is_empty(), Ordering::Release);
}

/// Fast relaxed check for the frame-boundary observer: false when neither a watch, any breakpoint,
/// nor any queued mutation is active.
#[inline]
#[must_use]
pub(crate) fn any_armed() -> bool {
    debug_hook::watch_target().is_some()
        || debug_hook::breaks_active()
        || PENDING_OPS.load(Ordering::Relaxed)
}

/// Notes that a developer save load was just dispatched so the next boundary re-baselines the
/// watch's raw memory diff (script writes inside the loaded room still fire normally).
pub(crate) fn note_devsave_request() {
    DEVSAVE_REBASELINE_FRAMES.store(2, Ordering::Release);
}

/// Packed `(hit_seq << 32) | generation` so Unity can poll for hits/mutations with zero allocations.
#[inline]
#[must_use]
pub(crate) fn packed_seq() -> u64 {
    let hit = HIT_SEQ.load(Ordering::Acquire);
    let generation = u64::from(STATE_GENERATION.load(Ordering::Acquire));
    (hit << 32) | generation
}

/// Returns the original replaced opcode byte if an applied breakpoint sits at guest address `pc`.
#[inline]
#[must_use]
pub(crate) fn original_byte_at(pc: u32) -> Option<u8> {
    if !debug_hook::breaks_active() {
        return None;
    }
    let st = lock_state();
    st.breakpoints
        .iter()
        .find(|b| b.applied && b.pc == pc)
        .map(|b| b.orig_byte)
}

/// Restores original bytes for any applied breakpoints in `block` into a local copy of the block
/// bytes (so in-memory disassembly never displays opcode `0x40`).
pub(crate) fn mask_breakpoints_in_copy(block: u32, bytes: &mut [u8]) {
    if !debug_hook::breaks_active() || block == 0 {
        return;
    }
    let st = lock_state();
    for bp in &st.breakpoints {
        if bp.applied
            && bp.block == block
            && let Some(off) = bp.pc.checked_sub(block)
            && let Some(slot) = bytes.get_mut(off as usize)
        {
            *slot = bp.orig_byte;
        }
    }
}

/// Installs the `ffx-script` event & ctrl-remove hooks for this game run.
pub(crate) fn install_hooks() {
    debug_hook::set_event_hook(Some(Arc::new(on_script_event)));
    debug_hook::set_ctrl_remove_hook(Some(Arc::new(on_ctrl_removed)));
}

/// Clears all watches, breakpoints (restoring bytes if `shared` is still live), and hooks on stop.
pub(crate) fn reset(shared: Option<&Arc<Shared>>) {
    let removed = {
        let mut st = lock_state();
        st.watch = None;
        st.pending_frame_hit = None;
        st.halted_ctrl_mask = 0;
        st.pending_ops.clear();
        st.last_hit = None;
        st.last_room = None;
        let bps = std::mem::take(&mut st.breakpoints);
        sync_hook_flags(&st);
        bump_generation();
        bps
    };
    if let Some(s) = shared
        && !removed.is_empty()
    {
        let mut mem = ArenaMem {
            arena: Arc::clone(s.arena()),
        };
        for mut bp in removed {
            restore_bp_mem(&mut mem, |a, l| s.arena().is_mapped(a, l), &mut bp);
        }
    }
    debug_hook::set_watch(None);
    debug_hook::set_breaks_active(false);
    debug_hook::set_event_hook(None);
    debug_hook::set_ctrl_remove_hook(None);
    PENDING_OPS.store(false, Ordering::Release);
}

fn on_script_event(ev: DebugEvent) {
    let mut st = lock_state();
    match ev {
        DebugEvent::WatchWrite {
            controller,
            worker,
            entry,
            level,
            pc,
            pc_offset,
            addr,
            width,
            old_value,
            new_value,
            native_id,
        } => {
            if let Some(w) = &st.watch
                && w.addr == addr
                && w.matches(old_value, new_value)
                && st.pending_frame_hit.is_none()
            {
                st.pending_frame_hit = Some(FrameHit::Watch {
                    controller,
                    worker,
                    entry,
                    level,
                    pc,
                    pc_offset,
                    storage0_offset: w.storage0_offset,
                    width,
                    old_value,
                    new_value,
                    native_id,
                });
            }
        }
        DebugEvent::BreakpointHit {
            controller,
            worker,
            entry,
            level,
            pc,
            pc_offset,
            saved_byte: _,
        } => {
            if controller < ctrl::COUNT {
                st.halted_ctrl_mask |= 1u8 << controller;
            }
            if st.pending_frame_hit.is_none() {
                st.pending_frame_hit = Some(FrameHit::Breakpoint {
                    controller,
                    worker,
                    entry,
                    level,
                    pc,
                    pc_offset,
                });
            }
        }
    }
}

/// Runs synchronously on the game thread inside `atel_remove_ctrl_work(mem, controller)` before
/// `ctrl::FLAGS` bit 0 is cleared, restoring every written `0x40` byte on that controller.
fn on_ctrl_removed(controller: u32, mem: &mut dyn MemAccess) {
    let mut st = lock_state();
    let mut any_removed = false;
    let ctrl_addr = bridge::CTRL_WORKS.sym.wrapping_add(controller.wrapping_mul(ctrl::SIZE));
    let mut i = 0;
    while i < st.breakpoints.len() {
        if st.breakpoints[i].controller == controller {
            let mut bp = st.breakpoints.remove(i);
            restore_bp_mem_access(mem, ctrl_addr, &mut bp);
            any_removed = true;
        } else {
            i += 1;
        }
    }
    if controller < ctrl::COUNT {
        st.halted_ctrl_mask &= !(1u8 << controller);
    }
    if any_removed {
        sync_hook_flags(&st);
        bump_generation();
    }
}

// ---- Pure memory helpers (unit-tested over synthetic Mem and used live on ArenaMem) --------------

fn active_block_for_ctrl<M: Mem>(
    mem: &M,
    is_mapped: &impl Fn(u32, usize) -> bool,
    c: u32,
) -> Option<(u32, u32, u32)> {
    if !is_mapped(c, ctrl::SIZE as usize) {
        return None;
    }
    if mem.read::<u8>(c + ctrl::FLAGS) & 1 == 0 {
        return None;
    }
    let mut blk: u32 = mem.read(c + ctrl::BLOCK);
    if blk == 0 {
        let actors = mem.read::<u16>(c + ctrl::ACTORS);
        if actors > 0 {
            let base: u32 = mem.read(c + ctrl::WORK);
            if base != 0 && is_mapped(base, 0x2e8) {
                blk = mem.read(base + worker::BLOCK);
            }
        }
    }
    if blk == 0 || !is_mapped(blk, 0x38) {
        return None;
    }
    let code_len: u32 = mem.read(blk);
    let hdr_len: u32 = mem.read(blk + 0x10);
    let code_off: u32 = mem.read(blk + block::CODE);
    let block_len = hdr_len.max(code_off.saturating_add(code_len));
    if block_len < 0x38 || (block_len as usize) > MAX_BLOCK_BYTES {
        return None;
    }
    Some((blk, code_off, block_len))
}

fn storage0_base<M: Mem>(mem: &M, is_mapped: &impl Fn(u32, usize) -> bool) -> u32 {
    let c0 = bridge::atel_get_ctrl_work(mem, 0);
    if is_mapped(c0, ctrl::SIZE as usize) && mem.read::<u8>(c0 + ctrl::FLAGS) & 1 != 0 {
        let s0: u32 = mem.read(c0 + ctrl::STORAGE0);
        if s0 != 0 && is_mapped(s0, STORAGE0_SIZE as usize) {
            return s0;
        }
    }
    STORAGE0_DEFAULT_BASE
}

/// Applies `bp` into game memory (`ctrl + 0x64` slot first, then `0x40` at `bp.pc`).
pub fn apply_bp_mem<M: Mem>(
    mem: &mut M,
    is_mapped: impl Fn(u32, usize) -> bool,
    bp: &mut Breakpoint,
) -> Result<(), String> {
    if bp.applied {
        return Ok(());
    }
    if bp.controller >= ctrl::COUNT {
        return Err(format!("controller {} out of range", bp.controller));
    }
    if usize::from(bp.slot) >= MAX_SLOTS_PER_CTRL {
        return Err("breakpoint slot out of range".into());
    }
    let c = bridge::atel_get_ctrl_work(mem, bp.controller);
    let Some((blk, code_off, block_len)) = active_block_for_ctrl(mem, &is_mapped, c) else {
        return Err(format!("controller {} has no active script block", bp.controller));
    };
    if blk != bp.block {
        return Err("script block changed before breakpoint could be applied".into());
    }
    let max_off = block_len.saturating_sub(code_off);
    if bp.code_offset >= max_off {
        return Err(format!(
            "code offset {:#x} out of range (max {:#x})",
            bp.code_offset, max_off
        ));
    }
    let pc = blk.wrapping_add(code_off).wrapping_add(bp.code_offset);
    if !is_mapped(pc, 1) {
        return Err(format!("PC {pc:#x} is not mapped"));
    }
    let orig: u8 = mem.read(pc);
    if orig == BP_OPCODE {
        return Err(format!("instruction at {:#x} is already opcode 0x40", bp.code_offset));
    }

    // Write the ctrl + 0x64 slot BEFORE writing 0x40 so Script_Run can never observe an orphan 0x40.
    let e = c
        .wrapping_add(CTRL_BP_TABLE)
        .wrapping_add(u32::from(bp.slot).wrapping_mul(CTRL_BP_ENTRY_SIZE));
    let mut saved = [0_u8; CTRL_BP_ENTRY_SIZE as usize];
    mem.read_bytes(e, &mut saved);
    // `+0` >= 0 is a set entry: one FFXU didn't write is the game's own, so leave it alone.
    if i32::from_le_bytes([saved[0], saved[1], saved[2], saved[3]]) >= 0 {
        return Err(format!("breakpoint slot {} is in use by the game", bp.slot));
    }
    bp.saved_entry = saved;
    mem.write(e, i32::from(bp.slot));
    mem.write(e + 4, 0_u32);
    mem.write(e + 8, pc);
    mem.write(e + 0xc, 0_u16);
    mem.write(e + 0xe, orig);
    mem.write(e + 0xf, 0_u8);
    mem.write(pc, BP_OPCODE);

    bp.pc = pc;
    bp.orig_byte = orig;
    bp.applied = true;
    Ok(())
}

/// Restores the original byte written by `bp` and clears its `ctrl + 0x64` slot.
/// Only writes `orig_byte` back if the script block still matches and `bp.pc` still holds `0x40`.
pub fn restore_bp_mem<M: Mem>(
    mem: &mut M,
    is_mapped: impl Fn(u32, usize) -> bool,
    bp: &mut Breakpoint,
) -> bool {
    if !bp.applied {
        return false;
    }
    let mut restored_byte = false;
    let c = bridge::atel_get_ctrl_work(mem, bp.controller);
    if is_mapped(c, ctrl::SIZE as usize) {
        let cur_block = active_block_for_ctrl(mem, &is_mapped, c).map(|(b, _, _)| b);
        // Restore original opcode byte FIRST (before clearing ctrl + 0x64).
        if cur_block == Some(bp.block) && is_mapped(bp.pc, 1) && mem.read::<u8>(bp.pc) == BP_OPCODE {
            mem.write(bp.pc, bp.orig_byte);
            restored_byte = true;
        }
        let e = c
            .wrapping_add(CTRL_BP_TABLE)
            .wrapping_add(u32::from(bp.slot).wrapping_mul(CTRL_BP_ENTRY_SIZE));
        if mem.read::<u32>(e + 8) == bp.pc {
            mem.write_bytes(e, &bp.saved_entry);
        }
        if mem.read::<u8>(c + CTRL_DEBUG_STATE) == 3 {
            mem.write(c + CTRL_DEBUG_STATE, 0_u8);
        }
    }
    bp.applied = false;
    restored_byte
}

fn restore_bp_mem_access(mem: &mut dyn MemAccess, c: u32, bp: &mut Breakpoint) {
    if !bp.applied {
        return;
    }
    let mut cur_blk = mem.read_u32(c + ctrl::BLOCK);
    if cur_blk == 0 {
        let base = mem.read_u32(c + ctrl::WORK);
        if base != 0 {
            cur_blk = mem.read_u32(base + worker::BLOCK);
        }
    }
    if cur_blk == bp.block && mem.read_u8(bp.pc) == BP_OPCODE {
        mem.write_u8(bp.pc, bp.orig_byte);
    }
    let e = c
        .wrapping_add(CTRL_BP_TABLE)
        .wrapping_add(u32::from(bp.slot).wrapping_mul(CTRL_BP_ENTRY_SIZE));
    if mem.read_u32(e + 8) == bp.pc {
        for (k, &b) in (0_u32..).zip(bp.saved_entry.iter()) {
            mem.write_u8(e + k, b);
        }
    }
    if mem.read_u8(c + CTRL_DEBUG_STATE) == 3 {
        mem.write_u8(c + CTRL_DEBUG_STATE, 0);
    }
    bp.applied = false;
}

// ---- Frame-boundary observer --------------------------------------------------------------------

fn read_room_key(arena: &Arc<Arena>) -> RoomKey {
    let mem = ArenaMem {
        arena: Arc::clone(arena),
    };
    let map = if arena.is_mapped(SAVE_MAP, 2) {
        mem.read::<u16>(SAVE_MAP)
    } else {
        0
    };
    let battle = arena.is_mapped(BTL_STATUS, 1) && mem.read::<u8>(BTL_STATUS) != 0;
    let event = arena.slice(EVENT_NAME, 32).map_or_else(String::new, |bytes| {
        let end = bytes.iter().position(|&b| b == 0).unwrap_or(bytes.len());
        String::from_utf8_lossy(&bytes[..end]).into_owned()
    });
    RoomKey { map, battle, event }
}

/// Drops (and restores) every breakpoint when the room changed since `st.last_room`, else each one whose
/// controller no longer runs the block it was set in; then records `room`.
fn reconcile_breakpoints<M: Mem>(
    st: &mut BreakState,
    mem: &mut M,
    is_mapped: &impl Fn(u32, usize) -> bool,
    room: RoomKey,
) {
    let room_changed = st.last_room.as_ref().is_some_and(|prev| prev != &room);
    if room_changed && !st.breakpoints.is_empty() {
        let bps = std::mem::take(&mut st.breakpoints);
        for mut bp in bps {
            restore_bp_mem(mem, is_mapped, &mut bp);
        }
        st.halted_ctrl_mask = 0;
        bump_generation();
    } else if !st.breakpoints.is_empty() {
        let mut i = 0;
        let mut changed = false;
        while i < st.breakpoints.len() {
            let c = bridge::atel_get_ctrl_work(mem, st.breakpoints[i].controller);
            let cur_blk = active_block_for_ctrl(mem, is_mapped, c).map(|(b, _, _)| b);
            if cur_blk != Some(st.breakpoints[i].block) {
                let mut bp = st.breakpoints.remove(i);
                restore_bp_mem(mem, is_mapped, &mut bp);
                changed = true;
            } else {
                i += 1;
            }
        }
        if changed {
            bump_generation();
        }
    }
    st.last_room = Some(room);
}

/// Queues `bp` for the game thread's next boundary (the game is running). `room` is the room it was set
/// in: `last_room` is only refreshed while something is armed, so an old value from an earlier session
/// would read as a room change at that boundary and drop the new breakpoint before it is written.
fn queue_breakpoint(st: &mut BreakState, bp: Breakpoint, room: RoomKey) {
    let (controller, code_offset) = (bp.controller, bp.code_offset);
    st.breakpoints.push(bp);
    st.pending_ops.push_back(PendingOp::Apply(controller, code_offset));
    st.last_room = Some(room);
}

/// Runs on the game thread at every frame boundary when [`any_armed`] is true, right before
/// `Boundary::wait_at_frame` parks. Returns `true` when a hit just parked the game (so the caller
/// also publishes a fresh worker snapshot for the hit boundary).
pub(crate) fn observe_boundary(shared: &Arc<Shared>, update: u32) -> bool {
    let arena = shared.arena();
    let mut mem = ArenaMem {
        arena: Arc::clone(arena),
    };
    let is_mapped = |a: u32, l: usize| arena.is_mapped(a, l);
    let room = read_room_key(arena);
    let rebaseline = {
        let n = DEVSAVE_REBASELINE_FRAMES.load(Ordering::Acquire);
        if n > 0 {
            DEVSAVE_REBASELINE_FRAMES.store(n - 1, Ordering::Release);
            true
        } else {
            false
        }
    };

    let mut should_pause = false;
    {
        let mut st = lock_state();

        // 1. Auto-clear breakpoints on room change or controller block change.
        reconcile_breakpoints(&mut st, &mut mem, &is_mapped, room);

        // 2. Restore ctrl + 8 = 0 for any controller halted by a breakpoint in this update,
        // so Resume / Step 1 runs the replaced instruction on the next update.
        let halted_mask = st.halted_ctrl_mask;
        st.halted_ctrl_mask = 0;
        if halted_mask != 0 {
            for ctrl_id in 0..ctrl::COUNT {
                if halted_mask & (1u8 << ctrl_id) != 0 {
                    let c = bridge::atel_get_ctrl_work(&mem, ctrl_id);
                    if is_mapped(c, ctrl::SIZE as usize) && mem.read::<u8>(c + CTRL_DEBUG_STATE) == 3
                    {
                        mem.write(c + CTRL_DEBUG_STATE, 0_u8);
                    }
                }
            }
        }

        // 3. Process any hit recorded inside Script_Run during this update.
        if let Some(frame_hit) = st.pending_frame_hit.take() {
            let seq = HIT_SEQ.fetch_add(1, Ordering::AcqRel) + 1;
            let hit = match frame_hit {
                FrameHit::Watch {
                    controller,
                    worker,
                    entry,
                    level,
                    pc,
                    pc_offset,
                    storage0_offset,
                    width,
                    old_value,
                    new_value,
                    native_id,
                } => {
                    let (source, native_name) = match native_id {
                        Some(id) => (
                            HitSource::ScriptNative,
                            crate::atel_view::resolve_native_name(id),
                        ),
                        None => (HitSource::Store, String::new()),
                    };
                    if let Some(w) = st.watch.as_mut()
                        && is_mapped(w.addr, usize::from(w.width))
                    {
                        w.last_boundary_val =
                            Some(debug_hook::read_watch_value(&mem, w.addr, w.width));
                    }
                    BreakHit {
                        seq,
                        kind: HitKind::Watch,
                        source,
                        update,
                        controller,
                        worker: i32::from(worker),
                        entry: i32::from(entry),
                        level,
                        pc,
                        pc_offset,
                        old_value,
                        new_value,
                        storage0_offset,
                        width,
                        native_id,
                        native_name,
                    }
                }
                FrameHit::Breakpoint {
                    controller,
                    worker,
                    entry,
                    level,
                    pc,
                    pc_offset,
                } => BreakHit {
                    seq,
                    kind: HitKind::Breakpoint,
                    source: HitSource::Breakpoint,
                    update,
                    controller,
                    worker: i32::from(worker),
                    entry: i32::from(entry),
                    level,
                    pc,
                    pc_offset,
                    old_value: 0,
                    new_value: 0,
                    storage0_offset: 0,
                    width: 0,
                    native_id: None,
                    native_name: String::new(),
                },
            };
            st.last_hit = Some(hit);
            bump_generation();
            should_pause = true;
        } else if let Some(w) = st.watch.as_mut() {
            // 4. Boundary diff check for writes outside Script_Run (engine/native functions).
            if is_mapped(w.addr, usize::from(w.width)) {
                let cur = debug_hook::read_watch_value(&mem, w.addr, w.width);
                if rebaseline {
                    w.last_boundary_val = Some(cur);
                } else if let Some(prev) = w.last_boundary_val {
                    w.last_boundary_val = Some(cur);
                    if w.matches(prev, cur) {
                        let seq = HIT_SEQ.fetch_add(1, Ordering::AcqRel) + 1;
                        let storage0_offset = w.storage0_offset;
                        let width = w.width;
                        st.last_hit = Some(BreakHit {
                            seq,
                            kind: HitKind::Watch,
                            source: HitSource::EngineNative,
                            update,
                            controller: 0,
                            worker: -1,
                            entry: -1,
                            level: 0,
                            pc: 0,
                            pc_offset: None,
                            old_value: prev,
                            new_value: cur,
                            storage0_offset,
                            width,
                            native_id: None,
                            native_name: "a native function (outside Atel VM)".into(),
                        });
                        bump_generation();
                        should_pause = true;
                    }
                } else {
                    w.last_boundary_val = Some(cur);
                }
            }
        }

        // 5. Apply any queued breakpoint mutations on the game thread.
        let mut ops_changed = false;
        while let Some(op) = st.pending_ops.pop_front() {
            match op {
                PendingOp::Apply(controller, code_offset) => {
                    if let Some(pos) = st
                        .breakpoints
                        .iter()
                        .position(|b| b.controller == controller && b.code_offset == code_offset)
                    {
                        if apply_bp_mem(&mut mem, is_mapped, &mut st.breakpoints[pos]).is_err() {
                            st.breakpoints.remove(pos);
                        }
                        ops_changed = true;
                    }
                }
                PendingOp::Remove(mut bp) => {
                    restore_bp_mem(&mut mem, is_mapped, &mut bp);
                    ops_changed = true;
                }
                PendingOp::ClearAll(bps) => {
                    for mut bp in bps {
                        restore_bp_mem(&mut mem, is_mapped, &mut bp);
                    }
                    ops_changed = true;
                }
            }
        }
        if ops_changed {
            bump_generation();
        }
        sync_hook_flags(&st);
    }

    if should_pause {
        crate::game::request_break_pause();
    }
    should_pause
}

// ---- Public control API (called from C ABI on Unity's main thread) ------------------------------

/// Arms the memory-write watch on `storage0_offset` (`0x0a00` for story progress) with `width`
/// (`1 | 2 | 4`) and optional `target` (`None` = any change, `Some(n)` = becomes `n`).
pub(crate) fn set_watch(
    shared: &Arc<Shared>,
    storage0_offset: u32,
    width: u8,
    target: Option<u32>,
) -> Result<(), String> {
    if !matches!(width, 1 | 2 | 4) {
        return Err(format!("invalid watch width {width} (expected 1, 2, or 4)"));
    }
    if storage0_offset.saturating_add(u32::from(width)) > STORAGE0_SIZE {
        return Err(format!(
            "storage-0 offset {storage0_offset:#x} + width {width} exceeds 0x1000"
        ));
    }
    let arena = shared.arena();
    let mem = ArenaMem {
        arena: Arc::clone(arena),
    };
    let is_mapped = |a: u32, l: usize| arena.is_mapped(a, l);
    let base = storage0_base(&mem, &is_mapped);
    let addr = base.wrapping_add(storage0_offset);
    let initial = if is_mapped(addr, usize::from(width)) {
        Some(debug_hook::read_watch_value(&mem, addr, width))
    } else {
        None
    };

    let mut st = lock_state();
    st.watch = Some(WatchConfig {
        storage0_offset,
        addr,
        width,
        target,
        last_boundary_val: initial,
    });
    st.pending_frame_hit = None;
    sync_hook_flags(&st);
    bump_generation();
    Ok(())
}

/// Disarms the memory-write watch.
pub(crate) fn clear_watch() {
    let mut st = lock_state();
    st.watch = None;
    if matches!(st.pending_frame_hit, Some(FrameHit::Watch { .. })) {
        st.pending_frame_hit = None;
    }
    sync_hook_flags(&st);
    bump_generation();
}

/// Sets an instruction breakpoint on `(controller, code_offset)`.
/// Applies synchronously if `game` is currently parked at its frame boundary, otherwise queues
/// the memory write for the game thread at the next boundary.
pub(crate) fn set_breakpoint(
    game: &crate::game::Game,
    controller: u32,
    code_offset: u32,
) -> Result<(), String> {
    if controller >= ctrl::COUNT {
        return Err(format!("controller {controller} out of range"));
    }
    let Some(shared) = game.shared() else {
        return Err("game has not booted yet".into());
    };
    let arena = shared.arena();
    let mem = ArenaMem {
        arena: Arc::clone(arena),
    };
    let is_mapped = |a: u32, l: usize| arena.is_mapped(a, l);
    let c = bridge::atel_get_ctrl_work(&mem, controller);
    let Some((blk, code_off, block_len)) = active_block_for_ctrl(&mem, &is_mapped, c) else {
        return Err(format!("controller {controller} is not active"));
    };
    let max_off = block_len.saturating_sub(code_off);
    if code_offset >= max_off {
        return Err(format!(
            "code offset {code_offset:#x} out of range (max {max_off:#x})"
        ));
    }
    let pc = blk.wrapping_add(code_off).wrapping_add(code_offset);
    if !is_mapped(pc, 1) {
        return Err(format!("PC {pc:#x} is not mapped"));
    }
    let orig_byte: u8 = mem.read(pc);

    // If the game is currently parked, apply synchronously under the boundary lock.
    let applied_now = game.with_parked_boundary(|s| -> Result<(), String> {
        let mut st = lock_state();
        if st
            .breakpoints
            .iter()
            .any(|b| b.controller == controller && b.code_offset == code_offset)
        {
            return Err("breakpoint already set at this offset".into());
        }
        let slot = free_slot_for(&st.breakpoints, controller)
            .ok_or_else(|| format!("at most {MAX_SLOTS_PER_CTRL} breakpoints per controller"))?;
        let mut bp = Breakpoint {
            controller,
            slot,
            block: blk,
            code_offset,
            pc,
            orig_byte,
            applied: false,
            saved_entry: [0; CTRL_BP_ENTRY_SIZE as usize],
        };
        let mut m = ArenaMem {
            arena: Arc::clone(s.arena()),
        };
        apply_bp_mem(&mut m, |a, l| s.arena().is_mapped(a, l), &mut bp)?;
        debug_hook::clear_stepped_poll();
        st.breakpoints.push(bp);
        st.last_room = Some(read_room_key(s.arena()));
        sync_hook_flags(&st);
        bump_generation();
        Ok(())
    });
    if let Some(res) = applied_now {
        return res;
    }

    // Running: queue for the game thread at the next boundary.
    let mut st = lock_state();
    if st
        .breakpoints
        .iter()
        .any(|b| b.controller == controller && b.code_offset == code_offset)
    {
        return Err("breakpoint already set at this offset".into());
    }
    let slot = free_slot_for(&st.breakpoints, controller)
        .ok_or_else(|| format!("at most {MAX_SLOTS_PER_CTRL} breakpoints per controller"))?;
    let bp = Breakpoint {
        controller,
        slot,
        block: blk,
        code_offset,
        pc,
        orig_byte,
        applied: false,
        saved_entry: [0; CTRL_BP_ENTRY_SIZE as usize],
    };
    queue_breakpoint(&mut st, bp, read_room_key(arena));
    debug_hook::clear_stepped_poll();
    sync_hook_flags(&st);
    bump_generation();
    Ok(())
}

/// Clears one instruction breakpoint and restores its replaced byte.
pub(crate) fn clear_breakpoint(
    game: &crate::game::Game,
    controller: u32,
    code_offset: u32,
) -> bool {
    if let Some(found) = game.with_parked_boundary(|s| -> bool {
        let mut st = lock_state();
        let Some(pos) = st
            .breakpoints
            .iter()
            .position(|b| b.controller == controller && b.code_offset == code_offset)
        else {
            return false;
        };
        let mut bp = st.breakpoints.remove(pos);
        let mut m = ArenaMem {
            arena: Arc::clone(s.arena()),
        };
        restore_bp_mem(&mut m, |a, l| s.arena().is_mapped(a, l), &mut bp);
        debug_hook::clear_stepped_poll();
        sync_hook_flags(&st);
        bump_generation();
        true
    }) {
        return found;
    }

    let mut st = lock_state();
    let Some(pos) = st
        .breakpoints
        .iter()
        .position(|b| b.controller == controller && b.code_offset == code_offset)
    else {
        return false;
    };
    let bp = st.breakpoints.remove(pos);
    if bp.applied {
        st.pending_ops.push_back(PendingOp::Remove(bp));
    }
    debug_hook::clear_stepped_poll();
    sync_hook_flags(&st);
    bump_generation();
    true
}

/// Clears all instruction breakpoints across every controller and restores every written byte.
pub(crate) fn clear_all_breakpoints(game: &crate::game::Game) -> usize {
    if let Some(n) = game.with_parked_boundary(|s| -> usize {
        let mut st = lock_state();
        let bps = std::mem::take(&mut st.breakpoints);
        let count = bps.len();
        let mut m = ArenaMem {
            arena: Arc::clone(s.arena()),
        };
        for mut bp in bps {
            restore_bp_mem(&mut m, |a, l| s.arena().is_mapped(a, l), &mut bp);
        }
        st.halted_ctrl_mask = 0;
        if matches!(st.pending_frame_hit, Some(FrameHit::Breakpoint { .. })) {
            st.pending_frame_hit = None;
        }
        debug_hook::clear_stepped_poll();
        sync_hook_flags(&st);
        if count > 0 {
            bump_generation();
        }
        count
    }) {
        return n;
    }

    let mut st = lock_state();
    let bps = std::mem::take(&mut st.breakpoints);
    let count = bps.len();
    let applied: Vec<Breakpoint> = bps.into_iter().filter(|b| b.applied).collect();
    if !applied.is_empty() {
        st.pending_ops.push_back(PendingOp::ClearAll(applied));
    }
    st.halted_ctrl_mask = 0;
    if matches!(st.pending_frame_hit, Some(FrameHit::Breakpoint { .. })) {
        st.pending_frame_hit = None;
    }
    debug_hook::clear_stepped_poll();
    sync_hook_flags(&st);
    if count > 0 {
        bump_generation();
    }
    count
}

/// Acknowledges/dismisses the last hit banner if its sequence number matches `hit_seq`.
pub(crate) fn ack_hit(hit_seq: u64) -> bool {
    let mut st = lock_state();
    if st.last_hit.as_ref().is_some_and(|h| h.seq == hit_seq) {
        st.last_hit = None;
        bump_generation();
        true
    } else {
        false
    }
}

fn free_slot_for(bps: &[Breakpoint], controller: u32) -> Option<u8> {
    let mut used = [false; MAX_SLOTS_PER_CTRL];
    for b in bps {
        if b.controller == controller && usize::from(b.slot) < MAX_SLOTS_PER_CTRL {
            used[usize::from(b.slot)] = true;
        }
    }
    used.iter()
        .position(|&u| !u)
        .and_then(|i| u8::try_from(i).ok())
}

/// Computes an FNV-1a 64-bit checksum over the active script block of `controller` in live game
/// memory (used by the self-test to prove byte-exact restore after clearing breakpoints).
pub(crate) fn block_checksum(shared: &Arc<Shared>, controller: u32) -> Option<(u64, u32)> {
    let arena = shared.arena();
    let mem = ArenaMem {
        arena: Arc::clone(arena),
    };
    let is_mapped = |a: u32, l: usize| arena.is_mapped(a, l);
    let c = bridge::atel_get_ctrl_work(&mem, controller);
    let (blk, _, block_len) = active_block_for_ctrl(&mem, &is_mapped, c)?;
    let bytes = arena.slice(blk, block_len)?;
    let mut hash: u64 = 0xcbf2_9ce4_8422_2325;
    for &b in bytes {
        hash ^= u64::from(b);
        hash = hash.wrapping_mul(0x0100_0000_01b3);
    }
    Some((hash, block_len))
}

/// Serializes current watch configuration, active breakpoints, and pending hit as UTF-8 JSON.
pub(crate) fn state_json(shared: Option<&Arc<Shared>>) -> String {
    let st = lock_state();
    let generation = STATE_GENERATION.load(Ordering::Acquire);

    let (current_story, current_watch_val) = match shared {
        Some(s) => {
            let arena = s.arena();
            let mem = ArenaMem {
                arena: Arc::clone(arena),
            };
            let story = if arena.is_mapped(STORY_PROGRESS_ADDR, 2) {
                Some(u32::from(mem.read::<u16>(STORY_PROGRESS_ADDR)))
            } else {
                None
            };
            let wval = st.watch.as_ref().and_then(|w| {
                if arena.is_mapped(w.addr, usize::from(w.width)) {
                    Some(debug_hook::read_watch_value(&mem, w.addr, w.width))
                } else {
                    None
                }
            });
            (story, wval)
        }
        None => (None, None),
    };

    let watch_json = match &st.watch {
        Some(w) => json!({
            "armed": true,
            "storage0Offset": w.storage0_offset,
            "addr": w.addr,
            "width": w.width,
            "hasTarget": w.target.is_some(),
            "target": w.target.unwrap_or(0),
            "current": current_watch_val.or(w.last_boundary_val).unwrap_or(0),
        }),
        None => json!({
            "armed": false,
            "storage0Offset": STORY_PROGRESS_STORAGE0_OFFSET,
            "addr": STORY_PROGRESS_ADDR,
            "width": 2,
            "hasTarget": false,
            "target": 0,
            "current": current_story.unwrap_or(0),
        }),
    };

    let bps_json: Vec<Value> = st
        .breakpoints
        .iter()
        .map(|b| {
            json!({
                "controller": b.controller,
                "slot": b.slot,
                "codeOffset": b.code_offset,
                "pc": b.pc,
                "origByte": b.orig_byte,
                "applied": b.applied,
            })
        })
        .collect();

    let hit_json = match &st.last_hit {
        Some(h) => json!({
            "seq": h.seq,
            "kind": match h.kind {
                HitKind::Watch => "watch",
                HitKind::Breakpoint => "breakpoint",
            },
            "source": match h.source {
                HitSource::Store => "store",
                HitSource::ScriptNative => "script_native",
                HitSource::EngineNative => "engine_native",
                HitSource::Breakpoint => "breakpoint",
            },
            "update": h.update,
            "controller": h.controller,
            "worker": h.worker,
            "entry": h.entry,
            "level": h.level,
            "pc": h.pc,
            "pcOffset": h.pc_offset.map_or(-1_i64, i64::from),
            "oldValue": h.old_value,
            "newValue": h.new_value,
            "storage0Offset": h.storage0_offset,
            "width": h.width,
            "nativeId": h.native_id.map_or(-1_i32, i32::from),
            "nativeName": h.native_name,
        }),
        None => Value::Null,
    };

    json!({
        "generation": generation,
        "storyProgress": current_story,
        "watch": watch_json,
        "breakpoints": bps_json,
        "hit": hit_json,
    })
    .to_string()
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::BTreeMap;

    use ffx_bridge::Host;
    use ffx_script::vm::{header, level, var};

    static TEST_LOCK: Mutex<()> = Mutex::new(());

    struct TestHost {
        bytes: BTreeMap<u32, u8>,
    }

    impl TestHost {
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

        fn snapshot_range(&self, addr: u32, len: usize) -> Vec<u8> {
            (0..len)
                .map(|i| *self.bytes.get(&addr.wrapping_add(i as u32)).unwrap_or(&0))
                .collect()
        }
    }

    impl Mem for TestHost {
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
            for (i, &b) in data.iter().enumerate() {
                self.bytes.insert(addr.wrapping_add(i as u32), b);
            }
        }
    }

    impl Host for TestHost {
        fn call(&mut self, _addr: u32, _args: &[u32]) -> u32 {
            0
        }
    }

    fn setup_ctrl_and_block(code: &[u8]) -> (TestHost, u32, u32, u32, u32) {
        let mut h = TestHost::new();
        let c = bridge::atel_get_ctrl_work(&h, 0);
        let blk = 0x0600_0000_u32;
        let w = 0x0500_0000_u32;
        let storage0 = STORAGE0_DEFAULT_BASE;

        h.map_zero(c, ctrl::SIZE as usize);
        h.map_zero(blk, 0x200);
        h.map_zero(w, 0x5b8);
        h.map_zero(storage0, STORAGE0_SIZE as usize);

        bridge::CONTEXT.set(&mut h, c);
        bridge::run::RUN_MUTEX.set(&mut h, 1);
        bridge::run::GAME_SPEED.set(&mut h, 1f32.to_bits());

        h.write(c + ctrl::FLAGS, 1_u8);
        h.write(c + ctrl::ID, 0_u16);
        h.write(c + ctrl::ACTORS, 1_u16);
        h.write(c + ctrl::WORKERS, 1_u16);
        h.write(c + ctrl::WORK, w);
        h.write(c + ctrl::BLOCK, blk);
        h.write(c + ctrl::STORAGE0, storage0);
        for s in 0..4_u32 {
            h.write(c + CTRL_BP_TABLE + s * CTRL_BP_ENTRY_SIZE, -1_i32);
        }

        h.write(blk, code.len() as u32);
        h.write(blk + 0x10, 0x200_u32);
        h.write(blk + block::CODE, 0x100_u32);
        h.write(blk + block::WORKERS, 1_u16);
        h.write(blk + block::ACTORS, 1_u16);
        h.write(blk + block::HEADERS, 0x40_u32);
        h.write_bytes(blk + 0x100, code);

        let hdr = blk + 0x40;
        h.write(hdr, 1_u8);
        h.write(hdr + header::VARS, 0x80_u32);
        // v0 = story progress (u16 at storage0 + 0x0a00), v1 = unrelated (u16 at storage0 + 0x0004)
        h.write(blk + 0x80 + var::WORD, (var::U16 << 28) | STORY_PROGRESS_STORAGE0_OFFSET);
        h.write(blk + 0x80 + var::LENGTH, 1_u16);
        h.write(blk + 0x80 + var::SIZE + var::WORD, (var::U16 << 28) | 0x0004);
        h.write(blk + 0x80 + var::SIZE + var::LENGTH, 1_u16);

        h.write(w + worker::HEADER, hdr);
        h.write(w + worker::BLOCK, blk);
        h.write(w + worker::ID, 5_u16);
        h.write(w + bridge::signal::sigwork::ENTRY, 1_u16);
        h.write(w + worker::FLAGS, 2_u16 | 4 | 8);
        h.write(w + 0x94, 1f32.to_bits());
        let l = bridge::script_worker_level(&h, w, 0);
        h.write(l + level::PC, blk + 0x100);

        (h, c, blk, w, storage0)
    }

    #[test]
    fn breakpoint_write_and_restore_are_byte_exact_across_clear_room_change_and_close() {
        let _g = TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        reset(None);

        let code = [0xae, 1, 0, 0xa0, 0, 0, 0xae, 2, 0, 0xa0, 1, 0, 0x3c];
        let (mut h, c, blk, _w, _s0) = setup_ctrl_and_block(&code);
        let original_block = h.snapshot_range(blk, 0x200);

        let mapped = |a: u32, l: usize| {
            let end = a.wrapping_add(l as u32);
            (a >= c && end <= c + ctrl::SIZE)
                || (a >= blk && end <= blk + 0x200)
                || (a >= 0x0500_0000 && end <= 0x0500_05b8)
                || (a >= STORAGE0_DEFAULT_BASE && end <= STORAGE0_DEFAULT_BASE + STORAGE0_SIZE)
        };

        // 1. Set and clear 2 breakpoints -> block bytes back exact.
        let mut bp0 = Breakpoint {
            controller: 0,
            slot: 0,
            block: blk,
            code_offset: 0,
            pc: blk + 0x100,
            orig_byte: 0,
            applied: false,
            saved_entry: [0; CTRL_BP_ENTRY_SIZE as usize],
        };
        let mut bp1 = Breakpoint {
            controller: 0,
            slot: 1,
            block: blk,
            code_offset: 3,
            pc: blk + 0x103,
            orig_byte: 0,
            applied: false,
            saved_entry: [0; CTRL_BP_ENTRY_SIZE as usize],
        };
        apply_bp_mem(&mut h, mapped, &mut bp0).unwrap();
        apply_bp_mem(&mut h, mapped, &mut bp1).unwrap();
        assert_eq!(h.read::<u8>(blk + 0x100), BP_OPCODE);
        assert_eq!(h.read::<u8>(blk + 0x103), BP_OPCODE);
        assert_ne!(h.snapshot_range(blk, 0x200), original_block);

        assert!(restore_bp_mem(&mut h, mapped, &mut bp0));
        assert!(restore_bp_mem(&mut h, mapped, &mut bp1));
        assert_eq!(
            h.snapshot_range(blk, 0x200),
            original_block,
            "script block must match byte-exact after clear"
        );
        assert_eq!(h.read::<i32>(c + CTRL_BP_TABLE), -1);
        assert_eq!(h.read::<i32>(c + CTRL_BP_TABLE + CTRL_BP_ENTRY_SIZE), -1);

        // 2. Set a breakpoint, then simulate room change via atel_remove_ctrl_work -> restored byte-exact!
        install_hooks();
        apply_bp_mem(&mut h, mapped, &mut bp1).unwrap();
        {
            let mut st = lock_state();
            st.breakpoints.push(bp1.clone());
            sync_hook_flags(&st);
        }
        assert_eq!(h.read::<u8>(blk + 0x103), BP_OPCODE);
        bridge::atel_remove_ctrl_work(&mut h, 0);
        assert_eq!(
            h.snapshot_range(blk, 0x200),
            original_block,
            "script block must match byte-exact after room change (atel_remove_ctrl_work)"
        );
        assert!(lock_state().breakpoints.is_empty());

        // 3. Re-activate ctrl, set BP, simulate close (clear_all) -> restored byte-exact!
        h.write(c + ctrl::FLAGS, 1_u8);
        bp0.applied = false;
        apply_bp_mem(&mut h, mapped, &mut bp0).unwrap();
        assert_eq!(h.read::<u8>(blk + 0x100), BP_OPCODE);
        assert!(restore_bp_mem(&mut h, mapped, &mut bp0));
        assert_eq!(
            h.snapshot_range(blk, 0x200),
            original_block,
            "script block must match byte-exact after close"
        );

        reset(None);
    }

    /// Review fix: the whole ctrl work (its `+0x64` table included) and the block are byte-exact after four
    /// breakpoints are set and cleared, whatever the table held before; a fifth gets no slot; a slot the game
    /// set itself (`+0` >= 0) is refused, not taken over.
    #[test]
    fn the_ctrl_work_and_block_are_byte_exact_after_four_breakpoints_and_the_games_slot_is_kept() {
        let _g = TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        reset(None);
        let code = [0xae, 1, 0, 0xa0, 1, 0, 0xae, 2, 0, 0xa0, 1, 0, 0x3c];
        let (mut h, c, blk, _w, _s0) = setup_ctrl_and_block(&code);
        // what an earlier user of the table may have left in the unused bytes of an empty entry
        for s in 0..4_u32 {
            let e = c + CTRL_BP_TABLE + s * CTRL_BP_ENTRY_SIZE;
            h.write(e + 4, 0x1111_0000_u32 | s);
            h.write(e + 8, 0x2222_0000_u32 | s);
            h.write(e + 0xc, 0x3333_u16);
            h.write(e + 0xe, 0x44_u8);
            h.write(e + 0xf, 0x55_u8);
        }
        let mapped = |a: u32, l: usize| {
            let end = a.wrapping_add(l as u32);
            (a >= c && end <= c + ctrl::SIZE) || (a >= blk && end <= blk + 0x200) || (a >= 0x0500_0000 && end <= 0x0500_05b8)
        };
        let ctrl_before = h.snapshot_range(c, ctrl::SIZE as usize);
        let block_before = h.snapshot_range(blk, 0x200);

        let offsets = [0_u32, 3, 6, 9];
        let mut bps = Vec::new();
        for (slot, &off) in offsets.iter().enumerate() {
            let in_use: Vec<Breakpoint> = bps.clone();
            let slot_now = free_slot_for(&in_use, 0).expect("a free slot");
            assert_eq!(usize::from(slot_now), slot);
            let mut bp = Breakpoint {
                controller: 0,
                slot: slot_now,
                block: blk,
                code_offset: off,
                pc: 0,
                orig_byte: 0,
                applied: false,
                saved_entry: [0; CTRL_BP_ENTRY_SIZE as usize],
            };
            apply_bp_mem(&mut h, mapped, &mut bp).unwrap();
            assert_eq!(h.read::<u8>(blk + 0x100 + off), BP_OPCODE);
            bps.push(bp);
        }
        assert_eq!(free_slot_for(&bps, 0), None, "a fifth breakpoint on controller 0 gets no slot");
        assert!(free_slot_for(&bps, 1).is_some(), "another controller still has its four");
        for bp in bps.iter_mut().rev() {
            assert!(restore_bp_mem(&mut h, mapped, bp));
        }
        assert_eq!(h.snapshot_range(blk, 0x200), block_before, "block byte-exact");
        assert_eq!(h.snapshot_range(c, ctrl::SIZE as usize), ctrl_before, "ctrl work byte-exact");

        // the game's own entry in slot 2: FFXU refuses the slot and leaves the entry as it was
        let e2 = c + CTRL_BP_TABLE + 2 * CTRL_BP_ENTRY_SIZE;
        h.write(e2, 7_i32);
        let ctrl_game = h.snapshot_range(c, ctrl::SIZE as usize);
        let mut bp = Breakpoint {
            controller: 0,
            slot: 2,
            block: blk,
            code_offset: 6,
            pc: 0,
            orig_byte: 0,
            applied: false,
            saved_entry: [0; CTRL_BP_ENTRY_SIZE as usize],
        };
        assert!(apply_bp_mem(&mut h, mapped, &mut bp).is_err());
        assert!(!bp.applied);
        assert_eq!(h.snapshot_range(c, ctrl::SIZE as usize), ctrl_game);
        assert_eq!(h.snapshot_range(blk, 0x200), block_before);
        reset(None);
    }

    /// Review fix: a breakpoint queued while the game runs, after an earlier session left `last_room` from
    /// another room (it is refreshed only while something is armed), is applied at the next boundary,
    /// not dropped as a "room change"; and the real interpreter then stops on it.
    #[test]
    fn a_breakpoint_queued_while_running_survives_a_stale_last_room() {
        let _g = TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        reset(None);

        let code = [0xae, 1, 0, 0xa0, 1, 0, 0xae, 2, 0, 0xa0, 1, 0, 0x3c];
        let (mut h, _c, blk, w, _s0) = setup_ctrl_and_block(&code);
        let mapped = |a: u32, l: usize| {
            let end = a.wrapping_add(l as u32);
            (a >= blk && end <= blk + 0x200)
                || (a >= bridge::CTRL_WORKS.sym && end <= bridge::CTRL_WORKS.sym + ctrl::SIZE * 7)
        };
        let old_room = RoomKey { map: 1, battle: false, event: "old".into() };
        let here = RoomKey { map: 70, battle: false, event: "here".into() };
        lock_state().last_room = Some(old_room);

        let bp = Breakpoint {
            controller: 0,
            slot: 0,
            block: blk,
            code_offset: 3,
            pc: blk + 0x103,
            orig_byte: 0xa0,
            applied: false,
            saved_entry: [0; CTRL_BP_ENTRY_SIZE as usize],
        };
        {
            let mut st = lock_state();
            queue_breakpoint(&mut st, bp, here.clone());
            sync_hook_flags(&st);
        }
        install_hooks();
        // the boundary the game thread runs next (the room key read there is the room it is in)
        {
            let mut st = lock_state();
            reconcile_breakpoints(&mut st, &mut h, &mapped, here);
            let op = st.pending_ops.pop_front();
            assert!(matches!(op, Some(PendingOp::Apply(0, 3))), "the apply is still queued: {op:?}");
            assert_eq!(st.breakpoints.len(), 1, "the breakpoint was dropped as a room change");
            apply_bp_mem(&mut h, mapped, &mut st.breakpoints[0]).unwrap();
            sync_hook_flags(&st);
        }
        assert_eq!(h.read::<u8>(blk + 0x103), BP_OPCODE);

        struct NoopNatives;
        impl bridge::run::Natives<TestHost> for NoopNatives {
            fn start(&mut self, _: &mut TestHost, _: u32, _: u32, _: u32, _: u32) {}
            fn poll(&mut self, _: &mut TestHost, _: u32, _: u32, _: u32) -> u8 {
                5
            }
            fn finish(&mut self, _: &mut TestHost, _: u32, _: u32, _: u32, _: u32) {}
        }
        let r = bridge::run::script_run(&mut h, &mut NoopNatives, w, 0, 0);
        assert_ne!(r & 0x8000, 0, "Script_Run reports the breakpoint (bit 15)");
        assert!(
            matches!(lock_state().pending_frame_hit, Some(FrameHit::Breakpoint { pc_offset: Some(3), .. })),
            "the hit is recorded at offset 3"
        );
        reset(None);
    }

    #[test]
    fn watch_seam_reports_watched_store_ignores_other_and_is_idle_when_unarmed() {
        let _g = TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        reset(None);
        assert!(!any_armed(), "nothing armed initially");

        // pushimm 7 -> popv v1 (other), pushimm 25 -> popv v0 (story progress), ret
        let code = [0xae, 7, 0, 0xa0, 1, 0, 0xae, 25, 0, 0xa0, 0, 0, 0x3c];
        let (mut h, _c, blk, w, _s0) = setup_ctrl_and_block(&code);
        h.write(STORY_PROGRESS_ADDR, 10_u16);

        struct NoopNatives;
        impl bridge::run::Natives<TestHost> for NoopNatives {
            fn start(&mut self, _: &mut TestHost, _: u32, _: u32, _: u32, _: u32) {}
            fn poll(&mut self, _: &mut TestHost, _: u32, _: u32, _: u32) -> u8 {
                5
            }
            fn finish(&mut self, h: &mut TestHost, _: u32, _: u32, _: u32, s: u32) {
                bridge::atel_push_stack_integer(h, s, 0);
            }
        }

        // Run unarmed: nothing runs and no hit is recorded.
        install_hooks();
        assert!(!any_armed());
        bridge::run::script_run(&mut h, &mut NoopNatives, w, 0, 0);
        assert!(lock_state().pending_frame_hit.is_none());

        // Reset PC & story progress, arm watch on story progress with target = 25.
        let l = bridge::script_worker_level(&h, w, 0);
        h.write(l + level::PC, blk + 0x100);
        h.write(STORY_PROGRESS_ADDR, 10_u16);
        {
            let mut st = lock_state();
            st.watch = Some(WatchConfig {
                storage0_offset: STORY_PROGRESS_STORAGE0_OFFSET,
                addr: STORY_PROGRESS_ADDR,
                width: 2,
                target: Some(25),
                last_boundary_val: Some(10),
            });
            sync_hook_flags(&st);
        }
        assert!(any_armed());

        bridge::run::script_run(&mut h, &mut NoopNatives, w, 0, 0);

        let hit = lock_state().pending_frame_hit.take();
        match hit {
            Some(FrameHit::Watch {
                controller,
                worker,
                entry,
                pc,
                pc_offset,
                old_value,
                new_value,
                native_id,
                ..
            }) => {
                assert_eq!(controller, 0);
                assert_eq!(worker, 5);
                assert_eq!(entry, 1);
                assert_eq!(pc, blk + 0x109);
                assert_eq!(pc_offset, Some(9));
                assert_eq!(old_value, 10);
                assert_eq!(new_value, 25);
                assert_eq!(native_id, None);
            }
            other => panic!("expected Watch hit for story progress store, got {other:?}"),
        }

        reset(None);
        assert!(!any_armed(), "disarmed cleanly");
    }
}
