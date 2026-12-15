// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane N3 (`host-cost`) and lane B433 (`frame-telemetry`): where the game's
//! main thread spends each frame of `Game_Main`'s loop.
//!
//! One frame of the loop is `PApplication::frame` (`0x00627940`): the frame
//! time, `update`, then `animate` (`FFXApplication_animate` `0x0042f520`: the
//! host's frame boundary, where FFXU's observers run, then the game's update
//! `updateFFX`), then `render` (`FFXApplication_render` `0x0042f930`, the
//! game's draw recording) and the flip (`PRenderer::flip` `0x005b6af0`,
//! which can wait for the render thread). Outside the frame the loop runs
//! the limiter's sleep. Each part is timed here as the wall time between
//! its entry and its return, and the update's part of `animate` as the time
//! inside `updateFFX` (`0x00822840`); `Sg_FrameSync`'s ticks per update
//! (`crate::media::updates()` delta) and `Sg_CanSpeedUp`'s (`0x0081fd30`)
//! answers are counted.
//!
//! Hooks are installed once at boot in [`register`] and gated behind one
//! relaxed atomic flag (`ACTIVE`): when both `FFXU_HOST_COST=1` and live
//! telemetry ([`set_telemetry_enabled`]) are off, each hook returns
//! `next.call` immediately with no timestamping, no mutex, and no ring writes.
//!
//! [`report`] answers the `FFXU_HOST_COST=1` totals since the last report and
//! starts over. [`read_telemetry`] copies rows from the lock-free per-update
//! ring into a caller buffer with zero heap allocation.

use std::cell::Cell;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::{Mutex, OnceLock};
use std::time::Instant;

use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `PApplication::frame(this)`: one frame of the loop.
const APP_FRAME: u32 = 0x0062_7940;
/// `FFXApplication_animate(this)`: the boundary, then the update.
const ANIMATE: u32 = 0x0042_f520;
/// `updateFFX(dt)`: the game's update (its `Sg_MainLoop` calls).
const UPDATE_FFX: u32 = 0x0082_2840;
/// `FFXApplication_render(this)`: the game's draw recording.
const RENDER: u32 = 0x0042_f930;
/// `PRenderer::flip(renderer)`: hands the frame to the render thread.
const FLIP: u32 = 0x005b_6af0;
/// `Sg_CanSpeedUp()`: whether `Sg_FrameSync` may run more than one tick.
const CAN_SPEED_UP: u32 = 0x0081_fd30;

/// The parts timed, in [`Totals::ns`] order.
const PARTS: [&str; 5] = ["frame", "animate", "update", "render", "flip"];
const FRAME: usize = 0;
const ANIMATE_PART: usize = 1;
const UPDATE: usize = 2;
const RENDER_PART: usize = 3;
const FLIP_PART: usize = 4;

/// Capacity of the lock-free per-game-update telemetry ring (power of two: ~17 s at 30 Hz).
pub const TELEMETRY_RING_CAP: usize = 512;
const TELEMETRY_RING_MASK: usize = TELEMETRY_RING_CAP - 1;

/// Bitflags in [`TelemetryRow::flags`].
pub const FLAG_SPEED_UP_REFUSED: u32 = 1 << 0;
pub const FLAG_PAUSED: u32 = 1 << 1;

/// One completed `PApplication::frame` on the game's main thread (80 bytes, C ABI).
#[repr(C)]
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct TelemetryRow {
    /// 1-based monotonic sequence number written by the telemetry ring.
    pub seq: u64,
    /// Monotonic timestamp (ns since telemetry epoch) when `PApplication::frame` returned.
    pub wall_ns: u64,
    /// `PApplication::frame` wall duration (ns).
    pub frame_ns: u64,
    /// `FFXApplication_animate` wall duration (ns; includes host boundary/observers + `updateFFX`).
    pub animate_ns: u64,
    /// `updateFFX` wall duration (ns).
    pub update_ns: u64,
    /// `FFXApplication_render` wall duration (ns).
    pub render_ns: u64,
    /// `PRenderer::flip` wall duration (ns).
    pub flip_ns: u64,
    /// Wall time outside `PApplication::frame` since the previous frame ended (ns: limiter sleep + loop).
    pub sleep_ns: u64,
    /// `Sg_MainLoop` ticks executed during this game update.
    pub ticks: u32,
    /// Running game clock speed * 1000 (e.g. 1000 = 1x, 2000 = 2x, 4000 = 4x).
    pub speed_milli: u32,
    /// `Sg_CanSpeedUp` yes answers during this update.
    pub speed_up_yes: u16,
    /// `Sg_CanSpeedUp` no answers during this update.
    pub speed_up_no: u16,
    /// Bitflags (`FLAG_SPEED_UP_REFUSED`, `FLAG_PAUSED`).
    pub flags: u32,
}

const _: () = assert!(std::mem::size_of::<TelemetryRow>() == 80);

/// `FFXU_HOST_COST=1` mode (env at boot, for `ffxu_host_cost` / `--host-cost`).
static ON: AtomicBool = AtomicBool::new(false);
/// Runtime-toggled per-frame telemetry ring (`ffxu_telemetry_set_enabled`).
static TELEMETRY_ON: AtomicBool = AtomicBool::new(false);
/// Fast-path gate read by every hook: `ON || TELEMETRY_ON`.
static ACTIVE: AtomicBool = AtomicBool::new(false);
/// Bumped when telemetry transitions off -> on so the first frame's `sleep_ns` starts clean.
static TELEMETRY_EPOCH: AtomicU64 = AtomicU64::new(0);
static TELEMETRY_ORIGIN: OnceLock<Instant> = OnceLock::new();

/// Lock-free single-writer multi-reader ring of [`TelemetryRow`]s (seqlock over atomic words; no unsafe).
pub struct TelemetryRing {
    written: AtomicU64,
    slots: Box<[Slot]>,
}

struct Slot {
    version: AtomicU64,
    words: [AtomicU64; 10],
}

impl Slot {
    fn new() -> Self {
        Self {
            version: AtomicU64::new(0),
            words: std::array::from_fn(|_| AtomicU64::new(0)),
        }
    }
}

impl TelemetryRing {
    #[must_use]
    pub fn new() -> Self {
        Self {
            written: AtomicU64::new(0),
            slots: (0..TELEMETRY_RING_CAP).map(|_| Slot::new()).collect(),
        }
    }

    /// Appends one row (single writer: game main thread) with zero locks and zero allocation.
    /// Returns the 1-based monotonic sequence number assigned to the row.
    pub fn push(&self, mut row: TelemetryRow) -> u64 {
        let seq = self.written.load(Ordering::Relaxed).wrapping_add(1);
        row.seq = seq;
        let idx = ((seq - 1) as usize) & TELEMETRY_RING_MASK;
        let slot = &self.slots[idx];
        // Odd version marks an in-progress write; readers skip slots whose version is odd or changes.
        // The Release fence prevents subsequent word stores from reordering before the odd version
        // and pairs with read()'s Acquire fence (C11/Rust fence-fence synchronization).
        slot.version
            .store(seq.wrapping_mul(2).wrapping_sub(1), Ordering::Relaxed);
        std::sync::atomic::fence(Ordering::Release);
        let words = pack_row(&row);
        for (dst, val) in slot.words.iter().zip(words) {
            dst.store(val, Ordering::Relaxed);
        }
        slot.version.store(seq.wrapping_mul(2), Ordering::Release);
        self.written.store(seq, Ordering::Release);
        seq
    }

    /// Copies up to `out.len()` newest rows with `seq > after_seq` into `out` in chronological order.
    #[must_use]
    pub fn read(&self, out: &mut [TelemetryRow], after_seq: u64) -> usize {
        if out.is_empty() {
            return 0;
        }
        let total = self.written.load(Ordering::Acquire);
        if total == 0 || total <= after_seq {
            return 0;
        }
        let oldest_kept = total.saturating_sub(TELEMETRY_RING_CAP as u64) + 1;
        let mut first = after_seq.saturating_add(1).max(oldest_kept);
        let avail = total - first + 1;
        if avail > out.len() as u64 {
            first = total - out.len() as u64 + 1;
        }
        let mut count = 0usize;
        for seq in first..=total {
            let idx = ((seq - 1) as usize) & TELEMETRY_RING_MASK;
            let slot = &self.slots[idx];
            let want_ver = seq.wrapping_mul(2);
            let v1 = slot.version.load(Ordering::Acquire);
            if v1 != want_ver {
                continue;
            }
            let mut words = [0u64; 10];
            for (dst, src) in words.iter_mut().zip(slot.words.iter()) {
                *dst = src.load(Ordering::Relaxed);
            }
            std::sync::atomic::fence(Ordering::Acquire);
            let v2 = slot.version.load(Ordering::Relaxed);
            if v1 != v2 {
                continue;
            }
            out[count] = unpack_row(words);
            count += 1;
            if count == out.len() {
                break;
            }
        }
        count
    }
}

fn pack_row(r: &TelemetryRow) -> [u64; 10] {
    [
        r.seq,
        r.wall_ns,
        r.frame_ns,
        r.animate_ns,
        r.update_ns,
        r.render_ns,
        r.flip_ns,
        r.sleep_ns,
        u64::from(r.ticks) | (u64::from(r.speed_milli) << 32),
        u64::from(r.speed_up_yes) | (u64::from(r.speed_up_no) << 16) | (u64::from(r.flags) << 32),
    ]
}

#[allow(clippy::cast_possible_truncation)] // intentional bitfield unpack
fn unpack_row(w: [u64; 10]) -> TelemetryRow {
    TelemetryRow {
        seq: w[0],
        wall_ns: w[1],
        frame_ns: w[2],
        animate_ns: w[3],
        update_ns: w[4],
        render_ns: w[5],
        flip_ns: w[6],
        sleep_ns: w[7],
        ticks: w[8] as u32,
        speed_milli: (w[8] >> 32) as u32,
        speed_up_yes: w[9] as u16,
        speed_up_no: (w[9] >> 16) as u16,
        flags: (w[9] >> 32) as u32,
    }
}

impl Default for TelemetryRing {
    fn default() -> Self {
        Self::new()
    }
}

static RING: OnceLock<TelemetryRing> = OnceLock::new();

fn ring() -> &'static TelemetryRing {
    RING.get_or_init(TelemetryRing::new)
}

fn sync_active() {
    ACTIVE.store(
        ON.load(Ordering::Relaxed) || TELEMETRY_ON.load(Ordering::Relaxed),
        Ordering::Release,
    );
}

/// Enables or disables live per-update telemetry recording.
pub fn set_telemetry_enabled(on: bool) {
    let was = TELEMETRY_ON.swap(on, Ordering::AcqRel);
    if on && !was {
        let _ = TELEMETRY_ORIGIN.get_or_init(Instant::now);
        let _ = ring();
        TELEMETRY_EPOCH.fetch_add(1, Ordering::AcqRel);
    }
    sync_active();
}

/// Whether live per-update telemetry recording is on.
#[must_use]
pub fn telemetry_enabled() -> bool {
    TELEMETRY_ON.load(Ordering::Relaxed)
}

/// Copies up to `out.len()` newest telemetry rows with `seq > after_seq` in chronological order.
#[must_use]
pub fn read_telemetry(out: &mut [TelemetryRow], after_seq: u64) -> usize {
    ring().read(out, after_seq)
}

thread_local! {
    static ACCUM: Cell<FrameAccum> = const { Cell::new(FrameAccum::new()) };
}

#[derive(Clone, Copy)]
struct FrameAccum {
    epoch: u64,
    in_frame: bool,
    last_frame_end: Option<Instant>,
    animate_ns: u64,
    update_ns: u64,
    render_ns: u64,
    flip_ns: u64,
    pause_ns: u64,
    paused: bool,
    ticks_at_start: u32,
    speed_up_yes: u16,
    speed_up_no: u16,
}

impl FrameAccum {
    const fn new() -> Self {
        Self {
            epoch: 0,
            in_frame: false,
            last_frame_end: None,
            animate_ns: 0,
            update_ns: 0,
            render_ns: 0,
            flip_ns: 0,
            pause_ns: 0,
            paused: false,
            ticks_at_start: 0,
            speed_up_yes: 0,
            speed_up_no: 0,
        }
    }
}

/// Records wall time the game thread spent parked in FFXU's pause boundary during the current frame,
/// so unpausing does not produce a false multi-second spike in telemetry.
pub fn note_pause_hold(ns: u64) {
    if !ACTIVE.load(Ordering::Relaxed) {
        return;
    }
    ACCUM.with(|cell| {
        let mut a = cell.get();
        if a.in_frame {
            a.pause_ns = a.pause_ns.saturating_add(ns);
            a.paused = true;
            cell.set(a);
        }
    });
}

/// Whether either `FFXU_HOST_COST=1` or live telemetry recording is active.
#[cfg(test)]
#[must_use]
pub fn active() -> bool {
    ACTIVE.load(Ordering::Relaxed)
}

/// What the main thread spent since the last [`report`].
#[derive(Debug, Clone, PartialEq)]
pub struct Totals {
    /// Nanoseconds in each of [`PARTS`].
    pub ns: [u64; 5],
    /// How many times each part ran.
    pub calls: [u64; 5],
    /// The longest of each, nanoseconds.
    pub max: [u64; 5],
    /// `Sg_CanSpeedUp`'s answers: (yes, no).
    pub speed_up: (u64, u64),
    /// The main thread's CPU time over the window (nanoseconds; 0 off Linux).
    pub cpu_ns: u64,
    /// The window's wall time, nanoseconds.
    pub wall_ns: u64,
}

struct Window {
    totals: Totals,
    since: Option<Instant>,
    cpu_at: u64,
}

static WINDOW: Mutex<Window> = Mutex::new(Window {
    totals: Totals {
        ns: [0; 5],
        calls: [0; 5],
        max: [0; 5],
        speed_up: (0, 0),
        cpu_ns: 0,
        wall_ns: 0,
    },
    since: None,
    cpu_at: 0,
});

/// The main thread's CPU time (Linux), read by the game thread at each frame.
static MAIN_CPU_NS: AtomicU64 = AtomicU64::new(0);

/// Whether the measurement is on (the environment asked for it at start).
#[must_use]
pub fn enabled() -> bool {
    ON.load(Ordering::Relaxed)
}

/// Chains the six main-loop functions at boot (before `ffx_host::boot_opts`).
/// Always installed so live frame telemetry can be toggled at run time without restarting;
/// when both `FFXU_HOST_COST=1` and telemetry are off, each hook takes one relaxed atomic
/// load and immediately calls `next.call`.
pub fn register(table: &mut Table) {
    let env_on = std::env::var_os("FFXU_HOST_COST").is_some_and(|v| v == "1");
    ON.store(env_on, Ordering::Relaxed);
    if env_on {
        let _ = TELEMETRY_ORIGIN.get_or_init(Instant::now);
        let _ = ring();
    }
    sync_active();
    assert!(table.chain(APP_FRAME, Link::Rust(frame)));
    assert!(table.chain(ANIMATE, Link::Rust(animate)));
    assert!(table.chain(UPDATE_FFX, Link::Rust(update)));
    assert!(table.chain(RENDER, Link::Rust(render)));
    assert!(table.chain(FLIP, Link::Rust(flip)));
    assert!(table.chain(CAN_SPEED_UP, Link::Rust(can_speed_up)));
}

/// Adds one call of `part` that took `ns` to the `FFXU_HOST_COST=1` window.
fn add(part: usize, ns: u64) {
    let Ok(mut w) = WINDOW.lock() else { return };
    let t = &mut w.totals;
    t.ns[part] += ns;
    t.calls[part] += 1;
    t.max[part] = t.max[part].max(ns);
}

/// Runs the rest of the chain, timing it as `part` (main thread only, when active).
fn timed(part: usize, e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ACTIVE.load(Ordering::Relaxed) || !e.is_main() {
        return next.call(e, args);
    }
    let t = Instant::now();
    let r = next.call(e, args);
    #[allow(clippy::cast_possible_truncation)] // far below 2^64 ns
    let ns = t.elapsed().as_nanos() as u64;
    if ON.load(Ordering::Relaxed) {
        add(part, ns);
    }
    if TELEMETRY_ON.load(Ordering::Relaxed) {
        ACCUM.with(|cell| {
            let mut a = cell.get();
            if a.in_frame {
                match part {
                    ANIMATE_PART => a.animate_ns = a.animate_ns.saturating_add(ns),
                    UPDATE => a.update_ns = a.update_ns.saturating_add(ns),
                    RENDER_PART => a.render_ns = a.render_ns.saturating_add(ns),
                    FLIP_PART => a.flip_ns = a.flip_ns.saturating_add(ns),
                    _ => {}
                }
                cell.set(a);
            }
        });
    }
    r
}

#[derive(Clone, Copy)]
struct FrameBegin {
    now: Instant,
    sleep_ns: u64,
    epoch: u64,
}

fn begin_telemetry_frame(now: Instant) -> Option<FrameBegin> {
    if !TELEMETRY_ON.load(Ordering::Relaxed) {
        return None;
    }
    let epoch = TELEMETRY_EPOCH.load(Ordering::Acquire);
    let sleep_ns = ACCUM.with(|cell| {
        let mut a = cell.get();
        if a.epoch != epoch {
            a.epoch = epoch;
            a.last_frame_end = None;
        }
        #[allow(clippy::cast_possible_truncation)]
        let sleep = a
            .last_frame_end
            .map_or(0, |prev| now.saturating_duration_since(prev).as_nanos() as u64);
        a.in_frame = true;
        a.animate_ns = 0;
        a.update_ns = 0;
        a.render_ns = 0;
        a.flip_ns = 0;
        a.pause_ns = 0;
        a.paused = false;
        a.ticks_at_start = crate::media::updates();
        a.speed_up_yes = 0;
        a.speed_up_no = 0;
        cell.set(a);
        sleep
    });
    Some(FrameBegin {
        now,
        sleep_ns,
        epoch,
    })
}

fn finish_telemetry_frame(ring_ref: &TelemetryRing, begin: FrameBegin, end: Instant, speed: f64) -> bool {
    let still_same_epoch = TELEMETRY_ON.load(Ordering::Acquire)
        && TELEMETRY_EPOCH.load(Ordering::Acquire) == begin.epoch;
    if !still_same_epoch {
        ACCUM.with(|cell| {
            let mut a = cell.get();
            a.in_frame = false;
            a.last_frame_end = None;
            cell.set(a);
        });
        return false;
    }
    #[allow(clippy::cast_possible_truncation)] // far below 2^64 ns
    let raw_frame_ns = end.saturating_duration_since(begin.now).as_nanos() as u64;
    let snap = ACCUM.with(|cell| {
        let mut a = cell.get();
        a.in_frame = false;
        a.last_frame_end = Some(end);
        cell.set(a);
        a
    });
    let origin = *TELEMETRY_ORIGIN.get_or_init(|| end);
    #[allow(clippy::cast_possible_truncation)]
    let wall_ns = end.saturating_duration_since(origin).as_nanos() as u64;
    let frame_ns = raw_frame_ns.saturating_sub(snap.pause_ns);
    let animate_ns = snap.animate_ns.saturating_sub(snap.pause_ns);
    let ticks = crate::media::updates().wrapping_sub(snap.ticks_at_start);
    #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
    let speed_milli = (speed.clamp(0.0, 100.0) * 1000.0).round() as u32;
    let mut flags = 0u32;
    if snap.speed_up_no > 0 {
        flags |= FLAG_SPEED_UP_REFUSED;
    }
    if snap.paused || speed_milli == 0 {
        flags |= FLAG_PAUSED;
    }
    ring_ref.push(TelemetryRow {
        seq: 0,
        wall_ns,
        frame_ns,
        animate_ns,
        update_ns: snap.update_ns,
        render_ns: snap.render_ns,
        flip_ns: snap.flip_ns,
        sleep_ns: begin.sleep_ns,
        ticks,
        speed_milli,
        speed_up_yes: snap.speed_up_yes,
        speed_up_no: snap.speed_up_no,
        flags,
    });
    true
}

fn frame(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ACTIVE.load(Ordering::Relaxed) || !e.is_main() {
        return next.call(e, args);
    }
    let now = Instant::now();
    let begin = begin_telemetry_frame(now);

    let r = next.call(e, args);
    let end = Instant::now();
    #[allow(clippy::cast_possible_truncation)] // far below 2^64 ns
    let raw_frame_ns = end.saturating_duration_since(now).as_nanos() as u64;

    if ON.load(Ordering::Relaxed) {
        add(FRAME, raw_frame_ns);
        if let Some(cpu) = thread_cpu_ns() {
            MAIN_CPU_NS.store(cpu, Ordering::Relaxed);
        }
    }

    if let Some(begin) = begin {
        let _ = finish_telemetry_frame(ring(), begin, end, e.shared().clock.speed());
    }
    r
}

fn animate(e: &mut Exec, args: &Args, next: Next) -> Ret {
    timed(ANIMATE_PART, e, args, next)
}

fn update(e: &mut Exec, args: &Args, next: Next) -> Ret {
    timed(UPDATE, e, args, next)
}

fn render(e: &mut Exec, args: &Args, next: Next) -> Ret {
    timed(RENDER_PART, e, args, next)
}

fn flip(e: &mut Exec, args: &Args, next: Next) -> Ret {
    timed(FLIP_PART, e, args, next)
}

fn can_speed_up(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ACTIVE.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    let r = next.call(e, args);
    if ON.load(Ordering::Relaxed)
        && let Ok(mut w) = WINDOW.lock()
    {
        if r.eax != 0 {
            w.totals.speed_up.0 += 1;
        } else {
            w.totals.speed_up.1 += 1;
        }
    }
    if TELEMETRY_ON.load(Ordering::Relaxed) && e.is_main() {
        ACCUM.with(|cell| {
            let mut a = cell.get();
            if a.in_frame {
                if r.eax != 0 {
                    a.speed_up_yes = a.speed_up_yes.saturating_add(1);
                } else {
                    a.speed_up_no = a.speed_up_no.saturating_add(1);
                }
                cell.set(a);
            }
        });
    }
    r
}

/// The calling thread's CPU time, nanoseconds (Linux).
#[cfg(target_os = "linux")]
fn thread_cpu_ns() -> Option<u64> {
    let mut t = libc::timespec {
        tv_sec: 0,
        tv_nsec: 0,
    };
    // SAFETY: a plain system call into a local.
    let ok = unsafe { libc::clock_gettime(libc::CLOCK_THREAD_CPUTIME_ID, &raw mut t) } == 0;
    #[allow(clippy::cast_sign_loss)] // non-negative times
    ok.then(|| t.tv_sec as u64 * 1_000_000_000 + t.tv_nsec as u64)
}

#[cfg(not(target_os = "linux"))]
fn thread_cpu_ns() -> Option<u64> {
    None
}

/// The totals since the last call, then a new window (the first call only
/// opens one). `None` while the measurement is off.
#[must_use]
pub fn take() -> Option<Totals> {
    if !enabled() {
        return None;
    }
    let now = Instant::now();
    let cpu = MAIN_CPU_NS.load(Ordering::Relaxed);
    let mut w = WINDOW.lock().ok()?;
    let mut t = std::mem::replace(
        &mut w.totals,
        Totals {
            ns: [0; 5],
            calls: [0; 5],
            max: [0; 5],
            speed_up: (0, 0),
            cpu_ns: 0,
            wall_ns: 0,
        },
    );
    #[allow(clippy::cast_possible_truncation)] // far below 2^64 ns
    {
        t.wall_ns = w.since.map_or(0, |s| now.duration_since(s).as_nanos() as u64);
    }
    t.cpu_ns = cpu.saturating_sub(w.cpu_at);
    w.since = Some(now);
    w.cpu_at = cpu;
    Some(t)
}

/// [`take`] as one line of `key value` pairs: per part its mean and longest
/// ms and calls (`frame_ms`, `frame_max`, `frames`, ...), the time outside
/// the frame (`outside_ms` per frame: the limiter's sleep and the loop's
/// own work), the main thread's CPU per frame, and `Sg_CanSpeedUp`'s
/// answers. Empty while the measurement is off.
#[must_use]
pub fn report() -> String {
    take().map_or_else(String::new, |t| line(&t))
}

#[allow(clippy::cast_precision_loss)] // counts and ns far below 2^52
fn line(t: &Totals) -> String {
    let ms = |ns: u64| ns as f64 / 1e6;
    let mut out = String::new();
    for (i, name) in PARTS.iter().enumerate() {
        let n = t.calls[i];
        let mean = if n == 0 { 0.0 } else { ms(t.ns[i]) / n as f64 };
        out.push_str(&format!(
            "{name}s {n} {name}_ms {mean:.3} {name}_max {:.3} ",
            ms(t.max[i])
        ));
    }
    let frames = t.calls[FRAME];
    let per = |ns: u64| {
        if frames == 0 {
            0.0
        } else {
            ms(ns) / frames as f64
        }
    };
    let outside = t.wall_ns.saturating_sub(t.ns[FRAME]);
    out.push_str(&format!(
        "wall_ms {:.0} outside_ms {:.3} cpu_ms {:.3} speed_up_yes {} speed_up_no {}",
        ms(t.wall_ns),
        per(outside),
        per(t.cpu_ns),
        t.speed_up.0,
        t.speed_up.1
    ));
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_line_gives_each_part_per_call_and_the_time_outside_per_frame() {
        let t = Totals {
            ns: [60_000_000, 30_000_000, 20_000_000, 10_000_000, 5_000_000],
            calls: [2, 2, 2, 2, 2],
            max: [40_000_000, 20_000_000, 15_000_000, 6_000_000, 3_000_000],
            speed_up: (1, 3),
            cpu_ns: 50_000_000,
            wall_ns: 100_000_000,
        };
        let l = line(&t);
        assert!(l.starts_with("frames 2 frame_ms 30.000 frame_max 40.000 "), "{l}");
        assert!(l.contains("updates 2 update_ms 10.000 update_max 15.000"), "{l}");
        assert!(l.contains("flips 2 flip_ms 2.500 flip_max 3.000"), "{l}");
        // 100 ms of wall time, 60 in the frames: 20 ms a frame outside
        assert!(l.contains("outside_ms 20.000 cpu_ms 25.000"), "{l}");
        assert!(l.ends_with("speed_up_yes 1 speed_up_no 3"), "{l}");
    }

    #[test]
    fn a_frame_without_frames_divides_by_nothing() {
        let t = Totals {
            ns: [0; 5],
            calls: [0; 5],
            max: [0; 5],
            speed_up: (0, 0),
            cpu_ns: 0,
            wall_ns: 1_000_000,
        };
        let l = line(&t);
        assert!(l.contains("frame_ms 0.000"), "{l}");
        assert!(l.contains("outside_ms 0.000 cpu_ms 0.000"), "{l}");
    }

    #[test]
    fn off_it_reports_nothing() {
        // the tests never set FFXU_HOST_COST, so nothing is hooked
        if !enabled() {
            assert_eq!(report(), "");
        }
    }

    #[test]
    fn telemetry_row_layout_is_80_bytes() {
        assert_eq!(std::mem::size_of::<TelemetryRow>(), 80);
    }

    #[test]
    fn ring_wraps_and_returns_newest_chronologically() {
        let r = TelemetryRing::new();
        let total = TELEMETRY_RING_CAP + 37;
        for i in 1..=total as u64 {
            let seq = r.push(TelemetryRow {
                wall_ns: i * 33_000_000,
                frame_ns: i * 1_000,
                animate_ns: i * 600,
                update_ns: i * 500,
                render_ns: i * 300,
                flip_ns: i * 10,
                sleep_ns: i * 200,
                ticks: (i % 4) as u32,
                speed_milli: 1000,
                speed_up_yes: 1,
                speed_up_no: (i % 2) as u16,
                flags: if i % 2 == 1 { FLAG_SPEED_UP_REFUSED } else { 0 },
                ..Default::default()
            });
            assert_eq!(seq, i);
        }
        let mut out = vec![TelemetryRow::default(); TELEMETRY_RING_CAP + 10];
        let n = r.read(&mut out, 0);
        assert_eq!(n, TELEMETRY_RING_CAP);
        let first_expected = (total - TELEMETRY_RING_CAP + 1) as u64;
        assert_eq!(out[0].seq, first_expected);
        assert_eq!(out[n - 1].seq, total as u64);
        for (idx, row) in out[..n].iter().enumerate() {
            let expected = first_expected + idx as u64;
            assert_eq!(row.seq, expected);
            assert_eq!(row.frame_ns, expected * 1_000);
            assert_eq!(row.update_ns, expected * 500);
            assert_eq!(row.render_ns, expected * 300);
            assert_eq!(row.ticks, (expected % 4) as u32);
            assert_eq!(row.speed_up_no, (expected % 2) as u16);
        }
        // Small buffer returns newest N rows chronologically.
        let mut small = vec![TelemetryRow::default(); 5];
        let m = r.read(&mut small, 0);
        assert_eq!(m, 5);
        assert_eq!(small[0].seq, total as u64 - 4);
        assert_eq!(small[4].seq, total as u64);
    }

    #[test]
    fn ring_reads_only_rows_after_seq() {
        let r = TelemetryRing::new();
        for i in 1..=10u64 {
            r.push(TelemetryRow {
                frame_ns: i * 100,
                ..Default::default()
            });
        }
        let mut out = vec![TelemetryRow::default(); 16];
        let n = r.read(&mut out, 4);
        assert_eq!(n, 6);
        assert_eq!(out[0].seq, 5);
        assert_eq!(out[5].seq, 10);
        assert_eq!(r.read(&mut out, 10), 0);
        for i in 11..=15u64 {
            r.push(TelemetryRow {
                frame_ns: i * 100,
                ..Default::default()
            });
        }
        let n2 = r.read(&mut out, 10);
        assert_eq!(n2, 5);
        assert_eq!(out[0].seq, 11);
        assert_eq!(out[4].seq, 15);
    }

    #[test]
    fn ring_concurrent_reads_never_see_torn_rows() {
        use std::sync::Arc;
        let r = Arc::new(TelemetryRing::new());
        let done = Arc::new(AtomicBool::new(false));
        let rw = Arc::clone(&r);
        let dw = Arc::clone(&done);
        let writer = std::thread::spawn(move || {
            for i in 1..=4000u64 {
                rw.push(TelemetryRow {
                    wall_ns: i * 11,
                    frame_ns: i * 1000,
                    animate_ns: i * 600,
                    update_ns: i * 500,
                    render_ns: i * 300,
                    flip_ns: i * 7,
                    sleep_ns: i * 13,
                    ticks: (i % 7) as u32,
                    speed_milli: 1000 + (i % 4) as u32 * 1000,
                    speed_up_yes: (i % 3) as u16,
                    speed_up_no: (i % 2) as u16,
                    flags: (i % 4) as u32,
                    ..Default::default()
                });
            }
            dw.store(true, Ordering::Release);
        });
        let mut buf = vec![TelemetryRow::default(); 64];
        let mut checked = 0usize;
        let mut last_seq = 0u64;
        loop {
            let n = r.read(&mut buf, last_seq);
            for row in &buf[..n] {
                assert!(row.seq > last_seq);
                assert_eq!(row.wall_ns, row.seq * 11);
                assert_eq!(row.frame_ns, row.seq * 1000);
                assert_eq!(row.animate_ns, row.seq * 600);
                assert_eq!(row.update_ns, row.seq * 500);
                assert_eq!(row.render_ns, row.seq * 300);
                assert_eq!(row.flip_ns, row.seq * 7);
                assert_eq!(row.sleep_ns, row.seq * 13);
                assert_eq!(row.ticks, (row.seq % 7) as u32);
                assert_eq!(row.speed_milli, 1000 + (row.seq % 4) as u32 * 1000);
                assert_eq!(row.speed_up_yes, (row.seq % 3) as u16);
                assert_eq!(row.speed_up_no, (row.seq % 2) as u16);
                assert_eq!(row.flags, (row.seq % 4) as u32);
                last_seq = row.seq;
                checked += 1;
            }
            if done.load(Ordering::Acquire) {
                break;
            }
        }
        writer.join().unwrap();
        assert!(checked > 0);
    }

    #[test]
    fn telemetry_toggle_gates_active_flag_and_leaves_host_cost_off() {
        set_telemetry_enabled(false);
        assert!(!telemetry_enabled());
        if !enabled() {
            assert!(!active());
        }
        set_telemetry_enabled(true);
        assert!(telemetry_enabled());
        assert!(active());
        // Enabling telemetry never turns on the legacy FFXU_HOST_COST=1 window.
        if !enabled() {
            assert_eq!(report(), "");
        }
        set_telemetry_enabled(false);
        assert!(!telemetry_enabled());
        if !enabled() {
            assert!(!active());
        }
    }

    #[test]
    fn mid_frame_disable_drops_partial_row_and_does_not_leak_in_frame() {
        let test_ring = TelemetryRing::new();
        set_telemetry_enabled(true);
        let t0 = Instant::now();
        let begin = begin_telemetry_frame(t0);
        assert!(begin.is_some());

        // Simulate telemetry disabled while parked at frame boundary: note_pause_hold returns early.
        set_telemetry_enabled(false);
        note_pause_hold(5_000_000_000);

        let pushed = finish_telemetry_frame(
            &test_ring,
            begin.unwrap(),
            t0 + std::time::Duration::from_secs(5),
            1.0,
        );
        assert!(!pushed, "mid-frame disable must discard the partial/un-discounted row");
        let mut out = [TelemetryRow::default(); 4];
        assert_eq!(test_ring.read(&mut out, 0), 0);
        assert!(!ACCUM.with(|c| c.get().in_frame), "in_frame must be cleared on discard");

        // Rapid off->on toggle mid-frame (epoch bumped) must also discard the partial row.
        set_telemetry_enabled(true);
        let begin2 = begin_telemetry_frame(t0).expect("telemetry active");
        set_telemetry_enabled(false);
        set_telemetry_enabled(true);
        let pushed2 = finish_telemetry_frame(
            &test_ring,
            begin2,
            t0 + std::time::Duration::from_millis(16),
            1.0,
        );
        set_telemetry_enabled(false);
        assert!(!pushed2, "mid-frame epoch restart must discard the partial row");
        assert_eq!(test_ring.read(&mut out, 0), 0);
    }

    #[test]
    fn pause_hold_subtraction_never_underflows_and_sets_paused_flag() {
        let test_ring = TelemetryRing::new();
        set_telemetry_enabled(true);
        let t0 = Instant::now();
        let begin = begin_telemetry_frame(t0).expect("telemetry active");
        // Pause hold larger than raw frame duration must clamp to 0 (never negative/wrap).
        note_pause_hold(10_000_000_000);
        let pushed = finish_telemetry_frame(
            &test_ring,
            begin,
            t0 + std::time::Duration::from_millis(20),
            1.0,
        );
        set_telemetry_enabled(false);
        assert!(pushed);
        let mut out = [TelemetryRow::default(); 4];
        assert_eq!(test_ring.read(&mut out, 0), 1);
        assert_eq!(out[0].frame_ns, 0);
        assert_eq!(out[0].animate_ns, 0);
        assert_ne!(out[0].flags & FLAG_PAUSED, 0);
    }
}
