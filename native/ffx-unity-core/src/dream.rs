// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B23, screen-passes).

//! The flashback ("dream") filter's quads, as the game drew them.
//!
//! `graphicDrawDream` (`0x0063df70`, ffx-rust's `ffx-prender` `m5r_n::draw_dream`)
//! runs from `drawDreamEffect` (`Sg_MainLoop`) on the dream maps while
//! `g_DreamPhase` (`0x012fb8f4`) is 5. It draws four 0x98-byte UI elements through
//! `graphicDrawUIElement(element, texture, 1, 0, 0)` (`0x0063eee0`): the grain
//! (`Noise.dds`), the sepia quad (no texture), the vignette (`Vignette.dds`) and,
//! every third frame, three dirt sparks; with the game paused it draws the four
//! records it saved again. ff33's map: `research/ffx/2026-12-02-widerscreen-step4.md`.
//!
//! Two chained hooks note each UI element drawn while `graphicDrawDream` runs (its
//! quad as the game laid it out, before the remap: PS2 coordinates, 512 x 416), so a
//! frontend gets exactly what the game drew this update, with the alphas the fade
//! gave. Nothing is written to the game. An update's quads are filed at the next
//! update boundary (a snapshot observer), the last few kept, as the texture
//! animations are.

use std::cell::{Cell, RefCell};
use std::sync::{Arc, Mutex, MutexGuard, OnceLock, PoisonError};

use ffx_host::exec::{Exec, Next, Shared};
use ffx_host::table::{Args, Link, Ret, Table};

/// `graphicDrawDream()`.
const DRAW_DREAM: u32 = 0x0063_df70;
/// `graphicDrawUIElement(element, texture, screen, kind, vertex_kind)`.
const DRAW_UI_ELEMENT: u32 = 0x0063_eee0;
/// `g_DreamOn`, `g_DreamPhase` (5: drawing).
const DREAM_ON: u32 = 0x012f_b8f0;
const DREAM_PHASE: u32 = 0x012f_b8f4;
/// The fade (`f32`; 1.0 draws nothing) and its switch.
const DREAM_FADE: u32 = 0x012f_faf4;
/// `g_PauseOn`.
const PAUSE_ON: u32 = 0x0134_0828;
/// `g_GraphicMapId`.
const MAP_ID: u32 = 0x0133_0844;
/// The dream map's five texture names (`dirt01..03`, `Noise`, `Vignette`).
const TEXTURES: u32 = 0x00c5_9ebc;
/// At most this many quads an update (the game draws four, or six on a spark frame).
const QUADS_MAX: usize = 16;
/// A texture path is under this many bytes.
const NAME_MAX: usize = 127;

/// The encoding's first four bytes.
pub const MAGIC: [u8; 4] = *b"DRMF";

/// Which of the game's textures a quad samples.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(u8)]
pub enum Texture {
    None = 0,
    Dirt1 = 1,
    Dirt2 = 2,
    Dirt3 = 3,
    Noise = 4,
    Vignette = 5,
    /// Another texture (not one of the dream map's).
    Other = 255,
}

/// One quad: corners (x0, y0)-(x1, y1) in PS2 screen units, UVs (u0, v0)-(u1,
/// v1) as the element holds them (v down), the top corners' colour and alpha
/// bytes as the game wrote them (0x80 is 1.0), and the texture.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Quad {
    pub rect: [f32; 4],
    pub uv: [f32; 4],
    pub rgba: [u8; 4],
    pub texture: Texture,
}

/// What one update drew.
#[derive(Debug, Clone, Default, PartialEq)]
pub struct Frame {
    /// `g_DreamOn`, `g_DreamPhase`, the fade (`f32` bits), `g_PauseOn`, the map.
    pub on: u32,
    pub phase: u32,
    pub fade: f32,
    pub paused: bool,
    pub map: u32,
    /// Times `graphicDrawDream` ran in the update (0: the filter was not drawn).
    pub calls: u32,
    pub quads: Vec<Quad>,
}

impl Frame {
    /// The encoding: [`MAGIC`], the update, on, phase, fade (`f32`), paused,
    /// map, calls and the quad count (all LE32), then per quad 8 `f32` (rect,
    /// uv), 4 colour bytes, the texture byte and 3 bytes of padding.
    pub fn encode_into(&self, update: u32, out: &mut Vec<u8>) {
        out.clear();
        out.extend_from_slice(&MAGIC);
        for w in [
            update,
            self.on,
            self.phase,
            self.fade.to_bits(),
            u32::from(self.paused),
            self.map,
            self.calls,
            u32::try_from(self.quads.len()).unwrap_or(0),
        ] {
            out.extend_from_slice(&w.to_le_bytes());
        }
        for q in &self.quads {
            for v in q.rect.iter().chain(q.uv.iter()) {
                out.extend_from_slice(&v.to_le_bytes());
            }
            out.extend_from_slice(&q.rgba);
            out.extend_from_slice(&[q.texture as u8, 0, 0, 0]);
        }
    }
}

/// Bytes of the header and of one quad in [`Frame::encode_into`] (the C# reader's `DreamFilter`).
#[cfg(test)]
const HEADER_BYTES: usize = 36;
#[cfg(test)]
const QUAD_BYTES: usize = 40;

/// Game memory, read-only: false when `at` is not mapped for `out`.
type Read<'a> = &'a dyn Fn(u32, &mut [u8]) -> bool;

fn u32_at(read: Read, at: u32) -> Option<u32> {
    let mut b = [0; 4];
    read(at, &mut b).then(|| u32::from_le_bytes(b))
}

fn f32_at(read: Read, at: u32) -> f32 {
    u32_at(read, at).map_or(0.0, f32::from_bits)
}

/// The colour word at `at` as a byte (the game writes 0..=0xff values in words).
fn byte_at(read: Read, at: u32) -> u8 {
    u8::try_from(u32_at(read, at).unwrap_or(0).min(0xff)).unwrap_or(0xff)
}

/// The quad of element `e` drawn with `texture` (a name's pointer, 0: none):
/// `+0`, `+4` the first corner, `+0x20`, `+0x24` the second; `+8`, `+0xc` and
/// `+0x28`, `+0x2c` their UVs; `+0x10..+0x1c` the first corner's colour.
pub fn quad(read: Read, e: u32, texture: u32) -> Option<Quad> {
    let f = |off: u32| f32_at(read, e.wrapping_add(off));
    if !read(e, &mut [0; 0x40]) {
        return None;
    }
    let rgba = [0x10, 0x14, 0x18, 0x1c].map(|off| byte_at(read, e.wrapping_add(off)));
    Some(Quad {
        rect: [f(0), f(4), f(0x20), f(0x24)],
        uv: [f(8), f(0xc), f(0x28), f(0x2c)],
        rgba,
        texture: texture_kind(read, texture),
    })
}

/// Which of the dream map's textures `name` is: its pointer is one of the
/// table's five, else the text ends in one of their names.
pub fn texture_kind(read: Read, name: u32) -> Texture {
    const KINDS: [Texture; 5] = [
        Texture::Dirt1,
        Texture::Dirt2,
        Texture::Dirt3,
        Texture::Noise,
        Texture::Vignette,
    ];
    if name == 0 {
        return Texture::None;
    }
    for (k, kind) in (0u32..).zip(KINDS) {
        if u32_at(read, TEXTURES + 4 * k) == Some(name) {
            return kind;
        }
    }
    let mut text = [0u8; NAME_MAX + 1];
    if !read(name, &mut text[..]) {
        return Texture::Other;
    }
    let len = text.iter().position(|&b| b == 0).unwrap_or(0);
    let lower = String::from_utf8_lossy(&text[..len]).to_ascii_lowercase();
    for (stem, kind) in [
        ("dirt01.dds", Texture::Dirt1),
        ("dirt02.dds", Texture::Dirt2),
        ("dirt03.dds", Texture::Dirt3),
        ("noise.dds", Texture::Noise),
        ("vignette.dds", Texture::Vignette),
    ] {
        if lower.contains(stem) {
            return kind;
        }
    }
    Texture::Other
}

/// The game's dream state now.
fn state(read: Read, frame: &mut Frame) {
    frame.on = u32_at(read, DREAM_ON).unwrap_or(0);
    frame.phase = u32_at(read, DREAM_PHASE).unwrap_or(0);
    frame.fade = f32_at(read, DREAM_FADE);
    frame.paused = u32_at(read, PAUSE_ON).unwrap_or(0) != 0;
    frame.map = u32_at(read, MAP_ID).unwrap_or(0);
}

// ---- the hooks (the game's main thread) ----

thread_local! {
    /// Inside `graphicDrawDream`: its elements are noted.
    static INSIDE: Cell<bool> = const { Cell::new(false) };
    /// What this update drew so far.
    static PENDING: RefCell<Frame> = RefCell::new(Frame::default());
}

pub fn register(table: &mut Table) {
    assert!(table.chain(DRAW_DREAM, Link::Rust(on_draw_dream)));
    assert!(table.chain(DRAW_UI_ELEMENT, Link::Rust(on_draw_ui_element)));
}

fn on_draw_dream(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !e.is_main() {
        return next.call(e, args);
    }
    // an update can run the game's frame more than once: keep only the last call's quads (each call draws the whole
    // filter, so drawing them all would stack it), and count the calls
    PENDING.with_borrow_mut(|p| {
        p.calls = p.calls.saturating_add(1);
        p.quads.clear();
    });
    let was = INSIDE.replace(true);
    let ret = next.call(e, args);
    INSIDE.set(was);
    ret
}

fn on_draw_ui_element(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() && INSIDE.get() {
        let element = args.stack.first().copied().unwrap_or(0);
        let texture = args.stack.get(1).copied().unwrap_or(0);
        // read before the call: graphicDrawUIElement remaps the element in place
        let read = reader(e.arena());
        if let Some(q) = quad(&read, element, texture) {
            PENDING.with_borrow_mut(|p| {
                if p.quads.len() < QUADS_MAX {
                    p.quads.push(q);
                }
            });
        }
    }
    next.call(e, args)
}

// ---- kept updates (the texture animations' scheme) ----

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

/// Files each update's quads at the next boundary (the game's main thread,
/// where the hooks ran), with the dream state as the boundary sees it.
pub fn observe(shared: &Arc<Shared>) {
    let weak = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        let read = reader(&arena);
        PENDING.with_borrow_mut(|p| {
            state(&read, p);
            // the snapshot of this boundary is the state after the update that drew them (its
            // number is the clock's frame after that update, as the effect captures' are)
            kept().record(snap.update, p);
            p.calls = 0;
            p.quads.clear();
        });
    }));
}

/// The dream filter as of `update` (`None`: the newest) into `out`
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
    fn a_quad_as_the_game_wrote_it() {
        // the texture table and a grain element as graphicDrawDream builds it
        let mut m = Memory::new(TEXTURES, 0x400);
        let names = TEXTURES + 0x100;
        for k in 0..5u32 {
            m.put(TEXTURES + 4 * k, names + 0x20 * k);
        }
        let e = TEXTURES + 0x300;
        m.putf(e + 8, 0.25);
        m.putf(e + 0xc, 0.5);
        m.putf(e + 0x20, 512.0);
        m.putf(e + 0x24, 416.0);
        m.putf(e + 0x28, 0.25 + 1.875);
        m.putf(e + 0x2c, 0.5 + 1.054_687_5);
        for off in [0x10, 0x14, 0x18] {
            m.put(e + off, 0xbe);
        }
        m.put(e + 0x1c, 0x1e);
        let read = |at: u32, out: &mut [u8]| m.read(at, out);
        let q = quad(&read, e, names + 0x60).expect("mapped");
        assert_eq!(q.rect, [0.0, 0.0, 512.0, 416.0]);
        assert_eq!(q.uv, [0.25, 0.5, 2.125, 1.554_687_5]);
        assert_eq!(q.rgba, [0xbe, 0xbe, 0xbe, 0x1e]);
        assert_eq!(q.texture, Texture::Noise);
        assert_eq!(texture_kind(&read, 0), Texture::None);
        assert_eq!(texture_kind(&read, names + 0x80), Texture::Vignette);
        assert_eq!(texture_kind(&read, names), Texture::Dirt1);
        // not the table's pointer: told by its name
        m.text(names + 0xc0, "/FFX_Data/GameData/PS3Data/map/dream/fp/tex/D3D11/Vignette.dds.phyre");
        let read = |at: u32, out: &mut [u8]| m.read(at, out);
        assert_eq!(texture_kind(&read, names + 0xc0), Texture::Vignette);
        m.text(names + 0xc0, "menu_new");
        let read = |at: u32, out: &mut [u8]| m.read(at, out);
        assert_eq!(texture_kind(&read, names + 0xc0), Texture::Other);
        // an element that is not mapped
        assert!(quad(&read, 0x10, 0).is_none());
        // a colour word out of byte range is clamped
        m.put(e + 0x10, 0x1234);
        let read = |at: u32, out: &mut [u8]| m.read(at, out);
        assert_eq!(quad(&read, e, 0).unwrap().rgba[0], 0xff);
    }

    #[test]
    fn the_encoding() {
        let frame = Frame {
            on: 1,
            phase: 5,
            fade: 0.25,
            paused: true,
            map: 0xa5,
            calls: 1,
            quads: vec![Quad {
                rect: [0.0, 0.0, 512.0, 416.0],
                uv: [0.0, 0.0, 1.0, 1.0],
                rgba: [0xba, 0x9e, 0x55, 0x43],
                texture: Texture::None,
            }],
        };
        let mut out = vec![9; 3];
        frame.encode_into(77, &mut out);
        assert_eq!(out.len(), HEADER_BYTES + QUAD_BYTES);
        assert_eq!(&out[..4], b"DRMF");
        let word = |at: usize| u32::from_le_bytes(out[at..at + 4].try_into().unwrap());
        assert_eq!(
            [word(4), word(8), word(12), word(16), word(20), word(24), word(28), word(32)],
            [77, 1, 5, 0.25f32.to_bits(), 1, 0xa5, 1, 1]
        );
        assert_eq!(f32::from_bits(word(36 + 8)), 512.0);
        assert_eq!(&out[36 + 32..36 + 40], &[0xba, 0x9e, 0x55, 0x43, 0, 0, 0, 0]);
    }

    #[test]
    fn the_update_asked_for_is_the_one_answered() {
        let mut kept = Kept::default();
        assert!(kept.get(Some(3)).is_none());
        for u in 10..16u32 {
            let f = Frame {
                calls: u,
                ..Frame::default()
            };
            kept.record(u, &f);
        }
        assert_eq!(kept.get(Some(14)).map(|(u, f)| (u, f.calls)), Some((14, 14)));
        assert_eq!(kept.get(None).map(|(u, _)| u), Some(15));
        assert_eq!(kept.get(Some(99)).map(|(u, _)| u), Some(15));
        assert_eq!(kept.get(Some(3)).map(|(u, _)| u), Some(12), "the oldest kept");
        // the counter went back: another game
        kept.record(2, &Frame::default());
        assert_eq!(kept.get(Some(15)).map(|(u, _)| u), Some(2));
        kept.clear();
        assert!(kept.get(None).is_none());
    }

    #[test]
    fn the_state_from_memory() {
        let mut m = Memory::new(DREAM_ON, (PAUSE_ON - DREAM_ON + 8) as usize);
        m.put(DREAM_ON, 1);
        m.put(DREAM_PHASE, 5);
        m.putf(DREAM_FADE, 0.5);
        m.put(PAUSE_ON, 1);
        m.put(MAP_ID, 0xa5);
        let read = |at: u32, out: &mut [u8]| m.read(at, out);
        let mut f = Frame::default();
        state(&read, &mut f);
        assert_eq!((f.on, f.phase, f.fade, f.paused, f.map), (1, 5, 0.5, true, 0xa5));
    }
}
