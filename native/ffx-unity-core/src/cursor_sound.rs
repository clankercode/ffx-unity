// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B476, menu-cursor-sound): the game's menu cursor sound, counted, and kept to one per move the
// player makes when FFXU walks the game's cursor for them.
//
// Header block: native/include/ffx_unity_cursor_sound.h.

//! FFXU drives the game's menus with the game's own key presses (`GameInput.TapUpdates`). When the list it
//! shows is not in the game's order (a shop Sell list with the favourites pinned on top), one move of the
//! player's is several of the game's rows, so FFXU taps the direction key several times, and every tap is a
//! cursor move to the game: the player hears one cursor sound per tap (lane B476: "the up/down sound for
//! navigating the list can seemingly play too much on this menu").
//!
//! The rule: the first tap of a walk stands for the player's move and keeps the game's sound. FFXU queues the
//! walk's other taps quiet (`GameInput.TapUpdates(scan, updates, quiet: true)`), and while such a tap is being
//! fed the game's cursor sound is not started: a *quiet window*, asked for by the frontend when the tap
//! begins to be held, that ends by itself after [`QUIET_UPDATES`] game updates whether or not FFXU says
//! anything more, so nothing can stay muted.
//!
//! Where: every sound the game plays is queued by one function. A cursor move is SE 1 of the menu's sounds
//! (`SndSepPlaySimple(0x80000001)`, `SndPlayClick(1)`; ffx-rust `ffx_menu::tk` and 278 more callers), which
//! ends in `iSfxStart` -> `Fmod_PushCommand(mgr; 0x33, id, ..)` (`0x006fa300`, ffx-rust
//! `docs/formats/sound.md`), the game's one queue into its FMOD thread. The hook here sees each queued SFX
//! start (0x33 start, 0x34 force start, 0x35 delay start) and, inside a quiet window, answers the ones for
//! SE 1 as the original does without queueing it (it returns 0 on every path). Nothing else is touched: the
//! game's own idea of what is playing, other SE, music and voice, and every cursor sound the player's own key
//! presses make.
//!
//! Counters (`ffx_cursor_sound_stats`): cursor sounds started, dropped in a quiet window, and windows asked,
//! for the frontend's self-check. `FFXU_CURSOR_SOUND_TRACE=1` (or the player's `--cursor-sound-trace`) logs
//! each cursor sound with the game's update and what was done with it.

use std::sync::OnceLock;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::Mutex;

use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `Fmod_PushCommand(mgr; cmd, a, b, c, d)` (thiscall, `ret 0x14`).
pub const PUSH_COMMAND: u32 = 0x006f_a300;

/// The commands that start an SFX: `iSfxStart(id, volume, pan)`, `iSfxForceStart`, `iSfxDelayStart`.
const SFX_STARTS: [u32; 3] = [0x33, 0x34, 0x35];

/// The menu cursor's SE (`SndSepPlaySimple(0x80000001)`, `SndPlayClick(1)`): `SqsSePlay` passes the id on
/// as the FMOD SFX id, whatever the block.
pub const CURSOR_SE: u32 = 1;

/// How long a quiet window stays open, in game updates: the one the quiet tap is first held through, one
/// more for the update that reads the key when the one being fed had already read its input, and one of
/// margin. FFXU's walks feed their taps at least four updates apart (`ShopDriver.Settle`,
/// `MenuList.NextPumpScan` and the other drivers' gates: five), so a window has always closed before the
/// walk's next tap, which may be the first tap of the player's next move and has to sound. A driver that
/// taps faster than that must not ask for windows without looking at this number first.
pub const QUIET_UPDATES: u32 = 3;

/// The longest window there is (a longer request is clamped): a window must not outlive a move.
pub const MAX_QUIET_UPDATES: u32 = 12;

static PLAYED: AtomicU64 = AtomicU64::new(0);
static DROPPED: AtomicU64 = AtomicU64::new(0);
static ASKS: AtomicU64 = AtomicU64::new(0);
static WINDOW: Mutex<Window> = Mutex::new(Window::INACTIVE);
static TRACE: OnceLock<bool> = OnceLock::new();

/// A quiet window: the game updates in which the cursor sound is dropped.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Window {
    /// Open until (exclusive): the first update the cursor sound plays again.
    pub until: u32,
    /// The update it was asked in.
    pub asked_at: u32,
}

impl Window {
    /// No window: nothing is dropped.
    pub const INACTIVE: Self = Self {
        until: 0,
        asked_at: 0,
    };

    /// Whether the cursor sound is dropped in the game's update `frame` (updates begun so far, as
    /// `ffx_host::clock::Clock::frame` counts them): from the update the window was asked in until it ends.
    /// An update counted before the window was asked is never inside it (the host's counter starts again
    /// with a new game, and a window must not wait for the counter to come round to it).
    #[must_use]
    pub fn drops_at(&self, frame: u32) -> bool {
        self.asked_at <= frame && frame < self.until
    }
}

/// What the hook does with a queued FMOD command.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Decision {
    /// Not the cursor sound: the original's, uncounted.
    Other,
    /// The cursor sound, queued (played).
    Play,
    /// The cursor sound inside a quiet window: not queued.
    Drop,
}

/// The rule, apart from the game: only an SFX start for the cursor's SE is the cursor sound, and it is
/// dropped only inside the window.
#[must_use]
pub fn decide(cmd: u32, id: u32, window: &Window, frame: u32) -> Decision {
    if !SFX_STARTS.contains(&cmd) || id != CURSOR_SE {
        return Decision::Other;
    }
    if window.drops_at(frame) {
        Decision::Drop
    } else {
        Decision::Play
    }
}

/// The window a quiet tap fed in the game's update `frame` opens, for `updates` updates at least one.
#[must_use]
pub fn window_asked(frame: u32, updates: u32) -> Window {
    Window {
        until: frame.saturating_add(updates.clamp(1, MAX_QUIET_UPDATES)),
        asked_at: frame,
    }
}

/// Opens the quiet window from the game's update `frame`, for [`QUIET_UPDATES`] updates (lane B476;
/// `abi::cursor_sound`).
pub fn ask_quiet(frame: u32) {
    let window = window_asked(frame, QUIET_UPDATES);
    *WINDOW
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner) = window;
    ASKS.fetch_add(1, Ordering::Relaxed);
    if trace_enabled() {
        note(format!(
            "quiet window asked in update {frame} until {}",
            window.until
        ));
    }
}

/// Cursor sounds started, dropped in a quiet window, and windows asked, since the game started.
#[must_use]
pub fn stats() -> (u64, u64, u64) {
    (
        PLAYED.load(Ordering::Relaxed),
        DROPPED.load(Ordering::Relaxed),
        ASKS.load(Ordering::Relaxed),
    )
}

/// Hooks the game's FMOD queue (before the boot).
pub fn register(table: &mut Table) {
    if !table.chain(PUSH_COMMAND, Link::Rust(push)) {
        note(format!("no port at {PUSH_COMMAND:#x}"));
    }
}

fn trace_enabled() -> bool {
    *TRACE.get_or_init(|| {
        std::env::var("FFXU_CURSOR_SOUND_TRACE").is_ok_and(|value| value == "1")
            || std::env::args_os().any(|a| a == "--cursor-sound-trace")
    })
}

fn note(message: String) {
    eprintln!("ffxu cursor sound: {message}");
}

/// `Fmod_PushCommand(mgr; cmd, a, b, c, d)`: the cursor sound is dropped inside a quiet window; everything
/// else is the original's.
fn push(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let Some((&cmd, rest)) = args.stack.split_first() else {
        return next.call(e, args);
    };
    let id = rest.first().copied().unwrap_or(0);
    if !SFX_STARTS.contains(&cmd) || id != CURSOR_SE {
        return next.call(e, args);
    }
    let frame = e.shared().clock.frame();
    let decision = {
        let window = WINDOW
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        decide(cmd, id, &window, frame)
    };
    let trace = trace_enabled();
    match decision {
        Decision::Drop => {
            DROPPED.fetch_add(1, Ordering::Relaxed);
            if trace {
                let window = WINDOW
                    .lock()
                    .unwrap_or_else(std::sync::PoisonError::into_inner);
                note(format!(
                    "update {frame} cmd {cmd:#x} se {id}: dropped (window from update {}, until {})",
                    window.asked_at, window.until
                ));
            }
            Ret::eax(0)
        }
        Decision::Play => {
            PLAYED.fetch_add(1, Ordering::Relaxed);
            if trace {
                note(format!("update {frame} cmd {cmd:#x} se {id}: played"));
            }
            next.call(e, args)
        }
        Decision::Other => next.call(e, args),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn window(frame: u32) -> Window {
        window_asked(frame, QUIET_UPDATES)
    }

    #[test]
    fn the_cursor_se_is_the_only_sound_a_window_drops() {
        let w = window(100);
        for cmd in SFX_STARTS {
            assert_eq!(decide(cmd, CURSOR_SE, &w, 100), Decision::Drop);
        }
        // another SE in the window: the original's
        for cmd in SFX_STARTS {
            assert_eq!(decide(cmd, 2, &w, 100), Decision::Other);
            assert_eq!(decide(cmd, 0x1234, &w, 100), Decision::Other);
        }
        // any other command in the window: the original's (music, voice, sfx volume and pan, the sync ones)
        for cmd in [0x0f, 0x10, 0x27, 0x2d, 0x30, 0x31, 0x3a, 0x3b, 0x3d, 0x3e, 0x3f, 0x41, 0x42] {
            assert_eq!(decide(cmd, CURSOR_SE, &w, 100), Decision::Other, "cmd {cmd:#x}");
        }
        // a queue with no words: the original's
        assert_eq!(decide(0, 0, &w, 100), Decision::Other);
    }

    #[test]
    fn the_cursor_sound_plays_outside_a_window() {
        assert_eq!(decide(0x33, 1, &Window::INACTIVE, 0), Decision::Play);
        assert_eq!(decide(0x33, 1, &Window::INACTIVE, u32::MAX), Decision::Play);
        // a new game started inside a window: its counter starts again, before the window was asked
        let w = window(1_000_000);
        assert_eq!(decide(0x33, 1, &w, 5), Decision::Play, "a window never waits for the counter");
        let w = window(100);
        assert_eq!(decide(0x33, 1, &w, 99), Decision::Play, "before it was asked");
        assert_eq!(decide(0x33, 1, &w, 103), Decision::Play, "the update it ends in");
        assert_eq!(decide(0x33, 1, &w, 1_000), Decision::Play);
    }

    #[test]
    fn a_window_covers_the_update_it_was_asked_in_and_two_more() {
        let w = window(100);
        assert_eq!((w.asked_at, w.until), (100, 103));
        assert!(w.drops_at(100), "the game may not have read its input yet");
        assert!(w.drops_at(101), "or it may have: the next update reads the key");
        assert!(w.drops_at(102), "one of margin");
        assert!(!w.drops_at(103), "and then it has ended by itself");
    }

    #[test]
    fn a_window_has_ended_before_the_walk_sends_its_next_tap() {
        // FFXU's walks tap at least 5 updates apart (`ShopDriver.Settle`, `MenuList.NextPumpScan`), and the
        // game reads the next tap in the update it is fed in or the one after: never inside the window.
        for asked in [0, 1, 7, 1_000, u32::MAX - 20] {
            let w = window_asked(asked, QUIET_UPDATES);
            for fed in asked + 5..=asked + 6 {
                assert!(!w.drops_at(fed), "asked {asked}, next tap fed in {fed}");
            }
        }
    }

    #[test]
    fn a_window_is_at_least_one_update_and_never_longer_than_the_cap() {
        assert_eq!(window_asked(50, 0).until, 51);
        assert_eq!(window_asked(50, 1).until, 51);
        assert_eq!(window_asked(50, MAX_QUIET_UPDATES).until, 50 + MAX_QUIET_UPDATES);
        assert_eq!(window_asked(50, u32::MAX).until, 50 + MAX_QUIET_UPDATES);
        // the counter's end: no wrap into a window that never ends
        assert_eq!(window_asked(u32::MAX, u32::MAX).until, u32::MAX);
    }

    #[test]
    fn nothing_is_dropped_before_any_window_was_asked() {
        assert!(!Window::INACTIVE.drops_at(0));
        assert!(!Window::INACTIVE.drops_at(u32::MAX));
    }
}
