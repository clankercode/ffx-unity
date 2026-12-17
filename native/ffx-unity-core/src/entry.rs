// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B512, battle-entry-effect).

//! The story battles' entry effect (the "swirl": a radial blur over the picture and radial
//! lines), as the game drew it.
//!
//! A battle's entry is chosen by the encounter kind the field script hands `MsBattleLabelExe`
//! (`0x00781c90`: its third argument, kept at `0x0112a9d5`). `MsBattleExe` (`0x00781020`, mode 0)
//! asks `MsBtlEncountEffect` (`0x007829b0`) for it: kinds 1-3 (the story battles, where the party
//! already stands) start part 1 of the encounter effect (3 under water) with sound `0x65`
//! (`0x3f`); every other kind starts part 0 with sound `0x31`. `op_et_encount_effect_on`
//! (`0x007fc590`) runs that part as unit `part + 8` of the `et_ffx` object (id `0xa00`), whose
//! commands `opu_encount` (`0x007f7e30`) carries out: ops 8-11 break the screen (the random
//! entry, lane B23's `shatter`); ops 12 and 13 make and draw the swirl (`opus_encount5_make`
//! `0x007f9280`, `opus_encount5_draw` `0x007f8e80`): `g_BtlReadHold` (`0x0112ca64`) = 0x5a
//! updates, `graphicActivateRadialBlur` (`0x00639140`), then 0x740 two-vertex lines from the
//! screen's middle to its border, each drawn each update with the way it has come (`+0x48`, its
//! step `+0x4c`), the way back (`+0x50`, its step `+0x54`) and a fade byte (`+0x2f`); each draw
//! also hands the radial line effect its hold flag, colour and depths
//! (`graphicUpdateRadialLineLogic` `0x006449d0`). The HD game's `BlurEffect` blurs the picture
//! (`BlurEffect_update` `0x006c3d40`: its time, weights and zooms are kept with each update), and
//! the make holds the battle's read for `g_BtlReadHold` updates. ffx-rust's map: `ffx-vfx`
//! `opus.rs` / `et.rs`, `ffx-glue-other` `l8_vfx.rs` / `h4_k1.rs`, `ffx-prender` `m5r_p.rs` /
//! `m5r_c.rs`.
//!
//! Chained hooks note, per update, which part started, every swirl draw and the blur as the game
//! left them ([`Frame`]). Nothing is written to the game, bar the checks' switch (`--battle-entry=KIND`,
//! which sets the kind a requested battle starts with). `FFXU_ENTRY_TRACE=1` or `--entry-trace`
//! prints the notes to stderr for study.

use std::cell::{Cell, RefCell};
use std::sync::{Arc, Mutex, MutexGuard, OnceLock, PoisonError};

use ffx_bridge::Mem as _;
use ffx_host::arena::ArenaMem;
use ffx_host::exec::{Exec, Next, Shared};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

/// `opu_encount(host, cmd)` (cdecl): the next command of an entry effect.
const OPU_ENCOUNT: u32 = 0x007f_7e30;
/// The swirl's records: `opu_encount`'s op 12 makes them at this fixed address.
const SET: u32 = 0x0154_0870;
/// `opus_encount5_draw(work, obj, recs, offset, packet)` (cdecl): the swirl is drawn.
const DRAW: u32 = 0x007f_8e80;
/// `graphicUpdateRadialLineLogic(on, colour, a, b)` (cdecl): the radial line effect's state.
const RADIAL_LINE: u32 = 0x0064_49d0;
/// `graphicActivateRadialBlur()` (cdecl).
const RADIAL_BLUR: u32 = 0x0063_9140;
/// `op_et_encount_effect_on(part, id)` (cdecl): an entry effect starts.
const EFFECT_ON: u32 = 0x007f_c590;
/// `MsBattleExe(mode)` (cdecl): reads the encounter kind (`--battle-entry` writes it first).
const BATTLE_EXE: u32 = 0x0078_1020;
/// `BlurEffect_update(this; dt)`: the HD blur's owner, updated by the game while it runs.
const BLUR_UPDATE: u32 = 0x006c_3d40;
/// The encounter kind byte (`MsBattleExe` asks its effect).
const KIND: u32 = 0x0112_a9d5;
/// The battle's status byte (non-zero while a battle runs).
const BTL_STATUS: u32 = 0x0112_a8e0;

/// The swirl's lines (`opus_encount5_make`).
pub const LINES: usize = 0x740;
/// One line's record (`set + 0x20 + 0x60 k`): `+0x30` its start and `+0x38` its end, in the game's
/// screen units (1.0 wide, 0.8125 high: 512 x 416 pixels); `+0x48` the head's way, `+0x4c` its
/// step, `+0x50` the fade's way, `+0x54` its step; `+0x2f` the fade byte the draw keeps.
const RECORD: usize = 0x60;
const START: u32 = 0x30;
const END: u32 = 0x38;
const STATE: u32 = 0x48;

/// The encoding's first four bytes.
pub const MAGIC: [u8; 4] = *b"BENL";
/// The encoding's words before the lines: the update, the battle's status, the part that started,
/// its effect id, the draws, the hold flag, the lines' colour (three), the radial line effect's
/// colour (four), its depths (two), the centre (two), the battle's read hold, and the blur (on,
/// its time, its two weights, its two zooms: eight).
pub const WORDS: usize = 26;
/// One line's words: its start and end (two each), the head, its step, the fade, its step, the
/// fade byte.
pub const LINE_WORDS: usize = 9;
/// The encoding's size without lines, and with all of them.
pub const HEAD_BYTES: usize = 4 + WORDS * 4;
#[cfg(test)]
pub const BYTES: usize = HEAD_BYTES + LINES * LINE_WORDS * 4;

/// What one update of the entry effect held.
#[derive(Debug, Clone, PartialEq, Default)]
pub struct Frame {
    /// The battle's status byte at the update's end.
    pub battle: u32,
    /// The entry part the game started this update (0 random, 1-3 story), with its effect id.
    pub started: Option<(u8, u32)>,
    /// The commands so far: `opu_encount`'s op (at `cmd + 2`) and the four words from `cmd + 4`.
    pub ops: Vec<(i16, [u32; 4])>,
    /// How many swirl draws the update had, and the last one's state.
    pub draws: u32,
    pub swirl: Option<Swirl>,
    /// `g_BtlReadHold` at the update's end: the updates the battle's read is held for.
    pub read_hold: u32,
    /// The HD blur effect as its last update in (or just before) this one left it, while it is on.
    pub blur: Option<Blur>,
}

/// The HD blur effect (`BlurEffect`) as its last update left it: its time (`+0x84`, 0.098 an
/// update), the weights its first and third passes blend with (`+0x48`, `+0x68`) and the zooms
/// about the screen's middle they resample with (`+0x6c`, `+0x70` and `+0x7c`, `+0x80`).
#[derive(Debug, Clone, Copy, PartialEq, Default)]
pub struct Blur {
    pub time: f32,
    pub weight_a: f32,
    pub weight_b: f32,
    pub zoom_a: [f32; 2],
    pub zoom_b: [f32; 2],
}

/// The swirl as the last draw of an update left it.
#[derive(Debug, Clone, PartialEq, Default)]
pub struct Swirl {
    /// The draw's hold flag (`work + 0x212`): the lines do not advance while it is set.
    pub hold: bool,
    /// The lines' colour (`obj + 0xc8..+0xca`, signed bytes: 0x80 is the game's 1.0).
    pub colour: [i32; 3],
    /// The radial line effect's colour (`obj + 0xc9`, `obj + 0xc9`, `obj + 0xca` over 255, and
    /// `obj + 0xcb` over 128).
    pub radial: [f32; 4],
    /// The depths handed the radial line effect and written as the lines' vertex alphas:
    /// `ftol(obj + 0x4c)` and `ftol(obj + 0x48)` over 128 (far, near).
    pub depths: [f32; 2],
    /// The lines' centre on the screen (`offset`, the unit's place) in the game's 2D units.
    pub centre: [f32; 2],
    /// Each line: its start and end (`rec + 0x30`, `rec + 0x38`), the head, its step, the fade,
    /// its step, and the fade byte (`rec + 0x2f`).
    pub lines: Vec<[f32; LINE_WORDS]>,
}

thread_local! {
    /// What this update drew so far.
    static PENDING: RefCell<Frame> = RefCell::new(Frame::default());
    /// The blur as its last update left it, and the update boundaries since that call.
    static BLUR: Cell<(Option<Blur>, u32)> = const { Cell::new((None, u32::MAX)) };
    /// The swirl's records as the last draw left them (one read for them all).
    static RECORDS: RefCell<Box<[u8]>> = RefCell::new(vec![0u8; LINES * RECORD].into_boxed_slice());
}

/// The game's blur is still the effect's while it is updated every few updates at most (a call
/// each rendered frame: four updates at x4).
const BLUR_STALE: u32 = 8;

/// The blur an update's frame keeps: the last state while the game still updates the effect
/// (each call to this is an update boundary).
fn kept_blur(cell: &Cell<(Option<Blur>, u32)>) -> Option<Blur> {
    let (last, age) = cell.get();
    cell.set((last, age.saturating_add(1)));
    last.filter(|_| age <= BLUR_STALE)
}

pub fn register(table: &mut Table) {
    assert!(table.chain(OPU_ENCOUNT, Link::Rust(on_command)));
    assert!(table.chain(EFFECT_ON, Link::Rust(on_effect)));
    assert!(table.chain(DRAW, Link::Rust(on_draw)));
    assert!(table.chain(BLUR_UPDATE, Link::Rust(on_blur_update)));
    if trace_on() {
        assert!(table.chain(RADIAL_LINE, Link::Rust(on_radial_line)));
        assert!(table.chain(RADIAL_BLUR, Link::Rust(on_radial_blur)));
    }
    if forced_kind().is_some() {
        assert!(table.chain(BATTLE_EXE, Link::Rust(on_battle_exe)));
    }
}

/// `--battle-entry=KIND`: the encounter kind every requested battle starts with (1-3: the story
/// entry; 0: the random one), for the checks.
fn forced_kind() -> Option<u8> {
    static FORCED: OnceLock<Option<u8>> = OnceLock::new();
    *FORCED.get_or_init(|| {
        for arg in std::env::args() {
            if let Some(rest) = arg.strip_prefix("--battle-entry=") {
                return rest.trim().parse::<u8>().ok().filter(|k| *k <= 3);
            }
        }
        None
    })
}

/// `FFXU_ENTRY_TRACE=1` or `--entry-trace`.
fn trace_on() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| {
        std::env::var("FFXU_ENTRY_TRACE").is_ok_and(|v| v == "1")
            || std::env::args().any(|a| a == "--entry-trace" || a.starts_with("--entry-trace="))
    })
}

fn on_battle_exe(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if let Some(kind) = forced_kind().filter(|_| e.is_main()) && e.arena().is_mapped(KIND, 1) {
        let mut mem = e.mem();
        mem.write(KIND, kind);
    }
    next.call(e, args)
}

fn on_effect(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let (part, id) = (args.arg(Conv::Cdecl, 0), args.arg(Conv::Cdecl, 1));
    if e.is_main() {
        PENDING.with_borrow_mut(|p| p.started = Some((part as u8, id)));
        if trace_on() {
            eprintln!("ffxu entry trace: effect on: part {part} id {id:#x}");
        }
    }
    next.call(e, args)
}

fn on_command(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !e.is_main() {
        return next.call(e, args);
    }
    let cmd = args.arg(Conv::Cdecl, 1);
    let mut words = [0u32; 4];
    let op = read::<2>(e, cmd + 2).map_or(0, i16::from_le_bytes);
    for (k, w) in words.iter_mut().enumerate() {
        *w = read::<4>(e, cmd + 4 + 4 * k as u32).map_or(0, u32::from_le_bytes);
    }
    let ret = next.call(e, args);
    PENDING.with_borrow_mut(|p| {
        if p.ops.len() < 64 {
            p.ops.push((op, words));
        }
    });
    if trace_on() {
        eprintln!(
            "ffxu entry trace: command op {op} cmd {cmd:#x} words {:x?} -> {:#x}",
            words.iter().map(|w| format!("{w:#x}")).collect::<Vec<_>>(),
            ret.eax
        );
        if op == 12 {
            trace_make(e, SET);
        }
    }
    ret
}

fn on_draw(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !e.is_main() {
        return next.call(e, args);
    }
    let arg = |i: usize| args.arg(Conv::Cdecl, i);
    let (work, obj, recs, offset, packet) = (arg(0), arg(1), arg(2), arg(3), arg(4));
    let ret = next.call(e, args);
    let state = swirl(e, work, obj, recs, offset);
    if trace_on() {
        let f = |at: u32| f32_at(e, at).map_or("??".to_string(), |v| format!("{v:.5}"));
        eprintln!(
            "ffxu entry trace: draw: work {work:#x} obj {obj:#x} recs {recs:#x} offset {} {} packet {packet:#x} state {}",
            f(offset),
            f(offset + 4),
            state.is_some()
        );
        if let Some(s) = &state {
            for k in [0usize, 1, 511, 512, 927, 928, 1440, 1441, 1855] {
                eprintln!("ffxu entry trace: line {k}: {:?}", s.lines[k]);
            }
        }
        for (what, at, len) in [("sprite 0", packet.wrapping_add(0x80), 0x60usize), ("packet head", packet, 0x80)] {
            if let Some(b) = read::<0x80>(e, at) {
                let words: Vec<String> = b[..len]
                    .chunks(4)
                    .map(|c| {
                        let v = u32::from_le_bytes([c[0], c[1], c[2], c[3]]);
                        format!("{:x}@{:.4}", v, f32::from_bits(v))
                    })
                    .collect();
                eprintln!("ffxu entry trace: {what}: {}", words.join(" "));
            }
        }
        let obj_words: Vec<String> = (0..0xd0u32)
            .step_by(4)
            .map(|o| {
                let v = read::<4>(e, obj + o).map_or(0, u32::from_le_bytes);
                format!("{o:#x}:{v:#x}")
            })
            .collect();
        eprintln!("ffxu entry trace: obj: {}", obj_words.join(" "));
    }
    PENDING.with_borrow_mut(|p| {
        p.draws = p.draws.saturating_add(1);
        if state.is_some() {
            p.swirl = state;
        }
    });
    ret
}

fn on_radial_line(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        let arg = |i: usize| args.arg(Conv::Cdecl, i);
        let colour: Vec<String> = (0..4u32)
            .map(|k| read::<4>(e, arg(1) + 4 * k).map_or("?".to_string(), |b| f32::from_le_bytes(b).to_string()))
            .collect();
        eprintln!("ffxu entry trace: radial line: on {} colour [{}] a {} b {}", arg(0), colour.join(", "), arg(2), arg(3));
    }
    next.call(e, args)
}

fn on_radial_blur(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        eprintln!("ffxu entry trace: radial blur activated");
    }
    next.call(e, args)
}

fn on_blur_update(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if e.is_main() {
        // the effect's words as its update left them (0x88 bytes from `this`)
        let state = read::<0x88>(e, args.ecx).and_then(|b| {
            (b[0xc] != 0).then(|| {
                let f = |o: usize| f32::from_le_bytes([b[o], b[o + 1], b[o + 2], b[o + 3]]);
                Blur {
                    time: f(0x84),
                    weight_a: f(0x48),
                    weight_b: f(0x68),
                    zoom_a: [f(0x6c), f(0x70)],
                    zoom_b: [f(0x7c), f(0x80)],
                }
            })
        });
        BLUR.set((state, 0));
    }
    ret
}

fn read<const N: usize>(e: &Exec, at: u32) -> Option<[u8; N]> {
    if !e.arena().is_mapped(at, N) {
        return None;
    }
    let mut b = [0u8; N];
    e.mem().read_bytes(at, &mut b);
    Some(b)
}

fn f32_at(e: &Exec, at: u32) -> Option<f32> {
    read::<4>(e, at).map(f32::from_le_bytes)
}

fn trace_make(e: &Exec, set: u32) {
    let f = |at: u32| f32_at(e, at).map_or("??".to_string(), |v| format!("{v:.6}"));
    eprintln!("ffxu entry trace: made at {set:#x}: first record +0 {}", f(set + 0x20));
    for k in [0usize, 1, 511, 512, 1855] {
        let rec = set + 0x20 + (RECORD * k) as u32;
        let Some(b) = read::<0x60>(e, rec) else { continue };
        let words: Vec<String> = b
            .chunks(4)
            .map(|c| {
                let v = u32::from_le_bytes([c[0], c[1], c[2], c[3]]);
                format!("{:x}@{:.4}", v, f32::from_bits(v))
            })
            .collect();
        eprintln!("ffxu entry trace: record {k}: {}", words.join(" "));
    }
}

/// The swirl's state as the draw left it: the object's (`obj`) colour and depths, and each record's
/// start, end and animation state.
fn swirl(e: &Exec, work: u32, obj: u32, recs: u32, offset: u32) -> Option<Swirl> {
    let hold = read::<2>(e, work.wrapping_add(0x212)).map_or(0, i16::from_le_bytes) != 0;
    let byte = |o: u32| read::<1>(e, obj + o).map_or(0, |b| b[0]);
    let (c8, c9, ca, cb) = (byte(0xc8), byte(0xc9), byte(0xca), byte(0xcb));
    // the game's ftol, for the depths it hands on
    let whole = |v: f32| v as u32;
    let scaled = |v: u32| (v as f32) * (1.0 / 128.0);
    let far = f32_at(e, obj + 0x4c).unwrap_or(0.0);
    let near = f32_at(e, obj + 0x48).unwrap_or(0.0);
    // one read for all the records (0x2b800 bytes) on the game's thread
    let lines = RECORDS.with_borrow_mut(|buf| {
        let at = recs.wrapping_add(0x20);
        if !e.arena().is_mapped(at, buf.len()) {
            return None;
        }
        e.mem().read_bytes(at, buf);
        let f = |o: u32| {
            let o = o as usize;
            f32::from_le_bytes([buf[o], buf[o + 1], buf[o + 2], buf[o + 3]])
        };
        let byte = |o: u32| f32::from(buf[o as usize]);
        Some(
            (0..LINES)
                .map(|k| {
                    let r = (RECORD * k) as u32;
                    [
                        f(r + START),
                        f(r + START + 4),
                        f(r + END),
                        f(r + END + 4),
                        f(r + STATE),
                        f(r + STATE + 4),
                        f(r + STATE + 8),
                        f(r + STATE + 0xc),
                        byte(r + 0x2f),
                    ]
                })
                .collect(),
        )
    })?;
    Some(Swirl {
        hold,
        colour: [c8 as i8 as i32, c9 as i8 as i32, ca as i8 as i32],
        radial: [c9 as f32 / 255.0, c9 as f32 / 255.0, ca as f32 / 255.0, cb as f32 / 128.0],
        depths: [scaled(whole(far)), scaled(whole(near))],
        centre: [f32_at(e, offset).unwrap_or(0.0), f32_at(e, offset + 4).unwrap_or(0.0)],
        lines,
    })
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

/// Files each update's notes at the next boundary (the game's main thread).
pub fn observe(shared: &Arc<Shared>) {
    let weak = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        let mem = ArenaMem { arena };
        PENDING.with_borrow_mut(|p| {
            p.battle = u32::from(mem.read::<u8>(BTL_STATUS));
            p.read_hold = mem.read::<u32>(READ_HOLD);
            p.blur = BLUR.with(kept_blur);
            if trace_on() && (p.drawn() || p.started.is_some() || !p.ops.is_empty() || p.blur.is_some()) {
                eprintln!(
                    "ffxu entry trace: update {} battle {} hold {} draws {} started {:?} ops {:?}",
                    snap.update,
                    p.battle,
                    p.read_hold,
                    p.draws,
                    p.started,
                    p.ops.iter().map(|(op, _)| *op).collect::<Vec<_>>()
                );
            }
            if trace_on() && let Some(b) = &p.blur {
                eprintln!(
                    "ffxu entry trace: blur at update {}: time {:.4} weights {:.4} {:.4} zoom a {:.5} {:.5} b {:.5} {:.5}",
                    snap.update,
                    b.time,
                    b.weight_a,
                    b.weight_b,
                    b.zoom_a[0],
                    b.zoom_a[1],
                    b.zoom_b[0],
                    b.zoom_b[1]
                );
            }
            if p.draws == 0 {
                p.swirl = None;
            }
            kept().record(snap.update, p);
            p.draws = 0;
            p.swirl = None;
            p.started = None;
            p.ops.clear();
            p.blur = None;
        });
    }));
}

/// The entry effect as of `update` (`None`: the newest) into `out`
/// ([`Frame::encode_into`]); empty when nothing is kept yet.
pub fn copy_into(update: Option<u32>, out: &mut Vec<u8>) {
    out.clear();
    if let Some((u, frame)) = kept().get(update) {
        frame.encode_into(u, out);
    }
}

/// `g_BtlReadHold`: the updates the battle's load is held for (the trace prints it).
const READ_HOLD: u32 = 0x0112_ca64;

impl Frame {
    /// Whether the game drew the swirl in the update.
    pub fn drawn(&self) -> bool {
        self.draws > 0 && self.swirl.is_some()
    }

    /// `"BENL"` and [`WORDS`] words (floats as their bits): the update, the battle's status, the
    /// part that started (255: none), its effect id, the draws, the hold flag, the lines' colour
    /// (three signed bytes), the radial line effect's colour (four), its depths (far, near), the
    /// centre (x, y), the read hold, the blur (on, its time, its weights, its zooms); then each
    /// line's [`LINE_WORDS`] words. Without a swirl or a blur the encoding has zeros where their
    /// words would be; without a swirl it stops after the words (the rest reads as no lines).
    pub fn encode_into(&self, update: u32, out: &mut Vec<u8>) {
        out.clear();
        out.extend_from_slice(&MAGIC);
        let mut word = |v: u32| out.extend_from_slice(&v.to_le_bytes());
        word(update);
        word(self.battle);
        word(u32::from(self.started.map_or(255, |s| s.0)));
        word(self.started.map_or(0, |s| s.1));
        word(self.draws);
        if let Some(s) = &self.swirl {
            word(u32::from(s.hold));
            for c in s.colour {
                word(c.cast_unsigned());
            }
            for v in s.radial.iter().chain(s.depths.iter()).chain(s.centre.iter()) {
                word(v.to_bits());
            }
        } else {
            for _ in 0..12 {
                word(0);
            }
        }
        word(self.read_hold);
        if let Some(b) = &self.blur {
            word(1);
            word(b.time.to_bits());
            word(b.weight_a.to_bits());
            word(b.weight_b.to_bits());
            for v in b.zoom_a.iter().chain(b.zoom_b.iter()) {
                word(v.to_bits());
            }
        } else {
            for _ in 0..8 {
                word(0);
            }
        }
        // no swirl: the head only (its zeros stand for the swirl's, the blur's and the lines' words)
        let Some(s) = &self.swirl else {
            out.truncate(HEAD_BYTES);
            return;
        };
        for line in &s.lines {
            for v in line {
                word(v.to_bits());
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_encoding() {
        let mut lines = Vec::new();
        lines.resize(LINES, [0.0; LINE_WORDS]);
        lines[0] = [0.5, 0.40625, 0.0, 0.0, 0.0, 0.0, 0.0025, 0.0028, 128.0];
        let frame = Frame {
            battle: 1,
            started: Some((1, 0xa00)),
            draws: 2,
            ops: Vec::new(),
            swirl: Some(Swirl {
                hold: false,
                colour: [-1, 127, 64],
                radial: [0.5, 0.5, 0.25, 1.0],
                depths: [1.0, 0.5],
                centre: [0.0, 0.0],
                lines,
            }),
            read_hold: 90,
            blur: Some(Blur {
                time: 1.96,
                weight_a: 0.99,
                weight_b: 0.99,
                zoom_a: [1.0147; 2],
                zoom_b: [1.0245; 2],
            }),
        };
        let mut out = Vec::new();
        frame.encode_into(77, &mut out);
        assert_eq!(out.len(), BYTES);
        assert_eq!(&out[..4], b"BENL");
        let word = |i: usize| u32::from_le_bytes(out[i..i + 4].try_into().unwrap());
        let float = |i: usize| f32::from_bits(word(i));
        assert_eq!(word(4), 77);
        assert_eq!(word(8), 1);
        assert_eq!(word(12), 1);
        assert_eq!(word(16), 0xa00);
        assert_eq!(word(20), 2);
        assert_eq!(word(24), 0);
        assert_eq!(word(28), u32::MAX);
        assert_eq!(word(32), 127);
        assert_eq!(word(36), 64);
        assert_eq!(word(40), 0.5f32.to_bits(), "the radial effect's red");
        assert_eq!(word(48), 0.25f32.to_bits(), "its blue");
        assert_eq!(word(52), 1.0f32.to_bits(), "its alpha");
        assert_eq!(word(56), 1.0f32.to_bits(), "the far depth");
        assert_eq!(word(60), 0.5f32.to_bits(), "the near depth");
        assert_eq!(word(64), 0, "the centre x");
        assert_eq!(word(72), 90, "the read hold");
        assert_eq!(word(76), 1, "the blur is on");
        assert_eq!(word(80), 1.96f32.to_bits(), "its time");
        assert_eq!(word(84), 0.99f32.to_bits(), "its first weight");
        assert_eq!(word(92), 1.0147f32.to_bits(), "its first zoom");
        assert_eq!(word(100), 1.0245f32.to_bits(), "its second zoom");
        let h = HEAD_BYTES;
        assert_eq!(h, 108);
        assert_eq!(word(h), 0.5f32.to_bits(), "the first line's start x");
        assert_eq!(float(h + 12), 0.0, "its end y");
        assert_eq!(float(h + 28), 0.0028, "its fade step");
        assert_eq!(word(h + 32), 128.0f32.to_bits(), "the first line's fade byte");
        assert_eq!(word(BYTES - 4), 0, "the last line's fade byte");
    }

    #[test]
    fn an_update_without_a_draw_keeps_no_swirl() {
        let frame = Frame {
            draws: 1,
            read_hold: 0x5a,
            ..Frame::default()
        };
        let mut out = Vec::new();
        frame.encode_into(1, &mut out);
        assert_eq!(out.len(), HEAD_BYTES);
        let word = |i: usize| u32::from_le_bytes(out[i..i + 4].try_into().unwrap());
        assert_eq!(word(20), 1);
        assert_eq!(word(72), 0x5a, "the read hold is kept without a swirl");
        assert!(out[24..72].iter().all(|&b| b == 0), "no swirl words");
        assert!(out[76..].iter().all(|&b| b == 0), "no blur, no lines");
    }

    #[test]
    fn the_blur_is_kept_while_the_game_updates_it() {
        let cell = Cell::new((Some(Blur::default()), u32::MAX));
        assert_eq!(kept_blur(&cell), None, "nothing before its first update");
        cell.set((Some(Blur { time: 0.098, ..Blur::default() }), 0));
        assert_eq!(kept_blur(&cell), Some(Blur { time: 0.098, ..Blur::default() }), "the update's");
        for _ in 0..BLUR_STALE {
            assert!(kept_blur(&cell).is_some(), "the game updates it each frame, four updates at most");
        }
        assert_eq!(kept_blur(&cell), None, "stale: the game has stopped updating it");
        cell.set((None, 0));
        assert_eq!(kept_blur(&cell), None, "off as the game left it");
    }
}
