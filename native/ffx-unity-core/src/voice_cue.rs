//! Lane B510 (voice-line-missing): a voice line whose window closes before its start.
//!
//! A script stands a voiced line by (`Native_VoiceStandby_End`: the game reads the line and keeps it on standby,
//! unless a line is on standby already), opens the line's window, and starts the line once the window shows its
//! text (`Native_VoiceStart_End`). Above x1 the window can close in that gap: in hiku08 at x2 and x4 Lulu's
//! "Well? Let's go!" was open for one tick and closing the next. The script then waits for the next window that
//! shows text and starts its line there: Lulu's line played under Cid's subtitle, Cid's own cue was never read
//! (the standby slot was still Lulu's) and the line started twice.
//!
//! The guard keeps what the game's rule assumes: one line on standby, started under its own window.
//! * A standby by worker `w` is bound to the first window `w` opens right after it ([`BIND_TICKS`]).
//! * When that window is closing or closed before the start (checked each game tick by
//!   [`on_run_ctrl_workers`]), the line is released: it was skipped. [`on_is_standby_voice`] then answers
//!   "nothing on standby", so the next `VoiceStandby_End` reads its own line instead of being ignored.
//! * The released line's worker still reaches `VoiceStart_End` late, when another window shows text. If
//!   another line was prepared since, that start is made silent ([`on_start_stream`]): the native's own
//!   bookkeeping runs (the worker waits for the line now playing), the engine's start does not (no second
//!   start, no line under another's subtitle). Without a new line the start is the game's own: the line is
//!   still loaded and plays late, as before.
//!
//! Nothing here names a character, a line or a scene: the rule is the same at every speed and in every
//! event. Only the `_End` natives are tracked; the poll variants (`Native_VoiceStandby`, `Native_VoiceStart`)
//! go through the voice sync instead.
//!
//! The decisions are [`Guard`]'s, with no guest memory, so they are unit-tested; the hooks only read the
//! windows and carry them out.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, MutexGuard};

use ffx_bridge::Mem;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

const NATIVE_VOICE_STANDBY_END: u32 = 0x0085_d360;
const NATIVE_VOICE_START_END: u32 = 0x0085_de80;
const NATIVE_MSG_OPEN: u32 = 0x0085_8b50;
const TK_SND_IS_STANDBY_VOICE: u32 = 0x0088_7b20;
const SND_STANDBY_STREAM: u32 = 0x0088_7570;
const SND_START_STREAM2: u32 = 0x0088_7690;
const TK_INIT_SCENE: u32 = 0x0088_e070;
const ATEL_RUN_CTRL_WORKERS: u32 = 0x0086_7950;
const ATEL_BANK: u32 = 0x0132_6b82;
const ATEL_MSG_WINDOWS: u32 = 0x0132_6d70;
const ATEL_MSG_STRIDE: u32 = 0x2c;
const WINDOWS: u8 = 8;

/// A line's window opens this few ticks after its standby (`WaitFrames 5` between the two in hiku08).
pub const BIND_TICKS: u32 = 30;
/// A released line's late start is expected within this many ticks (hiku08: 325 at x2); then the worker is
/// taken to be gone, and a worker with the same address later is a new one.
pub const STALE_TICKS: u32 = 1800;

/// The Atel window's state (`+0x14`): 1 opening, 2 open, 3 closing, 0 closed.
const ATEL_STATE_OPENING: u16 = 1;
const ATEL_STATE_OPEN: u16 = 2;

/// What a `VoiceStart_End` does.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Start {
    /// The game's own start.
    Run,
    /// The native's bookkeeping without the engine's start.
    Silent,
}

/// A line on standby, not started yet.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Cue {
    /// The ctrl work that stood the line by (`w` of the natives).
    pub worker: u32,
    /// The window that worker opened for it, once it did.
    pub window: Option<u8>,
    /// The update of the standby.
    pub at: u32,
    /// The window closed before the start: the line was skipped.
    pub released: bool,
}

/// A released line whose worker has not reached its start yet.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Stale {
    pub worker: u32,
    /// Another line was prepared since: the late start must not start it.
    pub displaced: bool,
    pub at: u32,
}

#[derive(Debug, Default, PartialEq, Eq)]
pub struct Guard {
    pub cue: Option<Cue>,
    pub stale: Option<Stale>,
}

impl Guard {
    /// A worker stood a line by (`w`, at `tick`); the game read it.
    pub fn prepared(&mut self, worker: u32, tick: u32) {
        if let Some(stale) = self.stale {
            if stale.worker == worker {
                // The same worker stood a new line by: the start it is waiting for is that line's own.
                self.stale = None;
            } else {
                self.stale = Some(Stale {
                    displaced: true,
                    ..stale
                });
            }
        }
        self.cue = Some(Cue {
            worker,
            window: None,
            at: tick,
            released: false,
        });
    }

    /// The worker opened window `win` at `tick`: bound to its standby, if that is what the window is for.
    pub fn open(&mut self, worker: u32, win: u8, tick: u32) -> bool {
        match self.cue {
            Some(c)
                if !c.released
                    && c.worker == worker
                    && c.window.is_none()
                    && tick.wrapping_sub(c.at) <= BIND_TICKS =>
            {
                self.cue = Some(Cue {
                    window: Some(win),
                    ..c
                });
                true
            }
            _ => false,
        }
    }

    /// One game tick at `now`: `state` is a window's Atel state. True when a line was released now.
    #[must_use]
    pub fn tick(&mut self, now: u32, state: impl Fn(u8) -> u16) -> bool {
        self.expire(now);
        let Some(c) = self.cue else {
            return false;
        };
        let Some(win) = c.window else {
            return false;
        };
        if c.released || matches!(state(win), ATEL_STATE_OPENING | ATEL_STATE_OPEN) {
            return false;
        }
        self.cue = Some(Cue {
            released: true,
            ..c
        });
        self.stale = Some(Stale {
            worker: c.worker,
            displaced: false,
            at: now,
        });
        true
    }

    /// Whether the game is to be told that nothing is on standby (the line there was released).
    #[must_use]
    pub fn bypass(&self) -> bool {
        self.cue.is_some_and(|c| c.released)
    }

    /// What the worker's `VoiceStart_End` does.
    pub fn start(&mut self, worker: u32) -> Start {
        let mut silent = false;
        match self.stale {
            Some(stale) if stale.worker == worker => {
                self.stale = None;
                silent = stale.displaced;
            }
            _ => {}
        }
        if !silent {
            // The line on standby is started now, by whoever asks: it is no longer the cue's.
            self.cue = None;
        }
        if silent {
            Start::Silent
        } else {
            Start::Run
        }
    }

    /// A late start that never came is forgotten ([`STALE_TICKS`]): a worker with that address later is a new one.
    fn expire(&mut self, now: u32) {
        if self.stale.is_some_and(|s| now.wrapping_sub(s.at) > STALE_TICKS) {
            self.stale = None;
        }
    }

    /// A new scene: every worker and window of the old one is gone.
    pub fn reset(&mut self) {
        *self = Guard::default();
    }
}

static GUARD: Mutex<Guard> = Mutex::new(Guard {
    cue: None,
    stale: None,
});
/// Set around a silent start: the engine's start is refused.
static SILENT: AtomicBool = AtomicBool::new(false);
/// Set while the engine reads a line inside `Native_VoiceStandby_End`.
static PREPARED: AtomicBool = AtomicBool::new(false);

fn lock() -> MutexGuard<'static, Guard> {
    GUARD.lock().unwrap_or_else(std::sync::PoisonError::into_inner)
}

fn note(what: &str) {
    eprintln!("ffxu voice-cue: {what}");
}

fn updates() -> u32 {
    crate::media::updates()
}

/// `Native_VoiceStandby_End`: which line the standby holds afterwards is the game's rule; the guard only
/// learns that a worker prepared a line.
fn on_standby_end(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !e.is_main() {
        return next.call(e, args);
    }
    let worker = args.arg(Conv::Cdecl, 0);
    let tick = updates();
    PREPARED.store(false, Ordering::Relaxed);
    let ret = next.call(e, args);
    if PREPARED.swap(false, Ordering::Relaxed) {
        lock().prepared(worker, tick);
    }
    ret
}

/// `SndStandbyStream`: the engine reads a line onto the standby.
fn on_standby_stream(e: &mut Exec, args: &Args, next: Next) -> Ret {
    PREPARED.store(true, Ordering::Relaxed);
    next.call(e, args)
}

/// `TkSndIsStandbyVoice`: nothing, while the standby holds a released line.
fn on_is_standby_voice(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() && lock().bypass() {
        note("standby released: the next line is read");
        return Ret::eax(0);
    }
    next.call(e, args)
}

/// `Native_MsgOpen`: the window the worker opened now is bound to its standby.
fn on_msg_open(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let track = e.is_main() && lock().cue.is_some_and(|c| !c.released && c.window.is_none());
    let before = if track { window_states(e) } else { [0; 8] };
    let ret = next.call(e, args);
    if track {
        let after = window_states(e);
        let worker = args.arg(Conv::Cdecl, 0);
        let tick = updates();
        let mut guard = lock();
        for win in 0..WINDOWS {
            if after[usize::from(win)] == ATEL_STATE_OPENING && before[usize::from(win)] != ATEL_STATE_OPENING {
                guard.open(worker, win, tick);
            }
        }
    }
    ret
}

/// `SndStartStream2`: refused during a silent start.
fn on_start_stream(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if SILENT.load(Ordering::Relaxed) {
        return Ret::eax(0);
    }
    next.call(e, args)
}

/// `Native_VoiceStart_End`: the game's start, unless this worker's line was released and another took its place.
fn on_start_end(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !e.is_main() {
        return next.call(e, args);
    }
    let start = lock().start(args.arg(Conv::Cdecl, 0));
    let silent = start == Start::Silent;
    SILENT.store(silent, Ordering::Relaxed);
    let ret = next.call(e, args);
    SILENT.store(false, Ordering::Relaxed);
    if silent {
        note("late start made silent: its line was released and another is on the standby");
    }
    ret
}

/// `AtelRunCtrlWorkers`, once per game tick: a bound window that is closing or closed releases its line.
fn on_run_ctrl_workers(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if e.is_main() && args.arg(Conv::Cdecl, 1) != 0 {
        let tick = updates();
        let mut guard = lock();
        // A window whose memory is not mapped counts as open: nothing is released on a missing read.
        if guard.tick(tick, |win| window_state(e, win).unwrap_or(ATEL_STATE_OPEN)) {
            note("window closed before its voice: the line is released");
        }
    }
    ret
}

/// `TkInitScene`: a new scene.
fn on_init_scene(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if e.is_main() {
        lock().reset();
    }
    ret
}

/// The states of the bank's message windows (0 where the memory is not mapped).
fn window_states(e: &Exec) -> [u16; 8] {
    let mut states = [0; 8];
    for win in 0..WINDOWS {
        states[usize::from(win)] = window_state(e, win).unwrap_or(0);
    }
    states
}

fn window_state(e: &Exec, win: u8) -> Option<u16> {
    let bank = u32::try_from(e.mem().read::<i8>(ATEL_BANK).clamp(0, 1)).unwrap_or(0);
    let at = ATEL_MSG_WINDOWS + (bank * u32::from(WINDOWS) + u32::from(win.min(WINDOWS - 1))) * ATEL_MSG_STRIDE;
    if !e.shared().arena().is_mapped(at + 0x14, 2) {
        return None;
    }
    Some(e.mem().read::<u16>(at + 0x14))
}

pub fn register(table: &mut Table) {
    for (at, hook) in [
        (NATIVE_VOICE_STANDBY_END, Link::Rust(on_standby_end)),
        (NATIVE_VOICE_START_END, Link::Rust(on_start_end)),
        (NATIVE_MSG_OPEN, Link::Rust(on_msg_open)),
        (TK_SND_IS_STANDBY_VOICE, Link::Rust(on_is_standby_voice)),
        (SND_STANDBY_STREAM, Link::Rust(on_standby_stream)),
        (SND_START_STREAM2, Link::Rust(on_start_stream)),
        (ATEL_RUN_CTRL_WORKERS, Link::Rust(on_run_ctrl_workers)),
        (TK_INIT_SCENE, Link::Rust(on_init_scene)),
    ] {
        if !table.chain(at, hook) {
            note(&format!("no port at {at:#x}: the voice cue guard is off for it"));
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const OWNER: u32 = 0x100;
    const OTHER: u32 = 0x200;
    const WIN: u8 = 0;
    const OPENING: u16 = 1;
    const OPEN: u16 = 2;
    const CLOSING: u16 = 3;
    const CLOSED: u16 = 0;

    fn shown(_: u8) -> u16 {
        OPEN
    }

    fn gone(_: u8) -> u16 {
        CLOSING
    }

    #[test]
    fn a_line_whose_window_closes_before_its_start_is_released_and_its_late_start_is_silent() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(g.open(OWNER, WIN, 106));
        assert!(!g.bypass());
        assert!(!g.tick(107, shown));
        assert!(g.tick(108, gone), "the window closed before the start: the line is released");
        assert!(g.bypass(), "the next standby must not be ignored");
        // the next line's standby is read and started under its own window
        g.prepared(OTHER, 300);
        assert!(!g.bypass());
        assert!(g.open(OTHER, WIN, 306));
        assert!(!g.tick(307, shown));
        assert_eq!(g.start(OTHER), Start::Run);
        // the released line's worker reaches its start late, under the other's window
        assert_eq!(g.start(OWNER), Start::Silent);
        // and the next line of either worker is a normal one
        g.prepared(OWNER, 400);
        assert!(g.open(OWNER, WIN, 406));
        assert!(!g.tick(407, shown));
        assert_eq!(g.start(OWNER), Start::Run);
        assert!(!g.bypass());
    }

    #[test]
    fn the_release_does_not_depend_on_how_long_the_window_stayed() {
        // x1 to x8: the same ticks, only fewer real frames between them
        for open_ticks in 1..=6u32 {
            let mut g = Guard::default();
            g.prepared(OWNER, 100);
            assert!(g.open(OWNER, WIN, 106));
            for tick in 107..106 + open_ticks {
                assert!(!g.tick(tick, shown), "open at {tick}");
                assert!(!g.bypass());
            }
            assert!(g.tick(106 + open_ticks, gone), "closed after {open_ticks} ticks");
            assert!(g.bypass());
            g.prepared(OTHER, 500);
            assert!(!g.bypass());
            assert_eq!(g.start(OTHER), Start::Run);
            assert_eq!(g.start(OWNER), Start::Silent);
        }
    }

    #[test]
    fn a_window_closed_while_it_was_still_opening_releases_too() {
        for state in [CLOSED, CLOSING, 4] {
            let mut g = Guard::default();
            g.prepared(OWNER, 100);
            assert!(g.open(OWNER, WIN, 103));
            let closing = |_: u8| state;
            assert!(g.tick(104, closing));
            assert!(g.bypass());
        }
    }

    #[test]
    fn a_line_that_starts_in_its_window_is_never_released() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(g.open(OWNER, WIN, 106));
        assert!(!g.tick(107, |_: u8| OPENING));
        assert!(!g.tick(108, shown));
        assert!(!g.tick(109, shown));
        assert_eq!(g.start(OWNER), Start::Run);
        // its window closes afterwards, as every window does
        assert!(!g.tick(400, gone));
        assert!(!g.bypass());
    }

    #[test]
    fn a_window_another_worker_opens_does_not_bind() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(!g.open(OTHER, WIN, 106));
        assert!(!g.tick(107, gone));
        assert!(!g.bypass());
        assert_eq!(g.start(OWNER), Start::Run);
    }

    #[test]
    fn a_window_opened_long_after_the_standby_does_not_bind() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(!g.open(OWNER, WIN, 100 + BIND_TICKS + 1));
        assert!(!g.tick(100 + BIND_TICKS + 2, gone));
        assert!(!g.bypass());
    }

    #[test]
    fn a_second_window_of_the_same_worker_does_not_rebind() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(g.open(OWNER, WIN, 106));
        assert!(!g.open(OWNER, 1, 110));
        // window 1 closes: the line's window (0) is still open
        assert!(!g.tick(111, |win| if win == 1 { CLOSING } else { OPEN }));
        assert_eq!(g.start(OWNER), Start::Run);
    }

    #[test]
    fn without_a_new_line_the_released_line_starts_as_the_game_would() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(g.open(OWNER, WIN, 106));
        assert!(g.tick(108, gone));
        assert!(g.bypass());
        // nobody stood another line by: the released one is still loaded, and its late start is the game's
        assert_eq!(g.start(OWNER), Start::Run);
        assert!(!g.bypass());
    }

    #[test]
    fn the_released_worker_new_line_is_not_made_silent() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(g.open(OWNER, WIN, 106));
        assert!(g.tick(108, gone));
        g.prepared(OWNER, 200);
        assert!(g.open(OWNER, WIN, 206));
        assert_eq!(g.start(OWNER), Start::Run, "the same worker stood a new line by: this start is its own");
    }

    #[test]
    fn a_late_start_that_never_comes_expires() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(g.open(OWNER, WIN, 106));
        assert!(g.tick(108, gone));
        g.prepared(OTHER, 500);
        assert_eq!(g.start(OTHER), Start::Run);
        assert!(!g.tick(108 + STALE_TICKS + 1, gone));
        // long after: a worker with this address is a new one, and its starts are its own
        assert_eq!(g.start(OWNER), Start::Run);
    }

    #[test]
    fn a_new_scene_forgets_every_line() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(g.open(OWNER, WIN, 106));
        assert!(g.tick(108, gone));
        g.reset();
        assert!(!g.bypass());
        assert_eq!(g.start(OWNER), Start::Run);
    }

    #[test]
    fn an_untracked_start_is_the_games() {
        let mut g = Guard::default();
        assert_eq!(g.start(OWNER), Start::Run);
        g.prepared(OWNER, 100);
        // another worker starts while the line is live: the game's own behaviour
        assert_eq!(g.start(OTHER), Start::Run);
    }
}
