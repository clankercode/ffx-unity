// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B28, battle-polish).

//! What an Overdrive mini-game shows while it runs, for FFXU to draw it
//! (`docs/formats/overdrive.md`).
//!
//! The game reads the player's presses and applies the result itself; FFXU
//! only draws. So this is a plain read of the game's own records at each
//! update's boundary on the game's main thread (a snapshot observer), nothing
//! written: the shared Overdrive timer (`TOBtlCtrlLimitTimer`, `0x0133f77c`..)
//! and the open window's record. Tidus's Swordplay (`TOBtlCtrlTidusLimitWindow`,
//! record from `0x0133d734`) is the first; the others follow one at a time.
//!
//! Addresses are `FFX.exe`'s (ffx-rust's `symbols/ffx.sym`; the functions are
//! ported in `ffx-system/src/btl.rs`).

use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::state::bridge::STATUS;
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

use crate::battle::{Overlay, Source};

/// The shared timer: `u8` 1 opened, 2 running; then `f32`s.
const TIMER_STATE: u32 = 0x0133_f77c;
const TIMER_LIMIT: u32 = 0x0133_f78c;
const TIMER_LEFT: u32 = 0x0133_f790;
const TIMER_SHOWN: u32 = 0x0133_f794;
/// Tidus's window: its state (`i16`), then the bar's `i16`s from `+2` (start,
/// y, length, the zone's first and last point, its width, the marker, its
/// step) and the result (`u8`).
const TIDUS_STATE: u32 = 0x0133_d734;
const TIDUS_BAR: u32 = 0x0133_d736;
const TIDUS_RESULT: u32 = 0x0133_d6f3;
/// The window's last state (`MsMenuLimitSet_007b0470`, then 0).
const LAST_STATE: i16 = 10;

/// Which mini-game runs.
pub const NONE: u8 = 0;
pub const SWORDPLAY: u8 = 1;

/// The encoding's first four bytes, its version and its size.
pub const MAGIC: [u8; 4] = *b"FXOD";
pub const VERSION: u16 = 1;
pub const BYTES: usize = 64;

/// One update's Overdrive window.
#[derive(Debug, Clone, Copy, PartialEq, Default)]
pub struct Window {
    pub update: u32,
    /// [`NONE`] or [`SWORDPLAY`].
    pub kind: u8,
    /// The window's own state (1..10; see the doc's state table).
    pub state: i16,
    /// The shared timer: its state, the limit, the time left and the time
    /// the game shows (with its flickering hundredths).
    pub timer: u8,
    pub limit: f32,
    pub left: f32,
    pub shown: f32,
    /// Swordplay's bar: start, y, length, the zone's first and last point,
    /// its width, the marker and its step (the game's own units).
    pub bar: [i16; 8],
    /// 1 hit, 0 not (yet).
    pub result: u8,
}

/// Reads the window of `update` from the game's memory (nothing written).
#[must_use]
pub fn read<S: Source>(source: &S, update: u32) -> Window {
    let mem = Overlay::new(source);
    let mut w = Window {
        update,
        ..Window::default()
    };
    if STATUS.get(&mem) == 0 {
        return w;
    }
    let state: i16 = mem.read(TIDUS_STATE);
    if (1..=LAST_STATE).contains(&state) {
        w.kind = SWORDPLAY;
        w.state = state;
        for (k, v) in (0u32..).zip(w.bar.iter_mut()) {
            *v = mem.read(TIDUS_BAR + 2 * k);
        }
        w.result = mem.read(TIDUS_RESULT);
    }
    if w.kind != NONE {
        w.timer = mem.read(TIMER_STATE);
        let finite = |v: f32| if v.is_finite() { v } else { 0.0 };
        w.limit = finite(mem.read(TIMER_LIMIT));
        w.left = finite(mem.read(TIMER_LEFT));
        w.shown = finite(mem.read(TIMER_SHOWN));
    }
    w
}

/// The window as bytes (little-endian; `native/include/ffx_unity_battle.h`).
#[must_use]
pub fn encode(w: &Window) -> [u8; BYTES] {
    let mut b = Vec::with_capacity(BYTES);
    b.extend(MAGIC);
    b.extend(VERSION.to_le_bytes());
    b.extend(u16::try_from(BYTES).unwrap_or(0).to_le_bytes());
    b.extend(w.update.to_le_bytes());
    b.extend([w.kind, w.timer]);
    b.extend(w.state.to_le_bytes());
    for v in [w.limit, w.left, w.shown] {
        b.extend(v.to_le_bytes());
    }
    for v in w.bar {
        b.extend(v.to_le_bytes());
    }
    b.push(w.result);
    b.resize(BYTES, 0);
    let mut out = [0u8; BYTES];
    out.copy_from_slice(&b);
    out
}

/// Whether lane B28's Overdrive self-check runs: one of the process's
/// arguments is `--selftest-overdrive` (whole, or with `=`). It may have the
/// native library fill an Overdrive gauge, as the battle UI's check does
/// (`crate::battle::fill_gauge_for_self_check`).
#[must_use]
pub fn self_check_running<A: AsRef<std::ffi::OsStr>>(args: impl IntoIterator<Item = A>) -> bool {
    args.into_iter().any(|a| {
        a.as_ref()
            .to_str()
            .is_some_and(|a| a == "--selftest-overdrive" || a.starts_with("--selftest-overdrive="))
    })
}

fn newest() -> &'static Mutex<Window> {
    static W: OnceLock<Mutex<Window>> = OnceLock::new();
    W.get_or_init(Mutex::default)
}

/// The newest update's window.
#[must_use]
pub fn window() -> Window {
    *newest().lock().unwrap_or_else(PoisonError::into_inner)
}

/// Registers the observer that reads each update's window.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        let w = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| read(&arena, snap.update)))
            .unwrap_or(Window {
                update: snap.update,
                ..Window::default()
            });
        *newest().lock().unwrap_or_else(PoisonError::into_inner) = w;
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;
    use std::collections::HashMap;

    /// `ffx_battle`'s `STATUS` (`i8`, not 0 while a battle runs).
    const BATTLE_STATUS: u32 = 0x0112_a8e0;

    #[test]
    fn the_battle_status_is_ffx_battles() {
        assert_eq!(STATUS.sym, BATTLE_STATUS);
    }

    #[derive(Default)]
    struct Fake(RefCell<HashMap<u32, u8>>);

    impl Fake {
        fn put(&self, at: u32, bytes: &[u8]) {
            let mut m = self.0.borrow_mut();
            for (i, b) in (0u32..).zip(bytes) {
                m.insert(at + i, *b);
            }
        }
    }

    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let m = self.0.borrow();
            for (i, o) in (0u32..).zip(out.iter_mut()) {
                *o = m.get(&(addr + i)).copied().unwrap_or(0);
            }
            true
        }
    }

    /// A battle with Swordplay's bar running, as ffx-rust's replay saw it at
    /// 1280x720 (level 0: the marker at 129, one step of 11 from 118, over
    /// 275; the zone 243..267, 24 wide).
    fn swordplay() -> Fake {
        let f = Fake::default();
        f.put(BATTLE_STATUS, &[1]);
        f.put(TIDUS_STATE, &4i16.to_le_bytes());
        for (k, v) in (0u32..).zip([118i16, 400, 275, 243, 267, 24, 129, 11]) {
            f.put(TIDUS_BAR + 2 * k, &v.to_le_bytes());
        }
        f.put(TIMER_STATE, &[2]);
        f.put(TIMER_LIMIT, &3.0f32.to_le_bytes());
        f.put(TIMER_LEFT, &2.5f32.to_le_bytes());
        f.put(TIMER_SHOWN, &2.53f32.to_le_bytes());
        f
    }

    #[test]
    fn the_swordplay_bar_is_read_as_the_game_keeps_it() {
        let w = read(&swordplay(), 77);
        assert_eq!((w.update, w.kind, w.state, w.timer, w.result), (77, SWORDPLAY, 4, 2, 0));
        assert_eq!(w.bar, [118, 400, 275, 243, 267, 24, 129, 11]);
        assert!((w.limit - 3.0).abs() < 1e-6 && (w.left - 2.5).abs() < 1e-6 && (w.shown - 2.53).abs() < 1e-6);
    }

    #[test]
    fn no_window_outside_a_battle_or_before_and_after_the_bar() {
        let f = swordplay();
        f.put(BATTLE_STATUS, &[0]);
        assert_eq!(read(&f, 1).kind, NONE, "no battle");
        let f = swordplay();
        f.put(TIDUS_STATE, &0i16.to_le_bytes());
        let w = read(&f, 2);
        assert_eq!((w.kind, w.bar, w.timer), (NONE, [0; 8], 0), "state 0: closed, nothing else read");
        f.put(TIDUS_STATE, &11i16.to_le_bytes());
        assert_eq!(read(&f, 3).kind, NONE, "a state past 10 is not the window");
    }

    #[test]
    fn a_hit_and_a_broken_timer_read_safely() {
        let f = swordplay();
        f.put(TIDUS_STATE, &6i16.to_le_bytes());
        f.put(TIDUS_RESULT, &[1]);
        f.put(TIMER_LEFT, &f32::NAN.to_le_bytes());
        let w = read(&f, 9);
        assert_eq!((w.state, w.result), (6, 1));
        assert!(w.left.abs() < f32::EPSILON, "a NaN time reads as 0");
    }

    #[test]
    fn only_the_overdrive_check_counts_as_running() {
        assert!(self_check_running(["ffxu", "--selftest-overdrive"]));
        assert!(self_check_running(["ffxu", "--selftest-overdrive=1"]));
        assert!(!self_check_running(["ffxu", "--selftest-overdrivex", "--overdrive-clip=x"]));
        assert!(!self_check_running(["ffxu", "--devsave=7"]));
    }

    #[test]
    fn the_encoding_is_fixed_at_64_bytes() {
        let w = read(&swordplay(), 0x0102_0304);
        let b = encode(&w);
        assert_eq!(&b[0..4], b"FXOD");
        assert_eq!(u16::from_le_bytes([b[4], b[5]]), VERSION);
        assert_eq!(usize::from(u16::from_le_bytes([b[6], b[7]])), BYTES);
        assert_eq!(u32::from_le_bytes([b[8], b[9], b[10], b[11]]), 0x0102_0304);
        assert_eq!((b[12], b[13], i16::from_le_bytes([b[14], b[15]])), (SWORDPLAY, 2, 4));
        assert!((f32::from_le_bytes([b[20], b[21], b[22], b[23]]) - 2.5).abs() < 1e-6);
        let bar: Vec<i16> = (0..8).map(|k| i16::from_le_bytes([b[28 + 2 * k], b[29 + 2 * k]])).collect();
        assert_eq!(bar, [118, 400, 275, 243, 267, 24, 129, 11]);
        assert_eq!(b[44], 0);
        assert!(b[45..].iter().all(|&x| x == 0));
    }
}
