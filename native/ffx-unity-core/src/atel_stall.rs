//! Optional Atel progress diagnostics, sampled on the script thread, and live worker publishing
//! for the Atel script viewer (`crate::atel_view`).

use std::cell::RefCell;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::{Duration, Instant};

use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

use crate::atel_view::{LiveWorker, live_wanted, publish_live, read_workers_exec};

const QUIET: Duration = Duration::from_secs(10);

static STALL_ENABLED: AtomicBool = AtomicBool::new(false);

#[derive(Default)]
struct Watch {
    previous: Vec<LiveWorker>,
    current: Vec<LiveWorker>,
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

thread_local! { static WATCH: RefCell<Watch> = RefCell::default(); }

/// Chains `Atel_ExecCtrlWorks` (`0x008688f0`). When neither `stall_enabled` nor an open Atel
/// viewer (`crate::atel_view::live_wanted`) is active, the hook does one relaxed atomic load and
/// returns immediately with no reads or allocations.
pub fn register(table: &mut Table, stall_enabled: bool) {
    STALL_ENABLED.store(stall_enabled, Ordering::Relaxed);
    assert!(table.chain(0x0086_88f0, Link::Rust(update))); // Atel_ExecCtrlWorks
}

fn update(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    let stall = STALL_ENABLED.load(Ordering::Relaxed);
    let live = live_wanted();
    if !stall && !live {
        return ret;
    }
    WATCH.with_borrow_mut(|watch| {
        watch.current.clear();
        read_workers_exec(e, &mut watch.current);
        if live {
            publish_live(&watch.previous, &watch.current);
        }
        if stall
            && watch.progress.sample(
                Instant::now(),
                watch.previous != watch.current,
                watch.current.iter().any(|w| w.pc != 0),
            )
        {
            for w in &watch.current {
                let instruction = w.instruction.map_or_else(
                    || "none".into(),
                    |(op, operand)| format!("{op:#04x} operand={operand:#06x}"),
                );
                eprintln!(
                    "ffxu atel stall: ctrl={} worker={} entry={} level={} wait={} pc={:#x} opcode={instruction}",
                    w.controller, w.index, w.entry, w.level, w.wait, w.pc
                );
            }
        }
        std::mem::swap(&mut watch.previous, &mut watch.current);
    });
    ret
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
