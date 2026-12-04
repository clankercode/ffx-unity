// SPDX-License-Identifier: MIT OR Apache-2.0

//! Pair the game's glow order with the FXDR capture made by the same call.
use std::collections::VecDeque;
use std::sync::{Arc, LazyLock, Mutex, PoisonError, TryLockError, Weak};

use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};
use ffx_host::vfx::{DRAW_MOST_VFX, Frame, MAGIC_ID};

use crate::fxtopology::{line_geometries, topologies};

pub(crate) const AFTER_MAIN: u16 = 1;
const KEPT: usize = 4; // The host FXDR capture retains four frames.
type Orders = VecDeque<(Weak<Frame>, bool, Arc<[u8]>)>;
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
    let lines = line_geometries(arena);
    let result = next.call(exec, args);
    if let Some(frame) = exec.shared().vfx.latest()
        && !previous.as_ref().is_some_and(|p| Arc::ptr_eq(p, &frame))
    {
        // The ABI reader releases this lock before encoding. Never wait for it:
        // on contention this frame is unavailable, not paired with stale metadata.
        let topology = topologies(&frame, &lines).into();
        let mut order = match ORDER.try_lock() {
            Ok(order) => order,
            Err(TryLockError::Poisoned(p)) => p.into_inner(),
            Err(TryLockError::WouldBlock) => return result,
        };
        if order.len() == KEPT {
            order.pop_front();
        }
        order.push_back((Arc::downgrade(&frame), after, topology));
    }
    result
}

#[cfg(test)]
pub(crate) fn encode(frame: &Arc<Frame>) -> Option<Vec<u8>> {
    encode_with_topology(frame).map(|(packet, _)| packet)
}

pub(crate) fn encode_with_topology(frame: &Arc<Frame>) -> Option<(Vec<u8>, Arc<[u8]>)> {
    // Do not match only by update: two renders can carry the same update.
    // The ABI returns no packet if the game is still publishing this pair.
    let (after, topology) = ORDER
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
        .iter()
        .rev()
        .find_map(|(key, after, topology)| {
            (key.as_ptr() == Arc::as_ptr(frame)).then(|| (*after, Arc::clone(topology)))
        })?;
    let mut bytes = frame.encode();
    let flags = if after { AFTER_MAIN } else { 0 };
    bytes[6..8].copy_from_slice(&flags.to_le_bytes());
    Some((bytes, topology))
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_host::arena::Arena;
    use ffx_host::vfx::{Draw, TABLE};

    #[test]
    fn samples_line_kind_before_matching_captured_draw_order() {
        let arena = Arena::new().unwrap();
        arena.map(TABLE & !0xfff, 0x1000, "table pointer").unwrap();
        arena.map(0x10000, 0x1000, "draw fixture").unwrap();
        let write = |at, value: u32| arena.write_bytes(at, &value.to_le_bytes());
        let table = 0x10000;
        let head = 0x10100;
        let node = 0x10200;
        let line = 0x10300;
        let triangle = 0x10400;
        write(TABLE, table);
        write(table, head);
        write(head + 4, node);
        write(node, head);
        write(node + 8, head);
        write(node + 0x18, line);
        write(table + 8, 1);
        write(table + 0xc, 0x10500);
        write(table + 0x1c, 0x10600);
        write(0x10500, 11);
        write(0x10600, triangle);
        write(line + 0x24, 0x10700);
        write(triangle + 0x24, 0x10800);
        write(0x10700 + 0xb8, 1);
        write(0x10800 + 0xb8, 2);
        let lines = line_geometries(&arena);
        write(0x10700 + 0xb8, 2);
        write(0x10800 + 0xb8, 1);
        assert_eq!(lines, [line].into_iter().collect());
        assert_eq!(line_geometries(&arena), [triangle].into_iter().collect());
        let frame = Frame {
            draws: [triangle, line, line, 0]
                .map(|geometry| Draw {
                    geometry,
                    ..Draw::default()
                })
                .into(),
            ..Frame::default()
        };
        assert_eq!(topologies(&frame, &lines), [0, 1, 1, 0]);
    }
}
