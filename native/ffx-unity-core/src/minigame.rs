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
pub const BLITZ: u8 = 6;

/// `PadIsHeldRaw` and `PadIsPressedRaw`.
pub const RAW_PAD_NATIVES: [u16; 2] = [0x0050, 0x0051];
/// `WaitFrames`.
pub const WAIT_FRAMES: u16 = 0x0000;
/// `MsgSetValue` (window, slot, kind, value): a number shown in a message window.
pub const MSG_SET_VALUE: u16 = 0x009e;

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
    if ffx_pcui::spdctrl::map_excluded(i.map, i.in_battle, i.excluded_maps, || i.story) {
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
    if i.blitz {
        return BLITZ;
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

/// A worker inside one of `loops` (its PC as a code offset).
#[must_use]
pub fn inside(loops: &[Range<u32>], pc_offset: u32) -> bool {
    loops.iter().any(|r| r.contains(&pc_offset))
}

/// The newest update's [`reason`] (low byte) and, for [`RAW_PAD`] and [`CLOCK`], the controller (bits 8..15) and
/// worker (bits 16..31) found in the loop.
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
}

#[derive(Default)]
struct Watch {
    /// Raw-pad and clock loops by script block (address, length), parsed once.
    loops: HashMap<(u32, u32), Arc<BlockLoops>>,
    workers: Vec<LiveWorker>,
    last: u32,
    /// Diagnostics (`FFXU_MINIGAME_PROFILE=b163`): only B163's markers, for the cost's before/after.
    b163_only: bool,
}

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

/// Whether a blitzball match's event runs: the game's `bltz` flag and a match/drill event's name.
fn blitz_event<S: crate::battle::Source>(src: &S) -> bool {
    let mut flag = [0u8; 1];
    if !src.read(crate::blitz::BLTZ_FLAG, &mut flag) || flag[0] == 0 {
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

/// The first worker inside a raw-pad loop and the first inside a clock loop: (controller, index) each.
type Found = (Option<(u32, u16)>, Option<(u32, u16)>);

impl Watch {
    fn scan(&mut self, arena: &Arc<Arena>, in_battle: bool) -> Found {
        self.workers.clear();
        read_workers_arena(arena, &mut self.workers);
        let mem = ArenaMem {
            arena: Arc::clone(arena),
        };
        let (mut raw, mut clock) = (None, None);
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
                    })
                    .unwrap_or_default();
                self.loops.insert(key, Arc::new(found));
            }
            let Some(l) = self.loops.get(&key) else { continue };
            if raw.is_none() && inside(&l.raw_pad, off) {
                raw = Some((w.controller, w.index));
                break;
            }
            if !self.b163_only && clock.is_none() && inside(&l.clock, off) {
                clock = Some((w.controller, w.index));
            }
        }
        (raw, clock)
    }

    fn step(&mut self, arena: &Arc<Arena>) -> u32 {
        let mem = ArenaMem {
            arena: Arc::clone(arena),
        };
        let in_battle = ffx_battle::state::bridge::STATUS.get(&mem) == 1;
        let (raw, clock) = self.scan(arena, in_battle);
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
            raw_pad: raw.is_some(),
            clock: clock.is_some(),
            blitz: !self.b163_only && blitz_event(arena),
        };
        let r = reason(&inputs);
        let (ctrl, index) = match r {
            RAW_PAD => raw.unwrap_or((0, 0)),
            CLOCK => clock.unwrap_or((0, 0)),
            _ => (0, 0),
        };
        u32::from(r) | (ctrl & 0xff) << 8 | u32::from(index) << 16
    }
}

/// Registers the observer that reads each update's mini-game, after [`crate::overdrive::observe`].
///
/// Diagnostics: `FFXU_MINIGAME_PROFILE` (Unity's `--minigame-profile[=b163]`) logs the observer's mean and p99 time
/// per update every 600 updates; `b163` keeps only B163's markers, the "before" of lane B170's cost.
pub fn observe(shared: &Arc<Shared>) {
    STATE.store(0, Ordering::Release);
    let weak = Arc::downgrade(shared.arena());
    let profile = std::env::var("FFXU_MINIGAME_PROFILE").ok();
    let watch = Mutex::new(Watch {
        b163_only: profile.as_deref() == Some("b163"),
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
                    "ffxu minigame profile ({}): updates 600 mean_ns {mean} p50_ns {} p99_ns {} max_ns {}",
                    if w.b163_only { "b163" } else { "b170" },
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
        put(&mut b, h, &4u16.to_le_bytes());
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
        // the tutorial drills play in map 356 (bltz0006), outside the booster's table
        let drill = Inputs { map: 356, ..base() };
        assert_eq!(reason(&drill), NONE, "B163 alone");
        assert_eq!(reason(&Inputs { blitz: true, ..drill }), BLITZ);
        // map 62 (real matches, bltz0000) keeps its booster reason
        assert_eq!(reason(&Inputs { map: 62, blitz: true, ..base() }), BOOSTER_MAP);
        // the Calm Lands (map 0xdf) with the trainer's clock running
        let calm = Inputs { map: 0xdf, ..base() };
        assert_eq!(reason(&calm), NONE, "walking the Calm Lands");
        assert_eq!(reason(&Inputs { clock: true, ..calm }), CLOCK);
        // the older reasons come first
        assert_eq!(reason(&Inputs { clock: true, raw_pad: true, ..calm }), RAW_PAD);
        assert_eq!(reason(&Inputs { clock: true, blitz: true, ..calm }), CLOCK);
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
