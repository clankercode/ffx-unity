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

use std::collections::HashMap;
use std::ops::Range;
use std::sync::atomic::{AtomicU32, Ordering};
use std::sync::{Arc, Mutex, PoisonError};

use ffx_bridge::Mem;
use ffx_host::arena::{Arena, ArenaMem};
use ffx_host::exec::Shared;
use ffx_script::Script;
use ffx_script::opcode::{OPCODES, Operand, by_name};
use ffx_script::vm::{block, worker};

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

/// `PadIsHeldRaw` and `PadIsPressedRaw`.
pub const RAW_PAD_NATIVES: [u16; 2] = [0x0050, 0x0051];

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
    NONE
}

/// The code ranges (code offsets, end exclusive) of every loop that calls a raw-pad native: a backward branch to
/// one of its worker's labels, from the label to the branch's end.
#[must_use]
pub fn raw_pad_loops(script: &Script) -> Vec<Range<u32>> {
    let func = by_name("func").unwrap_or(0xff);
    let func_facc = by_name("func_facc").unwrap_or(0xff);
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
            let polls = code[start..=k].iter().any(|i| {
                (i.opcode == func || i.opcode == func_facc)
                    && i.operand.is_some_and(|n| RAW_PAD_NATIVES.contains(&n))
            });
            if polls {
                out.push(target..ins.offset + ins.len());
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

/// The newest update's [`reason`] (low byte) and, for [`RAW_PAD`], the controller (bits 8..15) and worker
/// (bits 16..31) found in the loop.
static STATE: AtomicU32 = AtomicU32::new(0);

/// The newest update's mini-game: [`reason`] in the low byte; see [`STATE`].
#[must_use]
pub fn state() -> u32 {
    STATE.load(Ordering::Acquire)
}

#[derive(Default)]
struct Watch {
    /// Raw-pad loops by script block (address, length), parsed once.
    loops: HashMap<(u32, u32), Arc<[Range<u32>]>>,
    workers: Vec<LiveWorker>,
    last: u32,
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

impl Watch {
    /// The first worker inside a raw-pad loop: (controller, index).
    fn raw_pad(&mut self, arena: &Arc<Arena>) -> Option<(u32, u16)> {
        self.workers.clear();
        read_workers_arena(arena, &mut self.workers);
        let mem = ArenaMem {
            arena: Arc::clone(arena),
        };
        for w in &self.workers {
            let Some(off) = w.pc_offset else { continue };
            let Some(key) = worker_block(&mem, arena, w.address) else {
                continue;
            };
            if !self.loops.contains_key(&key) {
                if self.loops.len() >= 32 {
                    self.loops.clear();
                }
                let found: Arc<[Range<u32>]> = crate::atel_view::parse_script_from_arena(arena, key.0, key.1)
                    .map(|s| raw_pad_loops(&s))
                    .unwrap_or_default()
                    .into();
                self.loops.insert(key, found);
            }
            if self.loops.get(&key).is_some_and(|l| inside(l, off)) {
                return Some((w.controller, w.index));
            }
        }
        None
    }

    fn step(&mut self, arena: &Arc<Arena>) -> u32 {
        let mem = ArenaMem {
            arena: Arc::clone(arena),
        };
        let raw = self.raw_pad(arena);
        let in_battle = ffx_battle::state::bridge::STATUS.get(&mem) == 1;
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
        };
        let r = reason(&inputs);
        let (ctrl, index) = if r == RAW_PAD { raw.unwrap_or((0, 0)) } else { (0, 0) };
        u32::from(r) | (ctrl & 0xff) << 8 | u32::from(index) << 16
    }
}

/// Registers the observer that reads each update's mini-game, after [`crate::overdrive::observe`].
pub fn observe(shared: &Arc<Shared>) {
    let weak = Arc::downgrade(shared.arena());
    let watch = Mutex::new(Watch::default());
    shared.observers.add(Arc::new(move |_| {
        let Some(arena) = weak.upgrade() else { return };
        let mut w = watch.lock().unwrap_or_else(PoisonError::into_inner);
        let s = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| w.step(&arena))).unwrap_or(0);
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
}
