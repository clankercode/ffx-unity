// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B612, mp-ai-stream).

//! The monsters' private random stream (the protocol's ParityV2, `docs/multiplayer-battle-tap.md`).
//!
//! Monster scripts and the game's cosmetic draws share one random word, `brnd`'s generator 2. Two games that draw a
//! different number of cosmetic values then choose different monster moves. Under ParityV2 a monster's choices come
//! from a word of the battle's own, stepped as the game steps generator 2.

use ffx_battle::rng;

/// `brnd`'s generator 2: its multiplier and its XOR word (the game keeps them at `0x00c42210` and `0x00c4231c`).
const MULTIPLIER: u32 = 0x0ebb_6bd7;
const XOR: u16 = 0x2ba9;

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

#[cfg(test)]
#[path = "ai_stream_tests.rs"]
mod tests;
