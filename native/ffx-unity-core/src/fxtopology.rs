// SPDX-License-Identifier: MIT OR Apache-2.0

//! Snapshot line-list identities before the upstream capture and draw-event dispatch.
use std::collections::HashSet;

use ffx_host::arena::Arena;
use ffx_host::vfx::{Frame, TABLE};

pub(crate) fn line_geometries(arena: &Arena) -> HashSet<u32> {
    let read = |at: u32| {
        let mut bytes = [0; 4];
        if at != 0 && arena.is_mapped(at, 4) {
            arena.read_bytes(at, &mut bytes);
        }
        u32::from_le_bytes(bytes)
    };
    let mut lines = HashSet::new();
    let table = read(TABLE);
    if table == 0 {
        return lines;
    }
    let mut add = |geometry: u32| {
        if geometry == 0 {
            return;
        }
        let data = read(geometry.wrapping_add(0x24));
        // InitVFXRenderDataLine sets this render-data kind. Other kinds
        // retain the old path; the VSP flags specify shading, not topology.
        if data != 0 && read(data.wrapping_add(0xb8)) == 1 {
            lines.insert(geometry);
        }
    };
    // The same membership sources and bounds as ffx-host's VFX capture:
    // the MSVC tree plus the deferred-delete pool. No segment arrays read.
    let head = read(table);
    if head != 0 {
        let mut stack = Vec::new();
        let mut node = read(head.wrapping_add(4));
        let mut visited = 0;
        loop {
            while node != 0 && node != head && visited < 100_000 {
                // is-nil is the second byte of the aligned word at +0xc.
                let at = node.wrapping_add(0xc);
                if !arena.is_mapped(at, 4) || read(at) & 0xff00 != 0 {
                    break;
                }
                visited += 1;
                stack.push(node);
                node = read(node);
            }
            let Some(node_at) = stack.pop() else { break };
            add(read(node_at.wrapping_add(0x18)));
            node = read(node_at.wrapping_add(8));
        }
    }
    let count = (read(table.wrapping_add(8)) & 0x7fff_ffff).min(0x1_0000);
    let keys = read(table.wrapping_add(0xc));
    let geometries = read(table.wrapping_add(0x1c));
    if keys != 0 && geometries != 0 {
        for i in 0..count {
            let key = keys.wrapping_add(8 * i);
            if read(key) != 0 || read(key.wrapping_add(4)) != 0 {
                add(read(geometries.wrapping_add(4 * i)));
            }
        }
    }
    lines
}

pub(crate) fn topologies(frame: &Frame, lines: &HashSet<u32>) -> Vec<u8> {
    frame
        .draws
        .iter()
        .map(|draw| u8::from(lines.contains(&draw.geometry)))
        .collect()
}
