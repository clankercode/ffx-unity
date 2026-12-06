//! Optional Atel progress diagnostics and live worker sampling for `crate::atel_view`,
//! driven from the host's frame-boundary observer (`Shared::observers`).
//!
//! Note (lane B68): the pinned ffx-rust's Rust-ported `atel_exec` / `atel_menu_exec` call
//! `atel_exec_ctrl_works` directly in Rust rather than through `Table`, so chaining `0x008688f0`
//! never ran in the normal game loop. Observing the frame boundary runs on every update (before
//! `boundary.wait_at_frame` parks) and keeps both the stall check and the live Atel viewer working
//! with a single shared reader and zero work when neither is active.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, PoisonError};
use std::time::{Duration, Instant};

use ffx_host::exec::Shared;

use crate::atel_view::{LiveWorker, live_wanted, publish_live, read_workers_arena};

const QUIET: Duration = Duration::from_secs(10);

static STALL_ENABLED: AtomicBool = AtomicBool::new(false);

#[derive(Default)]
pub(crate) struct Watch {
    pub(crate) previous: Vec<LiveWorker>,
    pub(crate) current: Vec<LiveWorker>,
    progress: Progress,
}

#[derive(Default)]
struct Progress {
    since: Option<Instant>,
    last: Option<Instant>,
    logged: bool,
}

impl Progress {
    fn sample(&mut self, now: Instant, changed: bool, active: bool) -> bool {
        // Do not count time while updates were stopped (pause, debugger, sleep).
        if changed || !active || self.last.is_none_or(|last| now - last >= QUIET) {
            self.since = Some(now);
            self.logged = false;
        }
        self.last = Some(now);
        if !self.logged && self.since.is_some_and(|since| now - since >= QUIET) {
            self.logged = true;
            return true;
        }
        false
    }
}

impl Watch {
    /// Steps one sampled update (pure over the sampled slice, for unit testing and live observer).
    /// Returns true if the stall check fired for this sample.
    pub(crate) fn step(
        &mut self,
        now: Instant,
        frame: u32,
        stall: bool,
        live: bool,
        fill: impl FnOnce(&mut Vec<LiveWorker>),
    ) -> bool {
        self.current.clear();
        fill(&mut self.current);
        if live {
            publish_live(frame, &self.current);
        }
        let stalled = stall
            && self.progress.sample(
                now,
                self.previous != self.current,
                self.current.iter().any(|w| w.pc != 0),
            );
        std::mem::swap(&mut self.previous, &mut self.current);
        stalled
    }
}

/// Installs the shared frame-boundary observer for both the optional Atel stall check and the live
/// Atel script viewer. When neither `stall_enabled` nor an open Atel viewer is active, the observer
/// returns immediately after two relaxed atomic loads with zero reads and zero allocations.
pub fn observe(shared: &Arc<Shared>, stall_enabled: bool) {
    STALL_ENABLED.store(stall_enabled, Ordering::Relaxed);
    if stall_enabled {
        eprintln!("ffxu atel stall: armed on frame boundary");
    }
    let weak = Arc::downgrade(shared);
    let watch = Arc::new(Mutex::new(Watch::default()));
    shared.observers.add(Arc::new(move |snap| {
        let stall = STALL_ENABLED.load(Ordering::Relaxed);
        let mut live = live_wanted();
        let breaks = crate::atel_breaks::any_armed();
        if !stall && !live && !breaks {
            return;
        }
        let Some(s) = weak.upgrade() else {
            return;
        };
        if breaks && crate::atel_breaks::observe_boundary(&s, snap.update) {
            // A watch or breakpoint hit just parked the game at this boundary: publish live
            // workers for this update too so the view highlights the exact hit PC immediately.
            live = true;
        }
        if !stall && !live {
            return;
        }
        let mut w = watch.lock().unwrap_or_else(PoisonError::into_inner);
        let stalled = w.step(Instant::now(), snap.update, stall, live, |out| {
            read_workers_arena(s.arena(), out);
        });
        if stalled {
            // After swap, `w.previous` holds the snapshot that just triggered the stall report.
            for row in &w.previous {
                let instruction = row.instruction.map_or_else(
                    || "none".into(),
                    |(op, operand)| format!("{op:#04x} operand={operand:#06x}"),
                );
                eprintln!(
                    "ffxu atel stall: ctrl={} worker={} entry={} level={} wait={} pc={:#x} opcode={instruction}",
                    row.controller, row.index, row.entry, row.level, row.wait, row.pc
                );
            }
        }
    }));
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn reports_once_per_quiet_period_while_updates_continue() {
        let mut progress = Progress::default();
        let start = Instant::now();
        let mut at = |sec, changed, active| {
            progress.sample(start + Duration::from_secs(sec), changed, active)
        };
        assert!(!at(0, true, true));
        assert!(!at(9, false, true));
        assert!(at(10, false, true));
        assert!(!at(11, false, true));
        assert!(!at(12, true, true));
        assert!(!at(30, false, true));
        assert!(!at(39, false, true));
        assert!(at(40, false, true));
        assert!(!at(41, false, false));
    }
}
