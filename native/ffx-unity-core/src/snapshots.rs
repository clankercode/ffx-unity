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

/// The game's pace: 30 updates a second.
pub const UPDATE: f64 = 1.0 / 30.0;

struct Frame {
    snapshot: Arc<Snapshot>,
    battle_help: Arc<[u8]>,
    bytes: OnceLock<Arc<Vec<u8>>>,
}

impl Frame {
    fn encoded(&self) -> Arc<Vec<u8>> {
        Arc::clone(self.bytes.get_or_init(|| Arc::new(self.snapshot.encode())))
    }
}

#[derive(Default)]
struct Pair {
    previous: Option<Arc<Frame>>,
    current: Option<Arc<Frame>>,
    /// When `current` came.
    at: Option<Instant>,
    /// The time between the last two (smoothed), seconds.
    interval: f64,
}

/// The newest two snapshots.
#[derive(Default)]
pub struct Snapshots {
    pair: Mutex<Pair>,
}

impl Snapshots {
    /// A new snapshot came (the game's main thread: only stores it).
    pub fn push(&self, s: &Arc<Snapshot>, battle_help: Arc<[u8]>) {
        let now = Instant::now();
        let Ok(mut p) = self.pair.lock() else { return };
        if let Some(at) = p.at {
            let dt = now.duration_since(at).as_secs_f64().clamp(0.001, 0.5);
            p.interval = if p.interval == 0.0 {
                dt
            } else {
                p.interval * 0.9 + dt * 0.1
            };
        }
        p.previous = p.current.take();
        p.current = Some(Arc::new(Frame {
            snapshot: Arc::clone(s),
            battle_help,
            bytes: OnceLock::new(),
        }));
        p.at = Some(now);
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
                    battle_help: Arc::default(),
                    age: 0.0,
                    interval: UPDATE,
                };
            };
            (
                p.previous.clone(),
                p.current.clone(),
                p.at.map_or(0.0, |t| t.elapsed().as_secs_f64()),
                if p.interval > 0.0 { p.interval } else { UPDATE },
            )
        };
        // The game thread can publish while Unity encodes. A frame retains
        // its cache even when it moves from current to previous.
        Encoded {
            previous: previous.as_deref().map(Frame::encoded),
            current: current.as_deref().map(Frame::encoded),
            current_state: current.as_ref().map(|f| Arc::clone(&f.snapshot)),
            battle_help: current.map_or_else(Arc::default, |f| Arc::clone(&f.battle_help)),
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
    pub(crate) battle_help: Arc<[u8]>,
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

pub(crate) fn empty_help() -> Arc<[u8]> {
    static EMPTY: OnceLock<Arc<[u8]>> = OnceLock::new();
    Arc::clone(EMPTY.get_or_init(Arc::default))
}

/// Registers the observer that feeds [`global`] on the game `shared` (the
/// boot's, before its entry runs).
pub fn observe(shared: &ffx_host::exec::Shared) {
    let s = Arc::clone(global());
    let weak = Arc::downgrade(shared.arena());
    let cache = Mutex::new(crate::message_text::TextCache::default());
    let profile = std::env::var_os("FFXU_TEXT_PROFILE").is_some();
    let totals = Mutex::new([(0u32, 0u128); 2]);
    shared.observers.add(Arc::new(move |snap| {
        let start = profile.then(Instant::now);
        let has_windows = !snap.messages.is_empty();
        if !has_windows && !snap.world.battle {
            s.push(snap, empty_help());
        } else if let Some(arena) = weak.upgrade() {
            let read = |at, out: &mut [u8]| {
                if !arena.is_mapped(at, out.len()) {
                    return false;
                }
                arena.read_bytes(at, out);
                true
            };
            let mut snapshot = Arc::clone(snap);
            let mut cache = cache
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            let help = crate::message_text::capture(&read, &mut snapshot, &mut cache);
            s.push(&snapshot, help);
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
                Arc::default(),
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
            Arc::default(),
        );
        assert!(Arc::ptr_eq(&cur, &s.encoded().previous.unwrap()));
    }
}
