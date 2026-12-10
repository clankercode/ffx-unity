// SPDX-License-Identifier: MIT OR Apache-2.0

//! Review of lane B195 (`cutscene-smooth`): a live exactness check for the two native fast paths
//! (`skeleton_bounds`, `calc_element`) against the game's own (ported) functions.
//!
//! With `FFXU_FAST_VERIFY=1` (the player's `--fast-paths-verify`) each hooked call that the fast
//! path takes is run twice on the same input: the fast path first, its bytes kept; every span it
//! could write is put back as it was; then the game's function (`next`) runs and its bytes are
//! compared with the fast path's, byte for byte. The game's result is what stays, so a verify run
//! plays as the game does. Mismatches are logged (`ffxu fast-verify: ...`, the first few in full)
//! and counted; a summary line comes every 4096 checked calls. Off by default: no cost unless asked.

use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};

use ffx_host::arena::Arena;

static ENABLED: AtomicBool = AtomicBool::new(false);
static PLANT: AtomicBool = AtomicBool::new(false);

/// Whether verify mode is on, from `FFXU_FAST_VERIFY` (`1` turns it on; `plant` too, see
/// [`plant_for`]).
#[must_use]
pub fn enabled_for(env: Option<&std::ffi::OsStr>) -> bool {
    env.is_some_and(|v| v == "1" || v == "plant")
}

/// Whether verify mode also plants the rare branches (B205, `FFXU_FAST_VERIFY=plant`): the fast
/// paths' verify forces branches no developer save reaches onto live characters, compares, then
/// puts the input back and runs the game's call as it was (`calc_element::plant`). A test mode.
#[must_use]
pub fn plant_for(env: Option<&std::ffi::OsStr>) -> bool {
    env.is_some_and(|v| v == "plant")
}

/// Reads `FFXU_FAST_VERIFY` (called when the fast paths are registered, before boot).
pub fn configure() {
    let env = std::env::var_os("FFXU_FAST_VERIFY");
    ENABLED.store(enabled_for(env.as_deref()), Ordering::Relaxed);
    PLANT.store(plant_for(env.as_deref()), Ordering::Relaxed);
}

#[inline]
pub fn enabled() -> bool {
    ENABLED.load(Ordering::Relaxed)
}

#[inline]
pub fn plant() -> bool {
    PLANT.load(Ordering::Relaxed)
}

/// Branch counters per fast path.
pub const BRANCHES: usize = 16;

/// Counters for one fast path in verify mode.
pub struct Stats {
    pub name: &'static str,
    pub checked: AtomicU64,
    pub mismatches: AtomicU64,
    /// Bytes compared so far (all spans of all checked calls).
    pub bytes: AtomicU64,
    /// Per-branch counts the fast path's inputs took (named by `branch_names`).
    pub branches: [AtomicU64; BRANCHES],
    pub branch_names: [&'static str; BRANCHES],
    /// Calls the fast path refused (the game's function ran alone).
    pub fallbacks: AtomicU64,
}

impl Stats {
    pub const fn new(name: &'static str, branch_names: [&'static str; BRANCHES]) -> Self {
        Self {
            name,
            checked: AtomicU64::new(0),
            mismatches: AtomicU64::new(0),
            bytes: AtomicU64::new(0),
            branches: [const { AtomicU64::new(0) }; BRANCHES],
            branch_names,
            fallbacks: AtomicU64::new(0),
        }
    }

    pub fn branch(&self, k: usize, n: u64) {
        if n != 0 {
            self.branches[k].fetch_add(n, Ordering::Relaxed);
        }
    }

    /// `name checked N mismatches M bytes B branch=count ...`.
    pub fn line(&self) -> String {
        let mut s = format!(
            "{} checked {} mismatches {} bytes {} fallbacks {}",
            self.name,
            self.checked.load(Ordering::Relaxed),
            self.mismatches.load(Ordering::Relaxed),
            self.bytes.load(Ordering::Relaxed),
            self.fallbacks.load(Ordering::Relaxed)
        );
        for (name, n) in self.branch_names.iter().zip(&self.branches) {
            if !name.is_empty() {
                s.push_str(&format!(" {name} {}", n.load(Ordering::Relaxed)));
            }
        }
        s
    }

    /// Records one checked call; logs a mismatch in full for the first eight, and a summary line
    /// every 4096 calls. Returns whether the bytes matched.
    pub fn record(&self, what: &str, diff: Option<Diff>, bytes: usize) -> bool {
        let n = self.checked.fetch_add(1, Ordering::Relaxed) + 1;
        self.bytes.fetch_add(bytes as u64, Ordering::Relaxed);
        let ok = diff.is_none();
        if let Some(d) = diff {
            let m = self.mismatches.fetch_add(1, Ordering::Relaxed) + 1;
            if m <= 8 {
                eprintln!(
                    "ffxu fast-verify: {} MISMATCH #{m} on {what}: {} byte(s) differ, first at {:#010x} \
                     (span {:#010x}+{:#x}): fast {:02x?} game {:02x?}",
                    self.name, d.count, d.addr, d.span, d.offset, d.fast, d.game
                );
            }
        }
        if n.is_power_of_two() || n.is_multiple_of(4096) {
            eprintln!("ffxu fast-verify: {}", self.line());
        }
        ok
    }
}

/// The first differing byte of two runs, with the 4-byte-aligned word around it from each side.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Diff {
    pub addr: u32,
    pub span: u32,
    pub offset: u32,
    pub count: usize,
    pub fast: [u8; 4],
    pub game: [u8; 4],
}

/// Spans of arena memory saved before a fast-path run, to be put back before the game's run.
#[derive(Default)]
pub struct Spans {
    spans: Vec<(u32, usize)>,
    before: Vec<u8>,
}

impl Spans {
    /// Adds `addr..addr+len` when all of it is mapped (an unmapped span can't be written by either
    /// run without a bad-access log, which the two runs then share).
    pub fn add(&mut self, arena: &Arena, addr: u32, len: usize) {
        if len != 0 && addr != 0 && arena.is_mapped(addr, len) {
            self.spans.push((addr, len));
        }
    }

    /// Saves every span's bytes as they are now.
    pub fn save(&mut self, arena: &Arena) {
        self.before.clear();
        let mut out = std::mem::take(&mut self.before);
        self.read(arena, &mut out);
        self.before = out;
    }

    /// The spans' bytes now, end to end.
    pub fn read(&self, arena: &Arena, out: &mut Vec<u8>) {
        out.clear();
        for &(addr, len) in &self.spans {
            let at = out.len();
            out.resize(at + len, 0);
            arena.read_bytes(addr, &mut out[at..]);
        }
    }

    /// Puts back the bytes `save` kept.
    pub fn restore(&self, arena: &Arena) {
        let mut at = 0;
        for &(addr, len) in &self.spans {
            arena.write_bytes(addr, &self.before[at..at + len]);
            at += len;
        }
    }

    #[must_use]
    pub fn len(&self) -> usize {
        self.spans.iter().map(|s| s.1).sum()
    }

    /// The first difference between two `read`s of these spans, if any.
    #[must_use]
    pub fn diff(&self, fast: &[u8], game: &[u8]) -> Option<Diff> {
        let count = fast.iter().zip(game).filter(|(a, b)| a != b).count();
        if count == 0 && fast.len() == game.len() {
            return None;
        }
        let first = fast.iter().zip(game).position(|(a, b)| a != b).unwrap_or(0);
        let mut at = 0usize;
        for &(addr, len) in &self.spans {
            if first < at + len {
                let off = first - at;
                let word = first - (off % 4);
                let take = |b: &[u8]| {
                    let mut w = [0u8; 4];
                    for (k, slot) in w.iter_mut().enumerate() {
                        if let Some(&v) = b.get(word + k) {
                            *slot = v;
                        }
                    }
                    w
                };
                #[allow(clippy::cast_possible_truncation)] // spans are arena ranges (< 4 GB)
                return Some(Diff {
                    addr: addr.wrapping_add(off as u32),
                    span: addr,
                    offset: off as u32,
                    count,
                    fast: take(fast),
                    game: take(game),
                });
            }
            at += len;
        }
        Some(Diff { addr: 0, span: 0, offset: 0, count, fast: [0; 4], game: [0; 4] })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn verify_is_off_unless_asked_for() {
        assert!(!enabled_for(None));
        assert!(!enabled_for(Some(std::ffi::OsStr::new("0"))));
        assert!(enabled_for(Some(std::ffi::OsStr::new("1"))));
        assert!(enabled_for(Some(std::ffi::OsStr::new("plant"))));
        assert!(!plant_for(Some(std::ffi::OsStr::new("1"))));
        assert!(plant_for(Some(std::ffi::OsStr::new("plant"))));
        assert!(!plant_for(None));
    }

    /// The check catches a planted one-bit difference in the game's run, names its address, and puts
    /// the memory back between runs.
    #[test]
    fn a_planted_difference_is_caught_and_spans_restore() {
        let arena = Arena::new().unwrap();
        let base = 0x2000_0000u32;
        arena.map(base, 0x1000, "fast_verify_test").unwrap();
        arena.write_bytes(base + 0x100, &[1, 2, 3, 4, 5, 6, 7, 8]);
        arena.write_bytes(base + 0x200, &[9; 16]);
        let mut spans = Spans::default();
        spans.add(&arena, base + 0x100, 8);
        spans.add(&arena, base + 0x200, 16);
        spans.add(&arena, 0x7000_0000, 16); // unmapped: left out
        assert_eq!(spans.len(), 24);
        spans.save(&arena);

        // the "fast" run
        arena.write_bytes(base + 0x204, &[0xaa, 0xbb, 0xcc, 0xdd]);
        let mut fast = Vec::new();
        spans.read(&arena, &mut fast);
        spans.restore(&arena);
        let mut back = Vec::new();
        spans.read(&arena, &mut back);
        assert_eq!(back[..8], [1, 2, 3, 4, 5, 6, 7, 8]);
        assert_eq!(back[8..], [9; 16]);

        // the "game" run writes the same: no difference
        arena.write_bytes(base + 0x204, &[0xaa, 0xbb, 0xcc, 0xdd]);
        let mut game = Vec::new();
        spans.read(&arena, &mut game);
        assert_eq!(spans.diff(&fast, &game), None);

        // one bit off in the last byte of the word
        spans.restore(&arena);
        arena.write_bytes(base + 0x204, &[0xaa, 0xbb, 0xcc, 0xdc]);
        spans.read(&arena, &mut game);
        let d = spans.diff(&fast, &game).expect("planted difference");
        assert_eq!(d.addr, base + 0x207);
        assert_eq!((d.span, d.offset, d.count), (base + 0x200, 7, 1));
        assert_eq!(d.fast, [0xaa, 0xbb, 0xcc, 0xdd]);
        assert_eq!(d.game, [0xaa, 0xbb, 0xcc, 0xdc]);

        let stats = Stats::new("test", ["a", "", "", "", "", "", "", "", "", "", "", "", "", "", "", ""]);
        assert!(!stats.record("planted", Some(d), 24));
        assert!(stats.record("same", None, 24));
        stats.branch(0, 3);
        assert_eq!(stats.line(), "test checked 2 mismatches 1 bytes 48 fallbacks 0 a 3");
    }
}
