//! Lane B510 (voice-line-missing): a voice line whose window closes before its start.
//!
//! A script stands a voiced line by (`Native_VoiceStandby_End`: the game reads the line and keeps it on standby,
//! unless a line is on standby already), opens the line's window, and starts the line once the window shows its
//! text (`Native_VoiceStart_End`). Above x1 the window can close in that gap: in hiku08 at x2 and x4 Lulu's
//! "Well? Let's go!" was open for one tick and closing the next. The script then waits for the next window that
//! shows text and starts its line there: Lulu's line played under Cid's subtitle, Cid's own cue was never read
//! (the standby slot was still Lulu's) and the line started twice.
//!
//! The guard keeps what the game's rule assumes: one line on standby, each started once, under its own
//! window.
//! * A line read onto the standby ([`on_standby_stream`]: `Voice_Prepare`) is the cue of the script that
//!   stood it by, bound to the first window that script opens right after it ([`on_clamp_choices`],
//!   [`BIND_TICKS`]).
//! * When that window is closing or closed before the start (each game tick in [`on_run_ctrl_workers`], and
//!   at every start), the line is released: it was skipped, and its script owes a late start
//!   ([`Guard::ghosts`]). [`on_is_standby_voice`] then answers "nothing on standby", so the next
//!   `VoiceStandby_End` reads its own line instead of being ignored.
//! * A released line's script still reaches `VoiceStart_End` late, when a window shows text again. That
//!   start is silent ([`on_start_stream`]): the native's own bookkeeping runs, the engine's start does not,
//!   whatever is on standby then. The next line's own start is the game's, once: a start while a fresh line
//!   is on standby is taken for that line's (in hiku08 the two come in one update, and which is which
//!   cannot be told), any later one before the next standby is the released line's.
//! * A late start that does not come is forgotten: [`QUIET_TICKS`] after its window showed text without
//!   one, or [`STALE_TICKS`] after the release.
//!
//! Nothing here names a character, a line or a scene: the rule is the same at every speed and in every
//! event. Only the `_End` natives are tracked; the poll variants (`Native_VoiceStandby`, `Native_VoiceStart`)
//! go through the voice sync instead.
//!
//! The hooks sit on what the natives call ([`SEAMS`]: `TkSndIsStandbyVoice`, `Voice_Prepare`,
//! `SndStartStream2` and `Msg_ClampChoices` go through the host's table), never on a native's entry: the
//! script VM calls a ported native's Rust version straight (`ffx-script`'s `bridge::run::call_int`), so the
//! first two builds' hooks on the entries were chained and never ran. The natives get the one message
//! worker as `w` but do not hand it on, so what a hook can read is the control work ([`worker`]:
//! `AtelGetCurCtrlWork`): every message worker of an event shares it (in hiku08 Lulu's and Cid's lines are
//! both `0x1325ba0`), and a later event reuses its address. That is why a line is told from a released
//! line's late start by what is on standby, not by who asks: the third build matched the worker, and the
//! same address cleared the released line.
//!
//! The decisions are [`Guard`]'s, with no guest memory, so they are unit-tested; the hooks only read the
//! context and the windows and carry them out. With `FFXU_VOICE_LOG=1` (`--voice-log`) the hooks note what
//! they saw, as `ffxu voice-cue:` lines in the player log.

use std::sync::atomic::{AtomicBool, AtomicU32, Ordering};
use std::sync::{Mutex, MutexGuard, OnceLock};

use ffx_bridge::Mem;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

const TK_SND_IS_STANDBY_VOICE: u32 = 0x0088_7b20;
const SND_STANDBY_STREAM: u32 = 0x0088_7570;
const SND_START_STREAM2: u32 = 0x0088_7690;
/// `Msg_ClampChoices`: the one call `Native_MsgOpen` makes once the window's state is "opening".
const MSG_CLAMP_CHOICES: u32 = 0x0087_1210;
const TK_INIT_SCENE: u32 = 0x0088_e070;
const ATEL_RUN_CTRL_WORKERS: u32 = 0x0086_7950;
const ATEL_CONTEXT: u32 = 0x0132_6b28;
const ATEL_BANK: u32 = 0x0132_6b82;
const ATEL_MSG_WINDOWS: u32 = 0x0132_6d70;
const ATEL_MSG_STRIDE: u32 = 0x2c;
const WINDOWS: u8 = 8;
/// What the guard hooks: what the voice natives and `Native_MsgOpen` call through the host, the tick and
/// the scene start. Not the natives' entries (`0x0085_d360`, `0x0085_de80`, `0x0085_8b50`): the script VM
/// calls a ported native's Rust version straight, so a hook chained on an entry never runs.
const SEAMS: [u32; 6] = [
    TK_SND_IS_STANDBY_VOICE,
    SND_STANDBY_STREAM,
    SND_START_STREAM2,
    MSG_CLAMP_CHOICES,
    ATEL_RUN_CTRL_WORKERS,
    TK_INIT_SCENE,
];
/// Their hooks, in the same order.
const HOOKS: [fn(&mut Exec, &Args, Next) -> Ret; SEAMS.len()] = [
    on_is_standby_voice,
    on_standby_stream,
    on_start_stream,
    on_clamp_choices,
    on_run_ctrl_workers,
    on_init_scene,
];

/// A line's window opens this few ticks after its standby (`WaitFrames 5` between the two in hiku08).
pub const BIND_TICKS: u32 = 30;
/// A released line's late start comes as soon as its window shows text again. Shown this many ticks
/// without one, the script is gone (hiku08: the start came 2 ticks after the window opened, at x2).
pub const QUIET_TICKS: u32 = 30;
/// A late start that has not come this long after the release is not coming: a script with that address
/// later is a new one.
pub const STALE_TICKS: u32 = 1800;
/// The released lines whose late start is still owed, at most.
const GHOSTS: usize = 4;

/// A line whose script opened no window this many ticks after its standby is not watched (a voice without a
/// subtitle); said once per line.
const UNBOUND_TICKS: u32 = 60;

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

/// A line on standby.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Cue {
    /// The control work whose script stood the line by (`AtelGetCurCtrlWork`). Every message worker of an
    /// event shares it: it names the event's script, not the one worker.
    pub worker: u32,
    /// The window a worker of that script opened for the line, once one did.
    pub window: Option<u8>,
    /// The update of the standby.
    pub at: u32,
    /// The line's window closed before the start: the line was skipped, and the standby answers "none".
    pub released: bool,
    /// The engine was told to start the line.
    pub started: bool,
}

/// A released line whose script still owes a start: it comes when a window shows text again, and must not
/// play.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Ghost {
    pub worker: u32,
    /// The window the line had, once known: its start comes when it shows text again.
    pub window: Option<u8>,
    pub at: u32,
    /// Since when that window has been open without the start.
    open_since: Option<u32>,
}

#[derive(Debug, Default, PartialEq, Eq)]
pub struct Guard {
    pub cue: Option<Cue>,
    /// The late starts still owed, oldest first.
    pub ghosts: [Option<Ghost>; GHOSTS],
}

impl Guard {
    /// A script stood a line by (control work `worker`, at `tick`); the game read it.
    pub fn prepared(&mut self, worker: u32, tick: u32) {
        self.cue = Some(Cue {
            worker,
            window: None,
            at: tick,
            released: false,
            started: false,
        });
    }

    /// The script opened window `win` at `tick`: bound to its standby, if that is what the window is for.
    pub fn open(&mut self, worker: u32, win: u8, tick: u32) -> bool {
        match self.cue {
            Some(c)
                if !c.released
                    && !c.started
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
        let released = self.release(now, &state);
        self.settle(now, &state);
        released
    }

    /// Releases a line whose window is closing or closed before its start; true when one was released now.
    /// Its script owes a late start from now on.
    fn release(&mut self, now: u32, state: &impl Fn(u8) -> u16) -> bool {
        let Some(c) = self.cue else {
            return false;
        };
        let Some(win) = c.window else {
            return false;
        };
        if c.released
            || c.started
            || matches!(state(win), ATEL_STATE_OPENING | ATEL_STATE_OPEN)
        {
            return false;
        }
        self.cue = Some(Cue {
            released: true,
            ..c
        });
        let ghost = Ghost {
            worker: c.worker,
            window: Some(win),
            at: now,
            open_since: None,
        };
        match self.ghosts.iter_mut().find(|g| g.is_none()) {
            Some(slot) => *slot = Some(ghost),
            None => {
                // Every slot is owed: the oldest is the least likely to come.
                self.ghosts.rotate_left(1);
                if let Some(last) = self.ghosts.last_mut() {
                    *last = Some(ghost);
                }
            }
        }
        true
    }

    /// Forgets the late starts that cannot come any more ([`STALE_TICKS`]) or did not ([`QUIET_TICKS`] of
    /// their window shown without one).
    fn settle(&mut self, now: u32, state: &impl Fn(u8) -> u16) {
        for i in 0..self.ghosts.len() {
            let Some(g) = self.ghosts[i] else {
                continue;
            };
            let open = g.window.is_some_and(|win| state(win) == ATEL_STATE_OPEN);
            let open_since = if open { g.open_since.or(Some(now)) } else { None };
            let gone = now.wrapping_sub(g.at) > STALE_TICKS
                || open_since.is_some_and(|t| now.wrapping_sub(t) >= QUIET_TICKS);
            self.ghosts[i] = (!gone).then_some(Ghost { open_since, ..g });
        }
    }

    /// Whether the game is to be told that nothing is on standby (the line there was released).
    #[must_use]
    pub fn bypass(&self) -> bool {
        self.cue.is_some_and(|c| c.released)
    }

    /// What a script's (control work `worker`) `VoiceStart_End` does at `now`; `state` is a window's Atel
    /// state.
    pub fn start(&mut self, worker: u32, now: u32, state: impl Fn(u8) -> u16) -> Start {
        self.release(now, &state);
        self.settle(now, &state);
        // A line whose window was not seen is its script's own start only while no window shows text:
        // a released line's start comes with text, and would start this line under it.
        let text_shown = (0..WINDOWS).any(|win| state(win) == ATEL_STATE_OPEN);
        let owed = self.cue.is_some_and(|c| {
            !c.released && !c.started && c.worker == worker && (c.window.is_some() || !text_shown)
        });
        if owed {
            if let Some(c) = self.cue.as_mut() {
                c.started = true;
            }
            return Start::Run;
        }
        let late = self
            .ghosts
            .iter()
            .position(|g| g.as_ref().is_some_and(|g| g.worker == worker));
        if let Some(i) = late {
            self.ghosts[i] = None;
            return Start::Silent;
        }
        Start::Run
    }

    /// A new scene: every worker and window of the old one is gone.
    pub fn reset(&mut self) {
        *self = Guard::default();
    }
}

static GUARD: Mutex<Guard> = Mutex::new(Guard {
    cue: None,
    ghosts: [None; GHOSTS],
});
/// The standby tick of the last line said to have opened no window.
static UNBOUND_NOTED: AtomicU32 = AtomicU32::new(u32::MAX);
/// Set while the standby has just been asked about: the next line read is `Native_VoiceStandby_End`'s own.
static ASKED: AtomicBool = AtomicBool::new(false);

fn lock() -> MutexGuard<'static, Guard> {
    GUARD.lock().unwrap_or_else(std::sync::PoisonError::into_inner)
}

/// Whether the hooks note what they see (`FFXU_VOICE_LOG=1`, which `--voice-log` sets); read once.
#[must_use]
fn notes_on() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var("FFXU_VOICE_LOG").is_ok_and(|value| value == "1"))
}

fn note(what: &str) {
    if notes_on() {
        eprintln!("ffxu voice-cue: {what}");
    }
}

fn updates() -> u32 {
    crate::media::updates()
}

/// The worker whose code runs: the script context (`AtelGetCurCtrlWork`, `0x0086_aff0`). A native's own
/// arguments are the script's (a voice id, a window number): they name no worker.
fn worker(e: &Exec) -> u32 {
    e.mem().read::<u32>(ATEL_CONTEXT)
}

/// The window `Native_MsgOpen` opens, from the first word it hands `Msg_ClampChoices`: the port passes the
/// window's message work, the original its number. Either names one of the two banks' windows, or neither.
#[must_use]
fn window_of(work: u32) -> Option<u8> {
    const BANKS: u32 = 2;
    let last = ATEL_MSG_WINDOWS + BANKS * u32::from(WINDOWS) * ATEL_MSG_STRIDE;
    if (ATEL_MSG_WINDOWS..last).contains(&work) && (work - ATEL_MSG_WINDOWS).is_multiple_of(ATEL_MSG_STRIDE) {
        let n = (work - ATEL_MSG_WINDOWS) / ATEL_MSG_STRIDE;
        return u8::try_from(n % u32::from(WINDOWS)).ok();
    }
    u8::try_from(work).ok().filter(|win| *win < WINDOWS)
}

/// `TkSndIsStandbyVoice`: `Native_VoiceStandby_End` asks it first and reads a line only when told "none"
/// (`AtelExecSoftWareReset` asks it every tick too). While the standby holds a released line the answer is
/// "none", so that the native reads the new line over it. The answer marks the next line read as that
/// native's.
fn on_is_standby_voice(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !e.is_main() {
        return next.call(e, args);
    }
    ASKED.store(true, Ordering::Relaxed);
    if lock().bypass() {
        return Ret::eax(0);
    }
    next.call(e, args)
}

/// `Voice_Prepare(voice)`: the engine reads a line onto the standby. Right after the question above it is
/// `Native_VoiceStandby_End`'s one call: the script that ran stood a line by, which is the cue. The other
/// natives that read a line (`Native_c010_StreamStandby`, the battle's `7064`) start it another way and are
/// not watched.
fn on_standby_stream(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !e.is_main() {
        return next.call(e, args);
    }
    let worker = worker(e);
    let tick = updates();
    let ret = next.call(e, args);
    if ASKED.swap(false, Ordering::Relaxed) {
        lock().prepared(worker, tick);
        note(&format!("u{tick}: worker {worker:#x} stood a line by"));
    } else {
        note(&format!(
            "u{tick}: worker {worker:#x} stood a line by through another native: not watched"
        ));
    }
    ret
}

/// `SndStartStream2`: the engine's start of the standby line, `Native_VoiceStart_End`'s one call
/// ([`Guard::start`]). A released line's late start is refused; the native's bookkeeping goes on.
fn on_start_stream(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !e.is_main() {
        return next.call(e, args);
    }
    let worker = worker(e);
    let tick = updates();
    // A window whose memory is not mapped counts as open: nothing is released on a missing read.
    let state = |win: u8| window_state(e, win).unwrap_or(ATEL_STATE_OPEN);
    let mut guard = lock();
    // The lock is let go before the engine's call: that may ask the standby again.
    let (start, own) = {
        let start = guard.start(worker, tick, state);
        let own = guard
            .cue
            .is_some_and(|c| c.started && !c.released && c.worker == worker);
        (start, own)
    };
    drop(guard);
    if start == Start::Silent {
        note(&format!(
            "u{tick}: worker {worker:#x} starts late: its line was released, so the engine's start is refused"
        ));
        return Ret::eax(0);
    }
    note(&format!(
        "u{tick}: worker {worker:#x} starts the standby line{}",
        if own { "" } else { " (no fresh line of its own)" }
    ));
    next.call(e, args)
}

/// `Msg_ClampChoices`: `Native_MsgOpen`'s first call, made once the window's state is "opening". While a
/// standby has no window yet, the window its script opens now is bound to the line ([`Guard::open`]).
fn on_clamp_choices(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let watch = e.is_main()
        && lock()
            .cue
            .is_some_and(|c| !c.released && !c.started && c.window.is_none());
    let worker = if watch { worker(e) } else { 0 };
    let ret = next.call(e, args);
    if watch {
        let work = args.arg(Conv::Cdecl, 0);
        if let Some(win) = window_of(work) {
            let tick = updates();
            let bound = lock().open(worker, win, tick);
            note(&format!(
                "u{tick}: worker {worker:#x} opened window {win}{}",
                if bound { ": bound to its standby" } else { "" }
            ));
        }
    }
    ret
}

/// `AtelRunCtrlWorkers`, once per game tick: a bound window that is closing or closed releases its line;
/// a late start that cannot come any more is forgotten.
fn on_run_ctrl_workers(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if e.is_main() && args.arg(Conv::Cdecl, 1) != 0 {
        let tick = updates();
        let mut guard = lock();
        let owed = guard.ghosts;
        // A window whose memory is not mapped counts as open: nothing is released on a missing read.
        let state = |win: u8| window_state(e, win).unwrap_or(ATEL_STATE_OPEN);
        if guard.tick(tick, state) {
            if let Some(c) = guard.cue {
                let win = c.window.unwrap_or(WINDOWS); // 8: none
                let at = c.window.and_then(|win| window_state(e, win)).unwrap_or(0);
                note(&format!(
                    "u{tick}: window {win} of worker {:#x} is {at} before its line started (stood by u{}): released, and the standby answers \"none\" until another line is stood by",
                    c.worker, c.at
                ));
            }
        } else if let Some(c) = guard.cue {
            // Said once per line: a script that opens no window (a line without a subtitle) is not watched.
            if c.window.is_none()
                && !c.released
                && tick.wrapping_sub(c.at) > UNBOUND_TICKS
                && UNBOUND_NOTED.swap(c.at, Ordering::Relaxed) != c.at
            {
                note(&format!(
                    "u{tick}: worker {:#x} opened no window since its standby (u{}): not watched",
                    c.worker, c.at
                ));
            }
        }
        for (was, is) in owed.iter().zip(guard.ghosts.iter()) {
            if was.is_some() && is.is_none() {
                note(&format!("u{tick}: a released line's late start did not come: forgotten"));
            }
        }
        // The question is only good for the tick it was asked in.
        ASKED.store(false, Ordering::Relaxed);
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

fn window_state(e: &Exec, win: u8) -> Option<u16> {
    let bank = u32::try_from(e.mem().read::<i8>(ATEL_BANK).clamp(0, 1)).unwrap_or(0);
    let at = ATEL_MSG_WINDOWS + (bank * u32::from(WINDOWS) + u32::from(win.min(WINDOWS - 1))) * ATEL_MSG_STRIDE;
    if !e.shared().arena().is_mapped(at + 0x14, 2) {
        return None;
    }
    Some(e.mem().read::<u16>(at + 0x14))
}

pub fn register(table: &mut Table) {
    let mut ports = 0_u8;
    for (at, hook) in SEAMS.iter().zip(HOOKS) {
        if table.chain(*at, Link::Rust(hook)) {
            ports += 1;
        } else {
            note(&format!("no port at {at:#x}: the voice cue guard is off for it"));
        }
    }
    note(&format!(
        "guard on: {ports} of {} seams chained",
        SEAMS.len()
    ));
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

    /// A start while the line's window shows text, as the scripts' own starts are.
    fn ask(g: &mut Guard, worker: u32) -> Start {
        g.start(worker, 900, shown)
    }

    /// No seam is a native's own entry: the script VM calls a ported native's Rust version straight
    /// (`ffx-script`'s `bridge::run::call_int`), never through the host's table, so a hook on an entry is
    /// chained and never runs.
    #[test]
    fn no_seam_is_a_native_entry_the_vm_calls_straight() {
        for at in SEAMS {
            assert!(
                ffx_script::vm::bridge::native::find::<ffx_bridge::RawMem>(at).is_none(),
                "{at:#x} is a ported native's entry: a hook there never runs"
            );
        }
    }

    /// The seams are what the voice natives and `Native_MsgOpen` call, the tick and the scene start: a
    /// change here is a change of what the guard can see.
    #[test]
    fn the_seams_are_what_the_voice_natives_and_msg_open_call() {
        assert_eq!(
            SEAMS,
            [
                0x0088_7b20, // TkSndIsStandbyVoice, asked first by Native_VoiceStandby_End
                0x0088_7570, // Voice_Prepare, its one call
                0x0088_7690, // SndStartStream2, Native_VoiceStart_End's one call
                0x0087_1210, // Msg_ClampChoices, Native_MsgOpen's first call
                0x0086_7950, // AtelRunCtrlWorkers, the tick
                0x0088_e070, // TkInitScene
            ]
        );
    }

    /// `Native_MsgOpen` hands `Msg_ClampChoices` the window's message work (the port) or its number (the
    /// original): either names one of the two banks' windows.
    #[test]
    fn the_opening_window_is_named_by_its_work_or_its_number() {
        const BASE: u32 = 0x0132_6d70;
        const SIZE: u32 = 0x2c;
        assert_eq!(window_of(BASE), Some(0));
        assert_eq!(window_of(BASE + SIZE), Some(1));
        assert_eq!(window_of(BASE + 7 * SIZE), Some(7));
        assert_eq!(window_of(BASE + 8 * SIZE), Some(0)); // the other bank
        assert_eq!(window_of(BASE + 15 * SIZE), Some(7));
        assert_eq!(window_of(BASE.wrapping_sub(SIZE)), None);
        assert_eq!(window_of(BASE + 16 * SIZE), None);
        assert_eq!(window_of(BASE + SIZE + 4), None);
        assert_eq!(window_of(3), Some(3));
        assert_eq!(window_of(8), None);
        assert_eq!(window_of(u32::MAX), None);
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
        assert_eq!(g.start(OTHER, 308, shown), Start::Run);
        // the released line's worker reaches its start late, under the other's window
        assert_eq!(g.start(OWNER, 309, shown), Start::Silent);
        // and the next line of either worker is a normal one
        g.prepared(OWNER, 400);
        assert!(g.open(OWNER, WIN, 406));
        assert!(!g.tick(407, shown));
        assert_eq!(ask(&mut g, OWNER), Start::Run);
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
            assert_eq!(ask(&mut g, OTHER), Start::Run);
            assert_eq!(ask(&mut g, OWNER), Start::Silent);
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
        assert_eq!(ask(&mut g, OWNER), Start::Run);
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
        assert_eq!(ask(&mut g, OWNER), Start::Run);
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
        assert_eq!(ask(&mut g, OWNER), Start::Run);
    }

    #[test]
    fn a_released_line_is_never_started_however_it_is_asked() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(g.open(OWNER, WIN, 106));
        assert!(g.tick(108, gone));
        assert!(g.bypass());
        // nobody stood another line by: the released one is still loaded, and its late start is not played
        assert_eq!(ask(&mut g, OWNER), Start::Silent);
        assert!(g.bypass(), "the released line is on the standby until another is read");
        // a start of another control work is not the released line's
        assert_eq!(ask(&mut g, OTHER), Start::Run);
    }

    /// hiku08 at x2, 2026-12-18: Lulu's line and Cid's are two message workers of one control work (both
    /// stand their line by as `0x1325ba0`). Lulu's window closes before her worker's start; Cid's window
    /// showing text lets both workers start in one update.
    #[test]
    fn the_next_line_of_the_same_control_work_starts_once_and_the_late_start_is_silent() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(g.open(OWNER, WIN, 106));
        assert!(g.tick(108, gone));
        g.prepared(OWNER, 200);
        assert!(!g.bypass());
        assert!(g.open(OWNER, WIN, 206));
        assert!(!g.tick(207, shown));
        assert_eq!(g.start(OWNER, 208, shown), Start::Run, "the next line's start");
        assert_eq!(g.start(OWNER, 209, shown), Start::Silent, "the released line's start, in the same update");
        assert!(g.ghosts.iter().all(Option::is_none));
    }

    #[test]
    fn a_late_start_under_another_window_is_silent_before_the_next_line_window_opens() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(g.open(OWNER, WIN, 106));
        assert!(g.tick(108, gone));
        g.prepared(OWNER, 200);
        // another message's window shows text; the next line's own window is not open yet
        assert_eq!(g.start(OWNER, 210, shown), Start::Silent, "this is the released line's start");
        assert!(!g.bypass(), "the next line is still on standby");
        assert!(g.open(OWNER, WIN, 220));
        assert_eq!(g.start(OWNER, 230, shown), Start::Run);
        // a line without a window of its own starts as the game does while no window shows text
        let mut bare = Guard::default();
        bare.prepared(OWNER, 100);
        assert!(bare.open(OWNER, WIN, 106));
        assert!(bare.tick(108, gone));
        bare.prepared(OWNER, 200);
        assert_eq!(bare.start(OWNER, 210, gone), Start::Run);
    }

    #[test]
    fn a_late_start_that_never_comes_is_forgiven_once_its_window_stayed_open() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(g.open(OWNER, WIN, 106));
        assert!(g.tick(108, gone));
        // the next window shows text, and no start comes with it
        for t in 400..400 + QUIET_TICKS {
            assert!(!g.tick(t, shown));
        }
        assert_eq!(g.start(OWNER, 400 + QUIET_TICKS, shown), Start::Run, "that script is gone");
    }

    #[test]
    fn two_released_lines_owe_two_late_starts() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(g.open(OWNER, WIN, 106));
        assert!(g.tick(108, gone));
        g.prepared(OTHER, 200);
        assert!(g.open(OTHER, WIN, 206));
        assert!(g.tick(208, gone));
        g.prepared(OWNER, 300);
        assert!(g.open(OWNER, WIN, 306));
        assert_eq!(ask(&mut g, OWNER), Start::Run, "the third line");
        assert_eq!(ask(&mut g, OTHER), Start::Silent, "the second line's late start");
        assert_eq!(ask(&mut g, OWNER), Start::Silent, "the first line's late start");
        assert!(g.ghosts.iter().all(Option::is_none));
    }

    #[test]
    fn a_late_start_that_never_comes_expires() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(g.open(OWNER, WIN, 106));
        assert!(g.tick(108, gone));
        g.prepared(OTHER, 500);
        assert_eq!(ask(&mut g, OTHER), Start::Run);
        assert!(!g.tick(108 + STALE_TICKS + 1, gone));
        // long after: a worker with this address is a new one, and its starts are its own
        assert_eq!(ask(&mut g, OWNER), Start::Run);
    }

    #[test]
    fn a_new_scene_forgets_every_line() {
        let mut g = Guard::default();
        g.prepared(OWNER, 100);
        assert!(g.open(OWNER, WIN, 106));
        assert!(g.tick(108, gone));
        g.reset();
        assert!(!g.bypass());
        assert_eq!(ask(&mut g, OWNER), Start::Run);
    }

    #[test]
    fn an_untracked_start_is_the_games() {
        let mut g = Guard::default();
        assert_eq!(ask(&mut g, OWNER), Start::Run);
        g.prepared(OWNER, 100);
        // another worker starts while the line is live: the game's own behaviour
        assert_eq!(ask(&mut g, OTHER), Start::Run);
    }
}
