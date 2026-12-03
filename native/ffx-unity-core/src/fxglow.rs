// SPDX-License-Identifier: MIT OR Apache-2.0

//! Pair the game's glow order with the FXDR capture made by the same call.
use std::collections::VecDeque;
use std::sync::{Arc, LazyLock, Mutex, PoisonError, TryLockError, Weak};

use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};
use ffx_host::vfx::{DRAW_MOST_VFX, Frame, MAGIC_ID};

pub(crate) const AFTER_MAIN: u16 = 1;
const KEPT: usize = 4; // The host FXDR capture retains four frames.
type Orders = VecDeque<(Weak<Frame>, bool)>;
static ORDER: LazyLock<Mutex<Orders>> = LazyLock::new(|| Mutex::new(VecDeque::with_capacity(KEPT)));

pub(crate) fn register(table: &mut Table) {
    LazyLock::force(&ORDER);
    assert!(table.chain(DRAW_MOST_VFX, Link::Rust(capture_order)));
}

fn capture_order(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if !exec.is_main() || !exec.shared().vfx.enabled() {
        return next.call(exec, args);
    }
    let previous = exec.shared().vfx.latest();
    let arena = exec.arena();
    let word = |at| {
        let mut bytes = [0; 4];
        arena.read_bytes(at, &mut bytes);
        i32::from_le_bytes(bytes)
    };
    // PhyreScene_isGlowAfterVFX (ffx-prender/src/glue3.rs). Read at entry,
    // before the wrapped capture and before any effects or draw events run.
    let after = word(MAGIC_ID) != 0x2b9
        && (word(args.ecx.wrapping_add(0xfb60)) > 0 || word(args.ecx.wrapping_add(0xfb74)) > 0);
    let result = next.call(exec, args);
    if let Some(frame) = exec.shared().vfx.latest()
        && !previous.as_ref().is_some_and(|p| Arc::ptr_eq(p, &frame))
    {
        // The ABI reader releases this lock before encoding. Never wait for it:
        // on contention this frame is unavailable, not paired with stale metadata.
        let mut order = match ORDER.try_lock() {
            Ok(order) => order,
            Err(TryLockError::Poisoned(p)) => p.into_inner(),
            Err(TryLockError::WouldBlock) => return result,
        };
        if order.len() == KEPT {
            order.pop_front();
        }
        order.push_back((Arc::downgrade(&frame), after));
    }
    result
}

pub(crate) fn encode(frame: &Arc<Frame>) -> Option<Vec<u8>> {
    // Do not match only by update: two renders can carry the same update.
    // The ABI returns no packet if the game is still publishing this pair.
    let after = ORDER
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
        .iter()
        .rev()
        .find_map(|(key, after)| (key.as_ptr() == Arc::as_ptr(frame)).then_some(*after))?;
    let mut bytes = frame.encode();
    let flags = if after { AFTER_MAIN } else { 0 };
    bytes[6..8].copy_from_slice(&flags.to_le_bytes());
    Some(bytes)
}
