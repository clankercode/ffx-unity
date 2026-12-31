// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B603, mp-battle-tap).

//! The battle tap: what a shared battle needs to know about the battle this game plays, observed at
//! the same points as the desktop multiplayer mod (its `docs/design.md` 3.1; ours:
//! `docs/multiplayer-battle-tap.md`). It only reads the game.
//!
//! **Start.** `MsBattleExe(mode, field, group, slot)` (`0x00781020`), mode 0, starts a battle from the
//! field. The seed (the 68 `brnd` words, `rnd`'s two words, `g_BtlRandFixed`) and the 0x68C0-byte
//! save block are copied BEFORE the game's own function runs, since it draws and writes; the label
//! (`MsBattleGetNum`) and the forced first strike are read after it. A call that starts nothing (no
//! file for the formation) leaves the battle status 0 and is dropped.
//!
//! **Turns.** `MsRegistInputCue(chr, prio, turn, flag)` (`0x007b2430`; its Rust caller goes through the
//! hook table since `docs/upstream/ffx-rust-battle-hook-routes.patch`) accepts a turn. An accepted cue
//! (it returned non-zero) counts, the battle's first is turn 1, and the state is hashed right after the
//! game's function, as the desktop mod does. Later in the same update hashed bytes can change: the caller
//! can raise an overdrive gauge, and a monster's own command joins the queue whose count is hashed.
//!
//! **Menu point.** `TOSetBtlActiveChr(chr)` (`0x0089bb10`) opens the command window of an actor the player
//! commands; noted when the window opened (the game's function does nothing with one open already).
//!
//! **End.** `AtelBattleEndCallback(kind, scene, map, how)` (`0x00861160`) gives the field back after a
//! battle; after a game over that is once the player dismissed its screen. A load leaves a battle through
//! the same call with a flee's end kinds, so its two ways out run inside [`leaving`], and that battle is
//! told as aborted. A battle freed without the call (one started over it) is closed as aborted at the
//! first frame boundary (`FFXApplication_animate`, `0x0042f520`) that finds no battle, or by the next
//! start.
//!
//! What happened goes into a ring of [`EVENTS`] events ([`Event`]) that `ffxu_battle_sync_events` reads.
//!
//! **Recording.** `--battle-tap-record=PATH` (or `FFXU_BATTLE_TAP_RECORD=PATH`) arms the tap when the
//! game starts and writes each event as a line of JSON ([`Recorder`]).
//!
//! Off by default. Disarmed, each hook reads one atomic and calls `next`. Arming takes effect at the
//! next battle's start, so a battle is either tapped whole or not at all.

mod allow; // lane B606 (mp-battle-drive): what another game may command
mod commands; // lane B606: the commands of a battle, told and given
mod drive; // lane B606: starting and playing a battle another game started
mod fiend; // lane B611 (mp-battle-api): what a monster can do
mod gate; // lane B606: whose turn it is to choose
mod house; // lane B611 (mp-battle-api): speed and pause while a battle is shared
mod tables; // lane B611: whether two games have the same moves
mod ai_stream; // lane B612 (mp-ai-stream): the monsters' private random stream
mod duel; // lane mp-duel-six-actor-spike: a battle of six party members, three a side
mod duel_facts; // lane mp-duel-engine: a player's own save and tables, to make their team of
mod weapon_slots; // the same: weapon effects for more than four of them
use commands::EVENT_COMMAND;
pub use commands::{BLOCK as COMMAND_BLOCK, Command, Reject, command, submit};
use drive::{EVENT_ABANDONED, EVENT_BEGAN, EVENT_READY, EVENT_REFUSED};
pub use drive::{Refusal, begin_own, check as check_drive, check_duel, go, hold, request as request_drive};
pub use duel::{Setup as Duel, Status as DuelStatus, forfeit as forfeit_duel, on as duel_runs, status as duel_status};
pub use duel_facts::{TABLES_LEN as DUEL_TABLES_LEN, save as duel_save, tables as duel_tables};
pub use fiend::{Move as FiendMove, moves as fiend_moves};
use gate::{EVENT_POINT, EVENT_UNFIT};
pub use gate::{SEATS, seats};
pub use house::{enforce, enforced};
pub use tables::data_hash;

use std::io::Write as _;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, MutexGuard, PoisonError};

use ffx_battle::actor::bridge::CHR_TOP;
use ffx_battle::battle_end::bridge::{END_GAME_OVER, END_KIND};
use ffx_battle::menu::bridge::END_FORCED;
use ffx_battle::state::bridge::STATUS;
use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

/// `MsBattleExe(mode, field, group, slot)` (cdecl): a battle starts (mode 0: from the field).
const BATTLE_EXE: u32 = 0x0078_1020;
/// `MsRegistInputCue(chr, prio, turn, flag)` (cdecl): a turn is accepted (-1) or not (0: the cue is full).
const REGIST_INPUT_CUE: u32 = 0x007b_2430;
/// `TOSetBtlActiveChr(chr)` (cdecl): the actor's command window opens.
const SET_BTL_ACTIVE_CHR: u32 = 0x0089_bb10;
/// `AtelBattleEndCallback(kind, scene, map, how)` (cdecl): the field takes over again.
const BATTLE_END_CALLBACK: u32 = 0x0086_1160;

/// `brnd`'s states: 68 words.
const BRND: u32 = 0x0113_5ee0;
pub const BRND_WORDS: usize = 68;
/// `rnd`'s seed, and the second word `MsRandMize` sets.
const RND: u32 = 0x00c4_2200;
const RND2: u32 = 0x00c4_2204;
/// `g_BtlRandFixed` (u16).
const RAND_FIXED: u32 = 0x0113_6410;
/// `g_SaveData`: the live save block.
const SAVE_BLOCK: u32 = 0x0112_ca90;
pub const SAVE_BLOCK_LEN: usize = 0x68c0;
/// The encounter type's two bytes (`MsBattleLabelExe`'s `a` and `b`).
const ENCOUNT_TYPE: u32 = 0x0112_a9d4;
/// `g_BtlFirstAttackSet` (i8): -1 none, 1 the party, 2 the monsters.
const FIRST_ATTACK_SET: u32 = 0x0112_a923;
/// `g_BtlCommandCueCount` (u8).
const COMMAND_CUES: u32 = 0x0112_bde1;

/// `g_BtlWindowOpen` (u32): a bit for each actor whose command window is open.
const WINDOW_OPEN: u32 = 0x023c_c08c;

/// The actor records the hash walks: slots 0..=0x1E of [`RECORD`] bytes from `CHR_TOP`'s pointer.
const SLOTS: u32 = 0x1f;
const RECORD: usize = 0xf90;
/// Non-zero in a slot that holds an actor.
const LIVE: usize = 0xdd2;
/// The hashed bytes of a record, in order (offset, length).
const HASHED: [(usize, usize); 8] = [
    (0x00e, 2),  // the character id
    (0x594, 8),  // max HP, max MP
    (0x5bc, 2),  // the overdrive gauge
    (0x5d0, 8),  // HP, MP
    (0x606, 18), // the statuses and their counters
    (0x65c, 8),  // the CTB wait and delay, cheer to jinx
    (0xdc8, 1),  // in the battle
    (0xdcc, 3),  // KO, escaped, stone
];

/// The Start rules byte's bits the tap must know (the protocol's `BattleRules`).
pub const RULE_PARITY_V1: u8 = 0x01;
pub const RULE_PARITY_V2: u8 = 0x02;
pub const RULE_PVP: u8 = 0x20;
pub const RULE_HASH_NO_CUES: u8 = 0x80;

/// The seed as the protocol's `SeedBlock` lays it out: `brnd`, `rnd`, `rnd2`, `rand_fixed`.
pub const SEED_BYTES: usize = BRND_WORDS * 4 + 4 + 4 + 2;

/// A battle's start (`ffxu_battle_sync_start` in `native/include/ffx_unity_core.h`).
#[repr(C)]
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Start {
    /// The tapped battle's number in this process, from 1.
    pub battle: u32,
    /// The game update it started in.
    pub update: u32,
    /// The label: `map << 16 | formation`.
    pub scene: u32,
    /// The forced first strike: -1 none, 1 the party, 2 the monsters.
    pub first_strike: i32,
    /// The encounter type's two bytes.
    pub encounter_a: u32,
    pub encounter_b: u32,
    /// The rules byte the tap was armed with, and NoGameOver (0x40) for a battle the story lets be lost.
    pub rules: u32,
    /// FNV-1a 32 over the seed's [`SEED_BYTES`] and over the save block.
    pub seed_digest: u32,
    pub block_digest: u32,
    pub block_len: u32,
    pub brnd: [u32; BRND_WORDS],
    pub rnd: u32,
    pub rnd2: u32,
    pub rand_fixed: u32,
}

impl Default for Start {
    fn default() -> Self {
        Self {
            battle: 0,
            update: 0,
            scene: 0,
            first_strike: -1,
            encounter_a: 0,
            encounter_b: 0,
            rules: 0,
            seed_digest: 0,
            block_digest: 0,
            block_len: 0,
            brnd: [0; BRND_WORDS],
            rnd: 0,
            rnd2: 0,
            rand_fixed: 0,
        }
    }
}

impl Start {
    /// The seed in the protocol's layout (little-endian).
    pub fn seed_bytes(&self) -> [u8; SEED_BYTES] {
        let mut out = [0; SEED_BYTES];
        for (w, o) in self.brnd.iter().zip(out.as_chunks_mut::<4>().0) {
            *o = w.to_le_bytes();
        }
        let at = BRND_WORDS * 4;
        out[at..at + 4].copy_from_slice(&self.rnd.to_le_bytes());
        out[at + 4..at + 8].copy_from_slice(&self.rnd2.to_le_bytes());
        out[at + 8..].copy_from_slice(&self.rand_fixed.to_le_bytes()[..2]);
        out
    }
}

const FNV_OFFSET: u32 = 2_166_136_261;
const FNV_PRIME: u32 = 16_777_619;

/// FNV-1a 32 over `bytes`, going on from `h`.
fn fnv1a(h: u32, bytes: &[u8]) -> u32 {
    bytes.iter().fold(h, |h, &b| (h ^ u32::from(b)).wrapping_mul(FNV_PRIME))
}

/// The hashed values after the actor records.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct Tail {
    rand_fixed: u16,
    /// `g_BtlCommandCueCount`: left out under [`RULE_HASH_NO_CUES`].
    cues: u8,
    /// The monsters' private random stream: only with both parity rules.
    ai_stream: u32,
}

/// One actor record's part of the hash: nothing for a slot without an actor.
fn hash_record(h: u32, record: &[u8]) -> u32 {
    if record[LIVE] == 0 {
        return h;
    }
    HASHED.iter().fold(h, |h, &(at, len)| fnv1a(h, &record[at..at + len]))
}

fn hash_tail(h: u32, rules: u8, tail: Tail) -> u32 {
    let mut h = fnv1a(h, &tail.rand_fixed.to_le_bytes());
    if rules & RULE_HASH_NO_CUES == 0 {
        h = fnv1a(h, &[tail.cues]);
    }
    const V2: u8 = RULE_PARITY_V1 | RULE_PARITY_V2;
    if rules & V2 == V2 {
        h = fnv1a(h, &tail.ai_stream.to_le_bytes());
    }
    h
}

/// What the hash of a battle's end covers of the save block: all before the config word, but for the play time (`+0xbc`,
/// u32), which runs by each game's own clock.
const SAVE_HASHED: [std::ops::Range<u32>; 2] = [0..0xbc, 0xc0..0x3d0c];

/// The protocol's End hash (lane mp-coop-rules-parity): FNV-1a over [`SAVE_HASHED`] of the live save block, once the field
/// has it back and before the results screen pays anything out. Two games that played the same battle have the same one.
fn save_hash(mem: &impl ffx_bridge::Mem) -> u32 {
    let mut block = [0u8; SAVE_HASHED[1].end as usize];
    mem.read_bytes(SAVE_BLOCK, &mut block);
    hash_save(&block)
}

fn hash_save(block: &[u8]) -> u32 {
    SAVE_HASHED.iter().fold(FNV_OFFSET, |h, r| fnv1a(h, &block[r.start as usize..r.end as usize]))
}

/// The per-turn state hash over a whole table of actor records (`docs/multiplayer-battle-tap.md`).
#[cfg(test)]
fn state_hash(records: &[u8], rules: u8, tail: Tail) -> u32 {
    let (records, _) = records.as_chunks::<RECORD>();
    hash_tail(records.iter().fold(FNV_OFFSET, |h, r| hash_record(h, r)), rules, tail)
}

/// The same hash over the running battle's records, one record copied at a time. `ai`: the monsters' private word
/// ([`ai_stream::word`]); a battle that has none is hashed without the rule.
fn live_hash(mem: &impl ffx_bridge::Mem, rules: u8, ai: Option<u32>) -> u32 {
    let top = CHR_TOP.get(mem);
    let mut record = [0u8; RECORD];
    let h = (0..SLOTS).fold(FNV_OFFSET, |h, slot| {
        mem.read_bytes(top.wrapping_add(slot * RECORD as u32), &mut record);
        hash_record(h, &record)
    });
    let rules = if ai.is_some() { rules } else { rules & !RULE_PARITY_V2 };
    let tail =
        Tail { rand_fixed: mem.read(RAND_FIXED), cues: mem.read(COMMAND_CUES), ai_stream: ai.unwrap_or_default() };
    hash_tail(h, rules, tail)
}

/// The bytes [`live_hash`] goes over, for a recording (lane B606), so that two that split can say in which field: for
/// each slot with an actor its number and its [`HASHED`] bytes, then `rand_fixed` and the cue count, the monsters'
/// private word if the battle has one, and in a duel what its own part goes over but for the bags ([`duel::state_bytes`]).
fn live_state(mem: &impl ffx_bridge::Mem, ai: Option<u32>) -> Vec<u8> {
    let top = CHR_TOP.get(mem);
    let mut record = [0u8; RECORD];
    let mut out = Vec::new();
    for slot in 0..SLOTS {
        mem.read_bytes(top.wrapping_add(slot * RECORD as u32), &mut record);
        push_state(&mut out, slot as u8, &record);
    }
    out.extend(mem.read::<u16>(RAND_FIXED).to_le_bytes());
    out.push(mem.read(COMMAND_CUES));
    out.extend(ai.into_iter().flat_map(u32::to_le_bytes));
    out.extend(duel::state_bytes(mem));
    out
}

fn push_state(out: &mut Vec<u8>, slot: u8, record: &[u8]) {
    if record[LIVE] != 0 {
        out.push(slot);
        HASHED.iter().for_each(|&(at, len)| out.extend(&record[at..at + len]));
    }
}

/// Where the tap stands (`ffxu_battle_sync_status` in `native/include/ffx_unity_core.h`).
#[repr(C)]
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Status {
    /// 1 while armed.
    pub armed: u32,
    /// 1 while a tapped battle runs.
    pub running: u32,
    /// The newest tapped battle's number (0 before the first), and its newest accepted turn: its number
    /// from 1 (0 before it), its actor's slot, the state hash and the game update.
    pub battle: u32,
    pub turn: u32,
    pub actor: u32,
    pub hash: u32,
    pub update: u32,
}

/// An event's kind (`FFXU_BATTLE_EVENT_*`).
pub const EVENT_START: u32 = 1;
pub const EVENT_TURN: u32 = 2;
pub const EVENT_MENU: u32 = 3;
pub const EVENT_END: u32 = 4;

/// A battle's result, as the protocol's End carries it.
pub const RESULT_UNKNOWN: u32 = 0;
pub const RESULT_VICTORY: u32 = 1;
pub const RESULT_ESCAPE: u32 = 2;
pub const RESULT_DEFEAT: u32 = 3;
pub const RESULT_ABORTED: u32 = 4;

/// One event (`ffxu_battle_event` in `native/include/ffx_unity_core.h`, which says what `a`, `b` and `c`
/// hold for each kind).
#[repr(C)]
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Event {
    /// From 1, never reused in this process.
    pub seq: u64,
    pub kind: u32,
    pub battle: u32,
    pub update: u32,
    pub turn: u32,
    pub a: u32,
    pub b: u32,
    pub c: u32,
    /// Lane B606: a menu point's number, for the kinds that have one. An END's: [`save_hash`], 0 for none. Else 0.
    pub point: u32,
}

/// The C ABI's sizes, which `FfxGame.BattleSync.cs` declares again (`BattleSyncInteropTests`).
const _: () = assert!(size_of::<Start>() == 324 && size_of::<Status>() == 28 && size_of::<Event>() == 40);

/// The events kept: a long battle's turns and menu points several times over.
pub const EVENTS: usize = 1024;

/// The newest [`EVENTS`] events. A reader that falls further behind sees the gap in `seq`.
struct Ring {
    rows: [Event; EVENTS],
    /// The newest event's `seq`; 0 before the first.
    last: u64,
}

impl Ring {
    const fn new() -> Self {
        const NONE: Event =
            Event { seq: 0, kind: 0, battle: 0, update: 0, turn: 0, a: 0, b: 0, c: 0, point: 0 };
        Self { rows: [NONE; EVENTS], last: 0 }
    }

    /// Keeps `event` under the next `seq`, and returns it with that.
    fn push(&mut self, event: Event) -> Event {
        self.last += 1;
        let event = Event { seq: self.last, ..event };
        self.rows[(self.last % EVENTS as u64) as usize] = event;
        event
    }

    /// The oldest events after `after`, in order, as many as `out` holds; and how many events after
    /// `after` are gone.
    fn read(&self, after: u64, out: &mut [Event]) -> (usize, u64) {
        // an `after` from the future (another process's) reads nothing
        let oldest = self.last.saturating_sub(EVENTS as u64);
        let lost = oldest.saturating_sub(after);
        let from = after.max(oldest);
        let n = out.len().min(self.last.saturating_sub(from) as usize);
        for (k, row) in out[..n].iter_mut().enumerate() {
            *row = self.rows[((from + 1 + k as u64) % EVENTS as u64) as usize];
        }
        (n, lost)
    }
}

/// The events after `after` ([`Ring::read`]).
pub fn events_into(after: u64, out: &mut [Event]) -> (usize, u64) {
    lock().ring.read(after, out)
}

/// The end kind the game decided (`MsGetBattleEndStatus`) as a result: kept at `forced` first
/// (`g_BtlEndForced`), fixed at `kind` later (`g_BtlEndKind`). 4 is a win without a kill (every monster
/// left or was removed); 6 is the soft reset.
fn result_of(forced: u8, kind: i8) -> u32 {
    match if forced != 0 { i32::from(forced) } else { i32::from(kind) } {
        1 => RESULT_DEFEAT,
        2 | 4 => RESULT_VICTORY,
        3 | 5 => RESULT_ESCAPE,
        _ => RESULT_ABORTED,
    }
}

/// Lower-case hex.
fn hex(bytes: &[u8]) -> String {
    use std::fmt::Write as _;
    bytes.iter().fold(String::with_capacity(bytes.len() * 2), |mut s, b| {
        let _ = write!(s, "{b:02x}");
        s
    })
}

/// The battles as JSON lines, one object an event (docs/multiplayer-battle-tap.md lists the fields).
///
/// A start holds the save block: a recording is a player's save. It goes to a new file only, and never
/// into a git work tree.
struct Recorder {
    file: std::fs::File,
    path: PathBuf,
    /// The bytes it may still write.
    room: usize,
}

/// A recording's largest size: over a thousand battles' save blocks. It stops before the line that would
/// pass it.
const RECORDING_CAP: usize = 64 << 20;

/// The open recording. Its lock is held while the disk is written, and never waited for under [`lock`]:
/// a slow disk holds up the thread that writes, not the ones that poll the tap.
static RECORDER: Mutex<Option<Recorder>> = Mutex::new(None);

fn recorder() -> MutexGuard<'static, Option<Recorder>> {
    RECORDER.lock().unwrap_or_else(PoisonError::into_inner)
}

/// An event still to be written; a start with its save block.
struct Unsaved {
    event: Event,
    start: Option<Box<(Start, [u8; SAVE_BLOCK_LEN])>>,
    /// A command's bytes.
    command: Option<Command>,
    /// What a turn's hash was made of ([`live_state`], lane B606).
    state: Option<Vec<u8>>,
}

/// Writes the events kept for the recording, in their order.
fn write_recording() {
    let mut open = recorder();
    // taken under the recorder's lock, so that two threads cannot swap two events
    let unsaved = std::mem::take(&mut lock().unsaved);
    let Some(r) = open.as_mut() else { return };
    if let Err(why) = unsaved.iter().try_for_each(|u| r.write(u)) {
        eprintln!("ffx battle tap: recording stopped: {}: {why}", r.path.display());
        *open = None;
        let mut s = lock();
        s.recording = false;
        s.unsaved.clear();
    }
}

impl Recorder {
    fn create(path: &Path, room: usize) -> Result<Self, String> {
        let shown = path.display();
        let folder = path.parent().filter(|p| !p.as_os_str().is_empty()).unwrap_or(Path::new("."));
        let folder = folder.canonicalize().map_err(|e| format!("{shown}: its folder: {e}"))?;
        if let Some(tree) = folder.ancestors().find(|p| p.join(".git").exists()) {
            return Err(format!("{shown} is in the git work tree {}: it would hold a save", tree.display()));
        }
        let mut options = std::fs::OpenOptions::new();
        options.write(true).create_new(true);
        #[cfg(unix)]
        std::os::unix::fs::OpenOptionsExt::mode(&mut options, 0o600);
        let file = options.open(path).map_err(|e| format!("{shown}: {e}"))?;
        Ok(Self { file, path: path.to_owned(), room })
    }

    fn write(&mut self, unsaved: &Unsaved) -> Result<(), String> {
        let line = Self::line(unsaved);
        self.room = self.room.checked_sub(line.len()).ok_or("it reached its largest size")?;
        self.file.write_all(line.as_bytes()).map_err(|e| e.to_string())
    }

    fn line(Unsaved { event, start, command, state }: &Unsaved) -> String {
        let Event { battle, update, turn, a, b, c, point, .. } = *event;
        let line = match (event.kind, start.as_deref()) {
            (EVENT_START, Some((start, block))) => {
                let level = flate2::Compression::default();
                let mut packed = flate2::write::DeflateEncoder::new(Vec::new(), level);
                // writing into a Vec does not fail
                let packed = packed.write_all(block).and_then(|()| packed.finish()).unwrap_or_default();
                serde_json::json!({
                    "kind": "start", "version": 1, "battle": battle, "update": update,
                    "scene": start.scene, "first_strike": start.first_strike,
                    "encounter": [start.encounter_a, start.encounter_b], "rules": start.rules,
                    "seed": hex(&start.seed_bytes()), "seed_digest": format!("{:08x}", start.seed_digest),
                    "block": hex(&packed), "block_len": start.block_len,
                    "block_digest": format!("{:08x}", start.block_digest),
                })
            }
            (EVENT_TURN, _) => serde_json::json!({
                "kind": "turn", "battle": battle, "update": update, "turn": turn, "actor": a,
                "hash": format!("{b:08x}"), "state": state.as_deref().map(hex),
            }),
            (EVENT_MENU, _) => serde_json::json!({
                "kind": "menu", "battle": battle, "update": update, "turn": turn, "actor": a,
            }),
            (EVENT_REFUSED, _) => serde_json::json!({
                "kind": "refused", "battle": battle, "update": update, "turn": turn, "why": a,
            }),
            (EVENT_READY, _) => serde_json::json!({
                "kind": "ready", "battle": battle, "update": update, "turn": turn,
            }),
            (EVENT_ABANDONED, _) => serde_json::json!({
                "kind": "abandoned", "battle": battle, "update": update, "turn": turn,
            }),
            (EVENT_POINT, _) => serde_json::json!({
                "kind": "point", "battle": battle, "update": update, "turn": turn, "actor": a, "owner": b,
                "point": point,
            }),
            (EVENT_UNFIT, _) => serde_json::json!({
                "kind": "unfit", "battle": battle, "update": update, "turn": turn, "actor": a, "why": b, "point": point,
            }),
            (EVENT_COMMAND, _) => serde_json::json!({
                "kind": "command", "battle": battle, "update": update, "turn": turn, "actor": a,
                "point": point, "from": (["menu", "queue", "here"][b.min(2) as usize]), "taken": c != 0,
                "gil": command.map_or(0, |c| c.gil), "block": command.map(|c| hex(&c.block)),
            }),
            (EVENT_BEGAN, _) => serde_json::json!({
                "kind": "began", "battle": battle, "update": update, "turn": turn, "seed_digest": format!("{a:08x}"),
                "restored": b != 0, "before_go": c != 0,
            }),
            _ => serde_json::json!({
                "kind": "end", "battle": battle, "update": update, "turn": turn, "result": a,
                "end_kind": b, "game_over": c != 0, "save_hash": (point != 0).then(|| format!("{point:08x}")),
            }),
        };
        line.to_string() + "\n"
    }
}

/// `--battle-tap-record=PATH`, else `FFXU_BATTLE_TAP_RECORD=PATH`.
fn record_path() -> Option<PathBuf> {
    std::env::args_os()
        .find_map(|a| a.to_str().and_then(|a| a.strip_prefix("--battle-tap-record=")).map(PathBuf::from))
        .or_else(|| std::env::var_os("FFXU_BATTLE_TAP_RECORD").map(PathBuf::from))
        .filter(|p| !p.as_os_str().is_empty())
}

/// Records every battle from now on into the new file `path`, with the tap armed under no rule.
fn record_to(path: &Path, cap: usize) -> Result<(), String> {
    let new = Recorder::create(path, cap)?;
    *recorder() = Some(new);
    lock().recording = true;
    arm(0);
    Ok(())
}

/// The one gate every hook reads first. Changed only under [`lock`], with [`State::generation`].
static ARMED: AtomicBool = AtomicBool::new(false);

struct State {
    /// The rules byte the next battle starts with.
    rules: u8,
    /// Battles tapped so far.
    battles: u32,
    /// A tapped battle runs.
    running: bool,
    /// Bumped by every [`arm`] and [`disarm`]: a battle start that spans one is not tapped.
    generation: u64,
    /// A load threw the running battle away ([`leaving`]).
    abandoned: bool,
    /// The newest battle's start; `battle` 0 before the first.
    start: Start,
    /// Its newest accepted turn: number, actor, hash, update.
    turn: Status,
    ring: Ring,
    /// The bytes of the newest commands (lane B606).
    commands: commands::Told,
    /// Events are kept in `unsaved` for [`write_recording`].
    recording: bool,
    unsaved: Vec<Unsaved>,
    /// Its save block, as the start found it.
    block: [u8; SAVE_BLOCK_LEN],
}

static STATE: Mutex<State> = Mutex::new(State {
    rules: 0,
    battles: 0,
    running: false,
    generation: 0,
    abandoned: false,
    ring: Ring::new(),
    commands: commands::Told::new(),
    recording: false,
    unsaved: Vec::new(),
    turn: Status { armed: 0, running: 0, battle: 0, turn: 0, actor: 0, hash: 0, update: 0 },
    start: Start {
        battle: 0,
        update: 0,
        scene: 0,
        first_strike: -1,
        encounter_a: 0,
        encounter_b: 0,
        rules: 0,
        seed_digest: 0,
        block_digest: 0,
        block_len: 0,
        brnd: [0; BRND_WORDS],
        rnd: 0,
        rnd2: 0,
        rand_fixed: 0,
    },
    block: [0; SAVE_BLOCK_LEN],
});

impl State {
    fn event(&mut self, kind: u32, update: u32, abc: [u32; 3]) {
        self.event_at(kind, update, abc, 0);
    }

    /// An event of a turn's menu point (lane B606).
    fn event_at(&mut self, kind: u32, update: u32, [a, b, c]: [u32; 3], point: u32) {
        let (battle, turn) = (self.start.battle, self.turn.turn);
        let event = self.ring.push(Event { seq: 0, kind, battle, update, turn, a, b, c, point });
        if self.recording {
            let start = (kind == EVENT_START).then(|| Box::new((self.start, self.block)));
            self.unsaved.push(Unsaved { event, start, command: None, state: None });
        }
    }

    /// A command of the running tapped battle (lane B606); its event names it.
    fn command(&mut self, update: u32, c: Command) {
        if !self.running {
            return;
        }
        self.event_at(EVENT_COMMAND, update, [c.actor, c.from, c.taken], c.point);
        let c = Command { seq: self.ring.last, battle: self.start.battle, turn: self.turn.turn, ..c };
        self.commands.keep(c);
        if let Some(u) = self.unsaved.last_mut().filter(|u| u.event.seq == c.seq) {
            u.command = Some(c);
        }
    }

    /// The running tapped battle is over. `save`: [`save_hash`], or 0 when no save is to be compared.
    fn end(&mut self, update: u32, result: u32, raw_kind: u32, game_over: u32, save: u32) {
        if std::mem::take(&mut self.running) {
            let save = if result == RESULT_ABORTED { 0 } else { save };
            self.event_at(EVENT_END, update, [result, raw_kind, game_over], save);
        }
    }
}

/// Never held while the game's code runs.
fn lock() -> MutexGuard<'static, State> {
    STATE.lock().unwrap_or_else(PoisonError::into_inner)
}

/// Changes the state, then writes what that recorded, with the state's lock free again.
fn tell(change: impl FnOnce(&mut State)) {
    let mut s = lock();
    change(&mut s);
    let unsaved = !s.unsaved.is_empty();
    drop(s);
    if unsaved {
        write_recording();
    }
}

/// Arms the tap for battles that start from now on, hashing under `rules` (the protocol's Start rules
/// byte). False, with the tap left as it was, for rules it cannot hash truthfully: ParityV2 without the ParityV1
/// it builds on, and a duel, which is more than its rules: that one is asked for whole ([`check_duel`]), and its battle is
/// hashed under its own rules.
pub fn arm(rules: u32) -> bool {
    let Ok(rules) = u8::try_from(rules) else { return false };
    if rules & RULE_PVP != 0 || ai_stream::lacks_v1(u32::from(rules)) {
        return false;
    }
    let mut s = lock();
    s.rules = rules;
    s.generation += 1;
    ARMED.store(true, Ordering::Release);
    true
}

/// Disarms it: every hook only calls `next` again, and a tapped battle under way is not followed any
/// more (its end is told as unknown, at the last update the tap saw). One that is just starting is not
/// tapped at all. What was captured stays readable.
pub fn disarm() {
    tell(|s| {
        ARMED.store(false, Ordering::Release);
        s.generation += 1;
        let update = s.turn.update.max(s.start.update);
        s.end(update, RESULT_UNKNOWN, 0, 0, 0);
    });
    drive::disarmed();
}

/// Runs `f`, a load's way out of a battle (`battle::leave_battle`, `battle::force_end_battle`), and notes
/// whether it threw the battle away. Both end it through the game's own paths, with the end kinds of a
/// flee, so only this note tells them apart. An `f` that changes no end kind (refused, asked too early,
/// already ending) changes nothing here; one that takes its end back takes the note back.
///
/// Lane B606: a battle held at the load barrier is let go first ([`drive::let_go`]): of a held battle the hold is the only
/// thing in the way of an end, and a leave has no argument that could be wrong. `update`: now.
pub fn leaving<M: ffx_bridge::Mem, R>(mem: &mut M, update: u32, f: impl FnOnce(&mut M) -> R) -> R {
    drive::let_go(update);
    let kinds = |mem: &M| (END_FORCED.get(mem), END_KIND.get(mem));
    let before = kinds(mem);
    let ret = f(mem);
    let after = kinds(mem);
    if after != before {
        lock().abandoned = after != (0, 0);
    }
    ret
}

/// What a developer save asked for now gets ([`leave_first`]).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum LeaveFirst {
    /// Nothing is in its way.
    Go,
    /// A battle has to end first; it was asked to.
    Wait,
    /// The Game Over screen is up, or on its way: only the player ends that.
    GameOver,
}

/// Lane B606: whether a developer save must wait because a battle runs while the tap is armed; it is asked to end, at
/// every call. The developers' loader changes the room under a battle, whose motions can then hang the game (in any
/// battle, tapped or not), so this does what the frontend does before each load. A battle that stays busy is ended by
/// force once it has stood still for long enough (`battle::force_end_rule`). A battle in game over takes no leave: it
/// ends when the player dismisses the screen, which may be never. A lost battle that is no game over ends by itself.
pub fn leave_first(shared: &std::sync::Arc<ffx_host::exec::Shared>) -> LeaveFirst {
    let mut mem = ffx_host::arena::ArenaMem { arena: std::sync::Arc::clone(shared.arena()) };
    if !ARMED.load(Ordering::Acquire) || STATUS.get(&mem) == 0 {
        return LeaveFirst::Go;
    }
    if END_GAME_OVER.get(&mem) != 0 {
        return LeaveFirst::GameOver;
    }
    let still = crate::summon_trace::still_updates();
    let _ = leaving(&mut mem, shared.clock.frame(), |m| {
        let left = crate::battle::leave_battle(m);
        // refused while the battle is at work, or ends already
        crate::battle::force_end_battle(m, still).or(left)
    });
    LeaveFirst::Wait
}

/// The game stopped: the next one in this process starts with the tap off.
pub fn reset() {
    disarm();
    drive::reset();
    duel::reset();
    house::reset();
    lock().recording = false;
    *recorder() = None;
}

pub fn status() -> Status {
    let s = lock();
    let armed = u32::from(ARMED.load(Ordering::Acquire));
    Status { armed, running: u32::from(s.running), battle: s.start.battle, ..s.turn }
}

/// The newest tapped battle's start and, with a `block` of at least [`SAVE_BLOCK_LEN`] bytes, its save
/// block (both of the same battle). `None` before the first.
pub fn start_into(block: Option<&mut [u8]>) -> Option<Start> {
    let s = lock();
    if s.start.battle == 0 {
        return None;
    }
    if let Some(out) = block {
        out.get_mut(..SAVE_BLOCK_LEN)?.copy_from_slice(&s.block);
    }
    Some(s.start)
}

/// Chains stack, the last one added running first: registered before `entry` (lane B512), so that a
/// forced encounter kind (`--battle-entry`) is in place when the tap reads it.
pub fn register(table: &mut Table) {
    assert!(table.chain(BATTLE_EXE, Link::Rust(on_battle_exe)));
    assert!(table.chain(REGIST_INPUT_CUE, Link::Rust(on_regist_input_cue)));
    assert!(table.chain(SET_BTL_ACTIVE_CHR, Link::Rust(on_set_btl_active_chr)));
    assert!(table.chain(BATTLE_END_CALLBACK, Link::Rust(on_battle_end_callback)));
    assert!(table.chain(crate::hidden::ANIMATE, Link::Rust(on_animate)));
    drive::register(table); // after the tap's, so before them
    duel::register(table);
    if let Some(path) = record_path() {
        match record_to(&path, RECORDING_CAP) {
            Ok(()) => eprintln!("ffx battle tap: recording to {} (it holds a save)", path.display()),
            Err(e) => eprintln!("ffx battle tap: not recording: {e}"),
        }
    }
}

fn on_battle_exe(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ARMED.load(Ordering::Acquire) || !e.is_main() || args.arg(Conv::Cdecl, 0) != 0 {
        return next.call(e, args);
    }
    #[cfg(test)]
    tests::meanwhile(tests::Moment::Checked);
    // both under the lock: a disarm from here on is seen as another generation below
    let generation = {
        let s = lock();
        ARMED.load(Ordering::Acquire).then_some(s.generation)
    };
    let Some(generation) = generation else { return next.call(e, args) };
    let mut start = Start { block_len: SAVE_BLOCK_LEN as u32, ..Start::default() };
    let mut block = [0u8; SAVE_BLOCK_LEN];
    {
        let mem = e.mem();
        for (k, w) in start.brnd.iter_mut().enumerate() {
            *w = mem.read(BRND + 4 * k as u32);
        }
        start.rnd = mem.read(RND);
        start.rnd2 = mem.read(RND2);
        start.rand_fixed = u32::from(mem.read::<u16>(RAND_FIXED));
        start.encounter_a = u32::from(mem.read::<u8>(ENCOUNT_TYPE));
        start.encounter_b = u32::from(mem.read::<u8>(ENCOUNT_TYPE + 1));
        mem.read_bytes(SAVE_BLOCK, &mut block);
    }
    #[cfg(test)]
    tests::meanwhile(tests::Moment::Copied);
    let ret = next.call(e, args);
    let mem = e.mem();
    // no file for the formation: nothing started
    if STATUS.get(&mem) == 0 {
        return ret;
    }
    start.update = e.shared().clock.frame();
    start.scene = ffx_battle::state::bridge::ms_battle_get_num(&mem);
    start.first_strike = i32::from(mem.read::<i8>(FIRST_ATTACK_SET));
    start.seed_digest = fnv1a(FNV_OFFSET, &start.seed_bytes());
    start.block_digest = fnv1a(FNV_OFFSET, &block);
    let own_rules = drive::own_rules(&mem);
    let not_here = ai_stream::rule_without_stream();
    tell(|s| {
        // the game freed a battle still running to start this one
        s.end(start.update, RESULT_ABORTED, 0, 0, 0);
        // armed or disarmed by another thread while the game's function ran: this battle had begun already
        if s.generation != generation {
            return;
        }
        s.battles = s.battles.wrapping_add(1).max(1);
        start.battle = s.battles;
        start.rules = u32::from((s.rules | own_rules) & !not_here);
        s.start = start;
        s.block = block;
        s.turn = Status::default();
        s.running = true;
        s.abandoned = false;
        s.event(EVENT_START, start.update, [start.scene, start.first_strike as u32, start.seed_digest]);
    });
    ret
}

fn on_regist_input_cue(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if !ARMED.load(Ordering::Acquire) || ret.eax == 0 || !e.is_main() {
        return ret;
    }
    let update = e.shared().clock.frame();
    let ai = ai_stream::word();
    tell(|s| {
        if s.running {
            s.turn.turn += 1;
            s.turn.actor = args.arg(Conv::Cdecl, 0) & 0xff;
            s.turn.hash = duel::hash(&e.mem(), live_hash(&e.mem(), s.start.rules as u8, ai));
            s.turn.update = update;
            let Status { actor, hash, .. } = s.turn;
            s.event(EVENT_TURN, update, [actor, hash, 0]);
            if s.recording && let Some(u) = s.unsaved.last_mut() {
                u.state = Some(live_state(&e.mem(), ai));
            }
        }
    });
    ret
}

fn on_set_btl_active_chr(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ARMED.load(Ordering::Acquire) || !e.is_main() {
        return next.call(e, args);
    }
    let was: u32 = e.mem().read(WINDOW_OPEN);
    let ret = next.call(e, args);
    let is: u32 = e.mem().read(WINDOW_OPEN);
    let actor = args.arg(Conv::Cdecl, 0) & 0xff;
    let update = e.shared().clock.frame();
    tell(|s| {
        if was == 0 && is != 0 && s.running {
            s.event(EVENT_MENU, update, [actor, 0, 0]);
        }
    });
    ret
}

fn on_battle_end_callback(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ARMED.load(Ordering::Acquire) || !e.is_main() {
        return next.call(e, args);
    }
    // read before the field takes over
    let mem = e.mem();
    let (forced, kind) = (END_FORCED.get(&mem), END_KIND.get(&mem));
    let how = args.arg(Conv::Cdecl, 3) as i8;
    let raw = if forced != 0 { u32::from(forced) } else { u32::from(kind.max(how).max(0) as u8) };
    let over = u32::from(END_GAME_OVER.get(&mem) != 0);
    let update = e.shared().clock.frame();
    let end = |save| {
        tell(|s| {
            let result = if s.abandoned { RESULT_ABORTED } else { result_of(forced, kind.max(how)) };
            s.end(update, result, raw, over, save);
        });
    };
    if over != 0 {
        // the game's function goes to the title, where no save is left to compare (a guest's own is back by then)
        end(0);
        return next.call(e, args);
    }
    // the game's function writes how it ended into the save, and that is hashed too
    let ret = next.call(e, args);
    end(save_hash(&e.mem()));
    ret
}

/// The frame boundary: a tapped battle the game freed without its end callback.
fn on_animate(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if ARMED.load(Ordering::Acquire) && e.is_main() && STATUS.get(&e.mem()) == 0 {
        let update = e.shared().clock.frame();
        tell(|s| s.end(update, RESULT_ABORTED, 0, 0, 0));
    }
    next.call(e, args)
}

/// The tap follows the one game of its process. A test that plays a game, or that is one, holds this:
/// a second game's frames would end the first one's battle.
#[cfg(test)]
pub(crate) fn one_game() -> MutexGuard<'static, ()> {
    static ONE: Mutex<()> = Mutex::new(());
    ONE.lock().unwrap_or_else(PoisonError::into_inner)
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_battle::state::bridge::{FIELD_INDEX, FIELD_RECORDS, SCENE_GROUP};
    use ffx_host::table::{Entry, Port};

    /// The tap's state is the process's: one test at a time, each from a fresh one.
    pub(super) fn fresh() -> MutexGuard<'static, ()> {
        let one = one_game();
        reset();
        let mut s = lock();
        s.rules = 0;
        s.battles = 0;
        s.start = Start::default();
        s.block = [0; SAVE_BLOCK_LEN];
        s.turn = Status::default();
        s.running = false;
        s.abandoned = false;
        s.ring = Ring::new();
        s.commands = commands::Told::new();
        s.recording = false;
        s.unsaved.clear();
        drop(s);
        *recorder() = None;
        one
    }

    #[test]
    fn the_ring_wraps_and_counts_what_it_lost() {
        let mut ring = Box::new(Ring::new());
        let mut out = [Event::default(); 8];
        assert_eq!(ring.read(0, &mut out), (0, 0), "empty");
        let push = |ring: &mut Ring, n: u32| {
            for a in 0..n {
                ring.push(Event { a, ..Event::default() });
            }
        };
        push(&mut ring, 3);
        assert_eq!(ring.read(0, &mut out), (3, 0));
        assert_eq!(out[..3].iter().map(|e| e.seq).collect::<Vec<_>>(), [1, 2, 3]);
        assert_eq!(ring.read(2, &mut out), (1, 0));
        assert_eq!((out[0].seq, out[0].a), (3, 2));
        assert_eq!(ring.read(3, &mut out), (0, 0), "nothing new");
        assert_eq!(ring.read(99, &mut out), (0, 0), "an unknown future");
        assert_eq!(ring.read(0, &mut []), (0, 0));
        // full to the last row, then one more
        push(&mut ring, EVENTS as u32 - 3);
        assert_eq!(ring.read(0, &mut out).1, 0);
        assert_eq!(out[0].seq, 1);
        push(&mut ring, 1);
        assert_eq!(ring.read(0, &mut out), (8, 1), "the oldest one is gone");
        assert_eq!(out[0].seq, 2);
        push(&mut ring, 5 * EVENTS as u32);
        // a reader in small steps gets every event left, once, in order
        let (mut after, mut seen, mut lost) = (0, Vec::new(), 0);
        loop {
            let (n, gone) = ring.read(after, &mut out);
            lost += gone;
            if n == 0 {
                break;
            }
            seen.extend(out[..n].iter().map(|e| e.seq));
            after = out[n - 1].seq;
        }
        let last = 6 * EVENTS as u64 + 1;
        assert_eq!(seen, (last - EVENTS as u64 + 1..=last).collect::<Vec<_>>());
        assert_eq!(lost, last - EVENTS as u64);
    }

    /// A folder of this test's own outside any work tree, gone with it.
    struct Folder(PathBuf);
    impl Folder {
        fn new(name: &str) -> Self {
            let dir = std::env::temp_dir().join(format!("ffxu-battle-tap-{name}-{}", std::process::id()));
            std::fs::create_dir_all(&dir).unwrap();
            Self(dir)
        }
    }
    impl Drop for Folder {
        fn drop(&mut self) {
            let _ = std::fs::remove_dir_all(&self.0);
        }
    }

    #[test]
    fn a_recording_holds_the_start_and_every_turn() {
        let _one = fresh();
        let folder = Folder::new("record");
        let path = folder.0.join("a.jsonl");
        let mut e = game();
        e.mem().write_bytes(RECORDS, &records());
        CHR_TOP.set(&mut e.mem(), RECORDS);
        record_to(&path, RECORDING_CAP).unwrap();
        assert_eq!(status().armed, 1, "recording arms the tap");
        e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap();
        e.call_cdecl(REGIST_INPUT_CUE, &[3, 0, 1, 0]).unwrap();
        let first = status();
        e.call_cdecl(REGIST_INPUT_CUE, &[WRITES, 0, 1, 0]).unwrap();
        e.call_cdecl(SET_BTL_ACTIVE_CHR, &[3]).unwrap();
        END_FORCED.set(&mut e.mem(), 3);
        e.call_cdecl(BATTLE_END_CALLBACK, &[1, 0, 0, 0]).unwrap();
        // each line is there as soon as it happened
        let text = std::fs::read_to_string(&path).unwrap();
        let lines: Vec<serde_json::Value> = text.lines().map(|l| serde_json::from_str(l).unwrap()).collect();
        let kinds: Vec<_> = lines.iter().map(|l| l["kind"].as_str().unwrap()).collect();
        assert_eq!(kinds, ["start", "turn", "turn", "menu", "end"]);
        let mut block = vec![0u8; SAVE_BLOCK_LEN];
        let start = start_into(Some(&mut block)).unwrap();
        let l = &lines[0];
        assert_eq!((l["scene"].as_u64(), l["first_strike"].as_i64()), (Some(0x0046_0006), Some(2)));
        assert_eq!(l["seed"], hex(&start.seed_bytes()));
        assert_eq!(l["block_digest"], format!("{:08x}", start.block_digest));
        let packed = l["block"].as_str().unwrap();
        let packed: Vec<u8> =
            (0..packed.len() / 2).map(|k| u8::from_str_radix(&packed[2 * k..2 * k + 2], 16).unwrap()).collect();
        let mut out = Vec::new();
        std::io::Read::read_to_end(&mut flate2::read::DeflateDecoder::new(&packed[..]), &mut out).unwrap();
        assert!(out == block, "the block inflates to itself");
        assert_eq!((lines[1]["turn"].as_u64(), lines[1]["actor"].as_u64()), (Some(1), Some(3)));
        assert_eq!(lines[1]["hash"], format!("{:08x}", first.hash));
        assert_eq!(lines[2]["hash"], format!("{:08x}", status().hash));
        // the bytes the hash was made of, as they were then: three actors' and the tail (rand_fixed, the cues)
        let state = lines[1]["state"].as_str().unwrap();
        let state: Vec<u8> =
            (0..state.len() / 2).map(|k| u8::from_str_radix(&state[2 * k..2 * k + 2], 16).unwrap()).collect();
        let (actors, tail) = state.split_at(state.len() - 3);
        assert_eq!(actors.chunks(51).map(|a| a[0]).collect::<Vec<_>>(), [0, 2, 30]);
        let h = actors.chunks(51).fold(FNV_OFFSET, |h, a| fnv1a(h, &a[1..]));
        assert_eq!(fnv1a(h, tail), first.hash);
        assert_eq!((lines[4]["result"].as_u64(), lines[4]["game_over"].as_bool()), (Some(2), Some(false)));
        // the game stopped: nothing is written any more, and the tap is off
        reset();
        e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap();
        assert_eq!((status().armed, std::fs::read_to_string(&path).unwrap() == text), (0, true));
    }

    #[test]
    fn a_recording_stops_before_it_passes_its_cap() {
        let _one = fresh();
        let folder = Folder::new("cap");
        let mut e = game();
        e.mem().write_bytes(RECORDS, &records());
        CHR_TOP.set(&mut e.mem(), RECORDS);
        let mut play = |name: &str, cap: usize| {
            let path = folder.0.join(name);
            record_to(&path, cap).unwrap();
            e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap();
            for _ in 0..3 {
                e.call_cdecl(REGIST_INPUT_CUE, &[3, 0, 1, 0]).unwrap();
            }
            assert_eq!((status().armed, status().turn), (1, 3), "the tap goes on without its recording");
            let open = recorder().is_some();
            let s = lock();
            let recording = (s.recording, s.unsaved.len(), open);
            drop(s);
            reset();
            (std::fs::read_to_string(path).unwrap(), recording)
        };
        let (whole, recording) = play("whole.jsonl", RECORDING_CAP);
        assert_eq!((whole.lines().count(), recording), (5, (true, 0, true)), "a start, three turns, the end");
        // room for the start and two turns, and one byte too few for the third
        let two: usize = whole.split_inclusive('\n').take(4).map(str::len).sum();
        let (cut, recording) = play("cut.jsonl", two - 1);
        assert_eq!(recording, (false, 0, false));
        let kinds: Vec<_> = cut
            .lines()
            .map(|l| serde_json::from_str::<serde_json::Value>(l).unwrap()["kind"].clone())
            .collect();
        assert_eq!(kinds, ["start", "turn", "turn"], "whole lines only");
    }

    #[test]
    fn a_slow_disk_does_not_hold_up_who_polls() {
        let _one = fresh();
        let folder = Folder::new("slow");
        let path = folder.0.join("a.jsonl");
        let mut e = game();
        record_to(&path, RECORDING_CAP).unwrap();
        e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap();
        // the disk is busy: whoever writes waits here
        let disk = recorder();
        let writer = std::thread::spawn(disarm);
        while status().running == 1 {
            std::thread::yield_now();
        }
        assert_eq!(told(1), [(EVENT_END, 1, 0, [RESULT_UNKNOWN, 0, 0])], "told while the disk is busy");
        assert_eq!(std::fs::read_to_string(&path).unwrap().lines().count(), 1);
        drop(disk);
        writer.join().unwrap();
        assert_eq!(std::fs::read_to_string(&path).unwrap().lines().count(), 2);
    }

    #[test]
    fn a_recording_never_lands_in_a_work_tree_or_over_a_file() {
        let _one = fresh();
        let folder = Folder::new("refuse");
        let repo = Path::new(env!("CARGO_MANIFEST_DIR"));
        assert!(record_to(&repo.join("never.jsonl"), RECORDING_CAP).unwrap_err().contains("work tree"));
        assert!(!repo.join("never.jsonl").exists());
        assert!(record_to(&folder.0.join("no/such/a.jsonl"), RECORDING_CAP).is_err());
        let there = folder.0.join("there.jsonl");
        std::fs::write(&there, "kept").unwrap();
        assert!(record_to(&there, RECORDING_CAP).is_err());
        assert_eq!(std::fs::read_to_string(&there).unwrap(), "kept");
        assert_eq!(status().armed, 0, "a refusal leaves the tap off");
    }

    #[test]
    fn end_kinds_are_the_protocols_results() {
        for (forced, kind, want) in [
            (0, 2, RESULT_VICTORY),
            (1, 2, RESULT_DEFEAT),
            (2, 0, RESULT_VICTORY),
            (3, 0, RESULT_ESCAPE),
            (4, 0, RESULT_VICTORY),
            (5, 0, RESULT_ESCAPE),
            (0, 6, RESULT_ABORTED),
            (0, 0, RESULT_ABORTED),
        ] {
            assert_eq!(result_of(forced, kind), want, "forced {forced} kind {kind}");
        }
    }

    /// The events after `after`, as (kind, battle, turn, a, b, c).
    pub(super) fn told(after: u64) -> Vec<(u32, u32, u32, [u32; 3])> {
        let mut out = vec![Event::default(); 64];
        let (n, lost) = events_into(after, &mut out);
        assert_eq!(lost, 0);
        out[..n].iter().map(|e| (e.kind, e.battle, e.turn, [e.a, e.b, e.c])).collect()
    }

    #[test]
    fn a_battle_is_told_from_start_to_end() {
        let _one = fresh();
        let mut e = game();
        e.mem().write_bytes(RECORDS, &records());
        CHR_TOP.set(&mut e.mem(), RECORDS);
        let animate = |e: &mut Exec| e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
        let play = |e: &mut Exec| {
            e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap();
            e.call_cdecl(REGIST_INPUT_CUE, &[3, 0, 1, 0]).unwrap();
            e.call_cdecl(SET_BTL_ACTIVE_CHR, &[3]).unwrap();
            // the window is open already: no second menu point
            e.call_cdecl(SET_BTL_ACTIVE_CHR, &[4]).unwrap();
            e.mem().write(WINDOW_OPEN, 0u32);
            animate(e);
        };
        // disarmed: nothing is told
        play(&mut e);
        e.call_cdecl(BATTLE_END_CALLBACK, &[1, 0, 0, 2]).unwrap();
        assert_eq!(told(0), []);
        assert!(arm(0));
        play(&mut e);
        let (seed, hash) = (start_into(None).unwrap().seed_digest, status().hash);
        let told_play = |battle| {
            vec![
                (EVENT_START, battle, 0, [0x0046_0006, 2, seed]),
                (EVENT_TURN, battle, 1, [3, hash, 0]),
                (EVENT_MENU, battle, 1, [3, 0, 0]),
            ]
        };
        assert_eq!(told(0), told_play(1), "a running battle has no end yet");
        // won; the free that follows ends it no second time
        END_FORCED.set(&mut e.mem(), 2);
        END_KIND.set(&mut e.mem(), 2);
        e.call_cdecl(BATTLE_END_CALLBACK, &[1, 0, 0, 2]).unwrap();
        STATUS.set(&mut e.mem(), 0);
        animate(&mut e);
        assert_eq!(told(3), [(EVENT_END, 1, 1, [RESULT_VICTORY, 2, 0])]);
        assert_eq!(status().running, 0);
        // the party fell
        END_FORCED.set(&mut e.mem(), 1);
        END_KIND.set(&mut e.mem(), 1);
        END_GAME_OVER.set(&mut e.mem(), 1);
        play(&mut e);
        e.call_cdecl(BATTLE_END_CALLBACK, &[1, 0, 0, 1]).unwrap();
        assert_eq!(told(7), [(EVENT_END, 2, 1, [RESULT_DEFEAT, 1, 1])]);
        // freed with no callback; and a battle started over a running one
        play(&mut e);
        STATUS.set(&mut e.mem(), 0);
        animate(&mut e);
        assert_eq!(told(11), [(EVENT_END, 3, 1, [RESULT_ABORTED, 0, 0])]);
        play(&mut e);
        play(&mut e);
        assert_eq!(told(15)[0], (EVENT_END, 4, 1, [RESULT_ABORTED, 0, 0]));
        assert_eq!(told(15)[1].0, EVENT_START);
        // disarmed in a battle: the tap does not know how it ends
        disarm();
        assert_eq!(told(19), [(EVENT_END, 5, 1, [RESULT_UNKNOWN, 0, 0])]);
    }

    /// The newest event's save hash.
    fn told_save() -> u32 {
        let mut out = vec![Event::default(); 64];
        let (n, _) = events_into(0, &mut out);
        assert_eq!(out[n - 1].kind, EVENT_END);
        out[n - 1].point
    }

    #[test]
    fn the_end_hash_covers_the_save_before_the_config_but_not_its_clock() {
        let mut block: Vec<u8> = (0..SAVE_BLOCK_LEN).map(|k| (k * 31 % 251) as u8).collect();
        // the desktop's rule, spelled out: [0, 0xbc) and [0xc0, 0x3d0c) in one go
        let want = fnv1a(FNV_OFFSET, &[&block[..0xbc], &block[0xc0..0x3d0c]].concat());
        assert_eq!(hash_save(&block), want);
        for (at, counts) in [(0, true), (0xbb, true), (0xbc, false), (0xbf, false), (0xc0, true), (0xd0, true),
            (0x3d0b, true), (0x3d0c, false), (0x3d48, false), (0x68bf, false)]
        {
            block[at] ^= 1;
            assert_eq!(hash_save(&block) != want, counts, "{at:#x}");
            block[at] ^= 1;
        }
    }

    #[test]
    fn an_end_tells_the_save_the_battle_left_and_a_game_over_none() {
        let _one = fresh();
        let mut e = game();
        assert!(arm(0));
        for k in 0..SAVE_BLOCK_LEN as u32 {
            e.mem().write(SAVE_BLOCK + k, (k * 7 % 253) as u8);
        }
        let end = |e: &mut Exec, how: u8, over: u8| {
            e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap();
            END_FORCED.set(&mut e.mem(), how);
            END_KIND.set(&mut e.mem(), how as i8);
            END_GAME_OVER.set(&mut e.mem(), over);
            e.call_cdecl(BATTLE_END_CALLBACK, &[1, 0, 0, how.into()]).unwrap();
            told_save()
        };
        let live = |e: &Exec| {
            let mut block = vec![0u8; SAVE_BLOCK_LEN];
            e.mem().read_bytes(SAVE_BLOCK, &mut block);
            assert_eq!(block[0xd0], 2, "the game's function wrote how it ended first");
            hash_save(&block)
        };
        let won = end(&mut e, 2, 0);
        assert_eq!(won, live(&e));
        // another game's clock is another one
        e.mem().write(SAVE_BLOCK + 0xbc, 0x1234_5678u32);
        assert_eq!(end(&mut e, 2, 0), won);
        // a battle the story wants lost has a save to go on with; a Game Over has not
        let lost = end(&mut e, 1, 0);
        assert!(lost != 0 && lost != won);
        assert_eq!(end(&mut e, 1, 1), 0);
        assert_eq!(end(&mut e, 6, 0), 0, "a soft reset is no end the others have");
    }

    /// 31 records: a pattern in slots 0, 1, 2 and 30, of which 1 holds no actor.
    fn records() -> Vec<u8> {
        let mut t = vec![0u8; RECORD * SLOTS as usize];
        for slot in [0, 1, 2, 30] {
            for k in 0..RECORD {
                t[slot * RECORD + k] = (slot * 7 + k * 13 + (k >> 8)) as u8;
            }
            t[slot * RECORD + LIVE] = u8::from(slot != 1);
        }
        t
    }

    /// The answers were worked out by a separate script (Python) from the written definition.
    #[test]
    fn the_state_hash_known_answers() {
        let tail = Tail { rand_fixed: 0xbeef, cues: 5, ai_stream: 0x1234_5678 };
        let mut t = records();
        for (rules, want) in [
            (0, 0x9164_d735),
            (RULE_PARITY_V1, 0x9164_d735),
            (RULE_HASH_NO_CUES, 0xee84_6112),
            (RULE_PARITY_V1 | RULE_PARITY_V2, 0x6556_bbb5),
            (RULE_PARITY_V1 | RULE_PARITY_V2 | RULE_HASH_NO_CUES, 0x31ac_ff62),
        ] {
            assert_eq!(state_hash(&t, rules, tail), want, "rules {rules:#x}");
        }
        assert_eq!(state_hash(&vec![0; t.len()], 0, tail), 0x8744_9a7f, "no actor: the tail alone");
        // every hashed byte counts, and no other byte of a record does
        let base = state_hash(&t, 0, tail);
        let counted: Vec<usize> = (0..RECORD)
            .filter(|&k| k != LIVE)
            .filter(|&k| {
                t[2 * RECORD + k] ^= 0xff;
                let differs = state_hash(&t, 0, tail) != base;
                t[2 * RECORD + k] ^= 0xff;
                differs
            })
            .collect();
        let want: Vec<usize> = HASHED.iter().flat_map(|&(at, len)| at..at + len).collect();
        assert_eq!(counted, want);
        assert_eq!(want.len(), 50);
    }

    /// The multiplayer project's published vectors, read where they are: `FFXU_MP_VECTORS` is the folder
    /// with `hash-no-cues-vectors.json` and `parity-v2-vectors.json`. Skipped without it.
    #[test]
    fn the_state_hash_agrees_with_the_published_vectors() {
        let Some(dir) = std::env::var_os("FFXU_MP_VECTORS") else {
            eprintln!("SKIP (no FFXU_MP_VECTORS): the published state hash vectors");
            return;
        };
        let hex = |s: &str| -> Vec<u8> {
            (0..s.len() / 2).map(|k| u8::from_str_radix(&s[2 * k..2 * k + 2], 16).unwrap()).collect()
        };
        let mut checked = 0;
        for (file, list) in [("hash-no-cues-vectors.json", "cases"), ("parity-v2-vectors.json", "battle_hash")] {
            let text = std::fs::read_to_string(std::path::Path::new(&dir).join(file)).unwrap();
            let doc: serde_json::Value = serde_json::from_str(&text).unwrap();
            for case in doc[list].as_array().unwrap() {
                let word = |k: &str| u32::from_str_radix(case[k].as_str().unwrap(), 16).unwrap();
                let v2 = case["v2"].as_bool().unwrap();
                let rules = case["rules"].as_u64().map_or(if v2 { 3 } else { 1 }, |r| r as u8);
                let mut t = vec![0u8; RECORD * SLOTS as usize];
                for slot in case["slots"].as_array().unwrap() {
                    let at = RECORD * usize::from_str_radix(slot["slot"].as_str().unwrap(), 16).unwrap();
                    t[at + LIVE] = 1;
                    let parts = slot["parts"].as_array().unwrap();
                    assert_eq!(parts.len(), HASHED.len());
                    for (&(off, len), part) in HASHED.iter().zip(parts) {
                        t[at + off..at + off + len].copy_from_slice(&hex(part.as_str().unwrap()));
                    }
                }
                let tail = Tail {
                    rand_fixed: word("rand_fixed") as u16,
                    cues: case["cues"].as_u64().unwrap() as u8,
                    ai_stream: word("ai_stream"),
                };
                assert_eq!(state_hash(&t, rules, tail), word("hash"), "{file}: {}", case["name"]);
                checked += 1;
            }
        }
        eprintln!("published state hash vectors: {checked} equal");
        assert!(checked >= 20);
    }

    #[test]
    fn accepted_cues_count_and_are_hashed_before_the_caller_goes_on() {
        let _one = fresh();
        let mut e = game();
        let t = records();
        e.mem().write_bytes(RECORDS, &t);
        CHR_TOP.set(&mut e.mem(), RECORDS);
        let cue = |e: &mut Exec, chr: u32| e.call_cdecl(REGIST_INPUT_CUE, &[chr, 0, 1, 0]).unwrap();
        // disarmed, and armed before a battle the tap saw start: the game's answer, nothing counted
        assert_eq!(cue(&mut e, 3), u32::MAX);
        assert!(arm(u32::from(RULE_HASH_NO_CUES)));
        assert_eq!(cue(&mut e, 3), u32::MAX);
        assert_eq!((status().turn, status().running), (0, 0));
        e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap();
        e.mem().write(RAND_FIXED, 0xbeefu16);
        assert_eq!((status().battle, status().running, status().turn), (1, 1, 0));
        assert_eq!(cue(&mut e, 3), u32::MAX);
        let one = status();
        assert_eq!((one.turn, one.actor, one.hash), (1, 3, 0xee84_6112), "the first accepted cue is turn 1");
        // a full cue: refused by the game, no turn
        assert_eq!(cue(&mut e, FULL), 0);
        assert_eq!(status(), one);
        // the hash sees what the game's function itself wrote
        assert_eq!(cue(&mut e, WRITES), u32::MAX);
        let mut after = t;
        after[0xdc8] ^= 0xff;
        let tail = Tail { rand_fixed: 0xbeef, cues: 0, ai_stream: 0 };
        assert_eq!((status().turn, status().hash), (2, state_hash(&after, RULE_HASH_NO_CUES, tail)));
        // the rules are the battle's own: arming anew mid-battle changes the next battle's
        assert!(arm(0));
        cue(&mut e, 3);
        assert_eq!((status().turn, status().hash), (3, state_hash(&after, RULE_HASH_NO_CUES, tail)));
        // disarmed mid-battle, the battle is not taken up again
        disarm();
        assert!(arm(0));
        cue(&mut e, 3);
        assert_eq!((status().turn, status().running), (3, 0));
    }

    /// The game's function: a window opens only when none is.
    fn game_set_btl_active_chr(e: &mut Exec, args: &Args) -> Ret {
        let mut mem = e.mem();
        if mem.read::<u32>(WINDOW_OPEN) == 0 {
            mem.write(WINDOW_OPEN, 1u32 << (args.arg(Conv::Cdecl, 0) & 0x1f));
        }
        Ret::eax(1)
    }

    /// The test game's cue: full for `FULL`, and for `WRITES` it changes a hashed byte.
    const FULL: u32 = 9;
    const WRITES: u32 = 10;
    fn game_regist_input_cue(e: &mut Exec, args: &Args) -> Ret {
        match args.arg(Conv::Cdecl, 0) {
            FULL => return Ret::eax(0),
            WRITES => {
                let at = CHR_TOP.get(&e.mem()) + 0xdc8;
                let b: u8 = e.mem().read(at);
                e.mem().write(at, b ^ 0xff);
            }
            _ => {}
        }
        Ret::eax(u32::MAX)
    }

    /// A spare mapped place in the image for the scene's records.
    pub(super) const FIELDS: u32 = 0x0200_0000;
    const GROUP: u32 = 0x0200_0100;
    /// And one for the actor records.
    const RECORDS: u32 = 0x0201_0000;

    /// What the game's function does to what the tap reads: it draws, writes the save and brings the
    /// battle up. A formation without a file (`slot` 9) starts nothing, as the game's returns early.
    fn game_battle_exe(e: &mut Exec, args: &Args) -> Ret {
        let mut mem = e.mem();
        for k in 0..BRND_WORDS as u32 {
            mem.write(BRND + 4 * k, 0xdead_0000u32 + k);
        }
        mem.write(RND, 0xdead_beefu32);
        mem.write(RAND_FIXED, 0xdeadu16);
        mem.write(SAVE_BLOCK + 0x3d48, 0xffff_ffffu32);
        match args.arg(Conv::Cdecl, 3) {
            9 => return Ret::eax(0),
            // the C# thread, while the game's function runs
            8 => disarm(),
            7 => {
                disarm();
                assert!(arm(0));
            }
            6 => assert!(arm(0)),
            _ => {}
        }
        mem.write(FIELDS, 0x46i16);
        mem.write(GROUP, 6u8);
        FIELD_INDEX.set(&mut mem, 0);
        FIELD_RECORDS.set(&mut mem, FIELDS);
        SCENE_GROUP.set(&mut mem, GROUP);
        mem.write(FIRST_ATTACK_SET, 2i8);
        STATUS.set(&mut mem, 4);
        Ret::eax(0x1234)
    }

    pub(super) fn game() -> Exec {
        let mut table = Table::new();
        table.register(
            BATTLE_EXE,
            Entry { name: "test_battle_exe", conv: Conv::Cdecl, words: 4, port: Port::Exec(game_battle_exe) },
        );
        table.register(
            REGIST_INPUT_CUE,
            Entry { name: "test_regist_input_cue", conv: Conv::Cdecl, words: 4, port: Port::Exec(game_regist_input_cue) },
        );
        for (at, name, port) in [
            (SET_BTL_ACTIVE_CHR, "test_set_btl_active_chr", game_set_btl_active_chr as fn(&mut Exec, &Args) -> Ret),
            (BATTLE_END_CALLBACK, "test_battle_end_callback", |e, args| {
                e.mem().write(SAVE_BLOCK + 0xd0, args.arg(Conv::Cdecl, 3) as u8);
                Ret::eax(1)
            }),
            (crate::hidden::ANIMATE, "test_animate", |_, _| Ret::eax(0)),
        ] {
            table.register(at, Entry { name, conv: Conv::Cdecl, words: 4, port: Port::Exec(port) });
        }
        drive::tests::register_game(&mut table);
        commands::tests::register_game(&mut table);
        ai_stream::tests::register_game(&mut table);
        duel::tests::register_game(&mut table);
        register(&mut table);
        let e = crate::test_support::test_exec(table);
        let mut mem = e.mem();
        for k in 0..BRND_WORDS as u32 {
            mem.write(BRND + 4 * k, 1000 + k);
        }
        mem.write(RND, 0x1111_1111u32);
        mem.write(RND2, 0x2222_2222u32);
        mem.write(RAND_FIXED, 0xbeefu16);
        mem.write(ENCOUNT_TYPE, 1u8);
        mem.write(ENCOUNT_TYPE + 1, 3u8);
        for k in 0..SAVE_BLOCK_LEN as u32 {
            mem.write(SAVE_BLOCK + k, (k * 31 % 251) as u8);
        }
        e
    }

    #[test]
    fn the_start_is_what_the_game_held_before_it_drew() {
        let _one = fresh();
        let mut e = game();
        assert!(arm(0x80));
        assert_eq!(e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap(), 0x1234, "the game's own answer");
        let mut block = vec![0u8; SAVE_BLOCK_LEN];
        let s = start_into(Some(&mut block)).expect("a start");
        assert!((0..BRND_WORDS).all(|k| s.brnd[k] == 1000 + k as u32), "before the draws: {:x?}", s.brnd);
        assert_eq!((s.rnd, s.rnd2, s.rand_fixed), (0x1111_1111, 0x2222_2222, 0xbeef));
        assert!((0..SAVE_BLOCK_LEN).all(|k| block[k] == (k * 31 % 251) as u8), "before the save was written");
        // the label and the first strike as the game left them after it
        assert_eq!((s.scene, s.first_strike), (0x0046_0006, 2));
        assert_eq!((s.encounter_a, s.encounter_b, s.rules, s.battle), (1, 3, 0x80, 1));
        let seed = s.seed_bytes();
        assert_eq!(seed.len(), 282, "the protocol's SeedBlock");
        assert_eq!(seed[..4], 1000u32.to_le_bytes());
        assert_eq!(seed[272..], [0x11, 0x11, 0x11, 0x11, 0x22, 0x22, 0x22, 0x22, 0xef, 0xbe]);
        assert_eq!(s.seed_digest, fnv1a(FNV_OFFSET, &seed));
        assert_eq!(s.block_digest, fnv1a(FNV_OFFSET, &block));
    }

    #[test]
    fn nothing_is_kept_disarmed_or_when_no_battle_starts() {
        let _one = fresh();
        let mut e = game();
        // disarmed: the game's function, and nothing else
        assert_eq!(e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap(), 0x1234);
        assert_eq!(start_into(None), None);
        assert!(arm(0));
        // the boot's read (mode -1) is no battle
        STATUS.set(&mut e.mem(), 0);
        e.call_cdecl(BATTLE_EXE, &[u32::MAX, 0, 0, 1]).unwrap();
        assert_eq!(start_into(None), None);
        // a formation without a file
        STATUS.set(&mut e.mem(), 0);
        assert_eq!(e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 9]).unwrap(), 0);
        assert_eq!(start_into(None), None);
    }

    /// Where another thread can come between in [`on_battle_exe`], before the game's own function.
    #[derive(Debug, Clone, Copy, PartialEq, Eq)]
    pub(super) enum Moment {
        /// The tap was found armed.
        Checked,
        /// The seed and the save block are copied.
        Copied,
        /// Lane B611: a battle of this game's own was tapped, and is not held yet.
        Tapped,
    }
    type Act = (Moment, fn());
    static MEANWHILE: Mutex<Option<Act>> = Mutex::new(None);

    pub(super) fn do_at(at: Moment, act: fn()) {
        *MEANWHILE.lock().unwrap() = Some((at, act));
    }

    /// What the test has another thread do at `at`, once.
    pub(super) fn meanwhile(at: Moment) {
        let due = MEANWHILE.lock().unwrap().take_if(|m| m.0 == at);
        if let Some((_, act)) = due {
            std::thread::spawn(act).join().unwrap();
        }
    }

    #[test]
    fn a_disarm_before_the_games_own_start_leaves_that_battle_alone() {
        let _one = fresh();
        let mut e = game();
        for at in [Moment::Checked, Moment::Copied] {
            assert!(arm(0));
            let seen = told(0).len();
            *MEANWHILE.lock().unwrap() = Some((at, disarm as fn()));
            assert_eq!(e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap(), 0x1234);
            assert!(MEANWHILE.lock().unwrap().is_none(), "{at:?}: never came to it");
            assert_eq!((status().armed, status().running, told(0).len()), (0, 0, seen), "{at:?}: disarmed, and tapped");
            // armed again in that battle: it is not taken up in the middle
            assert!(arm(0));
            e.call_cdecl(REGIST_INPUT_CUE, &[3, 0, 1, 0]).unwrap();
            assert_eq!((status().turn, told(0).len()), (0, seen), "{at:?}: taken up in the middle");
        }
        // the next one is tapped whole
        e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap();
        assert_eq!(status().running, 1);
    }

    #[test]
    fn a_battle_the_tap_was_disarmed_in_while_it_started_is_not_tapped() {
        let _one = fresh();
        let mut e = game();
        e.mem().write_bytes(RECORDS, &records());
        CHR_TOP.set(&mut e.mem(), RECORDS);
        // inside MsBattleExe: 8 disarmed, 7 disarmed and armed again, 6 armed again
        for slot in [8, 7, 6] {
            assert!(arm(0));
            assert_eq!(e.call_cdecl(BATTLE_EXE, &[0, 0, 0, slot]).unwrap(), 0x1234);
            assert_eq!(status().running, 0, "slot {slot}");
            assert!(arm(0));
            e.call_cdecl(REGIST_INPUT_CUE, &[3, 0, 1, 0]).unwrap();
            assert_eq!((told(0), status().turn), (vec![], 0), "slot {slot}: not taken up in the middle");
        }
        // the next battle is tapped whole
        e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap();
        assert_eq!((status().running, told(0).len()), (1, 1));
        // a battle tapped before it is closed once, by the disarm
        e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 8]).unwrap();
        assert_eq!(told(1), [(EVENT_END, 1, 0, [RESULT_UNKNOWN, 0, 0])]);
        // or as aborted, where only an arm fell into the start of the battle over it
        assert!(arm(0));
        e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap();
        e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 6]).unwrap();
        assert_eq!(told(3), [(EVENT_END, 2, 0, [RESULT_ABORTED, 0, 0])]);
        assert_eq!(status().running, 0);
    }

    #[test]
    fn a_battle_left_for_a_load_is_aborted_and_a_flee_is_not() {
        use crate::battle::{FORCE_END_STILL_UPDATES, force_end_battle, leave_battle};
        let _one = fresh();
        let mut e = game();
        assert!(arm(0));
        let start = |e: &mut Exec| {
            END_FORCED.set(&mut e.mem(), 0);
            END_KIND.set(&mut e.mem(), 0);
            e.mem().write(COMMAND_CUES, 0u8);
            e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap();
            STATUS.set(&mut e.mem(), 1);
        };
        let leave = |e: &mut Exec| leaving(&mut e.mem(), 0, leave_battle).unwrap();
        let end = |e: &mut Exec| {
            e.call_cdecl(BATTLE_END_CALLBACK, &[1, 0, 0, 0]).unwrap();
            let last = *told(0).last().unwrap();
            assert_eq!(last.0, EVENT_END);
            last.3
        };
        start(&mut e);
        assert!(leave(&mut e).contains("END_FORCED=3"));
        // asked again while it ends, as the frontend does
        assert!(leave(&mut e).contains("already ending"));
        assert_eq!(end(&mut e), [RESULT_ABORTED, 3, 0], "left for a load, the game's own kind kept");
        // the next battle is fled for real, and a load asked for meanwhile does not change that
        start(&mut e);
        END_FORCED.set(&mut e.mem(), 3);
        STATUS.set(&mut e.mem(), 2);
        assert!(leave(&mut e).contains("already ending"));
        assert_eq!(end(&mut e), [RESULT_ESCAPE, 3, 0]);
        // a leave taken back (a command was still queued), then a real flee
        start(&mut e);
        leave(&mut e);
        e.mem().write(COMMAND_CUES, 1u8);
        assert!(leave(&mut e).contains("resuming"));
        END_FORCED.set(&mut e.mem(), 3);
        assert_eq!(end(&mut e), [RESULT_ESCAPE, 3, 0]);
        // a busy battle ended at once
        start(&mut e);
        leaving(&mut e.mem(), 0, |m| force_end_battle(m, FORCE_END_STILL_UPDATES)).unwrap();
        assert_eq!(end(&mut e), [RESULT_ABORTED, 5, 0]);
        // refused: the battle goes on
        start(&mut e);
        assert!(leaving(&mut e.mem(), 0, |m| force_end_battle(m, 0)).is_err());
        END_FORCED.set(&mut e.mem(), 2);
        assert_eq!(end(&mut e), [RESULT_VICTORY, 2, 0]);
    }

    #[test]
    fn rules_the_tap_cannot_hash_are_refused() {
        let _one = fresh();
        assert!(!arm(0x02) && !arm(0x20) && !arm(0x100));
        assert!((status().armed == 0), "a refusal leaves the tap as it was");
        assert!(arm(0x81) && (status().armed == 1));
        assert!(!arm(0x82));
        assert!((status().armed == 1) && lock().rules == 0x81);
        disarm();
        assert!((status().armed == 0));
    }

    #[test]
    fn fnv_known_answers() {
        assert_eq!(fnv1a(FNV_OFFSET, b""), 0x811c_9dc5);
        assert_eq!(fnv1a(FNV_OFFSET, b"a"), 0xe40c_292c);
        assert_eq!(fnv1a(FNV_OFFSET, b"foobar"), 0xbf9c_f968);
    }
}
