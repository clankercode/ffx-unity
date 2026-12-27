// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B255, hook-census): opt-in per-hook fire counts across every
// game address FFXU hooks (`Table::chain`, `Table::wrap`, `Table::register`,
// and `ffx_host::mods::setup`). Zero overhead when off.

//! Guards against silent hook-table bypasses (lane B254/B255 bug class):
//! when `FFXU_HOOK_CENSUS=1` or `--hook-census` / `--selftest-hooks` is
//! passed, every address added, wrapped, or chained during boot registration
//! gets an outer atomic counter hook, and quit prints the fire count of every
//! hooked address (highlighting any address that stayed at 0).

use std::collections::{BTreeMap, HashMap};
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::{Mutex, PoisonError};

use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Port, Ret, Table};

const MAX_SLOTS: usize = 256;

static COUNTS: [AtomicU64; MAX_SLOTS] = [const { AtomicU64::new(0) }; MAX_SLOTS];
static ACTIVE: AtomicBool = AtomicBool::new(false);
static REPORTED: AtomicBool = AtomicBool::new(false);
static ENTRIES: Mutex<Vec<HookEntry>> = Mutex::new(Vec::new());

/// One hooked game address tracked by the census.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct HookEntry {
    pub addr: u32,
    pub name: &'static str,
    pub modules: Vec<&'static str>,
    pub slot: usize,
}

fn bump<const I: usize>(e: &mut Exec, args: &Args, next: Next) -> Ret {
    COUNTS[I].fetch_add(1, Ordering::Relaxed);
    next.call(e, args)
}

type HookFn = fn(&mut Exec, &Args, Next) -> Ret;

macro_rules! bump_16 {
    ($base:expr) => {
        [
            bump::<{ $base }>,
            bump::<{ $base + 1 }>,
            bump::<{ $base + 2 }>,
            bump::<{ $base + 3 }>,
            bump::<{ $base + 4 }>,
            bump::<{ $base + 5 }>,
            bump::<{ $base + 6 }>,
            bump::<{ $base + 7 }>,
            bump::<{ $base + 8 }>,
            bump::<{ $base + 9 }>,
            bump::<{ $base + 10 }>,
            bump::<{ $base + 11 }>,
            bump::<{ $base + 12 }>,
            bump::<{ $base + 13 }>,
            bump::<{ $base + 14 }>,
            bump::<{ $base + 15 }>,
        ]
    };
}

static TRAMPOLINES: [[HookFn; 16]; 16] = [
    bump_16!(0),
    bump_16!(16),
    bump_16!(32),
    bump_16!(48),
    bump_16!(64),
    bump_16!(80),
    bump_16!(96),
    bump_16!(112),
    bump_16!(128),
    bump_16!(144),
    bump_16!(160),
    bump_16!(176),
    bump_16!(192),
    bump_16!(208),
    bump_16!(224),
    bump_16!(240),
];

/// Whether hook-fire counting was requested (`FFXU_HOOK_CENSUS=1`, `--hook-census`,
/// or `--selftest-hooks`).
#[must_use]
pub fn enabled() -> bool {
    std::env::var_os("FFXU_HOOK_CENSUS").is_some_and(|v| v == "1")
        || std::env::args_os().any(|a| a == "--hook-census" || a == "--selftest-hooks")
}

#[derive(Clone, Copy, PartialEq, Eq)]
struct EntrySig {
    chain_len: usize,
    port_tag: (u8, usize),
    name: &'static str,
}

fn entry_sig(table: &Table, port: Port, name: &'static str) -> EntrySig {
    match port {
        Port::Exec(f) => EntrySig {
            chain_len: 0,
            port_tag: (1, f as usize),
            name,
        },
        Port::Routed(f) => EntrySig {
            chain_len: 0,
            port_tag: (2, f as usize),
            name,
        },
        Port::Chain(i) => EntrySig {
            chain_len: table.chain_at(i).map_or(0, |c| c.links.len()),
            port_tag: (3, i as usize),
            name,
        },
    }
}

fn snapshot(table: &Table) -> HashMap<u32, EntrySig> {
    table
        .entries()
        .map(|(addr, e)| (addr, entry_sig(table, e.port, e.name)))
        .collect()
}

/// Tracks every table address added, wrapped, or chained across module registrations.
/// When disabled, every method is a no-op with zero overhead.
pub struct Tracker {
    on: bool,
    prev: HashMap<u32, EntrySig>,
    found: BTreeMap<u32, (&'static str, Vec<&'static str>)>,
}

impl Tracker {
    /// Starts tracking if [`enabled`] is true.
    #[must_use]
    pub fn begin(table: &Table) -> Self {
        Self::begin_with(table, enabled())
    }

    #[must_use]
    fn begin_with(table: &Table, on: bool) -> Self {
        if !on {
            ACTIVE.store(false, Ordering::Relaxed);
            return Self {
                on: false,
                prev: HashMap::new(),
                found: BTreeMap::new(),
            };
        }
        Self {
            on: true,
            prev: snapshot(table),
            found: BTreeMap::new(),
        }
    }

    /// Runs `register(table)` and attributes any new/wrapped/chained addresses to `module`.
    pub fn track<R>(
        &mut self,
        module: &'static str,
        table: &mut Table,
        register: impl FnOnce(&mut Table) -> R,
    ) -> R {
        let r = register(table);
        if !self.on {
            return r;
        }
        for (addr, e) in table.entries() {
            let now = entry_sig(table, e.port, e.name);
            let changed = match self.prev.get(&addr) {
                None => true,
                Some(old) => {
                    now.chain_len > old.chain_len
                        || now.port_tag != old.port_tag
                        || now.name != old.name
                }
            };
            if changed {
                let entry = self.found.entry(addr).or_insert((e.name, Vec::new()));
                entry.0 = e.name;
                if !entry.1.contains(&module) {
                    entry.1.push(module);
                }
                self.prev.insert(addr, now);
            }
        }
        r
    }

    /// Installs one outer atomic counter hook per tracked address (must run after every
    /// module's `register` so `is_plain_port` checks like `cloth_bind` see the original table).
    pub fn finish(self, table: &mut Table) {
        if !self.on {
            return;
        }
        for c in &COUNTS {
            c.store(0, Ordering::Relaxed);
        }
        let mut list = Vec::with_capacity(self.found.len());
        let mut overflow = 0usize;
        for (addr, (name, modules)) in self.found {
            let slot = list.len();
            if slot >= MAX_SLOTS {
                overflow += 1;
                continue;
            }
            if table.chain(addr, Link::Rust(TRAMPOLINES[slot / 16][slot % 16])) {
                list.push(HookEntry {
                    addr,
                    name,
                    modules,
                    slot,
                });
            }
        }
        let count = list.len();
        *ENTRIES.lock().unwrap_or_else(PoisonError::into_inner) = list;
        REPORTED.store(false, Ordering::Relaxed);
        ACTIVE.store(true, Ordering::Release);
        eprintln!(
            "ffxu hook-census: armed on {count} hooked address(es){}",
            if overflow > 0 {
                format!(" ({overflow} exceeded MAX_SLOTS={MAX_SLOTS})")
            } else {
                String::new()
            }
        );
    }
}

/// Snapshot of `(HookEntry, fire_count)` for every tracked address.
#[must_use]
pub fn counts() -> Vec<(HookEntry, u64)> {
    if !ACTIVE.load(Ordering::Acquire) {
        return Vec::new();
    }
    let entries = ENTRIES.lock().unwrap_or_else(PoisonError::into_inner);
    entries
        .iter()
        .map(|e| (e.clone(), COUNTS[e.slot].load(Ordering::Relaxed)))
        .collect()
}

/// Formats the current fire counts as `ffxu hook-census:` log lines.
#[must_use]
pub fn report_lines() -> Vec<String> {
    let rows = counts();
    if rows.is_empty() {
        return Vec::new();
    }
    let total = rows.len();
    let zero_rows: Vec<&(HookEntry, u64)> = rows.iter().filter(|(_, n)| *n == 0).collect();
    let fired = total - zero_rows.len();
    let mut out = Vec::with_capacity(total + 2);
    out.push(format!(
        "ffxu hook-census: {total} hooked addresses ({fired} fired, {} zero)",
        zero_rows.len()
    ));
    for (entry, n) in &rows {
        let mods = entry.modules.join(",");
        out.push(format!(
            "ffxu hook-census:   {:#010x} count={:<10} [{}] {}",
            entry.addr, n, mods, entry.name
        ));
    }
    if zero_rows.is_empty() {
        out.push("ffxu hook-census: ZERO (0): none".into());
    } else {
        let list: Vec<String> = zero_rows
            .iter()
            .map(|(e, _)| format!("{:#010x}({})", e.addr, e.name))
            .collect();
        out.push(format!(
            "ffxu hook-census: ZERO ({}): {}",
            zero_rows.len(),
            list.join(", ")
        ));
    }
    out
}

/// Prints the hook-census report once at shutdown when active.
pub fn report_at_quit() {
    if !ACTIVE.load(Ordering::Acquire) || REPORTED.swap(true, Ordering::AcqRel) {
        return;
    }
    for line in report_lines() {
        eprintln!("{line}");
    }
}

/// Prints the current hook-census report to stderr (for self-tests / diagnostics).
/// Returns the number of hooked addresses reported (0 when census is off, -1 on an error).
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_hook_census_dump() -> i32 {
    crate::abi::boundary(-1, || {
        let lines = report_lines();
        if lines.is_empty() {
            return 0;
        }
        let count = counts().len();
        for line in lines {
            eprintln!("{line}");
        }
        i32::try_from(count).unwrap_or(i32::MAX)
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_host::table::{Conv, Entry};

    fn noop(_: &mut Exec, _: &Args) -> Ret {
        Ret::eax(0)
    }

    fn chain_pass(e: &mut Exec, args: &Args, next: Next) -> Ret {
        next.call(e, args)
    }

    #[test]
    fn tracker_counts_chain_wrap_and_register_and_flags_zeros() {
        const CHAINED: u32 = 0x0040_2000;
        const WRAPPED: u32 = 0x0040_2100;
        const REGISTERED: u32 = 0x0040_2200;
        const UNCALLED: u32 = 0x0040_2300;
        const UNHOOKED: u32 = 0x0040_2400;

        let mut table = Table::new();
        for (addr, name) in [
            (CHAINED, "PortChained"),
            (WRAPPED, "PortWrapped"),
            (UNCALLED, "PortUncalled"),
            (UNHOOKED, "PortUnhooked"),
        ] {
            table.register(
                addr,
                Entry {
                    name,
                    conv: Conv::Cdecl,
                    words: 0,
                    port: Port::Exec(noop),
                },
            );
        }

        let mut tracker = Tracker::begin_with(&table, true);
        tracker.track("mod_a", &mut table, |t| {
            assert!(t.chain(CHAINED, Link::Rust(chain_pass)));
            assert!(t.chain(UNCALLED, Link::Rust(chain_pass)));
        });
        tracker.track("mod_b", &mut table, |t| {
            t.wrap(
                WRAPPED,
                Entry {
                    name: "PortWrapped (wrapped)",
                    conv: Conv::Cdecl,
                    words: 0,
                    port: Port::Exec(noop),
                },
                &[0x90],
            );
            t.register(
                REGISTERED,
                Entry {
                    name: "PortRegistered",
                    conv: Conv::Cdecl,
                    words: 0,
                    port: Port::Exec(noop),
                },
            );
        });
        tracker.finish(&mut table);

        let mut exec = crate::test_support::test_exec(table);
        exec.call_cdecl(CHAINED, &[]).unwrap();
        exec.call_cdecl(CHAINED, &[]).unwrap();
        exec.call_cdecl(WRAPPED, &[]).unwrap();
        exec.call_cdecl(REGISTERED, &[]).unwrap();
        exec.call_cdecl(UNHOOKED, &[]).unwrap();

        let got: BTreeMap<u32, u64> = counts().into_iter().map(|(e, n)| (e.addr, n)).collect();
        assert_eq!(got.get(&CHAINED), Some(&2));
        assert_eq!(got.get(&WRAPPED), Some(&1));
        assert_eq!(got.get(&REGISTERED), Some(&1));
        assert_eq!(got.get(&UNCALLED), Some(&0));
        assert!(!got.contains_key(&UNHOOKED), "unhooked ports stay untouched");

        let lines = report_lines();
        assert!(
            lines
                .iter()
                .any(|l| l.contains("ZERO (1): 0x00402300(PortUncalled)")),
            "expected ZERO summary line in {lines:?}"
        );
        ACTIVE.store(false, Ordering::Release);
    }
}
