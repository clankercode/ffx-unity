// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B333, double-input-speed): real-time input repeat clock and TOGetPadStatus edge continuity.
//
// At game speeds > x1 (x4, x8, x16), two mechanisms in FFX cause single presses to double-register:
// 1. `inputGetCurTime` (`0x0063_0c60`) returns `GetTime() - g_AppStartTime` in sped-up game time.
//    Every repeat timer (`TOGetPadStatus` 0.2333s/0.100s in battle, `Pad_RepeatButton` 0.400s/0.1667s
//    in field menus and Sphere Grid, `TOMenuGetPadStatus` 0.4667s/0.1667s for stick menus, and
//    `InputManager_UpdateHoldTimers` 0.2333s/0.100s) therefore runs at Sx speed, causing a normal
//    80-120 ms human tap or a multi-subtick `TapUpdates` to fire 2-4+ repeats.
// 2. `TOGetPadStatus` (`0x008b_7cd0`) zeroes `0x025d_09d2` (`prev`) and `0x025d_09e2` (`prev_alt`)
//    whenever `g_TOPadGetCtrl == 0` (during submenu/target-open transitions). At x4+ those transitions
//    finish in 15-75 ms real time (or inside a single multi-tick `updateFFX` loop); if Confirm or
//    Back is still physically held when `g_TOPadGetCtrl` returns to 1, `(h ^ 0) & h` synthesizes a
//    second `trg` edge from the same press.
//
// Both hooks only engage on the real clock (`clock.is_real()`). Virtual-clock runs (sweep,
// world_audit, deterministic replays) pass straight through untouched.

use std::sync::{Arc, Mutex, OnceLock};
use std::time::Instant;

use ffx_bridge::Mem as _;
use ffx_host::arena::ArenaMem;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

pub(crate) const INPUT_GET_CUR_TIME: u32 = 0x0063_0c60;
pub(crate) const TO_GET_PAD_STATUS: u32 = 0x008b_7cd0;
pub(crate) const ABMAP_READ_PAD: u32 = 0x00a5_7520;

const TO_PAD_BASE: u32 = 0x025d_09c0;
const TO_PAD_CTRL: u32 = TO_PAD_BASE;
const TO_PAD_CTRL_ALT: u32 = TO_PAD_BASE + 1;
const TO_PAD_CNT: u32 = TO_PAD_BASE + 2;
const TO_PAD_HELD: u32 = TO_PAD_BASE + 0x12;
const TO_PAD_ALT_HELD: u32 = TO_PAD_BASE + 0x22;
const TO_PAD_ACC: u32 = 0x025d_0a00;
const TO_PAD_LAST: u32 = 0x025d_0a40;

const TK_GET_CONTROLER_HIST: u32 = 0x0088_8d70;
const TK_GET_CONTROLER_ANALOG_HIST: u32 = 0x0088_8c20;

#[derive(Debug, Default)]
struct ClockState {
    epoch: Option<Instant>,
    paused_ns: u64,
    hold_started: Option<Instant>,
}

/// Monotonic unscaled wall clock for input hold/repeat timers, freezing cleanly during frame-boundary pauses
/// so every thread (including `AsyncControllerTaskManager_ThreadMain`) observes a strictly monotonic clock.
#[derive(Debug, Default)]
pub(crate) struct RealInputClock {
    state: Mutex<ClockState>,
}

impl RealInputClock {
    pub(crate) fn reset(&self) {
        let mut st = self
            .state
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        *st = ClockState::default();
    }

    pub(crate) fn begin_wall_hold_at(&self, now: Instant) {
        let mut st = self
            .state
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        st.epoch.get_or_insert(now);
        st.hold_started.get_or_insert(now);
    }

    pub(crate) fn end_wall_hold_at(&self, now: Instant) {
        let mut st = self
            .state
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        if let Some(since) = st.hold_started.take() {
            let ns = u64::try_from(now.saturating_duration_since(since).as_nanos()).unwrap_or(u64::MAX);
            st.paused_ns = st.paused_ns.saturating_add(ns);
        }
    }

    #[cfg(test)]
    pub(crate) fn discount_wall_hold(&self, held: std::time::Duration) {
        let mut st = self
            .state
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        let ns = u64::try_from(held.as_nanos()).unwrap_or(u64::MAX);
        st.paused_ns = st.paused_ns.saturating_add(ns);
    }

    pub(crate) fn now_secs_at(&self, now: Instant) -> f32 {
        let mut st = self
            .state
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        let start = *st.epoch.get_or_insert(now);
        let effective = st.hold_started.unwrap_or(now);
        let elapsed_ns = u64::try_from(effective.saturating_duration_since(start).as_nanos())
            .unwrap_or(u64::MAX);
        let active_ns = elapsed_ns.saturating_sub(st.paused_ns);
        #[allow(clippy::cast_precision_loss, clippy::cast_possible_truncation)] // matches game's f32 inputGetCurTime
        let secs = (active_ns as f64 * 1e-9) as f32;
        secs
    }

    pub(crate) fn now_secs(&self) -> f32 {
        self.now_secs_at(Instant::now())
    }
}

/// RAII guard freezing `RealInputClock` while the game thread is parked at the frame boundary.
pub(crate) struct WallHoldGuard;

impl Drop for WallHoldGuard {
    fn drop(&mut self) {
        clock().end_wall_hold_at(Instant::now());
    }
}

/// Tracks the live physical pad held bits across `TOGetPadStatus` ticks where `g_TOPadGetCtrl == 0`.
#[derive(Debug, Default, Clone, Copy)]
pub(crate) struct ToPadTracker {
    pub(crate) prev_held: u16,
    pub(crate) prev_alt: u16,
    pub(crate) inactive_gap: bool,
}

impl ToPadTracker {
    pub(crate) fn reset(&mut self) {
        *self = Self::default();
    }

    /// Computes the chosen physical held word from raw `TkGetControlerHist` and analog stick bytes,
    /// matching `TOGetPadStatus` (`tolib.rs:4073-4145`).
    #[must_use]
    pub(crate) fn combine_pad_and_stick(h: u16, sx: u8, sy: u8) -> u16 {
        let mut alt = h & 0x0fff;
        if sy < 0x18 {
            alt |= 0x1000;
        }
        if sy > 0xe8 {
            alt |= 0x4000;
        }
        if sx < 0x18 {
            alt |= 0x8000;
        }
        if sx > 0xe8 {
            alt |= 0x2000;
        }
        if h & 0xf000 == 0 { alt } else { h }
    }

    /// Updates tracker and `TOGetPadStatus` per-button repeat accumulators on an inactive tick
    /// (`g_TOPadGetCtrl == 0 && 0x025d_09c1 == 0`) after the original cleared the pad words.
    ///
    /// Intersects `prev_held` / `prev_alt` with `chosen` rather than overwriting: buttons that were
    /// already active stay set (preventing phantom re-triggers across `ctrl == 0`), buttons released
    /// during the gap clear cleanly, and fresh presses that begin during `ctrl == 0` stay clear so
    /// the next active tick never swallows them.
    pub(crate) fn record_inactive<M: ffx_bridge::Mem>(&mut self, mem: &mut M, chosen: u16, now_secs: f32) {
        self.prev_held &= chosen;
        self.prev_alt &= chosen;
        self.inactive_gap = true;
        for k in 0..16u32 {
            let bit = 1u16 << k;
            if bit == 0x0800 || bit == 0x0100 {
                continue;
            }
            if chosen & bit == 0 {
                mem.write(mem.rebase(TO_PAD_CNT + k), 0u8);
                mem.write(mem.rebase(TO_PAD_ACC + 4 * k), 0.0f32);
            }
            mem.write(mem.rebase(TO_PAD_LAST + 4 * k), now_secs);
        }
    }

    /// Restores physical `prev` before an active `TOGetPadStatus` tick if an inactive gap cleared it.
    pub(crate) fn restore_before_active<M: ffx_bridge::Mem>(&mut self, mem: &mut M) {
        if self.inactive_gap {
            mem.write(mem.rebase(TO_PAD_HELD), self.prev_held);
            mem.write(mem.rebase(TO_PAD_ALT_HELD), self.prev_alt);
            self.inactive_gap = false;
        }
    }

    /// Captures final held words after an active `TOGetPadStatus` tick.
    pub(crate) fn record_after_active<M: ffx_bridge::Mem>(&mut self, mem: &M) {
        self.prev_held = mem.read(mem.rebase(TO_PAD_HELD));
        self.prev_alt = mem.read(mem.rebase(TO_PAD_ALT_HELD));
    }
}

/// Real-time repeat pacer for the Sphere Grid's `AbmapReadPad` (`0x00a5_7520`), whose native
/// implementation counts frames (6 frames initial delay, then `repeat` every frame and `first`
/// every 3rd frame). At 30 Hz (x1) that is 0.200 s initial delay, 1/30 s `repeat` (`AbmapTryChangePlayer`),
/// and 0.100 s `first` (`AbmapPadCtrl` cursor/scrolling).
#[derive(Debug, Default, Clone, Copy)]
pub(crate) struct AbmapRepeatTracker {
    active: [bool; 16],
    next_repeat: [f64; 16],
    next_first: [f64; 16],
}

impl AbmapRepeatTracker {
    const INITIAL_DELAY: f64 = 6.0 / 30.0;
    const REPEAT_INTERVAL: f64 = 1.0 / 30.0;
    const FIRST_INTERVAL: f64 = 3.0 / 30.0;
    const EPS: f64 = 1e-4;

    pub(crate) fn reset(&mut self) {
        *self = Self::default();
    }

    /// Computes `(repeat, first)` for `AbmapReadPad` from its already-computed `now` and `pressed`
    /// words at monotonic wall time `now_secs`.
    #[must_use]
    pub(crate) fn step(&mut self, now: u16, pressed: u16, now_secs: f64) -> (u16, u16) {
        let mut repeat = 0u16;
        let mut first = 0u16;
        for i in 0..16 {
            let m = 1u16 << i;
            if pressed & m != 0 {
                repeat |= m;
                first |= m;
                self.active[i] = true;
                self.next_repeat[i] = now_secs + Self::INITIAL_DELAY;
                self.next_first[i] = now_secs + Self::INITIAL_DELAY;
            } else if now & m != 0 {
                if self.active[i] {
                    if now_secs + Self::EPS >= self.next_repeat[i] {
                        repeat |= m;
                        while self.next_repeat[i] <= now_secs + Self::EPS {
                            self.next_repeat[i] += Self::REPEAT_INTERVAL;
                        }
                    }
                    if now_secs + Self::EPS >= self.next_first[i] {
                        first |= m;
                        while self.next_first[i] <= now_secs + Self::EPS {
                            self.next_first[i] += Self::FIRST_INTERVAL;
                        }
                    }
                } else {
                    // Already held on entry (e.g. InitLpamng held=0xffff): wait full initial delay.
                    self.active[i] = true;
                    self.next_repeat[i] = now_secs + Self::INITIAL_DELAY;
                    self.next_first[i] = now_secs + Self::INITIAL_DELAY;
                }
            } else {
                self.active[i] = false;
            }
        }
        (repeat, first)
    }
}

static CLOCK: OnceLock<RealInputClock> = OnceLock::new();
static TO_TRACKER: OnceLock<Mutex<ToPadTracker>> = OnceLock::new();
static ABMAP_TRACKER: OnceLock<Mutex<AbmapRepeatTracker>> = OnceLock::new();

fn clock() -> &'static RealInputClock {
    CLOCK.get_or_init(RealInputClock::default)
}

fn tracker() -> &'static Mutex<ToPadTracker> {
    TO_TRACKER.get_or_init(|| Mutex::new(ToPadTracker::default()))
}

fn abmap_tracker() -> &'static Mutex<AbmapRepeatTracker> {
    ABMAP_TRACKER.get_or_init(|| Mutex::new(AbmapRepeatTracker::default()))
}

/// Resets real-time input clock and pad continuity state for a new game session.
pub(crate) fn reset() {
    clock().reset();
    tracker()
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
        .reset();
    abmap_tracker()
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
        .reset();
}

/// Freezes the real-time input clock while parked at the frame boundary (Esc pause / room-load hold);
/// dropping the returned guard resumes the clock and folds the hold into `paused_ns`.
pub(crate) fn begin_wall_hold() -> WallHoldGuard {
    clock().begin_wall_hold_at(Instant::now());
    WallHoldGuard
}

fn input_cur_time_hook(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if !exec.shared().clock.is_real() {
        return next.call(exec, args);
    }
    Ret::st0(f64::from(clock().now_secs()))
}

fn to_get_pad_status_hook(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if !exec.shared().clock.is_real() {
        return next.call(exec, args);
    }
    let ctrl_active = {
        let mem = ArenaMem {
            arena: Arc::clone(exec.shared().arena()),
        };
        mem.read::<u8>(mem.rebase(TO_PAD_CTRL)) != 0
            || mem.read::<u8>(mem.rebase(TO_PAD_CTRL_ALT)) != 0
    };

    if !ctrl_active {
        let ret = next.call(exec, args);
        #[allow(clippy::cast_possible_truncation)] // low 16/8 bits as original TkGetControler*Hist
        let h = exec
            .call_cdecl(TK_GET_CONTROLER_HIST, &[0, 0, 0])
            .unwrap_or(0) as u16;
        #[allow(clippy::cast_possible_truncation)]
        let sx = exec
            .call_cdecl(TK_GET_CONTROLER_ANALOG_HIST, &[0, 0, 2, 0])
            .unwrap_or(0x80) as u8;
        #[allow(clippy::cast_possible_truncation)]
        let sy = exec
            .call_cdecl(TK_GET_CONTROLER_ANALOG_HIST, &[0, 0, 3, 0])
            .unwrap_or(0x80) as u8;
        let chosen = ToPadTracker::combine_pad_and_stick(h, sx, sy);
        let now = clock().now_secs();
        let mut mem = ArenaMem {
            arena: Arc::clone(exec.shared().arena()),
        };
        tracker()
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .record_inactive(&mut mem, chosen, now);
        return ret;
    }

    {
        let mut mem = ArenaMem {
            arena: Arc::clone(exec.shared().arena()),
        };
        tracker()
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .restore_before_active(&mut mem);
    }
    let ret = next.call(exec, args);
    {
        let mem = ArenaMem {
            arena: Arc::clone(exec.shared().arena()),
        };
        tracker()
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .record_after_active(&mem);
    }
    ret
}

fn abmap_read_pad_hook(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(exec, args);
    if !exec.shared().clock.is_real() {
        return ret;
    }
    let pad = args.arg(Conv::Cdecl, 1);
    if pad == 0 {
        return ret;
    }
    let now_secs = f64::from(clock().now_secs());
    let mut mem = ArenaMem {
        arena: Arc::clone(exec.shared().arena()),
    };
    let now_bits: u16 = mem.read(pad);
    let pressed_bits: u16 = mem.read(pad.wrapping_add(2));
    let (repeat, first) = abmap_tracker()
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
        .step(now_bits, pressed_bits, now_secs);
    mem.write(pad.wrapping_add(6), repeat);
    mem.write(pad.wrapping_add(8), first);
    ret
}

pub(crate) fn register(table: &mut Table) {
    assert!(
        table.chain(INPUT_GET_CUR_TIME, Link::Rust(input_cur_time_hook)),
        "inputGetCurTime ({INPUT_GET_CUR_TIME:#010x}) not in table"
    );
    assert!(
        table.chain(TO_GET_PAD_STATUS, Link::Rust(to_get_pad_status_hook)),
        "TOGetPadStatus ({TO_GET_PAD_STATUS:#010x}) not in table"
    );
    assert!(
        table.chain(ABMAP_READ_PAD, Link::Rust(abmap_read_pad_hook)),
        "AbmapReadPad ({ABMAP_READ_PAD:#010x}) not in table"
    );
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_bridge::Mem;
    use ffx_system::tolib::bridge::{PadInput, get_pad_status};
    use std::collections::BTreeMap;
    use std::time::Duration;

    #[derive(Default)]
    struct FakeMem(BTreeMap<u32, u8>);

    impl Mem for FakeMem {
        fn image_base(&self) -> u32 {
            0x0040_0000
        }
        fn read_bytes(&self, at: u32, dst: &mut [u8]) {
            for (i, b) in dst.iter_mut().enumerate() {
                *b = self.0.get(&(at + i as u32)).copied().unwrap_or(0);
            }
        }
        fn write_bytes(&mut self, at: u32, src: &[u8]) {
            for (i, &b) in src.iter().enumerate() {
                self.0.insert(at + i as u32, b);
            }
        }
    }

    struct StubPad {
        time: f64,
        hist: u16,
        sx: u8,
        sy: u8,
    }

    impl PadInput<FakeMem> for StubPad {
        fn cur_time(&mut self, _mem: &mut FakeMem) -> f64 {
            self.time
        }
        fn hist(&mut self, _mem: &mut FakeMem, _a: u32, _b: u32, _c: u32) -> u32 {
            u32::from(self.hist)
        }
        fn analog(&mut self, _mem: &mut FakeMem, _a: u32, _b: u32, axis: u32, _d: u32) -> u32 {
            u32::from(if axis == 2 { self.sx } else { self.sy })
        }
    }

    fn step_to_pad(
        mem: &mut FakeMem,
        tracker: Option<&mut ToPadTracker>,
        ctrl: bool,
        hist: u16,
        time: f64,
    ) -> (u16, u16, u16) {
        mem.write(TO_PAD_CTRL, u8::from(ctrl));
        let mut calls = StubPad {
            time,
            hist,
            sx: 0x80,
            sy: 0x80,
        };
        if let Some(tr) = tracker {
            if !ctrl {
                get_pad_status(mem, &mut calls);
                let chosen = ToPadTracker::combine_pad_and_stick(hist, 0x80, 0x80);
                #[allow(clippy::cast_possible_truncation)]
                tr.record_inactive(mem, chosen, time as f32);
            } else {
                tr.restore_before_active(mem);
                get_pad_status(mem, &mut calls);
                tr.record_after_active(mem);
            }
        } else {
            get_pad_status(mem, &mut calls);
        }
        (
            mem.read(TO_PAD_HELD),
            mem.read(TO_PAD_HELD + 2),
            mem.read(TO_PAD_HELD + 4),
        )
    }

    #[test]
    fn real_clock_discounts_pause_holds_and_resets() {
        let c = RealInputClock::default();
        let t0 = Instant::now();
        assert_eq!(c.now_secs_at(t0), 0.0);
        let t1 = t0 + Duration::from_millis(250);
        assert!((c.now_secs_at(t1) - 0.25).abs() < 1e-4);
        c.discount_wall_hold(Duration::from_millis(200));
        let t2 = t1 + Duration::from_millis(200);
        assert!((c.now_secs_at(t2) - 0.25).abs() < 1e-4);
        c.reset();
        assert_eq!(c.now_secs_at(t2), 0.0);
    }

    #[test]
    fn real_clock_stays_monotonic_across_concurrent_pause() {
        let c = RealInputClock::default();
        let t0 = Instant::now();
        assert_eq!(c.now_secs_at(t0), 0.0);
        let t1 = t0 + Duration::from_millis(100);
        assert!((c.now_secs_at(t1) - 0.1).abs() < 1e-4);

        c.begin_wall_hold_at(t1);
        // Another thread (e.g. AsyncControllerTaskManager) reading mid-pause sees frozen time, never future time.
        let during = c.now_secs_at(t1 + Duration::from_millis(500));
        assert!((during - 0.1).abs() < 1e-4, "mid-pause read ({during}) must stay frozen at 0.1s");
        c.end_wall_hold_at(t1 + Duration::from_millis(1000));

        let after = c.now_secs_at(t1 + Duration::from_millis(1050));
        assert!(after >= during, "post-pause read ({after}) must never jump backward below mid-pause ({during})");
        assert!((after - 0.15).abs() < 1e-4, "post-pause read ({after}) must equal 0.15s");
    }

    #[test]
    fn single_press_over_n_updates_per_frame_gives_one_edge_with_real_time() {
        const DOWN: u16 = 0x4000;
        for speed in [1u32, 2, 4, 8, 16] {
            let mut mem = FakeMem::default();
            let mut tr = ToPadTracker::default();
            let mut trg_count = 0u32;
            let mut rep_count = 0u32;
            // 100 ms real-time tap across 6 frames at 60 fps, with `speed` updates per 30 Hz tick.
            let total_updates = 3 * speed; // ~100 ms real time at 30 * speed updates/sec
            let dt_real = 1.0 / (30.0 * f64::from(speed));
            for u in 0..total_updates {
                let real_t = 10.0 + f64::from(u) * dt_real;
                let (_, trg, rep) = step_to_pad(&mut mem, Some(&mut tr), true, DOWN, real_t);
                if trg & DOWN != 0 {
                    trg_count += 1;
                }
                if rep & DOWN != 0 {
                    rep_count += 1;
                }
            }
            assert_eq!(trg_count, 1, "x{speed}: 100ms press must produce 1 trg");
            assert_eq!(rep_count, 1, "x{speed}: 100ms press must produce 1 rep");
        }
    }

    #[test]
    fn held_key_for_one_real_second_repeats_at_x1_rate_for_all_speeds() {
        const DOWN: u16 = 0x4000;
        let count_repeats = |speed: u32, real_time: bool| -> u32 {
            let mut mem = FakeMem::default();
            let mut tr = ToPadTracker::default();
            let total_updates = 30 * speed;
            let dt = 1.0 / (30.0 * f64::from(speed));
            let mut reps = 0u32;
            for u in 0..total_updates {
                let t = 10.0 + f64::from(u) * dt * if real_time { 1.0 } else { f64::from(speed) };
                let (_, _, rep) = step_to_pad(&mut mem, Some(&mut tr), true, DOWN, t);
                if rep & DOWN != 0 {
                    reps += 1;
                }
            }
            reps
        };
        // Unfixed (game time) scales linearly with speed: x4 produces ~35+/s!
        assert!(count_repeats(4, false) >= 30, "unfixed x4 scales repeat rate by 4x");

        // Fixed (real time): x1 is 7/s (30 Hz quantization of 0.2333s + 0.100s resets),
        // and x4/x8/x16 all stay flat at the nominal ~0.100s cadence (8-9/s), never scaling with speed.
        let x1 = count_repeats(1, true);
        let x4 = count_repeats(4, true);
        let x8 = count_repeats(8, true);
        let x16 = count_repeats(16, true);
        assert_eq!(x1, 7);
        assert!((7..=9).contains(&x4), "x4 held 1.0s repeats ({x4}) must stay at nominal x1 rate");
        assert!((7..=9).contains(&x8), "x8 held 1.0s repeats ({x8}) must stay at nominal x1 rate");
        assert!((7..=9).contains(&x16), "x16 held 1.0s repeats ({x16}) must stay at nominal x1 rate");
    }

    #[test]
    fn confirm_held_across_ctrl_zero_transition_does_not_double_trigger() {
        const CONFIRM: u16 = 0x0020;
        // Without tracker (before fix): Confirm held across a 5-tick ctrl=0 submenu transition doubles!
        {
            let mut mem = FakeMem::default();
            let (_, trg1, _) = step_to_pad(&mut mem, None, true, CONFIRM, 10.00);
            for k in 1..=5u32 {
                step_to_pad(&mut mem, None, false, CONFIRM, 10.00 + f64::from(k) * 0.008);
            }
            let (_, trg2, _) = step_to_pad(&mut mem, None, true, CONFIRM, 10.05);
            assert_eq!(trg1 & CONFIRM, CONFIRM);
            assert_eq!(
                trg2 & CONFIRM,
                CONFIRM,
                "unfixed TOGetPadStatus synthesizes a second trg edge across ctrl=0"
            );
        }

        // With tracker (after fix): Confirm held continuously produces 1 trg, then release+repress produces 2nd trg.
        {
            let mut mem = FakeMem::default();
            let mut tr = ToPadTracker::default();
            let (_, trg1, rep1) = step_to_pad(&mut mem, Some(&mut tr), true, CONFIRM, 10.00);
            assert_eq!(trg1 & CONFIRM, CONFIRM);
            assert_eq!(rep1 & CONFIRM, CONFIRM);

            for k in 1..=5u32 {
                step_to_pad(
                    &mut mem,
                    Some(&mut tr),
                    false,
                    CONFIRM,
                    10.00 + f64::from(k) * 0.008,
                );
            }
            let (_, trg2, rep2) = step_to_pad(&mut mem, Some(&mut tr), true, CONFIRM, 10.05);
            assert_eq!(trg2 & CONFIRM, 0, "still-held Confirm must NOT re-trigger");
            assert_eq!(rep2 & CONFIRM, 0, "still-held Confirm at 50ms must NOT repeat");

            // Release during ctrl=0, then fresh press at ctrl=1 -> clean second edge!
            step_to_pad(&mut mem, Some(&mut tr), false, 0, 10.12);
            let (_, trg3, rep3) = step_to_pad(&mut mem, Some(&mut tr), true, CONFIRM, 10.15);
            assert_eq!(trg3 & CONFIRM, CONFIRM, "new press after release must trigger");
            assert_eq!(rep3 & CONFIRM, CONFIRM, "new press after release must set rep");
        }
    }

    #[test]
    fn pad_repeat_button_matches_x1_at_high_speed_with_real_time() {
        use ffx_menu::tk::bridge::pad_repeat_button;
        const DOWN: u32 = 0x4000;
        const WORK: u32 = 0x0100_0000;

        let run = |speed: u32, real_time: bool, duration_s: f64| -> u32 {
            let mut mem = FakeMem::default();
            // Repeat mask 0 = 0x5000 (Up | Down), matching live FFX masks=[0x5000, 0xa000, 0x00f0, 0x060f]
            mem.write(0x00c5_4e34, 0x5000u16);
            // work+0x94 = initial delay 12 ticks (0.400s), +0x96 = repeat 5 ticks (0.1667s)
            mem.write(WORK + 0x94, 12i16);
            mem.write(WORK + 0x96, 5i16);
            #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
            let steps = (duration_s * 30.0 * f64::from(speed)).round() as u32;
            let dt = 1.0 / (30.0 * f64::from(speed));
            let mut reps = 0u32;
            let mut prev = 0u32;
            for u in 0..steps {
                let t = 10.0 + f64::from(u) * dt * if real_time { 1.0 } else { f64::from(speed) };
                let out = pad_repeat_button(&mut mem, WORK, [0, DOWN, prev, 0], &mut |_| t);
                if out & DOWN != 0 {
                    reps += 1;
                }
                prev = DOWN;
            }
            reps
        };

        // Before fix (game time): 100ms tap at x8 produces 3+ repeats!
        assert!(run(8, false, 0.10) >= 2, "unfixed x8 100ms field press doubles");
        // After fix (real time): 100ms tap produces 1 repeat at every speed!
        for speed in [1u32, 4, 8, 16] {
            assert_eq!(run(speed, true, 0.10), 1, "x{speed} 100ms field press must give 1 rep");
        }
        // Held 1.0s stays flat at nominal 0.400s/0.1667s cadence (4-5/s) instead of scaling with speed (unfixed x4 >= 18/s).
        assert!(run(4, false, 1.0) >= 18);
        let r1 = run(1, true, 1.0);
        let r4 = run(4, true, 1.0);
        let r8 = run(8, true, 1.0);
        assert_eq!(r1, 4);
        assert!((4..=5).contains(&r4), "x4 field held 1.0s ({r4}) must stay at nominal x1 rate");
        assert!((4..=5).contains(&r8), "x8 field held 1.0s ({r8}) must stay at nominal x1 rate");
    }

    #[test]
    fn fresh_press_during_ctrl_zero_is_not_swallowed() {
        const DOWN: u16 = 0x4000;
        const CONFIRM: u16 = 0x0020;

        // Case 1: Idle active tick -> fresh press begins during ctrl=0 -> active tick must see trg & rep!
        let mut mem = FakeMem::default();
        let mut tr = ToPadTracker::default();
        step_to_pad(&mut mem, Some(&mut tr), true, 0, 10.00);
        step_to_pad(&mut mem, Some(&mut tr), false, DOWN, 10.01);
        let (held, trg, rep) = step_to_pad(&mut mem, Some(&mut tr), true, DOWN, 10.02);
        assert_eq!(held & DOWN, DOWN);
        assert_eq!(trg & DOWN, DOWN, "fresh press started during ctrl=0 must trigger on next active tick");
        assert_eq!(rep & DOWN, DOWN, "fresh press started during ctrl=0 must repeat on next active tick");

        // Case 2: Held Confirm -> released during ctrl=0 -> repressed during ctrl=0 -> active tick must trigger!
        let mut mem = FakeMem::default();
        let mut tr = ToPadTracker::default();
        let (_, trg1, _) = step_to_pad(&mut mem, Some(&mut tr), true, CONFIRM, 10.00);
        assert_eq!(trg1 & CONFIRM, CONFIRM);
        step_to_pad(&mut mem, Some(&mut tr), false, 0, 10.02);
        step_to_pad(&mut mem, Some(&mut tr), false, CONFIRM, 10.04);
        let (_, trg2, rep2) = step_to_pad(&mut mem, Some(&mut tr), true, CONFIRM, 10.06);
        assert_eq!(trg2 & CONFIRM, CONFIRM, "release + repress during ctrl=0 must trigger on next active tick");
        assert_eq!(rep2 & CONFIRM, CONFIRM);
    }

    #[test]
    fn abmap_read_pad_matches_x1_at_high_speed_with_real_time() {
        use ffx_pcui::abmap::{Pad, read_pad};
        const DOWN: u16 = 0x4000;
        let run = |speed: u32, duration_s: f64, real_time: bool| -> (u32, u32) {
            let mut pad = Pad::default();
            let mut tr = AbmapRepeatTracker::default();
            #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
            let steps = (duration_s * 30.0 * f64::from(speed)).round() as u32;
            let dt = 1.0 / (30.0 * f64::from(speed));
            let (mut reps, mut firsts) = (0u32, 0u32);
            for u in 0..steps {
                read_pad(&mut pad, DOWN, None);
                let (r, f) = if real_time {
                    tr.step(pad.now, pad.pressed, 10.0 + f64::from(u) * dt)
                } else {
                    (pad.repeat, pad.first)
                };
                if r & DOWN != 0 {
                    reps += 1;
                }
                if f & DOWN != 0 {
                    firsts += 1;
                }
            }
            (reps, firsts)
        };

        // Unfixed x4 100ms tap skips 3 rows and 1.0s hold scrolls 4x+ too fast!
        assert!(run(4, 0.10, false).1 >= 3);
        assert!(run(4, 1.0, false).1 >= 35);

        // Fixed (real time): 100ms tap produces exact 1 step at every speed.
        for speed in [1u32, 4, 8, 16] {
            let (reps, firsts) = run(speed, 0.10, true);
            assert_eq!(firsts, 1, "x{speed} 100ms Sphere Grid tap must produce 1 first edge");
            assert_eq!(reps, 1, "x{speed} 100ms Sphere Grid tap must produce 1 repeat edge");
        }

        // Fixed (real time): 1.0s hold matches vanilla x1 (9 firsts, 25 repeats) at every speed.
        let (x1_raw_reps, x1_raw_firsts) = run(1, 1.0, false);
        assert_eq!((x1_raw_reps, x1_raw_firsts), (25, 9));
        for speed in [1u32, 4, 8, 16] {
            assert_eq!(
                run(speed, 1.0, true),
                (x1_raw_reps, x1_raw_firsts),
                "x{speed} 1.0s Sphere Grid hold must match vanilla x1 cadence"
            );
        }

        // Button already held on entry (pressed == 0, now != 0) waits full 200ms before repeating.
        let mut tr = AbmapRepeatTracker::default();
        assert_eq!(tr.step(DOWN, 0, 10.00), (0, 0));
        assert_eq!(tr.step(DOWN, 0, 10.15), (0, 0));
        assert_eq!(tr.step(DOWN, 0, 10.20), (DOWN, DOWN));
    }
}
