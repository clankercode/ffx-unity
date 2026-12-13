// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B283, blitz-techcopy): optional auto Tech Copy in blitzball matches.
//
// Header block: native/include/ffx_unity_blitz.h (`ffxu_set_blitz_auto_techcopy`).

//! Auto Tech Copy: presses the game's Confirm for the player when a blitzball Tech Copy chance comes, inside the
//! game's own window, the way a player's press arrives (the C key in the keyboard state the game polls). It never
//! writes guest memory: the game's script still decides who learns the technique, and the copy can still fail.
//!
//! ## The window, from `bltz0000` (`bltz0002`'s numbers shift as [`crate::blitz::Layout::number`] says)
//!
//! - Worker 24 entry 7, requested when an opponent uses a technique: when `v141` (the swimmers of ours who could
//!   learn it, listed in `v140`) is not 0 and the user `v142` is an opponent (slot 8 or more), it sets `v144 = 1`
//!   (the window is open) and `v219 = 1` (its first half), and slides the "Techcopy!" banner (sprite 127) in.
//! - Worker 36 entry 6 (and the swimmers' copies of it) then waits 16 frames, sets `v219 = 2` (the second half), waits
//!   16 more, and closes the window: `v144 = 0`, `v219 = 3`, banner away (worker 24 entry 9).
//! - Worker 33 entry 1 runs every tick while `v253 == 0`: while `v144 == 1` and `PadIsHeld(5)` (`Native_004c`,
//!   `0x0085e130`: bit 5 of the mapped held buttons, 0x20, the Confirm button), it keeps the half in `v139`, closes
//!   the window (`v144 = 0`) and requests worker 24 entry 8.
//! - Worker 24 entry 8: a press in the first half (`v139 != 2`) fails (`v600 = 0`, no message). In the second half a
//!   learner is drawn from the list (`v143 = v140[Random(v141)]`) and the levels compared (`v8[v173[...]]`): a
//!   learner below the user learns with `Random(10) < 2`, an equal one with `Random(10) < 5`, a higher one always.
//!   `v600 = 1` is a copy: the "learns a new tech" message (window 6, while `v214 == 0`, not at half end), and the
//!   learner's bit `v111` (the technique) set in `v97[v143]` (ids up to 30) or `v98[v143]` (`v111 - 30`). `v600 = 0`
//!   is a miss: the "Techcopy failed" message (also only while `v214 == 0`).
//!
//! So a press can only work in the window's second 16 frames; FFXU holds Confirm from the first update it sees
//! `v219 == 2` with the window open until the game takes the press (the window closes), never in the first half,
//! never outside the window.
//!
//! Off (the default) the observer returns after one atomic load: no guest reads and no key, as before this lane.

use std::sync::atomic::{AtomicBool, AtomicU16, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

use crate::battle::Source;
use crate::blitz::MatchVars;

/// The game's Confirm on the keyboard (`DirectInput` scan code of C, the default table's Confirm key).
pub const CONFIRM_SCAN: u8 = 0x2e;

/// The match variables the rule reads, by `bltz0000` number.
mod v {
    /// Per slot: the player (an id into the player dictionary).
    pub const PLAYER: u32 = 173;
    /// Learned techniques 1-30, a bit each, per slot.
    pub const LEARNED_LOW: u32 = 97;
    /// Learned techniques 31-60 (`bit = id - 30`), per slot.
    pub const LEARNED_HIGH: u32 = 98;
    /// The technique being used.
    pub const TECH: u32 = 111;
    /// The swimmers of ours who could learn it (`v140[0..v141]`).
    pub const CANDIDATES: u32 = 140;
    pub const CANDIDATE_COUNT: u32 = 141;
    /// The window: 1 open.
    pub const OPEN: u32 = 144;
    /// The window's half: 1 first, 2 second (the right time), 3 over.
    pub const PHASE: u32 = 219;
}

/// The window's half when a press can work.
pub const PRESS_PHASE: i32 = 2;
/// Updates a press waits for its result before it counts as a miss: the game's copy sets the learned bit after its
/// banner pulse (about 16 frames); a miss sets nothing.
pub const RESULT_UPDATES: u32 = 90;
/// Updates FFXU holds Confirm at most (the second half is 16 frames).
pub const MAX_HOLD: u32 = 24;
const SLOTS: u32 = 16;

static ENABLED: AtomicBool = AtomicBool::new(false);
/// Developer watch (`--blitz-techcopy-watch`): count the windows and the presses the game takes even with the setting
/// off (read-only; FFXU presses nothing unless enabled).
static WATCH: AtomicBool = AtomicBool::new(false);

/// Turns auto Tech Copy on or off (default off). Safe at any time; off lets go of a held press at the next update.
pub fn set_enabled(on: bool) {
    ENABLED.store(on, Ordering::Release);
}

#[must_use]
pub fn enabled() -> bool {
    ENABLED.load(Ordering::Acquire)
}

pub fn set_watch(on: bool) {
    WATCH.store(on, Ordering::Release);
}

/// What one update of a match shows of the window (read-only).
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Sample {
    pub open: bool,
    pub phase: i32,
    /// The technique (`v111`), 0 unknown.
    pub tech: u8,
    /// Bit `s`: slot `s` could learn it (`v140[0..v141]`).
    pub candidates: u16,
    /// Bit `s`: slot `s` has the watched technique learned (only the watched slots are read).
    pub learned: u16,
    /// Per slot: the player (`v173`), 0xff unknown (only the watched slots are read).
    pub players: [u8; SLOTS as usize],
}

/// What happened this update.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Event {
    /// The window opened.
    Chance { tech: u8 },
    /// FFXU started holding Confirm.
    Press,
    /// The game took a press in the window's second half (`by_ffxu`: FFXU held it).
    Taken { by_ffxu: bool },
    /// The game took a press in the first half: a sure miss (only the player's own press can do this).
    Early,
    /// A copy: `slot` learned `tech`.
    Copied { tech: u8, slot: u8, player: u8 },
    /// No one learned it.
    Missed { tech: u8 },
}

/// The record's counters (`ffx_unity_blitz.h`, bytes 788..800).
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Counts {
    pub chances: u16,
    pub presses: u16,
    pub taken: u16,
    pub copied: u16,
    pub missed: u16,
    /// The last result's technique (0 none) and learner's player id (0xff none or a miss).
    pub last_tech: u8,
    pub last_player: u8,
    /// Bit 0: the window is open; bit 1: FFXU holds Confirm; bit 2: auto Tech Copy is on.
    pub state: u8,
    pub phase: u8,
}

#[derive(Debug, Clone, Copy)]
struct Pending {
    tech: u8,
    slots: u16,
    learned: u16,
    waited: u32,
}

/// The rule, fed one [`Sample`] per update: pure, so the tests drive it without a game.
#[derive(Debug, Clone, Copy)]
pub struct Tracker {
    open: bool,
    phase: i32,
    holding: bool,
    held: u32,
    tech: u8,
    slots: u16,
    learned: u16,
    pending: Option<Pending>,
    pub counts: Counts,
}

impl Default for Tracker {
    fn default() -> Self {
        Self {
            open: false,
            phase: 0,
            holding: false,
            held: 0,
            tech: 0,
            slots: 0,
            learned: 0,
            pending: None,
            counts: Counts { last_player: 0xff, ..Counts::default() },
        }
    }
}

/// Whether FFXU presses now: only with the setting on, the window open and in its second half.
#[must_use]
pub fn should_press(enabled: bool, open: bool, phase: i32) -> bool {
    enabled && open && phase == PRESS_PHASE
}

impl Tracker {
    /// The slots and technique whose learned bits the next [`Sample`] should carry (`None`: none needed).
    #[must_use]
    pub fn watching(&self) -> Option<(u16, u8)> {
        if let Some(p) = self.pending {
            return Some((p.slots, p.tech));
        }
        (self.open && self.slots != 0).then_some((self.slots, self.tech))
    }

    /// One update: returns whether to hold Confirm, and reports what happened through `event`.
    pub fn step(&mut self, enabled: bool, s: Sample, mut event: impl FnMut(Event)) -> bool {
        let was_open = self.open;
        let was_phase = self.phase;
        let was_holding = self.holding;
        // a result still waited for when the next window opens is settled first
        if s.open && !was_open {
            if let Some(p) = self.pending.take() {
                self.settle(p, s.learned, &mut event);
            }
            self.counts.chances = self.counts.chances.wrapping_add(1);
            self.tech = s.tech;
            self.slots = s.candidates;
            self.learned = s.learned & s.candidates;
            event(Event::Chance { tech: s.tech });
        }
        if was_open && s.open && s.candidates != 0 {
            self.slots = s.candidates;
        }
        // the window closed before its time: the game took a press (w33 sets v144 = 0 and keeps v219)
        if was_open && !s.open && s.phase == was_phase && (was_phase == 1 || was_phase == PRESS_PHASE) {
            if was_phase == PRESS_PHASE {
                self.counts.taken = self.counts.taken.wrapping_add(1);
                event(Event::Taken { by_ffxu: was_holding });
                self.pending = Some(Pending { tech: self.tech, slots: self.slots, learned: self.learned, waited: 0 });
            } else {
                event(Event::Early);
                self.counts.missed = self.counts.missed.wrapping_add(1);
                self.counts.last_tech = self.tech;
                self.counts.last_player = 0xff;
                event(Event::Missed { tech: self.tech });
            }
        }
        self.open = s.open;
        self.phase = s.phase;
        let mut hold = should_press(enabled, s.open, s.phase);
        if hold {
            self.held += 1;
            if self.held > MAX_HOLD {
                hold = false;
            }
        } else {
            self.held = 0;
        }
        if hold && !was_holding {
            self.counts.presses = self.counts.presses.wrapping_add(1);
            event(Event::Press);
        }
        self.holding = hold;
        if let Some(mut p) = self.pending {
            let new = s.learned & p.slots & !p.learned;
            if new != 0 {
                self.pending = None;
                #[allow(clippy::cast_possible_truncation)] // below 16
                let slot = new.trailing_zeros() as u8;
                self.counts.copied = self.counts.copied.wrapping_add(1);
                self.counts.last_tech = p.tech;
                self.counts.last_player = s.players[usize::from(slot)];
                event(Event::Copied { tech: p.tech, slot, player: s.players[usize::from(slot)] });
            } else {
                p.waited += 1;
                if p.waited >= RESULT_UPDATES {
                    self.pending = None;
                    self.settle(p, s.learned, &mut event);
                } else {
                    self.pending = Some(p);
                }
            }
        }
        self.counts.state = u8::from(self.open) | (u8::from(self.holding) << 1) | (u8::from(enabled) << 2);
        #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // clamped
        {
            self.counts.phase = self.phase.clamp(0, 255) as u8;
        }
        hold
    }

    fn settle(&mut self, p: Pending, learned: u16, event: &mut impl FnMut(Event)) {
        let new = learned & p.slots & !p.learned;
        if new == 0 {
            self.counts.missed = self.counts.missed.wrapping_add(1);
            self.counts.last_tech = p.tech;
            self.counts.last_player = 0xff;
            event(Event::Missed { tech: p.tech });
        }
    }

    /// Back to no window: lets go of the key (a match that ended, a stop).
    pub fn clear(&mut self) {
        let counts = self.counts;
        *self = Self { counts: Counts { state: 0, phase: 0, ..counts }, ..Self::default() };
    }
}

/// Reads the window, the candidates and (for `watch`'s slots) the learned bits and players: read-only.
pub fn sample<S: Source>(src: &S, vars: &MatchVars, watch: Option<(u16, u8)>) -> Sample {
    let get = |n: u32, i: u32| vars.get(src, n, i);
    let mut s = Sample { players: [0xff; SLOTS as usize], ..Sample::default() };
    s.open = get(v::OPEN, 0) == Some(1);
    s.phase = get(v::PHASE, 0).unwrap_or(0);
    if s.open {
        #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // 1..=60
        {
            s.tech = get(v::TECH, 0).filter(|t| (1..=60).contains(t)).map_or(0, |t| t as u8);
        }
        let n = get(v::CANDIDATE_COUNT, 0).unwrap_or(0).clamp(0, 16);
        #[allow(clippy::cast_sign_loss)] // clamped
        for i in 0..n as u32 {
            if let Some(slot) = get(v::CANDIDATES, i).filter(|s| (0..16).contains(s)) {
                s.candidates |= 1 << slot;
            }
        }
    }
    let (slots, tech) = match watch {
        Some(w) => w,
        None if s.open => (s.candidates, s.tech),
        None => return s,
    };
    if !(1..=60).contains(&tech) {
        return s;
    }
    let (n, bit) = if tech <= 30 { (v::LEARNED_LOW, u32::from(tech)) } else { (v::LEARNED_HIGH, u32::from(tech) - 30) };
    for slot in 0..SLOTS {
        if slots & (1 << slot) == 0 {
            continue;
        }
        #[allow(clippy::cast_sign_loss)] // the script's own bit mask
        if get(n, slot).is_some_and(|m| (m as u32) & (1 << bit) != 0) {
            s.learned |= 1 << slot;
        }
        #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // clamped
        {
            s.players[slot as usize] = get(v::PLAYER, slot).map_or(0xff, |p| p.clamp(0, 255) as u8);
        }
    }
    s
}

fn tracker() -> &'static Mutex<Tracker> {
    static T: OnceLock<Mutex<Tracker>> = OnceLock::new();
    T.get_or_init(|| Mutex::new(Tracker::default()))
}

/// Whether the tracker has anything held or open (so the observer clears it once after the match or the setting ends).
static LIVE: AtomicBool = AtomicBool::new(false);
/// The scan code FFXU holds (`0x100 | scan`), 0 none: the bridge merges it into the keyboard the game reads.
static HELD: AtomicU16 = AtomicU16::new(0);

/// The key FFXU holds for the game now, if any (read by the platform's keyboard state).
#[must_use]
pub fn held_key() -> Option<u8> {
    let h = HELD.load(Ordering::Acquire);
    #[allow(clippy::cast_possible_truncation)] // the low byte
    (h & 0x100 != 0).then_some(h as u8)
}

fn hold(on: bool) {
    HELD.store(if on { 0x100 | u16::from(CONFIRM_SCAN) } else { 0 }, Ordering::Release);
}

/// The counters for the blitz record.
#[must_use]
pub fn counts() -> Counts {
    tracker().lock().unwrap_or_else(PoisonError::into_inner).counts
}

/// Clears everything on game stop.
pub fn reset() {
    hold(false);
    LIVE.store(false, Ordering::Release);
    *tracker().lock().unwrap_or_else(PoisonError::into_inner) = Tracker::default();
}

fn log(e: Event, update: u32) {
    match e {
        Event::Chance { tech } => eprintln!("ffxu blitz techcopy: u{update} chance (tech {tech})"),
        Event::Press => eprintln!("ffxu blitz techcopy: u{update} press (second half)"),
        Event::Taken { by_ffxu } => {
            eprintln!("ffxu blitz techcopy: u{update} press taken ({})", if by_ffxu { "ffxu" } else { "player" });
        }
        Event::Early => eprintln!("ffxu blitz techcopy: u{update} press taken in the first half (too early)"),
        Event::Copied { tech, slot, player } => {
            eprintln!("ffxu blitz techcopy: u{update} copied: tech {tech} by slot {slot} (player {player})");
        }
        Event::Missed { tech } => eprintln!("ffxu blitz techcopy: u{update} missed: tech {tech}"),
    }
}

/// Registers the update-boundary observer (before the blitz record's, so the record carries this update's counts).
/// Off and unwatched: one atomic load an update.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let on = ENABLED.load(Ordering::Acquire);
        if !on && !WATCH.load(Ordering::Relaxed) {
            if LIVE.swap(false, Ordering::AcqRel) {
                hold(false);
                tracker().lock().unwrap_or_else(PoisonError::into_inner).clear();
            }
            return;
        }
        let Some(arena) = weak.upgrade() else { return };
        let mut t = tracker().lock().unwrap_or_else(PoisonError::into_inner);
        let vars = MatchVars::find(&arena);
        let Some(vars) = vars else {
            if LIVE.swap(false, Ordering::AcqRel) {
                hold(false);
                t.clear();
            }
            return;
        };
        LIVE.store(true, Ordering::Release);
        let s = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| sample(&arena, &vars, t.watching())))
            .unwrap_or_default();
        let update = snap.update;
        let press = t.step(on, s, |e| log(e, update));
        hold(press);
    }));
}

#[cfg(test)]
mod tests {
    use super::*;

    fn open(phase: i32) -> Sample {
        Sample { open: true, phase, tech: 17, candidates: 0b101, players: [0xff; 16], ..Sample::default() }
    }

    fn closed(phase: i32) -> Sample {
        Sample { open: false, phase, tech: 17, players: [0xff; 16], ..Sample::default() }
    }

    fn run(t: &mut Tracker, on: bool, s: Sample) -> (bool, Vec<Event>) {
        let mut ev = Vec::new();
        let h = t.step(on, s, |e| ev.push(e));
        (h, ev)
    }

    #[test]
    fn presses_only_in_the_windows_second_half() {
        assert!(!should_press(true, false, 0));
        assert!(!should_press(true, true, 1), "the first half is a sure miss");
        assert!(should_press(true, true, 2));
        assert!(!should_press(true, true, 3));
        assert!(!should_press(true, false, 2), "a closed window takes no press");
        let mut t = Tracker::default();
        assert!(!run(&mut t, true, closed(0)).0);
        let (h, ev) = run(&mut t, true, open(1));
        assert!(!h);
        assert_eq!(ev, vec![Event::Chance { tech: 17 }]);
        for _ in 0..15 {
            assert!(!run(&mut t, true, open(1)).0, "nothing held through the first half");
        }
        let (h, ev) = run(&mut t, true, open(2));
        assert!(h);
        assert_eq!(ev, vec![Event::Press]);
        assert!(run(&mut t, true, open(2)).0, "held until the game takes it");
        // the game took it: the window closes in the second half
        let (h, ev) = run(&mut t, true, closed(2));
        assert!(!h, "let go as soon as the window closes");
        assert_eq!(ev, vec![Event::Taken { by_ffxu: true }]);
        assert_eq!((t.counts.chances, t.counts.presses, t.counts.taken), (1, 1, 1));
    }

    #[test]
    fn off_never_presses() {
        let mut t = Tracker::default();
        for s in [closed(0), open(1), open(1), open(2), open(2), closed(3)] {
            assert!(!run(&mut t, false, s).0);
        }
        assert_eq!((t.counts.chances, t.counts.presses, t.counts.taken), (1, 0, 0));
        // a window that runs out (v219 = 3) took no press
        assert!(t.pending.is_none());
        assert_eq!(t.counts.missed, 0, "no press, no result");
    }

    #[test]
    fn a_copy_is_the_learned_bit_of_a_candidate() {
        let mut t = Tracker::default();
        run(&mut t, true, open(1));
        run(&mut t, true, open(2));
        run(&mut t, true, closed(2));
        assert_eq!(t.watching(), Some((0b101, 17)));
        // the banner pulse: nothing yet
        for _ in 0..10 {
            assert!(run(&mut t, true, closed(2)).1.is_empty());
        }
        // a bit of a player who was not a candidate (slot 1) is not this copy
        let mut other = closed(2);
        other.learned = 0b010;
        assert!(run(&mut t, true, other).1.is_empty(), "only a candidate's new bit is a copy");
        let mut s = closed(2);
        s.learned = 0b110;
        s.players[2] = 33;
        let (_, ev) = run(&mut t, true, s);
        assert_eq!(ev, vec![Event::Copied { tech: 17, slot: 2, player: 33 }]);
        assert_eq!((t.counts.copied, t.counts.missed, t.counts.last_tech, t.counts.last_player), (1, 0, 17, 33));
        assert_eq!(t.watching(), None);
    }

    #[test]
    fn no_new_bit_is_a_miss() {
        let mut t = Tracker::default();
        run(&mut t, true, open(1));
        run(&mut t, true, open(2));
        run(&mut t, true, closed(2));
        let mut missed = 0;
        for _ in 0..RESULT_UPDATES {
            missed += run(&mut t, true, closed(2)).1.iter().filter(|e| matches!(e, Event::Missed { .. })).count();
        }
        assert_eq!(missed, 1);
        assert_eq!((t.counts.copied, t.counts.missed, t.counts.last_player), (0, 1, 0xff));
    }

    #[test]
    fn a_players_early_press_is_counted_and_ffxu_never_holds_into_the_next_window() {
        let mut t = Tracker::default();
        run(&mut t, true, open(1));
        // the player pressed in the first half: the game closed the window keeping v219 = 1
        let (h, ev) = run(&mut t, true, closed(1));
        assert!(!h);
        assert_eq!(ev, vec![Event::Early, Event::Missed { tech: 17 }]);
        assert_eq!((t.counts.missed, t.counts.copied, t.counts.presses), (1, 0, 0), "a player's early press is a miss");
        // the next window starts in its first half again: no press carried over
        assert!(!run(&mut t, true, open(1)).0);
        assert_eq!(t.counts.chances, 2);
    }

    #[test]
    fn the_hold_is_capped_and_off_mid_window_lets_go() {
        let mut t = Tracker::default();
        run(&mut t, true, open(1));
        let mut held = 0;
        for _ in 0..(MAX_HOLD + 10) {
            if run(&mut t, true, open(2)).0 {
                held += 1;
            }
        }
        assert_eq!(held, MAX_HOLD);
        let mut t = Tracker::default();
        run(&mut t, true, open(1));
        assert!(run(&mut t, true, open(2)).0);
        assert!(!run(&mut t, false, open(2)).0, "turned off: let go at once");
    }
}
