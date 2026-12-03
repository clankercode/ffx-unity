//! Development diagnostics: one configured before the host starts, and
//! what the host has used of the game's memory.

use std::ffi::c_char;
use std::sync::Arc;
use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, Ordering::Relaxed};

use ffx_bridge::Mem as _;
use ffx_host::arena::{Arena, ArenaMem};
use serde_json::json;

use super::{with_game, write_text};
use crate::game::Game;

static ATEL_STALL: AtomicBool = AtomicBool::new(false);

/// Enables Atel wait diagnostics for the next boot. Development players only.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_enable_atel_stall_check() {
    ATEL_STALL.store(true, Relaxed);
}

pub(crate) fn atel_stall_enabled() -> bool {
    ATEL_STALL.swap(false, Relaxed)
}

/// The host heap's region in the arena, as ffx-host names it.
const HEAP: &str = "heap";
/// Each heap block's header, its size in the last word (ffx-host's
/// `imports.rs`: blocks are laid one after another and never split or
/// joined, so the walk from the region's start ends at the high-water mark).
const HEADER: u32 = 16;

/// Where the last walk of the heap ended: the region's start, the first
/// address past the last block, the blocks counted and the largest one.
static WALKED: Mutex<(u32, u32, u32, u32)> = Mutex::new((0, 0, 0, 0));

/// The heap's size, its high-water mark, its blocks (live and freed alike)
/// and the largest block. The walk goes on from where the last one ended.
fn heap(arena: &Arc<Arena>) -> Option<(u32, u32, u32, u32)> {
    let region = arena.regions().into_iter().find(|r| r.name == HEAP)?;
    let end = u64::from(region.start) + u64::from(region.size);
    let mem = ArenaMem {
        arena: Arc::clone(arena),
    };
    let mut w = WALKED.lock().ok()?;
    if w.0 != region.start {
        *w = (region.start, region.start, 0, 0);
    }
    loop {
        let at = w.1;
        if u64::from(at) + u64::from(HEADER) > end {
            break;
        }
        let size: u32 = mem.read(at + HEADER - 4);
        // an unwritten header: the heap has given nothing past here yet
        if size == 0
            || !size.is_multiple_of(16)
            || u64::from(at) + u64::from(HEADER) + u64::from(size) > end
        {
            break;
        }
        w.1 = at + HEADER + size;
        w.2 += 1;
        w.3 = w.3.max(size);
    }
    Some((region.size, w.1 - region.start, w.2, w.3))
}

/// The host's memory use as JSON (see [`ffxu_host_memory`]).
pub(crate) fn host_memory(arena: &Arc<Arena>) -> String {
    let regions = arena.regions();
    let mapped: u64 = regions.iter().map(|r| u64::from(r.size)).sum();
    let (mut gap, mut at) = (0u64, 0x1_0000u64);
    for r in &regions {
        gap = gap.max(u64::from(r.start).saturating_sub(at));
        at = at.max(r.end());
    }
    gap = gap.max((1u64 << 32).saturating_sub(at));
    let named = |what: &str| regions.iter().filter(|r| r.name == what).count();
    let overlays = regions
        .iter()
        .filter(|r| r.name.to_ascii_lowercase().starts_with("magic_"))
        .count();
    let (size, used, blocks, largest) = heap(arena).unwrap_or_default();
    let (cloth_setups, cloth_empty) = crate::cloth_note::counts();
    json!({
        "heap_size": size, "heap_used": used, "heap_blocks": blocks, "heap_largest": largest,
        "regions": regions.len(), "mapped": mapped, "largest_gap": gap,
        "overlays": overlays, "virtual_allocs": named("VirtualAlloc"),
        "cloth_setups": cloth_setups, "cloth_empty": cloth_empty,
    })
    .to_string()
}

/// What the host has used of the game's memory, as JSON: the heap
/// (`heap_size`, `heap_used` its high-water mark, `heap_blocks`,
/// `heap_largest`) and the 4 GB address space (`regions`, `mapped` bytes,
/// `largest_gap`, `overlays` mapped so far, `virtual_allocs`), and the cloth
/// set-ups the game has built (`cloth_setups`, `cloth_empty` those with a
/// piece without vertices). Empty before
/// the game runs. Development only: the heap is walked, so not every frame.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_host_memory(g: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
    let text = unsafe {
        with_game(g, |g| {
            g.shared()
                .filter(|_| g.running())
                .map_or_else(String::new, |s| host_memory(s.arena()))
        })
    };
    unsafe { write_text(buf, cap, &text) }
}
