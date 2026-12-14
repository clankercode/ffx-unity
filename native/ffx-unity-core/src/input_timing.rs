// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lanes B333 double-input-speed & B359 hold-repeat):
// - Real-time monotonic wall clock (`RealInputClock`) for input hold/repeat timers at every game speed (x1..x16).
// - `TOGetPadStatus` edge continuity across `g_TOPadGetCtrl == 0` transitions so a single tap never double-triggers.
// - Unified directional hold-repeat pacer (`RepeatProfile` / `RepeatChannel`, matching C# `MenuRepeat.cs`) applied
//   consistently to every native repeat path:
//     * `Pad_RepeatButton` (`0x0088_9980`): field menus (Shop, Items, Abilities, Equipment, Triangle, Save/Load, etc.)
//     * `TOMenuGetPadStatus` (`0x008b_e500`): field menu analog stick repeat
//     * `TOGetPadStatus` (`0x008b_7cd0`): battle command/target lists
//     * `AbmapReadPad` (`0x00a5_7520`): Sphere Grid list/cursor navigation
//     * `InputManager_UpdateHoldTimers` (`0x0063_30e0`) + `Virtuos_InputManager_isRepButton` (`0x0063_13a0`)
// - 1-row list scroll cut-short on `TkMenuListWindowCtrl` (`0x008b_44b0`), `TkMn2CtrlSelItemsWindow` (`0x008d_0eb0`),
//   and `MenuItem_ListWindowCtrl` (`0x008c_6dd0`) so held repeats are never dropped during FFX's 5-10 frame scroll
//   animations (which previously capped Shop/Equipment to ~3 rows/s and Items/Abilities to ~6 rows/s at x1).
//
// All hooks only engage on the real clock (`clock.is_real()`). Virtual-clock runs (sweep, world_audit,
// deterministic replays) pass straight through untouched.

use std::sync::atomic::{AtomicU8, Ordering};
use std::sync::{Arc, Mutex, OnceLock};
use std::time::Instant;

use ffx_bridge::Mem as _;
use ffx_host::arena::ArenaMem;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

pub(crate) const INPUT_GET_CUR_TIME: u32 = 0x0063_0c60;
pub(crate) const TO_GET_PAD_STATUS: u32 = 0x008b_7cd0;
pub(crate) const TO_MENU_GET_PAD_STATUS: u32 = 0x008b_e500;
pub(crate) const PAD_REPEAT_BUTTON: u32 = 0x0088_9980;
pub(crate) const ABMAP_READ_PAD: u32 = 0x00a5_7520;
pub(crate) const INPUT_MANAGER_CLEAR_HOLD_TIMERS: u32 = 0x0063_1270;
pub(crate) const INPUT_MANAGER_UPDATE_HOLD_TIMERS: u32 = 0x0063_30e0;
pub(crate) const VIRTUOS_IS_REP_BUTTON: u32 = 0x0063_13a0;
pub(crate) const TK_MENU_LIST_WINDOW_CTRL: u32 = 0x008b_44b0;
pub(crate) const TK_MN2_CTRL_SEL_ITEMS_WINDOW: u32 = 0x008d_0eb0;
pub(crate) const MENU_ITEM_LIST_WINDOW_CTRL: u32 = 0x008c_6dd0;

const TO_PAD_BASE: u32 = 0x025d_09c0;
const TO_PAD_CTRL: u32 = TO_PAD_BASE;
const TO_PAD_CTRL_ALT: u32 = TO_PAD_BASE + 1;
const TO_PAD_CNT: u32 = TO_PAD_BASE + 2;
const TO_PAD_HELD: u32 = TO_PAD_BASE + 0x12;
const TO_PAD_TRG: u32 = TO_PAD_BASE + 0x14;
const TO_PAD_REP: u32 = TO_PAD_BASE + 0x16;
const TO_PAD_ALT_HELD: u32 = TO_PAD_BASE + 0x22;
const TO_PAD_ALT_TRG: u32 = TO_PAD_BASE + 0x24;
const TO_PAD_ALT_REP: u32 = TO_PAD_BASE + 0x26;
const TO_PAD_ACC: u32 = 0x025d_0a00;
const TO_PAD_LAST: u32 = 0x025d_0a40;
const TO_PAD_SKIP_MASK: u16 = 0x0800 | 0x0100;

const PAD_REPEAT_MASKS: u32 = 0x00c5_4e34;
const TK_GET_CONTROLER_HIST: u32 = 0x0088_8d70;
const TK_GET_CONTROLER_ANALOG_HIST: u32 = 0x0088_8c20;
const TO_MENU_GET_CONTROL_PAD_REP: u32 = 0x008b_e470;
const TK_MENU_GET_DUMMY_CONTROLER_FLAG: u32 = 0x008c_a510;

/// Menu hold-repeat speed preset (matches `FFXU.Runtime.MenuRepeatSpeed` in `MenuRepeat.cs`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(u8)]
pub(crate) enum RepeatSpeed {
    Normal = 0,
    Fast = 1,
    Fastest = 2,
}

impl RepeatSpeed {
    #[must_use]
    pub(crate) const fn from_i32(v: i32) -> Self {
        match v {
            ..=0 => Self::Normal,
            1 => Self::Fast,
            2.. => Self::Fastest,
        }
    }

    #[must_use]
    pub(crate) const fn as_i32(self) -> i32 {
        self as i32
    }
}

/// Shared directional hold-repeat timing profile (keep identical to `MenuRepeat.Profiles` in `MenuRepeat.cs`).
#[derive(Debug, Clone, Copy, PartialEq)]
pub(crate) struct RepeatProfile {
    pub(crate) initial_delay: f64,
    pub(crate) base_interval: f64,
    pub(crate) accel_after: f64,
    pub(crate) accel_interval: f64,
}

impl RepeatProfile {
    #[must_use]
    pub(crate) const fn for_speed(speed: RepeatSpeed) -> Self {
        match speed {
            RepeatSpeed::Normal => Self {
                initial_delay: 0.233,
                base_interval: 0.100,
                accel_after: 1.00,
                accel_interval: 0.050,
            },
            RepeatSpeed::Fast => Self {
                initial_delay: 0.200,
                base_interval: 0.075,
                accel_after: 0.90,
                accel_interval: 0.0375,
            },
            RepeatSpeed::Fastest => Self {
                initial_delay: 0.170,
                base_interval: 0.050,
                accel_after: 0.75,
                accel_interval: 1.0 / 30.0,
            },
        }
    }

    #[must_use]
    pub(crate) fn interval_for(self, hold_elapsed: f64) -> f64 {
        if hold_elapsed >= self.accel_after {
            self.accel_interval
        } else {
            self.base_interval
        }
    }
}

static REPEAT_SPEED: AtomicU8 = AtomicU8::new(RepeatSpeed::Fast as u8);

/// Sets the process-wide menu hold-repeat speed preset (0 Normal, 1 Fast [default], 2 Fastest).
pub(crate) fn set_repeat_speed(preset: i32) -> i32 {
    let clamped = RepeatSpeed::from_i32(preset);
    REPEAT_SPEED.store(clamped as u8, Ordering::Relaxed);
    clamped.as_i32()
}

#[must_use]
pub(crate) fn active_profile() -> RepeatProfile {
    RepeatProfile::for_speed(RepeatSpeed::from_i32(i32::from(
        REPEAT_SPEED.load(Ordering::Relaxed),
    )))
}

/// Single-channel zero-allocation hold-repeat state (matches `MenuRepeatState` in `MenuRepeat.cs`).
#[derive(Debug, Default, Clone, Copy)]
pub(crate) struct RepeatChannel {
    active: bool,
    started_at: f64,
    next_at: f64,
}

impl RepeatChannel {
    const EPS: f64 = 1e-4;

    pub(crate) fn clear(&mut self) {
        self.active = false;
    }

    pub(crate) fn shift_by(&mut self, dt: f64) {
        if self.active && dt > 0.0 {
            self.started_at += dt;
            self.next_at += dt;
        }
    }

    pub(crate) fn start_fresh(&mut self, now_secs: f64, profile: RepeatProfile) {
        self.active = true;
        self.started_at = now_secs;
        self.next_at = now_secs + profile.initial_delay;
    }

    #[must_use]
    pub(crate) fn step_held(&mut self, now_secs: f64, profile: RepeatProfile) -> bool {
        if !self.active {
            // Already held on entry: wait full initial delay before repeating.
            self.start_fresh(now_secs, profile);
            return false;
        }
        if now_secs + Self::EPS >= self.next_at {
            let interval = profile.interval_for(now_secs - self.started_at);
            self.next_at = if (now_secs - self.next_at) > interval {
                now_secs + interval
            } else {
                self.next_at + interval
            };
            true
        } else {
            false
        }
    }
}

/// 16-bit per-button repeat pacer shared by `TOGetPadStatus`, `TOMenuGetPadStatus`, and `AbmapReadPad`.
#[derive(Debug, Default, Clone, Copy)]
pub(crate) struct RepeatPacer16 {
    channels: [RepeatChannel; 16],
    last_time: Option<f64>,
    was_inactive: bool,
}

impl RepeatPacer16 {
    pub(crate) fn reset(&mut self) {
        *self = Self::default();
    }

    /// Updates all 16 channels for `(held, trg)` at wall time `now_secs` and returns the repeat bitmask.
    #[must_use]
    pub(crate) fn step_mask(
        &mut self,
        held: u16,
        trg: u16,
        skip_mask: u16,
        now_secs: f64,
        profile: RepeatProfile,
    ) -> u16 {
        if self.was_inactive {
            let dt = self.last_time.map_or(0.0, |prev| (now_secs - prev).max(0.0));
            for ch in &mut self.channels {
                ch.shift_by(dt);
            }
            self.was_inactive = false;
        }
        self.last_time = Some(now_secs);
        let mut out = 0u16;
        for (i, ch) in self.channels.iter_mut().enumerate() {
            let bit = 1u16 << i;
            if skip_mask & bit != 0 {
                continue;
            }
            if trg & bit != 0 {
                ch.start_fresh(now_secs, profile);
                out |= bit;
            } else if held & bit != 0 {
                if ch.step_held(now_secs, profile) {
                    out |= bit;
                }
            } else {
                ch.clear();
            }
        }
        out
    }

    /// Clears channels for buttons released while `g_TOPadGetCtrl == 0`, and freezes still-held
    /// channels across the inactive gap (matching B333's frozen `TO_PAD_ACC` semantics).
    pub(crate) fn note_inactive(&mut self, held: u16, now_secs: f64) {
        let dt = self.last_time.map_or(0.0, |prev| (now_secs - prev).max(0.0));
        for (i, ch) in self.channels.iter_mut().enumerate() {
            let bit = 1u16 << i;
            if held & bit == 0 {
                ch.clear();
            } else {
                ch.shift_by(dt);
            }
        }
        self.last_time = Some(now_secs);
        self.was_inactive = true;
    }
}

/// Fixed-size pacer for `Pad_RepeatButton` (`0x0088_9980`), keyed by `(work, k = i + slot * 4)`.
#[derive(Debug, Default, Clone, Copy)]
pub(crate) struct PadRepeatPacer {
    keys: [(u32, u32); 16],
    occupied: [bool; 16],
    channels: [RepeatChannel; 16],
}

impl PadRepeatPacer {
    pub(crate) fn reset(&mut self) {
        *self = Self::default();
    }

    fn slot_mut(&mut self, work: u32, k: u32) -> &mut RepeatChannel {
        for idx in 0..16 {
            if self.occupied[idx] && self.keys[idx] == (work, k) {
                return &mut self.channels[idx];
            }
        }
        for idx in 0..16 {
            if !self.occupied[idx] {
                self.occupied[idx] = true;
                self.keys[idx] = (work, k);
                self.channels[idx] = RepeatChannel::default();
                return &mut self.channels[idx];
            }
        }
        let fallback = (k as usize) & 15;
        self.keys[fallback] = (work, k);
        self.channels[fallback] = RepeatChannel::default();
        &mut self.channels[fallback]
    }

    #[must_use]
    pub(crate) fn step(
        &mut self,
        work: u32,
        k: u32,
        now_bits: u16,
        prev_bits: u16,
        now_secs: f64,
        profile: RepeatProfile,
    ) -> u16 {
        let ch = self.slot_mut(work, k);
        if now_bits == 0 {
            ch.clear();
            return 0;
        }
        if now_bits != prev_bits {
            ch.start_fresh(now_secs, profile);
            // Match FFX Pad_RepeatButton: fire immediately unless a previously held bit in the group was released.
            return if (now_bits ^ prev_bits) & prev_bits == 0 {
                now_bits
            } else {
                0
            };
        }
        if ch.step_held(now_secs, profile) {
            now_bits
        } else {
            0
        }
    }
}

/// 29-bit pacer for `InputManager_UpdateHoldTimers` (`0x0063_30e0`), `InputManager_ClearHoldTimers`
/// (`0x0063_1270`), and `Virtuos::InputManager::isRepButton` (`0x0063_13a0`).
/// Mirrors FFX's original split: `on_update` tracks hold starts and releases without latching initial
/// edges, and `consume_is_rep` evaluates due repeats on demand when `isRepButton` is actually called
/// (so short-circuited callers like `TOBtlGetChangePad` never receive a stale press 33 ms later).
#[derive(Debug, Default, Clone, Copy)]
pub(crate) struct InputManagerPacer {
    channels: [RepeatChannel; 29],
}

impl InputManagerPacer {
    pub(crate) fn reset(&mut self) {
        *self = Self::default();
    }

    pub(crate) fn on_update(&mut self, cur: u32, prev: u32, now_secs: f64, profile: RepeatProfile) {
        let trg = cur & !prev;
        for (i, ch) in self.channels.iter_mut().enumerate() {
            let bit = 1u32 << i;
            if cur & bit == 0 {
                ch.clear();
            } else if trg & bit != 0 || !ch.active {
                ch.start_fresh(now_secs, profile);
            }
        }
    }

    #[must_use]
    pub(crate) fn consume_is_rep(
        &mut self,
        cur: u32,
        prev: u32,
        mask: u32,
        now_secs: f64,
        profile: RepeatProfile,
    ) -> bool {
        if (prev & mask) == 0 && (cur & mask) != 0 {
            return true;
        }
        let active_mask = mask & cur & 0x1fff_ffff;
        if active_mask == 0 {
            return false;
        }
        for (i, ch) in self.channels.iter_mut().enumerate() {
            let bit = 1u32 << i;
            if active_mask & bit != 0 && ch.step_held(now_secs, profile) {
                return true;
            }
        }
        false
    }
}

/// Snaps a native FFX list window's 1-row scroll animation timer (`w + 0x46`) to land on this tick
/// when a vertical repeat arrives (`rep & 0x5000 != 0`), preventing the 5-10 frame scroll animation
/// from dropping held repeats at x1.
pub(crate) fn cut_short_list_scroll<M: ffx_bridge::Mem>(
    mem: &mut M,
    w: u32,
    rep: u16,
    up_state: u32,
    down_state: u32,
    require_nonneg_45: bool,
) {
    if w == 0 || (rep & 0x5000) == 0 {
        return;
    }
    if require_nonneg_45 && mem.read::<i8>(w.wrapping_add(0x45)) < 0 {
        return;
    }
    let state: u32 = mem.read(w.wrapping_add(0x28));
    if state == up_state {
        mem.write(w.wrapping_add(0x46), 0x0001u16);
    } else if state == down_state {
        mem.write(w.wrapping_add(0x46), 0xffffu16);
    }
}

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

    pub(crate) fn now_secs_f64_at(&self, now: Instant) -> f64 {
        let mut st = self
            .state
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        let start = *st.epoch.get_or_insert(now);
        let effective = st.hold_started.unwrap_or(now);
        let elapsed_ns = u64::try_from(effective.saturating_duration_since(start).as_nanos())
            .unwrap_or(u64::MAX);
        let active_ns = elapsed_ns.saturating_sub(st.paused_ns);
        #[allow(clippy::cast_precision_loss)] // wall seconds since session start
        let secs = active_ns as f64 * 1e-9;
        secs
    }

    pub(crate) fn now_secs_at(&self, now: Instant) -> f32 {
        #[allow(clippy::cast_possible_truncation)] // matches game's f32 inputGetCurTime
        let secs = self.now_secs_f64_at(now) as f32;
        secs
    }

    pub(crate) fn now_secs(&self) -> f32 {
        self.now_secs_at(Instant::now())
    }

    pub(crate) fn now_secs_f64(&self) -> f64 {
        self.now_secs_f64_at(Instant::now())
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

/// Real-time repeat pacer for the Sphere Grid's `AbmapReadPad` (`0x00a5_7520`):
/// `first` (`+8`, Sphere Grid cursor/list movement) uses the shared `RepeatProfile`;
/// `repeat` (`+6`, continuous grid pan / `AbmapTryChangePlayer`) uses `profile.initial_delay` then 30 Hz.
#[derive(Debug, Default, Clone, Copy)]
pub(crate) struct AbmapRepeatTracker {
    first_pacer: RepeatPacer16,
    rep_active: [bool; 16],
    next_repeat: [f64; 16],
}

impl AbmapRepeatTracker {
    const REPEAT_INTERVAL: f64 = 1.0 / 30.0;
    const EPS: f64 = 1e-4;

    pub(crate) fn reset(&mut self) {
        *self = Self::default();
    }

    #[must_use]
    pub(crate) fn step_with_profile(
        &mut self,
        now: u16,
        pressed: u16,
        now_secs: f64,
        profile: RepeatProfile,
    ) -> (u16, u16) {
        let first = self.first_pacer.step_mask(now, pressed, 0, now_secs, profile);
        let mut repeat = 0u16;
        for i in 0..16 {
            let m = 1u16 << i;
            if pressed & m != 0 {
                repeat |= m;
                self.rep_active[i] = true;
                self.next_repeat[i] = now_secs + profile.initial_delay;
            } else if now & m != 0 {
                if self.rep_active[i] {
                    if now_secs + Self::EPS >= self.next_repeat[i] {
                        repeat |= m;
                        self.next_repeat[i] = if (now_secs - self.next_repeat[i]) > Self::REPEAT_INTERVAL {
                            now_secs + Self::REPEAT_INTERVAL
                        } else {
                            self.next_repeat[i] + Self::REPEAT_INTERVAL
                        };
                    }
                } else {
                    self.rep_active[i] = true;
                    self.next_repeat[i] = now_secs + profile.initial_delay;
                }
            } else {
                self.rep_active[i] = false;
            }
        }
        (repeat, first)
    }

    #[must_use]
    pub(crate) fn step(&mut self, now: u16, pressed: u16, now_secs: f64) -> (u16, u16) {
        self.step_with_profile(now, pressed, now_secs, active_profile())
    }
}

static CLOCK: OnceLock<RealInputClock> = OnceLock::new();
static TO_TRACKER: OnceLock<Mutex<ToPadTracker>> = OnceLock::new();
static TO_PACER: OnceLock<Mutex<RepeatPacer16>> = OnceLock::new();
static TO_MENU_PACER: OnceLock<Mutex<RepeatPacer16>> = OnceLock::new();
static PAD_REPEAT_PACER: OnceLock<Mutex<PadRepeatPacer>> = OnceLock::new();
static ABMAP_TRACKER: OnceLock<Mutex<AbmapRepeatTracker>> = OnceLock::new();
static INPUT_MGR_PACER: OnceLock<Mutex<InputManagerPacer>> = OnceLock::new();

fn clock() -> &'static RealInputClock {
    CLOCK.get_or_init(RealInputClock::default)
}

fn tracker() -> &'static Mutex<ToPadTracker> {
    TO_TRACKER.get_or_init(|| Mutex::new(ToPadTracker::default()))
}

fn to_pacer() -> &'static Mutex<RepeatPacer16> {
    TO_PACER.get_or_init(|| Mutex::new(RepeatPacer16::default()))
}

fn to_menu_pacer() -> &'static Mutex<RepeatPacer16> {
    TO_MENU_PACER.get_or_init(|| Mutex::new(RepeatPacer16::default()))
}

fn pad_repeat_pacer() -> &'static Mutex<PadRepeatPacer> {
    PAD_REPEAT_PACER.get_or_init(|| Mutex::new(PadRepeatPacer::default()))
}

fn abmap_tracker() -> &'static Mutex<AbmapRepeatTracker> {
    ABMAP_TRACKER.get_or_init(|| Mutex::new(AbmapRepeatTracker::default()))
}

fn input_mgr_pacer() -> &'static Mutex<InputManagerPacer> {
    INPUT_MGR_PACER.get_or_init(|| Mutex::new(InputManagerPacer::default()))
}

/// Resets real-time input clock and per-session repeat/pad state for a new game session
/// (preserves the configured `REPEAT_SPEED` setting applied before boot).
pub(crate) fn reset() {
    clock().reset();
    tracker()
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
        .reset();
    to_pacer()
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
        .reset();
    to_menu_pacer()
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
        .reset();
    pad_repeat_pacer()
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
        .reset();
    abmap_tracker()
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
        .reset();
    input_mgr_pacer()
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
        let now_secs = clock().now_secs_f64();
        #[allow(clippy::cast_possible_truncation)] // matches game's f32 TO_PAD_LAST
        let now = now_secs as f32;
        let mut mem = ArenaMem {
            arena: Arc::clone(exec.shared().arena()),
        };
        tracker()
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .record_inactive(&mut mem, chosen, now);
        to_pacer()
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .note_inactive(chosen, now_secs);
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
    let now_secs = clock().now_secs_f64();
    let profile = active_profile();
    {
        let mut mem = ArenaMem {
            arena: Arc::clone(exec.shared().arena()),
        };
        tracker()
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .record_after_active(&mem);
        let held: u16 = mem.read(mem.rebase(TO_PAD_HELD));
        let trg: u16 = mem.read(mem.rebase(TO_PAD_TRG));
        let rep = to_pacer()
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .step_mask(held, trg, TO_PAD_SKIP_MASK, now_secs, profile);
        mem.write(mem.rebase(TO_PAD_REP), rep);
        mem.write(mem.rebase(TO_PAD_ALT_REP), rep);
    }
    ret
}

fn to_menu_get_pad_status_hook(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(exec, args);
    if !exec.shared().clock.is_real() {
        return ret;
    }
    // Dummy controller owns pad words directly during scripted sequences.
    if exec
        .call_cdecl(TK_MENU_GET_DUMMY_CONTROLER_FLAG, &[])
        .unwrap_or(0)
        == 1
    {
        to_menu_pacer()
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .reset();
        return ret;
    }
    let now_secs = clock().now_secs_f64();
    let profile = active_profile();
    let mut mem = ArenaMem {
        arena: Arc::clone(exec.shared().arena()),
    };
    let alt_held: u16 = mem.read(mem.rebase(TO_PAD_ALT_HELD));
    let alt_trg: u16 = mem.read(mem.rebase(TO_PAD_ALT_TRG));
    let alt_rep = to_menu_pacer()
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
        .step_mask(alt_held, alt_trg, TO_PAD_SKIP_MASK, now_secs, profile);
    mem.write(mem.rebase(TO_PAD_ALT_REP), alt_rep);
    ret
}

fn pad_repeat_button_hook(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if !exec.shared().clock.is_real() {
        return next.call(exec, args);
    }
    let work = args.arg(Conv::Cdecl, 0);
    let i = args.arg(Conv::Cdecl, 2);
    let now = args.arg(Conv::Cdecl, 3);
    let prev = args.arg(Conv::Cdecl, 4);
    let slot = args.arg(Conv::Cdecl, 5);
    let now_secs = clock().now_secs_f64();
    let profile = active_profile();
    let mem = ArenaMem {
        arena: Arc::clone(exec.shared().arena()),
    };
    let mask = mem.read::<u16>(mem.rebase(PAD_REPEAT_MASKS).wrapping_add(i.wrapping_mul(2)));
    let low = |v: u32| u16::from_le_bytes([v.to_le_bytes()[0], v.to_le_bytes()[1]]);
    let now_bits = low(now) & mask;
    let prev_bits = low(prev) & mask;
    let k = i.wrapping_add(slot.wrapping_mul(4));
    let out = pad_repeat_pacer()
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
        .step(work, k, now_bits, prev_bits, now_secs, profile);
    Ret::eax((slot & 0xffff_0000) | u32::from(out))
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
    let now_secs = clock().now_secs_f64();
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

fn input_manager_clear_hold_timers_hook(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(exec, args);
    if !exec.shared().clock.is_real() {
        return ret;
    }
    input_mgr_pacer()
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
        .reset();
    ret
}

fn input_manager_update_hold_timers_hook(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(exec, args);
    if !exec.shared().clock.is_real() {
        return ret;
    }
    let this = args.ecx;
    if this == 0 {
        return ret;
    }
    let now_secs = clock().now_secs_f64();
    let profile = active_profile();
    let mem = ArenaMem {
        arena: Arc::clone(exec.shared().arena()),
    };
    let cur: u32 = mem.read(this);
    let prev: u32 = mem.read(this.wrapping_add(4));
    input_mgr_pacer()
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
        .on_update(cur, prev, now_secs, profile);
    ret
}

fn virtuos_is_rep_button_hook(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if !exec.shared().clock.is_real() {
        return next.call(exec, args);
    }
    let this = args.ecx;
    let mask = args.stack.first().copied().unwrap_or(0);
    if this == 0 {
        return Ret::eax(0);
    }
    let now_secs = clock().now_secs_f64();
    let profile = active_profile();
    let mem = ArenaMem {
        arena: Arc::clone(exec.shared().arena()),
    };
    let cur: u32 = mem.read(this);
    let prev: u32 = mem.read(this.wrapping_add(4));
    let hit = input_mgr_pacer()
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
        .consume_is_rep(cur, prev, mask, now_secs, profile);
    Ret::eax(u32::from(hit))
}

fn list_window_pre_hook(
    exec: &mut Exec,
    args: &Args,
    next: Next,
    up_state: u32,
    down_state: u32,
    require_nonneg_45: bool,
) -> Ret {
    if exec.shared().clock.is_real()
        && exec
            .call_cdecl(TK_MENU_GET_DUMMY_CONTROLER_FLAG, &[])
            .unwrap_or(0)
            != 1
    {
        let w = args.arg(Conv::Cdecl, 0);
        if w != 0 {
            #[allow(clippy::cast_possible_truncation)]
            let rep = exec
                .call_cdecl(TO_MENU_GET_CONTROL_PAD_REP, &[])
                .unwrap_or(0) as u16;
            if rep & 0x5000 != 0 {
                let mut mem = ArenaMem {
                    arena: Arc::clone(exec.shared().arena()),
                };
                cut_short_list_scroll(&mut mem, w, rep, up_state, down_state, require_nonneg_45);
            }
        }
    }
    next.call(exec, args)
}

fn tk_menu_list_window_ctrl_hook(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    list_window_pre_hook(exec, args, next, 9, 0xd, false)
}

fn tk_mn2_ctrl_sel_items_window_hook(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    list_window_pre_hook(exec, args, next, 5, 9, false)
}

fn menu_item_list_window_ctrl_hook(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    list_window_pre_hook(exec, args, next, 0xb, 0xf, true)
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
        table.chain(TO_MENU_GET_PAD_STATUS, Link::Rust(to_menu_get_pad_status_hook)),
        "TOMenuGetPadStatus ({TO_MENU_GET_PAD_STATUS:#010x}) not in table"
    );
    assert!(
        table.chain(PAD_REPEAT_BUTTON, Link::Rust(pad_repeat_button_hook)),
        "Pad_RepeatButton ({PAD_REPEAT_BUTTON:#010x}) not in table"
    );
    assert!(
        table.chain(ABMAP_READ_PAD, Link::Rust(abmap_read_pad_hook)),
        "AbmapReadPad ({ABMAP_READ_PAD:#010x}) not in table"
    );
    assert!(
        table.chain(
            INPUT_MANAGER_CLEAR_HOLD_TIMERS,
            Link::Rust(input_manager_clear_hold_timers_hook)
        ),
        "InputManager_ClearHoldTimers ({INPUT_MANAGER_CLEAR_HOLD_TIMERS:#010x}) not in table"
    );
    assert!(
        table.chain(
            INPUT_MANAGER_UPDATE_HOLD_TIMERS,
            Link::Rust(input_manager_update_hold_timers_hook)
        ),
        "InputManager_UpdateHoldTimers ({INPUT_MANAGER_UPDATE_HOLD_TIMERS:#010x}) not in table"
    );
    assert!(
        table.chain(VIRTUOS_IS_REP_BUTTON, Link::Rust(virtuos_is_rep_button_hook)),
        "Virtuos_InputManager_isRepButton ({VIRTUOS_IS_REP_BUTTON:#010x}) not in table"
    );
    assert!(
        table.chain(TK_MENU_LIST_WINDOW_CTRL, Link::Rust(tk_menu_list_window_ctrl_hook)),
        "TkMenuListWindowCtrl ({TK_MENU_LIST_WINDOW_CTRL:#010x}) not in table"
    );
    assert!(
        table.chain(
            TK_MN2_CTRL_SEL_ITEMS_WINDOW,
            Link::Rust(tk_mn2_ctrl_sel_items_window_hook)
        ),
        "TkMn2CtrlSelItemsWindow ({TK_MN2_CTRL_SEL_ITEMS_WINDOW:#010x}) not in table"
    );
    assert!(
        table.chain(
            MENU_ITEM_LIST_WINDOW_CTRL,
            Link::Rust(menu_item_list_window_ctrl_hook)
        ),
        "MenuItem_ListWindowCtrl ({MENU_ITEM_LIST_WINDOW_CTRL:#010x}) not in table"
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
        pacer: Option<(&mut RepeatPacer16, RepeatProfile)>,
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
                if let Some((pc, _)) = pacer {
                    pc.note_inactive(chosen, time);
                }
            } else {
                tr.restore_before_active(mem);
                get_pad_status(mem, &mut calls);
                tr.record_after_active(mem);
                if let Some((pc, prof)) = pacer {
                    let held: u16 = mem.read(TO_PAD_HELD);
                    let trg: u16 = mem.read(TO_PAD_TRG);
                    let rep = pc.step_mask(held, trg, TO_PAD_SKIP_MASK, time, prof);
                    mem.write(TO_PAD_REP, rep);
                    mem.write(TO_PAD_ALT_REP, rep);
                }
            }
        } else {
            get_pad_status(mem, &mut calls);
        }
        (
            mem.read(TO_PAD_HELD),
            mem.read(TO_PAD_TRG),
            mem.read(TO_PAD_REP),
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
        for preset in [RepeatSpeed::Normal, RepeatSpeed::Fast, RepeatSpeed::Fastest] {
            let prof = RepeatProfile::for_speed(preset);
            for speed in [1u32, 2, 4, 8, 16] {
                let mut mem = FakeMem::default();
                let mut tr = ToPadTracker::default();
                let mut pacer = RepeatPacer16::default();
                let mut trg_count = 0u32;
                let mut rep_count = 0u32;
                let total_updates = 3 * speed; // ~100 ms real time
                let dt_real = 1.0 / (30.0 * f64::from(speed));
                for u in 0..total_updates {
                    let real_t = 10.0 + f64::from(u) * dt_real;
                    let (_, trg, rep) = step_to_pad(
                        &mut mem,
                        Some(&mut tr),
                        Some((&mut pacer, prof)),
                        true,
                        DOWN,
                        real_t,
                    );
                    if trg & DOWN != 0 {
                        trg_count += 1;
                    }
                    if rep & DOWN != 0 {
                        rep_count += 1;
                    }
                }
                assert_eq!(trg_count, 1, "{preset:?} x{speed}: 100ms press must produce 1 trg");
                assert_eq!(rep_count, 1, "{preset:?} x{speed}: 100ms press must produce 1 rep");
            }
        }
    }

    #[test]
    fn held_key_for_one_real_second_is_speed_invariant_across_all_speeds() {
        const DOWN: u16 = 0x4000;
        let prof = RepeatProfile::for_speed(RepeatSpeed::Fast);
        let count_repeats = |speed: u32, real_time: bool| -> u32 {
            let mut mem = FakeMem::default();
            let mut tr = ToPadTracker::default();
            let mut pacer = RepeatPacer16::default();
            let total_updates = 30 * speed;
            let dt = 1.0 / (30.0 * f64::from(speed));
            let mut reps = 0u32;
            for u in 0..total_updates {
                let t = 10.0 + f64::from(u) * dt * if real_time { 1.0 } else { f64::from(speed) };
                let (_, _, rep) = step_to_pad(
                    &mut mem,
                    Some(&mut tr),
                    if real_time { Some((&mut pacer, prof)) } else { None },
                    true,
                    DOWN,
                    t,
                );
                if rep & DOWN != 0 {
                    reps += 1;
                }
            }
            reps
        };
        assert!(count_repeats(4, false) >= 30, "unfixed x4 scales repeat rate by 4x");

        let x1 = count_repeats(1, true);
        let x4 = count_repeats(4, true);
        let x8 = count_repeats(8, true);
        let x16 = count_repeats(16, true);
        assert!((11..=14).contains(&x1), "Fast x1 1.0s repeats ({x1}) expected in 11..=14");
        assert!(x1.abs_diff(x4) <= 1, "x4 ({x4}) must match x1 ({x1})");
        assert!(x1.abs_diff(x8) <= 1, "x8 ({x8}) must match x1 ({x1})");
        assert!(x1.abs_diff(x16) <= 1, "x16 ({x16}) must match x1 ({x1})");
    }

    #[test]
    fn confirm_held_across_ctrl_zero_transition_does_not_double_trigger() {
        const CONFIRM: u16 = 0x0020;
        let prof = RepeatProfile::for_speed(RepeatSpeed::Fast);
        {
            let mut mem = FakeMem::default();
            let (_, trg1, _) = step_to_pad(&mut mem, None, None, true, CONFIRM, 10.00);
            for k in 1..=5u32 {
                step_to_pad(&mut mem, None, None, false, CONFIRM, 10.00 + f64::from(k) * 0.008);
            }
            let (_, trg2, _) = step_to_pad(&mut mem, None, None, true, CONFIRM, 10.05);
            assert_eq!(trg1 & CONFIRM, CONFIRM);
            assert_eq!(
                trg2 & CONFIRM,
                CONFIRM,
                "unfixed TOGetPadStatus synthesizes a second trg edge across ctrl=0"
            );
        }

        {
            let mut mem = FakeMem::default();
            let mut tr = ToPadTracker::default();
            let mut pacer = RepeatPacer16::default();
            let (_, trg1, rep1) = step_to_pad(&mut mem, Some(&mut tr), Some((&mut pacer, prof)), true, CONFIRM, 10.00);
            assert_eq!(trg1 & CONFIRM, CONFIRM);
            assert_eq!(rep1 & CONFIRM, CONFIRM);

            for k in 1..=5u32 {
                step_to_pad(
                    &mut mem,
                    Some(&mut tr),
                    Some((&mut pacer, prof)),
                    false,
                    CONFIRM,
                    10.00 + f64::from(k) * 0.008,
                );
            }
            let (_, trg2, rep2) = step_to_pad(&mut mem, Some(&mut tr), Some((&mut pacer, prof)), true, CONFIRM, 10.05);
            assert_eq!(trg2 & CONFIRM, 0, "still-held Confirm must NOT re-trigger");
            assert_eq!(rep2 & CONFIRM, 0, "still-held Confirm at 50ms must NOT repeat");

            step_to_pad(&mut mem, Some(&mut tr), Some((&mut pacer, prof)), false, 0, 10.12);
            let (_, trg3, rep3) = step_to_pad(&mut mem, Some(&mut tr), Some((&mut pacer, prof)), true, CONFIRM, 10.15);
            assert_eq!(trg3 & CONFIRM, CONFIRM, "new press after release must trigger");
            assert_eq!(rep3 & CONFIRM, CONFIRM, "new press after release must set rep");
        }
    }

    #[test]
    fn pad_repeat_button_matches_shared_profile_and_is_speed_invariant() {
        const DOWN: u16 = 0x4000;
        const WORK: u32 = 0x0100_0000;
        let prof = RepeatProfile::for_speed(RepeatSpeed::Fast);

        let run_paced = |speed: u32, duration_s: f64| -> u32 {
            let mut pacer = PadRepeatPacer::default();
            #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
            let steps = (duration_s * 30.0 * f64::from(speed)).round() as u32;
            let dt = 1.0 / (30.0 * f64::from(speed));
            let mut reps = 0u32;
            let mut prev = 0u16;
            for u in 0..steps {
                let t = 10.0 + f64::from(u) * dt;
                let out = pacer.step(WORK, 0, DOWN, prev, t, prof);
                if out & DOWN != 0 {
                    reps += 1;
                }
                prev = DOWN;
            }
            reps
        };

        for speed in [1u32, 4, 8, 16] {
            assert_eq!(run_paced(speed, 0.10), 1, "x{speed} 100ms field press must give 1 rep");
        }
        let r1 = run_paced(1, 1.0);
        let r4 = run_paced(4, 1.0);
        let r8 = run_paced(8, 1.0);
        let r16 = run_paced(16, 1.0);
        assert!((11..=14).contains(&r1), "x1 Fast 1.0s field hold ({r1}) expected in 11..=14");
        assert!(r1.abs_diff(r4) <= 1 && r1.abs_diff(r8) <= 1 && r1.abs_diff(r16) <= 1);
    }

    #[test]
    fn fresh_press_during_ctrl_zero_is_not_swallowed() {
        const DOWN: u16 = 0x4000;
        const CONFIRM: u16 = 0x0020;
        let prof = RepeatProfile::for_speed(RepeatSpeed::Fast);

        let mut mem = FakeMem::default();
        let mut tr = ToPadTracker::default();
        let mut pacer = RepeatPacer16::default();
        step_to_pad(&mut mem, Some(&mut tr), Some((&mut pacer, prof)), true, 0, 10.00);
        step_to_pad(&mut mem, Some(&mut tr), Some((&mut pacer, prof)), false, DOWN, 10.01);
        let (held, trg, rep) = step_to_pad(&mut mem, Some(&mut tr), Some((&mut pacer, prof)), true, DOWN, 10.02);
        assert_eq!(held & DOWN, DOWN);
        assert_eq!(trg & DOWN, DOWN, "fresh press started during ctrl=0 must trigger on next active tick");
        assert_eq!(rep & DOWN, DOWN, "fresh press started during ctrl=0 must repeat on next active tick");

        let mut mem = FakeMem::default();
        let mut tr = ToPadTracker::default();
        let mut pacer = RepeatPacer16::default();
        let (_, trg1, _) = step_to_pad(&mut mem, Some(&mut tr), Some((&mut pacer, prof)), true, CONFIRM, 10.00);
        assert_eq!(trg1 & CONFIRM, CONFIRM);
        step_to_pad(&mut mem, Some(&mut tr), Some((&mut pacer, prof)), false, 0, 10.02);
        step_to_pad(&mut mem, Some(&mut tr), Some((&mut pacer, prof)), false, CONFIRM, 10.04);
        let (_, trg2, rep2) = step_to_pad(&mut mem, Some(&mut tr), Some((&mut pacer, prof)), true, CONFIRM, 10.06);
        assert_eq!(trg2 & CONFIRM, CONFIRM, "release + repress during ctrl=0 must trigger on next active tick");
        assert_eq!(rep2 & CONFIRM, CONFIRM);
    }

    #[test]
    fn abmap_read_pad_matches_shared_profile_at_all_speeds() {
        use ffx_pcui::abmap::{Pad, read_pad};
        const DOWN: u16 = 0x4000;
        let prof = RepeatProfile::for_speed(RepeatSpeed::Fast);
        let run = |speed: u32, duration_s: f64| -> (u32, u32) {
            let mut pad = Pad::default();
            let mut tr = AbmapRepeatTracker::default();
            #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
            let steps = (duration_s * 30.0 * f64::from(speed)).round() as u32;
            let dt = 1.0 / (30.0 * f64::from(speed));
            let (mut reps, mut firsts) = (0u32, 0u32);
            for u in 0..steps {
                read_pad(&mut pad, DOWN, None);
                let (r, f) = tr.step_with_profile(pad.now, pad.pressed, 10.0 + f64::from(u) * dt, prof);
                if r & DOWN != 0 {
                    reps += 1;
                }
                if f & DOWN != 0 {
                    firsts += 1;
                }
            }
            (reps, firsts)
        };

        for speed in [1u32, 4, 8, 16] {
            let (reps, firsts) = run(speed, 0.10);
            assert_eq!(firsts, 1, "x{speed} 100ms Sphere Grid tap must produce 1 first edge");
            assert_eq!(reps, 1, "x{speed} 100ms Sphere Grid tap must produce 1 repeat edge");
        }

        let (r1, f1) = run(1, 1.0);
        for speed in [4u32, 8, 16] {
            let (rs, fs) = run(speed, 1.0);
            assert!(r1.abs_diff(rs) <= 1, "x{speed} repeat ({rs}) must match x1 ({r1})");
            assert!(f1.abs_diff(fs) <= 1, "x{speed} first ({fs}) must match x1 ({f1})");
        }

        let mut tr = AbmapRepeatTracker::default();
        assert_eq!(tr.step_with_profile(DOWN, 0, 10.00, prof), (0, 0));
        assert_eq!(tr.step_with_profile(DOWN, 0, 10.15, prof), (0, 0));
        assert_eq!(tr.step_with_profile(DOWN, 0, 10.20, prof), (DOWN, DOWN));
    }

    #[test]
    fn held_pad_repeat_button_meets_fast_rate_and_accelerates_on_long_hold() {
        const DOWN: u16 = 0x4000;
        const WORK: u32 = 0x0100_0000;
        let prof = RepeatProfile::for_speed(RepeatSpeed::Fast);

        for speed in [1u32, 4, 16] {
            let mut pacer = PadRepeatPacer::default();
            let steps = 60 * speed; // 2.0 real seconds
            let dt = 1.0 / (30.0 * f64::from(speed));
            let mut first_repeat_at = None;
            let mut sec1 = 0u32;
            let mut sec2 = 0u32;
            let mut prev = 0u16;
            for u in 0..steps {
                let elapsed = f64::from(u) * dt;
                let t = 10.0 + elapsed;
                let out = pacer.step(WORK, 0, DOWN, prev, t, prof);
                if out & DOWN != 0 {
                    if u > 0 && first_repeat_at.is_none() {
                        first_repeat_at = Some(elapsed);
                    }
                    if elapsed < 1.0 {
                        sec1 += 1;
                    } else {
                        sec2 += 1;
                    }
                }
                prev = DOWN;
            }
            let delay = first_repeat_at.expect("must repeat during 2.0s hold");
            assert!(
                (0.16..=0.25).contains(&delay),
                "x{speed}: first repeat delay {delay:.3}s should be in 0.16..=0.25s"
            );
            assert!(
                sec1 + sec2 >= 30,
                "x{speed}: 2.0s Fast hold moved only {} steps (sec1={sec1}, sec2={sec2}), expected >= 30",
                sec1 + sec2
            );
            assert!(
                sec2 > sec1 + 8,
                "x{speed}: long hold must accelerate in 2nd second (sec1={sec1}, sec2={sec2})"
            );
        }
    }

    #[test]
    fn held_to_get_pad_status_accelerates_on_long_hold() {
        const DOWN: u16 = 0x4000;
        let prof = RepeatProfile::for_speed(RepeatSpeed::Fast);
        for speed in [1u32, 4, 16] {
            let mut mem = FakeMem::default();
            let mut tr = ToPadTracker::default();
            let mut pacer = RepeatPacer16::default();
            let steps = 60 * speed;
            let dt = 1.0 / (30.0 * f64::from(speed));
            let mut sec1 = 0u32;
            let mut sec2 = 0u32;
            for u in 0..steps {
                let elapsed = f64::from(u) * dt;
                let (_, _, rep) = step_to_pad(
                    &mut mem,
                    Some(&mut tr),
                    Some((&mut pacer, prof)),
                    true,
                    DOWN,
                    10.0 + elapsed,
                );
                if rep & DOWN != 0 {
                    if elapsed < 1.0 {
                        sec1 += 1;
                    } else {
                        sec2 += 1;
                    }
                }
            }
            assert!(
                sec2 > sec1 + 8,
                "x{speed}: TOGetPadStatus must accelerate on long hold (sec1={sec1}, sec2={sec2})"
            );
        }
    }

    #[test]
    fn held_abmap_read_pad_accelerates_on_long_hold() {
        use ffx_pcui::abmap::{Pad, read_pad};
        const DOWN: u16 = 0x4000;
        let prof = RepeatProfile::for_speed(RepeatSpeed::Fast);
        for speed in [1u32, 4, 16] {
            let mut pad = Pad::default();
            let mut tr = AbmapRepeatTracker::default();
            let steps = 60 * speed;
            let dt = 1.0 / (30.0 * f64::from(speed));
            let mut sec1 = 0u32;
            let mut sec2 = 0u32;
            for u in 0..steps {
                let elapsed = f64::from(u) * dt;
                read_pad(&mut pad, DOWN, None);
                let (_, first) = tr.step_with_profile(pad.now, pad.pressed, 10.0 + elapsed, prof);
                if first & DOWN != 0 {
                    if elapsed < 1.0 {
                        sec1 += 1;
                    } else {
                        sec2 += 1;
                    }
                }
            }
            assert!(
                sec2 > sec1 + 8,
                "x{speed}: AbmapReadPad first cursor must accelerate on long hold (sec1={sec1}, sec2={sec2})"
            );
        }
    }

    #[test]
    fn tk_menu_list_window_ctrl_does_not_drop_repeats_during_scroll() {
        use ffx_menu::tk::bridge::tk_menu_list_window_ctrl;
        const W: u32 = 0x0100_0000;
        const DOWN: u32 = 0x4000;

        let mut mem = FakeMem::default();
        mem.write(W + 0x28, 2u32); // state = idle input
        mem.write(W + 0x30, 50u16); // total rows
        mem.write(W + 0x32, 0u16); // top row
        mem.write(W + 0x34, 0u16); // target top
        mem.write(W + 0x3a, 8u16); // visible rows per page
        mem.write(W + 0x48, 0u16); // cursor row

        // Simulate 2.0 s at x1 (60 ticks at 30 Hz) feeding repeats every 2 ticks after tick 6,
        // applying cut_short_list_scroll before each TkMenuListWindowCtrl call just like the live hook.
        for tick in 0..60u32 {
            let is_trg = tick == 0;
            let is_rep = tick == 0 || (tick >= 6 && (tick - 6) % 2 == 0);
            let rep_word = if is_rep { DOWN as u16 } else { 0 };
            cut_short_list_scroll(&mut mem, W, rep_word, 9, 0xd, false);
            tk_menu_list_window_ctrl(&mut mem, W, &mut |_m, sym, _args| match sym {
                0x008b_e410 => DOWN,
                0x008b_e470 => u32::from(rep_word),
                0x008b_e4b0 if is_trg => DOWN,
                _ => 0,
            });
        }
        let cursor = mem.read::<u16>(W + 0x48);
        assert!(
            cursor >= 26,
            "TkMenuListWindowCtrl must not drop held repeats during 1-row scroll animation (cursor={cursor}, expected >= 26)"
        );
    }

    #[test]
    fn input_manager_pacer_and_presets_order_cleanly() {
        const MASK_DOWN: u32 = 1 << 14;
        let mut totals = [0u32; 3];
        for (idx, preset) in [RepeatSpeed::Normal, RepeatSpeed::Fast, RepeatSpeed::Fastest]
            .into_iter()
            .enumerate()
        {
            let prof = RepeatProfile::for_speed(preset);
            let mut pacer = InputManagerPacer::default();
            let mut prev = 0u32;
            let mut hits = 0u32;
            for tick in 0..120u32 {
                let t = 10.0 + f64::from(tick) / 60.0;
                pacer.on_update(MASK_DOWN, prev, t, prof);
                if pacer.consume_is_rep(MASK_DOWN, prev, MASK_DOWN, t, prof) {
                    hits += 1;
                }
                // On repeat ticks (prev != 0), a second query in the same tick must not double-fire.
                if prev != 0 {
                    assert!(!pacer.consume_is_rep(MASK_DOWN, prev, MASK_DOWN, t, prof));
                }
                prev = MASK_DOWN;
            }
            totals[idx] = hits;
        }
        assert!(
            totals[0] >= 25 && totals[1] > totals[0] && totals[2] > totals[1],
            "presets must increase monotonically (Normal={}, Fast={}, Fastest={})",
            totals[0],
            totals[1],
            totals[2]
        );
        // Clamping check for FFI setter.
        assert_eq!(set_repeat_speed(-5), 0);
        assert_eq!(set_repeat_speed(99), 2);
        assert_eq!(set_repeat_speed(1), 1);
    }

    #[test]
    fn input_manager_pacer_does_not_double_fire_when_press_tick_was_short_circuited() {
        // Models TOBtlGetChangePad (`0x008a_2160`): on press frame 0, `repeat_at & 0x4000 != 0`
        // short-circuits `|| inputIsRepButton(0x0800_0000)`. On frame 1 (33 ms later),
        // `repeat_at & 0x4000 == 0` so `isRepButton(0x0800_0000)` IS called while the key is
        // still held. It must NOT fire a stale initial-press repeat at 33 ms!
        const MASK_DOWN: u32 = 0x0800_0000;
        let prof = RepeatProfile::for_speed(RepeatSpeed::Fast);
        let mut pacer = InputManagerPacer::default();

        // Frame 0 (t = 10.000): fresh press; isRepButton NOT called (short-circuited).
        pacer.on_update(MASK_DOWN, 0, 10.000, prof);

        // Frame 1 (t = 10.033): still held; isRepButton IS called -> must be false!
        pacer.on_update(MASK_DOWN, MASK_DOWN, 10.033, prof);
        assert!(
            !pacer.consume_is_rep(MASK_DOWN, MASK_DOWN, MASK_DOWN, 10.033, prof),
            "short-circuited fresh press must NOT fire a stale repeat 33ms later"
        );
        // Still false at 150ms, fires at 200ms (Fast initial delay).
        pacer.on_update(MASK_DOWN, MASK_DOWN, 10.150, prof);
        assert!(!pacer.consume_is_rep(MASK_DOWN, MASK_DOWN, MASK_DOWN, 10.150, prof));
        pacer.on_update(MASK_DOWN, MASK_DOWN, 10.200, prof);
        assert!(pacer.consume_is_rep(MASK_DOWN, MASK_DOWN, MASK_DOWN, 10.200, prof));

        // ClearHoldTimers (`reset`) clears in-flight hold progress cleanly.
        pacer.reset();
        pacer.on_update(MASK_DOWN, MASK_DOWN, 10.250, prof);
        assert!(
            !pacer.consume_is_rep(MASK_DOWN, MASK_DOWN, MASK_DOWN, 10.250, prof),
            "after ClearHoldTimers, a still-held button must wait full initial delay again"
        );
    }

    #[test]
    fn confirm_held_across_long_ctrl_zero_gap_does_not_fire_repeat_on_return() {
        // B333's record_inactive froze TO_PAD_ACC during ctrl == 0 gaps so holding Confirm
        // across a >=200 ms menu transition or animation does not immediately fire rep on tick 1.
        const CONFIRM: u16 = 0x0020;
        let prof = RepeatProfile::for_speed(RepeatSpeed::Fast);
        let mut mem = FakeMem::default();
        let mut tr = ToPadTracker::default();
        let mut pacer = RepeatPacer16::default();

        let (_, trg1, rep1) = step_to_pad(&mut mem, Some(&mut tr), Some((&mut pacer, prof)), true, CONFIRM, 10.00);
        assert_eq!(trg1 & CONFIRM, CONFIRM);
        assert_eq!(rep1 & CONFIRM, CONFIRM);

        // ctrl == 0 for 300 ms (> 200 ms initial delay) while Confirm stays held.
        for k in 1..=10u32 {
            step_to_pad(
                &mut mem,
                Some(&mut tr),
                Some((&mut pacer, prof)),
                false,
                CONFIRM,
                10.00 + f64::from(k) * 0.030,
            );
        }

        // First active tick after the gap: must neither re-trigger nor fire a spurious repeat!
        let (_, trg2, rep2) = step_to_pad(&mut mem, Some(&mut tr), Some((&mut pacer, prof)), true, CONFIRM, 10.33);
        assert_eq!(trg2 & CONFIRM, 0, "still-held Confirm must not re-trigger after ctrl=0 gap");
        assert_eq!(
            rep2 & CONFIRM,
            0,
            "hold timer must freeze during ctrl=0 so Confirm does not fire rep on the first active tick"
        );
        // Holding for the full initial delay *after* resuming active ticks still repeats normally.
        let (_, _, rep3) = step_to_pad(&mut mem, Some(&mut tr), Some((&mut pacer, prof)), true, CONFIRM, 10.54);
        assert_eq!(rep3 & CONFIRM, CONFIRM, "still-held Confirm should repeat after 200ms active hold");
    }

    #[test]
    fn tap_on_other_axis_while_holding_fires_once_without_disturbing_held_axis() {
        const DOWN: u16 = 0x4000;
        const RIGHT: u16 = 0x2000;
        let prof = RepeatProfile::for_speed(RepeatSpeed::Fast);

        // RepeatPacer16 (TOGetPadStatus / TOMenuGetPadStatus / AbmapReadPad):
        let mut pacer = RepeatPacer16::default();
        assert_eq!(pacer.step_mask(DOWN, DOWN, TO_PAD_SKIP_MASK, 10.00, prof), DOWN);
        // 80ms later: Down is held, tap Right for 80ms (t = 10.08..10.16), then release Right.
        let mut right_fires = 0u32;
        for step in 0..5u32 {
            let t = 10.08 + f64::from(step) * 0.016;
            let trg = if step == 0 { RIGHT } else { 0 };
            let out = pacer.step_mask(DOWN | RIGHT, trg, TO_PAD_SKIP_MASK, t, prof);
            if out & RIGHT != 0 {
                right_fires += 1;
            }
            assert_eq!(out & DOWN, 0, "Down must not fire prematurely at t={t:.3}");
        }
        assert_eq!(right_fires, 1, "80ms Right tap during held Down must fire Right exact once");
        // Release Right at t = 10.18 -> Down still repeats on time at t = 10.20.
        assert_eq!(pacer.step_mask(DOWN, 0, TO_PAD_SKIP_MASK, 10.18, prof), 0);
        assert_eq!(pacer.step_mask(DOWN, 0, TO_PAD_SKIP_MASK, 10.20, prof), DOWN);

        // InputManagerPacer:
        const IM_DOWN: u32 = 1 << 14;
        const IM_RIGHT: u32 = 1 << 13;
        let mut im = InputManagerPacer::default();
        im.on_update(IM_DOWN, 0, 10.00, prof);
        assert!(im.consume_is_rep(IM_DOWN, 0, IM_DOWN, 10.00, prof));
        im.on_update(IM_DOWN | IM_RIGHT, IM_DOWN, 10.08, prof);
        assert!(im.consume_is_rep(IM_DOWN | IM_RIGHT, IM_DOWN, IM_RIGHT, 10.08, prof));
        assert!(!im.consume_is_rep(IM_DOWN | IM_RIGHT, IM_DOWN, IM_DOWN, 10.08, prof));
        im.on_update(IM_DOWN | IM_RIGHT, IM_DOWN | IM_RIGHT, 10.12, prof);
        assert!(!im.consume_is_rep(IM_DOWN | IM_RIGHT, IM_DOWN | IM_RIGHT, IM_RIGHT, 10.12, prof));
        im.on_update(IM_DOWN, IM_DOWN | IM_RIGHT, 10.20, prof);
        assert!(im.consume_is_rep(IM_DOWN, IM_DOWN | IM_RIGHT, IM_DOWN, 10.20, prof));
    }

    #[test]
    fn tk_menu_list_window_ctrl_scroll_cut_short_preserves_bounds_reversal_and_short_lists() {
        use ffx_menu::tk::bridge::tk_menu_list_window_ctrl;
        const W: u32 = 0x0100_0000;
        const UP: u16 = 0x1000;
        const DOWN: u16 = 0x4000;

        let step = |mem: &mut FakeMem, rep: u16, trg: u16| {
            cut_short_list_scroll(mem, W, rep, 9, 0xd, false);
            tk_menu_list_window_ctrl(mem, W, &mut |_m, sym, _args| match sym {
                0x008b_e410 => u32::from(rep),
                0x008b_e470 => u32::from(rep),
                0x008b_e4b0 => u32::from(trg),
                _ => 0,
            });
        };

        // 1. Short list (count=4 < visible=8): never enters scroll state, clamps at top/bottom.
        let mut mem = FakeMem::default();
        mem.write(W + 0x28, 2u32);
        mem.write(W + 0x30, 4u16);
        mem.write(W + 0x3a, 8u16);
        for _ in 0..10 {
            step(&mut mem, DOWN, 0);
        }
        assert_eq!(mem.read::<u16>(W + 0x48), 3, "short list clamps at count - 1");
        assert_eq!(mem.read::<u16>(W + 0x32), 0, "short list top stays 0");
        assert_eq!(mem.read::<u32>(W + 0x28), 2, "short list never enters scroll state");
        for _ in 0..10 {
            step(&mut mem, UP, 0);
        }
        assert_eq!(mem.read::<u16>(W + 0x48), 0, "short list clamps at 0");
        assert_eq!(mem.read::<u16>(W + 0x32), 0);

        // 2. Long list (count=12, visible=8): scroll to bottom, verify no skip & exact clamp,
        //    reverse mid-scroll, and scroll back to top.
        let mut mem = FakeMem::default();
        mem.write(W + 0x28, 2u32);
        mem.write(W + 0x30, 12u16);
        mem.write(W + 0x3a, 8u16);
        let mut prev_cursor = 0u16;
        for i in 0..15 {
            step(&mut mem, DOWN, if i == 0 { DOWN } else { 0 });
            let cur = mem.read::<u16>(W + 0x48);
            let top = mem.read::<u16>(W + 0x32);
            let target = mem.read::<u16>(W + 0x34);
            assert!(cur <= prev_cursor + 1, "must never skip an item ({prev_cursor} -> {cur})");
            assert_eq!(top, target, "top and target must remain in sync");
            assert!(cur >= top && cur < top + 8, "cursor {cur} must remain inside visible window [{top}, {})", top + 8);
            prev_cursor = cur;
        }
        assert_eq!(mem.read::<u16>(W + 0x48), 11, "must stop cleanly at last item");
        assert_eq!(mem.read::<u16>(W + 0x32), 4, "top must be count - visible = 4");
        assert_eq!(mem.read::<u16>(W + 0x46), 0, "scroll timer must settle to 0 at bottom");
        assert_eq!(mem.read::<u32>(W + 0x28), 2, "state must settle to idle (2) at bottom");

        // Now step back up to 0: verify every single step decrements by at most 1 and lands at (0, 0).
        for i in 0..15 {
            step(&mut mem, UP, if i == 0 { UP } else { 0 });
            let cur = mem.read::<u16>(W + 0x48);
            let top = mem.read::<u16>(W + 0x32);
            assert!(prev_cursor <= cur + 1, "up scroll must never skip an item ({prev_cursor} -> {cur})");
            assert!(cur >= top && cur < top + 8, "cursor {cur} must stay inside [{top}, {})", top + 8);
            prev_cursor = cur;
        }
        assert_eq!(mem.read::<u16>(W + 0x48), 0);
        assert_eq!(mem.read::<u16>(W + 0x32), 0);
        assert_eq!(mem.read::<u16>(W + 0x46), 0);
    }
}
