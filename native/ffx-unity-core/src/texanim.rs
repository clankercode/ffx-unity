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
//! boundary on the game's main thread (a snapshot observer), the newest kept.
//!
//! Only animations of more than one frame are kept, and the observer reads
//! only while a frontend asks ([`copy_into`]): in a room whose frontend shows
//! no animation, nothing is read at all.

use std::sync::atomic::{AtomicU32, Ordering};
use std::sync::{Arc, Mutex, MutexGuard, OnceLock, PoisonError};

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

fn newest() -> MutexGuard<'static, Vec<u8>> {
    static N: OnceLock<Mutex<Vec<u8>>> = OnceLock::new();
    N.get_or_init(Mutex::default)
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
}

/// The updates the observer still reads for after a frontend last asked: a
/// room whose frontend shows no animation never asks, and nothing is read
/// for it.
static WANTED: AtomicU32 = AtomicU32::new(0);
const WANTED_UPDATES: u32 = 90;

/// The newest update's animations ([`read_into`]'s encoding; empty: none, or
/// not read yet: the first answer comes an update after the first call)
/// copied into `out`, which keeps its storage.
pub fn copy_into(out: &mut Vec<u8>) {
    WANTED.store(WANTED_UPDATES, Ordering::Release);
    out.clear();
    out.extend_from_slice(&newest());
}

/// Registers the observer that reads the animations at each update's boundary
/// on the game `shared` (the boot's), while a frontend asks for them.
pub fn observe(shared: &Arc<Shared>) {
    let weak = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        match WANTED.load(Ordering::Acquire) {
            0 => return,
            // no longer asked for: what is kept is of a room left behind
            1 => {
                WANTED.store(0, Ordering::Release);
                newest().clear();
                return;
            }
            // a call between the load and this store asks again next frame
            n => WANTED.store(n - 1, Ordering::Release),
        }
        let Some(arena) = weak.upgrade() else { return };
        let read = |at: u32, out: &mut [u8]| {
            if !arena.is_mapped(at, out.len()) {
                return false;
            }
            arena.read_bytes(at, out);
            true
        };
        // the buffer is written in place: nothing is allocated once it has grown
        read_into(&read, snap.update, &mut newest());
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
