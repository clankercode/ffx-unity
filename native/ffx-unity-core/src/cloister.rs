// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B33, cloister-skip).

//! Cloister of Trials skip: trial room detection, per-visit Destruction Sphere
//! chest tracking, safe-rule checks, step sequencing and stall fallbacks.
//!
//! All game reads go through [`Source`] / [`Overlay`] (mapped-page checked), and
//! every game call or memory write runs on the game's main thread at an update
//! boundary (`crate::game::run_frame_jobs`), re-checking the safe rules right
//! before acting.
//!
//! Addresses are `FFX.exe`'s (ffx-rust's `symbols/ffx.sym` and `ffx-script`).

use std::hash::{Hash, Hasher};
use std::sync::{Mutex, OnceLock, PoisonError};
use std::time::Instant;

use ffx_bridge::Mem;
use ffx_host::exec::Exec;
use ffx_script::vm::{Classes, block, bridge, ctrl, level, worker, worker_offset};

use crate::battle::{Overlay, Source};

/// `g_SaveData` (`0x0112ca90`): `+0` room (`u16`), `+0x11`/`+0x12` fade bytes,
/// `+0xbec` story progress (`g_SaveScenario`, `u16`), `+0xc5c` trial chest bits.
pub const SAVE_DATA: u32 = 0x0112_ca90;
pub const FADE_OFF: u32 = 0x11;
pub const STORY_OFF: u32 = 0xbec;
pub const CHEST_OFF: u32 = 0xc5c;
/// `g_CurrentMapNo` (`u16`).
pub const CURRENT_MAP: u32 = 0x012f_bc40;
/// `g_SgVCount` (`u32`, +2 per 30 Hz world update = 60 per second of game time).
pub const VCOUNT: u32 = 0x012f_b7f0;
/// Event control work 0 (`g_AtelCtrlWorks[0]`) and `g_ScriptContext`.
pub const CTRL0: u32 = 0x0132_5ba0;
pub const SCRIPT_CONTEXT: u32 = 0x0132_6b28;
/// Message window bank (`i8`) and records (8 per bank, 0x2c bytes each).
pub const WIN_BANK: u32 = 0x0132_6b82;
pub const WINDOWS: u32 = 0x0132_6d70;
pub const WINDOW_SIZE: u32 = 0x2c;
/// `g_TkEventJumpRequest` (`u32`, nonzero while a map jump is pending).
pub const JUMP_REQ: u32 = 0x0133_084c;
/// Battle state (`u8`, nonzero in battle) and `g_BtlExe` (`u8`, battle pending).
pub const BATTLE: u32 = 0x0112_a8e0;
pub const BATTLE_PENDING: u32 = 0x0112_a8e2;
/// Triangle-menu loop (`g_MovieFading`, `u32`), pause (`g_PauseOn`, `u8`) and Esc menu ptr.
pub const MENU_OPEN: u32 = 0x0134_0824;
pub const PAUSE_ON: u32 = 0x0134_0828;
pub const ESC_MENU: u32 = 0x00cc_c870;
/// `g_EventName` (NUL-terminated string, up to 24 bytes).
pub const EVENT_NAME: u32 = 0x023c_bc60;
/// `AtelRegistSignal(from, to, kind, level, entry)` (cdecl).
const ATEL_REGIST_SIGNAL: u32 = 0x0086_e990;
/// `TkSetEventJump(map, entrance)` (cdecl).
const TK_SET_EVENT_JUMP: u32 = 0x0088_ea60;

/// 8 s of game time (60 `g_SgVCount` ticks per second).
pub const STALL_VCOUNT: u32 = 8 * 60;
/// At least 1 s of wall time without progress before firing a stall fallback.
pub const STALL_WALL_MS: u64 = 1_000;
/// Time the chest bit must stay set with no open message window before advancing.
pub const CHEST_SETTLE_MS: u64 = 300;
/// Give up waiting for a chest request 20 s after it ran (the request is never re-sent).
pub const CHEST_TIMEOUT_MS: u64 = 20_000;
/// Wall cap for a skip that has not sent any irreversible request yet.
pub const START_TIMEOUT_MS: u64 = 60_000;

/// Binary encoding header (`native/include/ffx_unity_cloister.h`).
pub const MAGIC: [u8; 4] = *b"FXCL";
pub const VERSION: u16 = 1;
pub const BYTES: usize = 64;

/// Trial identifiers.
pub const TRIAL_NONE: u8 = 0;
pub const TRIAL_BESAID: u8 = 1;
pub const TRIAL_KILIKA: u8 = 2;
pub const TRIAL_DJOSE: u8 = 3;
pub const TRIAL_MACALANIA: u8 = 4;
pub const TRIAL_BEVELLE: u8 = 5;
pub const TRIAL_ZANARKAND: u8 = 6;

/// Skip state values reported in [`Record::skip_state`].
pub const STATE_IDLE: u8 = 0;
pub const STATE_OPENING_CHEST: u8 = 1;
pub const STATE_STEPPING: u8 = 2;
pub const STATE_FALLBACK: u8 = 3;
pub const STATE_DONE: u8 = 4;
pub const STATE_STOPPED: u8 = 5;

/// Stop reasons reported in [`Record::stop_reason`].
pub const STOP_NONE: u8 = 0;
pub const STOP_CHOICE: u8 = 1;
pub const STOP_BATTLE: u8 = 2;
pub const STOP_CHEST_TIMEOUT: u8 = 3;
pub const STOP_TIMEOUT: u8 = 4;
pub const STOP_CANCELLED: u8 = 5;
pub const STOP_UNSAFE: u8 = 6;
/// The player left the trial room before the skip sent its completion entries.
pub const STOP_LEFT: u8 = 7;

/// Bit flags in [`Record::flags`].
pub const FLAG_PRIZE_TAKEN: u8 = 1 << 0;
pub const FLAG_USED_FALLBACK: u8 = 1 << 1;
pub const FLAG_CHEST_IN_FLIGHT: u8 = 1 << 2;
pub const FLAG_CHEST_TIMED_OUT: u8 = 1 << 3;
pub const FLAG_PLAYER_CONTROL: u8 = 1 << 4;
pub const FLAG_ANY_MSG_OPEN: u8 = 1 << 5;
pub const FLAG_CHOICE_OPEN: u8 = 1 << 6;
/// The chest's per-room opened flag is set (or its Anima bit in `save+0xc5c` when the room
/// uses that bit directly on load, as in Besaid/Bevelle/Zanarkand).
pub const FLAG_ROOM_FLAG_OPEN: u8 = 1 << 7;

/// One completion script entry to request (`AtelRegistSignal(0xffff, worker, 0, 1, entry)`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Step {
    pub worker: u16,
    pub entry: u16,
    /// Story value this step leaves when done, if the next step must wait for it.
    pub done_story: Option<u16>,
}

/// A Destruction Sphere chest's check entry (`AtelRegistSignal(0, worker, 0, 2, entry)`),
/// its Anima bit in `g_SaveData + 0xc5c`, its optional per-room opened flag written after
/// `GiveEventReward` (`0x015b`) and checked on room load, and an optional entry-table PC
/// override when the entry starts with a player-position guard.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Chest {
    pub worker: u16,
    pub entry: u16,
    pub save_offset: u32,
    pub bit: u8,
    pub room_flag: Option<(u32, u8)>,
    pub entry_pc_override: Option<(u32, u32)>,
}

/// Exact verified stuck state that allows a trial's stall fallback.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Stall {
    /// Worker `worker` stuck in `entry` at `level` and exact code-relative `pc`.
    Worker {
        worker: u16,
        entry: u16,
        level: u8,
        pc: u32,
    },
    /// Story stays at exactly `story` and `worker` is not running `entry`.
    StoryNotRunning {
        story: u16,
        worker: u16,
        entry: u16,
    },
}

/// The completion entry's own final writes when a verified stall occurs.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Tail {
    pub story: Option<u16>,
    pub map: u16,
    pub entrance: u16,
    pub fade: Option<[u8; 2]>,
}

/// Static definition of one Cloister of Trials room.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Trial {
    pub id: u8,
    pub room: u16,
    pub name: &'static str,
    /// Lowest story value at which the trial is really unsolved: the room's own completion entry
    /// runs only from here. Below it the room is passed through already solved (Macalania's way in
    /// at 1530, before Seymour), so there is nothing to skip.
    pub unsolved_from: u16,
    pub done_story: u16,
    pub steps: &'static [Step],
    pub chest: Option<Chest>,
    pub stall: Option<Stall>,
    pub tail: Option<Tail>,
}

const BESAID_STEPS: [Step; 1] = [Step {
    worker: 30,
    entry: 5,
    done_story: Some(164),
}];
const KILIKA_STEPS: [Step; 1] = [Step {
    worker: 37,
    entry: 4,
    done_story: None,
}];
const DJOSE_STEPS: [Step; 2] = [
    Step {
        worker: 6,
        entry: 6,
        done_story: Some(998),
    },
    Step {
        worker: 66,
        entry: 4,
        done_story: None,
    },
];
// After Seymour and Shiva (story 1545) the party comes back in from the antechamber (80, entrance 1).
// Crossing the intact ice bridge (z = 52) runs mcyt0500 w35 e4 (1542 <= story < 1550), which shatters
// the bridge and writes story = 1550 — that is the START of the trial, not its completion. Solving
// the puzzle rebuilds the bridge and writes save+0x486 = 1 while leaving story = 1550; the story only
// advances past the trial on leaving forward through the Great Hall door: w44 e4 -> MapChange(106, 1),
// where mcyt0200 w35 e1 (1545 <= story <= 1552) runs the escape and w35 e11 writes 1557 -> road 153.
// w45 e4 is the antechamber door the party came in by (-> 80, entrance 0). So Macalania is unsolved
// for 1542 <= story < 1557 (both 1545 before the collapse and 1550 after), and skipping only needs
// w44 e4 (like Kilika's w37 e4 and Bevelle's w56 e4).
const MACALANIA_STEPS: [Step; 1] = [Step {
    worker: 44,
    entry: 4,
    done_story: None,
}];
const BEVELLE_STEPS: [Step; 1] = [Step {
    worker: 56,
    entry: 4,
    done_story: None,
}];
// Zanarkand (dome0700, map 320, lane B321): solving all 6 tile patterns runs w39 e46 (or e47),
// which sets story = 2775; walking through doorway w42 e4 at story == 2775 enters dome0200
// (map 317, ent 0), where w11 e2 starts the Spectral Keeper boss fight (dome02_00, m129) and
// writes story = 2780 -> map 320 ent 1 -> w33 e2 (story = 2785 -> dome0300, map 318).
// Stopping at w42 e4 / map 317 story 2775 skips the trial to the boss instead of past it.
const ZANARKAND_STEPS: [Step; 2] = [
    Step {
        worker: 39,
        entry: 46,
        done_story: Some(2775),
    },
    Step {
        worker: 42,
        entry: 4,
        done_story: None,
    },
];

/// Every Cloister of Trials room supported by the skip.
pub const TRIALS: [Trial; 6] = [
    Trial {
        id: TRIAL_BESAID,
        room: 122,
        name: "Besaid",
        unsolved_from: 0,
        done_story: 164,
        steps: &BESAID_STEPS,
        chest: Some(Chest {
            worker: 16,
            entry: 2,
            save_offset: CHEST_OFF,
            bit: 1,
            room_flag: None,
            entry_pc_override: None,
        }),
        stall: Some(Stall::Worker {
            worker: 0,
            entry: 53,
            level: 3,
            pc: 0x9d8,
        }),
        tail: Some(Tail {
            story: Some(164),
            map: 103,
            entrance: 0,
            fade: Some([0, 0]),
        }),
    },
    Trial {
        id: TRIAL_KILIKA,
        room: 108,
        name: "Kilika",
        unsolved_from: 0,
        done_story: 344,
        steps: &KILIKA_STEPS,
        // klyt1000 w7 e2: takara #19 (Red Armlet); writes save+0x2b8 |= 0x20 (room load)
        // and save+0xc5c |= 0x02 (Anima) after GiveEventReward (0x015b).
        chest: Some(Chest {
            worker: 7,
            entry: 2,
            save_offset: CHEST_OFF,
            bit: 2,
            room_flag: Some((0x2b8, 0x20)),
            entry_pc_override: None,
        }),
        stall: None,
        tail: None,
    },
    Trial {
        id: TRIAL_DJOSE,
        room: 214,
        name: "Djose",
        unsolved_from: 0,
        done_story: 998,
        steps: &DJOSE_STEPS,
        // djyt0600 w24 e2: takara #484 (Magic Sphere); writes save+0xc5c |= 0x04 BEFORE 0x015b
        // and save+0x47f = 1 (room load) AFTER 0x015b.
        chest: Some(Chest {
            worker: 24,
            entry: 2,
            save_offset: CHEST_OFF,
            bit: 4,
            room_flag: Some((0x47f, 1)),
            entry_pc_override: None,
        }),
        stall: None,
        tail: None,
    },
    Trial {
        id: TRIAL_MACALANIA,
        room: 239,
        name: "Macalania",
        // mcyt0500: the way in (Great Hall -> here at 1530, before Seymour) shows the room solved.
        // After Shiva (1545), w35 e4 shatters the bridge and sets story = 1550 (trial still unsolved);
        // the trial finishes only on leaving via w44 e4 -> Great Hall (106, mcyt0200 w35 e11 writes 1557).
        unsolved_from: 1542,
        done_story: 1557,
        steps: &MACALANIA_STEPS,
        // mcyt0500 w19 e2: takara #485 (Luck Sphere); starts with a y < 75 lower-floor guard
        // (0xd13b..0xd158) before the chest body at 0xd159, then writes save+0xc5c |= 0x08 BEFORE
        // 0x015b and save+0x480 = 1 (room load) AFTER 0x015b.
        chest: Some(Chest {
            worker: 19,
            entry: 2,
            save_offset: CHEST_OFF,
            bit: 8,
            room_flag: Some((0x480, 1)),
            entry_pc_override: Some((0xd13b, 0xd159)),
        }),
        stall: None,
        tail: None,
    },
    Trial {
        id: TRIAL_BEVELLE,
        room: 306,
        name: "Bevelle",
        unsolved_from: 0,
        done_story: 2145,
        steps: &BEVELLE_STEPS,
        chest: Some(Chest {
            worker: 16,
            entry: 8,
            save_offset: CHEST_OFF,
            bit: 16,
            room_flag: None,
            entry_pc_override: None,
        }),
        stall: None,
        tail: None,
    },
    Trial {
        id: TRIAL_ZANARKAND,
        room: 320,
        name: "Zanarkand",
        unsolved_from: 0,
        done_story: 2775,
        steps: &ZANARKAND_STEPS,
        chest: Some(Chest {
            worker: 32,
            entry: 2,
            save_offset: CHEST_OFF,
            bit: 32,
            room_flag: None,
            entry_pc_override: None,
        }),
        stall: Some(Stall::StoryNotRunning {
            story: 2767,
            worker: 39,
            entry: 46,
        }),
        tail: Some(Tail {
            story: Some(2775),
            map: 317,
            entrance: 0,
            fade: None,
        }),
    },
];

impl Trial {
    /// Whether `story` lies in this trial's unsolved window.
    #[must_use]
    pub fn unsolved(&self, story: u16) -> bool {
        (self.unsolved_from..self.done_story).contains(&story)
    }
}

#[must_use]
pub fn trial_for_room(room: u16) -> Option<&'static Trial> {
    TRIALS.iter().find(|t| t.room == room)
}

#[must_use]
pub fn trial_by_id(id: u8) -> Option<&'static Trial> {
    TRIALS.iter().find(|t| t.id == id)
}

/// Snapshot of game memory relevant to a cloister skip, read at an update boundary.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct LiveState {
    pub update: u32,
    pub room: u16,
    pub map: u16,
    pub story: u16,
    pub event_name: [u8; 24],
    pub ctx: u32,
    pub player_control: bool,
    pub jump_req: u32,
    pub battle: u8,
    pub battle_pending: u8,
    pub menu_open: u32,
    pub pause_on: u8,
    pub esc_open: bool,
    pub any_msg_open: bool,
    pub choice_open: bool,
    pub chest_open: bool,
    pub room_flag_open: bool,
    pub chest_bits: u8,
    pub vcount: u32,
    pub stalled: bool,
    pub progress_hash: u64,
}

impl LiveState {
    /// Whether the event's controller is current and nothing blocks acting on the game.
    #[must_use]
    pub fn safe_now(&self) -> bool {
        self.ctx == CTRL0
            && self.jump_req == 0
            && self.battle == 0
            && self.battle_pending == 0
            && self.menu_open == 0
            && self.pause_on == 0
            && !self.esc_open
    }

    /// Safe now AND still in the same room and running the same event script.
    #[must_use]
    pub fn safe_to_act(&self, room: u16, event_name: &[u8; 24]) -> bool {
        self.safe_now()
            && self.room == room
            && self.map == room
            && &self.event_name == event_name
    }

    /// Unfinished trial room: room is in [`TRIALS`], `g_CurrentMapNo` agrees, and story progress
    /// is in the trial's unsolved window (`unsolved_from <= story < done_story`), the same window in
    /// which the room's own completion entry runs. One rule for every cloister: the offer, the
    /// start check and the record all use it.
    #[must_use]
    pub fn unfinished_trial(&self) -> Option<&'static Trial> {
        let t = trial_for_room(self.room)?;
        (self.map == t.room && t.unsolved(self.story)).then_some(t)
    }
}

/// Reads the live cloister state from `source`. When `scan_workers` is false and
/// `room` is not a trial room, only `room`, `map` and `story` are read.
#[must_use]
pub fn read_live<S: Source>(source: &S, update: u32, scan_workers: bool) -> LiveState {
    let mem = Overlay::new(source);
    let room: u16 = mem.read(SAVE_DATA);
    let map: u16 = mem.read(CURRENT_MAP);
    let story: u16 = mem.read(SAVE_DATA + STORY_OFF);
    let chest_bits: u8 = mem.read(SAVE_DATA + CHEST_OFF);
    let trial = trial_for_room(room);
    if trial.is_none() && !scan_workers {
        return LiveState {
            update,
            room,
            map,
            story,
            chest_bits,
            ..LiveState::default()
        };
    }

    let ctx: u32 = mem.read(SCRIPT_CONTEXT);
    let player_control = ctx != 0 && (mem.read::<u8>(ctx) & 2) != 0;
    let jump_req: u32 = mem.read(JUMP_REQ);
    let battle: u8 = mem.read(BATTLE);
    let battle_pending: u8 = mem.read(BATTLE_PENDING);
    let menu_open: u32 = mem.read(MENU_OPEN);
    let pause_on: u8 = mem.read(PAUSE_ON);
    let esc_ptr: u32 = mem.read(ESC_MENU);
    let esc_open = esc_ptr != 0
        && (mem.read::<u8>(esc_ptr.wrapping_add(0x70)) != 0
            || mem.read::<i32>(esc_ptr.wrapping_add(0xe4)) >= 0);

    let bank = i32::from(mem.read::<i8>(WIN_BANK)).clamp(0, 1).cast_unsigned();
    let mut any_msg_open = false;
    let mut choice_open = false;
    for i in 0..8u32 {
        let w = WINDOWS + (bank * 8 + i) * WINDOW_SIZE;
        let state: u16 = mem.read(w + 0x14);
        if matches!(state, 1 | 2) {
            any_msg_open = true;
            let flags: u16 = mem.read(w + 0x16);
            let mode: u8 = mem.read(w + 0x1d);
            if (flags & 0xf) != 0 || (flags >> 8) != 0 || (mode & 0x62) != 0 {
                choice_open = true;
            }
        }
    }

    let event_name = read_event_name(&mem);
    let (chest_open, room_flag_open) = match trial.and_then(|t| t.chest) {
        Some(c) => {
            let anima_open = (mem.read::<u8>(SAVE_DATA + c.save_offset) & c.bit) != 0;
            let room_open = c.room_flag.map_or(anima_open, |(off, mask)| {
                (mem.read::<u8>(SAVE_DATA + off) & mask) != 0
            });
            (anima_open && room_open, room_open)
        }
        None => (false, false),
    };
    let vcount: u32 = mem.read(VCOUNT);

    let (stalled, progress_hash) = if scan_workers {
        let stalled = trial
            .and_then(|t| t.stall)
            .is_some_and(|s| is_stalled(&mem, story, s));
        let hash = owner_progress_hash(&mem, story);
        (stalled, hash)
    } else {
        (false, 0)
    };

    LiveState {
        update,
        room,
        map,
        story,
        event_name,
        ctx,
        player_control,
        jump_req,
        battle,
        battle_pending,
        menu_open,
        pause_on,
        esc_open,
        any_msg_open,
        choice_open,
        chest_open,
        room_flag_open,
        chest_bits,
        vcount,
        stalled,
        progress_hash,
    }
}

fn read_event_name(mem: &impl Mem) -> [u8; 24] {
    let mut raw = [0u8; 24];
    let mut len = 0usize;
    for (i, slot) in raw.iter_mut().enumerate() {
        let b: u8 = mem.read(EVENT_NAME + i as u32);
        if b == 0 {
            break;
        }
        *slot = b;
        len = i + 1;
    }
    let slice = &raw[..len];
    let start = slice.iter().rposition(|&b| b == b'/').map_or(0, |i| i + 1);
    let mut out = [0u8; 24];
    let tail = &slice[start..];
    out[..tail.len()].copy_from_slice(tail);
    out
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct WorkerState {
    entry: u16,
    level: u8,
    pc: Option<u32>,
}

fn read_worker_state(mem: &impl Mem, index: u16) -> Option<WorkerState> {
    let count: u16 = mem.read(CTRL0 + ctrl::WORKERS);
    let base: u32 = mem.read(CTRL0 + ctrl::WORK);
    if base == 0 || count > 256 || index >= count {
        return None;
    }
    let classes = Classes {
        actors: mem.read(CTRL0 + ctrl::ACTORS),
        c5b8: mem.read(CTRL0 + ctrl::CLASS_5B8),
        c558: mem.read(CTRL0 + ctrl::CLASS_558),
        c2e8: mem.read(CTRL0 + ctrl::CLASS_2E8),
    };
    if classes.actors > count
        || u32::from(classes.actors)
            < u32::from(classes.c5b8) + u32::from(classes.c558) + u32::from(classes.c2e8)
    {
        return None;
    }
    let w = base.checked_add(worker_offset(i32::from(index), classes))?;
    let entry: u16 = mem.read(w.checked_add(bridge::signal::sigwork::ENTRY)?);
    let lv: u8 = if index < classes.actors { mem.read(w.checked_add(worker::LEVEL)?) } else { 0 };
    let pc = || {
        if index >= classes.actors || lv > 8 {
            return None;
        }
        let blk: u32 = mem.read(w.checked_add(worker::BLOCK)?);
        if blk == 0 {
            return None;
        }
        let code_start = blk.checked_add(mem.read(blk.checked_add(block::CODE)?))?;
        let level_at = w.checked_add(worker::LEVELS)?.checked_add(u32::from(lv) * level::SIZE)?;
        mem.read::<u32>(level_at.checked_add(level::PC)?).checked_sub(code_start)
    };
    Some(WorkerState { entry, level: lv, pc: pc() })
}

fn is_stalled(mem: &impl Mem, story: u16, stall: Stall) -> bool {
    match stall {
        Stall::Worker {
            worker: w,
            entry,
            level: lv,
            pc,
        } => read_worker_state(mem, w)
            .is_some_and(|x| x.entry == entry && x.level == lv && x.pc == Some(pc)),
        Stall::StoryNotRunning {
            story: want_story,
            worker: w,
            entry,
        } => {
            // The worker table must read (an unreadable one is not the verified state).
            story == want_story
                && read_worker_state(mem, w).is_some_and(|x| !(x.level != 0 && x.entry == entry))
        }
    }
}

fn owner_progress_hash(mem: &impl Mem, story: u16) -> u64 {
    let count: u16 = mem.read(CTRL0 + ctrl::WORKERS);
    let base: u32 = mem.read(CTRL0 + ctrl::WORK);
    let mut owners: Vec<(u8, u16, u16, Option<u32>)> = Vec::new();
    if base != 0 && count <= 256 {
        let actors: u16 = mem.read(CTRL0 + ctrl::ACTORS);
        for i in 0..actors.min(count) {
            if let Some(ws) = read_worker_state(mem, i)
                && ws.level != 0
                && ws.level <= 8
            {
                owners.push((ws.level, i, ws.entry, ws.pc));
            }
        }
    }
    owners.sort_by(|a, b| b.0.cmp(&a.0).then_with(|| a.1.cmp(&b.1)));
    owners.truncate(8);
    let mut h = std::collections::hash_map::DefaultHasher::new();
    story.hash(&mut h);
    owners.hash(&mut h);
    h.finish().max(1)
}

/// Encoded status read by Unity each frame (`ffxu_cloister_state`).
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct Record {
    pub update: u32,
    pub trial_id: u8,
    pub unfinished: bool,
    pub has_chest: bool,
    pub chest_open: bool,
    pub safe_now: bool,
    pub skip_state: u8,
    pub stop_reason: u8,
    pub flags: u8,
    pub room: u16,
    pub map: u16,
    pub story: u16,
    pub started_room: u16,
    pub step_index: u8,
    pub step_count: u8,
    pub chest_bits: u8,
    pub visit: u32,
    pub vcount: u32,
}

/// Encodes `r` into 64 little-endian bytes (`native/include/ffx_unity_cloister.h`).
#[must_use]
pub fn encode(r: &Record) -> [u8; BYTES] {
    let mut b = [0u8; BYTES];
    b[0..4].copy_from_slice(&MAGIC);
    b[4..6].copy_from_slice(&VERSION.to_le_bytes());
    b[6..8].copy_from_slice(&(BYTES as u16).to_le_bytes());
    b[8..12].copy_from_slice(&r.update.to_le_bytes());
    b[12] = r.trial_id;
    b[13] = u8::from(r.unfinished);
    b[14] = u8::from(r.has_chest);
    b[15] = u8::from(r.chest_open);
    b[16] = u8::from(r.safe_now);
    b[17] = r.skip_state;
    b[18] = r.stop_reason;
    b[19] = r.flags;
    b[20..22].copy_from_slice(&r.room.to_le_bytes());
    b[22..24].copy_from_slice(&r.map.to_le_bytes());
    b[24..26].copy_from_slice(&r.story.to_le_bytes());
    b[26..28].copy_from_slice(&r.started_room.to_le_bytes());
    b[28] = r.step_index;
    b[29] = r.step_count;
    b[30] = r.chest_bits;
    b[32..36].copy_from_slice(&r.visit.to_le_bytes());
    b[36..40].copy_from_slice(&r.vcount.to_le_bytes());
    b
}

/// One game-thread action emitted by [`Machine`] and re-verified before execution.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Action {
    Chest {
        visit: u32,
        room: u16,
        event_name: [u8; 24],
        chest: Chest,
    },
    Step {
        step_index: u8,
        room: u16,
        event_name: [u8; 24],
        worker: u16,
        entry: u16,
    },
    Tail {
        room: u16,
        event_name: [u8; 24],
        tail: Tail,
    },
}

/// Re-checks the safe rules right before `action` runs on the game thread.
#[must_use]
pub fn action_is_safe(live: &LiveState, action: &Action, current_visit: u32) -> bool {
    match *action {
        Action::Chest {
            visit,
            room,
            ref event_name,
            ..
        } => {
            visit == current_visit
                && live.safe_to_act(room, event_name)
                && !live.choice_open
                && !live.chest_open
        }
        Action::Step {
            room,
            ref event_name,
            ..
        } => live.safe_to_act(room, event_name) && !live.choice_open,
        Action::Tail {
            room,
            ref event_name,
            ..
        } => live.safe_to_act(room, event_name) && !live.choice_open && live.stalled,
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum PrizeState {
    Queued,
    Ran {
        at_ms: u64,
        ok_since_ms: Option<u64>,
        timed_out: bool,
    },
    Done,
    AlreadyOpen,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct PrizeRecord {
    visit: u32,
    room: u16,
    state: PrizeState,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct Run {
    trial_id: u8,
    room: u16,
    event_name: [u8; 24],
    take_prize: bool,
    step: usize,
    started_ms: u64,
    moved_ms: u64,
    moved_vcount: u32,
    last_hash: u64,
    tail_sent: bool,
    prize_taken: bool,
}

/// Deterministic state machine for cloister skips (pure logic, unit-tested without `Exec`).
#[derive(Debug, Default)]
pub struct Machine {
    last_room: Option<u16>,
    visit: u32,
    prize: Option<PrizeRecord>,
    run: Option<Run>,
    last_state: u8,
    last_stop: u8,
    last_started_room: u16,
    last_prize_taken: bool,
    last_used_fallback: bool,
    record: Record,
}

impl Machine {
    #[must_use]
    pub fn new() -> Self {
        Self::default()
    }

    #[must_use]
    pub fn record(&self) -> Record {
        self.record
    }

    #[must_use]
    pub fn is_active(&self) -> bool {
        self.run.is_some()
    }

    #[must_use]
    pub fn needs_worker_scan(&self) -> bool {
        self.run.is_some_and(|r| {
            r.step > 0 && trial_by_id(r.trial_id).is_some_and(|t| t.stall.is_some())
        })
    }

    #[must_use]
    pub fn visit(&self) -> u32 {
        self.visit
    }

    fn sync_visit(&mut self, room: u16) {
        if self.last_room != Some(room) {
            self.last_room = Some(room);
            self.visit = self.visit.wrapping_add(1).max(1);
            if self.prize.is_some_and(|p| p.visit != self.visit) {
                self.prize = None;
            }
        }
    }

    fn prize_in_flight(&self, room: u16) -> bool {
        self.prize.is_some_and(|p| {
            p.visit == self.visit
                && p.room == room
                && matches!(p.state, PrizeState::Queued | PrizeState::Ran { .. })
        })
    }

    fn prize_timed_out(&self, room: u16) -> bool {
        self.prize.is_some_and(|p| {
            p.visit == self.visit
                && p.room == room
                && matches!(p.state, PrizeState::Ran { timed_out: true, .. })
        })
    }

    /// Starts a skip in the current unfinished trial room, checked against the safe rules.
    pub fn start(&mut self, live: &LiveState, take_prize: bool, now_ms: u64) -> Result<(), u8> {
        self.sync_visit(live.room);
        if self.run.is_some() {
            return Err(STOP_UNSAFE);
        }
        let Some(trial) = live.unfinished_trial() else {
            self.finish_stopped(live.room, STOP_UNSAFE, false, false);
            return Err(STOP_UNSAFE);
        };
        if !live.safe_now() || live.choice_open {
            self.finish_stopped(trial.room, STOP_UNSAFE, false, false);
            return Err(STOP_UNSAFE);
        }
        if take_prize {
            if trial.chest.is_none() {
                self.finish_stopped(trial.room, STOP_UNSAFE, false, false);
                return Err(STOP_UNSAFE);
            }
            if self.prize_timed_out(trial.room) && !live.chest_open {
                self.finish_stopped(trial.room, STOP_CHEST_TIMEOUT, false, false);
                return Err(STOP_CHEST_TIMEOUT);
            }
        }
        self.last_state = if take_prize && trial.chest.is_some() && !live.chest_open {
            STATE_OPENING_CHEST
        } else {
            STATE_STEPPING
        };
        self.last_stop = STOP_NONE;
        self.last_started_room = trial.room;
        self.last_prize_taken = false;
        self.last_used_fallback = false;
        self.run = Some(Run {
            trial_id: trial.id,
            room: trial.room,
            event_name: live.event_name,
            take_prize,
            step: 0,
            started_ms: now_ms,
            moved_ms: now_ms,
            moved_vcount: live.vcount,
            last_hash: 0,
            tail_sent: false,
            prize_taken: false,
        });
        self.refresh_record(live);
        Ok(())
    }

    /// Cancels an active skip (does not drop an already-sent per-visit chest record).
    pub fn cancel(&mut self, reason: u8) -> bool {
        let Some(run) = self.run.take() else {
            return false;
        };
        if let Some(p) = self.prize
            && p.visit == self.visit
            && matches!(p.state, PrizeState::Queued)
        {
            self.prize = None;
        }
        self.finish_stopped(run.room, reason, run.prize_taken, run.tail_sent);
        self.record.skip_state = STATE_STOPPED;
        self.record.stop_reason = reason;
        self.record.started_room = run.room;
        self.record.step_index = 0;
        self.record.flags &= !(FLAG_PRIZE_TAKEN | FLAG_USED_FALLBACK);
        if run.prize_taken {
            self.record.flags |= FLAG_PRIZE_TAKEN;
        }
        if run.tail_sent {
            self.record.flags |= FLAG_USED_FALLBACK;
        }
        if !self.prize_in_flight(self.record.room) {
            self.record.flags &= !FLAG_CHEST_IN_FLIGHT;
        }
        true
    }

    /// Clears a completed (`STATE_DONE` / `STATE_STOPPED`) status back to `STATE_IDLE`.
    pub fn clear_result(&mut self) {
        if self.run.is_none() && matches!(self.last_state, STATE_DONE | STATE_STOPPED) {
            self.last_state = STATE_IDLE;
            self.last_stop = STOP_NONE;
            self.last_prize_taken = false;
            self.last_used_fallback = false;
            self.record.skip_state = STATE_IDLE;
            self.record.stop_reason = STOP_NONE;
            self.record.flags &= !(FLAG_PRIZE_TAKEN | FLAG_USED_FALLBACK);
        }
    }

    fn finish_stopped(&mut self, room: u16, reason: u8, prize_taken: bool, used_fallback: bool) {
        self.last_state = STATE_STOPPED;
        self.last_stop = reason;
        self.last_started_room = room;
        self.last_prize_taken = prize_taken;
        self.last_used_fallback = used_fallback;
    }

    /// Advances the state machine for one update boundary, returning an [`Action`] to
    /// execute if one is due now.
    pub fn tick(&mut self, live: &LiveState, now_ms: u64) -> Option<Action> {
        self.sync_visit(live.room);
        let action = self.tick_inner(live, now_ms);
        self.refresh_record(live);
        action
    }

    fn tick_inner(&mut self, live: &LiveState, now_ms: u64) -> Option<Action> {
        let Some(mut run) = self.run else {
            // Settle an in-flight chest even after the skip stopped waiting.
            if let Some(p) = self.prize.as_mut()
                && p.visit == self.visit
                && matches!(p.state, PrizeState::Ran { .. })
                && live.chest_open
            {
                p.state = PrizeState::Done;
                eprintln!(
                    "ffxu cloister: Destruction Sphere chest opened after skip stopped (room {})",
                    live.room
                );
            }
            return None;
        };

        let trial = trial_by_id(run.trial_id)?;

        // Leaving the trial room ends the skip: done once the last completion entry (or the
        // stall fallback) was sent, or the story reached the trial's done value; otherwise the
        // player walked out first and nothing was skipped.
        if live.room != run.room || live.map != run.room {
            let done = run.step >= trial.steps.len() || run.tail_sent || live.story >= trial.done_story;
            eprintln!(
                "ffxu cloister: left room {} -> {} (step {}, prize {}, fallback {}, done {done})",
                run.room, live.room, run.step, run.prize_taken, run.tail_sent
            );
            self.run = None;
            if !done {
                self.finish_stopped(run.room, STOP_LEFT, run.prize_taken, run.tail_sent);
                return None;
            }
            self.last_state = STATE_DONE;
            self.last_stop = STOP_NONE;
            self.last_started_room = run.room;
            self.last_prize_taken = run.prize_taken;
            self.last_used_fallback = run.tail_sent;
            return None;
        }

        // A choice window or a battle always stops the skip (the player's).
        if live.choice_open {
            eprintln!("ffxu cloister: choice window opened; stopping");
            self.run = None;
            self.finish_stopped(run.room, STOP_CHOICE, run.prize_taken, run.tail_sent);
            return None;
        }
        if live.battle != 0 || live.battle_pending != 0 {
            eprintln!("ffxu cloister: battle started; stopping");
            self.run = None;
            self.finish_stopped(run.room, STOP_BATTLE, run.prize_taken, run.tail_sent);
            return None;
        }

        // 60 s wall cap only before any irreversible request has been sent.
        if now_ms.saturating_sub(run.started_ms) >= START_TIMEOUT_MS
            && run.step == 0
            && !run.tail_sent
            && !self.prize_in_flight(run.room)
        {
            eprintln!("ffxu cloister: timed out waiting to start (nothing requested)");
            self.run = None;
            self.finish_stopped(run.room, STOP_TIMEOUT, run.prize_taken, run.tail_sent);
            return None;
        }

        if run.tail_sent {
            self.last_state = STATE_FALLBACK;
            self.run = Some(run);
            return None;
        }

        // Stall fallback (Besaid & Zanarkand only, exact verified stuck state).
        if run.step > 0
            && let (Some(_stall), Some(tail)) = (trial.stall, trial.tail)
        {
            if live.progress_hash != 0 && live.progress_hash != run.last_hash {
                run.last_hash = live.progress_hash;
                run.moved_ms = now_ms;
                run.moved_vcount = live.vcount;
            }
            let prev = trial.steps[run.step - 1];
            let waiting_for_done = run.step >= trial.steps.len()
                || prev.done_story.is_some_and(|s| live.story < s);
            let wall_elapsed = now_ms.saturating_sub(run.moved_ms);
            let vc_elapsed = live.vcount.wrapping_sub(run.moved_vcount);
            if waiting_for_done
                && wall_elapsed >= STALL_WALL_MS
                && vc_elapsed >= STALL_VCOUNT
                && live.stalled
                && live.safe_to_act(run.room, &run.event_name)
            {
                self.last_state = STATE_FALLBACK;
                self.run = Some(run);
                return Some(Action::Tail {
                    room: run.room,
                    event_name: run.event_name,
                    tail,
                });
            }
        }

        // Phase 1: Destruction Sphere chest (Choice 1), once per room visit.
        if run.step == 0
            && run.take_prize
            && let Some(chest) = trial.chest
        {
            self.last_state = STATE_OPENING_CHEST;
            let current_prize = self.prize.filter(|p| p.visit == self.visit && p.room == run.room);
            match current_prize.map(|p| p.state) {
                None => {
                    if live.chest_open {
                        self.prize = Some(PrizeRecord {
                            visit: self.visit,
                            room: run.room,
                            state: PrizeState::AlreadyOpen,
                        });
                    } else if live.safe_to_act(run.room, &run.event_name) {
                        self.prize = Some(PrizeRecord {
                            visit: self.visit,
                            room: run.room,
                            state: PrizeState::Queued,
                        });
                        self.run = Some(run);
                        return Some(Action::Chest {
                            visit: self.visit,
                            room: run.room,
                            event_name: run.event_name,
                            chest,
                        });
                    } else {
                        self.run = Some(run);
                        return None;
                    }
                }
                Some(PrizeState::Queued) => {
                    self.run = Some(run);
                    return None;
                }
                Some(PrizeState::Ran {
                    at_ms,
                    mut ok_since_ms,
                    mut timed_out,
                }) => {
                    if live.chest_open && !live.any_msg_open {
                        let since = *ok_since_ms.get_or_insert(now_ms);
                        if now_ms.saturating_sub(since) >= CHEST_SETTLE_MS {
                            self.prize = Some(PrizeRecord {
                                visit: self.visit,
                                room: run.room,
                                state: PrizeState::Done,
                            });
                            run.prize_taken = true;
                            eprintln!("ffxu cloister: Destruction Sphere prize taken ({})", trial.name);
                            self.run = Some(run);
                            return None;
                        }
                    } else {
                        ok_since_ms = None;
                        if !timed_out && now_ms.saturating_sub(at_ms) >= CHEST_TIMEOUT_MS {
                            timed_out = true;
                            self.prize = Some(PrizeRecord {
                                visit: self.visit,
                                room: run.room,
                                state: PrizeState::Ran {
                                    at_ms,
                                    ok_since_ms: None,
                                    timed_out,
                                },
                            });
                            eprintln!(
                                "ffxu cloister: chest did not open within {} s; stopping (request stays in flight)",
                                CHEST_TIMEOUT_MS / 1000
                            );
                            self.run = None;
                            self.finish_stopped(
                                run.room,
                                STOP_CHEST_TIMEOUT,
                                run.prize_taken,
                                run.tail_sent,
                            );
                            return None;
                        }
                    }
                    self.prize = Some(PrizeRecord {
                        visit: self.visit,
                        room: run.room,
                        state: PrizeState::Ran {
                            at_ms,
                            ok_since_ms,
                            timed_out,
                        },
                    });
                    self.run = Some(run);
                    return None;
                }
                Some(PrizeState::Done | PrizeState::AlreadyOpen) => {}
            }
        }

        // Phase 2: Trial completion entries, one step at a time.
        self.last_state = STATE_STEPPING;
        if run.step < trial.steps.len() {
            if run.step > 0 {
                let prev = trial.steps[run.step - 1];
                if prev.done_story.is_some_and(|s| live.story < s) {
                    self.run = Some(run);
                    return None;
                }
            }
            let step = trial.steps[run.step];
            if live.safe_to_act(run.room, &run.event_name) {
                self.run = Some(run);
                return Some(Action::Step {
                    step_index: run.step as u8,
                    room: run.room,
                    event_name: run.event_name,
                    worker: step.worker,
                    entry: step.entry,
                });
            }
        }

        self.run = Some(run);
        None
    }

    /// Whether `action` is still wanted now: the skip that emitted it still runs in the same
    /// room and hasn't moved past it (a cancel from Unity's thread can land between the tick
    /// that emitted it and the call), and a chest request is still the queued one.
    #[must_use]
    pub fn action_pending(&self, action: &Action) -> bool {
        let Some(run) = self.run else {
            return false;
        };
        match *action {
            Action::Chest { visit, room, .. } => {
                run.room == room
                    && visit == self.visit
                    && self.prize.is_some_and(|p| {
                        p.visit == visit && p.room == room && p.state == PrizeState::Queued
                    })
            }
            Action::Step {
                step_index, room, ..
            } => run.room == room && run.step == usize::from(step_index),
            Action::Tail { room, .. } => run.room == room && !run.tail_sent,
        }
    }

    /// Records that `action` actually ran on the game thread.
    pub fn on_action_ran(&mut self, action: &Action, now_ms: u64, vcount: u32) {
        match *action {
            Action::Chest { visit, room, .. } => {
                if let Some(p) = self.prize.as_mut()
                    && p.visit == visit
                    && p.room == room
                {
                    p.state = PrizeState::Ran {
                        at_ms: now_ms,
                        ok_since_ms: None,
                        timed_out: false,
                    };
                }
            }
            Action::Step { step_index, .. } => {
                if let Some(run) = self.run.as_mut()
                    && run.step == usize::from(step_index)
                {
                    run.step += 1;
                    run.moved_ms = now_ms;
                    run.moved_vcount = vcount;
                    run.last_hash = 0;
                }
            }
            Action::Tail { .. } => {
                if let Some(run) = self.run.as_mut() {
                    run.tail_sent = true;
                    self.last_state = STATE_FALLBACK;
                }
            }
        }
    }

    /// Records that `action` was dropped at execution time (safe check failed).
    pub fn on_action_dropped(&mut self, action: &Action) {
        if let Action::Chest { visit, room, .. } = *action
            && let Some(p) = self.prize
            && p.visit == visit
            && p.room == room
            && matches!(p.state, PrizeState::Queued)
        {
            self.prize = None;
        }
    }

    fn refresh_record(&mut self, live: &LiveState) {
        let trial = trial_for_room(live.room);
        let unfinished = live.unfinished_trial().is_some();
        let active_trial = self
            .run
            .and_then(|r| trial_by_id(r.trial_id))
            .or(trial);
        let mut flags = 0u8;
        let prize_taken = self.run.map_or(self.last_prize_taken, |r| r.prize_taken);
        let used_fallback = self.run.map_or(self.last_used_fallback, |r| r.tail_sent);
        if prize_taken {
            flags |= FLAG_PRIZE_TAKEN;
        }
        if used_fallback {
            flags |= FLAG_USED_FALLBACK;
        }
        if self.prize_in_flight(live.room) {
            flags |= FLAG_CHEST_IN_FLIGHT;
        }
        if self.prize_timed_out(live.room) {
            flags |= FLAG_CHEST_TIMED_OUT;
        }
        if live.player_control {
            flags |= FLAG_PLAYER_CONTROL;
        }
        if live.any_msg_open {
            flags |= FLAG_ANY_MSG_OPEN;
        }
        if live.choice_open {
            flags |= FLAG_CHOICE_OPEN;
        }
        if live.room_flag_open {
            flags |= FLAG_ROOM_FLAG_OPEN;
        }
        self.record = Record {
            update: live.update,
            trial_id: trial.map_or(TRIAL_NONE, |t| t.id),
            unfinished,
            has_chest: trial.is_some_and(|t| t.chest.is_some()),
            chest_open: live.chest_open,
            safe_now: live.safe_now(),
            skip_state: self.last_state,
            stop_reason: self.last_stop,
            flags,
            room: live.room,
            map: live.map,
            story: live.story,
            started_room: self.run.map_or(self.last_started_room, |r| r.room),
            step_index: self.run.map_or(0, |r| r.step as u8),
            step_count: active_trial.map_or(0, |t| t.steps.len() as u8),
            chest_bits: live.chest_bits,
            visit: self.visit,
            vcount: live.vcount,
        };
    }
}

/// Active temporary override of a worker's script entry-table offset (Macalania `w19 e2`),
/// restored on the game thread once the chest opens or the skip ends in the same room.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct EntryPcPatch {
    room: u16,
    event_name: [u8; 24],
    worker: u16,
    entry: u16,
    slot: u32,
    original_pc: u32,
    patched_pc: u32,
}

fn worker_entry_slot(mem: &impl Mem, index: u16, entry: u16) -> Option<u32> {
    let count: u16 = mem.read(CTRL0 + ctrl::WORKERS);
    let base: u32 = mem.read(CTRL0 + ctrl::WORK);
    if base == 0 || count > 256 || index >= count {
        return None;
    }
    let classes = Classes {
        actors: mem.read(CTRL0 + ctrl::ACTORS),
        c5b8: mem.read(CTRL0 + ctrl::CLASS_5B8),
        c558: mem.read(CTRL0 + ctrl::CLASS_558),
        c2e8: mem.read(CTRL0 + ctrl::CLASS_2E8),
    };
    if classes.actors > count
        || u32::from(classes.actors)
            < u32::from(classes.c5b8) + u32::from(classes.c558) + u32::from(classes.c2e8)
    {
        return None;
    }
    let w = base.checked_add(worker_offset(i32::from(index), classes))?;
    let hdr: u32 = mem.read(w.checked_add(worker::HEADER)?);
    let blk: u32 = mem.read(w.checked_add(worker::BLOCK)?);
    if hdr == 0 || blk == 0 {
        return None;
    }
    let entry_count: u16 = mem.read(hdr.checked_add(0x08)?);
    if entry >= entry_count {
        return None;
    }
    let table_off: u32 = mem.read(hdr.checked_add(0x20)?);
    blk.checked_add(table_off)?
        .checked_add(u32::from(entry).checked_mul(4)?)
}

fn apply_entry_pc_override(
    mem: &mut impl Mem,
    room: u16,
    event_name: [u8; 24],
    chest: Chest,
) -> Result<Option<EntryPcPatch>, String> {
    let Some((expect_pc, body_pc)) = chest.entry_pc_override else {
        return Ok(None);
    };
    let slot = worker_entry_slot(mem, chest.worker, chest.entry).ok_or_else(|| {
        format!(
            "cannot resolve entry table slot for w{} e{}",
            chest.worker, chest.entry
        )
    })?;
    let cur: u32 = mem.read(slot);
    if cur != expect_pc {
        return Err(format!(
            "w{} e{} entry offset 0x{cur:x} != expected 0x{expect_pc:x}",
            chest.worker, chest.entry
        ));
    }
    mem.write(slot, body_pc);
    Ok(Some(EntryPcPatch {
        room,
        event_name,
        worker: chest.worker,
        entry: chest.entry,
        slot,
        original_pc: expect_pc,
        patched_pc: body_pc,
    }))
}

fn maybe_restore_entry_patch(
    mem: &mut impl Mem,
    patch: &mut Option<EntryPcPatch>,
    live: &LiveState,
    keep_patch: bool,
) {
    let Some(p) = *patch else { return };
    if live.room != p.room || live.map != p.room || live.event_name != p.event_name {
        *patch = None;
        return;
    }
    if live.ctx != CTRL0 {
        return;
    }
    if live.chest_open || !keep_patch {
        if worker_entry_slot(mem, p.worker, p.entry) == Some(p.slot)
            && mem.read::<u32>(p.slot) == p.patched_pc
        {
            mem.write(p.slot, p.original_pc);
        }
        *patch = None;
    }
}

struct Global {
    epoch: Instant,
    machine: Machine,
    entry_patch: Option<EntryPcPatch>,
}

impl Global {
    fn new() -> Self {
        Self {
            epoch: Instant::now(),
            machine: Machine::new(),
            entry_patch: None,
        }
    }

    fn now_ms(&self) -> u64 {
        u64::try_from(self.epoch.elapsed().as_millis()).unwrap_or(u64::MAX)
    }
}

fn global() -> &'static Mutex<Global> {
    static STATE: OnceLock<Mutex<Global>> = OnceLock::new();
    STATE.get_or_init(|| Mutex::new(Global::new()))
}

/// Latest encoded record (cheap mutex copy for Unity's main thread).
#[must_use]
pub fn record() -> Record {
    global()
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
        .machine
        .record()
}

/// Starts a cloister skip on the game thread at the current update boundary.
pub fn start_on_boundary(exec: &Exec, take_prize: bool) -> Result<String, String> {
    // A skip moves the story on in the live block, and takes the player out of the shared battle's room.
    if crate::save_borrow::borrowed() {
        return Err(format!("cloister skip refused: {}", crate::save_borrow::NOT_WHILE_BORROWED));
    }
    let arena = exec.arena();
    let update = exec.shared().clock.frame();
    let live = read_live(arena, update, true);
    let mut g = global().lock().unwrap_or_else(PoisonError::into_inner);
    let now_ms = g.now_ms();
    match g.machine.start(&live, take_prize, now_ms) {
        Ok(()) => {
            let name = trial_for_room(live.room).map_or("unknown", |t| t.name);
            let line = format!(
                "cloister skip started: {name} (room {}, story {}, prize={take_prize})",
                live.room, live.story
            );
            eprintln!("ffxu cloister: {line}");
            Ok(line)
        }
        Err(reason) => {
            let line = format!("cloister skip refused (reason {reason})");
            eprintln!("ffxu cloister: {line}");
            Err(line)
        }
    }
}

/// Cancels any active skip immediately.
pub fn cancel() -> bool {
    let mut g = global().lock().unwrap_or_else(PoisonError::into_inner);
    let cancelled = g.machine.cancel(STOP_CANCELLED);
    if cancelled {
        eprintln!("ffxu cloister: cancelled");
    }
    cancelled
}

/// Clears a finished (`STATE_DONE` / `STATE_STOPPED`) result back to `STATE_IDLE`.
pub fn clear_result() {
    let mut g = global().lock().unwrap_or_else(PoisonError::into_inner);
    g.machine.clear_result();
}

/// Resets process-global cloister state when the game stops.
pub fn reset() {
    let mut g = global().lock().unwrap_or_else(PoisonError::into_inner);
    g.machine = Machine::new();
    g.entry_patch = None;
}

/// Game-thread boundary observer: updates the cloister record and executes at most
/// one due action after re-checking every safe rule. It runs inside the game's own
/// update (a hook), so a panic is caught here and ends the skip instead of unwinding
/// into the game.
pub fn observe(exec: &mut Exec) {
    let ok = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| observe_inner(exec)));
    if ok.is_err() {
        eprintln!("ffxu cloister: observer panicked; skip stopped");
        let mut g = global().lock().unwrap_or_else(PoisonError::into_inner);
        g.machine.cancel(STOP_UNSAFE);
    }
}

fn observe_inner(exec: &mut Exec) {
    if crate::save_borrow::borrowed() {
        let mut g = global().lock().unwrap_or_else(PoisonError::into_inner);
        if g.machine.cancel(STOP_UNSAFE) {
            eprintln!("ffxu cloister: stopped, the save block is borrowed");
        }
    }
    let update = exec.shared().clock.frame();
    let needs_workers = {
        let g = global().lock().unwrap_or_else(PoisonError::into_inner);
        g.machine.needs_worker_scan()
    };
    let live = read_live(exec.arena(), update, needs_workers);

    let (action, now_ms) = {
        let mut g = global().lock().unwrap_or_else(PoisonError::into_inner);
        let now_ms = g.now_ms();
        let action = g.machine.tick(&live, now_ms);
        if let Some(p) = g.entry_patch {
            let keep_patch = g.machine.is_active() && g.machine.prize_in_flight(p.room);
            let mut mem = exec.mem();
            maybe_restore_entry_patch(&mut mem, &mut g.entry_patch, &live, keep_patch);
        }
        (action, now_ms)
    };

    let Some(action) = action else { return };

    // Re-read live state and re-verify safe rules right before touching the game. The
    // lock is held from this check through the call, so a cancel from Unity's thread
    // either lands before it (and nothing is sent) or after the machine has recorded it.
    let fresh = read_live(exec.arena(), update, matches!(action, Action::Tail { .. }));
    let mut g = global().lock().unwrap_or_else(PoisonError::into_inner);
    if !g.machine.action_pending(&action) {
        eprintln!("ffxu cloister: dropped action (skip cancelled or moved on)");
        return;
    }
    let visit = g.machine.visit();
    if !action_is_safe(&fresh, &action, visit) {
        g.machine.on_action_dropped(&action);
        g.machine.refresh_record(&fresh);
        eprintln!("ffxu cloister: dropped action (unsafe at execution time)");
        return;
    }

    let ran = execute_action(exec, &action);
    match ran {
        Ok(patch) => {
            if let Some(p) = patch {
                g.entry_patch = Some(p);
            }
            g.machine.on_action_ran(&action, now_ms, fresh.vcount);
            let after = read_live(exec.arena(), update, false);
            g.machine.refresh_record(&after);
        }
        Err(e) => {
            eprintln!("ffxu cloister: action failed: {e}");
            g.machine.cancel(STOP_UNSAFE);
            let after = read_live(exec.arena(), update, false);
            g.machine.refresh_record(&after);
        }
    }
}

fn execute_action(exec: &mut Exec, action: &Action) -> Result<Option<EntryPcPatch>, String> {
    match *action {
        Action::Chest {
            room,
            event_name,
            chest,
            ..
        } => {
            let patch = {
                let mut mem = exec.mem();
                apply_entry_pc_override(&mut mem, room, event_name, chest)?
            };
            if let Err(e) = exec.call_cdecl(
                ATEL_REGIST_SIGNAL,
                &[0, u32::from(chest.worker), 0, 2, u32::from(chest.entry)],
            ) {
                if let Some(p) = patch {
                    let mut mem = exec.mem();
                    if worker_entry_slot(&mem, p.worker, p.entry) == Some(p.slot)
                        && mem.read::<u32>(p.slot) == p.patched_pc
                    {
                        mem.write(p.slot, p.original_pc);
                    }
                }
                return Err(e.to_string());
            }
            eprintln!(
                "ffxu cloister: requested chest w{} e{}{}",
                chest.worker,
                chest.entry,
                if patch.is_some() {
                    " (entry PC override active)"
                } else {
                    ""
                }
            );
            Ok(patch)
        }
        Action::Step {
            worker: w, entry, ..
        } => {
            exec.call_cdecl(
                ATEL_REGIST_SIGNAL,
                &[0xffff, u32::from(w), 0, 1, u32::from(entry)],
            )
            .map_err(|e| e.to_string())?;
            eprintln!("ffxu cloister: requested step w{w} e{entry}");
            Ok(None)
        }
        Action::Tail { tail, room, .. } => {
            exec.call_cdecl(
                TK_SET_EVENT_JUMP,
                &[u32::from(tail.map), u32::from(tail.entrance)],
            )
            .map_err(|e| e.to_string())?;
            let mut mem = exec.mem();
            if let Some(story) = tail.story
                && mem.read::<u16>(SAVE_DATA + STORY_OFF) < story
            {
                mem.write(SAVE_DATA + STORY_OFF, story);
            }
            if let Some([f0, f1]) = tail.fade {
                mem.write(SAVE_DATA + FADE_OFF, f0);
                mem.write(SAVE_DATA + FADE_OFF + 1, f1);
            }
            eprintln!(
                "ffxu cloister: stall fallback room {room} -> map {} ent {} story {:?}",
                tail.map, tail.entrance, tail.story
            );
            Ok(None)
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;
    use std::collections::HashMap;

    #[derive(Default)]
    struct Fake(RefCell<HashMap<u32, u8>>);

    impl Fake {
        fn put(&self, at: u32, bytes: &[u8]) {
            let mut m = self.0.borrow_mut();
            for (i, b) in (0u32..).zip(bytes) {
                m.insert(at + i, *b);
            }
        }
        fn u8(&self, at: u32, v: u8) {
            self.put(at, &[v]);
        }
        fn u16(&self, at: u32, v: u16) {
            self.put(at, &v.to_le_bytes());
        }
        fn u32(&self, at: u32, v: u32) {
            self.put(at, &v.to_le_bytes());
        }
    }

    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let m = self.0.borrow();
            for (i, o) in (0u32..).zip(out.iter_mut()) {
                *o = m.get(&(addr + i)).copied().unwrap_or(0);
            }
            true
        }
    }

    impl Mem for Fake {
        fn read_bytes(&self, addr: u32, out: &mut [u8]) {
            let _ = Source::read(self, addr, out);
        }
        fn write_bytes(&mut self, addr: u32, data: &[u8]) {
            self.put(addr, data);
        }
        fn image_base(&self) -> u32 {
            0x0040_0000
        }
    }

    fn safe_room(room: u16, story: u16, event: &[u8]) -> Fake {
        let f = Fake::default();
        f.u16(SAVE_DATA, room);
        f.u16(CURRENT_MAP, room);
        f.u16(SAVE_DATA + STORY_OFF, story);
        f.u32(SCRIPT_CONTEXT, CTRL0);
        f.u8(CTRL0, 0x03); // in use + player control
        f.put(EVENT_NAME, event);
        f
    }

    #[test]
    fn addresses_match_ffx_rust_constants() {
        assert_eq!(bridge::signal::sigwork::ENTRY, 0x2c);
        assert_eq!(ffx_battle::state::bridge::STATUS.sym, BATTLE);
    }

    #[test]
    fn room_table_has_all_six_cloisters_and_exact_steps() {
        assert_eq!(TRIALS.len(), 6);
        let besaid = trial_for_room(122).expect("Besaid");
        assert_eq!((besaid.id, besaid.done_story, besaid.steps.len()), (TRIAL_BESAID, 164, 1));
        assert_eq!((besaid.steps[0].worker, besaid.steps[0].entry, besaid.steps[0].done_story), (30, 5, Some(164)));
        assert_eq!(besaid.chest.map(|c| (c.worker, c.entry, c.bit)), Some((16, 2, 1)));
        assert!(besaid.stall.is_some() && besaid.tail.is_some());

        let kilika = trial_for_room(108).expect("Kilika");
        assert_eq!((kilika.done_story, kilika.steps[0].worker, kilika.steps[0].entry), (344, 37, 4));
        assert_eq!(
            kilika.chest.map(|c| (c.worker, c.entry, c.bit, c.room_flag, c.entry_pc_override)),
            Some((7, 2, 2, Some((0x2b8, 0x20)), None))
        );
        assert!(kilika.stall.is_none() && kilika.tail.is_none());

        let djose = trial_for_room(214).expect("Djose");
        assert_eq!(djose.done_story, 998);
        assert_eq!(djose.steps, &[Step { worker: 6, entry: 6, done_story: Some(998) }, Step { worker: 66, entry: 4, done_story: None }]);
        assert_eq!(
            djose.chest.map(|c| (c.worker, c.entry, c.bit, c.room_flag, c.entry_pc_override)),
            Some((24, 2, 4, Some((0x47f, 1)), None))
        );
        assert!(djose.stall.is_none());

        let mac = trial_for_room(239).expect("Macalania");
        assert_eq!(mac.done_story, 1557);
        assert_eq!(mac.steps, &[Step { worker: 44, entry: 4, done_story: None }]);
        assert_eq!(mac.unsolved_from, 1542);
        assert_eq!(
            mac.chest.map(|c| (c.worker, c.entry, c.bit, c.room_flag, c.entry_pc_override)),
            Some((19, 2, 8, Some((0x480, 1)), Some((0xd13b, 0xd159))))
        );
        assert!(mac.stall.is_none());

        let bevelle = trial_for_room(306).expect("Bevelle");
        assert_eq!((bevelle.done_story, bevelle.steps[0].worker, bevelle.steps[0].entry), (2145, 56, 4));
        assert_eq!(bevelle.chest.map(|c| (c.worker, c.entry, c.bit, c.room_flag)), Some((16, 8, 16, None)));
        assert!(bevelle.stall.is_none() && bevelle.tail.is_none());

        let zan = trial_for_room(320).expect("Zanarkand");
        assert_eq!(zan.done_story, 2775);
        assert_eq!(
            zan.steps,
            &[
                Step { worker: 39, entry: 46, done_story: Some(2775) },
                Step { worker: 42, entry: 4, done_story: None },
            ]
        );
        assert_eq!(zan.chest.map(|c| (c.worker, c.entry, c.bit, c.room_flag)), Some((32, 2, 32, None)));
        assert_eq!(
            zan.stall,
            Some(Stall::StoryNotRunning { story: 2767, worker: 39, entry: 46 })
        );
        assert_eq!(
            zan.tail,
            Some(Tail { story: Some(2775), map: 317, entrance: 0, fade: None })
        );

        // Every cloister has a distinct Anima bit in save+0xc5c covering all 6 Baaj statues (0x3f).
        let mut all_bits = 0u8;
        for t in TRIALS {
            let c = t.chest.expect("every cloister has a Destruction Sphere chest");
            assert_eq!(c.save_offset, CHEST_OFF);
            assert_eq!(c.bit.count_ones(), 1);
            assert_eq!(all_bits & c.bit, 0, "duplicate Anima bit on {}", t.name);
            all_bits |= c.bit;
        }
        assert_eq!(all_bits, 0x3f, "all 6 Baaj Temple Anima bits covered");

        assert!(trial_for_room(103).is_none());
        assert!(trial_for_room(23).is_none());
    }

    #[test]
    fn dual_flag_chests_wait_for_both_anima_bit_and_room_load_flag() {
        // Djose (djyt0600 w24 e2) and Macalania (mcyt0500 w19 e2) write save+0xc5c BEFORE
        // GiveEventReward (0x015b) and their per-room load flag (0x47f / 0x480) AFTER 0x015b.
        // The skip must NOT mark chest_open or advance to step 0 until BOTH flags are set.
        struct Case {
            room: u16,
            story: u16,
            ev: &'static [u8],
            anima_bit: u8,
            room_off: u32,
            room_mask: u8,
            step_w: u16,
            step_e: u16,
        }
        let cases = [
            Case { room: 108, story: 340, ev: b"kl/klyt1000\0", anima_bit: 0x02, room_off: 0x2b8, room_mask: 0x20, step_w: 37, step_e: 4 },
            Case { room: 214, story: 995, ev: b"dj/djyt0600\0", anima_bit: 0x04, room_off: 0x47f, room_mask: 0x01, step_w: 6, step_e: 6 },
            Case { room: 239, story: 1545, ev: b"mc/mcyt0500\0", anima_bit: 0x08, room_off: 0x480, room_mask: 0x01, step_w: 44, step_e: 4 },
        ];

        for c in cases {
            let Case { room, story, ev, anima_bit, room_off, room_mask, step_w, step_e } = c;
            let f = safe_room(room, story, ev);
            let mut m = Machine::new();
            assert_eq!(m.start(&read_live(&f, 1, false), true, 1000), Ok(()));
            let act = m.tick(&read_live(&f, 2, false), 1016).expect("chest action");
            assert!(matches!(act, Action::Chest { .. }));
            m.on_action_ran(&act, 1016, 0);

            // Setting ONLY the Anima bit in save+0xc5c (as Djose/Macalania do before 0x015b)
            // must keep chest_open false and room_flag_open false, and must NOT advance to step 0.
            f.u8(SAVE_DATA + CHEST_OFF, anima_bit);
            let half = read_live(&f, 3, false);
            assert!(!half.chest_open, "room {room}: Anima bit alone is not open");
            assert!(!half.room_flag_open, "room {room}: room flag still clear");
            assert!(m.tick(&half, 2000).is_none(), "room {room}: must wait for room flag");
            assert_eq!(m.record().flags & FLAG_ROOM_FLAG_OPEN, 0);

            // Setting ONLY the room flag without the Anima bit also keeps chest_open false.
            f.u8(SAVE_DATA + CHEST_OFF, 0);
            f.u8(SAVE_DATA + room_off, room_mask);
            let half_room = read_live(&f, 4, false);
            assert!(!half_room.chest_open, "room {room}: room flag alone is not open");
            assert!(half_room.room_flag_open);
            assert!(m.tick(&half_room, 2500).is_none());

            // Both flags set (real opening completed past 0x015b): settles after CHEST_SETTLE_MS,
            // then emits step 0.
            f.u8(SAVE_DATA + CHEST_OFF, anima_bit);
            let full = read_live(&f, 5, false);
            assert!(full.chest_open && full.room_flag_open);
            assert!(m.tick(&full, 3000).is_none());
            assert_ne!(m.record().flags & FLAG_ROOM_FLAG_OPEN, 0);
            assert!(m.tick(&full, 3299).is_none());
            assert!(m.tick(&full, 3300).is_none()); // marks prize Done
            let step = m.tick(&full, 3316).expect("step 0 after both flags settled");
            assert!(matches!(
                step,
                Action::Step {
                    step_index: 0,
                    worker,
                    entry,
                    ..
                } if worker == step_w && entry == step_e
            ));
        }
    }

    #[test]
    fn macalania_entry_pc_override_patches_verifies_and_restores_safely() {
        let mut f = safe_room(239, 1545, b"mc/mcyt0500\0");
        f.u16(CTRL0 + ctrl::ACTORS, 20);
        f.u16(CTRL0 + ctrl::WORKERS, 20);
        f.u32(CTRL0 + ctrl::WORK, 0x0200_0000);
        let w19 = 0x0200_0000 + worker_offset(19, Classes { actors: 20, c5b8: 0, c558: 0, c2e8: 0 });
        let hdr = 0x0210_0000;
        let blk = 0x0220_0000;
        let table_off = 0x400;
        let slot = blk + table_off + 2 * 4;
        f.u32(w19 + worker::HEADER, hdr);
        f.u32(w19 + worker::BLOCK, blk);
        f.u16(hdr + 0x08, 4); // 4 entries
        f.u32(hdr + 0x20, table_off);

        let chest = trial_for_room(239).unwrap().chest.unwrap();
        let live = read_live(&f, 1, false);

        // Wrong existing entry PC is refused without writing.
        f.u32(slot, 0xdead_beef);
        assert!(apply_entry_pc_override(&mut f, 239, live.event_name, chest).is_err());
        assert_eq!(Mem::read::<u32>(&f, slot), 0xdead_beef);

        // Exact expected entry PC (0xd13b) is overridden to 0xd159.
        f.u32(slot, 0xd13b);
        let mut patch = apply_entry_pc_override(&mut f, 239, live.event_name, chest)
            .expect("override ok");
        assert!(patch.is_some());
        assert_eq!(Mem::read::<u32>(&f, slot), 0xd159);

        // While chest is still in flight and not yet open, the patch stays active.
        maybe_restore_entry_patch(&mut f, &mut patch, &live, true);
        assert!(patch.is_some());
        assert_eq!(Mem::read::<u32>(&f, slot), 0xd159);

        // Once both flags open in the same room, the original 0xd13b is restored.
        f.u8(SAVE_DATA + CHEST_OFF, 0x08);
        f.u8(SAVE_DATA + 0x480, 1);
        let opened = read_live(&f, 2, false);
        assert!(opened.chest_open);
        maybe_restore_entry_patch(&mut f, &mut patch, &opened, true);
        assert!(patch.is_none());
        assert_eq!(Mem::read::<u32>(&f, slot), 0xd13b);

        // If the room changes while a patch is tracked, drop it WITHOUT writing stale memory.
        f.u32(slot, 0xd13b);
        let mut patch2 = apply_entry_pc_override(&mut f, 239, live.event_name, chest)
            .expect("override ok 2");
        f.u32(slot, 0x1234_5678); // memory reused by new room
        f.u16(SAVE_DATA, 80);
        f.u16(CURRENT_MAP, 80);
        let left = read_live(&f, 3, false);
        maybe_restore_entry_patch(&mut f, &mut patch2, &left, false);
        assert!(patch2.is_none());
        assert_eq!(Mem::read::<u32>(&f, slot), 0x1234_5678);
    }

    #[test]
    fn macalania_entry_pc_override_restores_when_skip_stops_in_same_room() {
        let mut f = safe_room(239, 1545, b"mc/mcyt0500\0");
        f.u16(CTRL0 + ctrl::ACTORS, 20);
        f.u16(CTRL0 + ctrl::WORKERS, 20);
        f.u32(CTRL0 + ctrl::WORK, 0x0200_0000);
        let w19 = 0x0200_0000 + worker_offset(19, Classes { actors: 20, c5b8: 0, c558: 0, c2e8: 0 });
        let hdr = 0x0210_0000;
        let blk = 0x0220_0000;
        let table_off = 0x400;
        let slot = blk + table_off + 2 * 4;
        f.u32(w19 + worker::HEADER, hdr);
        f.u32(w19 + worker::BLOCK, blk);
        f.u16(hdr + 0x08, 4);
        f.u32(hdr + 0x20, table_off);
        f.u32(slot, 0xd13b);

        let chest = trial_for_room(239).unwrap().chest.unwrap();
        let mut m = Machine::new();
        let live0 = read_live(&f, 1, false);
        assert_eq!(m.start(&live0, true, 1000), Ok(()));
        let act = m.tick(&live0, 1016).expect("chest action");
        let mut patch = apply_entry_pc_override(&mut f, 239, live0.event_name, chest)
            .expect("override ok");
        m.on_action_ran(&act, 1016, 0);
        assert_eq!(Mem::read::<u32>(&f, slot), 0xd159);

        // While active and chest in flight, keep_patch is true and patch stays active.
        let keep = m.is_active() && m.prize_in_flight(239);
        assert!(keep);
        maybe_restore_entry_patch(&mut f, &mut patch, &live0, keep);
        assert!(patch.is_some());
        assert_eq!(Mem::read::<u32>(&f, slot), 0xd159);

        // Cancel in room 239 while chest is still closed: prize stays in flight per-visit,
        // but is_active() is now false so keep_patch becomes false and 0xd13b is restored.
        assert!(m.cancel(STOP_CANCELLED));
        assert!(m.prize_in_flight(239));
        assert!(!m.is_active());
        let keep_after_cancel = m.is_active() && m.prize_in_flight(239);
        assert!(!keep_after_cancel);
        let still_closed = read_live(&f, 2, false);
        assert!(!still_closed.chest_open);
        maybe_restore_entry_patch(&mut f, &mut patch, &still_closed, keep_after_cancel);
        assert!(patch.is_none());
        assert_eq!(Mem::read::<u32>(&f, slot), 0xd13b);

        // Same behaviour on chest timeout in room 239 while chest_open is still false.
        let mut m2 = Machine::new();
        assert_eq!(m2.start(&live0, true, 1000), Ok(()));
        let act2 = m2.tick(&live0, 1016).expect("chest action 2");
        let mut patch2 = apply_entry_pc_override(&mut f, 239, live0.event_name, chest)
            .expect("override ok 2");
        m2.on_action_ran(&act2, 1016, 0);
        assert_eq!(Mem::read::<u32>(&f, slot), 0xd159);
        assert!(m2.tick(&live0, 1016 + CHEST_TIMEOUT_MS).is_none());
        assert!(!m2.is_active());
        assert!(m2.prize_in_flight(239));
        let keep_after_timeout = m2.is_active() && m2.prize_in_flight(239);
        assert!(!keep_after_timeout);
        maybe_restore_entry_patch(&mut f, &mut patch2, &live0, keep_after_timeout);
        assert!(patch2.is_none());
        assert_eq!(Mem::read::<u32>(&f, slot), 0xd13b);
    }

    #[test]
    fn maybe_restore_entry_patch_guards_relocation_and_non_ctrl0_context() {
        let mut f = safe_room(239, 1545, b"mc/mcyt0500\0");
        f.u16(CTRL0 + ctrl::ACTORS, 20);
        f.u16(CTRL0 + ctrl::WORKERS, 20);
        f.u32(CTRL0 + ctrl::WORK, 0x0200_0000);
        let w19 = 0x0200_0000 + worker_offset(19, Classes { actors: 20, c5b8: 0, c558: 0, c2e8: 0 });
        let hdr = 0x0210_0000;
        let blk1 = 0x0220_0000;
        let blk2 = 0x0230_0000;
        let table_off = 0x400;
        let slot1 = blk1 + table_off + 2 * 4;
        f.u32(w19 + worker::HEADER, hdr);
        f.u32(w19 + worker::BLOCK, blk1);
        f.u16(hdr + 0x08, 4);
        f.u32(hdr + 0x20, table_off);
        f.u32(slot1, 0xd13b);

        let chest = trial_for_room(239).unwrap().chest.unwrap();
        let live0 = read_live(&f, 1, false);
        let mut patch = apply_entry_pc_override(&mut f, 239, live0.event_name, chest)
            .expect("override ok");
        assert_eq!(Mem::read::<u32>(&f, slot1), 0xd159);

        // When live.ctx != CTRL0 in the same room, wait without touching memory or dropping the patch.
        f.u32(SCRIPT_CONTEXT, CTRL0 + ctrl::SIZE);
        let other_ctx = read_live(&f, 2, false);
        assert_ne!(other_ctx.ctx, CTRL0);
        maybe_restore_entry_patch(&mut f, &mut patch, &other_ctx, false);
        assert!(patch.is_some(), "must wait for CTRL0 instead of dropping");
        assert_eq!(Mem::read::<u32>(&f, slot1), 0xd159, "must not touch memory while ctx != CTRL0");

        // Once CTRL0 returns, if the script block relocated in the same room, drop the patch
        // without writing to the old slot even if it happens to still hold 0xd159.
        f.u32(SCRIPT_CONTEXT, CTRL0);
        f.u32(w19 + worker::BLOCK, blk2);
        let back_ctrl0 = read_live(&f, 3, false);
        maybe_restore_entry_patch(&mut f, &mut patch, &back_ctrl0, false);
        assert!(patch.is_none(), "relocated block must drop patch");
        assert_eq!(Mem::read::<u32>(&f, slot1), 0xd159, "must not write to stale relocated slot");
    }

    #[test]
    fn worker_entry_slot_checks_bounds_nulls_and_overflow() {
        let f = safe_room(239, 1545, b"mc/mcyt0500\0");
        f.u16(CTRL0 + ctrl::ACTORS, 20);
        f.u16(CTRL0 + ctrl::WORKERS, 20);
        f.u32(CTRL0 + ctrl::WORK, 0x0200_0000);
        let w19 = 0x0200_0000 + worker_offset(19, Classes { actors: 20, c5b8: 0, c558: 0, c2e8: 0 });
        let hdr = 0x0210_0000;
        let blk = 0x0220_0000;

        // Null hdr or blk -> None.
        f.u32(w19 + worker::HEADER, 0);
        f.u32(w19 + worker::BLOCK, blk);
        assert_eq!(worker_entry_slot(&f, 19, 2), None);
        f.u32(w19 + worker::HEADER, hdr);
        f.u32(w19 + worker::BLOCK, 0);
        assert_eq!(worker_entry_slot(&f, 19, 2), None);

        // entry >= entry_count -> None.
        f.u32(w19 + worker::BLOCK, blk);
        f.u16(hdr + 0x08, 2);
        f.u32(hdr + 0x20, 0x400);
        assert_eq!(worker_entry_slot(&f, 19, 2), None);
        assert_eq!(worker_entry_slot(&f, 19, 1), Some(blk + 0x400 + 4));

        // blk + table_off overflow -> None.
        f.u16(hdr + 0x08, 4);
        f.u32(w19 + worker::BLOCK, 0xffff_f000);
        f.u32(hdr + 0x20, 0x2000);
        assert_eq!(worker_entry_slot(&f, 19, 2), None);

        // (blk + table_off) + entry * 4 overflow -> None.
        f.u32(w19 + worker::BLOCK, 0xffff_fff8);
        f.u32(hdr + 0x20, 4);
        assert_eq!(worker_entry_slot(&f, 19, 2), None);

        // base + worker_offset overflow -> None.
        f.u32(CTRL0 + ctrl::WORK, 0xffff_fff0);
        assert_eq!(worker_entry_slot(&f, 19, 2), None);
        // nor is there a state to read, which would pass for a worker that runs nothing
        assert_eq!(read_worker_state(&f, 19), None);
        assert!(!is_stalled(&f, 1545, Stall::StoryNotRunning { story: 1545, worker: 19, entry: 2 }));
    }

    #[test]
    fn unfinished_requires_trial_room_matching_map_and_story_below_done() {
        let f = safe_room(122, 160, b"bs/bsyt0100\0");
        assert!(read_live(&f, 1, false).unfinished_trial().is_some());

        f.u16(SAVE_DATA + STORY_OFF, 164);
        assert!(read_live(&f, 2, false).unfinished_trial().is_none(), "done story");

        f.u16(SAVE_DATA + STORY_OFF, 160);
        f.u16(CURRENT_MAP, 103);
        assert!(read_live(&f, 3, false).unfinished_trial().is_none(), "map mismatch");
    }

    #[test]
    fn macalania_way_in_is_not_unfinished_and_way_out_is() {
        // The way in (Great Hall -> 239 at 1530, before Seymour): the room is shown solved,
        // so there is nothing to skip.
        let f = safe_room(239, 1530, b"mc/mcyt0500\0");
        assert!(read_live(&f, 1, false).unfinished_trial().is_none(), "way in, 1530");
        f.u16(SAVE_DATA + STORY_OFF, 1540);
        assert!(read_live(&f, 2, false).unfinished_trial().is_none(), "after Seymour, before Shiva");
        f.u16(SAVE_DATA + STORY_OFF, 1541);
        assert!(read_live(&f, 3, false).unfinished_trial().is_none(), "just below 1542");
        // The way out (antechamber -> 239 after Shiva): unsolved both at 1545 (before w35 e4
        // shatters the bridge) and at 1550 (after the bridge shatters, inside the active trial),
        // until Great Hall's escape cutscene writes 1557.
        f.u16(SAVE_DATA + STORY_OFF, 1542);
        assert!(read_live(&f, 4, false).unfinished_trial().is_some(), "1542");
        f.u16(SAVE_DATA + STORY_OFF, 1545);
        assert!(read_live(&f, 5, false).unfinished_trial().is_some(), "1545 after Shiva");
        f.u16(SAVE_DATA + STORY_OFF, 1550);
        assert!(read_live(&f, 6, false).unfinished_trial().is_some(), "1550 after bridge collapse");
        f.u16(SAVE_DATA + STORY_OFF, 1556);
        assert!(read_live(&f, 7, false).unfinished_trial().is_some(), "1556 below done");
        f.u16(SAVE_DATA + STORY_OFF, 1557);
        assert!(read_live(&f, 8, false).unfinished_trial().is_none(), "1557 done");
        f.u16(SAVE_DATA + STORY_OFF, 2970);
        assert!(read_live(&f, 9, false).unfinished_trial().is_none(), "2970 revisit done");
    }

    #[test]
    fn macalania_skips_from_both_1545_and_1550_via_great_hall_exit() {
        for story in [1545u16, 1550u16] {
            let f = safe_room(239, story, b"mc/mcyt0500\0");
            let mut m = Machine::new();
            let live0 = read_live(&f, 1, false);
            assert!(live0.unfinished_trial().is_some(), "story {story} must be unfinished");
            assert_eq!(m.start(&live0, false, 1000), Ok(()), "story {story} must allow skip");
            let act = m.tick(&live0, 1016).expect("step 0 (w44 e4)");
            assert!(
                matches!(act, Action::Step { step_index: 0, room: 239, worker: 44, entry: 4, .. }),
                "story {story}: expected w44 e4, got {act:?}"
            );
            m.on_action_ran(&act, 1016, 0);
            f.u16(SAVE_DATA, 106);
            f.u16(CURRENT_MAP, 106);
            assert!(m.tick(&read_live(&f, 2, false), 1500).is_none());
            assert_eq!(m.record().skip_state, STATE_DONE, "story {story}: leaving to 106 finishes skip");
        }
    }

    #[test]
    fn all_six_cloisters_entry_state_table() {
        // Script-verified entry states across all six cloisters: (room, story, expected_unfinished, label).
        let table: &[(u16, u16, bool, &str)] = &[
            // Besaid (bsyt0100): first visit 162, w30 e5 sets 164 -> room 103.
            (122, 162, true, "Besaid first visit"),
            (122, 164, false, "Besaid done"),
            (122, 2970, false, "Besaid airship revisit"),
            // Kilika (klyt1000): first visit 333..342, exit room 45 (klyt1100) sets 344.
            (108, 333, true, "Kilika devsave 18 route"),
            (108, 342, true, "Kilika pre-exit"),
            (108, 344, false, "Kilika done"),
            (108, 2970, false, "Kilika airship revisit"),
            // Djose (djyt0600): entry bumps <995 -> 995 (still unsolved), w6 e6 sets 998 -> room 90 (1000).
            (214, 971, true, "Djose pre-entry"),
            (214, 995, true, "Djose after entry bump"),
            (214, 998, false, "Djose solved"),
            (214, 1000, false, "Djose post-exit"),
            (214, 2970, false, "Djose airship revisit"),
            // Macalania (mcyt0500): way in 1530 (solved pass), after Shiva 1545, after w35 e4 bridge shatter 1550
            // (still unsolved), exit room 106 (mcyt0200 w35 e11) sets 1557 -> room 153.
            (239, 1504, false, "Macalania pre-way-in"),
            (239, 1530, false, "Macalania way-in solved pass"),
            (239, 1540, false, "Macalania after Seymour before Shiva"),
            (239, 1545, true, "Macalania way-out after Shiva (before bridge shatter)"),
            (239, 1550, true, "Macalania after bridge shatter (active trial)"),
            (239, 1557, false, "Macalania done after Great Hall escape"),
            (239, 2970, false, "Macalania airship revisit"),
            // Bevelle (bvyt1100): first visit 2135, exit room 226 (bvyt1200) sets 2145.
            (306, 2135, true, "Bevelle first visit"),
            (306, 2145, false, "Bevelle done"),
            // Zanarkand (dome0700): first visit 2767; w39 e46 sets 2775, w42 e4 enters dome0200 (317, Spectral Keeper),
            // which sets 2780 and returns to dome0700 where w33 e1 runs w33 e2 (2785 -> dome0300, 318).
            (320, 2767, true, "Zanarkand first visit"),
            (320, 2775, false, "Zanarkand tile puzzle done (before Spectral Keeper)"),
            (320, 2780, false, "Zanarkand post-Spectral Keeper (before w33 e2)"),
            (320, 2785, false, "Zanarkand post-exit"),
            (320, 2970, false, "Zanarkand revisit"),
        ];
        for &(room, story, want, label) in table {
            let f = safe_room(room, story, b"xx/xxxx0000\0");
            let got = read_live(&f, 1, false).unfinished_trial().is_some();
            assert_eq!(got, want, "{label} (room {room}, story {story})");
        }
    }

    #[test]
    fn every_trial_offers_exactly_in_its_unsolved_window() {
        // One rule for all six: unsolved_from <= story < done_story. Only Macalania has a
        // pre-solved pass (its completion entry's lower guard); the others' entries have none.
        for t in &TRIALS {
            let want_from = if t.room == 239 { 1542 } else { 0 };
            assert_eq!(t.unsolved_from, want_from, "{}", t.name);
            assert!(t.unsolved_from < t.done_story, "{}", t.name);
            let f = safe_room(t.room, t.unsolved_from, b"xx/xxxx0000\0");
            assert!(read_live(&f, 1, false).unfinished_trial().is_some(), "{} at from", t.name);
            f.u16(SAVE_DATA + STORY_OFF, t.done_story - 1);
            assert!(read_live(&f, 2, false).unfinished_trial().is_some(), "{} below done", t.name);
            f.u16(SAVE_DATA + STORY_OFF, t.done_story);
            assert!(read_live(&f, 3, false).unfinished_trial().is_none(), "{} done", t.name);
            if t.unsolved_from > 0 {
                f.u16(SAVE_DATA + STORY_OFF, t.unsolved_from - 1);
                assert!(read_live(&f, 4, false).unfinished_trial().is_none(), "{} pre-solved", t.name);
            }
        }
    }

    #[test]
    fn macalania_way_in_refuses_a_skip_and_leaves_no_record() {
        // Choice 1 on the way in must not open the chest (the Luck Sphere) or start anything.
        let f = safe_room(239, 1530, b"mc/mcyt0500\0");
        let mut m = Machine::new();
        let live = read_live(&f, 1, false);
        assert_eq!(m.start(&live, true, 1000), Err(STOP_UNSAFE));
        assert!(!m.is_active());
        assert!(m.tick(&live, 1016).is_none(), "no chest or step request");
        assert!(!m.record().unfinished);

        // The way out, after the antechamber: a new visit, offered and skippable with both choices.
        f.u16(SAVE_DATA, 80);
        f.u16(CURRENT_MAP, 80);
        assert!(m.tick(&read_live(&f, 2, false), 2000).is_none());
        let way_in_visit = m.visit();
        f.u16(SAVE_DATA, 239);
        f.u16(CURRENT_MAP, 239);
        f.u16(SAVE_DATA + STORY_OFF, 1545);
        let out = read_live(&f, 3, false);
        assert!(m.tick(&out, 3000).is_none());
        assert!(m.visit() > way_in_visit);
        assert!(m.record().unfinished);
        assert_eq!(m.start(&out, true, 3000), Ok(()));
        let chest = m.tick(&read_live(&f, 4, false), 3016).expect("chest on the way out");
        assert!(matches!(chest, Action::Chest { room: 239, .. }));
    }

    #[test]
    fn safe_rules_block_unsafe_states_at_queue_and_execution() {
        let base = safe_room(122, 160, b"bs/bsyt0100\0");
        let live = read_live(&base, 1, false);
        assert!(live.safe_now());
        let step = Action::Step {
            step_index: 0,
            room: 122,
            event_name: live.event_name,
            worker: 30,
            entry: 5,
        };
        assert!(action_is_safe(&live, &step, 1));

        // Each blocker fails safe_now and action_is_safe.
        type Mutator = fn(&Fake);
        let cases: [(&str, Mutator); 8] = [
            ("wrong ctrl", |f| f.u32(SCRIPT_CONTEXT, CTRL0 + ctrl::SIZE)),
            ("jump pending", |f| f.u32(JUMP_REQ, 1)),
            ("battle", |f| f.u8(BATTLE, 1)),
            ("battle pending", |f| f.u8(BATTLE_PENDING, 1)),
            ("triangle menu", |f| f.u32(MENU_OPEN, 1)),
            ("paused", |f| f.u8(PAUSE_ON, 1)),
            ("esc active +0x70", |f| {
                f.u32(ESC_MENU, 0x0200_0000);
                f.u8(0x0200_0070, 1);
                f.u32(0x0200_00e4, u32::MAX);
            }),
            ("esc queued +0xe4", |f| {
                f.u32(ESC_MENU, 0x0200_0000);
                f.u8(0x0200_0070, 0);
                f.u32(0x0200_00e4, 0);
            }),
        ];

        for (label, mutate) in cases {
            let f = safe_room(122, 160, b"bs/bsyt0100\0");
            mutate(&f);
            let l = read_live(&f, 2, false);
            assert!(!l.safe_now(), "{label}: must be unsafe");
            assert!(!action_is_safe(&l, &step, 1), "{label}: action must be refused");
            let mut m = Machine::new();
            assert_eq!(m.start(&l, false, 100), Err(STOP_UNSAFE), "{label}: start refused");
        }

        // Event name change fails safe_to_act even if safe_now is true.
        let changed_ev = safe_room(122, 160, b"bs/bsyt9999\0");
        let l = read_live(&changed_ev, 3, false);
        assert!(l.safe_now());
        assert!(!action_is_safe(&l, &step, 1), "event name changed");

        // Room change fails safe_to_act.
        let changed_room = safe_room(103, 160, b"bs/bsyt0100\0");
        let l = read_live(&changed_room, 4, false);
        assert!(!action_is_safe(&l, &step, 1), "room changed");
    }

    #[test]
    fn choice_1_opens_chest_waits_for_bit_then_runs_steps_and_finishes_on_room_change() {
        let f = safe_room(122, 160, b"bs/bsyt0100\0");
        let mut m = Machine::new();
        let l0 = read_live(&f, 1, false);
        assert_eq!(m.start(&l0, true, 1000), Ok(()));
        assert_eq!(m.record().skip_state, STATE_OPENING_CHEST);

        // First tick emits chest request.
        let act = m.tick(&l0, 1016).expect("chest action");
        assert!(matches!(act, Action::Chest { chest: Chest { worker: 16, entry: 2, bit: 1, .. }, .. }));
        m.on_action_ran(&act, 1016, 0);

        // Still closed: waits, does not emit step.
        assert!(m.tick(&read_live(&f, 2, false), 1500).is_none());

        // Chest opens while reward window is still up: waits until window closes.
        f.u8(SAVE_DATA + CHEST_OFF, 1);
        f.u16(WINDOWS + 0x14, 2);
        assert!(m.tick(&read_live(&f, 3, false), 1600).is_none());

        // Reward window closes; waits CHEST_SETTLE_MS (300 ms).
        f.u16(WINDOWS + 0x14, 0);
        assert!(m.tick(&read_live(&f, 4, false), 1700).is_none());
        assert!(m.tick(&read_live(&f, 5, false), 1999).is_none());
        assert!(m.tick(&read_live(&f, 6, false), 2000).is_none()); // marks prize Done

        // Next tick requests Besaid step 0 (w30 e5).
        let step = m.tick(&read_live(&f, 7, false), 2016).expect("step 0");
        assert!(matches!(step, Action::Step { step_index: 0, worker: 30, entry: 5, .. }));
        m.on_action_ran(&step, 2016, 100);
        assert_eq!(m.record().skip_state, STATE_STEPPING);

        // Room changes to 103 -> Done with prize_taken.
        f.u16(SAVE_DATA, 103);
        f.u16(CURRENT_MAP, 103);
        assert!(m.tick(&read_live(&f, 8, false), 3000).is_none());
        let rec = m.record();
        assert_eq!(rec.skip_state, STATE_DONE);
        assert_ne!(rec.flags & FLAG_PRIZE_TAKEN, 0);
        assert_eq!(rec.flags & FLAG_USED_FALLBACK, 0);
    }

    #[test]
    fn choice_2_skips_chest_and_multi_step_waits_for_story_between_steps() {
        let f = safe_room(214, 990, b"dj/djyt0100\0");
        let mut m = Machine::new();
        assert_eq!(m.start(&read_live(&f, 1, false), false, 100), Ok(()));

        // Step 0: Djose w6 e6 (done_story 998).
        let s0 = m.tick(&read_live(&f, 2, false), 116).expect("step 0");
        assert!(matches!(s0, Action::Step { step_index: 0, worker: 6, entry: 6, .. }));
        m.on_action_ran(&s0, 116, 0);

        // Story still 990 (< 998): step 1 must wait.
        assert!(m.tick(&read_live(&f, 3, false), 200).is_none());

        // Story reaches 998: step 1 (w66 e4) runs.
        f.u16(SAVE_DATA + STORY_OFF, 998);
        let s1 = m.tick(&read_live(&f, 4, false), 250).expect("step 1");
        assert!(matches!(s1, Action::Step { step_index: 1, worker: 66, entry: 4, .. }));
        m.on_action_ran(&s1, 250, 20);

        // No stall fallback on Djose even after 20 s.
        f.u32(VCOUNT, 2000);
        assert!(m.tick(&read_live(&f, 5, true), 25_000).is_none());
        assert!(m.is_active());
    }

    #[test]
    fn chest_timeout_stops_skip_and_never_requests_chest_twice_in_same_visit() {
        let f = safe_room(122, 160, b"bs/bsyt0100\0");
        let mut m = Machine::new();
        assert_eq!(m.start(&read_live(&f, 1, false), true, 1000), Ok(()));
        let act = m.tick(&read_live(&f, 2, false), 1016).expect("chest");
        m.on_action_ran(&act, 1016, 0);

        // Before 20 s: still waiting.
        assert!(m.tick(&read_live(&f, 3, false), 20_000).is_none());
        assert!(m.is_active());

        // Past 20 s: stops with STOP_CHEST_TIMEOUT; chest stays in flight.
        assert!(m.tick(&read_live(&f, 4, false), 21_500).is_none());
        assert!(!m.is_active());
        assert_eq!(m.record().skip_state, STATE_STOPPED);
        assert_eq!(m.record().stop_reason, STOP_CHEST_TIMEOUT);
        assert_ne!(m.record().flags & FLAG_CHEST_TIMED_OUT, 0);

        // Restarting Choice 1 in same visit refuses while timed out.
        assert_eq!(m.start(&read_live(&f, 5, false), true, 22_000), Err(STOP_CHEST_TIMEOUT));

        // Choice 2 still works even if chest timed out.
        assert_eq!(m.start(&read_live(&f, 6, false), false, 22_100), Ok(()));
    }

    #[test]
    fn besaid_stall_fallback_triggers_only_on_exact_worker_entry_level_pc() {
        let f = safe_room(122, 160, b"bs/bsyt0100\0");
        // Set up ctrl0 with 1 full actor worker at 0x0200_0000, block at 0x0210_0000, code at +0x100.
        f.u16(CTRL0 + ctrl::ACTORS, 1);
        f.u16(CTRL0 + ctrl::WORKERS, 1);
        f.u32(CTRL0 + ctrl::WORK, 0x0200_0000);
        f.u32(0x0200_0000 + worker::BLOCK, 0x0210_0000);
        f.u32(0x0210_0000 + block::CODE, 0x100);
        f.u16(0x0200_0000 + bridge::signal::sigwork::ENTRY, 53);
        f.u8(0x0200_0000 + worker::LEVEL, 3);
        let lv3_pc = 0x0200_0000 + worker::LEVELS + 3 * level::SIZE + level::PC;
        f.u32(lv3_pc, 0x0210_0100 + 0x9d8);

        let mut m = Machine::new();
        assert_eq!(m.start(&read_live(&f, 1, false), false, 1000), Ok(()));
        let s0 = m.tick(&read_live(&f, 2, false), 1016).expect("step 0");
        m.on_action_ran(&s0, 1016, 100);

        // First observation seeds progress_hash at vcount=100, t=1100.
        f.u32(VCOUNT, 100);
        assert!(m.tick(&read_live(&f, 3, true), 1100).is_none());

        // Wrong PC does not trigger even past 8 s.
        f.u32(lv3_pc, 0x0210_0100 + 0x9dc);
        f.u32(VCOUNT, 100 + STALL_VCOUNT);
        assert!(m.tick(&read_live(&f, 4, true), 3000).is_none());

        // Exact PC: hash changed so timer resets at vcount=580, t=3100.
        f.u32(lv3_pc, 0x0210_0100 + 0x9d8);
        assert!(m.tick(&read_live(&f, 5, true), 3100).is_none());

        // Less than 8 s of game time: no fallback yet.
        f.u32(VCOUNT, 580 + STALL_VCOUNT - 2);
        assert!(m.tick(&read_live(&f, 6, true), 5000).is_none());

        // 8 s of game time and >= 1 s wall time: emits Besaid Tail!
        f.u32(VCOUNT, 580 + STALL_VCOUNT);
        let tail = m.tick(&read_live(&f, 7, true), 5100).expect("besaid tail");
        assert!(matches!(
            tail,
            Action::Tail {
                room: 122,
                tail: Tail { story: Some(164), map: 103, entrance: 0, fade: Some([0, 0]) },
                ..
            }
        ));
        assert!(action_is_safe(&read_live(&f, 7, true), &tail, m.visit()));
    }

    #[test]
    fn zanarkand_stall_fallback_stops_at_boss_room_317_story_2775() {
        let f = safe_room(320, 2767, b"do/dome0700\0");
        f.u16(CTRL0 + ctrl::ACTORS, 40);
        f.u16(CTRL0 + ctrl::WORKERS, 40);
        f.u32(CTRL0 + ctrl::WORK, 0x0200_0000);

        let mut m = Machine::new();
        assert_eq!(m.start(&read_live(&f, 1, false), false, 100), Ok(()));
        let s0 = m.tick(&read_live(&f, 2, false), 116).expect("step 0");
        assert!(matches!(s0, Action::Step { step_index: 0, worker: 39, entry: 46, .. }));
        m.on_action_ran(&s0, 116, 10);

        f.u32(VCOUNT, 10);
        assert!(m.tick(&read_live(&f, 3, true), 200).is_none());

        f.u32(VCOUNT, 10 + STALL_VCOUNT);
        let tail = m.tick(&read_live(&f, 4, true), 2000).expect("zanarkand tail");
        assert!(
            matches!(
                tail,
                Action::Tail {
                    room: 320,
                    tail: Tail { story: Some(2775), map: 317, entrance: 0, fade: None },
                    ..
                }
            ),
            "Zanarkand stall fallback must stop at dome0200 (map 317, story 2775) before Spectral Keeper, got {tail:?}"
        );
        m.on_action_ran(&tail, 2000, 10 + STALL_VCOUNT);

        // Landing in dome0200 (map 317) at story 2775 finishes the skip cleanly with fallback flag.
        f.u16(SAVE_DATA, 317);
        f.u16(CURRENT_MAP, 317);
        f.u16(SAVE_DATA + STORY_OFF, 2775);
        assert!(m.tick(&read_live(&f, 5, false), 2500).is_none());
        let rec = m.record();
        assert_eq!(rec.skip_state, STATE_DONE);
        assert_eq!(rec.room, 317);
        assert_eq!(rec.story, 2775);
        assert!(!rec.unfinished);
        assert_ne!(rec.flags & FLAG_USED_FALLBACK, 0);
    }

    #[test]
    fn zanarkand_steps_enter_boss_room_317_and_preserve_prize() {
        for take_prize in [false, true] {
            let f = safe_room(320, 2767, b"do/dome0700\0");
            let mut m = Machine::new();
            assert_eq!(m.start(&read_live(&f, 1, false), take_prize, 1000), Ok(()));

            let mut t = 1016u64;
            if take_prize {
                let chest = m.tick(&read_live(&f, 2, false), t).expect("chest w32 e2");
                assert!(matches!(chest, Action::Chest { chest: Chest { worker: 32, entry: 2, bit: 32, .. }, .. }));
                m.on_action_ran(&chest, t, 0);
                f.u8(SAVE_DATA + CHEST_OFF, 32);
                t += 50;
                assert!(m.tick(&read_live(&f, 3, false), t).is_none());
                t += CHEST_SETTLE_MS;
                assert!(m.tick(&read_live(&f, 4, false), t).is_none());
                t += 16;
            }

            // Step 0: w39 e46 (done_story 2775).
            let s0 = m.tick(&read_live(&f, 5, false), t).expect("step 0 w39 e46");
            assert!(matches!(s0, Action::Step { step_index: 0, room: 320, worker: 39, entry: 46, .. }));
            m.on_action_ran(&s0, t, 10);

            // While story < 2775, step 1 must wait.
            assert!(m.tick(&read_live(&f, 6, false), t + 100).is_none());

            // Once story reaches 2775, step 1 must request w42 e4 (doorway to dome0200, NOT w33 e2).
            f.u16(SAVE_DATA + STORY_OFF, 2775);
            let s1 = m.tick(&read_live(&f, 7, false), t + 200).expect("step 1 w42 e4");
            assert!(
                matches!(s1, Action::Step { step_index: 1, room: 320, worker: 42, entry: 4, .. }),
                "Zanarkand step 1 must be w42 e4 (boss room door), got {s1:?}"
            );
            m.on_action_ran(&s1, t + 200, 20);

            // Entering dome0200 (317) at story 2775 ends the skip cleanly.
            f.u16(SAVE_DATA, 317);
            f.u16(CURRENT_MAP, 317);
            assert!(m.tick(&read_live(&f, 8, false), t + 400).is_none());
            let rec = m.record();
            assert_eq!(rec.skip_state, STATE_DONE);
            assert_eq!((rec.room, rec.story), (317, 2775));
            assert_eq!(rec.flags & FLAG_PRIZE_TAKEN != 0, take_prize);
            assert_eq!(rec.chest_bits, if take_prize { 32 } else { 0 });
        }
    }

    #[test]
    fn choice_or_battle_stops_running_skip() {
        let f = safe_room(122, 160, b"bs/bsyt0100\0");
        let mut m = Machine::new();
        assert_eq!(m.start(&read_live(&f, 1, false), false, 100), Ok(()));
        f.u16(WINDOWS + 0x14, 2);
        f.u16(WINDOWS + 0x16, 0x0200);
        assert!(m.tick(&read_live(&f, 2, false), 200).is_none());
        assert_eq!((m.record().skip_state, m.record().stop_reason), (STATE_STOPPED, STOP_CHOICE));

        let f2 = safe_room(122, 160, b"bs/bsyt0100\0");
        let mut m2 = Machine::new();
        assert_eq!(m2.start(&read_live(&f2, 1, false), false, 100), Ok(()));
        f2.u8(BATTLE_PENDING, 1);
        assert!(m2.tick(&read_live(&f2, 2, false), 200).is_none());
        assert_eq!((m2.record().skip_state, m2.record().stop_reason), (STATE_STOPPED, STOP_BATTLE));
    }

    #[test]
    fn leaving_before_the_steps_were_sent_is_not_a_skip() {
        // Choice 1: the player walks out while the chest is still being opened.
        let f = safe_room(122, 160, b"bs/bsyt0100\0");
        let mut m = Machine::new();
        assert_eq!(m.start(&read_live(&f, 1, false), true, 1000), Ok(()));
        let act = m.tick(&read_live(&f, 2, false), 1016).expect("chest");
        m.on_action_ran(&act, 1016, 0);
        f.u16(SAVE_DATA, 103);
        f.u16(CURRENT_MAP, 103);
        assert!(m.tick(&read_live(&f, 3, false), 1500).is_none());
        let rec = m.record();
        assert_eq!((rec.skip_state, rec.stop_reason), (STATE_STOPPED, STOP_LEFT));

        // A step sent, then the room changes: the skip is done.
        let f = safe_room(108, 300, b"kl/klyt0100\0");
        let mut m = Machine::new();
        assert_eq!(m.start(&read_live(&f, 1, false), false, 100), Ok(()));
        let s0 = m.tick(&read_live(&f, 2, false), 116).expect("step 0");
        m.on_action_ran(&s0, 116, 0);
        f.u16(SAVE_DATA, 107);
        f.u16(CURRENT_MAP, 107);
        assert!(m.tick(&read_live(&f, 3, false), 200).is_none());
        assert_eq!(m.record().skip_state, STATE_DONE);
    }

    #[test]
    fn a_cancel_between_tick_and_call_drops_the_action() {
        let f = safe_room(122, 160, b"bs/bsyt0100\0");
        let mut m = Machine::new();
        assert_eq!(m.start(&read_live(&f, 1, false), true, 1000), Ok(()));
        let chest = m.tick(&read_live(&f, 2, false), 1016).expect("chest");
        assert!(m.action_pending(&chest));
        assert!(m.cancel(STOP_CANCELLED));
        assert!(!m.action_pending(&chest), "cancelled chest request must not run");
        assert_eq!((m.record().skip_state, m.record().stop_reason), (STATE_STOPPED, STOP_CANCELLED));
        assert_eq!(m.record().flags & FLAG_CHEST_IN_FLIGHT, 0);

        let mut m = Machine::new();
        assert_eq!(m.start(&read_live(&f, 1, false), false, 1000), Ok(()));
        let step = m.tick(&read_live(&f, 2, false), 1016).expect("step 0");
        assert!(m.action_pending(&step));
        m.on_action_ran(&step, 1016, 0);
        assert!(!m.action_pending(&step), "a step already sent isn't sent again");
        assert!(m.cancel(STOP_CANCELLED));
        assert!(!m.action_pending(&step));
    }

    #[test]
    fn zanarkand_stall_needs_a_readable_worker_table() {
        // Story exactly 2767 but no worker table: not the verified state.
        let f = safe_room(320, 2767, b"zn/znkd0900\0");
        let live = read_live(&f, 1, true);
        assert!(!live.stalled);
        // Worker 39 running entry 46: not stalled either.
        f.u16(CTRL0 + ctrl::ACTORS, 40);
        f.u16(CTRL0 + ctrl::WORKERS, 40);
        f.u32(CTRL0 + ctrl::WORK, 0x0200_0000);
        assert!(read_live(&f, 2, true).stalled);
        let w39 = 0x0200_0000 + worker_offset(39, Classes { actors: 40, c5b8: 0, c558: 0, c2e8: 0 });
        f.u16(w39 + bridge::signal::sigwork::ENTRY, 46);
        f.u8(w39 + worker::LEVEL, 1);
        assert!(!read_live(&f, 3, true).stalled);
        // Any other story value: not stalled.
        f.u8(w39 + worker::LEVEL, 0);
        f.u16(SAVE_DATA + STORY_OFF, 2768);
        assert!(!read_live(&f, 4, true).stalled);
    }

    #[test]
    fn encoding_is_fixed_64_bytes() {
        let r = Record {
            update: 0x0102_0304,
            trial_id: TRIAL_BESAID,
            unfinished: true,
            has_chest: true,
            chest_open: false,
            safe_now: true,
            skip_state: STATE_STEPPING,
            stop_reason: STOP_NONE,
            flags: FLAG_PLAYER_CONTROL | FLAG_PRIZE_TAKEN,
            room: 122,
            map: 122,
            story: 160,
            started_room: 122,
            step_index: 1,
            step_count: 1,
            chest_bits: 1,
            visit: 7,
            vcount: 420,
        };
        let b = encode(&r);
        assert_eq!(&b[0..4], b"FXCL");
        assert_eq!(u16::from_le_bytes([b[4], b[5]]), VERSION);
        assert_eq!(usize::from(u16::from_le_bytes([b[6], b[7]])), BYTES);
        assert_eq!(u32::from_le_bytes([b[8], b[9], b[10], b[11]]), 0x0102_0304);
        assert_eq!((b[12], b[13], b[14], b[15], b[16], b[17], b[18], b[19]), (1, 1, 1, 0, 1, 2, 0, FLAG_PLAYER_CONTROL | FLAG_PRIZE_TAKEN));
        assert_eq!(u16::from_le_bytes([b[20], b[21]]), 122);
        assert_eq!(u16::from_le_bytes([b[24], b[25]]), 160);
        assert_eq!((b[28], b[29], b[30]), (1, 1, 1));
        assert_eq!(u32::from_le_bytes([b[32], b[33], b[34], b[35]]), 7);
        assert_eq!(u32::from_le_bytes([b[36], b[37], b[38], b[39]]), 420);
        assert!(b[40..].iter().all(|&x| x == 0));
    }
}
