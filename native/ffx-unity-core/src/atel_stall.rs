//! Optional Atel progress diagnostics, sampled on the script thread.

use std::cell::RefCell;
use std::time::{Duration, Instant};

use ffx_bridge::Mem;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};
use ffx_script::vm::{Classes, bridge, ctrl, exec, level, worker, worker_offset};

const QUIET: Duration = Duration::from_secs(10);

#[derive(Debug, PartialEq, Eq)]
struct Worker {
    controller: u32,
    index: u16,
    address: u32,
    entry: u16,
    level: u8,
    pc: u32,
    instruction: Option<(u8, u16)>,
    wait: u8,
}

#[derive(Default)]
struct Watch {
    previous: Vec<Worker>,
    current: Vec<Worker>,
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

pub fn register(table: &mut Table) {
    assert!(table.chain(0x0086_88f0, Link::Rust(update))); // Atel_ExecCtrlWorks
}

fn update(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    WATCH.with_borrow_mut(|watch| {
        watch.current.clear();
        workers(e, &mut watch.current);
        if watch.progress.sample(
            Instant::now(),
            watch.previous != watch.current,
            watch.current.iter().any(|w| w.pc != 0),
        ) {
            for w in &watch.current {
                let instruction = w.instruction.map_or_else(
                    || "none".into(),
                    |(op, operand)| format!("{op:#04x} operand={operand:#06x}"),
                );
                eprintln!("ffxu atel stall: ctrl={} worker={} entry={} level={} wait={} pc={:#x} opcode={instruction}", w.controller, w.index, w.entry, w.level, w.wait, w.pc);
            }
        }
        std::mem::swap(&mut watch.previous, &mut watch.current);
    });
    ret
}

fn workers(e: &Exec, out: &mut Vec<Worker>) {
    let mem = e.mem();
    for controller in 0..ctrl::COUNT {
        let c = bridge::atel_get_ctrl_work(&mem, controller);
        if mem.read::<u8>(c + ctrl::FLAGS) & 1 == 0 {
            continue;
        }
        let count = mem.read::<u16>(c + ctrl::WORKERS);
        let classes = Classes {
            actors: mem.read(c + ctrl::ACTORS),
            c5b8: mem.read(c + ctrl::CLASS_5B8),
            c558: mem.read(c + ctrl::CLASS_558),
            c2e8: mem.read(c + ctrl::CLASS_2E8),
        };
        let base: u32 = mem.read(c + ctrl::WORK);
        if base == 0
            || classes.actors > count
            || u32::from(classes.actors)
                < u32::from(classes.c5b8) + u32::from(classes.c558) + u32::from(classes.c2e8)
        {
            continue;
        }
        for index in 0..count {
            let address = base.wrapping_add(worker_offset(i32::from(index), classes));
            let mut row = Worker {
                controller,
                index,
                address,
                entry: 0,
                level: 0,
                pc: 0,
                instruction: None,
                wait: 0,
            };
            if index < classes.actors && e.arena().is_mapped(address, 0x2e8) {
                let header: u32 = mem.read(address + worker::HEADER);
                if e.arena().is_mapped(header, 1) && header != 0 {
                    row.entry = mem.read(address + bridge::signal::sigwork::ENTRY);
                    row.level = mem.read(address + worker::LEVEL);
                    let l = bridge::script_worker_level(&mem, address, i32::from(row.level));
                    if e.arena().is_mapped(l, level::SIZE as usize) {
                        row.wait = mem.read(l + level::STATE);
                        row.pc = mem.read(l + level::PC);
                        if row.pc != 0 && e.arena().is_mapped(row.pc, 1) {
                            let op: u8 = mem.read(row.pc);
                            let more = if op & 0x80 != 0 && e.arena().is_mapped(row.pc, 3) {
                                mem.read::<[u8; 2]>(row.pc + 1)
                            } else {
                                [0, 0]
                            };
                            let insn = exec::fetch(op, more[0], more[1]);
                            row.instruction =
                                Some((insn.to_be_bytes()[0], u16::from_le_bytes(more)));
                        }
                    }
                }
            }
            out.push(row);
        }
    }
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
