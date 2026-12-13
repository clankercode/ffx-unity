// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane C2 (`atel-vm`): the record the C# Atel VM is checked against. Only with
//! `ffxu_enable_atel_shadow` before the boot (Unity's `--shadow`); nothing is hooked otherwise.
//!
//! `Script_Run` (`0x008641e0`) and `AtelDecodeSignal` (`0x008653f0`) are ported in ffx-rust. Here
//! their table entries are chained: a top-level call on the main thread runs ffx-rust's own
//! interpreter ([`run::script_run_traced`], [`signal::atel_decode_signal`]) over a recording host,
//! [`Rec`], instead of the port, so it does exactly what the port does and the log says what it
//! saw. Everything the interpreter does not do itself (the game functions it calls, the native
//! handlers; not the natives' wrappers, whose table reads, flag and push it does) is an *external call*: it ends an epoch. Per epoch the log holds the memory lines (64 bytes) the
//! interpreter touched, as they were before its first touch (`S`, the seed), the lines it wrote as
//! they were at the epoch's end (`W`), and the call with its arguments and result. The opcodes run
//! are logged as they run (`I`). After each external call the lines the interpreter wrote earlier in
//! the run are read again and the ones the call changed are logged (`A`), so a native that writes
//! over the interpreter's bytes shows even when nothing touches them again. The C# VM keeps its own
//! memory across calls and updates; it takes from the log only the bytes the external calls and the
//! engine between runs changed (and lines it has never seen), and must make the same writes, the
//! same calls and run the same instructions (docs/shadow.md, "atelVm").
//!
//! Each update's log is filed at the frame boundary under the update count the snapshot of that
//! boundary carries; `ffxu_atel_shadow_log` hands one out.
//!
//! The format (little-endian), a run of records, each a tag byte then:
//! `R` w, mode, callbacks (u32 each): a `Script_Run` starts;
//! `D` worker index, level (u32, i32): an `AtelDecodeSignal` starts;
//! `S`/`W`/`A` line address (u32), 64 bytes;
//! `I` opcode (u8), operand (u24): an instruction runs;
//! `C` address (u32), word count (u8), the words, `EAX` (u32): a game function was called;
//! `N` id, worker, args, stack, `EAX` (u32 each): a native's start handler ran;
//! `P` id, worker, args (u32 each), result (u8): a native's poll handler ran;
//! `F` id, worker, args, stack (u32 each), kind (u8: 0 none, 1 int, 2 float), value (u32): a native's
//! finish handler ran (the push of the value is `Script_FinishNative`'s, so the interpreter's: logged
//! as its writes, not as the call's);
//! `E` result (u32): the call returned; `X`: the update's log was cut at [`MAX_LOG`].

use std::cell::Cell;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, PoisonError};

use ffx_bridge::route::Conv;
use ffx_bridge::{Host, Mem, RawMem};
use ffx_host::exec::{Exec, Next, Shared};
use ffx_host::table::{Args, Link, Ret, Table};
use ffx_script::vm::bridge::run::{self, Natives};
use ffx_script::vm::bridge::signal;

/// `Script_Run(worker, mode, callbacks)`.
pub const SCRIPT_RUN: u32 = 0x0086_41e0;
/// `AtelDecodeSignal(worker index, level)`.
pub const DECODE_SIGNAL: u32 = 0x0086_53f0;
/// `AtelDecodeCommand(worker index, mode)`: calls `run::script_run` directly in Rust
/// (`ffx-script/src/vm/bridge/helpers.rs:1095`), skipping `0x008641e0` (used by `ffx-battle`).
pub const DECODE_COMMAND: u32 = 0x0086_41c0;
/// `Atel_CtrlStart(ctrl)`: calls `run::script_run` and `signal::atel_decode_signal` directly
/// in Rust (`ffx-script/src/vm/bridge/helpers.rs:1066,1073`).
pub const CTRL_START: u32 = 0x0086_83e0;
/// `Atel_RequestBattleEndEntries_0086e8d0(tag)`: calls `signal::atel_decode_signal` directly
/// in Rust (`ffx-script/src/vm/bridge/helpers.rs:4011`).
pub const REQUEST_BATTLE_END_ENTRIES: u32 = 0x0086_e8d0;
/// `AtelInitBasicWork(setup, clear)`: calls `signal::atel_decode_signal` directly in Rust
/// (`ffx-script/src/vm/bridge/helpers.rs:7521`).
pub const INIT_BASIC_WORK: u32 = 0x0086_cb00;
/// `AtelExecReturn2(i, level, reset)`: calls `signal::atel_exec_return` (which calls
/// `signal::atel_decode_signal`) directly in Rust (`helpers.rs:2787`, `signal.rs:613`).
pub const EXEC_RETURN2: u32 = 0x0086_9350;
/// The line size the log and the C# memory share.
pub const LINE: u32 = 64;
/// An update's log stops growing here (`X`).
pub const MAX_LOG: usize = 32 << 20;
/// How many updates' logs are kept.
const KEEP: usize = 8;

static ON: AtomicBool = AtomicBool::new(false);

thread_local! {
    /// A recorded call is running on this thread (nested calls go to the port).
    static INSIDE: Cell<bool> = const { Cell::new(false) };
}

struct Logs {
    current: Vec<u8>,
    cut: bool,
    filed: Vec<(u32, Vec<u8>)>,
    held: Vec<u8>,
}

static LOGS: Mutex<Logs> = Mutex::new(Logs {
    current: Vec::new(),
    cut: false,
    filed: Vec::new(),
    held: Vec::new(),
});

fn logs() -> std::sync::MutexGuard<'static, Logs> {
    LOGS.lock().unwrap_or_else(PoisonError::into_inner)
}

/// Asks for the record at the next boot (before `ffxu_start`).
pub fn enable() {
    ON.store(true, Ordering::Relaxed);
}

/// Whether the record is kept.
#[must_use]
pub fn enabled() -> bool {
    ON.load(Ordering::Relaxed)
}

/// Chains the two entries when the record was asked for (before the boot).
pub fn register(table: &mut Table) {
    if !enabled() {
        return;
    }
    {
        let mut l = logs();
        l.current.clear();
        l.cut = false;
        l.filed.clear();
        l.held.clear();
    }
    for (at, link) in [
        (SCRIPT_RUN, Link::Rust(on_script_run as _)),
        (DECODE_SIGNAL, Link::Rust(on_decode_signal as _)),
        (DECODE_COMMAND, Link::Rust(on_decode_command as _)),
        (CTRL_START, Link::Rust(on_ctrl_start as _)),
        (
            REQUEST_BATTLE_END_ENTRIES,
            Link::Rust(on_request_battle_end_entries as _),
        ),
        (INIT_BASIC_WORK, Link::Rust(on_init_basic_work as _)),
        (EXEC_RETURN2, Link::Rust(on_exec_return2 as _)),
    ] {
        if !table.chain(at, link) {
            eprintln!("ffxu atel shadow: no port at {at:#x}; the C# VM has no record");
        }
    }
    eprintln!(
        "ffxu atel shadow: recording Script_Run, AtelDecodeSignal, and direct Rust callers"
    );
}

/// Files each update's log at the frame boundary (before the lockstep park).
pub fn observe(shared: &Arc<Shared>) {
    if !enabled() {
        return;
    }
    shared.observers.add(Arc::new(|snap| file(snap.update)));
}

fn file(update: u32) {
    let mut l = logs();
    let log = std::mem::take(&mut l.current);
    l.cut = false;
    if l.filed.len() >= KEEP {
        l.filed.remove(0);
    }
    l.filed.push((update, log));
}

/// The log of the update `update` ended (the snapshot's count), held until the next call; `None`
/// when it is not kept.
pub fn copy_log(update: u32, f: impl FnOnce(&[u8])) -> bool {
    let mut l = logs();
    let Some(i) = l.filed.iter().position(|(u, _)| *u == update) else {
        return false;
    };
    let log = l.filed[i].1.clone();
    l.held = log;
    f(&l.held);
    true
}

/// Runs `body` with the executor as the router, as a routed port would be (the recorder's
/// `RawMem` reads and calls go through it).
fn routed<R>(e: &mut Exec, body: impl FnOnce() -> R) -> R {
    let me: &mut dyn ffx_bridge::route::Router = e;
    // SAFETY: the executor outlives the guard and is reached only through it while it is set.
    let guard = unsafe { ffx_bridge::route::enter(std::ptr::NonNull::from(me)) };
    let r = body();
    drop(guard);
    r
}

fn recording(e: &Exec) -> bool {
    e.is_main() && !INSIDE.get()
}

struct InsideGuard;

impl InsideGuard {
    fn enter() -> Self {
        INSIDE.set(true);
        Self
    }
}

impl Drop for InsideGuard {
    fn drop(&mut self) {
        INSIDE.set(false);
    }
}

fn on_script_run(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !recording(e) {
        return next.call(e, args);
    }
    let w = args.arg(Conv::Cdecl, 0);
    let mode = args.arg(Conv::Cdecl, 1);
    let callbacks = args.arg(Conv::Cdecl, 2);
    let _inside = InsideGuard::enter();
    let r = routed(e, || {
        let mut rec = Rec::new(RawMem { image: ffx_bridge::IMAGE_BASE });
        let v = rec.script_run(w, mode, callbacks);
        rec.flush_into_current();
        v
    });
    Ret::eax(r)
}

fn on_decode_signal(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !recording(e) {
        return next.call(e, args);
    }
    let id = args.arg(Conv::Cdecl, 0);
    let lvl = args.arg(Conv::Cdecl, 1);
    let _inside = InsideGuard::enter();
    routed(e, || {
        let mut rec = Rec::new(RawMem { image: ffx_bridge::IMAGE_BASE });
        rec.decode_signal(id, lvl.cast_signed());
        rec.flush_into_current();
    });
    Ret::VOID
}

fn on_decode_command(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !recording(e) {
        return next.call(e, args);
    }
    let i = args.arg(Conv::Cdecl, 0);
    let mode = args.arg(Conv::Cdecl, 1);
    let _inside = InsideGuard::enter();
    let r = routed(e, || {
        let mut raw = RawMem { image: ffx_bridge::IMAGE_BASE };
        let w = ffx_script::vm::bridge::atel_get_basic_work(&mut raw, i.cast_signed());
        let mut rec = Rec::new(raw);
        let v = rec.script_run(w, mode, 1);
        rec.flush_into_current();
        v
    });
    Ret::eax(r)
}

fn on_ctrl_start(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !recording(e) {
        return next.call(e, args);
    }
    let c = args.arg(Conv::Cdecl, 0);
    let _inside = InsideGuard::enter();
    let r = routed(e, || {
        let mut raw = RawMem { image: ffx_bridge::IMAGE_BASE };
        let n = u32::from(raw.read::<u16>(c + 0xc));
        let mode = u32::from(raw.read::<u8>(c + 8));
        for i in 0..n {
            let w = ffx_script::vm::bridge::atel_get_basic_work(&mut raw, i.cast_signed());
            loop {
                let mut rec = Rec::new(RawMem { image: ffx_bridge::IMAGE_BASE });
                rec.script_run(w, mode, 1);
                rec.flush_into_current();
                if raw.read::<u8>(w + 0x34) & 0x10 != 0 {
                    break;
                }
            }
        }
        for i in 0..n {
            let mut rec = Rec::new(RawMem { image: ffx_bridge::IMAGE_BASE });
            rec.decode_signal(i, -1);
            rec.flush_into_current();
        }
        let b = raw.read::<u8>(c);
        raw.write(c, b | 8);
        if n == 0 { 0 } else { c }
    });
    Ret::eax(r)
}

fn on_request_battle_end_entries(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !recording(e) {
        return next.call(e, args);
    }
    let tag = args.arg(Conv::Cdecl, 0);
    let _inside = InsideGuard::enter();
    let r = routed(e, || {
        let mut raw = RawMem { image: ffx_bridge::IMAGE_BASE };
        let c = raw.read::<u32>(raw.rebase(0x0132_6b28));
        let b = raw.read::<u32>(c + 0x48);
        if b == 0 {
            return 0;
        }
        let t = raw.read::<u32>(b + 0x24);
        if t == 0 {
            return b;
        }
        let tab = b.wrapping_add(t);
        let mut i = 0u32;
        while i < raw.read::<u32>(tab) {
            let entry_at = tab + 4 + i * 0x10;
            if raw.read::<u32>(entry_at) == tag
                || ffx_script::vm::bridge::globals::atel_get_battle_end_tag_always(&raw) != 0
            {
                let worker = u32::from(raw.read::<u16>(entry_at + 4));
                let entry = u32::from(raw.read::<u16>(entry_at + 6));
                if worker != 0xffff {
                    let req = signal::Request::new(0xffff, worker, 0, 8, entry);
                    signal::atel_regist_signal_main(&mut raw, req);
                }
                let mut rec = Rec::new(RawMem { image: ffx_bridge::IMAGE_BASE });
                rec.decode_signal(worker, -1);
                rec.flush_into_current();
            }
            i += 1;
        }
        tab
    });
    Ret::eax(r)
}

#[allow(clippy::too_many_lines)] // mirrors ffx-script helpers::atel_init_basic_work field-for-field
fn on_init_basic_work(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !recording(e) {
        return next.call(e, args);
    }
    let setup = args.arg(Conv::Cdecl, 0);
    let clear = args.arg(Conv::Cdecl, 1);
    let _inside = InsideGuard::enter();
    routed(e, || {
        let mut raw = RawMem { image: ffx_bridge::IMAGE_BASE };
        let mut rec = [0_u32; 8];
        for (k, v) in (0_u32..).zip(&mut rec) {
            *v = raw.read(setup + 4 * k);
        }
        let [active, index, l0, l1, l2, header, code, x1c] = rec;
        let w = ffx_script::vm::bridge::atel_get_basic_work(&mut raw, index.cast_signed());
        raw.write(w + 4, code);
        raw.write(w, header);
        raw.write(w + 8, x1c);
        raw.write(w + 0x2e, (index & 0xffff) as u16);
        for o in (0x0c..=0x28).step_by(4) {
            raw.write(w + o, 0_u32);
        }
        if active == 0 {
            return;
        }
        let (zero, one) = (0_u32, 1.0_f32.to_bits());
        raw.write(w + 0xb8, 0_u32);
        raw.write(w + 0xc4, 0_u32);
        raw.write(w + 0xae, (((l1 << 4) | (l0 & 0xf)) & 0xff) as u8);
        for o in (0x48..=0x7c).step_by(4) {
            raw.write(w + o, zero);
        }
        ffx_script::vm::bridge::helpers::atel_init_worker_levels(&mut raw, w, l0, l1, l2);
        let w2 = ffx_script::vm::bridge::atel_get_basic_work(&mut raw, index.cast_signed());
        raw.write(w2 + 0x94, one);
        let flags = u32::from(raw.read::<u16>(w + 0x36)) & 0xffc6 | 6;
        raw.write(
            w + 0x38,
            ((u32::from(raw.read::<u16>(w + 0x38)) & 0xe020 | 0x20) & 0xffff) as u16,
        );
        let ctx = raw.read::<u32>(raw.rebase(0x0132_6b28));
        for o in [0x84, 0x80, 0x8c, 0x88] {
            raw.write(w + o, 0_u32);
        }
        raw.write(w + 0x32, 0x040e_0000_u32);
        raw.write(w + 0x90, 0_u32);
        raw.write(w + 0x36, (flags & 0xffff) as u16);
        raw.write(w + 0xbc, 0_u32);
        let flags = if raw.read::<u16>(ctx + 0x1a) < 2 {
            flags & 0xffbf
        } else {
            flags | 0x40
        };
        raw.write(w + 0x94, one);
        raw.write(w + 0x36, (flags & 0xffff) as u16);
        raw.write(w + 0x98, zero);
        raw.write(w + 0xb4, (-10000.0_f32).to_bits());
        raw.write(w + 0x36, ((flags & 0x7f | 0x800) & 0xffff) as u16);
        raw.write(w + 0xa8, 0_u16);
        raw.write(w + 0x9c, 0_u32);
        raw.write(w + 0x3c, 0_u32);
        raw.write(w + 0xad, 0_u8);
        raw.write(w + 0x44, 0_u32);
        raw.write(w + 0xaf, 0xf_u8);
        raw.write(w + 0xaa, 0_u8);
        raw.write(w + 0x40, u32::MAX);
        let kind = raw.read::<u8>(raw.read::<u32>(w));
        let mv = match kind {
            4 => 0,
            5 | 6 => w + 0x284,
            _ => w + 0x558,
        };
        if kind == 4 {
            raw.write(w + 0x34, 0x48e_u16);
        }
        if kind == 1 {
            for k in 0..2 {
                raw.write(w + 0xaf4 + 4 * k, 0_u32);
                raw.write(w + 0xafc + 4 * k, 0_u32);
                raw.write(w + 0xb04 + 2 * k, 0_u16);
                raw.write(w + 0xb08 + 4 * k, 1_u32);
            }
            raw.write(w + 0xb14, 0_u16);
            raw.write(w + 0x34, raw.read::<u16>(w + 0x34) | 0x80);
            for o in (0xb18..=0xb54).step_by(4) {
                raw.write(w + o, zero);
            }
        }
        if matches!(kind, 1 | 2 | 3 | 5 | 6) {
            for o in (0..=0x24).step_by(4) {
                raw.write(mv + o, zero);
            }
            raw.write(mv + 0x28, 0xffff_u16);
            raw.write(mv + 0x2c, (-1.0_f32).to_bits());
            for o in [0x30, 0x34, 0x38] {
                raw.write(mv + o, zero);
            }
            // pi / 3
            raw.write(mv + 0x3c, 0x3f86_0a92_u32);
            raw.write(mv + 0x4c, 0x3f86_0a92_u32);
            let [x44, x40, x48, x1c]: [f32; 4] = if kind == 1 {
                [1.0, 2.0, 1.5, 5.0]
            } else {
                [0.0, 0.0, 1.0, -1.0]
            };
            raw.write(mv + 0x44, x44.to_bits());
            raw.write(mv + 0x40, x40.to_bits());
            raw.write(mv + 0x48, x48.to_bits());
            raw.write(mv + 0x1c, x1c.to_bits());
            if kind == 1 {
                raw.write(w + 0xb16, 10_u16);
                for o in (0xae0..=0xaf0).step_by(4) {
                    raw.write(w + o, 0_u32);
                }
            }
        }
        match raw.read::<u8>(header) {
            1 => raw.write(w + 0xab, 0xf7_u8),
            2 | 3 | 5 | 6 => raw.write(w + 0xab, 0xff_u8),
            4 => raw.write(w + 0xab, 0_u8),
            _ => {}
        }
        ffx_script::vm::bridge::helpers::atel_init_free_signals(&mut raw, w);
        if clear != 0 {
            let hdr = raw.read::<u32>(w);
            let (mut at, mut len) = (0_u32, 0_u32);
            let vars = raw.read::<u32>(hdr + 0x2c);
            if vars != 0 {
                at = raw.read::<u32>(w + 4).wrapping_add(vars);
                len = raw.read::<u32>(hdr + 0x10);
            }
            let private = raw.read::<u32>(w + 0xb8);
            if private != 0 {
                len = raw.read::<u32>(hdr + 0x10);
                at = private;
            }
            if at != 0 && len.cast_signed() > 0 {
                for k in 0..len {
                    raw.write(at.wrapping_add(k), 0_u8);
                }
            }
        }
        let levels = [0x16c, 0x16a, 0x168].map(|o| u32::from(raw.read::<u16>(w + o)));
        let mut req = signal::Request([0xffff, index, 0, 7, 0, levels[0], levels[1], levels[2]]);
        if index != 0xffff {
            signal::atel_regist_signal_main(&mut raw, req);
        }
        req.0[4] = 1;
        req.0[3] = 0;
        if index != 0xffff {
            signal::atel_regist_signal_main(&mut raw, req);
        }
        let mut rec = Rec::new(RawMem { image: ffx_bridge::IMAGE_BASE });
        rec.decode_signal(index, 10);
        rec.flush_into_current();
    });
    Ret::VOID
}

fn on_exec_return2(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !recording(e) {
        return next.call(e, args);
    }
    let i = args.arg(Conv::Cdecl, 0);
    let lvl = args.arg(Conv::Cdecl, 1);
    let reset = args.arg(Conv::Cdecl, 2);
    let _inside = InsideGuard::enter();
    routed(e, || {
        use ffx_script::vm::{level, worker};
        let mut raw = RawMem { image: ffx_bridge::IMAGE_BASE };
        let w = ffx_script::vm::bridge::atel_get_basic_work(&mut raw, i.cast_signed());
        if raw.read::<u8>(w + worker::LEVEL) == 0 {
            return;
        }
        let cur = raw.read::<u32>(w + signal::sigwork::CURRENT);
        if cur != 0 && raw.read::<u8>(cur + signal::sig::KIND) == 2 {
            let l = u32::from(raw.read::<u8>(cur + signal::sig::LEVEL) & 0xf);
            let from = u32::from(raw.read::<u16>(w + worker::ID));
            let to = u32::from(raw.read::<u16>(cur + signal::sig::FROM));
            let entry = u32::from(raw.read::<u16>(cur + signal::sig::ENTRY));
            if to != 0xffff {
                signal::atel_regist_signal_main(&mut raw, signal::Request::new(from, to, 3, l, entry));
            }
        }
        let cur = raw.read::<u32>(w + signal::sigwork::CURRENT);
        if cur != 0 {
            signal::atel_free_signal(&mut raw, i, cur);
        }
        raw.write(w + signal::sigwork::CURRENT, 0_u32);
        if lvl.cast_signed() >= 0 {
            signal::atel_cancel_signals(&mut raw, w, lvl.cast_signed(), 2);
        }
        let mut rec = Rec::new(RawMem { image: ffx_bridge::IMAGE_BASE });
        rec.decode_signal(i, 10);
        rec.flush_into_current();
        if reset != 0 {
            let n = raw.read::<u8>(w + worker::LEVEL);
            let k = raw.read::<u8>(raw.read::<u32>(w + worker::HEADER));
            let l = w + worker::LEVELS + ffx_script::vm::level_index(k, i32::from(n)) * level::SIZE;
            signal::atel_reset_level(&mut raw, w, u32::from(n));
            signal::atel_change_level_header(&mut raw, w, l);
            let hdr = raw.read::<u32>(w + worker::HEADER);
            let block = raw.read::<u32>(w + worker::BLOCK);
            let table = raw.read::<u32>(hdr + 0x20);
            let off = raw.read::<u32>(table.wrapping_add(4).wrapping_add(block));
            let pc = raw.read::<u32>(block + 0x30).wrapping_add(block).wrapping_add(off);
            raw.write(l + signal::siglevel::RUNNING, 0_u8);
            raw.write(l + level::PC, pc);
        }
        let f = raw.read::<u16>(w + worker::FLAGS) | 0x10;
        raw.write(w + worker::FLAGS, f);
    });
    Ret::VOID
}

/// What a [`Rec`] has written and touched (shared with the instruction trace's closure).
#[derive(Default)]
struct State {
    log: Vec<u8>,
    touched: Vec<u32>,
    dirty: Vec<u32>,
    /// Lines the interpreter wrote this run, as they were last seen (`W` or `A`).
    run: Vec<(u32, [u8; LINE as usize])>,
}

/// A host over `inner` that logs what the interpreter touches and calls (the module's format).
pub struct Rec<H> {
    /// The game.
    pub inner: H,
    st: std::rc::Rc<std::cell::RefCell<State>>,
}

impl<H: run::NativeHost> Rec<H> {
    /// A recorder over `inner` with an empty log.
    pub fn new(inner: H) -> Self {
        Self {
            inner,
            st: std::rc::Rc::default(),
        }
    }


    /// `Script_Run` recorded (`R` … `E`).
    pub fn script_run(&mut self, w: u32, mode: u32, callbacks: u32) -> u32 {
        self.st.borrow_mut().run.clear();
        self.tag(b'R', &[w, mode, callbacks]);
        let st = std::rc::Rc::clone(&self.st);
        let r = run::script_run_traced(self, &mut RecNatives, w, mode, callbacks, |op, operand| {
            let insn = (u32::from(op) << 24) | (operand & 0x00ff_ffff);
            let mut s = st.borrow_mut();
            s.log.push(b'I');
            s.log.extend_from_slice(&insn.to_le_bytes());
        });
        self.end(r);
        r
    }

    /// `AtelDecodeSignal` recorded (`D` … `E`).
    pub fn decode_signal(&mut self, id: u32, lvl: i32) {
        self.st.borrow_mut().run.clear();
        self.tag(b'D', &[id, lvl.cast_unsigned()]);
        signal::atel_decode_signal(self, id, lvl);
        self.end(0);
    }

    fn end(&mut self, r: u32) {
        self.close_epoch();
        self.tag(b'E', &[r]);
    }

    fn tag(&self, t: u8, words: &[u32]) {
        let mut s = self.st.borrow_mut();
        s.log.push(t);
        for w in words {
            s.log.extend_from_slice(&w.to_le_bytes());
        }
    }

    fn line(&self, s: &mut State, t: u8, line: u32) -> [u8; LINE as usize] {
        let mut b = [0u8; LINE as usize];
        self.inner.read_bytes(line, &mut b);
        s.log.push(t);
        s.log.extend_from_slice(&line.to_le_bytes());
        s.log.extend_from_slice(&b);
        b
    }

    /// Seeds the lines of `[addr, addr + len)` not touched yet this epoch (before the access);
    /// marks them written with `write`.
    fn touch(&self, addr: u32, len: usize, write: bool) {
        if len == 0 {
            return;
        }
        let mut s = self.st.borrow_mut();
        let first = addr & !(LINE - 1);
        let last = addr.wrapping_add(u32::try_from(len - 1).unwrap_or(u32::MAX)) & !(LINE - 1);
        let mut l = first;
        loop {
            if !s.touched.contains(&l) {
                s.touched.push(l);
                let _ = self.line(&mut s, b'S', l);
            }
            if write && !s.dirty.contains(&l) {
                s.dirty.push(l);
            }
            if l == last {
                break;
            }
            l = l.wrapping_add(LINE);
        }
    }

    /// Logs the epoch's written lines as they are now and starts a new epoch (before an external
    /// call, and at the end).
    fn close_epoch(&self) {
        let mut s = self.st.borrow_mut();
        let dirty = std::mem::take(&mut s.dirty);
        for l in dirty {
            let b = self.line(&mut s, b'W', l);
            match s.run.iter_mut().find(|(a, _)| *a == l) {
                Some(e) => e.1 = b,
                None => s.run.push((l, b)),
            }
        }
        s.touched.clear();
    }

    /// After an external call: the lines the interpreter wrote this run that the call changed (`A`).
    fn after_external(&self) {
        let mut s = self.st.borrow_mut();
        let mut changed = Vec::new();
        for (l, seen) in &s.run {
            let mut b = [0u8; LINE as usize];
            self.inner.read_bytes(*l, &mut b);
            if b != *seen {
                changed.push((*l, b));
            }
        }
        for (l, b) in changed {
            s.log.push(b'A');
            s.log.extend_from_slice(&l.to_le_bytes());
            s.log.extend_from_slice(&b);
            if let Some(e) = s.run.iter_mut().find(|(a, _)| *a == l) {
                e.1 = b;
            }
        }
    }

    fn flush_into_current(self) {
        let mut l = logs();
        if l.cut {
            return;
        }
        let s = self.st.borrow();
        if l.current.len() + s.log.len() > MAX_LOG {
            l.current.push(b'X');
            l.cut = true;
            return;
        }
        l.current.extend_from_slice(&s.log);
    }
}

impl<H: run::NativeHost> Mem for Rec<H> {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) {
        self.touch(addr, out.len(), false);
        self.inner.read_bytes(addr, out);
    }
    fn write_bytes(&mut self, addr: u32, data: &[u8]) {
        self.touch(addr, data.len(), true);
        self.inner.write_bytes(addr, data);
    }
    fn image_base(&self) -> u32 {
        self.inner.image_base()
    }
}

impl<H: run::NativeHost> Host for Rec<H> {
    fn call(&mut self, addr: u32, args: &[u32]) -> u32 {
        self.close_epoch();
        let r = self.inner.call(addr, args);
        let mut s = self.st.borrow_mut();
        s.log.push(b'C');
        s.log.extend_from_slice(&addr.to_le_bytes());
        s.log.push(u8::try_from(args.len()).unwrap_or(u8::MAX));
        for a in args {
            s.log.extend_from_slice(&a.to_le_bytes());
        }
        s.log.extend_from_slice(&r.to_le_bytes());
        drop(s);
        self.after_external();
        r
    }
}

/// The natives. The game's wrappers (`Script_CallNative`, `Script_PollNative`, `Script_FinishNative`,
/// as ffx-rust has them in `run.rs`) are interpreter work and run here over the recording host: the
/// table read, the group-6 `FLAGS2` write, the push of the result. Only the native handler itself
/// runs on the game, unrecorded inside, as one external call; its `EAX` (or `ST0` as `f32` bits) is
/// logged, so the C# VM makes the same writes itself.
struct RecNatives;

/// Native result kinds in `F`.
const RESULT_NONE: u8 = 0;
const RESULT_INT: u8 = 1;
const RESULT_FLOAT: u8 = 2;

/// The `ffx.sym` address of a handler at `f` (as `run.rs`'s `sym_of`).
fn sym_of(host: &impl Mem, f: u32) -> u32 {
    f.wrapping_sub(host.image_base()).wrapping_add(0x0040_0000)
}

/// An integer handler on the game: its Rust version or the original (as `run.rs`'s `call_int`).
fn handler_int<H: run::NativeHost>(host: &mut H, f: u32, w: u32, args: u32, s: u32, n: usize) -> u32 {
    use ffx_script::vm::bridge::native::{Native, find};
    match find::<H>(sym_of(host, f)) {
        Some(Native::Int(r)) => r(host, w, args, s),
        _ => host.call(f, &[w, args, s][..n]),
    }
}

/// A float handler on the game: its `ST0` stored as `f32` bits (as `Script_FinishNative` does).
fn handler_float<H: run::NativeHost>(host: &mut H, f: u32, w: u32, args: u32, s: u32) -> u32 {
    use ffx_script::vm::bridge::native::{Native, find};
    let x = match find::<H>(sym_of(host, f)) {
        Some(Native::Float(r)) => r(host, w, args, s),
        _ => host.call_float(f, &[w, args, s]),
    };
    ffx_bridge::x87::store(x)
}

impl<H: run::NativeHost> Natives<Rec<H>> for RecNatives {
    fn start(&mut self, host: &mut Rec<H>, id: u32, worker: u32, args: u32, stack: u32) {
        // Script_CallNative: the group 6 flag and the table read are the interpreter's
        if id >> 12 == 6 {
            let f = host.read::<u16>(worker + ffx_script::vm::worker::FLAGS2);
            if f & 0x10 == 0 {
                host.write(worker + ffx_script::vm::worker::FLAGS2, f | 0x20);
            }
        }
        let f: u32 = host.read(run::script_native_entry(host, id));
        host.close_epoch();
        let r = if f == 0 {
            0
        } else {
            handler_int(&mut host.inner, f, worker, args, stack, 3)
        };
        host.tag(b'N', &[id, worker, args, stack, r]);
        host.after_external();
    }
    fn poll(&mut self, host: &mut Rec<H>, id: u32, worker: u32, args: u32) -> u8 {
        let f: u32 = host.read(run::script_native_entry(host, id) + 4);
        host.close_epoch();
        let p = if f == 0 {
            5
        } else {
            handler_int(&mut host.inner, f, worker, args, 0, 2)
        }
        .to_le_bytes()[0];
        host.tag(b'P', &[id, worker, args]);
        host.st.borrow_mut().log.push(p);
        host.after_external();
        p
    }
    fn finish(&mut self, host: &mut Rec<H>, id: u32, worker: u32, args: u32, stack: u32) {
        let e = run::script_native_entry(host, id);
        let ff: u32 = host.read(e + 8);
        let fi: u32 = if ff == 0 { host.read(e + 0xc) } else { 0 };
        host.close_epoch();
        let (kind, v) = if ff != 0 {
            (RESULT_FLOAT, handler_float(&mut host.inner, ff, worker, args, stack))
        } else if fi != 0 {
            (RESULT_INT, handler_int(&mut host.inner, fi, worker, args, stack, 3))
        } else {
            (RESULT_NONE, 0)
        };
        host.tag(b'F', &[id, worker, args, stack]);
        {
            let mut s = host.st.borrow_mut();
            s.log.push(kind);
            s.log.extend_from_slice(&v.to_le_bytes());
        }
        host.after_external();
        // the push is Script_FinishNative's own (interpreter) write
        if kind == RESULT_FLOAT {
            ffx_script::vm::bridge::atel_push_stack_float(host, stack, v);
        } else {
            ffx_script::vm::bridge::atel_push_stack_integer(host, stack, v);
        }
    }
}

#[cfg(test)]
mod tests {
    //! The recorder over a synthetic world, with ffx-rust's own interpreter. The log is also the
    //! .NET replay test's input (`game/FFXU.Game.Tests/Fixtures/atel-shadow.bin`, regenerated with
    //! `FFXU_WRITE_ATEL_FIXTURE=<path>`).

    use super::*;
    use ffx_bridge::VecMem;

    /// A game with no functions: calls answer 0 and the one native pushes 7 (int) after one poll
    /// that says "not yet".
    struct World {
        mem: VecMem,
        calls: Vec<(u32, Vec<u32>)>,
        polls: u32,
    }

    impl Mem for World {
        fn read_bytes(&self, addr: u32, out: &mut [u8]) {
            self.mem.read_bytes(addr, out);
        }
        fn write_bytes(&mut self, addr: u32, data: &[u8]) {
            self.mem.write_bytes(addr, data);
        }
        fn image_base(&self) -> u32 {
            ffx_bridge::IMAGE_BASE
        }
    }

    impl Host for World {
        fn call(&mut self, addr: u32, args: &[u32]) -> u32 {
            self.calls.push((addr, args.to_vec()));
            // the native table's entries: start does nothing, poll says done on its second call,
            // the int result 7
            match addr {
                START => 0,
                POLL => {
                    self.polls += 1;
                    if self.polls >= 2 { 1 } else { 0 }
                }
                RESULT => 7,
                _ => 0,
            }
        }
    }

    impl run::NativeHost for World {
        fn call_float(&mut self, _addr: u32, _args: &[u32]) -> f64 {
            f64::NAN
        }
        fn scratch(&mut self) -> u32 {
            SCRATCH
        }
    }

    const BASE: u32 = 0x0030_0000;
    const W0: u32 = BASE;
    const BLOCK: u32 = 0x0034_0000;
    const HEADER: u32 = BLOCK + 0x100;
    const VARS: u32 = BLOCK + 0x200;
    const CODE: u32 = BLOCK + 0x1000;
    const TABLE: u32 = 0x0036_0000;
    const START: u32 = 0x0037_0000;
    const POLL: u32 = 0x0037_0010;
    const RESULT: u32 = 0x0037_0020;
    const SCRATCH: u32 = 0x0038_0000;
    const CTRL: u32 = 0x0132_5ba0;

    fn world() -> World {
        let mut m = VecMem::new(0x0030_0000, 0x0110_0000);
        let w32 = |m: &mut VecMem, a: u32, v: u32| m.write(a, v);
        w32(&mut m, 0x0132_6b28, CTRL); // context
        w32(&mut m, 0x0132_6bd8, 1f32.to_bits()); // game speed
        w32(&mut m, 0x00c5_2740, 1); // the run mutex exists
        m.write(CTRL + 0x0c, 1_u16); // actors
        m.write(CTRL + 0x10, 1_u16); // workers
        w32(&mut m, CTRL + 0x1c, BASE);
        w32(&mut m, BLOCK + 0x30, CODE - BLOCK);
        w32(&mut m, HEADER + 0x14, VARS - BLOCK);
        w32(&mut m, W0, HEADER);
        w32(&mut m, W0 + 4, BLOCK);
        m.write(W0 + 0x34, 6_u16); // runs, not stopped by battles
        w32(&mut m, W0 + 0x94, 1f32.to_bits());
        // variable 0: i32 in storage 5 at 0, one element
        w32(&mut m, VARS, (5 << 28) | (5 << 25));
        m.write(VARS + 4, 1_u16);
        // native 0x1001: group 1's table, entry 1
        w32(&mut m, 0x0132_8558 + 4, TABLE);
        w32(&mut m, TABLE + 0x10, START);
        w32(&mut m, TABLE + 0x14, POLL);
        w32(&mut m, TABLE + 0x1c, RESULT);
        // 2 + 3 → var 0; native 1001 (waits one update) → add 1 → var 0; end
        let code = [
            0xae, 2, 0, 0xae, 3, 0, 0x14, 0xa0, 0, 0, //
            0xb5, 0x01, 0x10, 0xae, 1, 0, 0x14, 0xa0, 0, 0, 0x3c,
        ];
        m.write_bytes(CODE, &code);
        w32(&mut m, W0 + 0x12c + 0x18, CODE);
        World {
            mem: m,
            calls: Vec::new(),
            polls: 0,
        }
    }

    #[test]
    fn script_run_logs_seeds_writes_calls_and_instructions() {
        let mut rec = Rec::new(world());
        assert_eq!(rec.script_run(W0, 0, 0), 0); // speed 1 from 0: not "reached 1"
        assert_eq!(rec.inner.mem.read::<u32>(W0 + 0x48), 5);
        let first = rec.st.borrow().log.clone();
        // the native polled "not yet": the level waits at the native
        assert_eq!(rec.inner.mem.read::<u8>(W0 + 0x12c + 0x1e), 1);
        rec.script_run(W0, 0, 0);
        assert_eq!(rec.inner.mem.read::<u32>(W0 + 0x48), 8);
        let log = rec.st.borrow().log.clone();
        let tags: Vec<u8> = scan(&log).into_iter().map(|(t, _)| t).collect();
        let ops: Vec<u8> = scan(&log)
            .into_iter()
            .filter(|(t, _)| *t == b'I')
            .map(|(_, at)| log[at + 4])
            .collect();
        // after the native the run does not go on (no "run on" bit): it stops once the stack is empty
        assert_eq!(ops, [0x2e, 0x2e, 0x14, 0x20, 0x35, 0x35, 0x2e, 0x14, 0x20]);
        // calls: lock, unlock per run; native start, two polls, the result
        let count = |t: u8| tags.iter().filter(|&&x| x == t).count();
        assert_eq!((count(b'R'), count(b'E'), count(b'N'), count(b'P'), count(b'F')), (2, 2, 1, 2, 1));
        assert!(count(b'S') > 0 && count(b'W') > 0);
        // the native's poll and finish run before any opcode of the second run, so nothing the
        // interpreter wrote in that run is changed by a native: no `A`
        assert_eq!(count(b'A'), 0);
        // F carries the handler's result (int 7). Its push is the interpreter's own write (logged in
        // W lines, not as something the call changed), and 7 + 1 is the 8 stored in var 0 above.
        let f = scan(&log).into_iter().find(|(t, _)| *t == b'F').map(|(_, at)| at).unwrap();
        assert_eq!(log[f + 17], RESULT_INT);
        assert_eq!(u32::from_le_bytes(log[f + 18..f + 22].try_into().unwrap()), 7);
        assert!(first.len() < log.len());
        if let Some(path) = std::env::var_os("FFXU_WRITE_ATEL_FIXTURE") {
            std::fs::write(path, &log).expect("fixture written");
        }
    }

    #[test]
    fn decode_signal_logs_its_call() {
        let mut rec = Rec::new(world());
        rec.decode_signal(0, -1);
        let log = rec.st.borrow().log.clone();
        let tags: Vec<u8> = scan(&log).into_iter().map(|(t, _)| t).collect();
        assert_eq!(tags.first(), Some(&b'D'));
        assert_eq!(tags.last(), Some(&b'E'));
    }

    /// Serializes tests that toggle the global `ON` flag and inspect `LOGS`.
    static SHADOW_TEST_LOCK: Mutex<()> = Mutex::new(());

    #[test]
    fn direct_rust_script_callers_are_recorded() {
        let _guard = SHADOW_TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        use ffx_host::table::{Entry, Port};

        fn noop(_: &mut Exec, _: &Args) -> Ret {
            Ret::eax(0)
        }

        const CB_NOOP: u32 = 0x0040_1000;
        let prev_on = ON.swap(true, Ordering::Relaxed);
        let mut table = ffx_host::ports::table();
        // Stub Win32-backed mutex lock/unlock and ctrl run begin/end callbacks.
        for (addr, words) in [(run::MUTEX_LOCK, 1), (run::MUTEX_UNLOCK, 1), (CB_NOOP, 2)] {
            table.register(
                addr,
                Entry {
                    name: "test_noop",
                    conv: Conv::Cdecl,
                    words,
                    port: Port::Exec(noop),
                },
            );
        }
        register(&mut table);
        let mut exec = crate::test_support::test_exec(table);

        // Set up ctrl work 0 + 1 worker in arena memory (inside 0x0040_0000..0x0277_d000).
        const ARENA_BASE: u32 = 0x0200_0000;
        const WORKER0: u32 = ARENA_BASE;
        const BLK: u32 = ARENA_BASE + 0x4000;
        const HDR: u32 = BLK + 0x100;
        const C_CODE: u32 = BLK + 0x1000;
        const BTL_TAB: u32 = BLK + 0x2000;
        {
            let mut m = exec.mem();
            m.write(0x0132_6b28u32, CTRL);
            m.write(0x0132_6bd8u32, 1f32.to_bits());
            m.write(0x00c5_2740u32, 1u32); // run mutex exists
            m.write(CTRL + 0x0c, 1u16); // actors
            m.write(CTRL + 0x10, 1u16); // workers
            m.write(CTRL + 0x1c, WORKER0);
            m.write(CTRL + 0x48, BLK);
            m.write(CTRL + 0x58, CB_NOOP); // run_begin callback
            m.write(CTRL + 0x5c, CB_NOOP); // run_end callback
            m.write(BLK + 0x24, BTL_TAB - BLK); // battle-end table offset
            m.write(BLK + 0x30, C_CODE - BLK);
            m.write(WORKER0, HDR);
            m.write(WORKER0 + 4, BLK);
            m.write(WORKER0 + 0x34, 6u16); // active
            m.write(WORKER0 + 0x94, 1f32.to_bits());
            // Single `0x3c` (end) opcode so Script_Run finishes cleanly in 1 step.
            m.write(C_CODE, 0x3cu8);
            m.write(WORKER0 + 0x12c + 0x18, C_CODE);
            // Battle-end table: 1 entry with tag=7, worker=0, entry=0.
            m.write(BTL_TAB, 1u32);
            m.write(BTL_TAB + 4, 7u32);
            m.write(BTL_TAB + 8, 0u16);
            m.write(BTL_TAB + 10, 0u16);
        }

        // 1. AtelDecodeCommand (0x0086_41c0, called by ffx-battle): calls script_run directly in Rust.
        logs().current.clear();
        exec.call_cdecl(0x0086_41c0, &[0, 0]).expect("AtelDecodeCommand");
        let tags1: Vec<u8> = scan(&logs().current).into_iter().map(|(t, _)| t).collect();
        assert!(
            tags1.contains(&b'R') && tags1.contains(&b'E'),
            "AtelDecodeCommand must record R..E in shadow log, got {tags1:?}"
        );

        // 2. Atel_CtrlStart (0x0086_83e0): calls script_run + atel_decode_signal directly in Rust.
        exec.mem().write(WORKER0 + 0x34, 0x16u16); // bit 0x10 set so init loop exits after 1 run
        exec.mem().write(WORKER0 + 0x12c + 0x18, C_CODE);
        logs().current.clear();
        exec.call_cdecl(0x0086_83e0, &[CTRL]).expect("Atel_CtrlStart");
        let tags2: Vec<u8> = scan(&logs().current).into_iter().map(|(t, _)| t).collect();
        assert!(
            tags2.contains(&b'R') && tags2.contains(&b'D'),
            "Atel_CtrlStart must record both R and D in shadow log, got {tags2:?}"
        );

        // 3. Atel_RequestBattleEndEntries (0x0086_e8d0): calls atel_decode_signal directly in Rust.
        logs().current.clear();
        exec.call_cdecl(0x0086_e8d0, &[7])
            .expect("Atel_RequestBattleEndEntries");
        let tags3: Vec<u8> = scan(&logs().current).into_iter().map(|(t, _)| t).collect();
        assert!(
            tags3.contains(&b'D') && tags3.contains(&b'E'),
            "Atel_RequestBattleEndEntries must record D..E in shadow log, got {tags3:?}"
        );

        logs().current.clear();
        ON.store(prev_on, Ordering::Relaxed);
    }

    #[test]
    fn init_basic_work_decode_is_recorded() {
        let _guard = SHADOW_TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        let prev_on = ON.swap(true, Ordering::Relaxed);
        let mut table = ffx_host::ports::table();
        register(&mut table);
        let mut exec = crate::test_support::test_exec(table);

        const ARENA_BASE: u32 = 0x0200_0000;
        const WORKER0: u32 = ARENA_BASE;
        const BLK: u32 = ARENA_BASE + 0x4000;
        const HDR: u32 = BLK + 0x100;
        const ENTRIES: u32 = BLK + 0x200;
        const C_CODE: u32 = BLK + 0x1000;
        const SETUP_ACTIVE: u32 = ARENA_BASE + 0x6000;
        const SETUP_INACTIVE: u32 = ARENA_BASE + 0x6040;
        {
            let mut m = exec.mem();
            m.write(0x0132_6b28u32, CTRL);
            m.write(CTRL + 0x0c, 1u16); // actors
            m.write(CTRL + 0x10, 1u16); // workers
            m.write(CTRL + 0x1c, WORKER0);
            m.write(CTRL + 0x1a, 2u16); // battle ctrl so FLAGS2 bit 0x40 is set (no battle-check call)
            m.write(BLK + 0x30, C_CODE - BLK);
            // Type 4 worker header: entry table at +0x20 with entries 0 and 1.
            m.write(HDR, 4u8);
            m.write(HDR + 0x20, ENTRIES - BLK);
            m.write(ENTRIES, 0u32);
            m.write(ENTRIES + 4, 4u32);
            // Active setup record: [active=1, index=0, l0=0, l1=0, l2=0, header, code, x1c=0].
            for (k, v) in [1u32, 0, 0, 0, 0, HDR, BLK, 0].into_iter().enumerate() {
                m.write(SETUP_ACTIVE + 4 * u32::try_from(k).unwrap(), v);
            }
            for (k, v) in [0u32, 0, 0, 0, 0, HDR, BLK, 0].into_iter().enumerate() {
                m.write(SETUP_INACTIVE + 4 * u32::try_from(k).unwrap(), v);
            }
        }

        // Active worker: AtelInitBasicWork queues signals 7 & 0 and decodes at level 10.
        logs().current.clear();
        exec.call_cdecl(INIT_BASIC_WORK, &[SETUP_ACTIVE, 0])
            .expect("AtelInitBasicWork(active)");
        let log = logs().current.clone();
        let records = scan(&log);
        let tags: Vec<u8> = records.iter().map(|(t, _)| *t).collect();
        assert!(
            tags.contains(&b'D') && tags.contains(&b'W') && tags.contains(&b'E'),
            "AtelInitBasicWork must record D..W..E in shadow log, got {tags:?}"
        );
        let d_at = records.iter().find(|(t, _)| *t == b'D').unwrap().1;
        let id = u32::from_le_bytes(log[d_at + 1..d_at + 5].try_into().unwrap());
        let lvl = i32::from_le_bytes(log[d_at + 5..d_at + 9].try_into().unwrap());
        assert_eq!((id, lvl), (0, 10));
        // Level-7 Init signal must have started on the worker.
        assert_eq!(exec.mem().read::<u8>(WORKER0 + 0x32), 7);

        // Inactive worker: returns early without calling atel_decode_signal.
        logs().current.clear();
        exec.call_cdecl(INIT_BASIC_WORK, &[SETUP_INACTIVE, 0])
            .expect("AtelInitBasicWork(inactive)");
        assert!(
            logs().current.is_empty(),
            "inactive AtelInitBasicWork must not record a decode"
        );

        logs().current.clear();
        ON.store(prev_on, Ordering::Relaxed);
    }

    #[test]
    fn exec_return2_decode_is_recorded() {
        let _guard = SHADOW_TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        let prev_on = ON.swap(true, Ordering::Relaxed);
        let mut table = ffx_host::ports::table();
        register(&mut table);
        let mut exec = crate::test_support::test_exec(table);

        const ARENA_BASE: u32 = 0x0200_0000;
        const WORKER0: u32 = ARENA_BASE;
        const BLK: u32 = ARENA_BASE + 0x4000;
        const HDR: u32 = BLK + 0x100;
        const ENTRIES: u32 = BLK + 0x200;
        const C_CODE: u32 = BLK + 0x1000;
        const SIG_NODE: u32 = ARENA_BASE + 0x6000;
        {
            let mut m = exec.mem();
            m.write(0x0132_6b28u32, CTRL);
            m.write(CTRL + 0x0c, 1u16);
            m.write(CTRL + 0x10, 1u16);
            m.write(CTRL + 0x1c, WORKER0);
            m.write(BLK + 0x30, C_CODE - BLK);
            m.write(HDR, 4u8);
            m.write(HDR + 0x20, ENTRIES - BLK);
            m.write(ENTRIES, 0u32);
            m.write(ENTRIES + 4, 4u32);
            m.write(WORKER0, HDR);
            m.write(WORKER0 + 4, BLK);
            m.write(WORKER0 + 0x2e, 0u16);
            m.write(WORKER0 + 0x32, 1u8); // non-zero request level so AtelExecReturn2 runs
            m.write(WORKER0 + 0x34, 0x0eu16); // active + runs in battle + takes signals
            m.write(WORKER0 + 0x36, 0x40u16); // battle flag
            // One queued request node at level 3 (state=1 queued, unseen bit 0x80).
            m.write(WORKER0 + signal::sigwork::QUEUE, SIG_NODE);
            m.write(SIG_NODE + signal::sig::ENTRY, 1u16);
            m.write(SIG_NODE + signal::sig::FROM, 0xffffu16);
            m.write(SIG_NODE + signal::sig::TO, 0u16);
            m.write(SIG_NODE + signal::sig::LEVEL, 0x93u8);
            m.write(SIG_NODE + signal::sig::KIND, 0u8);
        }

        // Request level != 0: AtelExecReturn2 delegates to AtelExecReturn and records D(0, 10).
        logs().current.clear();
        exec.call_cdecl(EXEC_RETURN2, &[0, 0, 0])
            .expect("AtelExecReturn2(active)");
        let log = logs().current.clone();
        let records = scan(&log);
        let tags: Vec<u8> = records.iter().map(|(t, _)| *t).collect();
        assert!(
            tags.contains(&b'D') && tags.contains(&b'W') && tags.contains(&b'E'),
            "AtelExecReturn2 must record D..W..E in shadow log, got {tags:?}"
        );
        let d_at = records.iter().find(|(t, _)| *t == b'D').unwrap().1;
        let id = u32::from_le_bytes(log[d_at + 1..d_at + 5].try_into().unwrap());
        let lvl = i32::from_le_bytes(log[d_at + 5..d_at + 9].try_into().unwrap());
        assert_eq!((id, lvl), (0, 10));
        // FLAGS bit 0x10 set by AtelExecReturn, and queued level-3 signal decoded.
        assert_ne!(exec.mem().read::<u16>(WORKER0 + 0x34) & 0x10, 0);
        assert_eq!(exec.mem().read::<u8>(WORKER0 + 0x32), 3);

        // Request level == 0: AtelExecReturn2 is a no-op and must not record a decode.
        exec.mem().write(WORKER0 + 0x32, 0u8);
        logs().current.clear();
        exec.call_cdecl(EXEC_RETURN2, &[0, 0, 0])
            .expect("AtelExecReturn2(level 0)");
        assert!(
            logs().current.is_empty(),
            "AtelExecReturn2 at level 0 must not record a decode"
        );

        logs().current.clear();
        ON.store(prev_on, Ordering::Relaxed);
    }

    /// B264 review: `on_init_basic_work` and `on_exec_return2` do not call the port they replace; they
    /// copy it, so that the decode inside can be recorded. Two executors over the same synthetic world
    /// run the same calls through the table, one with the chains and one without (the port alone), and
    /// after every call the worker area and the Atel globals must be byte for byte the same; the chained
    /// one must log exactly one decode for each of those calls.
    #[test]
    #[allow(clippy::too_many_lines)] // one world, one sequence of calls
    fn chained_copies_leave_the_same_memory_as_the_ports() {
        use ffx_host::arena::ArenaRef;
        let _guard = SHADOW_TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);

        const ARENA_BASE: u32 = 0x0200_0000;
        const BLK: u32 = ARENA_BASE + 0x4000;
        const HDR1: u32 = BLK + 0x100;
        const HDR4: u32 = BLK + 0x140;
        const HDR5: u32 = BLK + 0x180;
        const ENTRIES: u32 = BLK + 0x200;
        const VARS: u32 = BLK + 0x300;
        const C_CODE: u32 = BLK + 0x1000;
        const SETUP: u32 = ARENA_BASE + 0x6000;
        // the workers (three of the 0xb58 class) and the Atel globals (ctrl works, context, error,
        // the basic-work cache)
        const REGIONS: [(u32, u32); 2] = [(ARENA_BASE, 0x8000), (0x0132_5000, 0x3000)];

        fn world(m: &mut ArenaRef<'_>) {
            m.write(0x0132_6b28u32, CTRL);
            m.write(CTRL + 0x0c, 3u16); // actors
            m.write(CTRL + 0x10, 3u16); // workers
            m.write(CTRL + 0x1c, ARENA_BASE);
            m.write(BLK + 0x30, C_CODE - BLK);
            for (hdr, kind) in [(HDR1, 1u8), (HDR4, 4), (HDR5, 5)] {
                m.write(hdr, kind);
                m.write(hdr + 0x10, 16u32); // variable bytes
                m.write(hdr + 0x20, ENTRIES - BLK);
                m.write(hdr + 0x2c, VARS - BLK);
            }
            m.write(ENTRIES, 0u32);
            m.write(ENTRIES + 4, 4u32);
            for k in 0..16u32 {
                m.write(VARS + k, 0xa5u8);
            }
            // workers 0 and 2 run and take signals (bits the reset keeps), and junk the reset must clear
            m.write(ARENA_BASE + 0x34, 0x0eu16);
            m.write(ARENA_BASE + 2 * 0xb58 + 0x34, 0x0eu16);
            for o in (0x48..0x80).step_by(4) {
                m.write(ARENA_BASE + o, 0xdead_beefu32);
            }
        }
        fn snap(m: ArenaRef<'_>) -> Vec<u8> {
            let mut out = Vec::new();
            for (at, len) in REGIONS {
                let mut b = vec![0u8; len as usize];
                m.read_bytes(at, &mut b);
                out.extend_from_slice(&b);
            }
            out
        }
        fn decodes(log: &[u8]) -> Vec<(u32, i32)> {
            scan(log)
                .into_iter()
                .filter(|(t, _)| *t == b'D')
                .map(|(_, at)| {
                    let id = u32::from_le_bytes(log[at + 1..at + 5].try_into().unwrap());
                    let lvl = i32::from_le_bytes(log[at + 5..at + 9].try_into().unwrap());
                    (id, lvl)
                })
                .collect()
        }

        let prev_on = ON.swap(true, Ordering::Relaxed);
        let mut port = crate::test_support::test_exec(ffx_host::ports::table());
        let mut table = ffx_host::ports::table();
        register(&mut table);
        let mut chained = crate::test_support::test_exec(table);
        world(&mut port.mem());
        world(&mut chained.mem());
        assert_eq!(snap(port.mem()), snap(chained.mem()));

        // (address, arguments, the setup record written first if any, the decodes the chained call
        // logs, what the step covers)
        let init = |active: u32, index: u32, hdr: u32| [active, index, 1, 2, 3, hdr, BLK, 0x77];
        type Step = (u32, [u32; 5], Option<[u32; 8]>, Vec<(u32, i32)>, &'static str);
        let steps: Vec<Step> = vec![
            (INIT_BASIC_WORK, [SETUP, 1, 0, 0, 0], Some(init(1, 0, HDR1)), vec![(0, 10)], "init kind 1, clear"),
            (INIT_BASIC_WORK, [SETUP, 0, 0, 0, 0], Some(init(1, 1, HDR4)), vec![(1, 10)], "init kind 4"),
            (INIT_BASIC_WORK, [SETUP, 1, 0, 0, 0], Some(init(1, 2, HDR5)), vec![(2, 10)], "init kind 5, clear"),
            (INIT_BASIC_WORK, [SETUP, 1, 0, 0, 0], Some(init(0, 2, HDR5)), vec![], "init inactive"),
            // REQEW from worker 1 to worker 0 at level 9, entry 1; worker 0 starts it
            (0x0086_e990, [1, 0, 2, 9, 1], None, vec![], "register REQEW 1 -> 0"),
            (DECODE_SIGNAL, [0, u32::MAX, 0, 0, 0], None, vec![(0, -1)], "decode 0"),
            // the end of the REQEW: reply to 1, free, cancel above 7, decode, reset to entry 1
            (EXEC_RETURN2, [0, 7, 1, 0, 0], None, vec![(0, 10)], "return 0, reply + cancel + reset"),
            (EXEC_RETURN2, [1, u32::MAX, 0, 0, 0], None, vec![(1, 10)], "return 1, no cancel or reset"),
            (EXEC_RETURN2, [2, 0, 1, 0, 0], None, vec![(2, 10)], "return 2 (small), cancel + reset"),
        ];
        for (addr, args, setup, want, what) in steps {
            if let Some(rec) = setup {
                for (k, v) in (0u32..).zip(rec) {
                    port.mem().write(SETUP + 4 * k, v);
                    chained.mem().write(SETUP + 4 * k, v);
                }
            }
            let words = if addr == 0x0086_e990 { &args[..] } else { &args[..3] };
            logs().current.clear();
            let a = port.call_cdecl(addr, words).expect(what);
            assert!(logs().current.is_empty(), "{what}: the port alone logged");
            let b = chained.call_cdecl(addr, words).expect(what);
            if addr == 0x0086_e990 {
                assert_eq!(a, b, "{what}: result");
            }
            assert_eq!(decodes(&logs().current), want, "{what}: decodes logged");
            let (pa, pb) = (snap(port.mem()), snap(chained.mem()));
            if let Some(i) = pa.iter().zip(&pb).position(|(x, y)| x != y) {
                let (mut at, mut off) = (0, i);
                for (base, len) in REGIONS {
                    if off < len as usize {
                        at = base + u32::try_from(off).unwrap();
                        break;
                    }
                    off -= len as usize;
                }
                panic!("{what}: memory differs first at {at:#x}: port {:#x}, chained {:#x}", pa[i], pb[i]);
            }
        }
        // the sequence did what it says: worker 0's REQEW was answered (a reply queued on worker 1)
        // and its level reset to entry 1
        let w0_level = port.mem().read::<u8>(ARENA_BASE + 0x32);
        assert_ne!(w0_level, 0);
        let w1_queue = port.mem().read::<u32>(ARENA_BASE + 0xb58 + signal::sigwork::QUEUE);
        assert_ne!(w1_queue, 0);

        // level 0: both a no-op, nothing logged
        port.mem().write(ARENA_BASE + 0x32, 0u8);
        chained.mem().write(ARENA_BASE + 0x32, 0u8);
        logs().current.clear();
        port.call_cdecl(EXEC_RETURN2, &[0, 0, 1]).expect("level 0");
        chained.call_cdecl(EXEC_RETURN2, &[0, 0, 1]).expect("level 0");
        assert!(logs().current.is_empty());
        assert_eq!(snap(port.mem()), snap(chained.mem()));

        logs().current.clear();
        ON.store(prev_on, Ordering::Relaxed);
    }

    /// The records of a log: (tag, offset of the tag).
    fn scan(log: &[u8]) -> Vec<(u8, usize)> {
        let mut out = Vec::new();
        let mut i = 0;
        while i < log.len() {
            let t = log[i];
            out.push((t, i));
            i += 1 + match t {
                b'R' => 12,
                b'N' => 20,
                b'F' => 21,
                b'D' => 8,
                b'S' | b'W' | b'A' => 4 + LINE as usize,
                b'I' | b'E' => 4,
                b'P' => 13,
                b'C' => 5 + 4 * usize::from(log[i + 5]) + 4,
                b'X' => 0,
                _ => panic!("unknown tag {t:#x} at {i}"),
            };
        }
        out
    }
}
