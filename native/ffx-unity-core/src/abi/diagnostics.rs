//! Development diagnostics: one configured before the host starts, and
//! what the host has used of the game's memory.

use std::ffi::c_char;
use std::sync::Arc;
use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, Ordering::Relaxed};

use ffx_bridge::Mem as _;
use ffx_host::arena::{Arena, ArenaMem};
use ffx_host::exec::Shared;
use ffx_host::imports::Heap;
use serde_json::json;

use super::{boundary, with_game, write_text};
use crate::game::Game;

static ATEL_STALL: AtomicBool = AtomicBool::new(false);

/// Enables Atel wait diagnostics for the next boot. Development players only.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_enable_atel_stall_check() {
    ATEL_STALL.store(true, Relaxed);
}

/// Lane B333 (double-input-speed): drains opt-in per-update pad trace samples
/// (collected only when `FFXU_INPUT_TRACE=1` was set before `ffxu_start`).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_input_trace_drain(buf: *mut c_char, cap: u32) -> i32 {
    boundary(-1, || {
        let text = crate::input_trace::drain_text(cap as usize);
        unsafe { write_text(buf, cap, &text) }
    })
}

pub(crate) fn atel_stall_enabled() -> bool {
    ATEL_STALL.swap(false, Relaxed)
}

/// The host heap's region in the arena, as ffx-host names it.
const HEAP: &str = "heap";

/// What is read of the heap: its size, where its last block ends, and (from
/// a walk only) its blocks and the largest one.
#[derive(Debug, Default, Clone, Copy, PartialEq, Eq)]
struct HeapReading {
    size: u32,
    used: u32,
    blocks: u32,
    largest: u32,
}

/// Each heap block's header, its size in the last word (ffx-host's
/// `imports.rs`: blocks are laid one after another and never split or
/// joined, so the walk from the region's start ends at the high-water mark).
#[cfg(not(ffx_host_heap_used))]
const HEADER: u32 = 16;

/// Where a walk of the heap has got to: the region's start, the first
/// address past the last block, the blocks counted and the largest one.
#[cfg(not(ffx_host_heap_used))]
#[derive(Debug, Default)]
struct Walk {
    start: u32,
    end: u32,
    blocks: u32,
    largest: u32,
}

#[cfg(not(ffx_host_heap_used))]
static WALKED: Mutex<Walk> = Mutex::new(Walk {
    start: 0,
    end: 0,
    blocks: 0,
    largest: 0,
});

/// The heap as a walk of its blocks finds it (live and freed alike), going on
/// from where the last walk ended. Right only for a heap that never changes a
/// block once it is made: ffx-host's as pinned.
#[cfg(not(ffx_host_heap_used))]
fn walk(arena: &Arc<Arena>, w: &mut Walk) -> Option<HeapReading> {
    let region = arena.regions().into_iter().find(|r| r.name == HEAP)?;
    let end = u64::from(region.start) + u64::from(region.size);
    let mem = ArenaMem {
        arena: Arc::clone(arena),
    };
    if w.start != region.start {
        *w = Walk {
            start: region.start,
            end: region.start,
            ..Walk::default()
        };
    }
    loop {
        let at = w.end;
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
        w.end = at + HEADER + size;
        w.blocks += 1;
        w.largest = w.largest.max(size);
    }
    Some(HeapReading {
        size: region.size,
        used: w.end - region.start,
        blocks: w.blocks,
        largest: w.largest,
    })
}

/// The heap's reading, and where it comes from. ffx-host as pinned has no
/// call for it, so its blocks are walked (`"walk"`: the high-water mark).
/// With docs/upstream/ffx-host-resource-leak.patch the heap splits and joins
/// its blocks and gives its end back, which a walk cannot follow (it read
/// 62 MB of a heap at 107 to 129 MB, 2026-12-04); that heap says where its
/// last block ends itself (`"host"`: it falls when the last blocks are
/// freed). The build script picks the one the host has.
#[cfg(not(ffx_host_heap_used))]
fn heap(arena: &Arc<Arena>, _heap: &Mutex<Heap>) -> (HeapReading, &'static str) {
    let reading = WALKED.lock().ok().and_then(|mut w| walk(arena, &mut w));
    (reading.unwrap_or_default(), "walk")
}

#[cfg(ffx_host_heap_used)]
fn heap(arena: &Arc<Arena>, heap: &Mutex<Heap>) -> (HeapReading, &'static str) {
    let size = arena
        .regions()
        .into_iter()
        .find(|r| r.name == HEAP)
        .map_or(0, |r| r.size);
    let used = heap.lock().map_or(0, |h| h.used());
    let reading = HeapReading {
        size,
        used,
        ..HeapReading::default()
    };
    (reading, "host")
}

/// `Phyre_PRenderInterface` (`0x00c94f00`) `+0x1340` (`getTextureQuality` / `setTextureQuality`):
/// `TQ_HIGH` = 0, `TQ_MEDIUM` = 1, `TQ_LOW` = 2. Guarded by bit 0 of `0x00c9628c`.
const RENDER_INTERFACE_QUALITY: u32 = 0x00c9_6240;
const RENDER_INTERFACE_GUARD: u32 = 0x00c9_628c;
/// `g_Settings` (`*0x022fb504`): `+0x0c` is `Quality` (0=VQ_LOW..3=VQ_CUSTOM),
/// `+0x34` is `TextureQuality` (0=TQ_HIGH, 1=TQ_MEDIUM, 2=TQ_LOW).
const SETTINGS_PTR: u32 = 0x022f_b504;
const SETTINGS_QUALITY: u32 = 0x0c;
const SETTINGS_TEXTURE_QUALITY: u32 = 0x34;

/// Reads the live texture-quality fields from the game's memory:
/// `(render_texture_quality, settings_quality, settings_texture_quality)`, each `-1` when not ready.
pub(crate) fn texture_quality_reading(arena: &Arc<Arena>) -> (i64, i64, i64) {
    let mem = ArenaMem {
        arena: Arc::clone(arena),
    };
    let read_u32 = |at: u32| arena.is_mapped(at, 4).then(|| mem.read::<u32>(at));
    let render_q = read_u32(RENDER_INTERFACE_GUARD)
        .filter(|&guard| guard & 1 != 0)
        .and_then(|_| read_u32(RENDER_INTERFACE_QUALITY))
        .map_or(-1, i64::from);
    let settings = read_u32(SETTINGS_PTR).filter(|&p| p != 0);
    let settings_quality = settings
        .and_then(|p| p.checked_add(SETTINGS_QUALITY))
        .and_then(read_u32)
        .map_or(-1, i64::from);
    let settings_tq = settings
        .and_then(|p| p.checked_add(SETTINGS_TEXTURE_QUALITY))
        .and_then(read_u32)
        .map_or(-1, i64::from);
    (render_q, settings_quality, settings_tq)
}

/// The host's memory use as JSON (see [`ffxu_host_memory`]).
pub(crate) fn host_memory(shared: &Shared) -> String {
    let arena = shared.arena();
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
    let (h, from) = heap(arena, &shared.heap);
    let (cloth_setups, cloth_empty) = crate::cloth_note::counts();
    let (render_texture_quality, settings_quality, settings_texture_quality) =
        texture_quality_reading(arena);
    json!({
        "heap_size": h.size, "heap_used": h.used, "heap_from": from,
        "heap_blocks": h.blocks, "heap_largest": h.largest,
        "regions": regions.len(), "mapped": mapped, "largest_gap": gap,
        "overlays": overlays, "virtual_allocs": named("VirtualAlloc"),
        "cloth_setups": cloth_setups, "cloth_empty": cloth_empty,
        "render_texture_quality": render_texture_quality,
        "settings_quality": settings_quality,
        "settings_texture_quality": settings_texture_quality,
    })
    .to_string()
}

/// What the host has used of the game's memory, as JSON: the heap
/// (`heap_size`; `heap_used`, where its last block ends; `heap_from`,
/// `"walk"` when that is a walk of its blocks, which gives the high-water
/// mark with `heap_blocks` and `heap_largest`, or `"host"` when the heap
/// says it itself, those two then 0) and the 4 GB address space (`regions`,
/// `mapped` bytes, `largest_gap`, `overlays` mapped so far,
/// `virtual_allocs`), and the cloth set-ups the game has built
/// (`cloth_setups`, `cloth_empty` those with a piece without vertices),
/// and the live texture-quality fields (`render_texture_quality` from
/// `Phyre_PRenderInterface +0x1340`, `settings_quality` from `*g_Settings +0x0c`,
/// `settings_texture_quality` from `*g_Settings +0x34`; each `-1` before init).
/// Empty before the game runs; still answered after the game thread has
/// ended, which a full heap brings about. A walk goes on from where the last
/// one ended and the host's own figure is one lock: cheap, but meant for a
/// reading every few seconds, not every frame.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_host_memory(g: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
    let text = unsafe {
        with_game(g, |g| {
            g.shared().map_or_else(String::new, |s| host_memory(&s))
        })
    };
    unsafe { write_text(buf, cap, &text) }
}

/// Review of B195 (`cutscene-smooth`): the fast paths' verify counts, one line per fast path
/// (`crate::fast_verify::Stats::line`), plus their fast and fallback call counts. Verify only runs
/// with `FFXU_FAST_VERIFY=1` set before `ffxu_start` (the player's `--fast-paths-verify`); without
/// it the checked counts stay 0. With `FFXU_FAST_VERIFY=plant` (B205, tests) a last line
/// `calc_element_planted ...` counts the planted rare branches. Needs no running game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_fast_paths_verify(buf: *mut c_char, cap: u32) -> i32 {
    boundary(-1, || {
        let mut text = format!(
            "verify {}\n{} fast {} fallback {}\n{} fast {} fallback {}",
            u8::from(crate::fast_verify::enabled()),
            crate::skeleton_bounds::VERIFY.line(),
            crate::skeleton_bounds::fast_calls(),
            crate::skeleton_bounds::fallback_calls(),
            crate::calc_element::VERIFY.line(),
            crate::calc_element::fast_calls(),
            crate::calc_element::fallback_calls(),
        );
        // B205: with FFXU_FAST_VERIFY=plant, the planted rare branches' own line
        if crate::fast_verify::plant() {
            text.push('\n');
            text.push_str(&crate::calc_element::plant::PLANTED.line());
        }
        unsafe { write_text(buf, cap, &text) }
    })
}

/// Lane N3 (`host-cost`): where the game's main thread spent its frames
/// since the last call, as one line (`crate::host_cost::report`), then a
/// new window. With the host's sampler running (`FFX_HOST_SAMPLE`, started
/// at boot under `FFXU_HOST_COST=1`) and a non-empty `name`, the window's
/// samples are also written to `<FFX_HOST_SAMPLE>.<name>.{entries,pc,cpu}.tsv`
/// and the sampler starts over; without a name it only starts over. Empty unless the process started with
/// `FFXU_HOST_COST=1`. A diagnostic, for a reading per measured scene.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_host_cost(
    g: *mut Game,
    name: *const c_char,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    let name = if name.is_null() {
        String::new()
    } else {
        // SAFETY: the caller supplies a NUL-terminated string.
        unsafe { std::ffi::CStr::from_ptr(name) }
            .to_string_lossy()
            .chars()
            .filter(|c| c.is_ascii_alphanumeric() || matches!(c, '-' | '_'))
            .collect()
    };
    let text = unsafe {
        with_game(g, |g| {
            let mut line = crate::host_cost::report();
            if !line.is_empty() {
                line.push_str(&format!(
                    " world_draws_skipped {} vfx_draws_skipped {}",
                    crate::world_skip::skipped(),
                    crate::world_skip::vfx_skipped()
                ));
            }
            if !line.is_empty()
                && let Some(s) = g.shared()
            {
                // a name writes the window's samples (and starts a new one); none starts a new one only
                if name.is_empty() {
                    ffx_host::sample::reset(&s);
                } else if ffx_host::sample::stop_window(&s, &name) {
                    line.push_str(" samples written");
                }
            }
            line
        })
    };
    unsafe { write_text(buf, cap, &text) }
}

/// Lane B433 (`frame-telemetry`): enables or disables the always-available
/// lock-free per-game-update telemetry ring. Off by default (zero recording).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_telemetry_set_enabled(g: *mut Game, enabled: i32) {
    unsafe {
        with_game(g, |_| {
            crate::host_cost::set_telemetry_enabled(enabled != 0);
        });
    }
}

/// Lane B433 (`frame-telemetry`): returns 1 if live per-game-update telemetry
/// recording is currently enabled, else 0.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_telemetry_is_enabled(g: *mut Game) -> i32 {
    unsafe { with_game(g, |_| i32::from(crate::host_cost::telemetry_enabled())) }
}

/// Lane B433 (`frame-telemetry`): copies up to `max_rows` newest per-update
/// rows with `seq > after_seq` in chronological order into `out_rows` (0 heap
/// allocations). Returns the number of rows copied (0 if none or invalid).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_telemetry_read(
    g: *mut Game,
    out_rows: *mut crate::host_cost::TelemetryRow,
    max_rows: u32,
    after_seq: u64,
) -> i32 {
    if out_rows.is_null() || max_rows == 0 {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            let cap = (max_rows as usize).min(crate::host_cost::TELEMETRY_RING_CAP);
            // SAFETY: caller provides a writable array of at least `max_rows` elements.
            let slice = std::slice::from_raw_parts_mut(out_rows, cap);
            i32::try_from(crate::host_cost::read_telemetry(slice, after_seq)).unwrap_or(0)
        })
    }
}

#[cfg(test)]
mod tests {
    use ffx_host::arena::ArenaRef;

    use super::*;

    fn free(heap: &Mutex<Heap>, mem: &mut ArenaRef<'_>, p: u32) {
        #[cfg(ffx_host_heap_used)]
        heap.lock().unwrap().release(mem, p);
        #[cfg(not(ffx_host_heap_used))]
        heap.lock().unwrap().release(&*mem, p);
    }

    /// The reading the memory warnings go by, on the heap the host has:
    /// where its last block ends. As pinned that only grows; with the heap
    /// of docs/upstream/ffx-host-resource-leak.patch it comes back when the
    /// last blocks are freed, where a walk of the blocks stayed behind.
    #[test]
    fn the_heaps_reading_is_where_its_last_block_ends() {
        let arena = Arc::new(Arena::new().unwrap());
        let host = Mutex::new(Heap::new(&arena).unwrap());
        let mut mem = ArenaRef(&arena);
        let read = || heap(&arena, &host);
        assert_eq!(read().0.used, 0);
        let a = host.lock().unwrap().alloc(&mut mem, 4096);
        let b = host.lock().unwrap().alloc(&mut mem, 65536);
        let c = host.lock().unwrap().alloc(&mut mem, 1024);
        assert!(a != 0 && b != 0 && c != 0);
        let (first, from) = read();
        assert_eq!(first.size, 0x2000_0000);
        assert_eq!(first.used, 3 * 16 + 4096 + 65536 + 1024);
        // the last block freed and a smaller one made
        free(&host, &mut mem, c);
        let d = host.lock().unwrap().alloc(&mut mem, 48);
        assert_ne!(d, 0);
        let (then, _) = read();
        #[cfg(not(ffx_host_heap_used))]
        {
            // the freed block serves only its own size: new space
            assert_eq!(from, "walk");
            assert_eq!((first.blocks, first.largest), (3, 65536));
            assert_eq!(then.used, first.used + 16 + 48);
            assert_eq!((then.blocks, then.largest), (4, 65536));
        }
        #[cfg(ffx_host_heap_used)]
        {
            // the heap's end came back, and the new block lies where the freed one did
            assert_eq!(from, "host");
            assert_eq!(then.used, 3 * 16 + 4096 + 65536 + 48);
            assert_eq!(then.used, host.lock().unwrap().used());
            assert!(then.used < first.used);
        }
        let _ = (a, b);
    }

    #[test]
    fn texture_quality_reading_handles_unmapped_and_live_values() {
        let arena = Arc::new(Arena::new().unwrap());
        assert_eq!(texture_quality_reading(&arena), (-1, -1, -1));
        arena.map(0x00c9_0000, 0x10000, "render-iface").unwrap();
        arena.map(0x022f_0000, 0x10000, "settings-ptr").unwrap();
        arena.map(0x0300_0000, 0x1000, "settings-obj").unwrap();
        let mut mem = ArenaRef(&arena);
        // Guard bit 0 clear and g_Settings null => still -1.
        assert_eq!(texture_quality_reading(&arena), (-1, -1, -1));
        mem.write(RENDER_INTERFACE_GUARD, 1u32);
        mem.write(RENDER_INTERFACE_QUALITY, 2u32);
        mem.write(SETTINGS_PTR, 0x0300_0100u32);
        mem.write(0x0300_0100u32 + SETTINGS_QUALITY, 0u32);
        mem.write(0x0300_0100u32 + SETTINGS_TEXTURE_QUALITY, 2u32);
        assert_eq!(texture_quality_reading(&arena), (2, 0, 2));
        mem.write(RENDER_INTERFACE_QUALITY, 0u32);
        mem.write(0x0300_0100u32 + SETTINGS_QUALITY, 3u32);
        mem.write(0x0300_0100u32 + SETTINGS_TEXTURE_QUALITY, 0u32);
        assert_eq!(texture_quality_reading(&arena), (0, 3, 0));
    }
}
