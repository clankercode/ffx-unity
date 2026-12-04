// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B19, room-animations).

//! The frame each of the map's texture animations shows.
//!
//! The game keeps them in `g_TextureAnimationManager` (`0x00cccaa8`, a
//! pointer): `+0x7c` a count (bit 31 a flag) and `+0x80` the base of 0x20-byte
//! `TextureAnimationInfo`s: `+4` the name (a `PString`: a pointer, bit 0 a
//! flag), `+8` the frame count (bit 31 a flag), `+0x18` the frame shown and
//! `+0x1c` whether it steps on its own timer (ffx-rust's
//! `ffx-graphic/src/util.rs`, `tex_anim_info_update` and
//! `tex_anim_set_frame`). The field code sets every 2D layer's frame each
//! update (`rcbgSceneProcLayer`); the others step in `PhyreScene_animate`.
//! Neither is in the state API's snapshot, so it is read here: at each update's
//! boundary on the game's main thread (a snapshot observer), the last few
//! updates kept, so a frontend gets the frames of the update it draws.
//!
//! Only animations of more than one frame are kept, and the observer reads
//! only while a frontend asks ([`copy_into`]): in a room whose frontend shows
//! no animation, nothing is read at all.

use std::sync::atomic::{AtomicU32, Ordering};
use std::sync::{Arc, Mutex, MutexGuard, OnceLock, PoisonError};

use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

/// `g_TextureAnimationManager`.
const MANAGER: u32 = 0x00cc_caa8;
const INFO_COUNT: u32 = 0x7c;
const INFO_BASE: u32 = 0x80;
const INFO_SIZE: u32 = 0x20;
/// More animations than any map has (the most is 60).
const INFO_MAX: u32 = 1024;
/// A name is `<scene>_<layer>_<w>_<h>` or `<tbp>_<psm>_<x>_<y>`: under 24 bytes.
const NAME_MAX: usize = 63;

/// The encoding's first four bytes.
pub const MAGIC: [u8; 4] = *b"TXAN";

/// Game memory, read-only: false when `at` is not mapped for `out`.
type Read<'a> = &'a dyn Fn(u32, &mut [u8]) -> bool;

fn u32_at(read: Read, at: u32) -> Option<u32> {
    let mut b = [0; 4];
    read(at, &mut b).then(|| u32::from_le_bytes(b))
}

/// The NUL-terminated text at `at` into `text`; its length (at most
/// [`NAME_MAX`]), or `None` when it is not mapped or not terminated.
fn name_at(read: Read, at: u32, text: &mut [u8; NAME_MAX + 1]) -> Option<usize> {
    if at == 0 {
        return None;
    }
    if !read(at, &mut text[..]) {
        // near the end of a mapping: byte by byte
        for (k, slot) in (0u32..).zip(text.iter_mut()) {
            let mut b = [0];
            if !read(at.wrapping_add(k), &mut b) {
                return None;
            }
            *slot = b[0];
            if b[0] == 0 {
                break;
            }
        }
    }
    text.iter().position(|&b| b == 0)
}

/// The animations of more than one frame into `out` (cleared first), in the
/// manager's order: [`MAGIC`], `update`, their count, then per animation the
/// frame shown, the frame count (both `u32`, little endian), a byte that is 1
/// while it steps on its own timer, the name's length (a byte) and the name.
/// False, with `out` empty, when there are none.
pub fn read_into(read: Read, update: u32, out: &mut Vec<u8>) -> bool {
    out.clear();
    let Some(manager) = u32_at(read, MANAGER).filter(|&m| m != 0) else {
        return false;
    };
    let count = u32_at(read, manager.wrapping_add(INFO_COUNT)).unwrap_or(0) & 0x7fff_ffff;
    let Some(base) = u32_at(read, manager.wrapping_add(INFO_BASE)).filter(|&b| b != 0) else {
        return false;
    };
    out.extend_from_slice(&MAGIC);
    out.extend_from_slice(&update.to_le_bytes());
    out.extend_from_slice(&0u32.to_le_bytes());
    let mut kept = 0u32;
    let mut text = [0u8; NAME_MAX + 1];
    for i in 0..count.min(INFO_MAX) {
        let at = base.wrapping_add(i * INFO_SIZE);
        let (Some(name), Some(frames), Some(frame)) = (
            u32_at(read, at.wrapping_add(4)),
            u32_at(read, at.wrapping_add(8)),
            u32_at(read, at.wrapping_add(0x18)),
        ) else {
            continue;
        };
        let frames = frames & 0x7fff_ffff;
        if frames < 2 {
            continue;
        }
        let Some(len) = name_at(read, name & !1, &mut text).filter(|&n| n != 0) else {
            continue;
        };
        let mut playing = [0];
        let _ = read(at.wrapping_add(0x1c), &mut playing);
        out.extend_from_slice(&frame.to_le_bytes());
        out.extend_from_slice(&frames.to_le_bytes());
        out.push(u8::from(playing[0] != 0));
        #[allow(clippy::cast_possible_truncation)] // at most NAME_MAX
        out.push(len as u8);
        out.extend_from_slice(&text[..len]);
        kept += 1;
    }
    if kept == 0 {
        out.clear();
        return false;
    }
    out[8..12].copy_from_slice(&kept.to_le_bytes());
    true
}

/// How many updates' animations are kept: a frontend draws the snapshot it
/// has, which is the newest update or one or two before it.
const KEPT: usize = 4;

/// One update's animations ([`read_into`]'s encoding; empty: it had none).
#[derive(Default)]
struct Slot {
    update: u32,
    filled: bool,
    bytes: Vec<u8>,
}

/// The last [`KEPT`] updates' animations. The slots' buffers are written in
/// place: nothing is allocated once they have grown.
#[derive(Default)]
struct Kept {
    slots: [Slot; KEPT],
    next: usize,
    last: Option<u32>,
}

impl Kept {
    /// Reads `update`'s animations into the oldest slot.
    fn record(&mut self, read: Read, update: u32) {
        // the update counter went back (another game was loaded): what is kept is not of this one
        if self.last.is_some_and(|l| update < l) {
            self.clear();
        }
        self.last = Some(update);
        let slot = &mut self.slots[self.next];
        self.next = (self.next + 1) % KEPT;
        slot.update = update;
        slot.filled = true;
        read_into(read, update, &mut slot.bytes);
    }

    /// The animations as of `update` into `out` (cleared first): that
    /// update's, else the newest before it, else the oldest kept; the newest
    /// of all without an update. False, with `out` empty, when nothing is
    /// kept.
    fn copy_into(&self, update: Option<u32>, out: &mut Vec<u8>) -> bool {
        out.clear();
        let filled = || self.slots.iter().filter(|s| s.filled);
        let pick = match update {
            Some(u) => filled()
                .filter(|s| s.update <= u)
                .max_by_key(|s| s.update)
                .or_else(|| filled().min_by_key(|s| s.update)),
            None => filled().max_by_key(|s| s.update),
        };
        let Some(slot) = pick else { return false };
        out.extend_from_slice(&slot.bytes);
        true
    }

    fn clear(&mut self) {
        for slot in &mut self.slots {
            slot.filled = false;
            slot.bytes.clear();
        }
        self.last = None;
    }
}

fn kept() -> MutexGuard<'static, Kept> {
    static K: OnceLock<Mutex<Kept>> = OnceLock::new();
    K.get_or_init(Mutex::default)
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
}

/// The updates the observer still reads for after a frontend last asked: a
/// room whose frontend shows no animation never asks, and nothing is read
/// for it.
static WANTED: AtomicU32 = AtomicU32::new(0);
const WANTED_UPDATES: u32 = 90;

/// What the observer does at an update's boundary.
#[derive(Debug, PartialEq, Eq)]
enum Turn {
    /// Nobody asks: nothing is read.
    Idle,
    /// The last update asked for has passed: what is kept is dropped.
    Drop,
    Read,
}

/// Counts one update down from the last time a frontend asked.
fn turn(wanted: &AtomicU32) -> Turn {
    match wanted.load(Ordering::Acquire) {
        0 => Turn::Idle,
        1 => {
            wanted.store(0, Ordering::Release);
            Turn::Drop
        }
        // a call between the load and this store asks again next frame
        n => {
            wanted.store(n - 1, Ordering::Release);
            Turn::Read
        }
    }
}

/// The animations as of `update` (the snapshot a frontend draws; `None`: the
/// newest) copied into `out`, which keeps its storage: [`read_into`]'s
/// encoding, whose own update says which one was there. Empty: none.
///
/// Nothing is kept on the first call in a room (the observer reads only
/// once asked): the game `shared` is then read as it is now, under
/// `newest`, the newest snapshot's update. That is exact while the game is
/// parked (a check that holds the game before the room's first call would
/// otherwise never get an answer) and at most an update ahead while it runs;
/// only the frame numbers are read, each through a mapping check.
pub fn copy_into(update: Option<u32>, shared: Option<&Shared>, newest: u32, out: &mut Vec<u8>) {
    WANTED.store(WANTED_UPDATES, Ordering::Release);
    if kept().copy_into(update, out) {
        return;
    }
    if let Some(shared) = shared {
        read_into(&reader(shared.arena()), newest, out);
    }
}

/// Game memory, read-only and checked.
fn reader(arena: &Arena) -> impl Fn(u32, &mut [u8]) -> bool + '_ {
    move |at, out| {
        if !arena.is_mapped(at, out.len()) {
            return false;
        }
        arena.read_bytes(at, out);
        true
    }
}

/// Registers the observer that reads the animations at each update's boundary
/// on the game `shared` (the boot's), while a frontend asks for them.
pub fn observe(shared: &Arc<Shared>) {
    let weak = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        match turn(&WANTED) {
            Turn::Idle => return,
            // no longer asked for: what is kept is of a room left behind
            Turn::Drop => {
                kept().clear();
                return;
            }
            Turn::Read => {}
        }
        let Some(arena) = weak.upgrade() else { return };
        kept().record(&reader(&arena), snap.update);
    }));
}

#[cfg(test)]
mod tests {
    use super::*;

    /// A stretch of game memory from `base`.
    struct Memory {
        base: u32,
        bytes: Vec<u8>,
    }

    impl Memory {
        fn put(&mut self, at: u32, v: u32) {
            let o = (at - self.base) as usize;
            self.bytes[o..o + 4].copy_from_slice(&v.to_le_bytes());
        }

        fn text(&mut self, at: u32, s: &str) {
            let o = (at - self.base) as usize;
            self.bytes[o..o + s.len()].copy_from_slice(s.as_bytes());
            self.bytes[o + s.len()] = 0;
        }

        fn read(&self, at: u32, out: &mut [u8]) -> bool {
            let Some(o) = at.checked_sub(self.base).map(|o| o as usize) else {
                return false;
            };
            let Some(src) = self.bytes.get(o..o + out.len()) else {
                return false;
            };
            out.copy_from_slice(src);
            true
        }
    }

    #[test]
    fn the_animations_of_more_than_one_frame_in_order() {
        // the manager's pointer, the manager at +0x100, three infos at +0x200, names from +0x300 to the end
        const END: u32 = 0x360;
        let mut m = Memory {
            base: MANAGER,
            bytes: vec![0xee; END as usize],
        };
        let (manager, infos, names) = (MANAGER + 0x100, MANAGER + 0x200, MANAGER + 0x300);
        m.put(MANAGER, manager);
        m.put(manager + INFO_COUNT, 3 | 0x8000_0000);
        m.put(manager + INFO_BASE, infos);
        // a still layer, a 16-frame layer at frame 5 (its name's pointer flagged), a free-running one
        for (i, (name, frames, frame, playing)) in [
            ("0_0_512_448", 1u32, 0u32, 0u32),
            ("0_8_184_140", 16 | 0x8000_0000, 5, 0),
            ("12032_20_000_000", 32, 31, 1),
        ]
        .into_iter()
        .enumerate()
        {
            let (i, at) = (i as u32, infos + INFO_SIZE * i as u32);
            // the last name ends a byte before the memory does, so it is read byte by byte (an even
            // address: bit 0 of a PString's pointer is a flag)
            let text = if i == 2 { MANAGER + END - 18 } else { names + 0x20 * i };
            m.text(text, name);
            m.put(at + 4, text | u32::from(i == 1));
            m.put(at + 8, frames);
            m.put(at + 0x18, frame);
            m.put(at + 0x1c, playing);
        }
        let read = |at: u32, out: &mut [u8]| m.read(at, out);
        let mut out = vec![1, 2, 3];
        assert!(read_into(&read, 77, &mut out));
        let mut want = Vec::new();
        want.extend_from_slice(b"TXAN");
        want.extend_from_slice(&77u32.to_le_bytes());
        want.extend_from_slice(&2u32.to_le_bytes());
        for (name, frames, frame, playing) in [("0_8_184_140", 16u32, 5u32, 0u8), ("12032_20_000_000", 32, 31, 1)] {
            want.extend_from_slice(&frame.to_le_bytes());
            want.extend_from_slice(&frames.to_le_bytes());
            want.push(playing);
            want.push(name.len() as u8);
            want.extend_from_slice(name.as_bytes());
        }
        assert_eq!(out, want);
    }

    /// Memory with one animation of 16 frames, "0_8_184_140", at `frame`.
    fn one_animation(frame: u32) -> Memory {
        let mut m = Memory {
            base: MANAGER,
            bytes: vec![0; 0x300],
        };
        let (manager, infos) = (MANAGER + 0x100, MANAGER + 0x200);
        m.put(MANAGER, manager);
        m.put(manager + INFO_COUNT, 1);
        m.put(manager + INFO_BASE, infos);
        m.text(MANAGER + 0x280, "0_8_184_140");
        m.put(infos + 4, MANAGER + 0x280);
        m.put(infos + 8, 16);
        m.put(infos + 0x18, frame);
        m
    }

    /// The update and the first animation's frame of an encoding.
    fn update_and_frame(bytes: &[u8]) -> (u32, u32) {
        let word = |at: usize| u32::from_le_bytes(bytes[at..at + 4].try_into().unwrap());
        (word(4), word(12))
    }

    #[test]
    fn the_update_asked_for_is_the_one_answered() {
        let mut kept = Kept::default();
        let mut out = vec![7];
        kept.copy_into(Some(10), &mut out);
        assert!(out.is_empty(), "nothing read yet");
        for update in 10..16u32 {
            let m = one_animation(update % 16);
            kept.record(&|at, o: &mut [u8]| m.read(at, o), update);
        }
        // the last four are kept: 12..=15
        kept.copy_into(Some(14), &mut out);
        assert_eq!(update_and_frame(&out), (14, 14));
        kept.copy_into(None, &mut out);
        assert_eq!(update_and_frame(&out), (15, 15), "the newest");
        kept.copy_into(Some(99), &mut out);
        assert_eq!(update_and_frame(&out), (15, 15), "the newest before an update not reached");
        kept.copy_into(Some(3), &mut out);
        assert_eq!(update_and_frame(&out), (12, 12), "the oldest kept for one long gone");
        // an update without animations is kept as that: the room's were unloaded
        let none = Memory {
            base: MANAGER,
            bytes: vec![0; 0x300],
        };
        kept.record(&|at, o: &mut [u8]| none.read(at, o), 16);
        kept.copy_into(Some(16), &mut out);
        assert!(out.is_empty());
        kept.copy_into(Some(15), &mut out);
        assert_eq!(update_and_frame(&out), (15, 15));
        // the counter going back is another game: nothing of the old one answers
        let m = one_animation(2);
        kept.record(&|at, o: &mut [u8]| m.read(at, o), 2);
        kept.copy_into(Some(15), &mut out);
        assert_eq!(update_and_frame(&out), (2, 2));
        kept.clear();
        kept.copy_into(None, &mut out);
        assert!(out.is_empty());
    }

    #[test]
    fn the_game_is_read_only_while_asked() {
        let wanted = AtomicU32::new(0);
        assert_eq!(turn(&wanted), Turn::Idle);
        assert_eq!(turn(&wanted), Turn::Idle, "nobody asked: never read");
        wanted.store(3, Ordering::Release);
        assert_eq!(turn(&wanted), Turn::Read);
        assert_eq!(turn(&wanted), Turn::Read);
        assert_eq!(turn(&wanted), Turn::Drop, "the last update asked for has passed");
        assert_eq!(turn(&wanted), Turn::Idle);
        // asking again while it counts down starts over
        wanted.store(2, Ordering::Release);
        assert_eq!(turn(&wanted), Turn::Read);
        wanted.store(WANTED_UPDATES, Ordering::Release);
        for _ in 1..WANTED_UPDATES {
            assert_eq!(turn(&wanted), Turn::Read);
        }
        assert_eq!(turn(&wanted), Turn::Drop);
    }

    #[test]
    fn nothing_without_a_manager_or_an_animation() {
        let mut m = Memory {
            base: MANAGER,
            bytes: vec![0; 0x300],
        };
        let read = |m: &Memory, out: &mut Vec<u8>| {
            let r = |at: u32, o: &mut [u8]| m.read(at, o);
            read_into(&r, 1, out)
        };
        let mut out = vec![9];
        assert!(!read(&m, &mut out), "no manager yet");
        assert!(out.is_empty());
        // a manager whose only animation has one frame
        let (manager, infos) = (MANAGER + 0x100, MANAGER + 0x200);
        m.put(MANAGER, manager);
        m.put(manager + INFO_COUNT, 1);
        m.put(manager + INFO_BASE, infos);
        m.text(MANAGER + 0x280, "0_0_512_448");
        m.put(infos + 4, MANAGER + 0x280);
        m.put(infos + 8, 1);
        out.push(9);
        assert!(!read(&m, &mut out));
        assert!(out.is_empty());
        // an unmapped manager
        m.put(MANAGER, 0x1000);
        assert!(!read(&m, &mut out));
        // two frames, but its name is not mapped
        m.put(MANAGER, manager);
        m.put(infos + 8, 2);
        m.put(infos + 4, 0x2000);
        assert!(!read(&m, &mut out));
        assert!(out.is_empty());
    }
}
