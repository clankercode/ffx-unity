// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane N3 (`host-cost`): where the game's main thread spends a frame of
//! `Game_Main`'s loop, for the measurement that finds what makes a game
//! update slow. A diagnostic only: nothing is hooked unless the process
//! starts with `FFXU_HOST_COST=1` (Unity's `--host-cost`).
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
//! and `Sg_CanSpeedUp`'s (`0x0081fd30`) answers are counted.
//!
//! [`report`] answers the totals since the last report and starts over.

use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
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

static ON: AtomicBool = AtomicBool::new(false);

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

/// Hooks the parts when `FFXU_HOST_COST=1` (before the boot; `table` is the
/// game's function table).
pub fn register(table: &mut Table) {
    if std::env::var_os("FFXU_HOST_COST").is_none_or(|v| v != "1") {
        return;
    }
    ON.store(true, Ordering::Relaxed);
    assert!(table.chain(APP_FRAME, Link::Rust(frame)));
    assert!(table.chain(ANIMATE, Link::Rust(animate)));
    assert!(table.chain(UPDATE_FFX, Link::Rust(update)));
    assert!(table.chain(RENDER, Link::Rust(render)));
    assert!(table.chain(FLIP, Link::Rust(flip)));
    assert!(table.chain(CAN_SPEED_UP, Link::Rust(can_speed_up)));
}

/// Adds one call of `part` that took `ns`.
fn add(part: usize, ns: u64) {
    let Ok(mut w) = WINDOW.lock() else { return };
    let t = &mut w.totals;
    t.ns[part] += ns;
    t.calls[part] += 1;
    t.max[part] = t.max[part].max(ns);
}

/// Runs the rest of the chain, timing it as `part` (main thread only).
fn timed(part: usize, e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !e.is_main() {
        return next.call(e, args);
    }
    let t = Instant::now();
    let r = next.call(e, args);
    #[allow(clippy::cast_possible_truncation)] // far below 2^64 ns
    add(part, t.elapsed().as_nanos() as u64);
    r
}

fn frame(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let r = timed(FRAME, e, args, next);
    if e.is_main()
        && let Some(cpu) = thread_cpu_ns()
    {
        MAIN_CPU_NS.store(cpu, Ordering::Relaxed);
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
    let r = next.call(e, args);
    if let Ok(mut w) = WINDOW.lock() {
        if r.eax != 0 {
            w.totals.speed_up.0 += 1;
        } else {
            w.totals.speed_up.1 += 1;
        }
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
}
