// Copyright (c) 2026 the gd-ffx contributors (Yutamago et al.)
// SPDX-License-Identifier: MIT OR Apache-2.0
// Adapted from gd-ffx at dc64581 (the availability condition).

//! Native PC menu requests. Only the game thread may call the game.
use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, Ordering};

use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

const ANIMATE: u32 = 0x0042_f520;
const ESC_MENU: u32 = 0x00cc_c870;
const UNPAUSE_ESC: u32 = 0x0068_ff60;
const ENABLE_IGGY_MENU: u32 = 0x00a2_8ef0;
const MOVIE_FADING: u32 = 0x0134_0824;
const CURRENT_MAP: u32 = 0x012f_bc40;
const SCENARIO_FLAG: u32 = 0x0078_7360;
const IS_ETERNAL_CALM: u32 = 0x0067_ab50;
const FULL_ITEM: u32 = 0x0078_49d0;
const FULL_COMMAND: u32 = 0x0078_48b0;
const FULL_GIL: u32 = 0x0078_49c0;
const READ_GIL: u32 = 0x0078_4e80;
const ACHIEVEMENT: u32 = 0x0082_2380;

static ENABLED: AtomicBool = AtomicBool::new(false);
static CLOSE: AtomicBool = AtomicBool::new(false);
static QUEUE: Mutex<Mailbox> = Mutex::new(Mailbox::new());

struct Mailbox {
    ticket: i64,
    pending: Option<i32>,
    result: i64,
}

impl Mailbox {
    const fn new() -> Self {
        Self {
            ticket: 0,
            pending: None,
            result: 0,
        }
    }
    fn request(&mut self, action: i32) -> i64 {
        if self.pending.is_some() || !(0..=2).contains(&action) {
            return 0;
        }
        self.ticket = self.ticket.checked_add(1).unwrap_or(1);
        self.pending = Some(action);
        self.result = 0;
        self.ticket
    }
    fn complete(&mut self, result: i64) {
        self.pending = None;
        self.result = result;
    }
    fn result(&self, ticket: i64) -> i64 {
        if ticket == self.ticket && ticket > 0 {
            self.result
        } else {
            -1
        }
    }
}

pub fn enabled() -> bool {
    ENABLED.load(Ordering::Acquire)
}
pub fn close() {
    CLOSE.store(true, Ordering::Release);
}
pub fn request(action: i32) -> i64 {
    if !enabled() {
        return 0;
    }
    QUEUE
        .lock()
        .map_or(0, |mut mailbox| mailbox.request(action))
}
pub fn result(ticket: i64) -> i64 {
    QUEUE.lock().map_or(-1, |mailbox| mailbox.result(ticket))
}

pub fn reject(ticket: i64) {
    if let Ok(mut mailbox) = QUEUE.lock()
        && mailbox.ticket == ticket
    {
        mailbox.complete(-1);
    }
}

// Chain the existing clock port, rather than replacing its guest trampoline.
// N1 can use this same drain from its held boundary once that seam lands.
pub fn register(table: &mut Table) {
    assert!(table.chain(ANIMATE, Link::Rust(boundary)));
}

fn boundary(e: &mut Exec, args: &Args, next: Next) -> Ret {
    drain_requests(e, false);
    next.call(e, args)
}

/// Returns whether a request changed the authoritative game state.
pub fn drain_requests(e: &mut Exec, paused: bool) -> bool {
    if CLOSE.swap(false, Ordering::AcqRel) {
        close_unexpected(e);
    }
    // Refresh on the held boundary as well: eligibility may change while the menu opens.
    let available = parameters_enabled(e);
    ENABLED.store(available, Ordering::Release);
    if !paused {
        return false;
    }
    let action = QUEUE.lock().ok().and_then(|mailbox| mailbox.pending);
    let Some(action) = action else {
        return false;
    };
    let result = if available {
        apply(e, action).unwrap_or(-1)
    } else {
        -1
    };
    if let Ok(mut mailbox) = QUEUE.lock() {
        mailbox.complete(result);
    }
    result > 0
}

fn apply(e: &mut Exec, action: i32) -> Option<i64> {
    match action {
        0 => {
            e.call_cdecl(FULL_ITEM, &[]).ok()?;
        }
        1 => {
            e.call_cdecl(ACHIEVEMENT, &[0x19]).ok()?;
            e.call_cdecl(ACHIEVEMENT, &[0x18]).ok()?;
            e.call_cdecl(FULL_COMMAND, &[]).ok()?;
        }
        2 => {
            e.call_cdecl(FULL_GIL, &[]).ok()?;
            return Some(i64::from(e.call_cdecl(READ_GIL, &[]).ok()?) + 1);
        }
        _ => return None,
    }
    Some(1)
}

fn parameters_enabled(e: &mut Exec) -> bool {
    let (fading, map) = {
        let mem = e.mem();
        (mem.read::<u32>(MOVIE_FADING), mem.read::<u32>(CURRENT_MAP))
    };
    fading == 0
        && e.call_cdecl(SCENARIO_FLAG, &[]).unwrap_or(0) & 0xffff != 0
        && e.call_cdecl(IS_ETERNAL_CALM, &[map]).unwrap_or(1) == 0
}

fn close_unexpected(e: &mut Exec) {
    let menu = e.mem().read::<u32>(ESC_MENU);
    if menu == 0 {
        return;
    }
    if e.mem().read::<u8>(menu + 0x70) != 0 {
        if e.call(
            UNPAUSE_ESC,
            Conv::Thiscall,
            &Args {
                ecx: menu,
                ..Args::default()
            },
        )
        .is_err()
        {
            return;
        }
        if e.call(
            ENABLE_IGGY_MENU,
            Conv::Thiscall,
            &Args {
                ecx: menu,
                stack: vec![0],
                ..Args::default()
            },
        )
        .is_err()
        {
            return;
        }
    }
    // Cancel a queued open too. No Flash callback or forced input is involved.
    e.mem().write(menu + 0xe4, u32::MAX);
}

#[cfg(test)]
mod tests {
    use super::Mailbox;
    #[test]
    fn mailbox_has_one_outstanding_request_and_rejects_stale_tickets() {
        let mut mailbox = Mailbox::new();
        assert_eq!(mailbox.request(3), 0);
        let first = mailbox.request(2);
        assert!(first > 0);
        assert_eq!(mailbox.result(first), 0);
        assert_eq!(mailbox.request(1), 0);
        mailbox.complete(1_000_000_000);
        assert_eq!(mailbox.result(first), 1_000_000_000);
        let second = mailbox.request(1);
        assert_ne!(first, second);
        assert_eq!(mailbox.result(first), -1);
    }
}
