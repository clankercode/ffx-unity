// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B23, screen-passes).

//! The battle-entry transition (the field breaking into glass), as the game drew it.
//!
//! A random encounter's effect (`opu_encount` ops 8-11: `opus_encount4_init`
//! `0x007f8930`, `opus_encount4_calc` `0x007f8570` and the draw steps `0x007f75e0` /
//! `0x007f7a40`) breaks the last field frame into pieces that fall away. The game
//! draws it through the `BrokenScreenEffect` singleton (`0x00cdec98`):
//! `BrokenScreenEffect_captureFrame` (`0x006d4e20`) grabs the frame, and
//! `BrokenScreenEffect_render` (`0x006d5680`) draws the frame quad and each piece's
//! two halves (the first textured with the frame, the second lit) while byte `+5` is
//! set. ffx-rust's map: `ffx-glue-other` `h4_k3::broken_render`, `ffx-vfx`
//! `opus.rs` / `wp5g_encount.rs`; ff33's `research/ffx/2026-11-28-battle-intro-shatter.md`.
//!
//! Three chained hooks note, per update, the glass's set-up, the captures and what each render drew: the
//! opacity (`+8`), the flags, and every piece's halves as the render left them
//! (vertex count, matrix, positions, UVs, colours). Nothing is written to the game.
//! An update's notes are filed at the next update boundary, the last few kept, as
//! the dream filter's are.

use std::cell::RefCell;
use std::sync::{Arc, Mutex, MutexGuard, OnceLock, PoisonError};

use ffx_host::exec::{Exec, Next, Shared};
use ffx_host::table::{Args, Link, Ret, Table};

/// `BrokenScreenEffect_render(this)` (thiscall).
const RENDER: u32 = 0x006d_5680;
/// `BrokenScreenEffect_captureFrame(this)` (thiscall).
const CAPTURE: u32 = 0x006d_4e20;
/// `graphicBrokenScreenInitializeBlockDataWithGivenBuffer(a, b, c)` (cdecl): the glass
/// is set up (called from `opus_encount4_init`, once per piece) in the update the
/// first piece is drawn (measured on test-box, 2026-12-05). Counted for the trace.
const SETUP: u32 = 0x0063_9470;
/// The battle's status byte (non-zero while a battle runs; ffx-host's `BTL_STATUS`).
const BTL_STATUS: u32 = 0x0112_a8e0;
/// `g_PauseOn`.
const PAUSE_ON: u32 = 0x0134_0828;
/// Most pieces kept an update (the encounters measured have about 200).
const PIECES_MAX: usize = 320;
/// A half's vertices (the game's shapes have 6 or 8).
const VERTS: usize = 8;

/// The encoding's first four bytes.
pub const MAGIC: [u8; 4] = *b"BRKS";

/// One half of a piece as the render left it: `+8` the vertex count, `+0x60..+0x9c`
/// the matrix, `[+0x40]` positions (3 floats a vertex), `[+0x4c]` UVs (2),
/// `[+0x48]` colours (4).
#[derive(Debug, Clone, Copy, PartialEq, Default)]
pub struct Half {
    pub verts: u8,
    /// `+0`: how `BrokenScreenEffect_setColour` treats the colour (1: the alpha
    /// becomes `1.25 - (1 - a)^2`, at most 1; 2: that and white; others: as given).
    pub mode: u32,
    /// `+0x30`: the colour the half is drawn with (its shader's `cb0[2]`), as
    /// `setColour` left it in this render.
    pub draw: [f32; 4],
    pub matrix: [f32; 16],
    pub pos: [[f32; 3]; VERTS],
    pub uv: [[f32; 2]; VERTS],
    pub colour: [[f32; 4]; VERTS],
}

/// One update's transition.
#[derive(Debug, Clone, Default, PartialEq)]
pub struct Frame {
    /// Renders that drew (`+0x75` set after the call), and frame captures.
    pub renders: u32,
    pub captures: u32,
    /// Times the glass was set up ([`SETUP`], once per piece), in the update the first piece is drawn.
    pub setups: u32,
    /// Before the last drawing render: `+5` (draw), `+6` (one draw per arming:
    /// the pieces thin out), and its opacity `+8`.
    pub armed: bool,
    pub once: bool,
    pub opacity: f32,
    /// The battle status byte and `g_PauseOn` at the boundary.
    pub battle: u32,
    pub paused: bool,
    /// The effect's render target size (`+0x6c`, `+0x70`), whose space the pieces are drawn in.
    pub target: [u32; 2],
    /// The pieces the last drawing render drew: first half, second half.
    pub pieces: Vec<(Half, Half)>,
}

/// Bytes of the header and of one piece in [`Frame::encode_into`] (the C# reader's `ShatterState`).
pub const HEADER_BYTES: usize = 52;
pub const HALF_BYTES: usize = 4 + 4 + 16 + 64 + VERTS * (12 + 8 + 16);
pub const PIECE_BYTES: usize = 2 * HALF_BYTES;

impl Frame {
    /// The encoding: [`MAGIC`], then LE32 words: the update, renders, captures,
    /// setups, armed, once, the opacity (`f32` bits), the battle status, paused, the
    /// target's width and height, the piece count; then per piece its two halves, each the vertex count (LE32), the
    /// mode (LE32), the draw colour (4 `f32`), the matrix (16 `f32`), and for [`VERTS`] slots the positions
    /// (3 `f32`), the UVs (2) and the colours (4), in that order (unused slots zero).
    pub fn encode_into(&self, update: u32, out: &mut Vec<u8>) {
        out.clear();
        out.reserve(HEADER_BYTES + PIECE_BYTES * self.pieces.len());
        out.extend_from_slice(&MAGIC);
        for w in [
            update,
            self.renders,
            self.captures,
            self.setups,
            u32::from(self.armed),
            u32::from(self.once),
            self.opacity.to_bits(),
            self.battle,
            u32::from(self.paused),
            self.target[0],
            self.target[1],
            u32::try_from(self.pieces.len()).unwrap_or(0),
        ] {
            out.extend_from_slice(&w.to_le_bytes());
        }
        let f = |out: &mut Vec<u8>, v: f32| out.extend_from_slice(&v.to_le_bytes());
        for (a, b) in &self.pieces {
            for h in [a, b] {
                out.extend_from_slice(&u32::from(h.verts).to_le_bytes());
                out.extend_from_slice(&h.mode.to_le_bytes());
                for &v in &h.draw {
                    f(out, v);
                }
                for &v in &h.matrix {
                    f(out, v);
                }
                for p in &h.pos {
                    p.iter().for_each(|&v| f(out, v));
                }
                for p in &h.uv {
                    p.iter().for_each(|&v| f(out, v));
                }
                for p in &h.colour {
                    p.iter().for_each(|&v| f(out, v));
                }
            }
        }
    }
}

/// Game memory, read-only: false when `at` is not mapped for `out`.
type Read<'a> = &'a dyn Fn(u32, &mut [u8]) -> bool;

fn u32_at(read: Read, at: u32) -> Option<u32> {
    let mut b = [0; 4];
    read(at, &mut b).then(|| u32::from_le_bytes(b))
}

fn u8_at(read: Read, at: u32) -> Option<u8> {
    let mut b = [0; 1];
    read(at, &mut b).then_some(b[0])
}

/// `N` (at most 16) floats at `at`; read into the stack (the render's hook reads thousands a call).
fn floats<const N: usize>(read: Read, at: u32) -> Option<[f32; N]> {
    let mut b = [0u8; 64];
    let b = b.get_mut(..4 * N)?;
    if at == 0 || !read(at, b) {
        return None;
    }
    Some(std::array::from_fn(|k| {
        f32::from_le_bytes(b[4 * k..4 * k + 4].try_into().unwrap_or([0; 4]))
    }))
}

/// A piece half (a pass object) as the render left it; `None` when it is not
/// readable or its shape is not one of the game's (6 or 8 vertices).
pub fn half(read: Read, p: u32) -> Option<Half> {
    let n = u32_at(read, p.wrapping_add(8))?;
    if n == 0 || n as usize > VERTS {
        return None;
    }
    let mut h = Half {
        verts: u8::try_from(n).ok()?,
        mode: u32_at(read, p)?,
        draw: floats::<4>(read, p.wrapping_add(0x30))?,
        matrix: floats::<16>(read, p.wrapping_add(0x60))?,
        ..Half::default()
    };
    let (pos, colour, uv) = (
        u32_at(read, p.wrapping_add(0x40))?,
        u32_at(read, p.wrapping_add(0x48))?,
        u32_at(read, p.wrapping_add(0x4c))?,
    );
    for j in 0..n as usize {
        let k = u32::try_from(j).unwrap_or(0);
        if let Some(v) = floats::<3>(read, pos.wrapping_add(12 * k)) {
            h.pos[j] = v;
        }
        if let Some(v) = floats::<2>(read, uv.wrapping_add(8 * k)) {
            h.uv[j] = v;
        }
        if let Some(v) = floats::<4>(read, colour.wrapping_add(16 * k)) {
            h.colour[j] = v;
        }
    }
    Some(h)
}

/// The pieces of the effect `this`: `+0x34` the count, `+0x38` the table of pairs.
pub fn pieces(read: Read, this: u32, out: &mut Vec<(Half, Half)>) {
    out.clear();
    let n = u32_at(read, this.wrapping_add(0x34)).unwrap_or(0);
    let Some(table) = u32_at(read, this.wrapping_add(0x38)).filter(|&t| t != 0) else {
        return;
    };
    for i in 0..n.min(u32::try_from(PIECES_MAX).unwrap_or(0)) {
        let Some(pair) = u32_at(read, table.wrapping_add(4 * i)).filter(|&p| p != 0) else {
            continue;
        };
        let (Some(a), Some(b)) = (u32_at(read, pair), u32_at(read, pair.wrapping_add(4))) else {
            continue;
        };
        if let (Some(a), Some(b)) = (half(read, a), half(read, b)) {
            out.push((a, b));
        }
    }
}

// ---- the hooks (the game's main thread) ----

thread_local! {
    /// What this update drew so far.
    static PENDING: RefCell<Frame> = RefCell::new(Frame::default());
}

pub fn register(table: &mut Table) {
    assert!(table.chain(RENDER, Link::Rust(on_render)));
    assert!(table.chain(CAPTURE, Link::Rust(on_capture)));
    assert!(table.chain(SETUP, Link::Rust(on_setup)));
}

fn on_setup(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        PENDING.with_borrow_mut(|p| p.setups = p.setups.saturating_add(1));
    }
    next.call(e, args)
}

fn on_render(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !e.is_main() || args.ecx == 0 {
        return next.call(e, args);
    }
    let this = args.ecx;
    let (armed, once) = {
        let read = reader(e.arena());
        (
            u8_at(&read, this.wrapping_add(5)).unwrap_or(0) != 0,
            u8_at(&read, this.wrapping_add(6)).unwrap_or(0) != 0,
        )
    };
    let ret = next.call(e, args);
    let read = reader(e.arena());
    if u8_at(&read, this.wrapping_add(0x75)).unwrap_or(0) != 0 {
        PENDING.with_borrow_mut(|p| {
            p.renders = p.renders.saturating_add(1);
            p.armed = armed;
            p.once = once;
            p.opacity = floats::<1>(&read, this.wrapping_add(8)).map_or(0.0, |v| v[0]);
            p.target = [
                u32_at(&read, this.wrapping_add(0x6c)).unwrap_or(0),
                u32_at(&read, this.wrapping_add(0x70)).unwrap_or(0),
            ];
            pieces(&read, this, &mut p.pieces);
        });
    }
    ret
}

fn on_capture(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() && args.ecx != 0 {
        let read = reader(e.arena());
        // +4: a capture is pending (the call grabs the frame and clears it)
        if u8_at(&read, args.ecx.wrapping_add(4)).unwrap_or(0) != 0 {
            PENDING.with_borrow_mut(|p| p.captures = p.captures.saturating_add(1));
        }
    }
    next.call(e, args)
}

// ---- kept updates (the dream filter's scheme) ----

/// How many updates are kept.
const KEPT: usize = 4;

#[derive(Default)]
struct Slot {
    update: u32,
    filled: bool,
    frame: Frame,
}

#[derive(Default)]
struct Kept {
    slots: [Slot; KEPT],
    next: usize,
    last: Option<u32>,
}

impl Kept {
    fn record(&mut self, update: u32, frame: &Frame) {
        if self.last.is_some_and(|l| update < l) {
            self.clear();
        }
        self.last = Some(update);
        let slot = &mut self.slots[self.next];
        self.next = (self.next + 1) % KEPT;
        slot.update = update;
        slot.filled = true;
        slot.frame.clone_from(frame);
    }

    /// `update`'s frame, else the newest before it, else the oldest kept; the
    /// newest without an update. `None` when nothing is kept.
    fn get(&self, update: Option<u32>) -> Option<(u32, &Frame)> {
        let filled = || self.slots.iter().filter(|s| s.filled);
        let pick = match update {
            Some(u) => filled()
                .filter(|s| s.update <= u)
                .max_by_key(|s| s.update)
                .or_else(|| filled().min_by_key(|s| s.update)),
            None => filled().max_by_key(|s| s.update),
        };
        pick.map(|s| (s.update, &s.frame))
    }

    fn clear(&mut self) {
        for slot in &mut self.slots {
            slot.filled = false;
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

/// Game memory, read-only and checked.
fn reader(arena: &ffx_host::arena::Arena) -> impl Fn(u32, &mut [u8]) -> bool + '_ {
    move |at, out| {
        if !arena.is_mapped(at, out.len()) {
            return false;
        }
        arena.read_bytes(at, out);
        true
    }
}

/// Files each update's notes at the next boundary (the game's main thread), with
/// the battle status and pause as the boundary sees them. An update with no
/// drawing render keeps no pieces.
pub fn observe(shared: &Arc<Shared>) {
    let weak = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        let read = reader(&arena);
        PENDING.with_borrow_mut(|p| {
            p.battle = u32::from(u8_at(&read, BTL_STATUS).unwrap_or(0));
            p.paused = u32_at(&read, PAUSE_ON).unwrap_or(0) != 0;
            if p.renders == 0 {
                p.pieces.clear();
                p.armed = false;
                p.once = false;
                p.opacity = 0.0;
            }
            kept().record(snap.update, p);
            p.renders = 0;
            p.captures = 0;
            p.setups = 0;
        });
    }));
}

/// The transition as of `update` (`None`: the newest) into `out`
/// ([`Frame::encode_into`]); empty when nothing is kept yet.
pub fn copy_into(update: Option<u32>, out: &mut Vec<u8>) {
    out.clear();
    if let Some((u, frame)) = kept().get(update) {
        frame.encode_into(u, out);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    struct Memory {
        base: u32,
        bytes: Vec<u8>,
    }

    impl Memory {
        fn new(base: u32, len: usize) -> Self {
            Self {
                base,
                bytes: vec![0; len],
            }
        }
        fn put(&mut self, at: u32, v: u32) {
            let o = (at - self.base) as usize;
            self.bytes[o..o + 4].copy_from_slice(&v.to_le_bytes());
        }
        fn putf(&mut self, at: u32, v: f32) {
            self.put(at, v.to_bits());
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

    /// A pass object at `p` with `n` vertices, its arrays after it.
    fn put_half(m: &mut Memory, p: u32, n: u32, x0: f32) {
        let (pos, colour, uv) = (p + 0x100, p + 0x200, p + 0x300);
        m.put(p, 1);
        for c in 0..4 {
            m.putf(p + 0x30 + 4 * c, if c == 3 { 0.4 } else { 1.0 });
        }
        m.put(p + 8, n);
        m.put(p + 0x40, pos);
        m.put(p + 0x48, colour);
        m.put(p + 0x4c, uv);
        for k in 0..16 {
            m.putf(p + 0x60 + 4 * k, if k % 5 == 0 { 1.0 } else { 0.0 });
        }
        for j in 0..n {
            m.putf(pos + 12 * j, x0 + j as f32);
            m.putf(pos + 12 * j + 4, -0.5);
            m.putf(pos + 12 * j + 8, 0.25);
            m.putf(uv + 8 * j, 0.5 + 0.01 * j as f32);
            m.putf(uv + 8 * j + 4, 0.75);
            for c in 0..4 {
                m.putf(colour + 16 * j + 4 * c, 0.5);
            }
        }
    }

    #[test]
    fn the_pieces_as_the_render_left_them() {
        let base = 0x1000_0000;
        let mut m = Memory::new(base, 0x4000);
        let this = base;
        let table = base + 0x100;
        let pair = base + 0x200;
        m.put(this + 0x34, 2);
        m.put(this + 0x38, table);
        m.put(table, pair);
        m.put(table + 4, 0); // a missing pair is skipped
        m.put(pair, base + 0x1000);
        m.put(pair + 4, base + 0x2000);
        put_half(&mut m, base + 0x1000, 6, 0.0);
        put_half(&mut m, base + 0x2000, 6, 10.0);
        let read = |at: u32, out: &mut [u8]| m.read(at, out);
        let mut out = Vec::new();
        pieces(&read, this, &mut out);
        assert_eq!(out.len(), 1);
        let (a, b) = out[0];
        assert_eq!((a.verts, b.verts), (6, 6));
        assert_eq!(a.pos[5], [5.0, -0.5, 0.25]);
        assert_eq!(b.pos[0][0], 10.0);
        assert_eq!(a.uv[1], [0.51, 0.75]);
        assert_eq!(a.colour[2], [0.5; 4]);
        assert_eq!(a.pos[6], [0.0; 3], "unused slots stay zero");
        assert_eq!(a.matrix[0], 1.0);
        assert_eq!((a.mode, a.draw), (1, [1.0, 1.0, 1.0, 0.4]), "the colour the game drew it with");
        // a shape that is not the game's
        m.put(base + 0x1000 + 8, 9);
        let read = |at: u32, out: &mut [u8]| m.read(at, out);
        assert!(half(&read, base + 0x1000).is_none());
        // no table: nothing
        m.put(this + 0x38, 0);
        let read = |at: u32, out: &mut [u8]| m.read(at, out);
        pieces(&read, this, &mut out);
        assert!(out.is_empty());
    }

    #[test]
    fn the_encoding() {
        let mut a = Half {
            verts: 6,
            mode: 1,
            draw: [1.0, 1.0, 1.0, 0.25],
            ..Half::default()
        };
        a.pos[0] = [0.25, -0.5, 0.1];
        a.uv[5] = [0.9, 0.1];
        a.colour[7] = [1.0, 0.5, 0.25, 0.75];
        let frame = Frame {
            renders: 1,
            captures: 1,
            setups: 2,
            armed: true,
            once: false,
            opacity: 0.5,
            battle: 1,
            paused: false,
            target: [1280, 720],
            pieces: vec![(a, Half::default())],
        };
        let mut out = vec![7; 3];
        frame.encode_into(42, &mut out);
        assert_eq!(out.len(), HEADER_BYTES + PIECE_BYTES);
        assert_eq!(&out[..4], b"BRKS");
        let word = |at: usize| u32::from_le_bytes(out[at..at + 4].try_into().unwrap());
        let float = |at: usize| f32::from_bits(word(at));
        assert_eq!(
            (1..13).map(|k| word(4 * k)).collect::<Vec<_>>(),
            vec![42, 1, 1, 2, 1, 0, 0.5f32.to_bits(), 1, 0, 1280, 720, 1]
        );
        let h = HEADER_BYTES;
        assert_eq!(word(h), 6);
        assert_eq!(word(h + 4), 1, "the mode");
        assert_eq!(float(h + 8 + 12), 0.25, "the draw colour's alpha");
        let pos = h + 4 + 4 + 16 + 64;
        assert_eq!([float(pos), float(pos + 4), float(pos + 8)], [0.25, -0.5, 0.1]);
        let uv = pos + VERTS * 12;
        assert_eq!([float(uv + 40), float(uv + 44)], [0.9, 0.1]);
        let colour = uv + VERTS * 8;
        assert_eq!(float(colour + 7 * 16 + 12), 0.75);
        assert_eq!(word(h + HALF_BYTES), 0, "the second half's vertex count");
    }

    #[test]
    fn the_update_asked_for_is_the_one_answered() {
        let mut kept = Kept::default();
        assert!(kept.get(Some(3)).is_none());
        for u in 10..16u32 {
            let f = Frame {
                renders: u,
                ..Frame::default()
            };
            kept.record(u, &f);
        }
        assert_eq!(kept.get(Some(14)).map(|(u, f)| (u, f.renders)), Some((14, 14)));
        assert_eq!(kept.get(None).map(|(u, _)| u), Some(15));
        assert_eq!(kept.get(Some(3)).map(|(u, _)| u), Some(12), "the oldest kept");
        kept.record(2, &Frame::default());
        assert_eq!(kept.get(Some(15)).map(|(u, _)| u), Some(2), "another game");
        // a set-up is the update's own: the next update's frame starts at none
        let mut p = Frame {
            setups: 1,
            ..Frame::default()
        };
        kept.record(4, &p);
        p.setups = 0;
        kept.record(5, &p);
        assert_eq!(kept.get(Some(4)).map(|(_, f)| f.setups), Some(1));
        assert_eq!(kept.get(Some(5)).map(|(_, f)| f.setups), Some(0));
    }
}
