// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B17, character-pose): a note when the game builds a cloth
// record without vertices.

//! The game sets a character's cloth up once, when its render instance has
//! loaded (`Ch_OnCharacterInstanceLoaded` ->
//! `graphicCharacterInstanceGetClothVertexBuffers`): each cloth piece's
//! vertex count is its position stream's mapped size over its stride. The
//! map's outputs are cleared once for the whole set-up, so a piece whose
//! buffer cannot be made gets a count of 0 when it is the set-up's first
//! and the count of the piece before it otherwise. A piece with 0 is never
//! simulated, and `ffx_host::cloth` captures an empty segment for it. Such
//! pieces appeared late in a long session (2026-12-04, Besaid), with nothing
//! in the log to say why. This hook notes every set-up with such a piece, or
//! with a create or map that failed, with what the buffer's create and map
//! answered and how full the host's heap is.
use std::cell::Cell;
use std::sync::atomic::{AtomicU32, Ordering::Relaxed};

use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `graphicCharacterInstanceGetClothVertexBuffers(instance, &cpu)` (cdecl):
/// the cloth header, 0 without an instance.
const GET_CLOTH_VERTEX_BUFFERS: u32 = 0x0063_a810;
/// `PVertexBufferD3D11::create(this)`: 0, or why not (9: the device said no).
const VB_CREATE: u32 = 0x0056_1a20;
/// `PDynamicBufferD3D11::mapForRead(this; i, out)`: 0, 1 or 9.
const MAP_FOR_READ: u32 = 0x0056_2e00;
/// The header: its mesh count, and each mesh's element list (`+0x30`); a
/// list: its element count, then each element's record (0 without cloth);
/// a record: its vertex count (written with its position stream: a record
/// with only a colour stream holds whatever its block held before).
const HEADER_MESHES: u32 = 0x14;
const HEADER_LISTS: u32 = 0x30;
const RECORD_COUNT: u32 = 0x44;
/// Both lists hold at most 0x80 entries (0x200 bytes of pointers).
const MOST: u32 = 0x80;
/// Notes kept out of the log after this many (one scene's characters).
const NOTES: u32 = 64;

static NOTED: AtomicU32 = AtomicU32::new(0);
/// Cloth set-ups the game has built, and those with a piece without vertices.
static BUILT: AtomicU32 = AtomicU32::new(0);
static EMPTY: AtomicU32 = AtomicU32::new(0);

/// Cloth set-ups built since the start, and how many had an empty piece
/// (`ffxu_host_memory`'s `cloth_setups` and `cloth_empty`).
pub(crate) fn counts() -> (u32, u32) {
    (BUILT.load(Relaxed), EMPTY.load(Relaxed))
}

thread_local! {
    /// Inside the cloth set-up on this thread: failed creates and maps, and
    /// the last failure's answer.
    static INSIDE: Cell<bool> = const { Cell::new(false) };
    static CREATE: Cell<(u32, u32)> = const { Cell::new((0, 0)) };
    static MAP: Cell<(u32, u32)> = const { Cell::new((0, 0)) };
}

pub fn register(table: &mut Table) {
    for (at, link) in [
        (GET_CLOTH_VERTEX_BUFFERS, Link::Rust(get as _)),
        (VB_CREATE, Link::Rust(create as _)),
        (MAP_FOR_READ, Link::Rust(map as _)),
    ] {
        if !table.chain(at, link) {
            eprintln!("ffxu cloth: no port at {at:#x}; empty cloth records go unnoted");
        }
    }
}

fn failed(cell: &'static std::thread::LocalKey<Cell<(u32, u32)>>, ret: Ret) -> Ret {
    if ret.eax != 0 && INSIDE.get() {
        cell.set((cell.get().0 + 1, ret.eax));
    }
    ret
}

fn create(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    failed(&CREATE, ret)
}

fn map(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    failed(&MAP, ret)
}

/// The records of a cloth header and how many hold no vertices.
fn records(e: &Exec, header: u32) -> (u32, u32) {
    let arena = e.arena();
    let mem = e.mem();
    let word = |at: u32| arena.is_mapped(at, 4).then(|| mem.read::<u32>(at));
    let (mut all, mut empty) = (0, 0);
    let meshes = word(header.wrapping_add(HEADER_MESHES))
        .unwrap_or(0)
        .min(MOST);
    for i in 0..meshes {
        let Some(list) = word(header.wrapping_add(HEADER_LISTS + 4 * i)).filter(|&l| l != 0) else {
            continue;
        };
        for j in 0..word(list).unwrap_or(0).min(MOST) {
            let Some(record) = word(list.wrapping_add(4 + 4 * j)).filter(|&r| r != 0) else {
                continue;
            };
            all += 1;
            empty += u32::from(word(record.wrapping_add(RECORD_COUNT)) == Some(0));
        }
    }
    (all, empty)
}

fn get(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let was = INSIDE.replace(true);
    CREATE.set((0, 0));
    MAP.set((0, 0));
    // read before the call: the game stores the new CPU-side lists there
    let reused = args
        .stack
        .get(1)
        .is_some_and(|&out| e.arena().is_mapped(out, 4) && e.mem().read::<u32>(out) != 0);
    let ret = next.call(e, args);
    INSIDE.set(was);
    let header = ret.eax;
    if header == 0 {
        return ret;
    }
    let (all, empty) = records(e, header);
    let (create, map) = (CREATE.get(), MAP.get());
    BUILT.fetch_add(1, Relaxed);
    if empty == 0 && create.0 == 0 && map.0 == 0 {
        return ret;
    }
    EMPTY.fetch_add(1, Relaxed);
    let n = NOTED.fetch_add(1, Relaxed);
    if n < NOTES {
        let instance = args.stack.first().copied().unwrap_or(0);
        eprintln!(
            "ffxu cloth: the game built a cloth set-up with {empty} of {all} piece(s) without vertices \
             (instance {instance:#x}, CPU side {}): vertex buffer create failed {} time(s) (last answer {}), \
             map for reading failed {} time(s) (last answer {}); host memory {}",
            if reused { "reused" } else { "new" },
            create.0,
            create.1,
            map.0,
            map.1,
            crate::abi::diagnostics::host_memory(e.shared()),
        );
        if n + 1 == NOTES {
            eprintln!("ffxu cloth: {NOTES} such notes; no more are logged");
        }
    }
    ret
}
