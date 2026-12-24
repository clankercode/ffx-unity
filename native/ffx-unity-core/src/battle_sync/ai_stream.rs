// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B612, mp-ai-stream).

//! The monsters' private random stream (the protocol's ParityV2, `docs/multiplayer-battle-tap.md`).
//!
//! Monster scripts and the game's cosmetic draws share one random word, `brnd`'s generator 2. Two games that draw a
//! different number of cosmetic values then choose different monster moves. Under ParityV2 a monster's choices come
//! from a word of the battle's own, stepped as the game steps generator 2.

use std::sync::atomic::Ordering;

use ffx_battle::actor::bridge::ms_get_chr;
use ffx_battle::actor::{FIRST_MONSTER, MONSTERS};
use ffx_battle::atel::bridge::atel_get_handler;
use ffx_battle::rng;
use ffx_bridge::Mem;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};
use ffx_script::vm::bridge::atel_pop_stack_integer;

use super::drive::{ACTIVE, drive};
use super::{RULE_PARITY_V1, RULE_PARITY_V2};
use crate::battle_routes::{NATIVE_RANDOM, NATIVE_RANDOM16};

/// `brnd`'s generator 2: its multiplier and its XOR word (the game keeps them at `0x00c42210` and `0x00c4231c`).
const MULTIPLIER: u32 = 0x0ebb_6bd7;
const XOR: u16 = 0x2ba9;

/// The script manager that runs the monsters' files.
const MONSTER_FILES: u8 = 3;
/// The signal that a monster's turn is.
const TAKES_TURN: i32 = 0x3d;

/// An actor's monster file (for the party: a weapon's data), its file's workers; a script worker's block and manager,
/// and its index.
const ACTOR_FILE: u32 = 0x48;
const ACTOR_WORKERS: u32 = 0xdf6;
const WORKER_BLOCK: u32 = 0xae;
const WORKER_INDEX: u32 = 0x2e;

/// The private stream: one word.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(super) struct Stream {
    state: u32,
}

impl Stream {
    pub(super) const fn new(seed: u32) -> Self {
        Self { state: seed }
    }

    const fn state(self) -> u32 {
        self.state
    }

    /// What `brnd(2)` does, on this word: the low 16 bits of the draw, all that a script gets to see.
    fn draw(&mut self) -> u32 {
        self.state = rng::step_indexed(self.state, MULTIPLIER, XOR);
        rng::output(self.state) & 0xffff
    }

    /// What `Native_Random16` answers.
    fn random16(&mut self) -> u32 {
        self.draw()
    }

    /// What `Native_Random(n)` answers: `0..n`, with `n` at least 1.
    fn random(&mut self, n: u32) -> u32 {
        let n = n.cast_signed().max(1).cast_unsigned();
        self.draw().wrapping_mul(n) >> 16
    }
}

/// What the rule reads of a battle actor.
#[derive(Debug, Clone, Copy, Default)]
struct Actor {
    /// It has a monster file. The files' scripts are the blocks 0, 1, ... in the order of their actors.
    file: bool,
    /// The worker that handles signal 0x3D (the monster's turn), counted within that file.
    action: Option<u8>,
    /// How many workers the file has. The game counts them for an actor without a file too.
    workers: i8,
}

/// The battle's actors up to its last monster, as they stand.
fn live_actors(mem: &mut impl Mem) -> Vec<Actor> {
    let one = |slot| {
        let a = ms_get_chr(mem, slot);
        // the game makes blocks of the monsters' files alone; the party has its weapons' data there
        let file = slot >= FIRST_MONSTER && mem.read::<u32>(a.wrapping_add(ACTOR_FILE)) != 0;
        let workers = mem.read(a.wrapping_add(ACTOR_WORKERS));
        let handler = if file { atel_get_handler(mem, u32::from(MONSTER_FILES), slot, TAKES_TURN).0 } else { 0 };
        Actor { file, action: (handler != 0).then(|| mem.read(handler)), workers }
    };
    (0..FIRST_MONSTER + MONSTERS).map(one).collect()
}

/// Each block's worker for signal 0x3D, counted through all the blocks.
fn action_workers(actors: &[Actor]) -> [Option<u32>; MONSTERS as usize] {
    let mut out = [None; MONSTERS as usize];
    let mut blocks = out.iter_mut();
    let mut before = 0i32;
    for a in actors {
        if a.file && let Some(worker) = blocks.next() {
            *worker = a.action.and_then(|n| u32::try_from(before + i32::from(n)).ok());
        }
        before += i32::from(a.workers);
    }
    out
}

/// Whether `rules` ask for the stream without the restore it begins with. The protocol never does.
pub(super) fn lacks_v1(rules: u32) -> bool {
    rules & u32::from(RULE_PARITY_V2) != 0 && rules & u32::from(RULE_PARITY_V1) == 0
}

/// A shared battle's stream, from the restore of the Start's seed to the battle's end.
#[derive(Debug, Clone, Copy)]
pub(super) struct AiStream {
    stream: Stream,
    /// Found once: a monster that falls takes its file with it.
    workers: [Option<u32>; MONSTERS as usize],
}

impl AiStream {
    /// `None` unless `rules` has both parity rules: ParityV2 never comes without the restore of ParityV1.
    fn new(rules: u32, seed: u32, actors: &[Actor]) -> Option<Self> {
        const BOTH: u32 = (RULE_PARITY_V1 | RULE_PARITY_V2) as u32;
        (rules & BOTH == BOTH).then(|| Self { stream: Stream::new(seed), workers: action_workers(actors) })
    }

    /// The stream of the battle that begins now, from its Start's `brnd[2]`.
    pub(super) fn begin(mem: &mut impl Mem, rules: u32, seed: u32) -> Option<Self> {
        Self::new(rules, seed, &live_actors(mem))
    }

    /// Whether a worker draws from here, by its byte `+0xae` (`block << 4 | script manager`) and its index
    /// (`+0x2e`). Only the worker that takes a monster's turn does. The others of its file (idle motions) and those
    /// of the battle, the camera and the field follow the picture, and keep the game's word.
    fn draws(&self, ae: u8, index: u16) -> bool {
        let (block, manager) = (usize::from(ae >> 4), ae & 0xf);
        manager == MONSTER_FILES && self.workers.get(block).copied().flatten() == Some(u32::from(index))
    }
}

/// The stream's word, for the state hash: `None` while the battle has no stream.
pub(super) fn word() -> Option<u32> {
    if !ACTIVE.load(Ordering::Acquire) {
        return None;
    }
    drive().battle.as_ref()?.ai.map(|ai| ai.stream.state())
}

/// The rule that a battle starting now cannot keep, whatever the tap was armed with: without a hold at the load
/// barrier there is no restore, so no stream. The tap leaves it out of the battle's Start.
pub(super) fn rule_without_stream() -> u8 {
    let d = drive();
    if d.battle.is_some() || d.hold { 0 } else { RULE_PARITY_V2 }
}

/// Registered with the drive's hooks.
pub(super) fn register(table: &mut Table) {
    assert!(table.chain(NATIVE_RANDOM, Link::Rust(on_random)));
    assert!(table.chain(NATIVE_RANDOM16, Link::Rust(on_random16)));
}

/// `draw`'s answer from the stream of the battle that runs, if the worker that asks is one that draws there.
fn private(e: &Exec, args: &Args, draw: impl FnOnce(&mut Stream) -> u32) -> Option<u32> {
    if !ACTIVE.load(Ordering::Acquire) || !e.is_main() {
        return None;
    }
    let mem = e.mem();
    let worker = args.arg(Conv::Cdecl, 0);
    let (ae, index) = (mem.read(worker.wrapping_add(WORKER_BLOCK)), mem.read(worker.wrapping_add(WORKER_INDEX)));
    let mut d = drive();
    let ai = d.battle.as_mut()?.ai.as_mut().filter(|ai| ai.draws(ae, index))?;
    Some(draw(&mut ai.stream))
}

fn on_random(e: &mut Exec, args: &Args, next: Next) -> Ret {
    // the answer is given here, so its argument comes off the script's stack here, as the game's function does it
    let ours = private(e, args, |s| s.random(atel_pop_stack_integer(&mut e.mem(), args.arg(Conv::Cdecl, 2))));
    ours.map_or_else(|| next.call(e, args), Ret::eax)
}

fn on_random16(e: &mut Exec, args: &Args, next: Next) -> Ret {
    private(e, args, Stream::random16).map_or_else(|| next.call(e, args), Ret::eax)
}

#[cfg(test)]
#[path = "ai_stream_tests.rs"]
pub(super) mod tests;
