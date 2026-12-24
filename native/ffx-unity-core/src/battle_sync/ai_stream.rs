// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B612, mp-ai-stream).

//! The monsters' private random stream (the protocol's ParityV2, `docs/multiplayer-battle-tap.md`).
//!
//! Monster scripts and the game's cosmetic draws share one random word, `brnd`'s generator 2. Two games that draw a
//! different number of cosmetic values then choose different monster moves. Under ParityV2 a monster's choices come
//! from a word of the battle's own, stepped as the game steps generator 2.

use ffx_battle::actor::MONSTERS;
use ffx_battle::rng;

use super::{RULE_PARITY_V1, RULE_PARITY_V2};

/// `brnd`'s generator 2: its multiplier and its XOR word (the game keeps them at `0x00c42210` and `0x00c4231c`).
const MULTIPLIER: u32 = 0x0ebb_6bd7;
const XOR: u16 = 0x2ba9;

/// The script manager that runs the monsters' files.
const MONSTER_FILES: u8 = 3;

/// The private stream: one word.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(super) struct Stream {
    state: u32,
}

impl Stream {
    pub(super) const fn new(seed: u32) -> Self {
        Self { state: seed }
    }

    pub(super) const fn state(self) -> u32 {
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

    /// Whether a worker draws from here, by its byte `+0xae` (`block << 4 | script manager`) and its index
    /// (`+0x2e`). Only the worker that takes a monster's turn does. The others of its file (idle motions) and those
    /// of the battle, the camera and the field follow the picture, and keep the game's word.
    fn draws(&self, ae: u8, index: u16) -> bool {
        let (block, manager) = (usize::from(ae >> 4), ae & 0xf);
        manager == MONSTER_FILES && self.workers.get(block).copied().flatten() == Some(u32::from(index))
    }
}

#[cfg(test)]
#[path = "ai_stream_tests.rs"]
mod tests;
