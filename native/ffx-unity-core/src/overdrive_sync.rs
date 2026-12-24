// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane mp-overdrive, mod API 64).

//! An Overdrive's mini-game in a shared battle: its owner plays it, every other game waits for the result.
//!
//! **Tidus, Auron, Lulu.** `MsEffectLimitStart(chr)` (`0x007afd30`) sets the actor's wait flag (`+0xd24`) and opens
//! the window; the effect then polls `MsEffectLimitSync(chr)` (`0x007afde0`) until the window's end hands its result
//! to `MsMenuLimitSet_007b0470(chr, count, x, y)`, which clears the flag and deals the hits. For an actor another
//! player commands the window is closed as soon as it opened (so there is nothing to press), the flag stays up, and
//! the owner's result is handed to the same function from inside the poll: the hits draw from the same place of the
//! random streams on every game.
//!
//! **Wakka.** The reels are an effect overlay that uses neither function. `TOBwakkStart` (`0x00898dc0`) opens them,
//! they stop on a press or once the shared limit timer is out, and end in `MsSetReelResult(4, symbols, time, start)`
//! (`0x007b1b50`). For another player's reels the three pad reads answer 0 and the timer stands still; with the
//! result here the timer runs out, the overlay finishes by itself, and its call gets the owner's symbols, times and
//! 68 `brnd` words. Each kind of reels (Element, Attack, Status, Aurochs) fills the spin of its own number and leaves
//! the others 0xff. The overlay goes on using its spin and crashes on 0xff there, so a result without the spin of the
//! reels that are up here is none.
//!
//! **Nothing waits for ever.** A window without a result for the timeout ([`TIMEOUT_MS`]) is a miss (the reels run
//! out by themselves instead). So is one whose sharing ends: [`disarm`], [`leave`], a frontend silent for
//! [`SILENCE_MS`]. An actor whose seat comes to this game mid-window is decided here, and told as such.
//!
//! Off by default. Off, each hook reads one atomic and calls `next`. Arming takes effect at the next battle's start,
//! so a battle's windows are counted whole or not at all: a window's `seq` is its character's count in the battle,
//! from 1.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, MutexGuard, PoisonError};

use ffx_battle::minor::bridge::ms_get_chr_reel_kind;
use ffx_battle::state::bridge::STATUS;
use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

use crate::battle_routes::{MS_EFFECT_LIMIT_START, MS_EFFECT_LIMIT_SYNC};

/// `MsBattleExe(mode, field, group, slot)`: a battle starts (mode 0: from the field).
const BATTLE_EXE: u32 = 0x0078_1020;
/// `MsMenuLimitSet_007b0470(chr, count, x, y)`: a window's result (1 taken, 0 the actor waits for none).
const MENU_LIMIT_SET: u32 = 0x007b_0470;
/// `MsSetReelResult(chr, symbols, time, start)`: the reels' result.
const SET_REEL_RESULT: u32 = 0x007b_1b50;
/// `TOBwakkStart()`: the reels open.
const BWAKK_START: u32 = 0x0089_8dc0;
/// `TOBtlInitLimitTimer()`: the shared limit timer cleared, its sound stopped.
const INIT_LIMIT_TIMER: u32 = 0x0089_7f00;
/// `TOBtlCtrlLimitTimer()`: one frame of it.
const CTRL_LIMIT_TIMER: u32 = 0x0089_1ac0;
/// `TkGetControlerHist`, `ReptHist`, `TrigHist` `(pad, port, i)`: what the reels read.
const PADS: [u32; 3] = [0x0088_8d70, 0x0088_8e50, 0x0088_8e80];

/// `brnd`'s states.
const BRND: u32 = 0x0113_5ee0;
pub const BRND_WORDS: usize = 68;
/// 1 while the reels are up (`u8`).
const BWAKK_ON: u32 = 0x0133_c93f;
/// The shared limit timer: the frames counted and the limit in seconds (`f32`).
const TIMER_FRAMES: u32 = 0x0133_f788;
const TIMER_LIMIT: u32 = 0x0133_f78c;
/// More frames than any limit has: the timer's next step finds no time left.
const FRAMES_OUT: f32 = 1_000_000.0;

pub const TIDUS: u8 = 0;
pub const AURON: u8 = 2;
pub const WAKKA: u8 = 4;
pub const LULU: u8 = 5;
/// The characters a seat can name here.
const CHARACTERS: usize = 7;
/// The most hits a window's result holds (Lulu's level).
pub const MAX_COUNT: i32 = 16;
/// Four spins of three.
pub const SYMBOLS: usize = 12;
const LAST_SYMBOL: u8 = 10;
/// A spin that did not run.
const NO_SYMBOL: u8 = 0xff;

/// How long a window waits for its result, unless [`arm`] says otherwise.
pub const TIMEOUT_MS: u32 = 60_000;
const TIMEOUTS: std::ops::RangeInclusive<u32> = 1_000..=600_000;
/// The frontend says it is there every frame ([`heartbeat`]); after this long without a word the sharing ends.
pub const SILENCE_MS: u64 = 10_000;
/// How many windows ahead of this game a result may be: as many are kept for each character.
const AHEAD: i32 = 4;

/// Who plays: by [`set_local_actors`], every window here, or none here.
pub const ROLE_SEATS: u32 = 0;
pub const ROLE_OWNER: u32 = 1;
pub const ROLE_WATCHER: u32 = 2;

/// The state word (`i16`) of a character's window, 0 when closed.
const fn window_state(chr: u8) -> Option<u32> {
    match chr {
        TIDUS => Some(0x0133_d734),
        AURON => Some(0x0133_d6f4),
        LULU => Some(0x0133_d708),
        _ => None,
    }
}

/// A mini-game's result: a window's `count` and its two times, or the reels' symbols, times and random words.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Outcome {
    pub count: i32,
    /// The time left and the limit, in seconds.
    pub x: f32,
    pub y: f32,
    pub symbols: [u8; SYMBOLS],
    pub brnd: [u32; BRND_WORDS],
}

impl Outcome {
    const NONE: Self =
        Self { count: 0, x: 0.0, y: 0.0, symbols: [NO_SYMBOL; SYMBOLS], brnd: [0; BRND_WORDS] };

    /// Tidus's, Auron's or Lulu's, or `None` for one no window gives.
    pub fn limit(chr: u32, count: i32, x: f32, y: f32) -> Option<Self> {
        let window = u8::try_from(chr).ok().and_then(window_state).is_some();
        let ok = window && (0..=MAX_COUNT).contains(&count) && x.is_finite() && y.is_finite();
        ok.then_some(Self { count, x, y, ..Self::NONE })
    }

    /// Wakka's, or `None` for one no reels give.
    pub fn reel(
        chr: u32,
        symbols: [u8; SYMBOLS],
        time: f32,
        start: f32,
        brnd: [u32; BRND_WORDS],
    ) -> Option<Self> {
        let o = Self { x: time, y: start, symbols, brnd, ..Self::NONE };
        let spins = symbols.chunks(3).enumerate().all(|(k, s)| o.ran(k) || s.iter().all(|&s| s == NO_SYMBOL));
        let ok = chr == u32::from(WAKKA) && spins && (0..4).any(|k| o.ran(k));
        (ok && time.is_finite() && start.is_finite()).then_some(o)
    }

    /// Whether the reels' spin `kind` ran (0 Element, 1 Attack, 2 Status, 3 Aurochs).
    fn ran(&self, kind: usize) -> bool {
        self.symbols.chunks(3).nth(kind).is_some_and(|s| s.iter().all(|&s| s <= LAST_SYMBOL))
    }

    /// Whether it can end a window of `chr`: for Wakka, whether reels `kind` ran in it.
    fn fits(&self, chr: u8, kind: usize) -> bool {
        chr != WAKKA || self.ran(kind)
    }
}

/// An event's kind (`FFXU_OVERDRIVE_EVENT_*`).
pub const EVENT_OPEN: u32 = 1;
pub const EVENT_RESULT: u32 = 2;

/// Where a result came from (`FFXU_OVERDRIVE_FROM_*`): played here; the owner's, injected; nobody's in time; the
/// sharing ended; a player's whose seat came to this game. The first and the last are this game's to send.
pub const FROM_PLAYER: u32 = 1;
pub const FROM_OWNER: u32 = 2;
pub const FROM_TIMEOUT: u32 = 3;
pub const FROM_RELEASE: u32 = 4;
pub const FROM_HANDOVER: u32 = 5;

/// One event (`ffxu_overdrive_event` in `native/include/ffx_unity_core.h`).
#[repr(C)]
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Event {
    /// From 1, never reused in this process.
    pub id: u64,
    pub kind: u32,
    /// The synced battle's number in this process, from 1.
    pub battle: u32,
    pub update: u32,
    pub chr: u32,
    pub seq: i32,
    /// 1: another player's window.
    pub remote: u32,
    /// A result's `FROM_*`.
    pub from: u32,
    pub count: i32,
    pub x: f32,
    pub y: f32,
    pub symbols: [u8; SYMBOLS],
    pub brnd: [u32; BRND_WORDS],
    pub reserved: u32,
}

impl Event {
    pub const NONE: Self = Self {
        id: 0,
        kind: 0,
        battle: 0,
        update: 0,
        chr: 0,
        seq: 0,
        remote: 0,
        from: 0,
        count: 0,
        x: 0.0,
        y: 0.0,
        symbols: [0; SYMBOLS],
        brnd: [0; BRND_WORDS],
        reserved: 0,
    };
}

/// Where the sync stands (`ffxu_overdrive_state` in `native/include/ffx_unity_core.h`).
#[repr(C)]
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Status {
    pub armed: u32,
    /// 1 while a battle that started armed runs, and its number (the newest one's after it).
    pub running: u32,
    pub battle: u32,
    pub role: u32,
    pub local_actors: u32,
    pub timeout_ms: u32,
    /// The open window's character (-1 none), its `seq`, 1 when another player plays it, and how long it is up.
    pub chr: i32,
    pub seq: i32,
    pub remote: u32,
    pub open_ms: u32,
    /// Results that wait for their window.
    pub queued: u32,
    /// The newest event's id (its low 32 bits): nothing to read while it stands still.
    pub events: u32,
}

/// The C ABI's sizes, which `FfxGame.OverdriveSync.cs` declares again (`OverdriveSyncTests`).
const _: () = assert!(size_of::<Event>() == 336 && size_of::<Status>() == 48);

/// The events kept.
pub const EVENTS: usize = 32;

/// What [`inject`] says.
pub const TAKEN: i32 = 1;
/// No such battle is synced now.
pub const NOT_NOW: i32 = 0;
/// No window or reels give that, or not the reels that are up here.
pub const INVALID: i32 = -1;
/// This game plays that character itself.
pub const NOT_REMOTE: i32 = -2;
/// That window has its result.
pub const LATE: i32 = -3;
/// Too many windows ahead of this game.
pub const TOO_EARLY: i32 = -4;

/// The one gate every hook reads first: armed, or a window still held. Changed only by [`change`].
static ACTIVE: AtomicBool = AtomicBool::new(false);
/// Another player's reels are up: what the pads and the timer read next.
static REELS_HELD: AtomicBool = AtomicBool::new(false);

/// A mini-game under way.
#[derive(Clone, Copy)]
struct Window {
    seq: i32,
    /// Another player plays it.
    remote: bool,
    since: u64,
    /// Its time limit in seconds.
    limit: f32,
    /// Which of Wakka's reels, 0 to 3.
    kind: usize,
    /// Its owner's result, still to be applied.
    given: Option<Outcome>,
    /// Without one: why it is decided here (`FROM_*`), 0 while it waits.
    lost: u32,
}

struct State {
    armed: bool,
    running: bool,
    /// Bumped by every [`arm`] and [`disarm`]: a battle start that spans one is not synced.
    generation: u64,
    battles: u32,
    role: u32,
    local: u32,
    timeout_ms: u32,
    /// When the frontend last said it is there.
    heard: u64,
    /// Each character's windows so far in this battle, and the one that is up.
    count: [i32; CHARACTERS],
    windows: [Option<Window>; CHARACTERS],
    /// Results that came before their window: at most [`AHEAD`] a character.
    queue: Vec<(u8, i32, Outcome)>,
    /// The sync itself hands a result to the game now.
    applying: bool,
    ring: [Event; EVENTS],
    /// The newest event's id; 0 before the first.
    last: u64,
}

static STATE: Mutex<State> = Mutex::new(State::new());

/// Never held while the game's code runs.
fn lock() -> MutexGuard<'static, State> {
    STATE.lock().unwrap_or_else(PoisonError::into_inner)
}

/// Changes the state and sets the gates to match.
fn change<R>(f: impl FnOnce(&mut State) -> R) -> R {
    let mut s = lock();
    let r = f(&mut s);
    let held = s.windows.iter().flatten().any(|w| w.remote);
    ACTIVE.store(s.armed || held, Ordering::Release);
    REELS_HELD.store(s.windows[WAKKA as usize].is_some_and(|w| w.remote), Ordering::Release);
    r
}

impl State {
    const fn new() -> Self {
        Self {
            armed: false,
            running: false,
            generation: 0,
            battles: 0,
            role: ROLE_SEATS,
            local: 0,
            timeout_ms: TIMEOUT_MS,
            heard: 0,
            count: [0; CHARACTERS],
            windows: [None; CHARACTERS],
            queue: Vec::new(),
            applying: false,
            ring: [Event::NONE; EVENTS],
            last: 0,
        }
    }

    fn plays(&self, chr: u8) -> bool {
        match self.role {
            ROLE_OWNER => true,
            ROLE_WATCHER => false,
            _ => self.local >> chr & 1 != 0,
        }
    }

    /// No battle is synced any more, and nothing of one is left.
    fn clear(&mut self) {
        self.running = false;
        self.queue.clear();
        self.count = [0; CHARACTERS];
        self.windows = [None; CHARACTERS];
    }

    /// No battle is synced any more; a window the game still waits in is a miss at its next poll. Held reels need no
    /// result to go on: the local player has them.
    fn release(&mut self) {
        let mut windows = self.windows;
        windows[WAKKA as usize] = None;
        for w in &mut windows {
            *w = w.filter(|w| w.remote);
            if let Some(w) = w.as_mut().filter(|w| w.given.is_none() && w.lost == 0) {
                w.lost = FROM_RELEASE;
            }
        }
        self.clear();
        self.windows = windows;
    }

    /// The seats moved: a window that waits for a player who no longer has it is decided here.
    fn reseat(&mut self) {
        for chr in 0..CHARACTERS as u8 {
            if !self.running || !self.plays(chr) {
                continue;
            }
            let waits = |w: &&mut Window| w.remote && w.given.is_none() && w.lost == 0;
            if let Some(w) = self.windows[chr as usize].as_mut().filter(waits) {
                if chr == WAKKA {
                    w.remote = false;
                } else {
                    w.lost = FROM_HANDOVER;
                }
            }
        }
    }

    /// A window of `chr` opened (for Wakka, reels `kind`): whether another player plays it. One whose result came
    /// already was played, whoever has the seat by now: every other game goes by that result.
    fn open(&mut self, chr: u8, limit: f32, kind: usize, now: u64, update: u32) -> bool {
        if !self.running {
            return false;
        }
        let at = chr as usize;
        self.count[at] += 1;
        let seq = self.count[at];
        let given = self.queue.iter().find(|q| q.0 == chr && q.1 == seq).map(|q| q.2).filter(|o| o.fits(chr, kind));
        self.queue.retain(|q| q.0 != chr || q.1 > seq);
        let remote = given.is_some() || !self.plays(chr);
        self.windows[at] = Some(Window { seq, remote, since: now, limit, kind, given, lost: 0 });
        self.tell(Event { kind: EVENT_OPEN, update, chr: chr.into(), seq, remote: remote.into(), ..Event::NONE });
        remote
    }

    /// How another player's window ends, once that is known: its result and where that is from.
    fn due(&mut self, chr: u8, now: u64) -> Option<(Outcome, u32)> {
        let timeout = u64::from(self.timeout_ms);
        let w = self.windows[chr as usize].as_mut().filter(|w| w.remote)?;
        if let Some(given) = w.given {
            return Some((given, FROM_OWNER));
        }
        if w.lost == 0 && now.saturating_sub(w.since) >= timeout {
            w.lost = FROM_TIMEOUT;
        }
        // the miss of a player who never pressed: none left of the time. Never a limit of 0, which the game divides by
        let y = if w.limit.is_finite() && w.limit > 0.0 { w.limit } else { 1.0 };
        (w.lost != 0).then_some((Outcome { y, ..Outcome::NONE }, w.lost))
    }

    /// The window of `chr` has its result.
    fn close(&mut self, chr: u8, outcome: &Outcome, from: u32, update: u32) {
        if let Some(w) = self.windows[chr as usize].take() {
            let Outcome { count, x, y, symbols, brnd } = *outcome;
            let (chr, remote) = (chr.into(), w.remote.into());
            let kind = EVENT_RESULT;
            let seq = w.seq;
            self.tell(Event { kind, update, chr, seq, remote, from, count, x, y, symbols, brnd, ..Event::NONE });
        }
    }

    fn tell(&mut self, event: Event) {
        self.last += 1;
        let event = Event { id: self.last, battle: self.battles, ..event };
        self.ring[(self.last % EVENTS as u64) as usize] = event;
    }
}

/// Milliseconds of real time: the game's own clock can stand still.
fn now_ms() -> u64 {
    #[cfg(test)]
    {
        tests::NOW.load(Ordering::Relaxed)
    }
    #[cfg(not(test))]
    {
        static START: std::sync::OnceLock<std::time::Instant> = std::sync::OnceLock::new();
        START.get_or_init(std::time::Instant::now).elapsed().as_millis() as u64
    }
}

/// Arms the sync for battles that start from now on. `timeout_ms` 0 is [`TIMEOUT_MS`]. False for one out of range.
pub fn arm(timeout_ms: u32) -> bool {
    let timeout_ms = if timeout_ms == 0 { TIMEOUT_MS } else { timeout_ms };
    if !TIMEOUTS.contains(&timeout_ms) {
        return false;
    }
    let now = now_ms();
    change(|s| {
        s.armed = true;
        s.generation += 1;
        s.timeout_ms = timeout_ms;
        s.heard = now;
    });
    true
}

/// Ends the sharing: a held window is a miss, held reels are the local player's, and every hook only goes on.
pub fn disarm() {
    change(|s| {
        s.armed = false;
        s.generation += 1;
        s.release();
    });
}

/// The game stopped: its battle is gone, and the next one in this process starts with the sync off.
pub fn reset() {
    change(|s| {
        s.armed = false;
        s.generation += 1;
        s.role = ROLE_SEATS;
        s.local = 0;
        s.clear();
    });
}

/// `ROLE_*`; false for another number.
pub fn set_role(role: u32) -> bool {
    if role > ROLE_WATCHER {
        return false;
    }
    change(|s| {
        s.role = role;
        s.reseat();
    });
    true
}

/// A bit for each character (0..=6) this game's player commands; false for a bit past them.
pub fn set_local_actors(mask: u32) -> bool {
    if mask >> CHARACTERS != 0 {
        return false;
    }
    change(|s| {
        s.local = mask;
        s.reseat();
    });
    true
}

/// The frontend is still there.
pub fn heartbeat() {
    let now = now_ms();
    lock().heard = now;
}

/// The player leaves this battle (a load): what is held is let go of.
pub fn leave() {
    change(State::release);
}

/// A result another player sent for window `seq` of `chr` in the synced battle `battle`. The first one for a window
/// counts. Applied when the game reaches the point where it asks for it.
pub fn inject(battle: u32, chr: u32, seq: i32, outcome: Option<Outcome>) -> i32 {
    let Some(outcome) = outcome else { return INVALID };
    let Some(chr) = u8::try_from(chr).ok().filter(|&c| usize::from(c) < CHARACTERS) else { return INVALID };
    change(|s| {
        if !s.running || battle != s.battles {
            return NOT_NOW;
        }
        let at = s.count[chr as usize];
        if let Some(w) = s.windows[chr as usize].as_mut().filter(|w| w.seq == seq && w.remote) {
            if w.given.is_some() || w.lost != 0 {
                return LATE;
            }
            if !outcome.fits(chr, w.kind) {
                return INVALID;
            }
            w.given = Some(outcome);
            return TAKEN;
        }
        if s.plays(chr) {
            NOT_REMOTE
        } else if seq <= at || s.queue.iter().any(|q| q.0 == chr && q.1 == seq) {
            LATE
        } else if seq > at.saturating_add(AHEAD) {
            TOO_EARLY
        } else {
            s.queue.push((chr, seq, outcome));
            TAKEN
        }
    })
}

pub fn status() -> Status {
    let now = now_ms();
    let s = lock();
    let up = (0..CHARACTERS).find_map(|c| s.windows[c].map(|w| (c, w)));
    Status {
        armed: s.armed.into(),
        running: s.running.into(),
        battle: s.battles,
        role: s.role,
        local_actors: s.local,
        timeout_ms: s.timeout_ms,
        chr: up.map_or(-1, |(c, _)| c as i32),
        seq: up.map_or(0, |(_, w)| w.seq),
        remote: up.is_some_and(|(_, w)| w.remote).into(),
        open_ms: up.map_or(0, |(_, w)| u32::try_from(now.saturating_sub(w.since)).unwrap_or(u32::MAX)),
        queued: s.queue.len() as u32,
        events: s.last as u32,
    }
}

/// The oldest events after `after`, in order, as many as `out` holds; and how many after `after` are gone.
pub fn events_into(after: u64, out: &mut [Event]) -> (usize, u64) {
    let s = lock();
    // an `after` from the future (another process's) reads nothing
    let oldest = s.last.saturating_sub(EVENTS as u64);
    let from = after.max(oldest);
    let n = out.len().min(s.last.saturating_sub(from) as usize);
    for (k, row) in out[..n].iter_mut().enumerate() {
        *row = s.ring[((from + 1 + k as u64) % EVENTS as u64) as usize];
    }
    (n, oldest.saturating_sub(after))
}

pub fn register(table: &mut Table) {
    type Hook = fn(&mut Exec, &Args, Next) -> Ret;
    for (addr, hook) in [
        (BATTLE_EXE, on_battle_exe as Hook),
        (crate::hidden::ANIMATE, on_animate),
        (MS_EFFECT_LIMIT_START, on_limit_start),
        (MS_EFFECT_LIMIT_SYNC, on_limit_sync),
        (MENU_LIMIT_SET, on_limit_set),
        (BWAKK_START, on_bwakk_start),
        (CTRL_LIMIT_TIMER, on_limit_timer),
        (SET_REEL_RESULT, on_reel_result),
        (PADS[0], on_pad),
        (PADS[1], on_pad),
        (PADS[2], on_pad),
    ] {
        assert!(table.chain(addr, Link::Rust(hook)), "no port at {addr:#x}");
    }
}

fn active(e: &Exec) -> bool {
    ACTIVE.load(Ordering::Acquire) && e.is_main()
}

fn on_battle_exe(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !active(e) || args.arg(Conv::Cdecl, 0) != 0 {
        return next.call(e, args);
    }
    let generation = lock().generation;
    let ret = next.call(e, args);
    // no file for the formation: nothing started
    if STATUS.get(&e.mem()) != 0 {
        change(|s| {
            // one still running was freed to start this one
            s.clear();
            if s.armed && s.generation == generation {
                s.battles = s.battles.wrapping_add(1).max(1);
                s.running = true;
            }
        });
    }
    ret
}

/// The frame boundary: the battle is over, or the frontend has gone.
fn on_animate(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if active(e) {
        let over = STATUS.get(&e.mem()) == 0;
        let now = now_ms();
        let silent = change(|s| {
            if over {
                s.clear();
            }
            s.armed && now.saturating_sub(s.heard) > SILENCE_MS
        });
        if silent {
            eprintln!("ffx overdrive sync: the frontend is silent; off");
            disarm();
        }
    }
    next.call(e, args)
}

fn on_limit_start(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if !active(e) {
        return ret;
    }
    let chr = args.arg(Conv::Cdecl, 0).to_le_bytes()[0];
    let Some(state) = window_state(chr) else { return ret };
    let (now, update) = (now_ms(), e.shared().clock.frame());
    let limit = e.mem().read(TIMER_LIMIT);
    if change(|s| s.open(chr, limit, 0, now, update)) {
        e.mem().write(state, 0i16);
        let _ = e.call_cdecl(INIT_LIMIT_TIMER, &[]);
    }
    ret
}

/// The effect asks whether the window is done: where every game applies the result.
fn on_limit_sync(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if active(e) {
        let chr = args.arg(Conv::Cdecl, 0).to_le_bytes()[0];
        let now = now_ms();
        let due = change(|s| {
            let due = window_state(chr).and_then(|_| s.due(chr, now));
            s.applying = due.is_some();
            due
        });
        if let Some((o, from)) = due {
            let words = [chr.into(), o.count.cast_unsigned(), o.x.to_bits(), o.y.to_bits()];
            let _ = e.call_cdecl(MENU_LIMIT_SET, &words);
            let update = e.shared().clock.frame();
            change(|s| {
                s.applying = false;
                s.close(chr, &o, from, update);
            });
        }
    }
    next.call(e, args)
}

fn on_limit_set(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !active(e) {
        return next.call(e, args);
    }
    let [chr, count, x, y] = std::array::from_fn(|k| args.arg(Conv::Cdecl, k));
    let chr = chr.to_le_bytes()[0];
    let remote = {
        let s = lock();
        if s.applying { None } else { s.windows.get(usize::from(chr)).copied().flatten().map(|w| w.remote) }
    };
    match remote {
        // not the owner's
        Some(true) => Ret::eax(0),
        Some(false) => {
            let ret = next.call(e, args);
            if ret.eax != 0 {
                let update = e.shared().clock.frame();
                let (x, y) = (f32::from_bits(x), f32::from_bits(y));
                let o = Outcome { count: count.cast_signed(), x, y, ..Outcome::NONE };
                change(|s| s.close(chr, &o, FROM_PLAYER, update));
            }
            ret
        }
        None => next.call(e, args),
    }
}

fn on_bwakk_start(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if active(e) {
        let (now, update) = (now_ms(), e.shared().clock.frame());
        let kind = ms_get_chr_reel_kind(&e.mem(), WAKKA.into()) as usize;
        change(|s| s.open(WAKKA, 0.0, kind, now, update));
    }
    ret
}

/// Another player's reels are up.
fn reels_held(e: &Exec) -> bool {
    REELS_HELD.load(Ordering::Acquire) && e.is_main() && e.mem().read::<u8>(BWAKK_ON) != 0
}

fn on_pad(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if reels_held(e) { Ret::eax(0) } else { next.call(e, args) }
}

fn on_limit_timer(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if reels_held(e) {
        let now = now_ms();
        if change(|s| s.due(WAKKA, now)).is_none() {
            return Ret::VOID;
        }
        e.mem().write(TIMER_FRAMES, FRAMES_OUT);
    }
    next.call(e, args)
}

fn on_reel_result(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let [chr, at, time, start] = std::array::from_fn(|k| args.arg(Conv::Cdecl, k));
    if !active(e) || chr.to_le_bytes()[0] != WAKKA {
        return next.call(e, args);
    }
    let Some(w) = lock().windows[WAKKA as usize] else { return next.call(e, args) };
    let update = e.shared().clock.frame();
    let mut args = args.clone();
    let (o, from) = if let Some(o) = w.given.filter(|_| w.remote) {
        let mut mem = e.mem();
        mem.write_bytes(at, &o.symbols);
        for (k, &word) in o.brnd.iter().enumerate() {
            mem.write(BRND + 4 * k as u32, word);
        }
        args.stack[2] = o.x.to_bits();
        args.stack[3] = o.y.to_bits();
        (o, FROM_OWNER)
    } else {
        let mem = e.mem();
        let (x, y) = (f32::from_bits(time), f32::from_bits(start));
        let mut o = Outcome { x, y, ..Outcome::NONE };
        mem.read_bytes(at, &mut o.symbols);
        o.brnd = std::array::from_fn(|k| mem.read(BRND + 4 * k as u32));
        let from = if !w.remote { FROM_PLAYER } else if w.lost != 0 { w.lost } else { FROM_TIMEOUT };
        (o, from)
    };
    let ret = next.call(e, &args);
    change(|s| s.close(WAKKA, &o, from, update));
    ret
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_battle::actor;
    use ffx_host::table::{Entry, Port};
    use std::cell::RefCell;
    use std::sync::atomic::AtomicU64;

    /// The tests' clock, in milliseconds.
    pub(super) static NOW: AtomicU64 = AtomicU64::new(0);

    const BASE: u32 = 0x4000_0000;
    const REELS: u32 = BASE + 0x2_0000;
    const WAIT: u32 = 0xd24;
    /// The limit timer: 2 while it runs.
    const TIMER_STATE: u32 = 0x0133_f77c;
    /// The symbols this game's own reels stop at.
    const OWN: [u8; SYMBOLS] = [2, 3, 0, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff];
    const THEIRS: [u8; SYMBOLS] = [1, 1, 1, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff];

    /// Symbols, time, start, the first and last random word.
    type Reels = ([u8; SYMBOLS], f32, f32, [u32; 2]);

    thread_local! {
        /// The results the game took: `(chr, count, x, y)`.
        static LIMITS: RefCell<Vec<(u32, i32, f32, f32)>> = const { RefCell::new(Vec::new()) };
        /// The reels' results it took.
        static REELS_TAKEN: RefCell<Vec<Reels>> = const { RefCell::new(Vec::new()) };
        static TIMER_CLEARED: RefCell<u32> = const { RefCell::new(0) };
    }

    fn actor_at(chr: u32) -> u32 {
        BASE + chr * actor::ACTOR_SIZE
    }

    // ---- the game's functions, as far as the sync sees them

    fn game_battle_exe(e: &mut Exec, args: &Args) -> Ret {
        // slot 9 has no file
        STATUS.set(&mut e.mem(), if args.arg(Conv::Cdecl, 3) == 9 { 0 } else { 1 });
        Ret::eax(0x1234)
    }

    fn game_limit_start(e: &mut Exec, args: &Args) -> Ret {
        let chr = args.arg(Conv::Cdecl, 0) & 0xff;
        let mut mem = e.mem();
        mem.write(actor_at(chr) + WAIT, 1u16);
        if let Some(state) = window_state(chr as u8) {
            mem.write(state, 1i16);
            mem.write(TIMER_LIMIT, 3.0f32);
            mem.write(TIMER_STATE, 1u32);
        }
        Ret::eax(0)
    }

    fn game_limit_sync(e: &mut Exec, args: &Args) -> Ret {
        let up: u8 = e.mem().read(actor_at(args.arg(Conv::Cdecl, 0) & 0xff) + WAIT);
        Ret::eax(if up != 0 { u32::MAX } else { 0 })
    }

    fn game_limit_set(e: &mut Exec, args: &Args) -> Ret {
        let [chr, count, x, y] = std::array::from_fn(|k| args.arg(Conv::Cdecl, k));
        let at = actor_at(chr & 0xff) + WAIT;
        if e.mem().read::<u8>(at) == 0 {
            return Ret::eax(0);
        }
        e.mem().write(at, 0u8);
        LIMITS.with_borrow_mut(|l| l.push((chr, count as i32, f32::from_bits(x), f32::from_bits(y))));
        Ret::eax(1)
    }

    fn game_init_timer(e: &mut Exec, _: &Args) -> Ret {
        e.mem().write(TIMER_STATE, 0u32);
        e.mem().write(TIMER_LIMIT, 0f32);
        TIMER_CLEARED.with_borrow_mut(|n| *n += 1);
        Ret::eax(0)
    }

    fn game_bwakk_start(e: &mut Exec, _: &Args) -> Ret {
        let mut mem = e.mem();
        mem.write(BWAKK_ON, 1u8);
        mem.write(TIMER_STATE, 2u32);
        mem.write(TIMER_FRAMES, 0f32);
        mem.write(TIMER_LIMIT, 20.0f32);
        Ret::eax(0)
    }

    fn game_timer(e: &mut Exec, _: &Args) -> Ret {
        let n: f32 = e.mem().read(TIMER_FRAMES);
        e.mem().write(TIMER_FRAMES, n + 1.0);
        Ret::VOID
    }

    fn game_reel_result(e: &mut Exec, args: &Args) -> Ret {
        let [_, at, time, start] = std::array::from_fn(|k| args.arg(Conv::Cdecl, k));
        let mem = e.mem();
        let mut symbols = [0; SYMBOLS];
        mem.read_bytes(at, &mut symbols);
        let words = [mem.read(BRND), mem.read(BRND + 4 * 67)];
        REELS_TAKEN.with_borrow_mut(|r| r.push((symbols, f32::from_bits(time), f32::from_bits(start), words)));
        // the game draws
        e.mem().write(BRND, 0xdddd_ddddu32);
        Ret::eax(0x77)
    }

    fn game() -> Exec {
        let mut table = Table::new();
        type Game = fn(&mut Exec, &Args) -> Ret;
        let pad: Game = |_, _| Ret::eax(0x20);
        for (at, name, port) in [
            (BATTLE_EXE, "test_battle_exe", game_battle_exe as Game),
            (crate::hidden::ANIMATE, "test_animate", |_, _| Ret::eax(0)),
            (MS_EFFECT_LIMIT_START, "test_limit_start", game_limit_start),
            (MS_EFFECT_LIMIT_SYNC, "test_limit_sync", game_limit_sync),
            (MENU_LIMIT_SET, "test_limit_set", game_limit_set),
            (INIT_LIMIT_TIMER, "test_init_timer", game_init_timer),
            (BWAKK_START, "test_bwakk_start", game_bwakk_start),
            (CTRL_LIMIT_TIMER, "test_timer", game_timer),
            (SET_REEL_RESULT, "test_reel_result", game_reel_result),
            (PADS[0], "test_pad", pad),
            (PADS[1], "test_pad_rept", pad),
            (PADS[2], "test_pad_trig", pad),
        ] {
            table.register(at, Entry { name, conv: Conv::Cdecl, words: 4, port: Port::Exec(port) });
        }
        register(&mut table);
        let e = crate::test_support::test_exec(table);
        e.arena().map(BASE, 0x3_0000, "overdrive_sync_test").unwrap();
        actor::bridge::CHR_TOP.set(&mut e.mem(), BASE);
        for k in 0..BRND_WORDS as u32 {
            e.mem().write(BRND + 4 * k, 1000 + k);
        }
        LIMITS.with_borrow_mut(Vec::clear);
        REELS_TAKEN.with_borrow_mut(Vec::clear);
        TIMER_CLEARED.with_borrow_mut(|n| *n = 0);
        e
    }

    /// The state is the process's: one test at a time, each from a fresh one.
    fn fresh() -> MutexGuard<'static, ()> {
        let one = crate::battle_sync::one_game();
        change(|s| *s = State::new());
        NOW.store(1_000_000, Ordering::Relaxed);
        one
    }

    fn pass(ms: u64) {
        NOW.fetch_add(ms, Ordering::Relaxed);
    }

    fn call(e: &mut Exec, addr: u32, words: &[u32]) -> u32 {
        e.call_cdecl(addr, words).unwrap()
    }

    /// A frame of a live frontend.
    fn frame(e: &mut Exec) {
        heartbeat();
        call(e, crate::hidden::ANIMATE, &[]);
    }

    fn battle(e: &mut Exec) -> u32 {
        call(e, BATTLE_EXE, &[0, 0, 0, 0]);
        status().battle
    }

    /// Armed, with `local` the characters played here, in a battle.
    fn shared(e: &mut Exec, local: u32) -> u32 {
        assert!(arm(0) && set_local_actors(local));
        battle(e)
    }

    fn open(e: &mut Exec, chr: u8) {
        call(e, MS_EFFECT_LIMIT_START, &[u32::from(chr)]);
    }

    /// The effect's poll: whether it still waits.
    fn waits(e: &mut Exec, chr: u8) -> bool {
        call(e, MS_EFFECT_LIMIT_SYNC, &[u32::from(chr)]) != 0
    }

    fn state_of(e: &Exec, chr: u8) -> i16 {
        e.mem().read(window_state(chr).unwrap())
    }

    /// The overlay's own end: its symbols, 0 s of 20.
    fn finish_reels(e: &mut Exec) -> u32 {
        e.mem().write_bytes(REELS, &OWN);
        let r = call(e, SET_REEL_RESULT, &[4, REELS, 0f32.to_bits(), 20f32.to_bits()]);
        e.mem().write(BWAKK_ON, 0u8);
        r
    }

    fn told(after: u64) -> Vec<Event> {
        let mut out = vec![Event::NONE; EVENTS];
        let (n, _) = events_into(after, &mut out);
        out.truncate(n);
        out
    }

    /// `(kind, chr, seq, remote, from, count)` of every event.
    fn short() -> Vec<(u32, u32, i32, u32, u32, i32)> {
        told(0).iter().map(|e| (e.kind, e.chr, e.seq, e.remote, e.from, e.count)).collect()
    }

    fn limit(chr: u8, count: i32, x: f32, y: f32) -> Option<Outcome> {
        Outcome::limit(u32::from(chr), count, x, y)
    }

    fn reel(symbols: [u8; SYMBOLS]) -> Option<Outcome> {
        Outcome::reel(4, symbols, 7.5, 20.0, std::array::from_fn(|k| 5000 + k as u32))
    }

    /// The symbols of reels `kind` (0 Element, 1 Attack, 2 Status, 3 Aurochs): in their own spin, the others 0xff.
    fn spun(kind: usize, spin: [u8; 3]) -> [u8; SYMBOLS] {
        let mut s = [0xff; SYMBOLS];
        s[3 * kind..][..3].copy_from_slice(&spin);
        s
    }

    /// Wakka's reels of `kind` open.
    fn open_reels(e: &mut Exec, kind: usize) {
        e.mem().write(actor_at(4) + 0xf5c, 0x3074 + kind as u16);
        call(e, BWAKK_START, &[]);
    }

    /// Whether held reels still wait: their timer stands still.
    fn reels_wait(e: &mut Exec) -> bool {
        e.mem().write(TIMER_FRAMES, 0f32);
        call(e, CTRL_LIMIT_TIMER, &[]);
        e.mem().read::<f32>(TIMER_FRAMES) == 0.0
    }

    #[test]
    fn disarmed_every_hook_only_goes_on() {
        let _one = fresh();
        let mut e = game();
        assert_eq!(call(&mut e, BATTLE_EXE, &[0, 0, 0, 0]), 0x1234);
        open(&mut e, TIDUS);
        assert_eq!((state_of(&e, TIDUS), waits(&mut e, TIDUS)), (1, true));
        assert_eq!(call(&mut e, MENU_LIMIT_SET, &[0, 1, 0, 0]), 1);
        assert!(!waits(&mut e, TIDUS));
        call(&mut e, BWAKK_START, &[]);
        assert_eq!(call(&mut e, PADS[2], &[0, 0, 0]), 0x20);
        call(&mut e, CTRL_LIMIT_TIMER, &[]);
        assert_eq!(e.mem().read::<f32>(TIMER_FRAMES), 1.0);
        assert_eq!(finish_reels(&mut e), 0x77);
        assert_eq!(REELS_TAKEN.with_borrow(|r| r.clone()), [(OWN, 0.0, 20.0, [1000, 1067])]);
        assert_eq!((told(0), TIMER_CLEARED.with_borrow(|n| *n)), (vec![], 0));
        assert_eq!(status(), Status { chr: -1, timeout_ms: status().timeout_ms, ..Status::default() });
    }

    #[test]
    fn the_owners_window_is_told_and_left_alone() {
        let _one = fresh();
        let mut e = game();
        let n = shared(&mut e, 1 << TIDUS);
        open(&mut e, TIDUS);
        assert_eq!((state_of(&e, TIDUS), waits(&mut e, TIDUS)), (1, true), "the player's to play");
        let s = status();
        assert_eq!((s.armed, s.running, s.chr, s.seq, s.remote), (1, 1, 0, 1, 0));
        call(&mut e, MENU_LIMIT_SET, &[0, 1, 2.5f32.to_bits(), 3f32.to_bits()]);
        assert_eq!(short(), [(EVENT_OPEN, 0, 1, 0, 0, 0), (EVENT_RESULT, 0, 1, 0, FROM_PLAYER, 1)]);
        let r = told(1)[0];
        assert_eq!((r.id, r.battle, r.x, r.y), (2, n, 2.5, 3.0));
        assert_eq!(status().chr, -1);
        // a second one counts on; a result the game did not take is none
        open(&mut e, TIDUS);
        e.mem().write(actor_at(0) + WAIT, 0u8);
        call(&mut e, MENU_LIMIT_SET, &[0, 1, 0, 0]);
        assert_eq!(short()[2..], [(EVENT_OPEN, 0, 2, 0, 0, 0)]);
    }

    #[test]
    fn another_players_window_waits_for_the_owners_result() {
        for chr in [TIDUS, AURON, LULU] {
            let _one = fresh();
            let mut e = game();
            let n = shared(&mut e, 0);
            open(&mut e, chr);
            assert_eq!(state_of(&e, chr), 0, "closed: nothing to press");
            assert_eq!(TIMER_CLEARED.with_borrow(|n| *n), 1);
            for _ in 0..50 {
                pass(16);
                frame(&mut e);
                assert!(waits(&mut e, chr));
            }
            // whatever else hands a result in is not the owner
            assert_eq!(call(&mut e, MENU_LIMIT_SET, &[u32::from(chr), 1, 0, 0]), 0);
            assert!(LIMITS.with_borrow(Vec::is_empty) && waits(&mut e, chr));
            assert_eq!(inject(n, u32::from(chr), 1, limit(chr, 1, 2.25, 4.0)), TAKEN);
            assert!(LIMITS.with_borrow(Vec::is_empty), "not before the effect polls");
            assert!(!waits(&mut e, chr), "the same poll goes on");
            assert_eq!(LIMITS.with_borrow(|l| l.clone()), [(u32::from(chr), 1, 2.25, 4.0)]);
            let c = u32::from(chr);
            assert_eq!(short(), [(EVENT_OPEN, c, 1, 1, 0, 0), (EVENT_RESULT, c, 1, 1, FROM_OWNER, 1)]);
            assert!(!waits(&mut e, chr) && LIMITS.with_borrow(Vec::len) == 1, "once");
        }
    }

    #[test]
    fn a_result_may_come_before_its_window() {
        let _one = fresh();
        let mut e = game();
        let n = shared(&mut e, 0);
        assert_eq!(inject(n, 5, 2, limit(LULU, 7, 0.0, 0.0)), TAKEN);
        assert_eq!(inject(n, 5, 1, limit(LULU, 3, 0.0, 0.0)), TAKEN);
        assert_eq!(status().queued, 2);
        for want in [3, 7] {
            open(&mut e, LULU);
            assert!(!waits(&mut e, LULU));
            assert_eq!(LIMITS.with_borrow(|l| l.last().unwrap().1), want);
        }
        assert_eq!(status().queued, 0);
    }

    #[test]
    fn what_no_mini_game_gives_is_refused() {
        let _one = fresh();
        let mut e = game();
        let n = shared(&mut e, 1 << AURON);
        assert!(limit(TIDUS, 0, 0.0, 0.0).is_some() && limit(LULU, 16, 0.0, 0.0).is_some());
        for (chr, count, x, y) in [
            (1, 0, 0.0, 0.0),
            (4, 0, 0.0, 0.0),
            (0x100, 0, 0.0, 0.0),
            (0, -1, 0.0, 0.0),
            (0, 17, 0.0, 0.0),
            (0, 1, f32::NAN, 0.0),
            (0, 1, 0.0, f32::INFINITY),
        ] {
            assert_eq!(Outcome::limit(chr, count, x, y), None, "{chr} {count} {x} {y}");
        }
        let with = |k: usize, v: u8| {
            let mut s = THEIRS;
            s[k] = v;
            s
        };
        // each of the four reels as the game gives them, and more than one spin
        for (kind, spin) in [(0, [2, 2, 0]), (1, [6, 6, 5]), (2, [9, 8, 8]), (3, [9, 8, 9]), (3, [10; 3])] {
            assert!(reel(spun(kind, spin)).is_some(), "{kind} {spin:?}");
        }
        assert!(reel([1, 1, 1, 0xff, 0xff, 0xff, 5, 5, 5, 0xff, 0xff, 0xff]).is_some() && reel([0; SYMBOLS]).is_some());
        // no spin at all crashed the desktop
        assert_eq!(reel([0xff; SYMBOLS]), None);
        for k in 0..SYMBOLS {
            // a spin runs whole or not at all
            let odd = with(k, if k < 3 { 0xff } else { 1 });
            for bad in [odd, with(k, 11), with(k, 0xfe)] {
                assert_eq!(reel(bad), None, "{bad:?}");
            }
        }
        assert_eq!(reel(spun(1, [1, 0xff, 2])), None);
        assert_eq!(Outcome::reel(0, THEIRS, 0.0, 20.0, [0; BRND_WORDS]), None);
        assert_eq!(Outcome::reel(4, THEIRS, f32::NAN, 20.0, [0; BRND_WORDS]), None);
        assert_eq!(Outcome::reel(4, THEIRS, 0.0, f32::NEG_INFINITY, [0; BRND_WORDS]), None);
        let good = limit(TIDUS, 1, 0.0, 3.0);
        assert_eq!(inject(n, 0, 1, None), INVALID);
        assert_eq!(inject(n + 1, 0, 1, good), NOT_NOW, "another battle's");
        assert_eq!(inject(n, 2, 1, limit(AURON, 1, 0.0, 4.0)), NOT_REMOTE, "this game's own");
        assert_eq!((inject(n, 0, 0, good), inject(n, 0, i32::MIN, good)), (LATE, LATE));
        assert_eq!((inject(n, 0, AHEAD + 1, good), inject(n, 0, i32::MAX, good)), (TOO_EARLY, TOO_EARLY));
        assert_eq!((inject(n, 0, 1, good), inject(n, 0, 1, limit(TIDUS, 0, 0.0, 3.0))), (TAKEN, LATE), "the first wins");
        open(&mut e, TIDUS);
        assert!(!waits(&mut e, TIDUS));
        assert_eq!(LIMITS.with_borrow(|l| l[0].1), 1);
        assert_eq!(inject(n, 0, 1, good), LATE, "it has its result");
    }

    #[test]
    fn a_window_without_a_result_is_a_miss_after_the_timeout() {
        let _one = fresh();
        let mut e = game();
        assert!(!arm(999) && !arm(600_001) && arm(0));
        assert_eq!(status().timeout_ms, 60_000);
        battle(&mut e);
        open(&mut e, TIDUS);
        for _ in 0..59 {
            pass(1000);
            frame(&mut e);
            assert!(waits(&mut e, TIDUS));
        }
        pass(1000);
        frame(&mut e);
        assert!(!waits(&mut e, TIDUS));
        // the miss of a player who never pressed: no time left of the window's own limit
        assert_eq!(LIMITS.with_borrow(|l| l.clone()), [(0, 0, 0.0, 3.0)]);
        assert_eq!(short()[1], (EVENT_RESULT, 0, 1, 1, FROM_TIMEOUT, 0));
        assert_eq!(status().armed, 1, "the battle is shared still");
    }

    #[test]
    fn every_way_out_lets_a_held_window_go() {
        type Out = fn(&mut Exec);
        let silence: Out = |e| {
            pass(SILENCE_MS + 1);
            call(e, crate::hidden::ANIMATE, &[]);
        };
        for (name, out, armed) in [
            ("disarm", (|_| disarm()) as Out, 0),
            ("disarmed and armed again", |_| { disarm(); arm(0); }, 1),
            ("a load", |_| leave(), 1),
            ("silence", silence, 0),
        ] {
            let _one = fresh();
            let mut e = game();
            shared(&mut e, 0);
            open(&mut e, AURON);
            assert!(waits(&mut e, AURON), "{name}");
            out(&mut e);
            assert!(!waits(&mut e, AURON), "{name}: held");
            assert_eq!(LIMITS.with_borrow(|l| l.clone()), [(2, 0, 0.0, 3.0)], "{name}");
            assert_eq!(short()[1], (EVENT_RESULT, 2, 1, 1, FROM_RELEASE, 0), "{name}");
            assert_eq!((status().armed, status().chr), (armed, -1), "{name}");
            assert_eq!(ACTIVE.load(Ordering::Acquire), armed == 1, "{name}: the hooks' gate");
        }
    }

    #[test]
    fn a_frontend_that_goes_on_is_never_silent() {
        let _one = fresh();
        let mut e = game();
        shared(&mut e, 0);
        for _ in 0..5 {
            pass(SILENCE_MS);
            frame(&mut e);
        }
        assert_eq!(status().armed, 1);
    }

    #[test]
    fn a_seat_that_comes_here_is_decided_here() {
        let _one = fresh();
        let mut e = game();
        let n = shared(&mut e, 0);
        open(&mut e, LULU);
        assert!(waits(&mut e, LULU) && set_local_actors(1 << LULU));
        assert!(!waits(&mut e, LULU));
        assert_eq!(short()[1], (EVENT_RESULT, 5, 1, 1, FROM_HANDOVER, 0), "this game sends it");
        // a result that came before the seat moved counts
        set_local_actors(0);
        open(&mut e, LULU);
        assert_eq!(inject(n, 5, 2, limit(LULU, 9, 0.0, 0.0)), TAKEN);
        set_local_actors(1 << LULU);
        assert!(!waits(&mut e, LULU));
        assert_eq!(short()[3], (EVENT_RESULT, 5, 2, 1, FROM_OWNER, 9));
        // a window the player has open stays theirs
        open(&mut e, LULU);
        set_local_actors(0);
        assert!(waits(&mut e, LULU));
        call(&mut e, MENU_LIMIT_SET, &[5, 4, 0, 0]);
        assert_eq!(short()[5], (EVENT_RESULT, 5, 3, 0, FROM_PLAYER, 4));
    }

    #[test]
    fn a_role_goes_before_the_seats() {
        let _one = fresh();
        let mut e = game();
        shared(&mut e, 0);
        assert!(set_role(ROLE_OWNER) && !set_role(3) && !set_local_actors(0x80));
        open(&mut e, TIDUS);
        assert_eq!(state_of(&e, TIDUS), 1);
        assert!(set_role(ROLE_WATCHER) && set_local_actors(0x7f));
        open(&mut e, AURON);
        assert_eq!(state_of(&e, AURON), 0);
    }

    #[test]
    fn the_owners_reels_are_told_with_the_words_they_drew_from() {
        let _one = fresh();
        let mut e = game();
        shared(&mut e, 1 << WAKKA);
        call(&mut e, BWAKK_START, &[]);
        assert_eq!(call(&mut e, PADS[2], &[0, 0, 0]), 0x20, "the player's pad");
        call(&mut e, CTRL_LIMIT_TIMER, &[]);
        assert_eq!(e.mem().read::<f32>(TIMER_FRAMES), 1.0, "and time");
        assert_eq!(finish_reels(&mut e), 0x77);
        assert_eq!(short(), [(EVENT_OPEN, 4, 1, 0, 0, 0), (EVENT_RESULT, 4, 1, 0, FROM_PLAYER, 0)]);
        let r = told(1)[0];
        assert_eq!((r.symbols, r.x, r.y), (OWN, 0.0, 20.0));
        assert!((0..BRND_WORDS).all(|k| r.brnd[k] == 1000 + k as u32), "before the game drew");
        // another overlay's call is nobody's reels
        call(&mut e, SET_REEL_RESULT, &[4, REELS, 0, 0]);
        assert_eq!(told(0).len(), 2);
    }

    #[test]
    fn another_players_reels_wait_and_take_the_owners_result() {
        let _one = fresh();
        let mut e = game();
        let n = shared(&mut e, 0);
        call(&mut e, BWAKK_START, &[]);
        for _ in 0..30 {
            pass(16);
            frame(&mut e);
            call(&mut e, CTRL_LIMIT_TIMER, &[]);
            assert!(PADS.iter().all(|&p| call(&mut e, p, &[0, 0, 0]) == 0), "nothing to press");
        }
        assert_eq!(e.mem().read::<f32>(TIMER_FRAMES), 0.0, "the timer stands still");
        assert_eq!(inject(n, 4, 1, reel(THEIRS)), TAKEN);
        call(&mut e, CTRL_LIMIT_TIMER, &[]);
        assert!(e.mem().read::<f32>(TIMER_FRAMES) >= FRAMES_OUT, "and runs out");
        assert_eq!(call(&mut e, PADS[0], &[0, 0, 0]), 0);
        assert_eq!(finish_reels(&mut e), 0x77);
        assert_eq!(REELS_TAKEN.with_borrow(|r| r.clone()), [(THEIRS, 7.5, 20.0, [5000, 5067])]);
        let mut left = [0; SYMBOLS];
        e.mem().read_bytes(REELS, &mut left);
        assert_eq!(left, THEIRS, "in the overlay's own buffer");
        assert_eq!(short(), [(EVENT_OPEN, 4, 1, 1, 0, 0), (EVENT_RESULT, 4, 1, 1, FROM_OWNER, 0)]);
        assert_eq!(call(&mut e, PADS[0], &[0, 0, 0]), 0x20, "the pad is back");
    }

    #[test]
    fn every_kind_of_reels_takes_its_own_spin_only() {
        for kind in 0..4 {
            let _one = fresh();
            let mut e = game();
            let n = shared(&mut e, 0);
            let theirs = spun(kind, [6, 6, 5]);
            open_reels(&mut e, kind);
            for other in (0..4).filter(|&k| k != kind) {
                assert_eq!(inject(n, 4, 1, reel(spun(other, [1; 3]))), INVALID, "{other} for {kind}");
                assert!(reels_wait(&mut e), "{other} for {kind}: still held");
            }
            assert_eq!(inject(n, 4, 1, reel(theirs)), TAKEN, "{kind}");
            assert!(!reels_wait(&mut e), "{kind}");
            finish_reels(&mut e);
            assert_eq!(REELS_TAKEN.with_borrow(|r| r.clone()), [(theirs, 7.5, 20.0, [5000, 5067])], "{kind}");
            assert_eq!(short()[1], (EVENT_RESULT, 4, 1, 1, FROM_OWNER, 0), "{kind}");
        }
    }

    #[test]
    fn an_early_result_for_other_reels_is_none() {
        let _one = fresh();
        let mut e = game();
        let n = shared(&mut e, 0);
        assert_eq!(inject(n, 4, 1, reel(spun(0, [1; 3]))), TAKEN, "what will open is not known yet");
        open_reels(&mut e, 1);
        assert_eq!((status().queued, status().remote), (0, 1));
        assert!(reels_wait(&mut e), "held on");
        assert_eq!(inject(n, 4, 1, reel(spun(1, [5; 3]))), TAKEN, "its real one still counts");
        assert!(!reels_wait(&mut e));
        finish_reels(&mut e);
        assert_eq!(REELS_TAKEN.with_borrow(|r| r[0].0), spun(1, [5; 3]));
        // with the seat here by then, this game's player has them
        assert_eq!(inject(n, 4, 2, reel(spun(0, [1; 3]))), TAKEN);
        assert!(set_local_actors(1 << WAKKA));
        open_reels(&mut e, 1);
        assert_eq!((status().queued, status().remote), (0, 0));
        assert_eq!(call(&mut e, PADS[2], &[0, 0, 0]), 0x20);
    }

    #[test]
    fn an_early_result_counts_though_the_seat_comes_here() {
        let _one = fresh();
        let mut e = game();
        let n = shared(&mut e, 0);
        for chr in [TIDUS, AURON, LULU] {
            assert_eq!(inject(n, u32::from(chr), 1, limit(chr, 1, 2.25, 4.0)), TAKEN);
        }
        assert_eq!(inject(n, 4, 1, reel(THEIRS)), TAKEN);
        assert!(set_local_actors(0x7f));
        for chr in [TIDUS, AURON, LULU] {
            let (c, from) = (u32::from(chr), told(0).len());
            open(&mut e, chr);
            assert_eq!(state_of(&e, chr), 0, "{chr}: decided already, nothing to press");
            assert!(!waits(&mut e, chr), "{chr}");
            assert_eq!(LIMITS.with_borrow(|l| *l.last().unwrap()), (c, 1, 2.25, 4.0));
            let want = [(EVENT_OPEN, c, 1, 1, 0, 0), (EVENT_RESULT, c, 1, 1, FROM_OWNER, 1)];
            assert_eq!(short()[from..], want, "not this game's to send");
        }
        open_reels(&mut e, 0);
        assert!(call(&mut e, PADS[2], &[0, 0, 0]) == 0 && !reels_wait(&mut e));
        finish_reels(&mut e);
        assert_eq!(REELS_TAKEN.with_borrow(|r| r.clone()), [(THEIRS, 7.5, 20.0, [5000, 5067])]);
        assert_eq!(short()[7], (EVENT_RESULT, 4, 1, 1, FROM_OWNER, 0));
        // the next one is this player's
        open(&mut e, TIDUS);
        assert_eq!((state_of(&e, TIDUS), status().remote, status().queued), (1, 0, 0));
    }

    #[test]
    fn reels_nobody_answers_for_run_out_by_themselves() {
        let _one = fresh();
        let mut e = game();
        shared(&mut e, 0);
        call(&mut e, BWAKK_START, &[]);
        pass(u64::from(TIMEOUT_MS));
        frame(&mut e);
        call(&mut e, CTRL_LIMIT_TIMER, &[]);
        assert!(e.mem().read::<f32>(TIMER_FRAMES) >= FRAMES_OUT);
        assert_eq!(call(&mut e, PADS[2], &[0, 0, 0]), 0, "nobody here stops them");
        finish_reels(&mut e);
        assert_eq!(REELS_TAKEN.with_borrow(|r| r.clone()), [(OWN, 0.0, 20.0, [1000, 1067])], "real symbols");
        assert_eq!(short()[1], (EVENT_RESULT, 4, 1, 1, FROM_TIMEOUT, 0));
    }

    #[test]
    fn reels_let_go_are_the_local_players() {
        for (name, out, told_from) in [
            ("disarm", (|| disarm()) as fn(), None),
            ("a load", leave, None),
            ("the seat", || assert!(set_local_actors(1 << WAKKA)), Some(FROM_PLAYER)),
        ] {
            let _one = fresh();
            let mut e = game();
            shared(&mut e, 0);
            call(&mut e, BWAKK_START, &[]);
            call(&mut e, CTRL_LIMIT_TIMER, &[]);
            assert_eq!(e.mem().read::<f32>(TIMER_FRAMES), 0.0, "{name}");
            out();
            call(&mut e, CTRL_LIMIT_TIMER, &[]);
            assert_eq!(e.mem().read::<f32>(TIMER_FRAMES), 1.0, "{name}: the timer goes on");
            assert_eq!(call(&mut e, PADS[2], &[0, 0, 0]), 0x20, "{name}");
            finish_reels(&mut e);
            assert_eq!(REELS_TAKEN.with_borrow(|r| r[0].0), OWN, "{name}");
            assert_eq!(told(0).get(1).map(|r| r.from), told_from, "{name}");
        }
    }

    #[test]
    fn a_battle_is_counted_whole_or_not_at_all() {
        let _one = fresh();
        let mut e = game();
        // armed in the middle of a battle: that one is played as ever
        battle(&mut e);
        assert!(arm(0));
        open(&mut e, TIDUS);
        assert_eq!((state_of(&e, TIDUS), status().running, told(0)), (1, 0, vec![]));
        call(&mut e, MENU_LIMIT_SET, &[0, 1, 0, 0]);
        // a call that starts none, then the next one
        STATUS.set(&mut e.mem(), 0);
        call(&mut e, BATTLE_EXE, &[0, 0, 0, 9]);
        assert_eq!(status().running, 0);
        let first = battle(&mut e);
        assert_eq!(status().running, 1);
        open(&mut e, TIDUS);
        inject(first, 0, 2, limit(TIDUS, 1, 0.0, 3.0));
        // its end drops what was held and queued, and the next battle counts from 1
        STATUS.set(&mut e.mem(), 0);
        frame(&mut e);
        let s = status();
        assert_eq!((s.running, s.chr, s.queued, s.battle), (0, -1, 0, first));
        assert_eq!(battle(&mut e), first + 1);
        open(&mut e, TIDUS);
        assert_eq!((status().seq, inject(first, 0, 1, limit(TIDUS, 1, 0.0, 3.0))), (1, NOT_NOW));
        // a battle started over it, too
        assert_eq!(battle(&mut e), first + 2);
        assert_eq!((status().chr, status().running), (-1, 1));
    }

    #[test]
    fn the_ring_keeps_the_newest() {
        let _one = fresh();
        let mut e = game();
        shared(&mut e, 0x7f);
        let rounds = EVENTS as u64;
        for _ in 0..rounds {
            open(&mut e, TIDUS);
            call(&mut e, MENU_LIMIT_SET, &[0, 1, 0, 0]);
        }
        let mut out = [Event::NONE; 5];
        let (n, lost) = events_into(0, &mut out);
        assert_eq!((n, lost, out[0].id), (5, rounds, rounds + 1));
        let (n, lost) = events_into(2 * rounds - 1, &mut out);
        assert_eq!((n, lost, out[0].id, out[0].seq), (1, 0, 2 * rounds, EVENTS as i32));
        assert_eq!(events_into(2 * rounds, &mut out).0, 0);
        assert_eq!(events_into(u64::MAX, &mut out), (0, 0));
        assert_eq!(u64::from(status().events), 2 * rounds);
    }

    #[test]
    fn the_hooks_find_every_port() {
        register(&mut ffx_host::ports::table());
    }
}
