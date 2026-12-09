// SPDX-License-Identifier: MIT OR Apache-2.0
// Adapted from gd-ffx; see THIRD-PARTY-NOTICES.md.

//! The game-state API's snapshots on Unity's side: ffx-rust hands one to
//! the observer after every update (on the game's main thread,
//! `ffx_host::observe`); the newest two are kept here with the time the
//! newest came, and Unity's frames interpolate between them (C#:
//! `GdFfx.GameStateView`). Rendering runs one update behind the game, as
//! interpolation needs.

use std::sync::{Arc, Mutex, OnceLock};
use std::time::Instant;

use ffx_state::Snapshot;

use crate::message_text::{FrameText, TextCache};

/// The game's pace: 30 updates a second.
pub const UPDATE: f64 = 1.0 / 30.0;

struct Frame {
    snapshot: Arc<Snapshot>,
    text: FrameText,
    bytes: OnceLock<Arc<Vec<u8>>>,
}

impl Frame {
    fn encoded(&self) -> Arc<Vec<u8>> {
        Arc::clone(self.bytes.get_or_init(|| Arc::new(self.snapshot.encode())))
    }
}

/// Robust snapshot-arrival interval estimator (lane B195, cutscene-smooth).
///
/// Replaces the old `0.9 / 0.1` EMA, which let a single 200-500 ms cutscene
/// character-load hitch (`TkCh_Allocate2` / `Ch_ReadSync`) inflate `interval`
/// for 30+ normal updates afterward (causing `Alpha` to crawl 0..0.3 and snap
/// forward on every snapshot) and lagged 20+ updates behind speed switches.
///
/// Keeps a 5-sample sliding window and computes an outlier-resistant trimmed
/// mean (or exact median when two samples are outliers): immune to single and
/// double hitch spikes, smooth on normal host jitter, and locks onto a new
/// cadence (speed switch or scene complexity change) within 3-4 updates.
#[derive(Default)]
struct IntervalTracker {
    samples: [f64; 5],
    len: usize,
    next: usize,
    current: f64,
}

impl IntervalTracker {
    fn reset(&mut self) {
        self.len = 0;
        self.next = 0;
        self.current = 0.0;
    }

    fn push(&mut self, raw_dt: f64) -> f64 {
        let dt = raw_dt.clamp(0.001, 0.5);
        self.samples[self.next] = dt;
        self.next = (self.next + 1) % self.samples.len();
        if self.len < self.samples.len() {
            self.len += 1;
        }
        let mut sorted = [0.0f64; 5];
        sorted[..self.len].copy_from_slice(&self.samples[..self.len]);
        sorted[..self.len].sort_by(f64::total_cmp);
        self.current = match self.len {
            0 => UPDATE,
            1 => sorted[0],
            2 => {
                if sorted[1] > 2.5 * sorted[0] {
                    sorted[0]
                } else {
                    (sorted[0] + sorted[1]) * 0.5
                }
            }
            3 => sorted[1],
            4 => {
                if sorted[2] > 2.5 * sorted[1] {
                    sorted[1]
                } else {
                    (sorted[1] + sorted[2]) * 0.5
                }
            }
            _ => {
                if sorted[3] > 2.5 * sorted[2] || sorted[2] > 2.5 * sorted[1] {
                    sorted[2]
                } else {
                    (sorted[1] + sorted[2] + sorted[3]) / 3.0
                }
            }
        };
        self.current
    }

    fn value(&self) -> f64 {
        if self.current > 0.0 {
            self.current
        } else {
            UPDATE
        }
    }
}

#[derive(Default)]
struct Pair {
    previous: Option<Arc<Frame>>,
    current: Option<Arc<Frame>>,
    /// When `current` came.
    at: Option<Instant>,
    /// The time between recent updates (outlier-resistant), seconds.
    interval: IntervalTracker,
}

/// Snapshots' game ticks kept ([`Snapshots::ticks`]): more than Unity's frame can be behind.
const TICK_MARKS: usize = 16;

/// The newest two snapshots.
#[derive(Default)]
pub struct Snapshots {
    pair: Mutex<Pair>,
    /// The last snapshots' (update, game ticks when it came), in a ring at `ticks_at` (diagnostics).
    ticks: Mutex<([(u32, u32); TICK_MARKS], usize)>,
}

impl Snapshots {
    /// A new snapshot came (the game's main thread: only stores it).
    pub fn push(&self, s: &Arc<Snapshot>, text: FrameText) {
        let now = Instant::now();
        if let Ok(mut t) = self.ticks.lock() {
            let at = t.1;
            t.0[at] = (s.update, crate::media::updates());
            t.1 = (at + 1) % TICK_MARKS;
        }
        let Ok(mut p) = self.pair.lock() else { return };
        let level_changed = p
            .current
            .as_ref()
            .is_some_and(|c| c.snapshot.world.level != s.world.level);
        if level_changed {
            p.interval.reset();
        } else if let Some(at) = p.at {
            let dt = now.duration_since(at).as_secs_f64();
            p.interval.push(dt);
        }
        p.previous = p.current.take();
        p.current = Some(Arc::new(Frame {
            snapshot: Arc::clone(s),
            text,
            bytes: OnceLock::new(),
        }));
        p.at = Some(now);
    }

    /// The last snapshots' update numbers with the game's ticks (`Sg_MainLoop` calls, 30 a second at 1×) when each
    /// came, oldest first. A snapshot's `update` counts the host's frames, which run one or more ticks each: the drawn
    /// game time is the ticks, interpolated between the two snapshots drawn (B18's sync check).
    #[must_use]
    pub fn ticks(&self) -> Vec<(u32, u32)> {
        let Ok(t) = self.ticks.lock() else { return Vec::new() };
        (0..TICK_MARKS).map(|k| t.0[(t.1 + k) % TICK_MARKS]).filter(|m| *m != (0, 0)).collect()
    }

    /// The newest update number, or -1 before the first snapshot.
    #[must_use]
    pub fn update(&self) -> i64 {
        self.pair
            .lock()
            .ok()
            .and_then(|p| p.current.as_ref().map(|s| i64::from(s.snapshot.update)))
            .unwrap_or(-1)
    }

    /// The two encoded, with their timing.
    #[must_use]
    pub fn encoded(&self) -> Encoded {
        let (previous, current, age, interval) = {
            let Ok(p) = self.pair.lock() else {
                return Encoded {
                    previous: None,
                    current: None,
                    current_state: None,
                    text: FrameText::default(),
                    age: 0.0,
                    interval: UPDATE,
                };
            };
            (
                p.previous.clone(),
                p.current.clone(),
                p.at.map_or(0.0, |t| t.elapsed().as_secs_f64()),
                p.interval.value(),
            )
        };
        // The game thread can publish while Unity encodes. A frame retains
        // its cache even when it moves from current to previous.
        Encoded {
            previous: previous.as_deref().map(Frame::encoded),
            current: current.as_deref().map(Frame::encoded),
            current_state: current.as_ref().map(|f| Arc::clone(&f.snapshot)),
            text: current.map_or_else(FrameText::default, |f| f.text.clone()),
            age,
            interval,
        }
    }
}

/// The newest two snapshots encoded ([`Snapshots::encoded`]).
#[derive(Debug, Clone)]
pub struct Encoded {
    /// The one before the newest.
    pub previous: Option<Arc<Vec<u8>>>,
    /// The newest.
    pub current: Option<Arc<Vec<u8>>>,
    pub(crate) current_state: Option<Arc<Snapshot>>,
    pub(crate) text: FrameText,
    /// Seconds since the newest came.
    pub age: f64,
    /// Seconds between updates (smoothed).
    pub interval: f64,
}

/// The process's snapshots (one game per process).
pub fn global() -> &'static Arc<Snapshots> {
    static S: OnceLock<Arc<Snapshots>> = OnceLock::new();
    S.get_or_init(Arc::default)
}

/// Registers the observer that feeds [`global`] on the game `shared` (the
/// boot's, before its entry runs).
pub fn observe(shared: &ffx_host::exec::Shared) {
    let s = Arc::clone(global());
    let weak = Arc::downgrade(shared.arena());
    let cache = Mutex::new(TextCache::default());
    let profile = std::env::var_os("FFXU_TEXT_PROFILE").is_some();
    let totals = Mutex::new([(0u32, 0u128); 2]);
    shared.observers.add(Arc::new(move |snap| {
        let start = profile.then(Instant::now);
        let has_windows = !snap.messages.is_empty();
        if !has_windows && !snap.world.battle {
            s.push(snap, FrameText::default());
        } else if let Some(arena) = weak.upgrade() {
            let read = |at, out: &mut [u8]| {
                if !arena.is_mapped(at, out.len()) {
                    return false;
                }
                arena.read_bytes(at, out);
                true
            };
            let mut cache = cache
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            let text = crate::message_text::capture(&read, snap, &mut cache);
            s.push(snap, text);
        }
        if let Some(start) = start {
            let nanos = start.elapsed().as_nanos();
            if let Ok(mut values) = totals.lock() {
                let (count, total) = &mut values[usize::from(has_windows)];
                *count += 1;
                *total += nanos;
                if *count % 30 == 0 {
                    eprintln!(
                        "FFXU text observer: windows={has_windows} updates={count} mean_ns={}",
                        *total / u128::from(*count)
                    );
                }
            }
        }
    }));
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Each snapshot is kept with the game's ticks when it came (a host frame runs one or more ticks), newest last.
    #[test]
    fn each_snapshot_keeps_the_games_ticks_when_it_came() {
        let s = Snapshots::default();
        assert!(s.ticks().is_empty());
        for u in 1..=20u32 {
            s.push(&Arc::new(Snapshot { update: u, ..Snapshot::default() }), FrameText::default());
        }
        let t = s.ticks();
        assert_eq!(t.len(), TICK_MARKS, "the last {TICK_MARKS} only");
        assert_eq!(t.first().map(|m| m.0), Some(20 - TICK_MARKS as u32 + 1));
        assert_eq!(t.last().map(|m| m.0), Some(20), "oldest first");
        assert!(t.windows(2).all(|w| w[1].1 >= w[0].1), "ticks never go back");
    }

    #[test]
    fn the_newest_two_with_their_encoding() {
        let s = Snapshots::default();
        assert_eq!(s.update(), -1);
        for u in 1..=3 {
            s.push(
                &Arc::new(Snapshot {
                    update: u,
                    ..Snapshot::default()
                }),
                FrameText::default(),
            );
        }
        assert_eq!(s.update(), 3);
        let e = s.encoded();
        let (prev, cur, age, interval) =
            (e.previous.unwrap(), e.current.unwrap(), e.age, e.interval);
        assert_eq!(u32::from_le_bytes(prev[8..12].try_into().unwrap()), 2);
        assert_eq!(u32::from_le_bytes(cur[8..12].try_into().unwrap()), 3);
        assert!(age >= 0.0 && interval > 0.0);
        assert!(Arc::ptr_eq(&cur, &s.encoded().current.unwrap()));
        s.push(
            &Arc::new(Snapshot {
                update: 4,
                ..Snapshot::default()
            }),
            FrameText::default(),
        );
        assert!(Arc::ptr_eq(&cur, &s.encoded().previous.unwrap()));
    }

    #[test]
    fn interval_tracker_rejects_load_hitch_outliers_and_adapts_quickly() {
        let mut tr = IntervalTracker::default();
        // Steady x2 (~16.7 ms) with realistic +-1.5 ms jitter.
        for dt in [0.016, 0.017, 0.018, 0.0155, 0.0175] {
            tr.push(dt);
        }
        assert!((tr.value() - 0.01683).abs() < 0.001);

        // A single 500 ms cutscene character-load hitch must not poison interval.
        let after_hitch = tr.push(0.500);
        assert!(
            (after_hitch - 0.017).abs() < 0.002,
            "single load hitch poisoned interval to {after_hitch}"
        );

        // Even two back-to-back 500 ms hitches keep the median untouched.
        let after_double = tr.push(0.500);
        assert!(
            (after_double - 0.0175).abs() < 0.002,
            "double load hitch poisoned interval to {after_double}"
        );

        // Speed switch from x2 (16.7 ms) to x1 (33.3 ms) locks in within 4 updates.
        let mut tr2 = IntervalTracker::default();
        for _ in 0..5 {
            tr2.push(0.0167);
        }
        for _ in 0..4 {
            tr2.push(0.0333);
        }
        assert!(
            (tr2.value() - 0.0333).abs() < 0.001,
            "speed switch did not converge: {}",
            tr2.value()
        );

        // Post-room-load spike followed by a single normal frame recovers immediately.
        let mut tr3 = IntervalTracker::default();
        tr3.push(0.500);
        let recovered = tr3.push(0.0167);
        assert!((recovered - 0.0167).abs() < 0.001);
    }
}
