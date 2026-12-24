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
//! start (0x33 start, 0x34 force start, 0x35 delay start) and, inside a quiet window, answers the ones for SE
//! 1, and for the airship list's own cursor SE ([`AIRSHIP_CURSOR_SE`]), as the original does without queueing
//! it (it returns 0 on every path). Nothing else is touched: the game's own idea of what is playing, other
//! SE, music and voice, and every cursor sound the player's own key presses make.
//!
//! Counters (`ffx_cursor_sound_stats`): cursor sounds started, dropped in a quiet window, and windows asked,
//! for the frontend's self-check. `FFXU_CURSOR_SOUND_TRACE=1` (or the player's `--cursor-sound-trace`) logs
//! each cursor sound with the game's update and what was done with it; `FFXU_CURSOR_SOUND_TRACE=all` logs every
//! other sound effect the game starts too (its SE id), to see which SE a menu's cursor really plays and that
//! nothing but the cursor sound is ever kept back. When the game stops (`Game::stop`) [`reset`] closes any
//! window still open.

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

/// The airship NavMap's: its script (`hi/hiku2100`, map 382) sounds a cursor move with `SfxPlay(0x80000047)`. No other
/// event script plays it, and FFX.exe never passes it to its sound calls as a constant (lane menu-instant-select).
pub const AIRSHIP_CURSOR_SE: u32 = 0x47;

fn is_cursor(id: u32) -> bool {
    matches!(id, CURSOR_SE | AIRSHIP_CURSOR_SE)
}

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
static TRACE: OnceLock<u8> = OnceLock::new();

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

/// The rule, apart from the game: only an SFX start for a cursor's SE is the cursor sound, and it is
/// dropped only inside the window.
#[must_use]
pub fn decide(cmd: u32, id: u32, window: &Window, frame: u32) -> Decision {
    if !SFX_STARTS.contains(&cmd) || !is_cursor(id) {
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
    if trace_level() != 0 {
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

/// How much is logged: 0 nothing; 1 the cursor sound's decisions and every quiet window
/// (`FFXU_CURSOR_SOUND_TRACE=1`, the player's `--cursor-sound-trace`); 2 also every other sound effect the
/// game starts (`FFXU_CURSOR_SOUND_TRACE=all`).
#[must_use]
pub fn trace_level() -> u8 {
    *TRACE.get_or_init(|| {
        let player_flag = std::env::args_os().any(|a| a == "--cursor-sound-trace");
        // A value that is not Unicode (`NotUnicode`) is not a level anyone asked for.
        let env = std::env::var("FFXU_CURSOR_SOUND_TRACE").unwrap_or_default();
        level_of(&env, player_flag)
    })
}

/// The level asked for by `FFXU_CURSOR_SOUND_TRACE` and the player's `--cursor-sound-trace`: the rule
/// `trace_level` reads the process's environment for.
#[must_use]
pub fn level_of(env: &str, player_flag: bool) -> u8 {
    if env == "all" {
        2
    } else if env == "1" || player_flag {
        1
    } else {
        0
    }
}

/// No window open (`Game::stop`): whatever the last walk asked is not left for what runs after the game.
pub fn reset() {
    *WINDOW
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner) = Window::INACTIVE;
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
    if !SFX_STARTS.contains(&cmd) {
        return next.call(e, args);
    }
    let trace = trace_level();
    if !is_cursor(id) {
        if trace == 2 {
            note(format!(
                "update {} cmd {cmd:#x} se {id}: not the cursor sound, the original's",
                e.shared().clock.frame()
            ));
        }
        return next.call(e, args);
    }
    let frame = e.shared().clock.frame();
    let decision = {
        let window = WINDOW
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        decide(cmd, id, &window, frame)
    };
    match decision {
        Decision::Drop => {
            DROPPED.fetch_add(1, Ordering::Relaxed);
            if trace != 0 {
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
            if trace != 0 {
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

    /// The window is one for the whole process, so the tests that open one (`ask_quiet`) take turns.
    fn hold_window() -> std::sync::MutexGuard<'static, ()> {
        static TURNS: Mutex<()> = Mutex::new(());
        TURNS.lock().unwrap_or_else(std::sync::PoisonError::into_inner)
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
    fn the_airships_cursor_se_is_a_cursor_sound_too() {
        // the NavMap's script (hiku2100) sounds its own SE for a cursor move (lane menu-instant-select)
        let w = window(100);
        for cmd in SFX_STARTS {
            assert_eq!(decide(cmd, 0x47, &w, 100), Decision::Drop, "cmd {cmd:#x}");
            assert_eq!(decide(cmd, 0x47, &w, 103), Decision::Play, "cmd {cmd:#x}");
        }
        for id in [0x46, 0x48, 0x8000_0047] {
            assert_eq!(decide(0x33, id, &w, 100), Decision::Other, "se {id:#x}");
        }
        assert_eq!(decide(0x2d, 0x47, &w, 100), Decision::Other, "only a start");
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

    #[test]
    fn a_window_asked_again_replaces_the_one_open() {
        // two quiet taps close together (a driver tapping faster than the walks do): the second window is the
        // one that counts, from the update it was asked in, and nothing stays dropped after it
        let first = window_asked(100, QUIET_UPDATES);
        assert!(!first.drops_at(104), "the first alone would have ended in 103");
        let again = window_asked(101, QUIET_UPDATES);
        assert!((again.asked_at, again.until) == (101, 104), "the window is the one asked last");
        assert!(again.drops_at(101) && again.drops_at(103), "until the second window's end");
        assert!(!again.drops_at(104), "never the two windows added up");
        // asked again long after the first ended: the same three updates from the new one
        let late = window_asked(140, QUIET_UPDATES);
        assert!((late.asked_at, late.until) == (140, 143));
        assert!(!late.drops_at(139), "the update before it was asked");
    }

    #[test]
    fn a_paused_game_spends_no_update_so_the_window_waits_for_its_three() {
        // A pause is no game update: the host's counter does not move, so the window is still the same three
        // updates once the game goes on, and ends three updates after the one it was asked in, whenever that is.
        let w = window_asked(500, QUIET_UPDATES);
        for _ in 0..1000 {
            assert!(w.drops_at(500), "paused in the update it was asked in");
        }
        assert!(w.drops_at(501) && w.drops_at(502));
        assert!(!w.drops_at(503), "ended by itself, by updates and not by time");
    }

    #[test]
    fn a_reset_closes_the_window_the_last_walk_asked_for() {
        // `Game::stop`: whatever was open is not left for what runs after the game
        let _held = hold_window();
        ask_quiet(0);
        let open = *WINDOW.lock().unwrap();
        assert!(open.drops_at(0), "asked in the update the test's clock is in");
        reset();
        assert_eq!(*WINDOW.lock().unwrap(), Window::INACTIVE, "no window is open any more");
        for frame in [0, 1, 2, u32::MAX] {
            assert_eq!(decide(0x33, CURSOR_SE, &WINDOW.lock().unwrap(), frame), Decision::Play, "frame {frame}");
        }
    }

    #[test]
    fn the_hook_drops_the_cursor_sound_in_a_window_and_passes_everything_else_on() {
        use ffx_host::table::{Conv, Entry, Port};
        let _held = hold_window();
        reset();
        // What the chain's end (the game's own queue) was given, as (this, the stack words).
        static PASSED: Mutex<Vec<(u32, Vec<u32>)>> = Mutex::new(Vec::new());
        fn original(_: &mut Exec, args: &Args) -> Ret {
            PASSED.lock().unwrap().push((args.ecx, args.stack.clone()));
            Ret::eax(0x1234)
        }
        let mut table = Table::new();
        table.register(
            PUSH_COMMAND,
            Entry {
                name: "test_fmod_push_command",
                conv: Conv::Thiscall,
                words: 5,
                port: Port::Exec(original),
            },
        );
        register(&mut table);
        let mut exec = crate::test_support::test_exec(table);
        // `Fmod_PushCommand(mgr; cmd, a, b, c, d)`: what it answered, and how many commands the chain's end
        // has been given by then.
        let push = |exec: &mut Exec, stack: &[u32]| {
            let ret = exec
                .call(
                    PUSH_COMMAND,
                    Conv::Thiscall,
                    &Args {
                        ecx: 0x1234_5678,
                        edx: 0,
                        stack: stack.to_vec(),
                        slots: 0,
                    },
                )
                .expect("the chain runs");
            let passed = PASSED.lock().unwrap().len();
            (ret.eax, passed)
        };
        let passed = |n: usize| {
            assert_eq!(
                PASSED.lock().unwrap().len(),
                n,
                "how many commands the game's own queue was given"
            )
        };

        // no window: the original's, arguments untouched
        let before = stats();
        assert_eq!(push(&mut exec, &[0x33, 1, 0x4000_0000, 0x80, 0]), (0x1234, 1));
        passed(1);
        assert_eq!(
            PASSED.lock().unwrap()[0],
            (0x1234_5678, vec![0x33, 1, 0x4000_0000, 0x80, 0]),
            "the original is given the call as it was made"
        );
        assert_eq!(stats().0, before.0 + 1, "counted as played");

        // a quiet window over the update the test's clock is in
        ask_quiet(0);
        for cmd in SFX_STARTS {
            let passed_before = PASSED.lock().unwrap().len();
            assert_eq!(push(&mut exec, &[cmd, 1, 0x4000_0000, 0x80, 0]).0, 0, "cmd {cmd:#x}: the original's answer (0), without queueing it");
            assert_eq!(PASSED.lock().unwrap().len(), passed_before, "cmd {cmd:#x}: not given to the original");
        }
        let after = stats();
        assert_eq!((after.0, after.1, after.2), (before.0 + 1, before.1 + 3, before.2 + 1), "played, dropped, asked");

        // in the same window: every other sound and every other command is the original's
        for (cmd, id) in [
            (0x33, 2u32),
            (0x34, 0x1a),
            (0x35, 0x1234),
            (0x33, 0),
            (0x2d, 1),
            (0x2b, 1),
            (0x1c, 1),
            (0x0f, 1),
            (0x41, 1),
        ] {
            let n = PASSED.lock().unwrap().len();
            assert_eq!(push(&mut exec, &[cmd, id, 0x4000_0000, 0x80, 0]), (0x1234, n + 1), "cmd {cmd:#x} se {id}");
        }
        assert_eq!(stats(), after, "nothing else is counted");

        // the window has ended: one asked three updates ago does not cover the update the game is in, so the
        // cursor sound is the original's again (the first tap of the player's next move)
        ask_quiet(3);
        let n = PASSED.lock().unwrap().len();
        assert_eq!(push(&mut exec, &[0x33, 1, 0x4000_0000, 0x80, 0]), (0x1234, n + 1));
        assert_eq!(stats().0, after.0 + 1);

        // the airship's own cursor SE goes the same way: counted, and dropped in a window only
        let n = PASSED.lock().unwrap().len();
        assert_eq!(push(&mut exec, &[0x33, 0x47, 0x4000_0000, 0x80, 0]), (0x1234, n + 1));
        assert_eq!(stats().0, after.0 + 2);
        ask_quiet(0);
        assert_eq!(push(&mut exec, &[0x33, 0x47, 0x4000_0000, 0x80, 0]), (0, n + 1));
        assert_eq!(stats().1, after.1 + 1);

        // a call with no words at all: the original's, and the hook does not read past the stack
        let n = PASSED.lock().unwrap().len();
        assert_eq!(push(&mut exec, &[]), (0x1234, n + 1));
        reset();
    }

    #[test]
    fn the_trace_level_is_off_unless_asked_for() {
        assert_eq!(level_of("", false), 0);
        assert_eq!(level_of("0", false), 0);
        assert_eq!(level_of("yes", false), 0);
        assert_eq!(level_of("1", false), 1);
        assert_eq!(level_of("", true), 1, "the player's --cursor-sound-trace");
        assert_eq!(level_of("all", false), 2);
        assert_eq!(level_of("all", true), 2);
    }

    #[test]
    fn threads_ask_and_judge_the_one_window_at_once() {
        // The window is one for the whole game: the Unity thread asks while the game's thread judges. Every ask
        // is counted and nothing deadlocks or panics under contention (the mutex is shared, never held across
        // the original's call).
        let _held = hold_window();
        reset();
        let before = stats().2;
        const THREADS: u64 = 8;
        const EACH: u64 = 4_000;
        let handles: Vec<_> = (0..THREADS)
            .map(|t| {
                std::thread::spawn(move || {
                    let mut drops = 0u64;
                    for i in 0..EACH {
                        if t % 2 == 0 {
                            ask_quiet(1_000 + i as u32);
                        } else {
                            let window = WINDOW
                                .lock()
                                .unwrap_or_else(std::sync::PoisonError::into_inner);
                            if decide(0x33, CURSOR_SE, &window, 1_000 + i as u32).eq(&Decision::Drop) {
                                drops += 1;
                            }
                            assert_eq!(decide(0x33, 7, &window, 0), Decision::Other);
                        }
                        let _ = stats();
                    }
                    drops
                })
            })
            .collect();
        for handle in handles {
            handle.join().expect("no panic under contention");
        }
        assert!(stats().2 >= before + THREADS / 2 * EACH, "every window asked is counted");
    }
}
