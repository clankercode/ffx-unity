// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B333, double-input-speed): opt-in per-update pad trace for live input-speed diagnostics.
// Active only when FFXU_INPUT_TRACE=1 is set before ffxu_start; zero overhead otherwise.

use std::fmt::Write as _;
use std::sync::{Arc, Mutex, OnceLock};

use ffx_bridge::Mem as _;
use ffx_host::arena::ArenaMem;
use ffx_host::exec::{Exec, Next, Shared};
use ffx_host::table::{Args, Link, Ret, Table};

const TO_GET_PAD_STATUS: u32 = 0x008b_7cd0;
const TO_MENU_GET_PAD_STATUS: u32 = 0x008b_e500;

const PAD_HELD: u32 = 0x023c_44ac;
const ATEL_PRESSED: u32 = 0x0132_70d0;
const TO_FIRST: u32 = 0x025d_09d2; // [held, trg, rep] u16 x 3
const TO_SECOND: u32 = 0x025d_09e2; // [held, trg, rep] u16 x 3
const BTL_STATUS: u32 = 0x0112_a8e0;
const BTL_WINDOW_OPEN: u32 = 0x023c_c08c;
const BTL_ACTION_DEPTH: u32 = 0x023c_c092;
const BTL_WINDOW_RECORDS: u32 = 0x0133_c950;
const BTL_RECORD: u32 = 0xf0;
const BTL_RECORD_KIND: u32 = 2;
const BTL_RECORD_CURSOR: u32 = 0x42;
const REPEAT_MASKS: u32 = 0x00c5_4e34; // 4 x u16 masks for Pad_RepeatButton
const ASYNC_CONTROLLER_ON: u32 = 0x0133_c930;

const MAX_SAMPLES: usize = 2048;

#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub(crate) struct Sample {
    pub(crate) update: u32,
    pub(crate) to_held: u16,
    pub(crate) to_trg: u16,
    pub(crate) to_rep: u16,
    pub(crate) to2_held: u16,
    pub(crate) to2_trg: u16,
    pub(crate) to2_rep: u16,
    pub(crate) atel_pressed: u16,
    pub(crate) pad_held: u32,
    pub(crate) depth: i8,
    pub(crate) cursor: i16,
    pub(crate) target_open: bool,
    pub(crate) async_on: u32,
}

#[derive(Default)]
struct TraceState {
    samples: Vec<Sample>,
    pending_text: Option<String>,
    last_pad_sig: (u16, u16, u16, u16, u16, u16, u16, u32, i8, i16, bool),
    logged_masks: bool,
}

static TRACE: OnceLock<Mutex<TraceState>> = OnceLock::new();

fn state() -> &'static Mutex<TraceState> {
    TRACE.get_or_init(|| Mutex::new(TraceState::default()))
}

pub(crate) fn enabled() -> bool {
    std::env::var("FFXU_INPUT_TRACE").is_ok_and(|v| v == "1")
}

fn record_sample(s: &Shared) {
    let mem = ArenaMem {
        arena: Arc::clone(s.arena()),
    };
    let to_held: u16 = mem.read(TO_FIRST);
    let to_trg: u16 = mem.read(TO_FIRST + 2);
    let to_rep: u16 = mem.read(TO_FIRST + 4);
    let to2_held: u16 = mem.read(TO_SECOND);
    let to2_trg: u16 = mem.read(TO_SECOND + 2);
    let to2_rep: u16 = mem.read(TO_SECOND + 4);
    let atel_pressed: u16 = mem.read(ATEL_PRESSED);
    let pad_held: u32 = mem.read(PAD_HELD);
    let async_on: u32 = mem.read(ASYNC_CONTROLLER_ON);

    let btl_up = mem.read::<u8>(BTL_STATUS) != 0 && mem.read::<u32>(BTL_WINDOW_OPEN) != 0;
    let depth = if btl_up {
        mem.read::<u8>(BTL_ACTION_DEPTH).cast_signed()
    } else {
        -1
    };
    let (cursor, target_open) = if btl_up && depth >= 0 {
        let rec = BTL_WINDOW_RECORDS + u32::from(depth.min(7).cast_unsigned()) * BTL_RECORD;
        let kind: u8 = mem.read(rec + BTL_RECORD_KIND);
        let cur: i16 = mem.read(rec + BTL_RECORD_CURSOR);
        (cur, kind == 1)
    } else {
        (-1, false)
    };

    let mut st = state()
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner);
    if btl_up && !st.logged_masks {
        st.logged_masks = true;
        let m0: u16 = mem.read(REPEAT_MASKS);
        let m1: u16 = mem.read(REPEAT_MASKS + 2);
        let m2: u16 = mem.read(REPEAT_MASKS + 4);
        let m3: u16 = mem.read(REPEAT_MASKS + 6);
        eprintln!(
            "ffx input-trace: masks=[0x{m0:04x}, 0x{m1:04x}, 0x{m2:04x}, 0x{m3:04x}] async_on={async_on}"
        );
    }
    let sig = (
        to_held,
        to_trg,
        to_rep,
        to2_held,
        to2_trg,
        to2_rep,
        atel_pressed,
        pad_held,
        depth,
        cursor,
        target_open,
    );
    let any_input = to_held != 0
        || to_trg != 0
        || to_rep != 0
        || to2_held != 0
        || to2_trg != 0
        || to2_rep != 0;
    if any_input || sig != st.last_pad_sig {
        st.last_pad_sig = sig;
        if st.samples.len() < MAX_SAMPLES {
            st.samples.push(Sample {
                update: s.clock.frame(),
                to_held,
                to_trg,
                to_rep,
                to2_held,
                to2_trg,
                to2_rep,
                atel_pressed,
                pad_held,
                depth,
                cursor,
                target_open,
                async_on,
            });
        }
    }
}

fn trace_pad_hook(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(exec, args);
    record_sample(exec.shared());
    ret
}

/// Registers opt-in post-hooks on `TOGetPadStatus` and `TOMenuGetPadStatus` when `FFXU_INPUT_TRACE=1`.
/// Captures every single `Sg_MainLoop` sub-tick even when `updateFFX` runs multiple ticks per animate.
pub(crate) fn register(table: &mut Table) {
    if !enabled() {
        return;
    }
    assert!(table.chain(TO_GET_PAD_STATUS, Link::Rust(trace_pad_hook)));
    assert!(table.chain(TO_MENU_GET_PAD_STATUS, Link::Rust(trace_pad_hook)));
}

/// Drains buffered per-update input samples as newline-separated records and clears the buffer
/// once the caller's `cap` is large enough to hold the formatted text (safe for retry-to-grow ABI).
/// Format per line: `u=<u32> h=<hex> t=<hex> r=<hex> h2=<hex> t2=<hex> r2=<hex> a=<hex> p=<hex> d=<i8> c=<i16> tgt=<0|1> async=<u32>`
pub(crate) fn drain_text(cap: usize) -> String {
    let mut st = state()
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner);
    let text = if let Some(pending) = st.pending_text.take() {
        pending
    } else {
        let samples = std::mem::take(&mut st.samples);
        let mut out = String::new();
        for s in samples {
            let _ = writeln!(
                out,
                "u={} h={:04x} t={:04x} r={:04x} h2={:04x} t2={:04x} r2={:04x} a={:04x} p={:08x} d={} c={} tgt={} async={}",
                s.update,
                s.to_held,
                s.to_trg,
                s.to_rep,
                s.to2_held,
                s.to2_trg,
                s.to2_rep,
                s.atel_pressed,
                s.pad_held,
                s.depth,
                s.cursor,
                u8::from(s.target_open),
                s.async_on,
            );
        }
        out
    };
    if text.len() >= cap {
        st.pending_text = Some(text.clone());
    }
    text
}
