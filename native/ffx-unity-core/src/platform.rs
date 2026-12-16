// SPDX-License-Identifier: MIT OR Apache-2.0
// Adapted from gd-ffx; see THIRD-PARTY-NOTICES.md.

//! [`UnityPlatform`]: ffx-rust's platform seam (`ffx_host::platform::Platform`,
//! ffx-rust's docs/host.md "The platform seam") answered from Unity.
//!
//! The game runs on threads of its own and never calls into Unity; Unity's
//! main thread never calls into the game. The two meet in [`Bridge`], a few
//! mutexes and queues: Unity's side ([`crate::game::Game`]) writes the
//! window's size and focus, the keys, the mouse and the pads into it, the
//! game's side reads them when it pumps its messages and polls its devices.
//!
//! - **Window.** `windowed` is true: the game's window procedure gets its
//!   `WM_CREATE` and the messages Unity's window events become (`WM_SIZE`,
//!   `WM_ACTIVATE`, `WM_CLOSE`, queued and drained by `take_sent`).
//!   `WM_CLOSE` ends the run. The game's own posted messages go through
//!   a queue here.
//! - **Frames.** The null graphics device: the game's D3D11 calls are
//!   answered and dropped; Unity draws from the game's state instead
//!   (docs/architecture.md).
//! - **Input.** The system keyboard (`DirectInput` scan codes, 256 bytes)
//!   and mouse (`DIMOUSESTATE2`) as `DirectInput` devices, Unity's joypads as
//!   `XInput` pads (listed as game controllers so that the game adds them,
//!   as `FFX.exe` does with an `XInput` pad). Without the window's focus the
//!   keyboard and mouse fail with `DIERR_INPUTLOST`, as at the game's
//!   foreground cooperative level.
//! - **Sound.** The game's own mix (ffx-rust's FMOD mixer: 48,000 Hz
//!   interleaved stereo f32, blocks of 1,600 frames) goes into
//!   [`AudioQueue`]; Unity's side (via the audio-pull ABI) takes from it on Unity's audio thread
//!   as the device asks for frames ([`AudioQueue::fill`]). The output runs
//!   only while that player is attached; else the game's feeder follows
//!   the wall clock and the mix goes nowhere.
//! - **Steam** is absent; the **documents folder** is the sandbox the
//!   frontend passes to the boot, never the player's own.

use std::collections::{HashMap, VecDeque};
use std::sync::atomic::{AtomicBool, AtomicI32, AtomicU32, AtomicU64, Ordering};
use std::sync::{Arc, Mutex};
use std::time::Instant;

use ffx_host::platform::{
    DeviceCall, DeviceInfo, Message, Platform, Point, Property, Rect, WindowRequest,
};

/// Frames the player's pause fades the sound out over, and back in on resume (5 ms).
pub const PAUSE_FADE: usize = 240;

/// The handle of the game's window (any nonzero word the game keeps).
pub const WINDOW: u32 = 0x0002_0020;

/// `WM_SIZE`.
pub const WM_SIZE: u32 = 0x0005;
/// `WM_ACTIVATE`.
pub const WM_ACTIVATE: u32 = 0x0006;
/// `WM_CLOSE`.
pub const WM_CLOSE: u32 = 0x0010;
/// `WM_QUIT`.
const WM_QUIT: u32 = 0x0012;
/// `WM_DEVICECHANGE` and `DBT_DEVICEARRIVAL`: triggers `g_InputRescan` so pads
/// attached after boot (including click-to-move's synthetic stick on slot 0)
/// are enumerated by `Phyre_PFramework_PInput_Update`.
pub const WM_DEVICECHANGE: u32 = 0x0219;
pub const DBT_DEVICEARRIVAL: u32 = 0x8000;

/// `GUID_SysKeyboard`.
pub const SYS_KEYBOARD: u128 = 0x6f1d_2b61_d5a0_11cf_bfc7_4445_5354_0000;
/// `GUID_SysMouse`.
pub const SYS_MOUSE: u128 = 0x6f1d_2b60_d5a0_11cf_bfc7_4445_5354_0000;
/// The pads' instance GUIDs: this plus the pad's index in the low byte of
/// `Data1` (made up, as a driver's are).
const PAD_INSTANCE: u128 = 0x9d0f_7c00_6a71_11f1_8000_4744_4646_5800;
/// The `XInput` vendor and product the pads claim (Microsoft's Xbox 360
/// pad), so the game's `Input_IsXInputDevice` takes them as `XInput`.
pub const PAD_VENDOR: u32 = 0x045e;
/// See [`PAD_VENDOR`].
pub const PAD_PRODUCT: u32 = 0x028e;
/// `XInput`'s pads.
pub const PADS: usize = 4;

#[allow(clippy::cast_possible_wrap)] // HRESULT bits
const fn hr(v: u32) -> i32 {
    v as i32
}
const DI_OK: i32 = 0;
const DI_NOEFFECT: i32 = 1;
const DIERR_INPUTLOST: i32 = hr(0x8007_001e);
const DIERR_NOTACQUIRED: i32 = hr(0x8007_000c);
const DIERR_DEVICENOTREG: i32 = hr(0x8004_0154);
const DIERR_UNSUPPORTED: i32 = hr(0x8000_4001);
const DIERR_OTHERAPPHASPRIO: i32 = hr(0x8007_0005);

/// One of Unity's joypads as `XInput` sees it.
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Pad {
    /// `XINPUT_GAMEPAD` button bits.
    pub buttons: u16,
    /// Triggers, 0..=255.
    pub left_trigger: u8,
    /// See `left_trigger`.
    pub right_trigger: u8,
    /// Sticks, -32768..=32767, up positive.
    pub thumbs: [i16; 4],
}

impl Pad {
    /// `XINPUT_STATE` with `packet`.
    #[must_use]
    pub fn state(&self, packet: u32) -> [u8; 16] {
        let mut s = [0u8; 16];
        s[0..4].copy_from_slice(&packet.to_le_bytes());
        s[4..6].copy_from_slice(&self.buttons.to_le_bytes());
        s[6] = self.left_trigger;
        s[7] = self.right_trigger;
        for (i, t) in self.thumbs.iter().enumerate() {
            s[8 + 2 * i..10 + 2 * i].copy_from_slice(&t.to_le_bytes());
        }
        s
    }
}

/// The mouse between two polls: motion and wheel since the last, buttons
/// now.
#[derive(Debug, Clone, Copy, Default)]
pub struct Mouse {
    /// Relative motion since the last poll.
    pub dx: i32,
    /// See `dx`.
    pub dy: i32,
    /// Wheel since the last poll (120 a notch).
    pub dz: i32,
    /// Buttons (left, right, middle, then the extra ones).
    pub buttons: [bool; 8],
}

/// What a `DirectInput` device of the game's is behind.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum Device {
    Keyboard,
    Mouse,
    Pad(usize),
}

/// Stick deflection deadzone for 1-poll analog flick latching (matches `GameInput.StickNavDeadzone`).
const STICK_LATCH_DEADZONE: u16 = 6000;

/// DirectInput 256-key state with a 1-poll press/release latch between Unity's main thread and
/// the game thread's `GetDeviceState` poll, so a real press or release+repress during a long
/// `updateFFX` hitch is never dropped before the game samples it.
#[derive(Debug)]
struct KeyLatch {
    live: [u8; 256],
    latched_press: [u8; 256],
    latched_release: [u8; 256],
    last_polled: [u8; 256],
}

impl Default for KeyLatch {
    fn default() -> Self {
        Self {
            live: [0; 256],
            latched_press: [0; 256],
            latched_release: [0; 256],
            last_polled: [0; 256],
        }
    }
}

impl KeyLatch {
    fn clear(&mut self) {
        self.live.fill(0);
        self.latched_press.fill(0);
        self.latched_release.fill(0);
        self.last_polled.fill(0);
    }

    fn set(&mut self, scan: u8, down: bool) {
        let i = usize::from(scan);
        let was = self.live[i];
        self.live[i] = if down { 0x80 } else { 0 };
        if down && was == 0 {
            self.latched_press[i] = 0x80;
        } else if !down && self.last_polled[i] != 0 {
            self.latched_release[i] = 0x80;
        }
    }

    fn poll(&mut self) -> [u8; 256] {
        let mut out = [0u8; 256];
        for i in 0..256 {
            if self.latched_release[i] != 0 {
                out[i] = 0;
                self.latched_release[i] = 0;
                self.latched_press[i] = self.live[i];
            } else {
                out[i] = self.live[i] | self.latched_press[i];
                self.latched_press[i] = 0;
            }
            self.last_polled[i] = out[i];
        }
        out
    }
}

/// A pad as last written by Unity, its 1-poll press/release/stick latches, and delivered XInput packet number.
#[derive(Debug, Clone, Copy, Default)]
struct PadSlot {
    pad: Option<Pad>,
    packet: u32,
    vibration: [u16; 2],
    latched_press_buttons: u16,
    latched_release_buttons: u16,
    latched_triggers: [u8; 2],
    latched_thumbs: [i16; 4],
    last_polled: Option<Pad>,
    delivered_packet: u32,
}

impl PadSlot {
    fn clear_latches(&mut self) {
        self.latched_press_buttons = 0;
        self.latched_release_buttons = 0;
        self.latched_triggers = [0; 2];
        self.latched_thumbs = [0; 4];
        self.last_polled = None;
    }

    fn update(&mut self, packet: u32, pad: Option<Pad>) {
        if let Some(next) = pad {
            let prev_live = self.pad.unwrap_or_default();
            self.latched_press_buttons |= next.buttons & !prev_live.buttons;
            if let Some(polled) = self.last_polled {
                self.latched_release_buttons |= polled.buttons & !next.buttons;
            }
            if next.left_trigger > 0 && prev_live.left_trigger == 0 {
                self.latched_triggers[0] = self.latched_triggers[0].max(next.left_trigger);
            }
            if next.right_trigger > 0 && prev_live.right_trigger == 0 {
                self.latched_triggers[1] = self.latched_triggers[1].max(next.right_trigger);
            }
            for a in 0..4 {
                let mag = next.thumbs[a].unsigned_abs();
                if mag > STICK_LATCH_DEADZONE && mag >= self.latched_thumbs[a].unsigned_abs() {
                    self.latched_thumbs[a] = next.thumbs[a];
                }
            }
            self.pad = Some(next);
            self.packet = packet;
        } else {
            self.pad = None;
            self.packet = packet;
            self.vibration = [0; 2];
            self.clear_latches();
        }
    }

    fn poll(&mut self) -> Option<[u8; 16]> {
        let live = self.pad?;
        let mut out = live;
        let rel = self.latched_release_buttons;
        let prs = self.latched_press_buttons;
        out.buttons = (live.buttons | prs) & !rel;
        self.latched_release_buttons = 0;
        self.latched_press_buttons = live.buttons & rel;
        if out.left_trigger == 0 && self.latched_triggers[0] != 0 {
            out.left_trigger = self.latched_triggers[0];
        }
        if out.right_trigger == 0 && self.latched_triggers[1] != 0 {
            out.right_trigger = self.latched_triggers[1];
        }
        self.latched_triggers = [0; 2];
        for a in 0..4 {
            if out.thumbs[a].unsigned_abs() <= STICK_LATCH_DEADZONE
                && self.latched_thumbs[a].unsigned_abs() > STICK_LATCH_DEADZONE
            {
                out.thumbs[a] = self.latched_thumbs[a];
            }
            self.latched_thumbs[a] = 0;
        }
        if self.last_polled != Some(out) || self.delivered_packet == 0 {
            self.delivered_packet = self.delivered_packet.wrapping_add(1);
            if self.delivered_packet == 0 {
                self.delivered_packet = 1;
            }
            self.last_polled = Some(out);
        }
        Some(out.state(self.delivered_packet))
    }
}

/// The mix's sample rate (FMOD's, ffx-rust's mixer).
pub const AUDIO_RATE: u32 = 48_000;
/// Frames the game's feeder keeps queued for Unity's player
/// (`Platform::audio_target`): three of the mixer's 1,600-frame blocks (100 ms)
/// instead of ffx-rust's default 6,400, sized for WASAPI's own buffer. Measured
/// at Besaid over 60 s (headless): 6,400 frames 147 ms and no underrun, 4,800
/// 114 ms and none, 4,000 78 underruns, 3,200 699. The floor is the mixer's
/// block: it pushes 1,600 frames at a time.
pub const AUDIO_TARGET: usize = 4_800;
/// Frames queued before the output (re)starts after an underrun: the target,
/// as `Platform::audio_target` asks.
#[cfg(test)]
pub const AUDIO_PREFILL: usize = AUDIO_TARGET;

/// The target in use: [`AUDIO_TARGET`], or `FFX_AUDIO_TARGET` (frames, 1,600 to
/// 24,000) for trying another on a slow machine.
pub fn audio_target() -> usize {
    static T: std::sync::OnceLock<usize> = std::sync::OnceLock::new();
    *T.get_or_init(|| {
        std::env::var("FFX_AUDIO_TARGET")
            .ok()
            .and_then(|v| v.trim().parse::<usize>().ok())
            .map_or(AUDIO_TARGET, |v| v.clamp(1_600, AUDIO_MAX_QUEUE))
    })
}
/// Whether the stretch may run at `rate` now, for a push that puts `frames` onto `queued` (at a start, what is left of
/// the block after the window the stretch holds back: [`crate::stretch::Stretcher::first_push_frames`]): always when it
/// runs already (or at 1×, where it doesn't), and to start only when the queue is at its target after the push. The
/// feeder tops the queue up to the target and no further (`ffx_host::audio::feed_due_to`): before a push the queue is
/// always below it, so the push's own frames count (a check on the queue alone never opened in play: test-box,
/// 2026-12-04), but only those it puts out (a whole block's let the start leave the queue 1,390 frames short, and battle
/// ×1.5 ran dry 0.13 s after it).
fn stretch_may_start(rate: f64, running: bool, queued: usize, frames: usize) -> bool {
    rate == 1.0 || running || queued + frames >= audio_target()
}

/// The queue as the feeder should see it while the stretch runs at `rate`: ffx-rust's feeder mixes
/// ceil((target - queued) / 1,600) blocks a look (`ffx_host::audio::feed_due_to`), counting a block as 1,600 frames,
/// but a stretched block queues 1,600 / `rate`. Seen as it is, the queue would sit up to a block's shortfall below the
/// target after every top-up (4,000 frames at ×2, a few hundred over Unity's 4,096-frame pull: test-box, 2026-12-04,
/// battle ×1.5 and ×2 ran dry). The shortfall scaled by the rate makes the top-up fill it to the target again.
fn feed_queued(queued: usize, rate: f64, target: usize) -> usize {
    if queued >= target || rate == 1.0 {
        return queued;
    }
    #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss, clippy::cast_precision_loss)] // small, >= 0
    let short = ((target - queued) as f64 * rate).ceil() as usize;
    target.saturating_sub(short)
}

/// An underrun before any push (its time since the last push): `i64::MAX`, so it reads as a C# long too.
#[allow(clippy::cast_sign_loss)] // positive
const NO_PUSH: u64 = i64::MAX as u64;

/// Underruns recorded with their time and update (the first ones only).
pub const UNDERRUN_SLOTS: usize = 8;

/// The time underruns are counted from: the first call (made from [`AudioQueue::start`], off the audio thread).
fn epoch() -> Instant {
    static EPOCH: std::sync::OnceLock<Instant> = std::sync::OnceLock::new();
    *EPOCH.get_or_init(Instant::now)
}
/// Frames the queue keeps at most (half a second); older ones are dropped.
pub const AUDIO_MAX_QUEUE: usize = 24_000;
/// The mixer's block (`ffx_sound::mixer::BLOCK`).
const MIX_BLOCK: usize = 1_600;
/// The most frames one pushed block becomes after the time-stretch (the slowest rate, and what it held).
const STRETCHED_BLOCK: usize = 4 * MIX_BLOCK + 4 * crate::stretch::MAX_PERIOD;
/// How long a flush keeps dropping pushes: a few feeder periods (4 ms), so
/// a block mixed before the flush is not queued after it.
pub const FLUSH_HOLD: std::time::Duration = std::time::Duration::from_millis(20);

/// One audio stream's FIFO buffer and pause fade counters (either the whole mix or one bus).
#[derive(Debug, Default)]
struct BusRing {
    /// Interleaved stereo, oldest first.
    samples: VecDeque<f32>,
    /// Frames of the pause fade-out still to hand out (then silence), and of the fade-in on resume.
    fade_out: usize,
    fade_in: usize,
    /// Lane B470: the player's level on this bus as last handed out (0..1; `None` before the first frame, which takes
    /// the level as it is): a change ramps over [`PAUSE_FADE`] frames for a full swing, so a slider never clicks.
    gain: Option<f32>,
}

/// Lane B470: the most the player's level on a bus moves in one frame (a full swing in [`PAUSE_FADE`] frames, 5 ms).
#[allow(clippy::cast_precision_loss)] // small
const GAIN_STEP: f32 = 1.0 / PAUSE_FADE as f32;

/// The level one frame on from `g` toward `target`, by at most [`GAIN_STEP`].
fn gain_toward(g: f32, target: f32) -> f32 {
    if (g - target).abs() <= GAIN_STEP {
        target
    } else if g < target {
        g + GAIN_STEP
    } else {
        g - GAIN_STEP
    }
}

impl BusRing {
    fn frames(&self) -> usize {
        self.samples.len() / 2
    }

    fn clear(&mut self) {
        self.samples.clear();
        // room for the most the queue holds and one more block, so a push
        // under the lock never grows it (the audio thread waits on it)
        self.samples
            .reserve((2 * AUDIO_MAX_QUEUE + 2 * STRETCHED_BLOCK).saturating_sub(self.samples.capacity()));
    }

    fn set_paused(&mut self, on: bool) {
        // the gain carries over a toggle mid-fade: no step either way
        if on {
            self.fade_out = PAUSE_FADE - self.fade_in;
            self.fade_in = 0;
        } else {
            self.fade_in = PAUSE_FADE - self.fade_out;
            self.fade_out = 0;
        }
    }

    fn push_clamped(&mut self, block: &[f32]) -> u64 {
        self.samples.extend(block.iter().copied());
        // whole frames only, so left and right stay in place
        let over = self.samples.len().saturating_sub(2 * AUDIO_MAX_QUEUE) & !1;
        if over > 0 {
            self.samples.drain(..over);
            over as u64 / 2
        } else {
            0
        }
    }
}

/// The samples between the game's mixer and Unity's player.
#[derive(Debug, Default)]
struct AudioRing {
    /// Whole-mix queue (used when per-bus mode is off).
    whole: BusRing,
    /// Per-bus queues (lane B356: music, ambience, voice, effects, movie).
    buses: [BusRing; crate::buses::COUNT],
    /// Whether the queues currently hold per-bus samples (`push_buses`) rather than a summed mix (`push`).
    bus_mode: bool,
    /// Unity's side has a player pulling (kept under the lock, so a push
    /// never lands after the player left).
    last_pull: Option<Instant>,
    /// Handing frames to the player (false at the start and after an
    /// underrun until the prefill frames are queued).
    playing: bool,
    /// The queue's time average while playing, since the player attached:
    /// frames times seconds, and the seconds (by Little's law, the mean
    /// delay of a frame is the mean queue over the rate, however bursty the
    /// device's asks are).
    area: f64,
    span: f64,
    /// When the queue last changed (push or fill).
    since: Option<Instant>,
    /// When the last block was pushed (an underrun's diagnostics).
    pushed: Option<Instant>,
    /// Silent until then: pushes are dropped and fills hand out silence
    /// (a skipped movie's sound, until the game has zeroed its channel).
    hold_until: Option<Instant>,
}

impl AudioRing {
    fn held(&self, now: Instant) -> bool {
        self.hold_until.is_some_and(|t| now < t)
    }

    fn active(&self, now: Instant) -> bool {
        self.last_pull.is_some_and(|t| {
            now.saturating_duration_since(t) < std::time::Duration::from_millis(250)
        })
    }

    fn clear(&mut self) {
        self.whole.clear();
        for b in &mut self.buses {
            b.clear();
        }
        self.playing = false;
    }

    fn clear_samples_no_alloc(&mut self) {
        self.whole.samples.clear();
        for b in &mut self.buses {
            b.samples.clear();
        }
        self.playing = false;
    }

    /// Frames queued for the unpaused buses (or the reference bus when all are paused; whole queue in whole mode).
    fn queued_for(&self, mask: u32) -> usize {
        if !self.bus_mode {
            return self.whole.frames();
        }
        let mask = mask & crate::buses::ALL_MASK;
        if mask == crate::buses::ALL_MASK {
            return self.ref_queued();
        }
        (0..crate::buses::COUNT)
            .filter(|&b| (mask & (1u32 << b)) == 0)
            .map(|b| self.buses[b].frames())
            .min()
            .unwrap_or(0)
    }

    /// Frames queued on the game/movie reference timeline (movie/voice/effects in bus mode; whole queue otherwise).
    fn ref_queued(&self) -> usize {
        if self.bus_mode {
            self.buses[crate::buses::MOVIE].frames()
        } else {
            self.whole.frames()
        }
    }

    /// The queue is about to change at `now`: what it held since the last
    /// change goes into the time average (while playing).
    fn tick(&mut self, now: Instant, queued: usize) {
        if let Some(t) = self.since
            && self.playing
        {
            let dt = now.saturating_duration_since(t).as_secs_f64();
            #[allow(clippy::cast_precision_loss)] // frame counts are small
            let q = queued as f64;
            self.area += q * dt;
            self.span += dt;
        }
        self.since = Some(now);
    }

    /// The queue's time average in frames (0 before any playing).
    fn mean(&self) -> usize {
        if self.span > 0.0 {
            #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // >= 0, small
            let m = (self.area / self.span).round() as usize;
            m
        } else {
            0
        }
    }
}

/// The game's mix on its way to Unity's audio, kept as ffx-rust's WASAPI
/// output keeps it (its `rust_audio_out.rs`): the game's feeder pushes
/// blocks and never waits; the player takes frames on Unity's audio
/// thread exactly as the device asks for them ([`AudioQueue::fill`]), so
/// the queue is all the buffering on our side and `audio_queued` reports
/// all of it to the feeder. At most [`AUDIO_MAX_QUEUE`] frames are kept,
/// the oldest dropped; a fill hands out silence until the prefill
/// frames are there, and counts an underrun when the device asked for
/// more than there was while playing.
#[derive(Debug, Default)]
pub struct AudioQueue {
    ring: Mutex<AudioRing>,
    /// The game asked for the output (`audio_start`) and has not ended.
    started: AtomicBool,
    muted: AtomicBool,
    /// Per-bus pause bitmask (lane B356): bit `b` holds bus `b` in place while unpaused buses continue.
    paused_mask: AtomicU32,
    /// Set whenever any pause mask was active (including `ALL_MASK`, where the feeder stops calling `plan()`) so the
    /// next unpaused `plan()` re-bases `GameRate` without falsely tripping its stall detector (lane B356 review).
    needs_rate_resume: AtomicBool,
    underruns: AtomicU64,
    /// The first [`UNDERRUN_SLOTS`] underruns: the milliseconds since the process's first queue and the game's update
    /// count, set on the audio thread without a lock or an allocation.
    underrun_at: [AtomicU64; UNDERRUN_SLOTS],
    underrun_update: [AtomicU64; UNDERRUN_SLOTS],
    /// And what each found: the frames queued, the frames asked, and the microseconds since the last push (what ran
    /// dry, how large a pull, how long the feeder had been away).
    underrun_had: [AtomicU64; UNDERRUN_SLOTS],
    underrun_asked: [AtomicU64; UNDERRUN_SLOTS],
    underrun_since_push_us: [AtomicU64; UNDERRUN_SLOTS],
    /// Frames dropped (the queue was full).
    dropped: AtomicU64,
    /// Frames handed to the player.
    pulled: AtomicU64,
    /// The RMS (f32 bits) of the last fill: what the device got, whole mix and per bus.
    output_level: AtomicU32,
    bus_output_level: [AtomicU32; crate::buses::COUNT],
    /// Lane B470: the player's level on each bus as a cut, 100 less the percent (0, the default: full), so the level
    /// reaches the sound in FFXU's own mix, which goes on while the game is held (the Esc menu, Settings).
    level_cut: [AtomicU32; crate::buses::COUNT],
    /// The time-stretch at the game's speed (B18), on the feeder's thread only: pushes go through it.
    stretch: Mutex<StretchState>,
}

/// The mix's time-stretch and what it follows.
#[derive(Debug)]
struct StretchState {
    stretcher: crate::stretch::Stretcher,
    rate: crate::stretch::GameRate,
    /// The rate the last block was stretched at (1: bypassed), for diagnostics.
    last: f64,
    /// Input and output frames since the start (output / input is the mean rate's inverse).
    frames_in: u64,
    frames_out: u64,
    /// The time-average of the stretch's delay on what follows (held input / rate), in seconds: the sound's delay
    /// beyond the queue.
    delay: f64,
    /// Blocks stretched (not bypassed), and the time they took on the feeder's thread: the stretch's cost.
    blocks: u64,
    busy_ns: u64,
    worst_ns: u64,
    /// The largest gap between the game's clock and the sound's (wall seconds), two seconds after the stretch starts and
    /// while the game updates (a stall's own first quarter second is not a sync error).
    worst_gap: f64,
    /// When the stretch last started (or changed speed), for that.
    engaged: Option<Instant>,
    /// The stretch's switches on and off, and the joins' steps: see [`StretchStats::switch_step`].
    switches: u64,
    switch_step: f32,
    join_step: f32,
    /// The last two frames pushed (left + right), for the step across the next join.
    tail: [f32; 2],
    /// The stretch's first starts: (milliseconds on the underruns' clock, game update, frames queued after the push).
    starts: [(u64, u64, u64); UNDERRUN_SLOTS],
    started: usize,
    /// The last pushes' ends: (frames out, mixed frames the stretch had used up), oldest first in a ring at `marks_at`,
    /// to map the frames played back onto the mix (a queue filled at several rates has no one rate to divide by).
    marks: [(u64, u64); MARKS],
    marks_at: usize,
    start: Instant,
    /// The mix one bus at a time (B24): music and ambience in real time, the rest each through its own stretch.
    buses: crate::buses::BusMix,
    /// The last block came one bus at a time ([`AudioQueue::push_buses`]), not summed ([`AudioQueue::push`]).
    bus_mode: bool,
}

/// Pushes remembered for [`AudioQueue::heard_frames`]: two seconds of blocks, far more than the queue holds.
const MARKS: usize = 64;

impl StretchState {
    /// The step across the join into `out` (its second difference, left + right) over `out`'s own mean step.
    #[allow(clippy::cast_precision_loss)] // a ratio
    fn join_step(&self, out: &[f32]) -> f32 {
        let frames = out.len() / 2;
        if frames < 3 {
            return 0.0;
        }
        let mono = |i: usize| out[2 * i] + out[2 * i + 1];
        let mut sum = 0.0;
        for i in 1..frames - 1 {
            sum += (mono(i + 1) - 2.0 * mono(i) + mono(i - 1)).abs();
        }
        let mean = sum / (frames - 2) as f32;
        let across = (mono(0) - 2.0 * self.tail[1] + self.tail[0]).abs();
        if mean > 1e-6 { across / mean } else { 0.0 }
    }
}

impl Default for StretchState {
    fn default() -> Self {
        Self {
            stretcher: crate::stretch::Stretcher::new(MIX_BLOCK),
            rate: crate::stretch::GameRate::default(),
            last: 1.0,
            frames_in: 0,
            frames_out: 0,
            delay: 0.0,
            blocks: 0,
            busy_ns: 0,
            worst_ns: 0,
            worst_gap: 0.0,
            engaged: None,
            switches: 0,
            switch_step: 0.0,
            join_step: 0.0,
            tail: [0.0; 2],
            marks: [(0, 0); MARKS],
            marks_at: 0,
            starts: [(0, 0, 0); UNDERRUN_SLOTS],
            started: 0,
            start: Instant::now(),
            buses: crate::buses::BusMix::new(),
            bus_mode: false,
        }
    }
}

/// The time-stretch's state (diagnostics).
#[derive(Debug, Clone, Default, PartialEq)]
pub struct StretchStats {
    /// The rate of the last block (1: bypassed).
    pub rate: f64,
    /// The stretch's delay now, in frames of input, at most.
    pub latency: usize,
    /// The stretch's mean delay on the sound (held input over the rate; 0 bypassed), in seconds.
    pub delay: f64,
    /// Mixed frames the stretch holds now (not yet queued).
    pub held: usize,
    /// The game's clock less the sound's while the stretch runs (0 at 1×), now and at most since the start, in wall
    /// milliseconds (the gap in game time over the rate).
    pub gap_ms: f64,
    pub worst_gap_ms: f64,
    /// Mixed frames in and played frames out, since the start.
    pub frames_in: u64,
    pub frames_out: u64,
    /// Blocks stretched (not bypassed) since the start, and the mean and the longest time one took, in µs.
    pub blocks: u64,
    pub mean_us: f64,
    pub worst_us: f64,
    /// The stretch's switches (on or off) since the start.
    pub switches: u64,
    /// The largest step across a join where the stretch switched, and across any other join (the baseline): the
    /// join's second difference over the block's own mean. A click at a switch shows as a switch step well above the
    /// join step.
    pub switch_step: f32,
    pub join_step: f32,
    /// The stretch's first starts: (milliseconds on [`AudioQueue::clock_ms`]'s clock, game update, frames queued after
    /// the starting push), to set beside the underruns'.
    pub starts: Vec<(u64, u64, u64)>,
    /// The last block came one bus at a time (B24), and each bus's state then.
    pub bus_mode: bool,
    pub buses: [crate::buses::LaneStats; crate::buses::COUNT],
    /// The 1× blocks checked against the sum of their buses, and the largest difference ([`crate::buses::BusMix::sum_check`]).
    pub bus_sum: (u64, f32),
}

/// The output's counters (diagnostics).
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct AudioStats {
    /// The output runs (started and a player attached).
    pub running: bool,
    /// Frames queued now.
    pub queued: usize,
    /// Underruns so far (the queue ran dry).
    pub underruns: u64,
    /// Frames dropped so far (the queue was full).
    pub dropped: u64,
    /// Frames handed to the player so far.
    pub pulled: u64,
    /// The queue's time average while playing, since the player attached
    /// (0 before): the mean delay between the mixer and Unity's mix, in
    /// frames.
    pub mean_queued: usize,
}

impl AudioQueue {
    /// The game asked for the output.
    pub fn start(&self) {
        let _ = audio_target(); // Resolve the override off the callback thread.
        let _ = epoch();
        self.reset_stretch();
        self.needs_rate_resume.store(false, Ordering::Release);
        lock(&self.ring).clear();
        self.started.store(true, Ordering::Release);
    }

    /// The game ended: nothing more comes and what is queued goes (no stale
    /// tail for a later player, no underrun for the silence after).
    pub fn stop(&self) {
        self.started.store(false, Ordering::Release);
        self.needs_rate_resume.store(false, Ordering::Release);
        self.reset_stretch();
        lock(&self.ring).clear();
    }

    /// Drops what the time-stretch holds (the queue it feeds was cleared).
    fn reset_stretch(&self) {
        let mut st = lock(&self.stretch);
        st.stretcher.reset();
        st.buses.reset();
    }

    /// The mixed frames heard so far: the frames played back (out of the stretch, less those still queued), mapped
    /// onto the mix through the last pushes' ends (linear within a push: within a splice, under 14 ms). Diagnostics
    /// for the movie's sync check.
    #[must_use]
    pub fn heard_frames(&self) -> f64 {
        let st = lock(&self.stretch);
        #[allow(clippy::cast_precision_loss)] // frames
        let played = st.frames_out.saturating_sub(self.ref_queued() as u64) as f64;
        let mut after: Option<(u64, u64)> = None;
        // newest first: the first mark at or before the played frames, and the one after it
        for k in 1..=MARKS {
            let m = st.marks[(st.marks_at + MARKS - k) % MARKS];
            #[allow(clippy::cast_precision_loss)]
            if (m.0 as f64) <= played {
                #[allow(clippy::cast_precision_loss)]
                return match after {
                    Some(a) if a.0 > m.0 => {
                        m.1 as f64 + (played - m.0 as f64) * (a.1 - m.1) as f64 / (a.0 - m.0) as f64
                    }
                    _ => m.1 as f64,
                };
            }
            after = Some(m);
        }
        0.0
    }

    /// The game's mixed frames pushed so far (48,000 a second of the mix).
    #[must_use]
    pub fn mixed_frames(&self) -> u64 {
        lock(&self.stretch).frames_in
    }

    /// The rate the last block was stretched at (1: bypassed): the heard sound's pace, in mixed seconds a second.
    #[must_use]
    pub fn stretch_rate(&self) -> f64 {
        lock(&self.stretch).last
    }

    /// How far the heard sound is behind the mixer, in mixed frames (48,000 a second of the game's mix): the mixed
    /// frames pushed less those heard ([`AudioQueue::heard_frames`]), the queue and what the stretch holds, at whatever
    /// rates they were stretched. A movie's picture follows it (B18: the heard sound is the movie's master clock): the
    /// frame heard now is the game's movie frame less this, less Unity's own buffer. 0 before any push.
    #[must_use]
    pub fn heard_behind(&self) -> f64 {
        let mixed = {
            let st = lock(&self.stretch);
            #[allow(clippy::cast_precision_loss)] // frames
            let m = st.frames_in as f64;
            m
        };
        (mixed - self.heard_frames()).max(0.0)
    }

    /// The first underruns, as (milliseconds since the first start, game update) pairs, oldest first.
    #[must_use]
    pub fn underrun_times(&self) -> Vec<(u64, u64)> {
        let n = usize::try_from(self.underruns.load(Ordering::Acquire)).unwrap_or(usize::MAX).min(UNDERRUN_SLOTS);
        (0..n)
            .map(|i| (self.underrun_at[i].load(Ordering::Relaxed), self.underrun_update[i].load(Ordering::Relaxed)))
            .collect()
    }

    /// What the first underruns found, as (frames queued, frames asked, microseconds since the last push; [`NO_PUSH`]:
    /// none yet), in the order of [`AudioQueue::underrun_times`].
    #[must_use]
    pub fn underrun_details(&self) -> Vec<(u64, u64, u64)> {
        let n = usize::try_from(self.underruns.load(Ordering::Acquire)).unwrap_or(usize::MAX).min(UNDERRUN_SLOTS);
        (0..n)
            .map(|i| {
                (
                    self.underrun_had[i].load(Ordering::Relaxed),
                    self.underrun_asked[i].load(Ordering::Relaxed),
                    self.underrun_since_push_us[i].load(Ordering::Relaxed),
                )
            })
            .collect()
    }

    /// The milliseconds since the first start (the clock of [`AudioQueue::underrun_times`]).
    #[must_use]
    pub fn clock_ms(&self) -> u64 {
        #[allow(clippy::cast_possible_truncation)]
        let ms = epoch().elapsed().as_millis() as u64;
        ms
    }

    /// The time-stretch's state.
    #[must_use]
    pub fn stretch_stats(&self) -> StretchStats {
        let s = lock(&self.stretch);
        let mut buses = s.buses.stats();
        let mask = self.paused_buses();
        for (b, lane) in buses.iter_mut().enumerate() {
            if (mask & (1u32 << b)) != 0 {
                lane.level_out = f32::from_bits(self.bus_output_level[b].load(Ordering::Relaxed));
            }
        }
        StretchStats {
            rate: s.last,
            latency: if s.bus_mode { s.buses.latency_frames() } else { s.stretcher.latency_frames() },
            delay: s.delay,
            held: if s.bus_mode { s.buses.lag_frames() } else { s.stretcher.held_frames() },
            gap_ms: 1000.0 * s.rate.gap() / s.last,
            worst_gap_ms: 1000.0 * s.worst_gap,
            frames_in: s.frames_in,
            frames_out: s.frames_out,
            blocks: s.blocks,
            #[allow(clippy::cast_precision_loss)] // diagnostics
            mean_us: if s.blocks == 0 { 0.0 } else { s.busy_ns as f64 / s.blocks as f64 / 1000.0 },
            #[allow(clippy::cast_precision_loss)]
            worst_us: s.worst_ns as f64 / 1000.0,
            switches: s.switches,
            switch_step: s.switch_step,
            join_step: s.join_step,
            starts: s.starts[..s.started].to_vec(),
            bus_mode: s.bus_mode,
            buses,
            bus_sum: s.buses.sum_check(),
        }
    }

    /// Drops what is queued and not yet pulled and holds the output silent
    /// for `hold` (pushes dropped, fills silent; the feeder follows the wall
    /// clock meanwhile): a skipped movie's sound, from the press until the
    /// game has zeroed its channel ([`AudioQueue::flush`]). Returns the
    /// frames dropped.
    pub fn hold(&self, hold: std::time::Duration) -> usize {
        self.reset_stretch();
        let now = Instant::now();
        let mut r = lock(&self.ring);
        let n = if r.bus_mode {
            r.buses.iter().map(BusRing::frames).max().unwrap_or(0)
        } else {
            r.whole.frames()
        };
        r.clear();
        r.hold_until = Some(now + hold);
        n
    }

    /// Drops what is queued and not yet pulled and ends a [`hold`] after
    /// [`FLUSH_HOLD`] (a block the feeder mixed before the flush is not
    /// queued after it): the player hears silence until the prefill is
    /// queued again. Returns the frames dropped.
    ///
    /// [`hold`]: AudioQueue::hold
    pub fn flush(&self) -> usize {
        self.reset_stretch();
        let now = Instant::now();
        let mut r = lock(&self.ring);
        let n = if r.bus_mode {
            r.buses.iter().map(BusRing::frames).max().unwrap_or(0)
        } else {
            r.whole.frames()
        };
        r.clear();
        r.hold_until = Some(now + FLUSH_HOLD);
        n
    }

    /// The RMS (0..1) of the last fill: what the device got last.
    #[must_use]
    pub fn output_level(&self) -> f32 {
        f32::from_bits(self.output_level.load(Ordering::Relaxed))
    }

    /// Lane B470: the player's level of `kind` (`media::LEVEL_COMMANDS` order: 1 Music, 2 Voice, 3 Sound effects;
    /// 0 Master and others are no bus's) to `percent` (0..100) on every bus it scales ([`crate::buses::LEVEL_OF_BUS`]),
    /// from the next frame the device takes, game held or not. False for a kind no bus follows.
    pub fn set_level(&self, kind: usize, percent: u32) -> bool {
        let cut = 100 - percent.min(100);
        let mut any = false;
        for (b, of) in crate::buses::LEVEL_OF_BUS.iter().enumerate() {
            if *of == Some(kind) {
                self.level_cut[b].store(cut, Ordering::Release);
                any = true;
            }
        }
        any
    }

    /// The player's level on each bus (0..1).
    #[must_use]
    pub fn bus_levels(&self) -> [f32; crate::buses::COUNT] {
        #[allow(clippy::cast_precision_loss)] // 0..100
        std::array::from_fn(|b| (100 - self.level_cut[b].load(Ordering::Acquire).min(100)) as f32 / 100.0)
    }

    /// The RMS of each bus in the last fill, after the player's levels and the pauses: what the device got of it
    /// (the state's `audio_bus_level_heard`; `level_out` is the stretch's, before the player's levels).
    #[must_use]
    pub fn bus_output_levels(&self) -> [f32; crate::buses::COUNT] {
        std::array::from_fn(|b| f32::from_bits(self.bus_output_level[b].load(Ordering::Relaxed)))
    }

    /// The player's pause (all buses) on or off: fades out over [`PAUSE_FADE`] frames and holds where it
    /// is (nothing taken, nothing mixed), and on resume fades back in from there.
    pub fn set_paused(&self, on: bool) {
        self.set_paused_buses(if on { crate::buses::ALL_MASK } else { 0 });
    }

    /// Per-bus pause mask (lane B356): bit `b` holds bus `b` in place (faded over [`PAUSE_FADE`] frames) while
    /// unpaused buses continue without dipping.
    pub fn set_paused_buses(&self, mask: u32) {
        let mask = mask & crate::buses::ALL_MASK;
        let mut r = lock(&self.ring);
        if mask != 0 {
            self.needs_rate_resume.store(true, Ordering::Release);
        }
        let prev = self.paused_mask.swap(mask, Ordering::AcqRel);
        if prev == mask {
            return;
        }
        for (b, ring) in r.buses.iter_mut().enumerate() {
            let bit = 1u32 << b;
            let was = (prev & bit) != 0;
            let now = (mask & bit) != 0;
            if was != now {
                ring.set_paused(now);
            }
        }
        let was_whole = prev != 0;
        let now_whole = mask != 0;
        if was_whole != now_whole {
            r.whole.set_paused(now_whole);
        }
    }

    /// Per-bus pause mask currently held.
    #[must_use]
    pub fn paused_buses(&self) -> u32 {
        self.paused_mask.load(Ordering::Acquire) & crate::buses::ALL_MASK
    }

    /// Silence fast-run output and discard its audio rather than playing it on resume.
    pub(crate) fn set_muted(&self, muted: bool) {
        self.reset_stretch();
        let mut ring = lock(&self.ring);
        if self.muted.swap(muted, Ordering::AcqRel) != muted {
            ring.clear();
        }
    }

    /// A player is attached (true) or gone (false). Either way the queue
    /// starts empty (and its mean anew).
    #[cfg(test)]
    pub fn attach(&self, on: bool) {
        let mut r = lock(&self.ring);
        r.last_pull = on.then(Instant::now);
        r.clear();
        r.area = 0.0;
        r.span = 0.0;
        r.since = None;
    }

    /// Whether the output runs: the game started it and a player pulls.
    #[must_use]
    pub fn running(&self) -> bool {
        self.running_at(Instant::now())
    }

    fn running_at(&self, now: Instant) -> bool {
        self.started.load(Ordering::Acquire) && !self.muted.load(Ordering::Acquire) && {
            let r = lock(&self.ring);
            r.active(now) && !r.held(now)
        }
    }

    /// Frames queued and not pulled yet (the unpaused buses' minimum in bus mode, or the whole queue).
    #[must_use]
    pub fn queued(&self) -> usize {
        lock(&self.ring).queued_for(self.paused_buses())
    }

    /// Frames queued per bus (all equal to `whole` when not in bus mode).
    fn bus_queued(&self) -> [usize; crate::buses::COUNT] {
        let r = lock(&self.ring);
        if r.bus_mode {
            std::array::from_fn(|b| r.buses[b].frames())
        } else {
            [r.whole.frames(); crate::buses::COUNT]
        }
    }

    /// Frames queued on the game/movie reference timeline (for [`AudioQueue::heard_frames`]).
    fn ref_queued(&self) -> usize {
        lock(&self.ring).ref_queued()
    }

    /// Frames queued, as the feeder should count them while the stretch runs ([`feed_queued`]).
    #[must_use]
    pub fn feed_queued(&self) -> usize {
        let mask = self.paused_buses();
        let (bus_mode, queued) = {
            let r = lock(&self.ring);
            (r.bus_mode, r.queued_for(mask))
        };
        if mask == crate::buses::ALL_MASK || (!bus_mode && mask != 0) {
            // nothing mixed while all buses (or the whole mix) are held
            return queued.max(audio_target());
        }
        let rate = lock(&self.stretch).last;
        feed_queued(queued, rate, audio_target())
    }

    /// Underruns so far.
    #[must_use]
    pub fn underruns(&self) -> u64 {
        self.underruns.load(Ordering::Relaxed)
    }

    /// Appends one mixed block (interleaved stereo); dropped while the
    /// output does not run. Keeps at most [`AUDIO_MAX_QUEUE`] frames.
    ///
    /// At speeds other than 1× the block goes through the time-stretch first ([`crate::stretch`]): the queue then
    /// drains `rate` times slower than the mixer fills it, so the feeder (which keeps the queue at its target) mixes
    /// `rate` times as much sound per second, at its own pitch. The stretch runs here, on the feeder's thread, outside
    /// the ring's lock; nothing in it allocates.
    pub fn push(&self, block: &[f32]) {
        mix_level::note(block);
        let now = Instant::now();
        let mut st = lock(&self.stretch);
        let st = &mut *st;
        if st.bus_mode {
            // back from the buses (a test's switch): what they hold goes
            st.buses.reset();
            st.bus_mode = false;
        }
        let running = st.stretcher.active();
        let rate = self.decide_rate(st, now, running, |st, rate| st.stretcher.first_push_frames(block.len() / 2, rate));
        let was = st.stretcher.active();
        let work = Instant::now();
        st.stretcher.process(block, rate);
        if st.stretcher.latency_frames() > 0 {
            #[allow(clippy::cast_possible_truncation)] // a block takes far less than 584 years
            let ns = work.elapsed().as_nanos() as u64;
            st.blocks += 1;
            st.busy_ns += ns;
            st.worst_ns = st.worst_ns.max(ns);
            #[allow(clippy::cast_precision_loss)] // small
            let held = st.stretcher.held_frames() as f64 / f64::from(AUDIO_RATE) / rate;
            // about a second's average (30 blocks)
            st.delay += (held - st.delay) / 30.0;
        } else {
            st.delay = 0.0;
        }
        st.frames_in += block.len() as u64 / 2;
        st.frames_out += st.stretcher.out.len() as u64 / 2;
        crate::buses::dump::note_whole(block, &st.stretcher.out);
        let out = &st.stretcher.out;
        if out.len() >= 6 {
            let step = st.join_step(out);
            if was == st.stretcher.active() {
                st.join_step = st.join_step.max(step);
            } else {
                st.switches += 1;
                st.switch_step = st.switch_step.max(step);
            }
            let n = out.len();
            st.tail = [out[n - 4] + out[n - 3], out[n - 2] + out[n - 1]];
        }
        st.marks[st.marks_at] = (st.frames_out, st.frames_in - st.stretcher.held_frames() as u64);
        st.marks_at = (st.marks_at + 1) % MARKS;
        self.push_at(&st.stretcher.out, now);
        if !was && st.stretcher.active() && st.started < UNDERRUN_SLOTS {
            #[allow(clippy::cast_possible_truncation)] // milliseconds since the start
            let at = now.duration_since(epoch()).as_millis() as u64;
            st.starts[st.started] = (at, u64::from(crate::media::updates()), self.queued() as u64);
            st.started += 1;
        }
    }

    /// The rate the next block plays at: the game's speed as the sound follows it ([`crate::stretch::GameRate`]), held
    /// at 1× until the stretch may start ([`stretch_may_start`], `first` the frames a start would put out), and the sync
    /// diagnostics with it.
    fn decide_rate(&self, st: &mut StretchState, now: Instant, running: bool, first: impl Fn(&StretchState, f64) -> usize) -> f64 {
        #[allow(clippy::cast_precision_loss)] // seconds of mix
        let mixed = st.frames_in as f64 / f64::from(AUDIO_RATE);
        let requested = if crate::stretch::enabled() { crate::stretch::requested() } else { 1.0 };
        let mut rate = st.rate.observe(
            requested,
            crate::media::updates(),
            mixed,
            now.duration_since(st.start).as_secs_f64(),
        );
        // until the queue is back at its target the mix plays as it is (a few blocks), and the clocks start with it
        if !stretch_may_start(rate, running, self.queued(), first(st, rate)) {
            rate = st.rate.hold();
        }
        st.last = rate;
        if rate == 1.0 {
            st.engaged = None;
        } else {
            let since = *st.engaged.get_or_insert(now);
            // not while the updates have stopped (a stall before it is detected: the sound plays on for up to
            // `GameRate::STALL`, whatever the stretch does), so the worst gap is the sync's in play
            let waiting = st.rate.since_update(now.duration_since(st.start).as_secs_f64()) > 0.1;
            if now.duration_since(since).as_secs_f64() >= 2.0 && !waiting {
                st.worst_gap = st.worst_gap.max((st.rate.gap() / rate).abs());
            }
        }
        rate
    }

    /// The frames each bus mixes for the next block (B24, [`crate::buses::BusMix::plan_paused`]), or `None` to have
    /// the mix summed ([`AudioQueue::push`]: the buses switched off).
    #[must_use]
    pub fn plan(&self) -> Option<[usize; crate::buses::COUNT]> {
        if !crate::buses::enabled() {
            return None;
        }
        let now = Instant::now();
        let mask = self.paused_buses();
        let ring_queued = self.bus_queued();
        let mut st = lock(&self.stretch);
        let st = &mut *st;
        let rate = if mask != 0 {
            // While any bus is paused (e.g. Esc menu holds voice/effects/movie while music plays), freeze the stretch
            // rate at the pre-pause value so "Music speed: Game speed" keeps its tempo instead of stalling back to 1×.
            self.needs_rate_resume.store(true, Ordering::Release);
            st.last
        } else {
            if self.needs_rate_resume.swap(false, Ordering::AcqRel) {
                st.rate.resume(crate::media::updates(), now.duration_since(st.start).as_secs_f64());
            }
            let running = st.buses.engaged();
            self.decide_rate(st, now, running, |st, rate| st.buses.first_push_frames(rate))
        };
        Some(st.buses.plan_paused(rate, mask, &ring_queued))
    }

    /// Appends one block mixed one bus at a time, as [`AudioQueue::plan`] asked: the music and ambience in real time,
    /// the other buses each through its own stretch at the game's speed, kept per-bus in the output ring for clickless
    /// per-bus pausing ([`crate::buses`]). On the feeder's thread; nothing in it allocates.
    pub fn push_buses(&self, buses: &[Vec<f32>; crate::buses::COUNT]) {
        let now = Instant::now();
        let mut st = lock(&self.stretch);
        let st = &mut *st;
        if !st.bus_mode {
            // from the summed mix (the start, or a test's switch): what its stretch holds goes
            st.stretcher.reset();
            st.bus_mode = true;
        }
        let rate = st.buses.rate();
        let was = st.buses.engaged();
        let work = Instant::now();
        st.buses.push(buses);
        if st.buses.engaged() {
            #[allow(clippy::cast_possible_truncation)] // a block takes far less than 584 years
            let ns = work.elapsed().as_nanos() as u64;
            st.blocks += 1;
            st.busy_ns += ns;
            st.worst_ns = st.worst_ns.max(ns);
            #[allow(clippy::cast_precision_loss)] // small
            let held = st.buses.lag_frames() as f64 / f64::from(AUDIO_RATE) / rate;
            st.delay += (held - st.delay) / 30.0;
        } else {
            st.delay = 0.0;
        }
        mix_level::note(&st.buses.out);
        // The game/movie timeline tracks the MOVIE bus (matching `AudioRing::ref_queued`), so pausing MOVIE alone or
        // pausing all non-music buses freezes `heard_frames()` without drifting on other unpaused buses.
        let ref_in = buses[crate::buses::MOVIE].len() as u64 / 2;
        let ref_out = st.buses.bus_out[crate::buses::MOVIE].len() as u64 / 2;
        if ref_in > 0 || ref_out > 0 {
            st.frames_in += ref_in;
            st.frames_out += ref_out;
            st.marks[st.marks_at] = (st.frames_out, st.frames_in.saturating_sub(st.buses.lag_frames() as u64));
            st.marks_at = (st.marks_at + 1) % MARKS;
        }
        let out = &st.buses.out;
        if out.len() >= 6 {
            let step = st.join_step(out);
            if was == st.buses.engaged() {
                st.join_step = st.join_step.max(step);
            } else {
                st.switches += 1;
                st.switch_step = st.switch_step.max(step);
            }
            let n = out.len();
            st.tail = [out[n - 4] + out[n - 3], out[n - 2] + out[n - 1]];
        }
        self.push_buses_at(&st.buses.bus_out, now);
        if !was && st.buses.engaged() && st.started < UNDERRUN_SLOTS {
            #[allow(clippy::cast_possible_truncation)] // milliseconds since the start
            let at = now.duration_since(epoch()).as_millis() as u64;
            st.starts[st.started] = (at, u64::from(crate::media::updates()), self.queued() as u64);
            st.started += 1;
        }
    }

    fn push_at(&self, block: &[f32], now: Instant) {
        let mut r = lock(&self.ring);
        if !r.active(now)
            || r.held(now)
            || !self.started.load(Ordering::Acquire)
            || self.muted.load(Ordering::Acquire)
        {
            return;
        }
        if r.bus_mode {
            for b in &mut r.buses {
                b.samples.clear();
            }
            r.bus_mode = false;
        }
        let q = r.whole.frames();
        r.tick(now, q);
        r.pushed = Some(now);
        let dropped = r.whole.push_clamped(block);
        if dropped > 0 {
            self.dropped.fetch_add(dropped, Ordering::Relaxed);
        }
    }

    fn push_buses_at(&self, bus_out: &[Vec<f32>; crate::buses::COUNT], now: Instant) {
        let mut r = lock(&self.ring);
        if !r.active(now)
            || r.held(now)
            || !self.started.load(Ordering::Acquire)
            || self.muted.load(Ordering::Acquire)
        {
            return;
        }
        if !r.bus_mode {
            r.whole.samples.clear();
            r.bus_mode = true;
        }
        let q = r.queued_for(self.paused_buses());
        r.tick(now, q);
        r.pushed = Some(now);
        let mut dropped = 0u64;
        for (ring, block) in r.buses.iter_mut().zip(bus_out.iter()) {
            if !block.is_empty() {
                dropped = dropped.max(ring.push_clamped(block));
            }
        }
        if dropped > 0 {
            self.dropped.fetch_add(dropped, Ordering::Relaxed);
        }
    }

    /// Fills `out` (interleaved stereo, whole frames) for the device, as
    /// Unity's audio thread asks: the queued frames, oldest first, and
    /// silence for the rest; returns the frames of sound. Silence until
    /// the prefill frames are queued; an underrun when the device
    /// asked for more than there was while playing (then silence again
    /// until the prefill).
    pub fn fill(&self, out: &mut [f32]) -> usize {
        self.fill_at(out, Instant::now())
    }

    fn record_underrun(&self, r: &mut AudioRing, now: Instant, queued: usize, frames: usize) {
        // the slot first, then the count that shows it (released, read acquired): a reader never sees a slot unset
        let n = self.underruns.load(Ordering::Relaxed);
        if let Some(slot) = usize::try_from(n).ok().filter(|&n| n < UNDERRUN_SLOTS) {
            #[allow(clippy::cast_possible_truncation)] // milliseconds since the start
            self.underrun_at[slot].store(now.duration_since(epoch()).as_millis() as u64, Ordering::Relaxed);
            self.underrun_update[slot].store(u64::from(crate::media::updates()), Ordering::Relaxed);
            self.underrun_had[slot].store(queued as u64, Ordering::Relaxed);
            self.underrun_asked[slot].store(frames as u64, Ordering::Relaxed);
            #[allow(clippy::cast_possible_truncation)] // microseconds since a push: small
            let since = r.pushed.map_or(NO_PUSH, |t| now.saturating_duration_since(t).as_micros() as u64);
            self.underrun_since_push_us[slot].store(since, Ordering::Relaxed);
        }
        // one writer (the audio thread, under the ring's lock): no other increment between the load and this
        self.underruns.store(n + 1, Ordering::Release);
        r.playing = false;
    }

    fn fill_at(&self, out: &mut [f32], now: Instant) -> usize {
        let frames = out.len() / 2;
        let mut r = match self.ring.try_lock() {
            Ok(r) => r,
            Err(std::sync::TryLockError::Poisoned(e)) => e.into_inner(),
            Err(std::sync::TryLockError::WouldBlock) => {
                out.fill(0.0);
                return 0;
            }
        };
        if !r.active(now) {
            // Drop stale samples without reserving or reallocating in the callback.
            r.clear_samples_no_alloc();
            r.since = None;
        }
        r.last_pull = Some(now);
        if !self.started.load(Ordering::Acquire) || self.muted.load(Ordering::Acquire) || r.held(now) {
            out.fill(0.0);
            self.output_level.store(0, Ordering::Relaxed);
            for lvl in &self.bus_output_level {
                lvl.store(0, Ordering::Relaxed);
            }
            return 0;
        }
        let mask = self.paused_buses();
        if !r.bus_mode {
            if mask != 0 {
                // the player's pause (whole-mix mode): the fade out, then silence; nothing else taken
                let fade = r.whole.fade_out;
                let n = fade.min(frames).min(r.whole.frames());
                #[allow(clippy::cast_precision_loss)] // small
                for (i, (d, s)) in out.iter_mut().zip(r.whole.samples.drain(..2 * n)).enumerate() {
                    *d = s * (fade - i / 2) as f32 / PAUSE_FADE as f32;
                }
                r.whole.fade_out = fade - n;
                // the queue's time average skips the hold (the queue stands still, nothing played)
                r.since = Some(now);
                drop(r);
                out[2 * n..].fill(0.0);
                self.pulled.fetch_add(n as u64, Ordering::Relaxed);
                self.output_level.store(0, Ordering::Relaxed);
                return n;
            }
            let queued = r.whole.frames();
            r.tick(now, queued);
            if !r.playing && queued >= audio_target() {
                r.playing = true;
            }
            let n = if r.playing { queued.min(frames) } else { 0 };
            if r.playing && n < frames {
                self.record_underrun(&mut r, now, queued, frames);
            }
            let fade = r.whole.fade_in;
            #[allow(clippy::cast_precision_loss)] // small
            for (i, (d, s)) in out.iter_mut().zip(r.whole.samples.drain(..2 * n)).enumerate() {
                let k = i / 2;
                *d = if k < fade { s * (PAUSE_FADE - fade + k + 1) as f32 / PAUSE_FADE as f32 } else { s };
            }
            r.whole.fade_in = fade.saturating_sub(n);
            drop(r);
            out[2 * n..].fill(0.0);
            self.pulled.fetch_add(n as u64, Ordering::Relaxed);
            let sum: f32 = out[..2 * n].iter().map(|x| x * x).sum();
            #[allow(clippy::cast_precision_loss)] // a level
            let rms = if out.is_empty() { 0.0 } else { (sum / out.len() as f32).sqrt() };
            self.output_level.store(rms.to_bits(), Ordering::Relaxed);
            return n;
        }
        // Per-bus mode (lane B356): each bus fades and holds independently.
        if mask == crate::buses::ALL_MASK {
            out.fill(0.0);
            let mut max_n = 0usize;
            let targets = self.bus_levels();
            for (ring, target) in r.buses.iter_mut().zip(targets) {
                let fade = ring.fade_out;
                let m = fade.min(frames).min(ring.frames());
                let mut g = ring.gain.unwrap_or(target);
                #[allow(clippy::cast_precision_loss)] // small
                for (i, (d, s)) in out.iter_mut().zip(ring.samples.drain(..2 * m)).enumerate() {
                    if i % 2 == 0 {
                        g = gain_toward(g, target);
                    }
                    *d += g * s * (fade - i / 2) as f32 / PAUSE_FADE as f32;
                }
                ring.gain = Some(g);
                ring.fade_out = fade - m;
                max_n = max_n.max(m);
            }
            r.since = Some(now);
            drop(r);
            self.pulled.fetch_add(max_n as u64, Ordering::Relaxed);
            self.output_level.store(0, Ordering::Relaxed);
            for lvl in &self.bus_output_level {
                lvl.store(0, Ordering::Relaxed);
            }
            return max_n;
        }
        let queued = r.queued_for(mask);
        r.tick(now, queued);
        if !r.playing && queued >= audio_target() {
            r.playing = true;
        }
        let n = if r.playing { queued.min(frames) } else { 0 };
        if r.playing && n < frames {
            self.record_underrun(&mut r, now, queued, frames);
        }
        out.fill(0.0);
        let mut bus_rms = [0.0f32; crate::buses::COUNT];
        // lane B470: the player's level on each bus, here in FFXU's own mix (it goes on while the game is held)
        let targets = self.bus_levels();
        for (b, (ring, rms_slot)) in r.buses.iter_mut().zip(&mut bus_rms).enumerate() {
            let target = targets[b];
            let mut g = ring.gain.unwrap_or(target);
            if (mask & (1u32 << b)) != 0 {
                let fade = ring.fade_out;
                let m = fade.min(frames).min(ring.frames());
                let mut sum_sq = 0.0f32;
                #[allow(clippy::cast_precision_loss)] // small
                for (i, (d, s)) in out.iter_mut().zip(ring.samples.drain(..2 * m)).enumerate() {
                    if i % 2 == 0 {
                        g = gain_toward(g, target);
                    }
                    let v = g * s * (fade - i / 2) as f32 / PAUSE_FADE as f32;
                    *d += v;
                    sum_sq += v * v;
                }
                ring.fade_out = fade - m;
                #[allow(clippy::cast_precision_loss)]
                if m > 0 && !out.is_empty() {
                    *rms_slot = (sum_sq / out.len() as f32).sqrt();
                }
            } else {
                let fade = ring.fade_in;
                let mut sum_sq = 0.0f32;
                #[allow(clippy::cast_precision_loss)] // small
                for (i, (d, s)) in out.iter_mut().zip(ring.samples.drain(..2 * n)).enumerate() {
                    let k = i / 2;
                    if i % 2 == 0 {
                        g = gain_toward(g, target);
                    }
                    let v = g * if k < fade { s * (PAUSE_FADE - fade + k + 1) as f32 / PAUSE_FADE as f32 } else { s };
                    *d += v;
                    sum_sq += v * v;
                }
                ring.fade_in = fade.saturating_sub(n);
                #[allow(clippy::cast_precision_loss)]
                if n > 0 && !out.is_empty() {
                    *rms_slot = (sum_sq / out.len() as f32).sqrt();
                }
            }
            ring.gain = Some(g);
        }
        drop(r);
        self.pulled.fetch_add(n as u64, Ordering::Relaxed);
        let sum: f32 = out.iter().map(|x| x * x).sum();
        #[allow(clippy::cast_precision_loss)] // a level
        let rms = if out.is_empty() { 0.0 } else { (sum / out.len() as f32).sqrt() };
        self.output_level.store(rms.to_bits(), Ordering::Relaxed);
        for (lvl, r_val) in self.bus_output_level.iter().zip(bus_rms) {
            lvl.store(r_val.to_bits(), Ordering::Relaxed);
        }
        n
    }

    /// The counters now.
    #[must_use]
    pub fn stats(&self) -> AudioStats {
        AudioStats {
            running: self.running(),
            queued: self.queued(),
            underruns: self.underruns(),
            dropped: self.dropped.load(Ordering::Relaxed),
            pulled: self.pulled.load(Ordering::Relaxed),
            mean_queued: lock(&self.ring).mean(),
        }
    }
}

/// What Unity's side and the game's side share.
#[derive(Debug)]
pub struct Bridge {
    /// Messages "sent" to the game's window: (window, message, wParam,
    /// lParam), drained by `take_sent`.
    sent: Mutex<VecDeque<[u32; 4]>>,
    /// Messages the game posted to itself.
    posted: Mutex<VecDeque<Message>>,
    /// The window's client size.
    size: Mutex<(i32, i32)>,
    /// The screen's size.
    screen: Mutex<(i32, i32)>,
    /// The window's top left corner on the screen.
    origin: Mutex<(i32, i32)>,
    /// Whether the window has the focus (the input devices read only then).
    focused: AtomicBool,
    /// The cursor in client coordinates (`None`: far outside, so no menu
    /// sees a hover; the headless platform's position).
    cursor: Mutex<Option<(i32, i32)>>,
    /// `ShowCursor`'s display count.
    cursor_count: AtomicI32,
    /// The clip rectangle.
    clip: Mutex<Option<Rect>>,
    /// `DirectInput`'s 256 scan-code bytes (0x80: down), with 1-poll press/release latch.
    keys: Mutex<KeyLatch>,
    mouse: Mutex<Mouse>,
    pads: Mutex<[PadSlot; PADS]>,
    /// The game's devices by the layer's handle.
    devices: Mutex<HashMap<u32, Device>>,
    /// `SetWindowLongA` values by index.
    longs: Mutex<HashMap<i32, i32>>,
    /// The window was made (`create_window`).
    window_made: AtomicBool,
    /// The program's message boxes (title, text), newest last.
    boxes: Mutex<Vec<(String, String)>>,
    /// The game's mix for Unity's player.
    pub audio: AudioQueue,
}

impl Default for Bridge {
    fn default() -> Self {
        Self {
            sent: Mutex::default(),
            posted: Mutex::default(),
            size: Mutex::new((1920, 1080)),
            screen: Mutex::new((1920, 1080)),
            origin: Mutex::new((0, 0)),
            focused: AtomicBool::new(true),
            cursor: Mutex::new(None),
            cursor_count: AtomicI32::new(0),
            clip: Mutex::new(None),
            keys: Mutex::default(),
            mouse: Mutex::default(),
            pads: Mutex::default(),
            devices: Mutex::default(),
            longs: Mutex::default(),
            window_made: AtomicBool::new(false),
            boxes: Mutex::default(),
            audio: AudioQueue::default(),
        }
    }
}

fn lock<T>(m: &Mutex<T>) -> std::sync::MutexGuard<'_, T> {
    m.lock().unwrap_or_else(std::sync::PoisonError::into_inner)
}

#[allow(clippy::cast_sign_loss)] // a Win32 word's bits
fn word(v: i32) -> u32 {
    v as u32
}

impl Bridge {
    // ---- Unity's side ------------------------------------------------------

    /// Sends a message to the game's window (drained at its next message
    /// pump).
    pub fn send(&self, message: u32, wparam: u32, lparam: u32) {
        lock(&self.sent).push_back([WINDOW, message, wparam, lparam]);
    }

    /// The window's client area is `w` x `h` (sends `WM_SIZE` once the
    /// window exists).
    pub fn resize(&self, w: i32, h: i32) {
        let (w, h) = (w.max(1), h.max(1));
        let changed = {
            let mut s = lock(&self.size);
            let changed = *s != (w, h);
            *s = (w, h);
            changed
        };
        if changed && self.window_made.load(Ordering::Acquire) {
            self.send(WM_SIZE, 0, (word(h) & 0xffff) << 16 | (word(w) & 0xffff));
        }
    }

    /// The screen's size and the window's position on it.
    pub fn set_screen(&self, screen: (i32, i32), origin: (i32, i32)) {
        *lock(&self.screen) = screen;
        *lock(&self.origin) = origin;
    }

    /// The window got or lost the focus (sends `WM_ACTIVATE`).
    pub fn set_focus(&self, focused: bool) {
        let was = self.focused.swap(focused, Ordering::AcqRel);
        if was != focused {
            if !focused {
                lock(&self.keys).clear();
                *lock(&self.mouse) = Mouse::default();
                for slot in lock(&self.pads).iter_mut() {
                    slot.clear_latches();
                }
            }
            if self.window_made.load(Ordering::Acquire) {
                self.send(WM_ACTIVATE, u32::from(focused), 0);
            }
        }
    }

    /// Whether the window has the focus.
    #[must_use]
    pub fn focused(&self) -> bool {
        self.focused.load(Ordering::Acquire)
    }

    /// Asks the game to end (`WM_CLOSE` at its next message pump).
    pub fn close(&self) {
        self.send(WM_CLOSE, 0, 0);
    }

    /// A key went down or up (a `DirectInput` scan code).
    pub fn key(&self, scan: u8, down: bool) {
        lock(&self.keys).set(scan, down);
    }

    /// The keys down now (scan codes).
    #[must_use]
    pub fn keys_down(&self) -> Vec<u8> {
        let keys = lock(&self.keys);
        (0..=255u8)
            .filter(|&k| keys.live[usize::from(k)] & 0x80 != 0)
            .collect()
    }

    /// The mouse moved by (`dx`, `dy`) to (`x`, `y`) in the window.
    pub fn mouse_motion(&self, dx: i32, dy: i32, x: i32, y: i32) {
        let mut m = lock(&self.mouse);
        m.dx += dx;
        m.dy += dy;
        *lock(&self.cursor) = Some((x, y));
    }

    /// A mouse button (0 left, 1 right, 2 middle, 3.. extra).
    pub fn mouse_button(&self, i: usize, down: bool) {
        if let Some(b) = lock(&self.mouse).buttons.get_mut(i) {
            *b = down;
        }
    }

    /// The wheel turned (120 a notch, positive away from the player).
    pub fn mouse_wheel(&self, dz: i32) {
        lock(&self.mouse).dz += dz;
    }

    /// The cursor left the window.
    pub fn mouse_left(&self) {
        *lock(&self.cursor) = None;
    }

    /// Pad `i`'s state now (`None`: not connected).
    #[cfg(test)]
    pub fn set_pad(&self, i: usize, pad: Option<Pad>) {
        if let Some(slot) = lock(&self.pads).get_mut(i)
            && slot.pad != pad
        {
            let next_pkt = slot.packet.wrapping_add(1);
            slot.update(next_pkt, pad);
        }
    }

    pub(crate) fn put_pad(&self, i: usize, packet: u32, pad: Option<Pad>) {
        let mut arrived = false;
        if let Some(slot) = lock(&self.pads).get_mut(i) {
            arrived = slot.pad.is_none() && pad.is_some();
            slot.update(packet, pad);
        }
        if arrived {
            self.send(WM_DEVICECHANGE, DBT_DEVICEARRIVAL, 0);
        }
    }

    /// The low- and high-frequency XInput motor speeds, or no connected pad.
    pub(crate) fn pad_vibration(&self, index: usize) -> Option<[u16; 2]> {
        let pads = lock(&self.pads);
        let slot = pads.get(index)?;
        slot.pad.map(|_| slot.vibration)
    }

    /// The program's message boxes so far.
    #[must_use]
    pub fn message_boxes(&self) -> Vec<(String, String)> {
        lock(&self.boxes).clone()
    }

    // ---- the game's side -----------------------------------------------------

    fn device(&self, handle: u32) -> Option<Device> {
        lock(&self.devices).get(&handle).copied()
    }

    fn connected_pads(&self) -> Vec<usize> {
        lock(&self.pads)
            .iter()
            .enumerate()
            .filter(|(_, s)| s.pad.is_some())
            .map(|(i, _)| i)
            .collect()
    }

    fn screen_rect(&self) -> Rect {
        let (w, h) = *lock(&self.screen);
        Rect {
            left: 0,
            top: 0,
            right: w,
            bottom: h,
        }
    }
}

/// Writes `s` as a NUL-terminated ANSI string into `b` at `at` (at most
/// `max` bytes with the NUL).
fn put_str(b: &mut [u8], at: usize, max: usize, s: &str) {
    let bytes = s.as_bytes();
    let n = bytes.len().min(max - 1);
    if b.len() > at + n {
        b[at..at + n].copy_from_slice(&bytes[..n]);
        b[at + n] = 0;
    }
}

/// A GUID as the game's 16 bytes (`Data1`..`Data3` little-endian, `Data4`
/// as is): `ffx_host::com::read_guid`'s inverse.
fn guid_bytes(g: u128) -> [u8; 16] {
    #[allow(clippy::cast_possible_truncation)] // the fields' bits
    let (d1, d2, d3, d4) = (
        (g >> 96) as u32,
        (g >> 80) as u16,
        (g >> 64) as u16,
        g as u64,
    );
    let mut b = [0u8; 16];
    b[0..4].copy_from_slice(&d1.to_le_bytes());
    b[4..6].copy_from_slice(&d2.to_le_bytes());
    b[6..8].copy_from_slice(&d3.to_le_bytes());
    b[8..16].copy_from_slice(&d4.to_be_bytes());
    b
}

/// Pad `i`'s instance GUID.
fn pad_instance(i: usize) -> u128 {
    PAD_INSTANCE | ((i as u128) << 96)
}

/// The product GUID `DirectInput` gives a HID device: `Data1` vendor | product
/// << 16, then `0000-0000-0000-504944564944` ("PIDVID").
fn pad_product() -> u128 {
    (u128::from(PAD_VENDOR | PAD_PRODUCT << 16) << 96) | 0x5049_4456_4944
}

/// `DI8DEVTYPE_GAMEPAD` with `DI8DEVTYPEGAMEPAD_STANDARD`, a HID device.
const DEVTYPE_GAMEPAD: u32 = 0x0001_0215;
/// `DI8DEVTYPE_KEYBOARD` (PC enhanced).
const DEVTYPE_KEYBOARD: u32 = 0x0000_0413;
/// `DI8DEVTYPE_MOUSE` (unknown subtype).
const DEVTYPE_MOUSE: u32 = 0x0000_0112;

/// A device's `DIDEVICEINSTANCEA` (0x244 bytes).
fn instance(guid: u128, product: u128, devtype: u32, name: &str) -> Vec<u8> {
    let mut b = vec![0u8; ffx_host::input::DEVICE_INSTANCE];
    b[0..4].copy_from_slice(&0x244u32.to_le_bytes());
    b[4..0x14].copy_from_slice(&guid_bytes(guid));
    b[0x14..0x24].copy_from_slice(&guid_bytes(product));
    b[0x24..0x28].copy_from_slice(&devtype.to_le_bytes());
    put_str(&mut b, 0x28, 260, name);
    put_str(&mut b, 0x12c, 260, name);
    if devtype == DEVTYPE_GAMEPAD {
        // HID usage page 1 (generic desktop), usage 5 (game pad)
        b[0x240..0x242].copy_from_slice(&1u16.to_le_bytes());
        b[0x242..0x244].copy_from_slice(&5u16.to_le_bytes());
    }
    b
}

/// ffx-rust's platform, answered from Unity through a [`Bridge`].
#[derive(Debug, Clone)]
pub struct UnityPlatform {
    bridge: Arc<Bridge>,
    documents: Option<std::path::PathBuf>,
}

impl UnityPlatform {
    /// A platform over `bridge`.
    #[must_use]
    pub fn new(bridge: Arc<Bridge>) -> Self {
        Self {
            bridge,
            documents: None,
        }
    }

    pub(crate) fn with_documents(mut self, documents: std::path::PathBuf) -> Self {
        self.documents = Some(documents);
        self
    }

    fn b(&self) -> &Bridge {
        &self.bridge
    }
}

impl Platform for UnityPlatform {
    fn name(&self) -> &'static str {
        "unity"
    }

    // ---- the window ---------------------------------------------------------

    fn windowed(&self) -> bool {
        true
    }

    fn set_icon_source(&self, _: &std::path::Path) {}

    fn register_class(&self, _: u32, _: &[u8]) -> u16 {
        0xc0de
    }

    fn create_window(&self, _: &WindowRequest<'_>) -> u32 {
        let b = self.b();
        b.window_made.store(true, Ordering::Release);
        // what Windows sends a new window: its size and the activation
        let (w, h) = *lock(&b.size);
        b.send(WM_SIZE, 0, (word(h) & 0xffff) << 16 | (word(w) & 0xffff));
        if b.focused() {
            b.send(WM_ACTIVATE, 1, 0);
        }
        WINDOW
    }

    fn show_window(&self, _: u32, _: i32) -> i32 {
        0
    }

    fn set_window_pos(&self, _: u32, _: u32, _: i32, _: i32, _: i32, _: i32, _: u32) -> i32 {
        1
    }

    fn client_rect(&self, _: u32) -> (i32, Rect) {
        let (w, h) = *lock(&self.b().size);
        (
            1,
            Rect {
                left: 0,
                top: 0,
                right: w,
                bottom: h,
            },
        )
    }

    fn window_rect(&self, _: u32) -> (i32, Rect) {
        let (w, h) = *lock(&self.b().size);
        let (x, y) = *lock(&self.b().origin);
        (
            1,
            Rect {
                left: x,
                top: y,
                right: x + w,
                bottom: y + h,
            },
        )
    }

    fn adjust_window_rect(&self, _: &mut Rect, _: u32, _: i32) -> i32 {
        // Unity's window has its own frame: the client area is the window
        1
    }

    fn client_to_screen(&self, _: u32, point: &mut Point) -> i32 {
        let (x, y) = *lock(&self.b().origin);
        point.x += x;
        point.y += y;
        1
    }

    fn take_sent(&self) -> Option<[u32; 4]> {
        lock(&self.b().sent).pop_front()
    }

    fn peek_message(&self, window: u32, min: u32, max: u32, remove: u32) -> Option<Message> {
        let mut q = lock(&self.b().posted);
        let any_range = min == 0 && max == 0;
        let at = q.iter().position(|m| {
            (window == 0 || m.window == window || m.message == WM_QUIT)
                && (any_range || (min..=max).contains(&m.message))
        })?;
        if remove & 1 != 0 {
            q.remove(at)
        } else {
            q.get(at).copied()
        }
    }

    fn translate_message(&self, _: &Message) -> i32 {
        0
    }

    fn dispatch_message(&self, _: &Message) -> u32 {
        0
    }

    fn def_window_proc(&self, _: u32, _: u32, _: u32, _: u32) -> u32 {
        0
    }

    fn set_window_long(&self, _: u32, index: i32, value: i32) -> i32 {
        lock(&self.b().longs).insert(index, value).unwrap_or(0)
    }

    fn window_long(&self, _: u32, index: i32) -> i32 {
        lock(&self.b().longs).get(&index).copied().unwrap_or(0)
    }

    fn set_window_text(&self, _: u32, _: &[u8]) -> i32 {
        1
    }

    fn update_window(&self, _: u32) -> i32 {
        1
    }

    fn destroy_window(&self, _: u32) -> i32 {
        1
    }

    fn set_parent(&self, _: u32, _: u32) -> u32 {
        0
    }

    fn post_message(&self, window: u32, message: u32, wparam: u32, lparam: u32) -> i32 {
        lock(&self.b().posted).push_back(Message {
            window,
            message,
            wparam,
            lparam,
            time: 0,
            point: Point::default(),
        });
        1
    }

    fn post_quit_message(&self, code: i32) {
        lock(&self.b().posted).push_back(Message {
            window: 0,
            message: WM_QUIT,
            wparam: word(code),
            ..Message::default()
        });
    }

    fn system_metric(&self, index: i32) -> i32 {
        let (w, h) = *lock(&self.b().screen);
        match index {
            0 | 16 | 78 => w, // SM_CXSCREEN, SM_CXFULLSCREEN, SM_CXVIRTUALSCREEN
            1 | 17 | 79 => h,
            80 => 1, // SM_CMONITORS
            _ => 0,
        }
    }

    fn cursor_pos(&self) -> Point {
        match *lock(&self.b().cursor) {
            Some((x, y)) => {
                let (ox, oy) = *lock(&self.b().origin);
                Point {
                    x: ox + x,
                    y: oy + y,
                }
            }
            // far outside the window, as the headless platform answers
            None => Point {
                x: -32108,
                y: -32131,
            },
        }
    }

    fn set_cursor_pos(&self, _: i32, _: i32) -> i32 {
        1
    }

    fn clip_cursor(&self, rect: Option<Rect>) -> i32 {
        *lock(&self.b().clip) = rect;
        1
    }

    fn clip_rect(&self) -> Rect {
        lock(&self.b().clip).unwrap_or_else(|| self.b().screen_rect())
    }

    fn show_cursor(&self, show: i32) -> i32 {
        let d = if show != 0 { 1 } else { -1 };
        self.b().cursor_count.fetch_add(d, Ordering::AcqRel) + d
    }

    fn timer_period(&self, _: bool, _: u32) -> u32 {
        0
    }

    // ---- graphics -----------------------------------------------------------

    fn graphics(&self) -> Box<dyn ffx_host::gfx::Backend> {
        Box::new(ffx_host::gfx::Null::default())
    }

    // ---- input --------------------------------------------------------------

    fn input_devices(&self) -> bool {
        true
    }

    fn input_open(&self, handle: u32, guid: u128) -> Result<String, i32> {
        let b = self.b();
        let (dev, name) = match guid {
            SYS_KEYBOARD => (Device::Keyboard, "Unity keyboard".to_string()),
            SYS_MOUSE => (Device::Mouse, "Unity mouse".to_string()),
            g => {
                let i = b
                    .connected_pads()
                    .into_iter()
                    .find(|&i| pad_instance(i) == g)
                    .ok_or(DIERR_DEVICENOTREG)?;
                (Device::Pad(i), format!("Unity joypad {i}"))
            }
        };
        lock(&b.devices).insert(handle, dev);
        Ok(name)
    }

    fn input_has(&self, handle: u32) -> bool {
        self.b().device(handle).is_some()
    }

    fn input_release(&self, handle: u32) {
        lock(&self.b().devices).remove(&handle);
    }

    fn input_status(&self, guid: u128) -> Option<i32> {
        let attached = guid == SYS_KEYBOARD
            || guid == SYS_MOUSE
            || self
                .b()
                .connected_pads()
                .into_iter()
                .any(|i| pad_instance(i) == guid);
        Some(if attached { DI_OK } else { DIERR_DEVICENOTREG })
    }

    fn input_controllers(&self, _: u32) -> Vec<Vec<u8>> {
        self.b()
            .connected_pads()
            .into_iter()
            .map(|i| {
                instance(
                    pad_instance(i),
                    pad_product(),
                    DEVTYPE_GAMEPAD,
                    &format!("Controller (Unity joypad {i})"),
                )
            })
            .collect()
    }

    fn input_objects(&self, handle: u32, _: u32) -> Option<Vec<Vec<u8>>> {
        self.b().device(handle).map(|_| Vec::new())
    }

    fn input_set_format(&self, handle: u32, _: &ffx_host::input::Format) -> Option<i32> {
        self.b().device(handle).map(|_| DI_OK)
    }

    fn input_set_cooperative_level(&self, handle: u32, _: u32, _: u32) -> Option<i32> {
        self.b().device(handle).map(|_| DI_OK)
    }

    fn input_property(&self, handle: u32, _: &Property, _: &mut [u8], set: bool) -> Option<i32> {
        self.b()
            .device(handle)
            .map(|_| if set { DI_OK } else { DIERR_UNSUPPORTED })
    }

    fn input_call(&self, handle: u32, call: DeviceCall) -> Option<i32> {
        let dev = self.b().device(handle)?;
        let pad = matches!(dev, Device::Pad(_));
        Some(match call {
            DeviceCall::Acquire if !pad && !self.b().focused() => DIERR_OTHERAPPHASPRIO,
            DeviceCall::Acquire | DeviceCall::Unacquire => DI_OK,
            DeviceCall::Poll => DI_NOEFFECT,
        })
    }

    fn input_state(&self, handle: u32, size: usize) -> Option<Result<Vec<u8>, i32>> {
        let b = self.b();
        let dev = b.device(handle)?;
        if !matches!(dev, Device::Pad(_)) && !b.focused() {
            return Some(Err(DIERR_INPUTLOST));
        }
        Some(match dev {
            Device::Keyboard => {
                let mut s = lock(&b.keys).poll().to_vec();
                // lane B283: a key FFXU holds for the game (auto Tech Copy's Confirm), as a player's press arrives
                if let Some(k) = crate::blitz_techcopy::held_key() {
                    s[usize::from(k)] |= 0x80;
                }
                // lane B344: the cutscene skip's Confirm, one update down and one up
                if let Some(k) = crate::cutscene_skip::held_key() {
                    s[usize::from(k)] |= 0x80;
                }
                s.resize(size, 0);
                Ok(s)
            }
            Device::Mouse => {
                // DIMOUSESTATE(2): lX, lY, lZ, then the buttons
                let mut m = lock(&b.mouse);
                let mut s = Vec::with_capacity(20);
                for v in [m.dx, m.dy, m.dz] {
                    s.extend_from_slice(&v.to_le_bytes());
                }
                s.extend(m.buttons.iter().map(|&d| if d { 0x80 } else { 0 }));
                m.dx = 0;
                m.dy = 0;
                m.dz = 0;
                s.resize(size, 0);
                Ok(s)
            }
            // XInput pads are read through XInput; their DirectInput
            // state stays neutral
            Device::Pad(_) => Ok(vec![0; size]),
        })
    }

    fn input_data(&self, handle: u32, _: u32, _: u32) -> Option<Result<(Vec<[u32; 5]>, i32), i32>> {
        let b = self.b();
        let dev = b.device(handle)?;
        if !matches!(dev, Device::Pad(_)) && !b.focused() {
            return Some(Err(DIERR_NOTACQUIRED));
        }
        Some(Ok((Vec::new(), DI_OK)))
    }

    fn input_info(&self, handle: u32, what: DeviceInfo, data: &mut [u8]) -> Option<i32> {
        let dev = self.b().device(handle)?;
        let (guid, product, devtype, name, axes, buttons) = match dev {
            Device::Keyboard => (
                SYS_KEYBOARD,
                SYS_KEYBOARD,
                DEVTYPE_KEYBOARD,
                "Keyboard",
                0,
                128,
            ),
            Device::Mouse => (SYS_MOUSE, SYS_MOUSE, DEVTYPE_MOUSE, "Mouse", 3, 8),
            Device::Pad(i) => (
                pad_instance(i),
                pad_product(),
                DEVTYPE_GAMEPAD,
                "Controller",
                6,
                14,
            ),
        };
        match what {
            DeviceInfo::Capabilities => {
                // DIDEVCAPS: size, flags (DIDC_ATTACHED), type, axes,
                // buttons, POVs
                let words = [
                    0x2cu32,
                    1,
                    devtype,
                    axes,
                    buttons,
                    u32::from(dev != Device::Keyboard && dev != Device::Mouse),
                ];
                for (i, w) in words.iter().enumerate().skip(1) {
                    if data.len() >= 4 * i + 4 {
                        data[4 * i..4 * i + 4].copy_from_slice(&w.to_le_bytes());
                    }
                }
            }
            DeviceInfo::Instance => {
                let inst = instance(guid, product, devtype, name);
                let n = data.len().min(inst.len());
                // keep the game's dwSize
                if n > 4 {
                    data[4..n].copy_from_slice(&inst[4..n]);
                }
            }
        }
        Some(DI_OK)
    }

    fn xinput_state(&self, user: u32) -> Result<[u8; 16], u32> {
        let mut pads = lock(&self.b().pads);
        let slot = pads
            .get_mut(user as usize)
            .ok_or(ffx_host::input::NOT_CONNECTED)?;
        slot.poll().ok_or(ffx_host::input::NOT_CONNECTED)
    }

    fn xinput_set_state(&self, user: u32, vibration: [u8; 4]) -> u32 {
        let mut pads = lock(&self.b().pads);
        match pads.get_mut(user as usize) {
            Some(slot) if slot.pad.is_some() => {
                slot.vibration = [
                    u16::from_le_bytes([vibration[0], vibration[1]]),
                    u16::from_le_bytes([vibration[2], vibration[3]]),
                ];
                0
            }
            _ => ffx_host::input::NOT_CONNECTED,
        }
    }

    fn xinput_ids(&self) -> Vec<(u32, u32)> {
        if self.b().connected_pads().is_empty() {
            Vec::new()
        } else {
            vec![(PAD_VENDOR, PAD_PRODUCT)]
        }
    }

    // ---- sound: the queue Unity's player pulls from ---------------------------

    fn audio_start(&self) {
        self.b().audio.start();
        ffx_host::log::note(
            "rust audio out: a queue for Unity (48000 Hz stereo); \
             it runs while that player is attached, else the mix follows the wall clock",
        );
    }

    fn audio_running(&self) -> bool {
        self.b().audio.running()
    }

    fn audio_queued(&self) -> usize {
        // the feeder's only use: it tops the queue up by this (see `feed_queued`)
        self.b().audio.feed_queued()
    }

    fn audio_underruns(&self) -> u64 {
        self.b().audio.underruns()
    }

    fn audio_target(&self) -> usize {
        audio_target()
    }

    fn audio_push(&self, block: &[f32]) {
        self.b().audio.push(block);
    }

    fn audio_plan(&self) -> Option<[usize; ffx_sound::mixer::Bus::COUNT]> {
        self.b().audio.plan()
    }

    fn audio_push_buses(&self, buses: &[Vec<f32>; ffx_sound::mixer::Bus::COUNT]) {
        self.b().audio.push_buses(buses);
    }

    // ---- Steam, folders, dialogs, the process ---------------------------------

    fn steam(&self) -> Result<Box<dyn ffx_host::steam::Backend>, String> {
        Err("no Steam in the Unity frontend yet".into())
    }

    fn documents_folder(&self) -> Option<std::path::PathBuf> {
        self.documents.clone()
    }

    fn message_box(&self, title: &str, text: &str, _: bool) {
        eprintln!("{title}: {text}");
        lock(&self.b().boxes).push((title.to_string(), text.to_string()));
    }

    fn end_process(&self, code: u32) -> ! {
        // The embedded game must never terminate Unity. This is only called
        // from the host development harness, which we do not start.
        panic!("the embedded game requested process exit ({code})")
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn guids_round_trip_as_the_game_reads_them() {
        let b = guid_bytes(SYS_KEYBOARD);
        // {6F1D2B61-D5A0-11CF-BFC7-444553540000}
        assert_eq!(
            b,
            [
                0x61, 0x2b, 0x1d, 0x6f, 0xa0, 0xd5, 0xcf, 0x11, 0xbf, 0xc7, 0x44, 0x45, 0x53, 0x54,
                0x00, 0x00
            ]
        );
        // Data1 of the product GUID: vendor | product << 16
        let p = guid_bytes(pad_product());
        assert_eq!(
            u32::from_le_bytes([p[0], p[1], p[2], p[3]]),
            PAD_VENDOR | PAD_PRODUCT << 16
        );
        assert_eq!(&p[10..], b"PIDVID");
    }

    #[test]
    fn the_keyboard_reads_only_with_the_focus() {
        let bridge = Arc::new(Bridge::default());
        let p = UnityPlatform::new(Arc::clone(&bridge));
        assert!(p.input_open(0x10, SYS_KEYBOARD).is_ok());
        bridge.key(0x30, true);
        let s = p.input_state(0x10, 256).unwrap().unwrap();
        assert_eq!(s[0x30], 0x80);
        bridge.set_focus(false);
        assert_eq!(p.input_state(0x10, 256), Some(Err(DIERR_INPUTLOST)));
        bridge.set_focus(true);
        // the keys were let go with the focus
        assert_eq!(p.input_state(0x10, 256).unwrap().unwrap()[0x30], 0);
    }

    #[test]
    fn window_events_become_the_games_messages() {
        let bridge = Arc::new(Bridge::default());
        let p = UnityPlatform::new(Arc::clone(&bridge));
        bridge.resize(1280, 720);
        assert_eq!(p.take_sent(), None, "no window yet");
        let req = WindowRequest {
            ex_style: 0,
            class: b"c\0",
            title: b"t\0",
            style: 0,
            x: 0,
            y: 0,
            width: 0,
            height: 0,
        };
        assert_eq!(p.create_window(&req), WINDOW);
        assert_eq!(
            p.take_sent(),
            Some([WINDOW, WM_SIZE, 0, (720 << 16) | 0x500])
        );
        assert_eq!(p.take_sent(), Some([WINDOW, WM_ACTIVATE, 1, 0]));
        bridge.close();
        assert_eq!(p.take_sent(), Some([WINDOW, WM_CLOSE, 0, 0]));
        assert_eq!(p.take_sent(), None);
    }

    #[test]
    fn a_pad_is_an_xinput_controller() {
        let bridge = Arc::new(Bridge::default());
        let p = UnityPlatform::new(Arc::clone(&bridge));
        assert_eq!(p.input_controllers(0).len(), 0);
        bridge.set_pad(
            0,
            Some(Pad {
                buttons: 0x1000,
                ..Pad::default()
            }),
        );
        let c = p.input_controllers(0);
        assert_eq!(c.len(), 1);
        assert_eq!(c[0].len(), 0x244);
        assert_eq!(p.xinput_ids(), vec![(PAD_VENDOR, PAD_PRODUCT)]);
        let s = p.xinput_state(0).unwrap();
        assert_eq!(u16::from_le_bytes([s[4], s[5]]), 0x1000);
        assert!(p.xinput_state(1).is_err());
    }

    #[test]
    fn rumble_preserves_motor_order_and_clears_on_disconnect() {
        let bridge = Arc::new(Bridge::default());
        let p = UnityPlatform::new(Arc::clone(&bridge));
        bridge.put_pad(1, 42, Some(Pad::default()));
        assert_eq!(p.xinput_set_state(1, [0x34, 0x12, 0x78, 0x56]), 0);
        assert_eq!(bridge.pad_vibration(1), Some([0x1234, 0x5678]));
        assert_eq!(bridge.pad_vibration(0), None);
        assert_eq!(bridge.pad_vibration(PADS), None);
        bridge.put_pad(1, 43, None);
        assert_eq!(bridge.pad_vibration(1), None);
        bridge.put_pad(1, 44, Some(Pad::default()));
        assert_eq!(bridge.pad_vibration(1), Some([0, 0]));
    }

    #[test]
    fn put_pad_announces_device_arrival_only_on_connect() {
        let bridge = Arc::new(Bridge::default());
        let p = UnityPlatform::new(Arc::clone(&bridge));
        assert_eq!(p.take_sent(), None);
        // Connecting slot 0 sends WM_DEVICECHANGE / DBT_DEVICEARRIVAL once.
        bridge.put_pad(0, 1, Some(Pad::default()));
        assert_eq!(
            p.take_sent(),
            Some([WINDOW, WM_DEVICECHANGE, DBT_DEVICEARRIVAL, 0])
        );
        // Subsequent updates on an already connected pad do not spam rescan messages.
        bridge.put_pad(0, 2, Some(Pad { thumbs: [12000, 0, 0, 0], ..Pad::default() }));
        assert_eq!(p.take_sent(), None);
        // Disconnecting does not send arrival; reconnecting does.
        bridge.put_pad(0, 0, None);
        assert_eq!(p.take_sent(), None);
        bridge.put_pad(0, 3, Some(Pad::default()));
        assert_eq!(
            p.take_sent(),
            Some([WINDOW, WM_DEVICECHANGE, DBT_DEVICEARRIVAL, 0])
        );
    }

    #[test]
    fn key_press_and_release_before_poll_is_delivered_once() {
        let bridge = Arc::new(Bridge::default());
        let p = UnityPlatform::new(Arc::clone(&bridge));
        assert!(p.input_open(0x10, SYS_KEYBOARD).is_ok());
        // Simulate a 100ms key press+release finishing before the game's next DirectInput poll.
        bridge.key(0x2e, true);
        bridge.key(0x2e, false);
        let s1 = p.input_state(0x10, 256).unwrap().unwrap();
        assert_eq!(s1[0x2e], 0x80, "press+release before poll must still deliver once");
        let s2 = p.input_state(0x10, 256).unwrap().unwrap();
        assert_eq!(s2[0x2e], 0, "latched key must release on the following poll");
    }

    #[test]
    fn key_release_and_repress_before_poll_emits_release_then_press() {
        let bridge = Arc::new(Bridge::default());
        let p = UnityPlatform::new(Arc::clone(&bridge));
        assert!(p.input_open(0x10, SYS_KEYBOARD).is_ok());
        bridge.key(0x2e, true);
        assert_eq!(p.input_state(0x10, 256).unwrap().unwrap()[0x2e], 0x80);
        // Release and press again before the next poll.
        bridge.key(0x2e, false);
        bridge.key(0x2e, true);
        assert_eq!(
            p.input_state(0x10, 256).unwrap().unwrap()[0x2e],
            0,
            "release+repress before poll must emit a 1-poll release gap"
        );
        assert_eq!(
            p.input_state(0x10, 256).unwrap().unwrap()[0x2e],
            0x80,
            "following poll must re-assert the pressed key"
        );
    }

    #[test]
    fn pad_button_and_stick_tap_before_poll_is_delivered_once_with_new_packets() {
        let bridge = Arc::new(Bridge::default());
        let p = UnityPlatform::new(Arc::clone(&bridge));
        bridge.put_pad(0, 1, Some(Pad::default()));
        let s0 = p.xinput_state(0).unwrap();
        let pkt0 = u32::from_le_bytes(s0[0..4].try_into().unwrap());

        // Press South + deflect left stick down, then return to neutral before next XInput poll.
        bridge.put_pad(
            0,
            2,
            Some(Pad {
                buttons: 0x1000,
                thumbs: [0, i16::MIN, 0, 0],
                ..Pad::default()
            }),
        );
        bridge.put_pad(0, 3, Some(Pad::default()));

        let s1 = p.xinput_state(0).unwrap();
        let pkt1 = u32::from_le_bytes(s1[0..4].try_into().unwrap());
        let btn1 = u16::from_le_bytes([s1[4], s1[5]]);
        let ly1 = i16::from_le_bytes([s1[10], s1[11]]);
        assert_ne!(pkt1, pkt0, "latched delivery must advance XInput packet number");
        assert_eq!(btn1, 0x1000, "latched button press must be delivered");
        assert_eq!(ly1, i16::MIN, "latched stick flick must be delivered");

        let s2 = p.xinput_state(0).unwrap();
        let pkt2 = u32::from_le_bytes(s2[0..4].try_into().unwrap());
        let btn2 = u16::from_le_bytes([s2[4], s2[5]]);
        let ly2 = i16::from_le_bytes([s2[10], s2[11]]);
        assert_ne!(pkt2, pkt1, "return to neutral must advance XInput packet number");
        assert_eq!(btn2, 0);
        assert_eq!(ly2, 0);
    }

    #[test]
    fn focus_loss_clears_latched_inputs() {
        let bridge = Arc::new(Bridge::default());
        let p = UnityPlatform::new(Arc::clone(&bridge));
        assert!(p.input_open(0x10, SYS_KEYBOARD).is_ok());
        bridge.put_pad(0, 1, Some(Pad::default()));
        let _ = p.xinput_state(0).unwrap();

        bridge.key(0x2e, true);
        bridge.key(0x2e, false);
        bridge.put_pad(0, 2, Some(Pad { buttons: 0x1000, thumbs: [0, -30000, 0, 0], ..Pad::default() }));
        bridge.put_pad(0, 3, Some(Pad::default()));

        bridge.set_focus(false);
        bridge.set_focus(true);

        assert_eq!(p.input_state(0x10, 256).unwrap().unwrap()[0x2e], 0);
        let s = p.xinput_state(0).unwrap();
        assert_eq!(u16::from_le_bytes([s[4], s[5]]), 0);
        assert_eq!(i16::from_le_bytes([s[10], s[11]]), 0);
    }

    /// One of the mixer's blocks (1,600 frames), left `v`, right -`v`.
    fn block(v: f32) -> Vec<f32> {
        (0..1600).flat_map(|_| [v, -v]).collect()
    }

    /// A queue the game started, with a player attached.
    fn running_queue() -> AudioQueue {
        let q = AudioQueue::default();
        q.start();
        q.attach(true);
        q
    }

    #[test]
    fn a_flush_drops_the_queue_and_waits_for_the_prefill_again() {
        let q = running_queue();
        for _ in 0..4 {
            q.push(&block(0.5));
        }
        let mut out = [0.0f32; 64];
        assert_eq!(q.fill(&mut out), 32, "playing after the prefill");
        assert_eq!(q.flush(), 6400 - 32);
        assert_eq!(q.queued(), 0);
        q.push(&block(0.75));
        assert_eq!(q.queued(), 0, "a block pushed just after the flush is dropped");
        std::thread::sleep(FLUSH_HOLD + std::time::Duration::from_millis(5));
        q.push(&block(0.25));
        assert_eq!(q.fill(&mut out), 0, "silence until the prefill is queued again");
        assert_eq!(out, [0.0; 64]);
        assert!(q.running(), "still started and attached");
        for _ in 0..3 {
            q.push(&block(0.25));
        }
        assert_eq!(q.fill(&mut out), 32);
        assert_eq!(out[0], 0.25, "the new sound, not the flushed one");
        assert!((q.output_level() - 0.25).abs() < 1e-6);
    }

    /// The Esc menu holds the game's sound where it is: the output goes silent (after a short fade) without taking a
    /// frame, the feeder sees a full queue and mixes nothing, and on resume the sound goes on from the frame it stopped
    /// at (faded back in).
    #[test]
    fn a_menu_pause_holds_the_sound_in_place_and_resumes_it() {
        let q = running_queue();
        for k in 0..4 {
            #[allow(clippy::cast_precision_loss)]
            q.push(&block(0.1 * (k + 1) as f32));
        }
        let mut out = [0.0f32; 64];
        assert_eq!(q.fill(&mut out), 32);
        let queued = q.queued();
        q.set_paused(true);
        assert_eq!(q.feed_queued(), audio_target().max(queued), "the feeder mixes nothing while paused");
        assert!(q.running(), "still pulled: the feeder does not fall back to the wall clock");
        let mut fade = [0.0f32; 2 * PAUSE_FADE];
        q.fill(&mut fade);
        assert!(fade[0] > 0.0 && fade[2 * PAUSE_FADE - 2].abs() < 0.1 * fade[0], "faded out over {PAUSE_FADE} frames");
        let after_fade = q.queued();
        let mut held = [1.0f32; 512];
        for _ in 0..10 {
            assert_eq!(q.fill(&mut held), 0);
            assert_eq!(held, [0.0; 512], "silent while paused");
        }
        assert_eq!(q.queued(), after_fade, "nothing taken while paused");
        q.set_paused(false);
        let mut back = [0.0f32; 2 * PAUSE_FADE + 64];
        assert_eq!(q.fill(&mut back), PAUSE_FADE + 32);
        assert!(back[0].abs() < back[2 * PAUSE_FADE], "faded back in");
        assert!((back[2 * PAUSE_FADE + 2] - 0.1).abs() < 1e-6, "the frame after the fade-out's, unchanged");
        assert_eq!(q.feed_queued(), q.queued().min(q.feed_queued()), "the feeder tops up again");
    }

    /// A pause let go of half way through its fade out comes back from the gain it had reached: no step.
    #[test]
    fn a_pause_toggled_mid_fade_carries_its_gain() {
        let q = running_queue();
        for _ in 0..4 {
            q.push(&block(0.5));
        }
        let mut out = [0.0f32; 64];
        q.fill(&mut out);
        q.set_paused(true);
        let mut half = [0.0f32; PAUSE_FADE];
        q.fill(&mut half);
        let last_out = half[PAUSE_FADE - 2];
        q.set_paused(false);
        let mut back = [0.0f32; 4];
        q.fill(&mut back);
        assert!((back[0] - last_out).abs() <= 0.5 * 2.0 / PAUSE_FADE as f32, "out {last_out}, back {}", back[0]);
        q.set_paused(true);
        let mut again = [0.0f32; 4];
        q.fill(&mut again);
        assert!((again[0] - back[2]).abs() <= 0.5 * 2.0 / PAUSE_FADE as f32, "in {}, out again {}", back[2], again[0]);
    }

    /// Helper: builds 5 per-bus stereo blocks of constant levels according to `plan`.
    fn bus_blocks(plan: &[usize; crate::buses::COUNT], levels: [f32; crate::buses::COUNT]) -> [Vec<f32>; crate::buses::COUNT] {
        std::array::from_fn(|b| (0..plan[b]).flat_map(|_| [levels[b], -levels[b]]).collect())
    }

    /// Lane B356: a partial bus pause mask holds only the chosen buses while unpaused music and ambience play on
    /// without a dip, and the paused buses resume from where they stopped.
    #[test]
    fn a_bus_pause_mask_holds_only_the_chosen_buses() {
        use crate::buses::{AMBIENCE, EFFECTS, MOVIE, MUSIC, NON_MUSIC_MASK, VOICE};
        let q = running_queue();
        let levels = [0.3, 0.1, 0.2, 0.15, 0.05];
        for _ in 0..4 {
            let plan = q.plan().expect("buses enabled");
            q.push_buses(&bus_blocks(&plan, levels));
        }
        let mut out = [0.0f32; 64];
        assert_eq!(q.fill(&mut out), 32);
        assert!((out[0] - 0.8).abs() < 1e-5, "all five buses sum to 0.8 before pause, got {}", out[0]);

        // Esc menu with "Keeps playing": holds voice, effects and movie; music + ambience keep playing at 0.4.
        q.set_paused_buses(NON_MUSIC_MASK);
        assert_eq!(q.paused_buses(), NON_MUSIC_MASK);

        // Over the fade-out, music + ambience stay at full 0.4 while the held buses ramp down from 0.4 to 0.
        let mut fade = [0.0f32; 2 * PAUSE_FADE];
        assert_eq!(q.fill(&mut fade), PAUSE_FADE);
        assert!((fade[0] - 0.8).abs() < 1e-4, "first fade frame starts smoothly at 0.8, got {}", fade[0]);
        assert!((fade[2 * PAUSE_FADE - 2] - (0.4 + 0.4 / PAUSE_FADE as f32)).abs() < 1e-4,
            "last fade frame reaches music+ambience plus 1/PAUSE_FADE, got {}", fade[2 * PAUSE_FADE - 2]);

        // After the fade-out, held buses are silent (0) and unpaused music+ambience stay steady at 0.4.
        let mut held = [0.0f32; 512];
        assert_eq!(q.fill(&mut held), 256);
        for f in held.as_chunks::<2>().0 {
            assert!((f[0] - 0.4).abs() < 1e-5, "music+ambience stay at 0.4 with no dip, got {}", f[0]);
        }

        // The feeder plans frames only for unpaused buses (music & ambience) and 0 for paused buses.
        let plan = q.plan().expect("buses enabled");
        assert!(plan[MUSIC] > 0 && plan[AMBIENCE] > 0, "unpaused buses still plan frames: {plan:?}");
        assert_eq!([plan[VOICE], plan[EFFECTS], plan[MOVIE]], [0, 0, 0], "paused buses plan 0 frames: {plan:?}");
        q.push_buses(&bus_blocks(&plan, levels));

        // Resume: voice, effects and movie fade back in from 0 to 0.4 while music+ambience never dip.
        q.set_paused_buses(0);
        let mut back = [0.0f32; 2 * PAUSE_FADE + 64];
        assert_eq!(q.fill(&mut back), PAUSE_FADE + 32);
        assert!((back[0] - (0.4 + 0.4 / PAUSE_FADE as f32)).abs() < 1e-4, "fade-in starts smoothly from 0.4, got {}", back[0]);
        assert!((back[2 * PAUSE_FADE] - 0.8).abs() < 1e-5, "all five buses return to 0.8, got {}", back[2 * PAUSE_FADE]);
    }

    /// Lane B470: the player's level set before a track starts (the Music slider at 0, then a room's music starts)
    /// holds on that track's first frame and after: the level is FFXU's mix's, not a command the game may re-send.
    #[test]
    fn a_level_set_before_a_track_starts_still_holds_after_it_starts() {
        use crate::buses::{AMBIENCE, EFFECTS, MOVIE, MUSIC, VOICE};
        let q = running_queue();
        assert!(q.set_level(1, 0), "Music has a bus");
        let levels = [0.3, 0.1, 0.2, 0.15, 0.05];
        for _ in 0..4 {
            let plan = q.plan().expect("buses enabled");
            q.push_buses(&bus_blocks(&plan, levels));
        }
        let mut out = [0.0f32; 512];
        assert_eq!(q.fill(&mut out), 256);
        for f in out.as_chunks::<2>().0 {
            assert!((f[0] - 0.5).abs() < 1e-5, "music at 0 from its first frame: the rest sum to 0.5, got {}", f[0]);
        }
        let heard = q.bus_output_levels();
        assert!(heard[MUSIC] == 0.0, "the music bus is silent: {heard:?}");
        assert!(heard[AMBIENCE] > 0.09 && heard[VOICE] > 0.19 && heard[EFFECTS] > 0.14 && heard[MOVIE] > 0.04,
            "the other buses play on: {heard:?}");
        // more of the track (the game goes on pushing it): still silent
        for _ in 0..2 {
            let plan = q.plan().expect("buses enabled");
            q.push_buses(&bus_blocks(&plan, levels));
        }
        assert_eq!(q.fill(&mut out), 256);
        assert!((out[0] - 0.5).abs() < 1e-5 && q.bus_output_levels()[MUSIC] == 0.0, "music stays at 0: {}", out[0]);
    }

    /// Lane B470 (owner reports bvyt09, mihn02): the Music level and mute changed in the Esc menu's Settings, where
    /// the game is held and pushes nothing, reach the music that plays on at once (over a click-free 5 ms ramp).
    #[test]
    fn a_level_changed_while_the_game_is_held_applies_at_once() {
        use crate::buses::{MUSIC, NON_MUSIC_MASK};
        let q = running_queue();
        let levels = [0.4, 0.0, 0.2, 0.15, 0.05];
        for _ in 0..6 {
            let plan = q.plan().expect("buses enabled");
            q.push_buses(&bus_blocks(&plan, levels));
        }
        let mut out = [0.0f32; 64];
        q.fill(&mut out);
        // the Esc menu: the game is held, the music plays on (B356)
        q.set_paused_buses(NON_MUSIC_MASK);
        let mut fade = [0.0f32; 2 * PAUSE_FADE];
        q.fill(&mut fade);
        let mut held = [0.0f32; 256];
        q.fill(&mut held);
        assert!((held[254] - 0.4).abs() < 1e-5, "music plays on in the menu: {}", held[254]);
        // Settings › Audio › Music to half, then mute: nothing pushed (the game is held)
        assert!(q.set_level(1, 50));
        let mut ramp = [0.0f32; 2 * PAUSE_FADE];
        q.fill(&mut ramp);
        for w in ramp.as_chunks::<2>().0.windows(2) {
            assert!((w[1][0] - w[0][0]).abs() <= 0.4 * GAIN_STEP + 1e-6, "no step over the ramp: {w:?}");
        }
        q.fill(&mut held);
        assert!((held[254] - 0.2).abs() < 1e-5, "music at half: {}", held[254]);
        assert!(q.set_level(1, 0));
        q.fill(&mut ramp);
        q.fill(&mut held);
        assert!(held[254].abs() < 1e-6, "music muted in the menu: {}", held[254]);
        assert!(q.bus_output_levels()[MUSIC] < 1e-6, "the music bus's output is silent");
        // back to full on closing the menu: the level holds through the resume
        assert!(q.set_level(1, 100));
        q.set_paused_buses(0);
        for _ in 0..2 {
            let plan = q.plan().expect("buses enabled");
            q.push_buses(&bus_blocks(&plan, levels));
        }
        let mut back = [0.0f32; 2048];
        q.fill(&mut back);
        assert!((back[2046] - 0.8).abs() < 1e-4, "every bus back at full after the menu: {}", back[2046]);
    }

    /// Lane B470: each slider reaches every bus it names, and only those ([`crate::buses::LEVEL_OF_BUS`]): Sound
    /// effects the effects and the ambience (the looping effects), Voice the voices, Music the music; Master is
    /// Unity's and no bus's here; the movie's stream follows only Master.
    #[test]
    fn each_level_reaches_the_buses_it_names() {
        use crate::buses::{AMBIENCE, COUNT, EFFECTS, MOVIE, MUSIC, VOICE};
        let q = AudioQueue::default();
        assert!(!q.set_level(0, 0), "Master is no bus's level here");
        assert!(!q.set_level(9, 0), "no such level");
        assert!(q.set_level(3, 25));
        assert!(q.set_level(2, 60));
        let l = q.bus_levels();
        assert_eq!(l, [1.0, 0.25, 0.6, 0.25, 1.0], "{l:?}");
        assert!(q.set_level(1, 0));
        let l = q.bus_levels();
        assert_eq!((l[MUSIC], l[AMBIENCE], l[VOICE], l[EFFECTS], l[MOVIE]), (0.0, 0.25, 0.6, 0.25, 1.0));
        assert_eq!(l.len(), COUNT);
        assert!(q.set_level(1, 250), "a level over 100 is full");
        assert!((q.bus_levels()[MUSIC] - 1.0).abs() < f32::EPSILON);
    }

    /// Lane B356: toggling a partial bus pause mid-fade carries the held buses' gain without a step, and music never dips.
    #[test]
    fn a_per_bus_pause_toggled_mid_fade_has_no_step_and_music_never_dips() {
        use crate::buses::VOICE_MASK;
        let q = running_queue();
        let levels = [0.3, 0.0, 0.4, 0.0, 0.0];
        for _ in 0..4 {
            let plan = q.plan().expect("buses enabled");
            q.push_buses(&bus_blocks(&plan, levels));
        }
        let mut warm = [0.0f32; 64];
        q.fill(&mut warm);

        q.set_paused_buses(VOICE_MASK);
        let mut half = [0.0f32; PAUSE_FADE];
        q.fill(&mut half);
        let last_out = half[PAUSE_FADE - 2];
        #[allow(clippy::cast_precision_loss)]
        let expected_mid = 0.3 + 0.4 * (PAUSE_FADE / 2 + 1) as f32 / PAUSE_FADE as f32;
        assert!((last_out - expected_mid).abs() <= 0.4 * 2.0 / PAUSE_FADE as f32,
            "voice halfway faded over steady 0.3 music: expected ~{expected_mid}, got {last_out}");

        q.set_paused_buses(0);
        let mut back = [0.0f32; 4];
        q.fill(&mut back);
        assert!((back[0] - last_out).abs() <= 0.4 * 2.0 / PAUSE_FADE as f32,
            "mid-fade resume step: out {last_out}, back {}", back[0]);

        q.set_paused_buses(VOICE_MASK);
        let mut again = [0.0f32; 4];
        q.fill(&mut again);
        assert!((again[0] - back[2]).abs() <= 0.4 * 2.0 / PAUSE_FADE as f32,
            "mid-fade re-pause step: in {}, out again {}", back[2], again[0]);
    }

    /// Lane B356: Esc (non-music) + Minimize (all) goes completely silent; releasing Minimize while Esc stays open
    /// restores music only, leaving voice/effects/movie held.
    #[test]
    fn overlapping_esc_and_minimize_masks_restore_music_only() {
        use crate::buses::{ALL_MASK, NON_MUSIC_MASK, VOICE};
        let q = running_queue();
        let levels = [0.3, 0.0, 0.4, 0.0, 0.0];
        for _ in 0..4 {
            let plan = q.plan().expect("buses enabled");
            q.push_buses(&bus_blocks(&plan, levels));
        }
        let mut warm = [0.0f32; 64];
        q.fill(&mut warm);

        // 1. Esc opens (non-music paused): music stays at 0.3, voice fades to 0.
        q.set_paused_buses(NON_MUSIC_MASK);
        let mut buf = [0.0f32; 2 * PAUSE_FADE + 64];
        q.fill(&mut buf);
        assert!((buf[2 * PAUSE_FADE] - 0.3).abs() < 1e-5, "Esc keeps music playing: {}", buf[2 * PAUSE_FADE]);

        // 2. Minimize joins (all paused): music fades out to 0 too, feeder stops mixing.
        q.set_paused_buses(ALL_MASK);
        assert!(q.feed_queued() >= audio_target(), "all-bus pause stops the feeder");
        q.fill(&mut buf);
        let mut silent = [1.0f32; 256];
        assert_eq!(q.fill(&mut silent), 0);
        assert_eq!(silent, [0.0; 256], "completely silent when minimized + Esc");

        // 3. Minimize releases while Esc stays open (back to NON_MUSIC_MASK): music fades back in to 0.3, voice stays 0.
        q.set_paused_buses(NON_MUSIC_MASK);
        q.fill(&mut buf);
        assert!(buf[0] > 0.0 && buf[0] < 0.3, "music fades back in smoothly: {}", buf[0]);
        assert!((buf[2 * PAUSE_FADE] - 0.3).abs() < 1e-5, "only music returns while Esc is open: {}", buf[2 * PAUSE_FADE]);
        let plan = q.plan().expect("buses enabled");
        assert_eq!(plan[VOICE], 0, "voice stays held while Esc is open");

        // 4. Esc releases (0): voice fades back in, total returns to 0.7.
        q.set_paused_buses(0);
        q.fill(&mut buf);
        assert!((buf[2 * PAUSE_FADE] - 0.7).abs() < 1e-5, "voice returns after Esc closes: {}", buf[2 * PAUSE_FADE]);
    }

    /// Lane B356: while the Esc menu holds the movie bus (and music plays on), heard_frames stays frozen so movie
    /// picture and sound stay in lockstep.
    #[test]
    fn movie_bus_holds_and_heard_frames_stays_frozen_while_music_plays() {
        use crate::buses::{MOVIE, MUSIC, NON_MUSIC_MASK};
        let q = running_queue();
        let levels = [0.2, 0.0, 0.0, 0.0, 0.4];
        for _ in 0..4 {
            let plan = q.plan().expect("buses enabled");
            q.push_buses(&bus_blocks(&plan, levels));
        }
        let mut out = [0.0f32; 2 * 512];
        q.fill(&mut out);

        q.set_paused_buses(NON_MUSIC_MASK);
        let mut fade = [0.0f32; 2 * PAUSE_FADE];
        q.fill(&mut fade);
        let heard_paused = q.heard_frames();

        // Play 10 blocks of music while the movie bus is held.
        for _ in 0..10 {
            let plan = q.plan().expect("buses enabled");
            assert_eq!(plan[MOVIE], 0);
            assert!(plan[MUSIC] > 0);
            q.push_buses(&bus_blocks(&plan, levels));
            let mut pull = [0.0f32; 2 * 1600];
            assert_eq!(q.fill(&mut pull), 1600);
            assert!((pull[0] - 0.2).abs() < 1e-5, "music plays while movie holds");
        }
        assert!((q.heard_frames() - heard_paused).abs() < 1e-6,
            "movie heard_frames stayed frozen ({heard_paused} vs {}) while music played", q.heard_frames());

        // Resume: movie heard_frames advances again.
        q.set_paused_buses(0);
        let mut resume = [0.0f32; 2 * 1024];
        q.fill(&mut resume);
        assert!(q.heard_frames() > heard_paused + 500.0, "movie heard_frames resumes after Esc closes");
    }

    /// Lane B356: at game speed > 1x with Music speed = Game speed, music keeps playing at the pre-pause rate while
    /// stretched voice/effects stay completely frozen under the Esc menu.
    #[test]
    fn music_at_game_speed_keeps_pre_pause_rate_while_stretched_buses_freeze() {
        use crate::buses::{EFFECTS, MUSIC, NON_MUSIC_MASK, VOICE};
        struct ResetRealtime;
        impl Drop for ResetRealtime {
            fn drop(&mut self) {
                crate::buses::set_realtime(MUSIC, true);
            }
        }
        let _reset = ResetRealtime;
        let q = running_queue();
        crate::buses::set_realtime(MUSIC, false);
        // Prime BusMix at rate 2.0 by driving StretchState directly through plan/push_buses.
        let mut at = [0u64; crate::buses::COUNT];
        let mut make_tones = |plan: &[usize; crate::buses::COUNT]| -> [Vec<f32>; crate::buses::COUNT] {
            let hz = [220.0, 0.0, 150.0, 440.0, 0.0];
            std::array::from_fn(|b| {
                let n = plan[b];
                let mut v = Vec::with_capacity(2 * n);
                for i in 0..n {
                    #[allow(clippy::cast_precision_loss, clippy::cast_possible_truncation)]
                    let x = if hz[b] > 0.0 {
                        0.2 * (2.0 * std::f64::consts::PI * hz[b] * (at[b] + i as u64) as f64 / 48_000.0).sin() as f32
                    } else {
                        0.0
                    };
                    v.push(x);
                    v.push(x);
                }
                at[b] += n as u64;
                v
            })
        };
        // Lock the pre-pause rate to 2.0 (simulating running at 2x game speed).
        {
            let mut st = lock(&q.stretch);
            st.last = 2.0;
        }
        // Run several blocks at 2x before opening Esc (with rate held at 2.0 via BusMix directly or paused).
        // Simulate opening Esc immediately while st.last == 2.0 and filling via plan/push_buses.
        // First push 8 blocks at 2.0 with nothing paused by setting up pre-pause state.
        for _ in 0..8 {
            let plan = {
                let mut st = lock(&q.stretch);
                st.last = 2.0;
                st.buses.plan(2.0)
            };
            let bufs = make_tones(&plan);
            q.push_buses(&bufs);
        }
        let mut pull = [0.0f32; 2 * 512];
        q.fill(&mut pull);

        // Open Esc (non-music paused): game updates stop, so plan() must keep st.last == 2.0!
        q.set_paused_buses(NON_MUSIC_MASK);
        let before = q.stretch_stats();
        let voice_before = before.buses[VOICE];
        let effects_before = before.buses[EFFECTS];

        let mut music_mixed = 0usize;
        let mut music_out = 0usize;
        for _ in 0..20 {
            let plan = q.plan().expect("buses enabled");
            assert_eq!(plan[MUSIC], crate::buses::BLOCK, "music still mixes full blocks at 2x");
            assert_eq!(plan[VOICE], 0, "voice stays frozen");
            assert_eq!(plan[EFFECTS], 0, "effects stay frozen");
            music_mixed += plan[MUSIC];
            let bufs = make_tones(&plan);
            q.push_buses(&bufs);
            let mut drain = [0.0f32; 2 * 800];
            music_out += q.fill(&mut drain);
        }
        let after = q.stretch_stats();
        crate::buses::set_realtime(MUSIC, true);

        assert!((after.rate - 2.0).abs() < 1e-6, "rate stayed at 2.0 under Esc, got {}", after.rate);
        assert_eq!(after.buses[VOICE].mixed, voice_before.mixed, "voice mixed did not move");
        assert_eq!(after.buses[VOICE].emitted, voice_before.emitted, "voice emitted did not move");
        assert_eq!(after.buses[VOICE].held, voice_before.held, "voice stretcher did not move");
        assert_eq!(after.buses[EFFECTS].mixed, effects_before.mixed, "effects mixed did not move");
        assert_eq!(after.buses[EFFECTS].emitted, effects_before.emitted, "effects emitted did not move");
        // At 2x, music_mixed (20 * 1600 = 32000) is ~2x music_out (~16000).
        #[allow(clippy::cast_precision_loss)]
        let ratio = music_mixed as f64 / music_out.max(1) as f64;
        assert!(ratio > 1.7 && ratio < 2.3, "music played at ~2x rate: mixed {music_mixed}, out {music_out} (ratio {ratio:.2})");
    }

    /// Lane B356: opening and closing Esc repeatedly keeps per-bus ring lengths aligned without underruns or drops.
    #[test]
    fn repeated_esc_open_close_keeps_bus_rings_aligned() {
        use crate::buses::NON_MUSIC_MASK;
        let q = running_queue();
        let levels = [0.25, 0.1, 0.2, 0.15, 0.0];
        for _ in 0..4 {
            let plan = q.plan().expect("buses enabled");
            q.push_buses(&bus_blocks(&plan, levels));
        }
        let mut pull = [0.0f32; 2 * 1024];
        q.fill(&mut pull);

        for _ in 0..10 {
            q.set_paused_buses(NON_MUSIC_MASK);
            for k in 0..3 {
                while q.feed_queued() < audio_target() {
                    let plan = q.plan().expect("buses enabled");
                    q.push_buses(&bus_blocks(&plan, levels));
                }
                q.fill(&mut pull);
                if k == 2 {
                    assert!((pull[0] - 0.35).abs() < 1e-4, "music+ambience stay at 0.35 while paused, got {}", pull[0]);
                }
            }
            q.set_paused_buses(0);
            for _ in 0..3 {
                while q.feed_queued() < audio_target() {
                    let plan = q.plan().expect("buses enabled");
                    q.push_buses(&bus_blocks(&plan, levels));
                }
                q.fill(&mut pull);
            }
        }
        assert_eq!(q.underruns(), 0, "no underruns across 10 Esc cycles");
        assert_eq!(q.stats().dropped, 0, "no dropped frames across 10 Esc cycles");
    }

    /// Lane B356 review: pausing MOVIE alone while VOICE plays must keep `heard_frames` frozen to `MOVIE`'s ring.
    #[test]
    fn movie_only_pause_freezes_heard_frames_while_voice_plays() {
        use crate::buses::{MOVIE_MASK, VOICE};
        let q = running_queue();
        let levels = [0.1, 0.0, 0.25, 0.0, 0.4];
        for _ in 0..4 {
            let plan = q.plan().expect("buses enabled");
            q.push_buses(&bus_blocks(&plan, levels));
        }
        let mut pull = [0.0f32; 2 * 512];
        q.fill(&mut pull);

        q.set_paused_buses(MOVIE_MASK);
        let mut fade = [0.0f32; 2 * PAUSE_FADE];
        q.fill(&mut fade);
        let heard_paused = q.heard_frames();

        for _ in 0..4 {
            let plan = q.plan().expect("buses enabled");
            assert!(plan[VOICE] > 0, "voice stays unpaused");
            q.push_buses(&bus_blocks(&plan, levels));
            let mut drain = [0.0f32; 2 * 1024];
            q.fill(&mut drain);
        }
        assert!(
            (q.heard_frames() - heard_paused).abs() < 1e-6,
            "heard_frames drifted while MOVIE was paused: {heard_paused} -> {}",
            q.heard_frames()
        );
    }

    /// Lane B356 review: a full all-bus pause (e.g. --esc-music=pause or Pause while minimized) stops the feeder from
    /// calling `plan()` while paused; resuming must still re-base `GameRate` without falsely stalling back to 1×.
    #[test]
    fn full_bus_pause_resumes_game_rate_without_stall_dip() {
        use crate::buses::ALL_MASK;
        struct ResetStretch;
        impl Drop for ResetStretch {
            fn drop(&mut self) {
                crate::stretch::set_requested(1.0);
            }
        }
        let _reset = ResetStretch;
        let q = running_queue();
        crate::stretch::set_requested(2.0);
        // Prime the ring so stretch_may_start allows 2× and prime GameRate with a 2× measurement at t=0..0.3s.
        for _ in 0..4 {
            let plan = q.plan().expect("buses enabled");
            q.push_buses(&bus_blocks(&plan, [0.1; crate::buses::COUNT]));
        }
        let updates = crate::media::updates();
        {
            let mut st = lock(&q.stretch);
            st.start = Instant::now() - std::time::Duration::from_millis(350);
            st.rate = crate::stretch::GameRate::default();
            let _ = st.rate.observe(2.0, updates, 0.0, 0.0);
            let measured_rate = st.rate.observe(2.0, updates.wrapping_add(18), 0.6, 0.3);
            assert!(measured_rate > 1.8, "primed at ~2×, got {measured_rate}");
            st.last = measured_rate;
        }
        // Full all-bus pause: feeder does not call plan() during the pause.
        q.set_paused_buses(ALL_MASK);
        // Wait past GameRate::STALL (0.25 s) without calling plan().
        std::thread::sleep(std::time::Duration::from_millis(300));
        q.set_paused_buses(0);
        let _ = q.plan().expect("buses enabled");
        let after_rate = q.stretch_rate();
        assert!(
            after_rate > 1.7,
            "full pause resume should preserve ~2× rate instead of stalling to 1× (got {after_rate})"
        );
    }

    #[test]
    fn a_hold_silences_the_output_until_its_flush() {
        let q = running_queue();
        for _ in 0..4 {
            q.push(&block(0.5));
        }
        assert_eq!(q.hold(std::time::Duration::from_secs(5)), 6400);
        assert!(!q.running(), "the feeder follows the wall clock while held");
        q.push(&block(0.5));
        assert_eq!(q.queued(), 0, "pushes are dropped while held");
        let mut out = [1.0f32; 64];
        assert_eq!(q.fill(&mut out), 0);
        assert_eq!(out, [0.0; 64]);
        assert!(q.output_level().abs() < f32::EPSILON);
        q.flush();
        std::thread::sleep(FLUSH_HOLD + std::time::Duration::from_millis(5));
        assert!(q.running(), "the flush ends the hold");
        for _ in 0..3 {
            q.push(&block(0.25));
        }
        assert_eq!(q.fill(&mut out), 32);
    }

    #[test]
    fn stalled_audio_callback_releases_feeder_and_discards_stale_samples() {
        let q = AudioQueue::default();
        let t = Instant::now();
        let mut out = [0.5; 8];
        q.start();
        q.fill_at(&mut out, t);
        assert!(q.running());
        q.push(&block(0.5));
        assert_eq!(q.queued(), 1600);
        let resumed = t + std::time::Duration::from_secs(1);
        assert!(!q.running_at(resumed));
        assert_eq!(q.fill_at(&mut out, resumed), 0);
        assert_eq!(q.queued(), 0);
        assert_eq!(out, [0.0; 8]);
        assert!(q.running_at(resumed));
    }

    #[test]
    fn audio_runs_only_with_a_player_attached() {
        let bridge = Arc::new(Bridge::default());
        let p = UnityPlatform::new(Arc::clone(&bridge));
        p.audio_start();
        assert!(
            !p.audio_running(),
            "no player: the feeder follows the wall clock"
        );
        p.audio_push(&block(0.5));
        assert_eq!(p.audio_queued(), 0, "dropped while not running");
        bridge.audio.attach(true);
        assert!(p.audio_running());
        p.audio_push(&block(0.5));
        assert_eq!(p.audio_queued(), 1600);
        bridge.audio.attach(false);
        assert!(!p.audio_running());
        assert_eq!(p.audio_queued(), 0, "the queue goes with the player");
    }

    /// What the device asks for at once: `frames` frames, interleaved.
    fn ask(q: &AudioQueue, frames: usize) -> (usize, Vec<f32>) {
        let mut out = vec![9.0; 2 * frames];
        let n = q.fill(&mut out);
        (n, out)
    }

    #[test]
    fn audio_waits_for_the_prefill_then_fills_in_order() {
        let q = running_queue();
        q.push(&block(0.1));
        q.push(&block(0.2));
        let (n, out) = ask(&q, 128);
        assert_eq!(n, 0, "under the prefill");
        assert!(out.iter().all(|&s| s == 0.0), "silence, all of it");
        assert_eq!(q.underruns(), 0, "waiting for the prefill is no underrun");
        q.push(&block(0.3));
        assert_eq!(q.queued(), AUDIO_PREFILL);
        let (n, out) = ask(&q, 1000);
        assert_eq!(n, 1000);
        assert!(out.chunks(2).all(|f| f == [0.1, -0.1]));
        // on from the first block into the second, left and right in place
        let (n, out) = ask(&q, 1000);
        assert_eq!(n, 1000);
        assert_eq!(&out[..2], &[0.1, -0.1]);
        assert_eq!(&out[1200..1202], &[0.2, -0.2]);
        assert_eq!(q.queued(), 2800);
        assert_eq!(q.underruns(), 0);
        assert_eq!(q.stats().pulled, 2000);
    }

    #[test]
    fn audio_mean_is_the_queues_time_average_while_playing() {
        let q = running_queue();
        let t0 = Instant::now();
        let at = |ms: u64| t0 + std::time::Duration::from_millis(ms);
        let mut out = vec![0.0; 2 * 1000];
        // filling up to the prefill: not playing, not counted
        for (ms, v) in [(0, 0.1), (10, 0.2), (20, 0.3)] {
            q.push_at(&block(v), at(ms));
        }
        assert_eq!(q.fill_at(&mut out, at(100)), 1000);
        assert_eq!(q.stats().mean_queued, 0, "nothing played for a while yet");
        // 3,800 frames for 30 ms, then 5,400 for 10 ms
        q.push_at(&block(0.4), at(130));
        assert_eq!(q.fill_at(&mut out, at(140)), 1000);
        assert_eq!(q.stats().mean_queued, (3800 * 30 + 5400 * 10) / 40);
        // a burst of asks (Unity's dummy driver: 4,096 frames at once)
        // weighs by time, not by the number of asks
        let mut big = vec![0.0; 2 * 4096];
        assert_eq!(q.fill_at(&mut big, at(240)), 4096);
        for _ in 0..8 {
            q.fill_at(&mut out[..2], at(240));
        }
        // (3,800 * 30 + 5,400 * 10 + 4,400 * 100) / 140 = 4,342.9
        assert_eq!(q.stats().mean_queued, 4343);
        // a player attached anew starts its mean anew
        q.attach(true);
        assert_eq!(q.stats().mean_queued, 0);
    }

    /// After a load drained the queue, the stretch (which holds its window before any output) starts only once the
    /// queue is back at its target; once running it isn't stopped by a low queue (that would click and restart). Driven
    /// by the feeder's own top-up (`feed_due_to`) on a queue the device drains: it starts in play, and not before the
    /// queue is full again.
    #[test]
    fn the_stretch_starts_only_on_a_full_queue() {
        let target = audio_target();
        let block = 1600;
        assert!(!stretch_may_start(2.0, false, target - block - 1, block));
        assert!(stretch_may_start(2.0, false, target - block, block));
        assert!(stretch_may_start(2.0, true, 0, block), "running: carries on");
        assert!(stretch_may_start(1.0, false, 0, block), "1×: nothing to start");
        // the feeder's looks every 4 ms (192 frames drained between), from an empty queue (a load)
        let mut queued = 0usize;
        let mut started_at = None;
        for look in 0..100 {
            let (due, _) = ffx_host::audio::feed_due_to(target, Some(queued), 0, 0);
            for _ in 0..due {
                if started_at.is_none() && stretch_may_start(2.0, false, queued, block) {
                    started_at = Some((look, queued + block));
                }
                queued += block;
            }
            queued = queued.saturating_sub(192);
        }
        let (look, full) = started_at.expect("the stretch starts in play");
        assert!(full >= target, "started on a queue of {full} frames, below the target {target} (look {look})");
    }

    /// The stretch's first block holds back its window: the queue must stay at its target after that push, not only
    /// after a whole block (test-box, 2026-12-04: battle ×1.5, an underrun 0.13 s after the stretch started on a queue
    /// that the first block left 1,390 frames short). Driven by the feeder's top-up on a queue the device drains, at
    /// ×1.5 and ×2: from the engage on, the queue after each push never falls below the target less a block.
    #[test]
    fn the_stretchs_start_leaves_the_queue_full() {
        let target = audio_target();
        let block = 1600;
        for rate in [1.5, 2.0] {
            let input: Vec<f32> = (0..20 * block).flat_map(|i| {
                #[allow(clippy::cast_precision_loss)]
                let x = (i as f32 * 0.05).sin() * 0.3;
                [x, x]
            }).collect();
            let mut s = crate::stretch::Stretcher::new(block);
            let mut queued = 0usize;
            let mut low_after_engage = usize::MAX;
            let mut blocks = input.chunks(2 * block);
            'run: for _ in 0..400 {
                let (due, _) = ffx_host::audio::feed_due_to(target, Some(queued), 0, 0);
                for _ in 0..due {
                    let Some(b) = blocks.next() else { break 'run };
                    let r = if stretch_may_start(rate, s.active(), queued, s.first_push_frames(block, rate)) { rate } else { 1.0 };
                    s.process(b, r);
                    queued += s.out.len() / 2;
                    if s.active() {
                        low_after_engage = low_after_engage.min(queued);
                    }
                }
                // the device drains 4 ms a look, at 1×
                queued = queued.saturating_sub(192);
            }
            assert!(low_after_engage != usize::MAX, "×{rate}: the stretch starts");
            assert!(low_after_engage + 192 >= target, "×{rate}: the queue fell to {low_after_engage} frames at the start (target {target})");
        }
    }

    /// While the stretch runs, ffx-rust's feeder (`feed_due_to`, a block counted as 1,600 frames) must still top the
    /// queue up to its target: a stretched block queues 1,600 / rate, so a queue seen as it is sits up to a block's
    /// shortfall low after each top-up (test-box, 2026-12-04: battle ×1.5 and ×2 ran dry under Unity's 4,096-frame
    /// pulls). Driven by the feeder's own top-up on a queue Unity drains a DSP buffer at a time, the queue right after
    /// each top-up is at the target at ×1, ×1.5, ×2 and ×3.
    #[test]
    fn the_feeder_tops_a_stretched_queue_up_to_its_target() {
        let target = audio_target();
        for rate in [1.0, 1.5, 2.0, 3.0] {
            let per_block = 1600.0 / rate;
            let mut queued = 0.0f64;
            let mut low = f64::MAX;
            for look in 0..400 {
                #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
                let q = queued as usize;
                let (due, _) = ffx_host::audio::feed_due_to(target, Some(feed_queued(q, rate, target)), 0, 0);
                #[allow(clippy::cast_precision_loss)]
                {
                    queued += due as f64 * per_block;
                }
                if look > 20 {
                    low = low.min(queued);
                }
                // Unity's mixer pulls a DSP buffer (1,024 frames) about every 21 ms: every fifth look
                if look % 5 == 4 {
                    queued = (queued - 1024.0).max(0.0);
                }
            }
            #[allow(clippy::cast_precision_loss)]
            let target_f = target as f64;
            assert!(low >= target_f - 1.0, "×{rate}: the top-up left {low:.0} frames (target {target})");
        }
        assert_eq!(feed_queued(5000, 2.0, 4800), 5000, "over the target: as it is");
        assert_eq!(feed_queued(4000, 1.0, 4800), 4000, "1×: as it is");
        assert_eq!(feed_queued(4000, 2.0, 4800), 3200, "×2: the 800 short counts as 1,600");
        assert_eq!(feed_queued(0, 4.0, 4800), 0);
    }

    /// The frames heard map back onto the mix through each push (a queue filled at several rates): at 1× every played
    /// frame is a mixed frame, so with the stretch bypassed the heard frames are the played ones exactly.
    #[test]
    fn the_heard_frames_follow_the_played_ones_through_the_pushes() {
        let q = running_queue();
        for v in [0.1, 0.2, 0.3, 0.4] {
            q.push(&block(v));
        }
        assert!((q.heard_frames() - 0.0).abs() < 1e-9, "nothing played yet");
        let _ = ask(&q, 2400);
        assert!((q.heard_frames() - 2400.0).abs() < 1e-9, "{}", q.heard_frames());
        let _ = ask(&q, 2000);
        assert!((q.heard_frames() - 4400.0).abs() < 1e-9, "{}", q.heard_frames());
    }

    /// The heard sound's distance behind the mixer: at 1× the queue's frames; stretched at ×2 the queue holds half as
    /// many frames of output for the same mix, so the mix behind is twice the queue (and what the stretch holds).
    #[test]
    fn the_heard_sound_is_the_queue_and_the_stretch_behind_the_mix() {
        let q = running_queue();
        for v in [0.1, 0.2, 0.3, 0.4] {
            q.push(&block(v));
        }
        assert!((q.heard_behind() - 6400.0).abs() < 1e-9, "{}", q.heard_behind());
        let _ = ask(&q, 2400);
        assert!((q.heard_behind() - 4000.0).abs() < 1e-9, "{}", q.heard_behind());
        assert!(AudioQueue::default().heard_behind().abs() < 1e-9, "nothing pushed");
    }

    #[test]
    fn audio_counts_an_underrun_when_the_device_asks_for_more() {
        let q = running_queue();
        for v in [0.1, 0.2, 0.3] {
            q.push(&block(v));
        }
        assert_eq!(ask(&q, 4000).0, 4000);
        // 800 left, 1,000 asked: what is there, then silence, an underrun
        let (n, out) = ask(&q, 1000);
        assert_eq!(n, 800);
        assert_eq!(&out[1598..1600], &[0.3, -0.3]);
        assert!(out[1600..].iter().all(|&s| s == 0.0));
        assert_eq!(q.underruns(), 1);
        // recorded with its time and the game's update, on the queue's clock
        let times = q.underrun_times();
        assert_eq!(times.len(), 1);
        assert!(times[0].0 <= q.clock_ms());
        assert_eq!(q.queued(), 0);
        // then silence until the prefill again, no more underruns
        q.push(&block(0.4));
        assert_eq!(ask(&q, 100).0, 0);
        assert_eq!(ask(&q, 100).0, 0);
        assert_eq!(q.underruns(), 1);
        q.push(&block(0.5));
        q.push(&block(0.6));
        let (n, out) = ask(&q, 100);
        assert_eq!(n, 100);
        assert_eq!(&out[198..], &[0.4, -0.4]);
        assert_eq!(q.stats().pulled, 4900);
    }

    #[test]
    fn audio_device_pulls_keep_the_queue_at_the_feeders_target() {
        // the feeder as ffx-rust runs it (feed_due: blocks while queued <
        // 6,400), Unity's mix in 128-frame chunks (its resampler's): the
        // queue, all our buffering, stays between the target and a block
        // over, with no underrun
        const TARGET: usize = 4800 + 1600;
        let q = running_queue();
        let (mut low, mut high) = (usize::MAX, 0);
        for step in 0..2000 {
            while q.queued() < TARGET {
                q.push(&block(0.5));
            }
            if step > 0 {
                low = low.min(q.queued());
                high = high.max(q.queued());
            }
            // the device takes ~4 ms between two looks of the feeder
            for _ in 0..=step % 2 {
                assert_eq!(ask(&q, 128).0, 128);
            }
        }
        assert_eq!(q.underruns(), 0);
        assert!(low >= TARGET && high < TARGET + 1600, "{low}..{high}");
    }

    #[test]
    fn audio_keeps_half_a_second_dropping_the_oldest() {
        let q = running_queue();
        // 16 blocks: 25,600 frames, one block over
        for i in 0..16u8 {
            q.push(&block(f32::from(i)));
        }
        assert_eq!(q.queued(), AUDIO_MAX_QUEUE);
        assert_eq!(q.stats().dropped, 1600);
        let (n, out) = ask(&q, 2);
        assert_eq!(n, 2);
        assert_eq!(out, [1.0, -1.0, 1.0, -1.0], "block 0 was dropped");
        let (n, out) = ask(&q, AUDIO_MAX_QUEUE - 2);
        assert_eq!(n, AUDIO_MAX_QUEUE - 2);
        assert_eq!(&out[out.len() - 2..], &[15.0, -15.0]);
        assert_eq!(q.underruns(), 0);
    }

    #[test]
    fn audio_attach_and_stop_start_empty() {
        let q = running_queue();
        for v in [0.1, 0.2, 0.3] {
            q.push(&block(v));
        }
        assert_eq!(ask(&q, 100).0, 100);
        // a player attached anew gets no stale tail
        q.attach(true);
        assert_eq!(q.queued(), 0);
        for v in [0.1, 0.2, 0.3] {
            q.push(&block(v));
        }
        assert_eq!(ask(&q, 800).0, 800);
        // the game ends: the queue goes, nothing more comes, and the
        // silence after is no underrun
        q.stop();
        assert!(!q.running());
        assert_eq!(q.queued(), 0);
        q.push(&block(0.4));
        assert_eq!(q.queued(), 0);
        let (n, out) = ask(&q, 800);
        assert_eq!(n, 0);
        assert!(out.iter().all(|&s| s == 0.0));
        assert_eq!(q.underruns(), 0);
    }

    #[test]
    fn bridge_key_and_pad_latches_add_at_most_one_poll_to_first_repeat() {
        const DIK_DOWN: u8 = 0xd0;
        const PAD_DOWN: u16 = 0x0002;

        // 1. KeyLatch: continuous hold delivers down on poll 0 and every subsequent poll (0 extra polls).
        let mut kl = KeyLatch::default();
        kl.set(DIK_DOWN, true);
        assert_eq!(kl.poll()[usize::from(DIK_DOWN)], 0x80, "continuous hold delivers on poll 0");
        assert_eq!(kl.poll()[usize::from(DIK_DOWN)], 0x80, "continuous hold stays down on poll 1");

        // 2. KeyLatch: release+repress between two polls adds at most 1 poll (poll 0 = release, poll 1 = repress).
        kl.set(DIK_DOWN, false);
        kl.set(DIK_DOWN, true);
        assert_eq!(kl.poll()[usize::from(DIK_DOWN)], 0x00, "latched release delivered on poll 0");
        assert_eq!(kl.poll()[usize::from(DIK_DOWN)], 0x80, "new hold delivered on poll 1 (<= 1 poll added)");
        assert_eq!(kl.poll()[usize::from(DIK_DOWN)], 0x80, "hold stays unbroken on poll 2");

        // 3. PadSlot: continuous hold delivers down on poll 0 and every subsequent poll (0 extra polls).
        let mut ps = PadSlot::default();
        let down_pad = Pad {
            buttons: PAD_DOWN,
            ..Pad::default()
        };
        let idle_pad = Pad::default();
        ps.update(1, Some(down_pad));
        let p0 = ps.poll().expect("pad present");
        assert_eq!(u16::from_le_bytes([p0[4], p0[5]]), PAD_DOWN, "pad continuous hold delivers on poll 0");
        let p1 = ps.poll().expect("pad present");
        assert_eq!(u16::from_le_bytes([p1[4], p1[5]]), PAD_DOWN, "pad continuous hold stays down on poll 1");

        // 4. PadSlot: release+repress between two polls adds at most 1 poll.
        ps.update(2, Some(idle_pad));
        ps.update(3, Some(down_pad));
        let p2 = ps.poll().expect("pad present");
        assert_eq!(u16::from_le_bytes([p2[4], p2[5]]), 0, "pad latched release delivered on poll 0");
        let p3 = ps.poll().expect("pad present");
        assert_eq!(u16::from_le_bytes([p3[4], p3[5]]), PAD_DOWN, "pad new hold delivered on poll 1 (<= 1 poll added)");
        let p4 = ps.poll().expect("pad present");
        assert_eq!(u16::from_le_bytes([p4[4], p4[5]]), PAD_DOWN, "pad hold stays unbroken on poll 2");
    }
}

/// The game's mix level (R7: a replaced sound's classic is silent in it):
/// the RMS of each block pushed, the last [`mix_level::KEPT`] kept.
pub mod mix_level {
    use std::collections::VecDeque;
    use std::sync::Mutex;

    /// Blocks kept: half a second (1,600 frames a block at 48 kHz).
    pub const KEPT: usize = 15;

    fn blocks() -> &'static Mutex<VecDeque<f32>> {
        static B: std::sync::OnceLock<Mutex<VecDeque<f32>>> = std::sync::OnceLock::new();
        B.get_or_init(|| Mutex::new(VecDeque::with_capacity(KEPT)))
    }

    /// A block of the mix (interleaved stereo).
    pub fn note(block: &[f32]) {
        if block.is_empty() {
            return;
        }
        let sum: f64 = block.iter().map(|&x| f64::from(x) * f64::from(x)).sum();
        #[allow(clippy::cast_precision_loss, clippy::cast_possible_truncation)] // a level
        let rms = (sum / block.len() as f64).sqrt() as f32;
        if let Ok(mut b) = blocks().lock() {
            if b.len() >= KEPT {
                b.pop_front();
            }
            b.push_back(rms);
        }
    }

    /// The RMS over the blocks kept (0 before any).
    #[must_use]
    #[allow(dead_code)] // Used by the media ABI.
    pub fn level() -> f32 {
        let Ok(b) = blocks().lock() else { return 0.0 };
        if b.is_empty() {
            return 0.0;
        }
        let sq: f32 = b.iter().map(|x| x * x).sum();
        #[allow(clippy::cast_precision_loss)] // at most KEPT
        let n = b.len() as f32;
        (sq / n).sqrt()
    }
}
