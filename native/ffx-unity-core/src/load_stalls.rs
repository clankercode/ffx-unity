// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane B206 (`load-stalls`): general native fixes for main-thread stalls during boot,
//! room loads, and event setup.
//!
//! All fixes keep game logic, snapshot cadence, and visual output exact (`FFXU` runs
//! Phyre against `ffx_host::gfx::Null`; Unity renders from its own extracted assets):
//!
//! 1. **Loading-screen poll sleep (`graphicRenderLoadingScreen_00642c00`, `0x00642c00`)**:
//!    `MovieCdReadTaskLoop` (`0x0076e660`) calls `0x00642c00` on every `POLL_SEMA` miss
//!    while `LOADING_ACTIVE` is set. `PhyreScene_renderLoadingScreen` draws an unseen
//!    Phyre loading screen to `gfx::Null` and calls `SleepThreadInMillisecond(60..100)`,
//!    blocking the main thread ~200 ms per poll (~800 ms per room load even for 2 ms
//!    reads). We keep `PhyreScene_doDeleteMeshInstances` when active and sleep 1 ms so
//!    `CdReadSync` wakes immediately when `AsyncLoadManager` signals the semaphore.
//! 2. **Bulk default-buffer merge (`Phyre_PClassDescriptor_applyDefaultBufferWithValidation`,
//!    `0x0043c160`)**: the ported loop reads and writes three single bytes per arena byte
//!    across millions of cluster bytes (~100 ms on local-box, ~250 ms on test-box per load).
//!    Once `compute_buffers` has run (`flags >> 31 != 0`), we bulk-read/merge/write the
//!    exact `(default & mask) | (!mask & instance)` bytes in one pass.
//! 3. **Skip unseen DDS pixel payloads in `Phyre_PBinary_loadClusterTextures` (`0x00465ab0`)**:
//!    index and vertex data blocks (Steps 1–2) run untouched (character cloth reads back
//!    vertex data blocks via `CopyResource`/`Map`); in Step 3 (`textures != 0`),
//!    `loadClusterTextures` allocates `2 * textures` bytes and decompresses 40–85 MB of
//!    `.dds.phyre` pixel payloads from the VBF only for `gfx::Null` to drop them
//!    immediately. We shrink the unused Step 3 scratch `PhyreMalloc` to 16 bytes, seek
//!    the `PStreamReader` past each mip level (`0x0057e160`) without decompressing, and
//!    pass `data = 0` (keeping `Usage = DEFAULT` so `gfx.rs` allocates no CPU shadow copy)
//!    to `CreateDeviceTexture` (`0x0058fc20`, `0x005903a0`, `0x00590800`), preserving all
//!    texture headers, dimensions, resize, COM handles, SRVs, binds, and reload registry
//!    entries.
//! 4. **Skip unseen Phyre 2D menu mesh setup (`MenuManager_SetUpAllMenuInstance`,
//!    `0x0067e6c0`)**: on Update 1 this allocates 2,800 `MenuDynamicGeometry` shaders/meshes
//!    for `PhyreScene_DrawNormalUI` (which draws to `gfx::Null`), stalling boot 163 ms on
//!    local-box / 418–476 ms on test-box. Leaving `+0x5b9c` and `+0x5b9d` at 0 is already
//!    handled by every `MenuManager` accessor and destructor, while `graphicDrawUIElement`
//!    (`dream.rs`) and Iggy menus are untouched.
//! 5. **Reusable-buffer zlib inflate (`zlib_uncompress`, `0x00405e20`)**:
//!    replaces the per-64 KB-block `miniz_oxide` inflate (which allocates `input`, `out`,
//!    and `Box<InflateState>` on every VBF block) with thread-local reusable buffers and
//!    `flate2::Decompress` (`miniz_oxide` + `simd-adler32`), matching `ffx_core::zlib::uncompress`
//!    error codes. Lane B209: the inflate runs through `zlib-rs` (faster on the VBF's 64 KB
//!    blocks) straight from the arena's source bytes; anything but a clean end goes back to the
//!    `flate2` path for the same error codes. Verify compares bytes, length and `eax`. Lane B219:
//!    one `zlib-rs` state per thread in `ZlibScratch`, reset per block: a block allocates nothing.
//! 6. **Fast nested-class search in `PParameterBuffer_VisitChildren` (`0x004d6c00`)**:
//!    when called with `PFindNestedClassVisitor` (`0x00b13bb8`) during cluster pointer
//!    fixups, skips primitive parameter types (whose `vtable[1]()` returns 0, immediately
//!    returning from `visit_nested`), invokes `PFindNestedClassVisitor_visit_0047fa10`
//!    directly for `OBJECT_KINDS`, and stops as soon as the target is found.
//! 7. **Multi-entry member cache for `Fixup_FindMember` (`0x0057a280`)**:
//!    during `Cluster_ApplyPointerFixups` / `fixupDataPointers` / `Cluster_ApplyPointerArrayFixups`,
//!    caches `(gen, cache, view, class_entry, offset)` lookups for direct non-nested leaf
//!    members (owned by `class_entry`'s chain before any out-of-range nested visitor, with
//!    `sub == 0` and no `PSharray` count-check flag), avoiding repeated 1-entry cache
//!    thrashing across multi-member object arrays.
//!
//! Lane B209 (`load-prefetch`) adds:
//!
//! 8. **Cloth bind off the executor path (`InsideTriangle`, `0x00828c10`)**: see `cloth_bind`.
//!    The largest stall left in a cloth room (`Ch_PreCalcActiveClothMesh`, 20-105 ms per
//!    character) was millions of `Exec::call` round trips to pure vector helpers.
//! 9. **`UpdateMenu` latch (`0x0067faa0`)**: with Fix 4 the idle `UpdateMenu` jumped to the
//!    hooked `SetUpAll` every frame; when nothing is set up and no scene byte asks for it, it
//!    now returns at once (`edx:eax` 0, the same as the `SetUpAll` early return).
//! 10. **Fix 1 under verify**: Fix 1 skips `stepTimer`, `afterGraphicSync` and the message pump
//!     inside the cdread wait, so it cannot be compared byte for byte. Verify runs the game's
//!     step and counts, on this thread, the `FfxFmod_soundLoop` and `LOADING_CALLBACK` calls
//!     the step makes itself (the loop around it already makes both); a callback inside the
//!     step is a mismatch.
//! 11. **Cube maps (Fix 3)**: no `0x100` toggle is needed; see `fast_create_tex_nodata`.
//!
//! Set `FFXU_FAST_LOAD=0` (the player's `--no-fast-load`) to disable all fixes (reverts to
//! unmodified ports).
//! Set `FFXU_FAST_LOAD_VERIFY=1` (`--fast-load-verify`) to verify bit-exact fast paths
//! (`applyDefaultBuffer`, `PParameterBuffer_VisitChildren`, `Fixup_FindMember`, `zlib_uncompress`,
//! `InsideTriangle`, the `UpdateMenu` latch, the Fix 1 poll) against the original ports; the
//! player prints `ffxu load-stalls verify=N/M` (checks/mismatches) once at quit.
//! Set `FFXU_LOAD_STALLS_TRACE=1` for per-stall timing breakdowns on stderr.

use std::cell::{Cell, RefCell};
use std::collections::HashMap;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::time::Instant;

use ffx_bridge::Mem as _;
use ffx_host::arena::Arena;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};
use flate2::{Decompress, FlushDecompress, Status};
use zlib_rs::{Inflate, InflateFlush, ReturnCode};

// Hooked game symbols.
const ZLIB_UNCOMPRESS: u32 = 0x0040_5e20;
const PHYRE_MALLOC: u32 = 0x0042_fb80;
const MENU_SETUP_ALL: u32 = 0x0067_e6c0;
const MENU_UPDATE: u32 = 0x0067_faa0;
const CD_READ_SYNC: u32 = 0x0076_c490;
const MOVIE_CD_LOOP: u32 = 0x0076_e660;
const RENDER_LOADING_SCREEN: u32 = 0x0064_2c00;
const LOAD_CLUSTER: u32 = 0x0057_bce0;
const LOAD_CLUSTER_TEXTURES: u32 = 0x0046_5ab0;
const RELOAD_CLUSTER_TEXTURES: u32 = 0x0046_6da0;
const GET_TEXTURE_QUALITY: u32 = 0x0059_47d0;
const READ_EXACT: u32 = 0x0057_dd30;
const STREAM_SKIP: u32 = 0x0057_e160;
const READ_VFILE: u32 = 0x0061_bfe0;
const APPLY_DEFAULT_BUF: u32 = 0x0043_c160;
const FIXUP_DATA_PTRS: u32 = 0x0057_a320;
const APPLY_PTR_FIXUPS: u32 = 0x0057_a6b0;
const APPLY_PTR_ARRAY_FIXUPS: u32 = 0x0057_acd0;
const FIXUP_FIND_MEMBER: u32 = 0x0057_a280;
const PARAM_BUF_VISIT_CHILDREN: u32 = 0x004d_6c00;
const PARAMETER_TABLE: u32 = 0x004d_5f30;
const NESTED_VISITOR_VFTABLE: u32 = 0x00b1_3bb8;
const NESTED_VISITOR_VISIT: u32 = 0x0047_fa10;
const MUTEX_LOCK_INNER: u32 = 0x0043_1850;
const SG_EVENTJUMP_CACHE_CHRS: u32 = 0x0083_b670;
const CH_ALLOCATE2: u32 = 0x0082_5650;
const CREATE_DEVICE_TEX2D: u32 = 0x0058_fc20;
const CREATE_DEVICE_TEX3D: u32 = 0x0059_03a0;
const CREATE_DEVICE_TEXCUBE: u32 = 0x0059_0800;
const ASYNC_LOAD_CLUSTER: u32 = 0x0069_1660;
const ASYNC_REGIST_TASK: u32 = 0x0069_18b0;

// Helpers invoked by Fix 1 (`graphicRenderLoadingScreen_00642c00`).
const PHYRE_SCENE_GLOBAL: u32 = 0x00cc_b9d8;
const GET_APPLICATION: u32 = 0x0062_3b90;
const DELETE_MESH_INSTANCES: u32 = 0x0065_a620;
const SLEEP_MS: u32 = 0x006f_2d20;

/// `ffx_pload::error::SHORT_IO`.
const SHORT_IO: u32 = 9;

/// Standard zlib return codes matching `ffx_core::zlib`.
const Z_OK: i32 = 0;
const Z_DATA_ERROR: i32 = -3;
const Z_BUF_ERROR: i32 = -5;

/// `ffx_prender::h1_small5::OBJECT_KINDS`: parameter kinds (`+2`) visited as one object of a class.
const OBJECT_KINDS: [(u8, u32); 11] = [
    (0x42, 0x00c9_bef8),
    (0x43, 0x00c9_bf90),
    (0x44, 0x00c9_c028),
    (0x47, 0x00c9_c0c0),
    (0x48, 0x00c9_c158),
    (0x49, 0x00c9_c1f0),
    (0x4b, 0x00c9_c288),
    (0x4c, 0x00c9_c320),
    (0x4a, 0x00c9_be60),
    (0x4d, 0x00c9_c4e8),
    (0x4e, 0x00c9_c580),
];

/// Valid primitive element indices in `ffx_prender::h1_small5::ELEMENT_TYPES` (indices whose
/// `getter` returns a primitive `PType` with `vtable[1]() == 0`, never calling `PhyrePrintf`).
const ELEMENT_IS_PRIMITIVE: [bool; 51] = [
    true, true, true, true, // 0..4: F32
    true, true, true, true, // 4..8: U16
    true, true, true, true, // 8..12: U32
    true, true, true, true, // 12..16: U16
    true, true, true, true, // 16..20: U8
    false, false, false, false, // 20..24: None
    false, false, false, false, // 24..28: None
    true, true, true, true, // 28..32: I32
    true, true, true, true, // 32..36: I16
    true, // 36: CHAR
    false, false, false, // 37..40: None
    true, true, true, true, // 40..44: U16
    false, false, false, false, // 44..48: None
    true, true, true, // 48..51: F32x12, F32x16, U32
];

static FAST_ENABLED: AtomicBool = AtomicBool::new(true);
static VERIFY_ENABLED: AtomicBool = AtomicBool::new(false);
static TRACE_ON: AtomicBool = AtomicBool::new(false);

/// Per-thread state for Fix 3 (skipping unseen DDS pixel reads & scratch malloc inside
/// `loadClusterTextures` / `reloadClusterTextures`).
#[derive(Clone, Copy, Default)]
struct TexSkipState {
    /// Active cluster-texture call depth (> 0 inside `loadClusterTextures`).
    depth: u32,
    /// The `PStreamReader` whose texture payload reads should be skipped.
    stream: u32,
    /// Number of Step 1/2 `READ_EXACT` calls remaining before Step 3 starts (`index != 0` + `data != 0`).
    pre_reads_remaining: u8,
    /// Exact byte size of Step 3's unused scratch `PhyreMalloc(2 * textures, 0x10)` (0 once shrunk).
    scratch_alloc_bytes: u32,
    /// True once `GET_TEXTURE_QUALITY` has been reached (Steps 1–2 finished; only Step 3 remains).
    in_textures: bool,
}

struct ZlibScratch {
    decomp: Decompress,
    /// The `zlib-rs` state, made once per thread with its 32 KiB window and reset for every block
    /// (lane B219; `decompress_slice` makes and frees one per call).
    inflate: Inflate,
    input: Vec<u8>,
    output: Vec<u8>,
}

impl ZlibScratch {
    fn new() -> Self {
        Self {
            decomp: Decompress::new(true),
            inflate: Inflate::new(true, 15),
            input: Vec::with_capacity(65536),
            output: Vec::with_capacity(65536),
        }
    }
}

type FixupCacheKey = (u64, u32, u32, u32, u32);
type FixupCacheVal = (u32, u32, u32);

struct FixupCacheState {
    next_gen: u64,
    gen_stack: Vec<u64>,
    /// Key: `(gen, cache_this, view, class_entry, offset)` -> `(member, elem, cursor_step)`.
    map: HashMap<FixupCacheKey, FixupCacheVal>,
}

impl FixupCacheState {
    fn new() -> Self {
        Self {
            next_gen: 1,
            gen_stack: Vec::with_capacity(4),
            map: HashMap::with_capacity(256),
        }
    }
}

thread_local! {
    static TEX_SKIP: Cell<TexSkipState> = const {
        Cell::new(TexSkipState {
            depth: 0,
            stream: 0,
            pre_reads_remaining: 0,
            scratch_alloc_bytes: 0,
            in_textures: false,
        })
    };
    static DEF_SCRATCH: RefCell<(Vec<u8>, Vec<u8>, Vec<u8>)> =
        const { RefCell::new((Vec::new(), Vec::new(), Vec::new())) };
    static ZLIB_SCRATCH: RefCell<ZlibScratch> = RefCell::new(ZlibScratch::new());
    static PARAM_SCRATCH: RefCell<Vec<u8>> = const { RefCell::new(Vec::new()) };
    static FIXUP_CACHE: RefCell<FixupCacheState> = RefCell::new(FixupCacheState::new());
}

struct Counter {
    calls: AtomicU64,
    ns: AtomicU64,
    max_ns: AtomicU64,
}

impl Counter {
    const fn new() -> Self {
        Self {
            calls: AtomicU64::new(0),
            ns: AtomicU64::new(0),
            max_ns: AtomicU64::new(0),
        }
    }

    fn record(&self, dt_ns: u64) {
        self.calls.fetch_add(1, Ordering::Relaxed);
        self.ns.fetch_add(dt_ns, Ordering::Relaxed);
        self.max_ns.fetch_max(dt_ns, Ordering::Relaxed);
    }

    fn take(&self) -> (u64, f64, f64) {
        let c = self.calls.swap(0, Ordering::Relaxed);
        let n = self.ns.swap(0, Ordering::Relaxed);
        let m = self.max_ns.swap(0, Ordering::Relaxed);
        (c, n as f64 / 1e6, m as f64 / 1e6)
    }
}

static C_MENU_SETUP: Counter = Counter::new();
static C_CD_SYNC: Counter = Counter::new();
static C_MOVIE_LOOP: Counter = Counter::new();
static C_LOAD_SCR: Counter = Counter::new();
static C_LOAD_CLUSTER: Counter = Counter::new();
static C_LOAD_CLUSTER_DDS: Counter = Counter::new();
static C_LOAD_CLUSTER_DAE: Counter = Counter::new();
static C_LOAD_TEX: Counter = Counter::new();
static C_READ_VFILE: Counter = Counter::new();
static C_READ_VFILE_BYTES: AtomicU64 = AtomicU64::new(0);
static C_APPLY_DEF: Counter = Counter::new();
static C_FIXUPS: Counter = Counter::new();
static C_MUTEX_LOCK: Counter = Counter::new();
static C_CACHE_CHRS: Counter = Counter::new();
static C_CH_ALLOC2: Counter = Counter::new();
static C_TEX2D: Counter = Counter::new();
static C_ASYNC_CLUSTER: Counter = Counter::new();
static C_ASYNC_TASK: Counter = Counter::new();
static C_SKIPPED_TEX_BYTES: AtomicU64 = AtomicU64::new(0);
/// `UpdateMenu` calls answered by Fix 4b's latch.
static C_MENU_LATCHED: AtomicU64 = AtomicU64::new(0);
static VERIFY_CALLS: AtomicU64 = AtomicU64::new(0);
static VERIFY_MISMATCHES: AtomicU64 = AtomicU64::new(0);
/// Fix 1 under verify: polls checked, and how many of the game's steps ran the sound loop or the
/// loading callback on the polling thread.
static POLL_SKIPPED: AtomicU64 = AtomicU64::new(0);
static POLL_SOUND_DIFFERS: AtomicU64 = AtomicU64::new(0);
static POLL_CALLBACK_DIFFERS: AtomicU64 = AtomicU64::new(0);
static QUIT_REPORTED: AtomicBool = AtomicBool::new(false);

fn reset_session_counters() {
    C_MENU_LATCHED.store(0, Ordering::Relaxed);
    VERIFY_CALLS.store(0, Ordering::Relaxed);
    VERIFY_MISMATCHES.store(0, Ordering::Relaxed);
    POLL_SKIPPED.store(0, Ordering::Relaxed);
    POLL_SOUND_DIFFERS.store(0, Ordering::Relaxed);
    POLL_CALLBACK_DIFFERS.store(0, Ordering::Relaxed);
    QUIT_REPORTED.store(false, Ordering::Relaxed);
}

/// Registers the load-stall optimizations (and optional trace hooks) on `table`.
pub fn register(table: &mut Table) {
    let fast = std::env::var_os("FFXU_FAST_LOAD").is_none_or(|v| v != "0");
    let verify = std::env::var_os("FFXU_FAST_LOAD_VERIFY").is_some_and(|v| v == "1");
    let trace = std::env::var_os("FFXU_LOAD_STALLS_TRACE").is_some_and(|v| v == "1");
    FAST_ENABLED.store(fast, Ordering::Relaxed);
    VERIFY_ENABLED.store(verify, Ordering::Relaxed);
    TRACE_ON.store(trace, Ordering::Relaxed);
    reset_session_counters();

    if fast {
        for (addr, f) in [
            (
                RENDER_LOADING_SCREEN,
                fast_render_loading_screen as fn(&mut Exec, &Args, Next) -> Ret,
            ),
            (APPLY_DEFAULT_BUF, fast_apply_default_buffer),
            (LOAD_CLUSTER_TEXTURES, fast_load_cluster_textures),
            (RELOAD_CLUSTER_TEXTURES, fast_reload_cluster_textures),
            (PHYRE_MALLOC, fast_phyre_malloc_in_tex_skip),
            (GET_TEXTURE_QUALITY, fast_get_texture_quality),
            (READ_EXACT, fast_read_exact),
            (CREATE_DEVICE_TEX2D, fast_create_tex_default_usage),
            (CREATE_DEVICE_TEX3D, fast_create_tex_default_usage),
            (CREATE_DEVICE_TEXCUBE, fast_create_tex_nodata),
            (MENU_SETUP_ALL, fast_menu_setup_all),
            (MENU_UPDATE, fast_menu_update),
            (ZLIB_UNCOMPRESS, fast_zlib_uncompress),
            (PARAM_BUF_VISIT_CHILDREN, fast_param_buf_visit_children),
            (APPLY_PTR_FIXUPS, scoped_fixup_cache),
            (FIXUP_DATA_PTRS, scoped_fixup_cache),
            (APPLY_PTR_ARRAY_FIXUPS, scoped_fixup_cache),
            (FIXUP_FIND_MEMBER, fast_fixup_find_member),
        ] {
            assert!(table.chain(addr, Link::Rust(f)), "no port at {addr:#x}");
        }
        // Lane B209: the cloth bind's InsideTriangle off the executor's call path.
        crate::cloth_bind::register(table, true);
        if verify {
            for (addr, f) in [
                (FMOD_SOUND_LOOP, probe_sound_loop as fn(&mut Exec, &Args, Next) -> Ret),
                (PS2_LOADING_CALLBACK, probe_loading_callback),
            ] {
                if !table.chain(addr, Link::Rust(f)) {
                    eprintln!("ffxu load-stalls: no port for the poll probe at {addr:#x}");
                }
            }
        }
    }

    if trace {
        for (addr, f) in [
            (
                MENU_SETUP_ALL,
                t_menu_setup as fn(&mut Exec, &Args, Next) -> Ret,
            ),
            (CD_READ_SYNC, t_cd_sync),
            (MOVIE_CD_LOOP, t_movie_loop),
            (RENDER_LOADING_SCREEN, t_load_scr),
            (LOAD_CLUSTER, t_load_cluster),
            (LOAD_CLUSTER_TEXTURES, t_load_tex),
            (READ_VFILE, t_read_vfile),
            (APPLY_DEFAULT_BUF, t_apply_def),
            (APPLY_PTR_FIXUPS, t_fixups),
            (MUTEX_LOCK_INNER, t_mutex_lock),
            (SG_EVENTJUMP_CACHE_CHRS, t_cache_chrs),
            (CH_ALLOCATE2, t_ch_alloc2),
            (CREATE_DEVICE_TEX2D, t_tex2d),
            (ASYNC_LOAD_CLUSTER, t_async_cluster),
            (ASYNC_REGIST_TASK, t_async_task),
        ] {
            assert!(table.chain(addr, Link::Rust(f)), "no port at {addr:#x}");
        }
        for &(addr, name, f, _) in ALLOC_PROBES {
            if !table.chain(addr, Link::Rust(f)) {
                eprintln!("ffxu load-trace: no port for probe {name} at {addr:#x}");
            }
        }
        if !table.chain(CH_READ_SYNC, Link::Rust(p_read_sync)) {
            eprintln!("ffxu load-trace: no port for probe chReadSync at {CH_READ_SYNC:#x}");
        }
    }
}

/// Whether the load fixes are on (`FFXU_FAST_LOAD` not `0`).
pub fn fast_enabled() -> bool {
    FAST_ENABLED.load(Ordering::Relaxed)
}

/// Whether verify mode is on (`FFXU_FAST_LOAD_VERIFY=1`).
pub fn verify_enabled() -> bool {
    VERIFY_ENABLED.load(Ordering::Relaxed)
}

/// Counts one verified call (`verify=N/M`); a mismatch is logged (the first 32 in full).
pub fn verify_record(ok: bool, what: impl FnOnce() -> String) {
    VERIFY_CALLS.fetch_add(1, Ordering::Relaxed);
    if !ok {
        let n = VERIFY_MISMATCHES.fetch_add(1, Ordering::Relaxed);
        if n < 32 {
            eprintln!("ffxu load-stalls VERIFY MISMATCH {}", what());
        }
    }
}

/// The verify summary line (`verify=N/M`, then the per-fix counts), or `None` when verify is off.
pub fn verify_summary() -> Option<String> {
    if !VERIFY_ENABLED.load(Ordering::Relaxed) {
        return None;
    }
    let (fast, direct, routed) = crate::cloth_bind::counts();
    Some(format!(
        "ffxu load-stalls verify={}/{} (checked/mismatches; clothFast={fast} direct={direct} \
         routed={routed}; poll skipped={} sound-in-step={} callback-in-step={})",
        VERIFY_CALLS.load(Ordering::Relaxed),
        VERIFY_MISMATCHES.load(Ordering::Relaxed),
        POLL_SKIPPED.load(Ordering::Relaxed),
        POLL_SOUND_DIFFERS.load(Ordering::Relaxed),
        POLL_CALLBACK_DIFFERS.load(Ordering::Relaxed),
    ))
}

fn take_quit_summary() -> Option<String> {
    let line = verify_summary()?;
    if QUIT_REPORTED.swap(true, Ordering::Relaxed) {
        return None;
    }
    Some(line)
}

/// Prints the verify summary once at quit whenever verify is on (lane B209; before only under
/// `FFXU_LOAD_STALLS_TRACE=1`).
pub fn report_at_quit() {
    if let Some(line) = take_quit_summary() {
        eprintln!("{line}");
    }
}

fn read_u32(arena: &Arena, addr: u32) -> u32 {
    let mut b = [0u8; 4];
    arena.read_bytes(addr, &mut b);
    u32::from_le_bytes(b)
}

// ============================================================================
// Fix 1: graphicRenderLoadingScreen_00642c00 (0x0064_2c00)
// ============================================================================

/// `FfxFmod_soundLoop(this)` (`0x007070d0`): the sound system's per-frame update (33 ms gate).
const FMOD_SOUND_LOOP: u32 = 0x0070_70d0;
/// `graphicProcessPs2DataLoadingCallback()` (`0x006427f0`): runs the pending character-load
/// callbacks.
const PS2_LOADING_CALLBACK: u32 = 0x0064_27f0;

thread_local! {
    /// Set while this thread runs the game's loading-screen step under Fix 1's verify.
    static IN_POLL_STEP: Cell<bool> = const { Cell::new(false) };
    /// Sound-loop and loading-callback calls this thread made inside that step.
    static POLL_STEP_CALLS: Cell<(u32, u32)> = const { Cell::new((0, 0)) };
}

struct PollStepGuard {
    prev_in: bool,
    prev_calls: (u32, u32),
}

impl PollStepGuard {
    fn enter() -> Self {
        let prev_in = IN_POLL_STEP.with(|f| f.replace(true));
        let prev_calls = POLL_STEP_CALLS.with(|c| c.replace((0, 0)));
        Self { prev_in, prev_calls }
    }

    fn finish(self) -> (u32, u32) {
        POLL_STEP_CALLS.with(Cell::get)
    }
}

impl Drop for PollStepGuard {
    fn drop(&mut self) {
        IN_POLL_STEP.with(|f| f.set(self.prev_in));
        POLL_STEP_CALLS.with(|c| c.set(self.prev_calls));
    }
}

fn note_sound_loop_call() {
    if IN_POLL_STEP.with(Cell::get) {
        POLL_STEP_CALLS.with(|c| {
            let (s, l) = c.get();
            c.set((s + 1, l));
        });
    }
}

fn note_loading_callback_call() {
    if IN_POLL_STEP.with(Cell::get) {
        POLL_STEP_CALLS.with(|c| {
            let (s, l) = c.get();
            c.set((s, l + 1));
        });
    }
}

/// Verify-only probe on `FfxFmod_soundLoop`: counts calls made inside the game's loading-screen step.
fn probe_sound_loop(e: &mut Exec, args: &Args, next: Next) -> Ret {
    note_sound_loop_call();
    next.call(e, args)
}

/// Verify-only probe on the loading callback: counts calls made inside the game's loading-screen step.
fn probe_loading_callback(e: &mut Exec, args: &Args, next: Next) -> Ret {
    note_loading_callback_call();
    next.call(e, args)
}

/// Fix 1 under verify (lane B209). Each poll the fast path would answer runs the game's own step
/// instead, and the step's own calls to the sound loop and the loading callback are counted on this
/// thread. Other threads are not counted: the audio thread and the loader keep running during the
/// step's 60-100 ms sleep. The read loop around the poll (`MovieCdReadTaskLoop`) runs `iSoundLoop`
/// and the loading callback itself on every pass. So the fast path keeps both, only more often.
/// - A step that runs the loading callback is a mismatch: the fast path would delay a load's
///   callback by a pass.
/// - A step that runs the sound loop is counted (`sound-in-step`): the sound loop has its own 33 ms
///   gate, and the read loop's `iSoundLoop` calls it at least as often.
fn verify_loading_screen_poll(e: &mut Exec, args: &Args, next: Next) -> Ret {
    POLL_SKIPPED.fetch_add(1, Ordering::Relaxed);
    let guard = PollStepGuard::enter();
    let ret = next.call(e, args);
    let (sound, callbacks) = guard.finish();
    if sound != 0 {
        POLL_SOUND_DIFFERS.fetch_add(1, Ordering::Relaxed);
    }
    if callbacks != 0 {
        POLL_CALLBACK_DIFFERS.fetch_add(1, Ordering::Relaxed);
    }
    verify_record(callbacks == 0, || {
        format!("loading-screen poll: the game's step ran the loading callback {callbacks}x")
    });
    ret
}

fn fast_render_loading_screen(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !FAST_ENABLED.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    if VERIFY_ENABLED.load(Ordering::Relaxed) {
        return verify_loading_screen_poll(e, args, next);
    }
    // Preserve deferred mesh-instance cleanup when the loading screen flag is set,
    // without rendering to gfx::Null or sleeping 60–100 ms per semaphore poll.
    let scene_addr = e.mem().rebase(PHYRE_SCENE_GLOBAL);
    let scene: u32 = if e.arena().is_mapped(scene_addr, 4) {
        e.mem().read(scene_addr)
    } else {
        0
    };
    if scene != 0 {
        let app = e
            .call(GET_APPLICATION, Conv::Cdecl, &Args::default())
            .map_or(0, |r| r.eax);
        if app != 0 && e.arena().is_mapped(app.wrapping_add(0x3a0), 2) {
            let shown = e.mem().read::<u8>(app.wrapping_add(0x3a0)) != 0
                || e.mem().read::<u8>(app.wrapping_add(0x3a1)) != 0;
            if shown {
                let del_args = Args {
                    ecx: scene,
                    ..Args::default()
                };
                let _ = e.call(DELETE_MESH_INSTANCES, Conv::Thiscall, &del_args);
            }
        }
    }
    // Route the 1 ms poll yield through SleepThreadInMillisecond (0x006f_2d20) so
    // ffx-host's clock wait accounting and clean shutdown interruption remain intact.
    let sleep_args = Args {
        stack: vec![1],
        ..Args::default()
    };
    let _ = e.call(SLEEP_MS, Conv::Cdecl, &sleep_args);
    Ret::eax(0)
}

// ============================================================================
// Fix 2: Phyre_PClassDescriptor_applyDefaultBufferWithValidation (0x0043_c160)
// ============================================================================

/// Pure byte-exact merge matching `ffx_pload::p1_misc::core::merge_default`:
/// for each of `n` contiguous `size`-byte instances in `inst`, replaces bits where
/// `mask` is 1 with the corresponding bits from `default`.
pub(crate) fn merge_default_instances(default: &[u8], mask: &[u8], inst: &mut [u8]) {
    debug_assert_eq!(default.len(), mask.len());
    let size = default.len();
    if size == 0 {
        return;
    }
    debug_assert_eq!(inst.len() % size, 0);
    for chunk in inst.chunks_exact_mut(size) {
        for ((v, &d), &k) in chunk.iter_mut().zip(default.iter()).zip(mask.iter()) {
            *v = (d & k) | (!k & *v);
        }
    }
}

fn ranges_overlap(a_start: u32, a_len: u32, b_start: u32, b_len: u32) -> bool {
    let a_end = u64::from(a_start) + u64::from(a_len);
    let b_end = u64::from(b_start) + u64::from(b_len);
    u64::from(a_start) < b_end && u64::from(b_start) < a_end
}

fn try_fast_apply_default(arena: &Arena, desc: u32, p: u32, n: u32) -> Option<u32> {
    if desc == 0 || !arena.is_mapped(desc, 0x94) {
        return None;
    }
    let flags = read_u32(arena, desc.wrapping_add(0x90));
    if flags & 0x1000_0000 != 0 {
        return Some((flags & !0xff) | 1);
    }
    if flags >> 31 == 0 {
        // Buffers not computed yet; let the original port compute them once.
        return None;
    }
    let default = read_u32(arena, desc.wrapping_add(0x64));
    let mask = read_u32(arena, desc.wrapping_add(0x68));
    if p == 0 || default == 0 || mask == 0 {
        return Some(flags & !0xff);
    }
    let size = read_u32(arena, desc.wrapping_add(0x1c));
    let offset = read_u32(arena, desc.wrapping_add(0x8c));
    if n == 0 || size == 0 {
        return Some(1);
    }
    let total = size.checked_mul(n)?;
    let inst_start = p.wrapping_sub(offset);
    default.checked_add(size)?;
    mask.checked_add(size)?;
    inst_start.checked_add(total)?;
    if ranges_overlap(default, size, inst_start, total)
        || ranges_overlap(mask, size, inst_start, total)
    {
        return None;
    }
    let size_usize = usize::try_from(size).ok()?;
    let total_usize = usize::try_from(total).ok()?;
    if !arena.is_mapped(default, size_usize)
        || !arena.is_mapped(mask, size_usize)
        || !arena.is_mapped(inst_start, total_usize)
    {
        return None;
    }
    DEF_SCRATCH.with(|cell| {
        let mut guard = cell.borrow_mut();
        let (def_buf, mask_buf, inst_buf) = &mut *guard;
        def_buf.resize(size_usize, 0);
        mask_buf.resize(size_usize, 0);
        inst_buf.resize(total_usize, 0);
        arena.read_bytes(default, def_buf);
        arena.read_bytes(mask, mask_buf);
        arena.read_bytes(inst_start, inst_buf);
        merge_default_instances(def_buf, mask_buf, inst_buf);
        arena.write_bytes(inst_start, inst_buf);
    });
    Some(1)
}

fn fast_apply_default_buffer(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !FAST_ENABLED.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    let desc = args.ecx;
    let p = args.stack.first().copied().unwrap_or(0);
    let n = args.stack.get(1).copied().unwrap_or(0);

    if VERIFY_ENABLED.load(Ordering::Relaxed) {
        if let Some((inst_start, pre_bytes)) = snapshot_apply_default_target(e.arena(), desc, p, n)
            && let Some(fast_eax) = try_fast_apply_default(e.arena(), desc, p, n)
        {
            let mut fast_bytes = vec![0u8; pre_bytes.len()];
            e.arena().read_bytes(inst_start, &mut fast_bytes);
            e.arena().write_bytes(inst_start, &pre_bytes);
            let orig = next.call(e, args);
            let mut orig_bytes = vec![0u8; pre_bytes.len()];
            e.arena().read_bytes(inst_start, &mut orig_bytes);
            VERIFY_CALLS.fetch_add(1, Ordering::Relaxed);
            if orig.eax != fast_eax || orig_bytes != fast_bytes {
                VERIFY_MISMATCHES.fetch_add(1, Ordering::Relaxed);
                eprintln!(
                    "ffxu load-stalls VERIFY MISMATCH applyDefaultBuffer desc={desc:#x} p={p:#x} n={n} fast_eax={fast_eax:#x} orig_eax={:#x} bytes_match={}",
                    orig.eax,
                    orig_bytes == fast_bytes
                );
            }
            return orig;
        }
        return next.call(e, args);
    }

    match try_fast_apply_default(e.arena(), desc, p, n) {
        Some(eax) => Ret::eax(eax),
        None => next.call(e, args),
    }
}

fn snapshot_apply_default_target(
    arena: &Arena,
    desc: u32,
    p: u32,
    n: u32,
) -> Option<(u32, Vec<u8>)> {
    if desc == 0 || !arena.is_mapped(desc, 0x94) {
        return None;
    }
    let flags = read_u32(arena, desc.wrapping_add(0x90));
    if flags & 0x1000_0000 != 0 || flags >> 31 == 0 {
        return None;
    }
    let default = read_u32(arena, desc.wrapping_add(0x64));
    let mask = read_u32(arena, desc.wrapping_add(0x68));
    if p == 0 || default == 0 || mask == 0 {
        return None;
    }
    let size = read_u32(arena, desc.wrapping_add(0x1c));
    let offset = read_u32(arena, desc.wrapping_add(0x8c));
    if n == 0 || size == 0 {
        return None;
    }
    let total = size.checked_mul(n)?;
    let inst_start = p.wrapping_sub(offset);
    inst_start.checked_add(total)?;
    let total_usize = usize::try_from(total).ok()?;
    if !arena.is_mapped(inst_start, total_usize) {
        return None;
    }
    let mut pre = vec![0u8; total_usize];
    arena.read_bytes(inst_start, &mut pre);
    Some((inst_start, pre))
}

// ============================================================================
// Fix 3: Skip unseen DDS pixel payloads in loadClusterTextures (0x0046_5ab0)
// ============================================================================

struct TexSkipGuard {
    prev: TexSkipState,
}

impl TexSkipGuard {
    fn enter(stream: u32, pre_reads_remaining: u8, scratch_alloc_bytes: u32) -> Self {
        let prev = TEX_SKIP.with(|c| {
            let old = c.get();
            c.set(TexSkipState {
                depth: old.depth + 1,
                stream,
                pre_reads_remaining,
                scratch_alloc_bytes,
                in_textures: false,
            });
            old
        });
        Self { prev }
    }
}

impl Drop for TexSkipGuard {
    fn drop(&mut self) {
        TEX_SKIP.with(|c| c.set(self.prev));
    }
}

fn fast_load_cluster_textures(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !FAST_ENABLED.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    let loader = args.ecx;
    let stream = args.stack.first().copied().unwrap_or(0);
    if loader == 0 || stream == 0 || !e.arena().is_mapped(loader.wrapping_add(0x14), 12) {
        return next.call(e, args);
    }
    let data: u32 = e.mem().read(loader.wrapping_add(0x14));
    let index: u32 = e.mem().read(loader.wrapping_add(0x18));
    let textures: u32 = e.mem().read(loader.wrapping_add(0x1c));
    if textures == 0 {
        return next.call(e, args);
    }
    let pre_reads = u8::from(index != 0) + u8::from(data != 0);
    let scratch_bytes = textures.wrapping_add(textures);
    let _guard = TexSkipGuard::enter(stream, pre_reads, scratch_bytes);
    next.call(e, args)
}

fn fast_reload_cluster_textures(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !FAST_ENABLED.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    let stream = args.stack.first().copied().unwrap_or(0);
    let info = args.stack.get(1).copied().unwrap_or(0);
    if stream == 0 {
        return next.call(e, args);
    }
    let scratch_bytes = if info != 0 && e.arena().is_mapped(info.wrapping_add(0x24), 4) {
        let count: u32 = e.mem().read(info.wrapping_add(0x24));
        count.wrapping_add(count)
    } else {
        0
    };
    let _guard = TexSkipGuard::enter(stream, 0, scratch_bytes);
    next.call(e, args)
}

fn fast_phyre_malloc_in_tex_skip(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let shrink = TEX_SKIP.with(|c| {
        let mut s = c.get();
        if s.depth > 0
            && !s.in_textures
            && s.pre_reads_remaining == 0
            && s.scratch_alloc_bytes > 16
            && args.stack.first().copied() == Some(s.scratch_alloc_bytes)
            && args.stack.get(1).copied() == Some(0x10)
        {
            s.scratch_alloc_bytes = 0;
            c.set(s);
            true
        } else {
            false
        }
    });
    if !shrink {
        return next.call(e, args);
    }
    let mut mod_args = args.clone();
    mod_args.stack[0] = 16;
    next.call(e, &mod_args)
}

fn fast_get_texture_quality(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let r = next.call(e, args);
    TEX_SKIP.with(|c| {
        let mut s = c.get();
        if s.depth > 0 {
            s.in_textures = true;
            c.set(s);
        }
    });
    r
}

fn fast_read_exact(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let action = TEX_SKIP.with(|c| {
        let mut s = c.get();
        if s.depth == 0 || s.stream == 0 || args.ecx != s.stream {
            return 0u8;
        }
        if s.in_textures {
            return 2u8;
        }
        if s.pre_reads_remaining > 0 {
            s.pre_reads_remaining -= 1;
            c.set(s);
        }
        0u8
    });
    if action != 2 {
        return next.call(e, args);
    }
    let n = args.stack.get(1).copied().unwrap_or(0);
    if n == 0 {
        return Ret::eax(0);
    }
    let skip_args = Args {
        ecx: args.ecx,
        stack: vec![n],
        ..Args::default()
    };
    let got = e
        .call(STREAM_SKIP, Conv::Thiscall, &skip_args)
        .map_or(0, |r| r.eax);
    if got == n {
        C_SKIPPED_TEX_BYTES.fetch_add(u64::from(n), Ordering::Relaxed);
        Ret::eax(0)
    } else {
        Ret::eax(SHORT_IO)
    }
}

/// Runs `PTexture2DD3D11_CreateDeviceTexture` (`0x0058fc20`) or `PTexture3DD3D11_create`
/// (`0x005903a0`) with `data = 0` and bit 8 (`0x100`, render-target) temporarily set on
/// `this + 0x14` so 1-mip textures stay `Usage = DEFAULT` (avoiding a CPU shadow copy in
/// `ffx-host/src/gfx.rs`). Under `gfx::Null`, the extra `BindFlags` bit stored by `GetDesc`
/// is ignored; `PTexture2DD3D11_createViews` inspects only bit 3 (`SRV`).
fn fast_create_tex_default_usage(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let in_tex = TEX_SKIP.with(|c| c.get().in_textures);
    if !in_tex {
        return next.call(e, args);
    }
    let this = args.ecx;
    let data = args.stack.first().copied().unwrap_or(0);
    let map = args.stack.get(3).copied().unwrap_or(0);
    if data == 0 || map != 0 || this == 0 || !e.arena().is_mapped(this.wrapping_add(0x14), 4) {
        return next.call(e, args);
    }
    let flags_addr = this.wrapping_add(0x14);
    let orig_flags: u32 = e.mem().read(flags_addr);
    let toggled = (orig_flags & 0x100) == 0;
    if toggled {
        e.mem().write(flags_addr, orig_flags | 0x100);
    }
    let mut mod_args = args.clone();
    mod_args.stack[0] = 0;
    let ret = next.call(e, &mod_args);
    if toggled {
        let cur: u32 = e.mem().read(flags_addr);
        e.mem().write(flags_addr, cur & !0x100);
    }
    ret
}

/// Cube maps (`PTextureCubeMapD3D11_create`, `0x00590800`): `data = 0` only. The B206 review asked
/// for the 2D/3D `0x100` toggle here too; it has no counterpart. The 2D/3D creates read the flag word
/// `+0x14` bit `0x100` to choose their D3D usage, so the toggle keeps them on `Usage = DEFAULT` when
/// no data comes. The cube-map create always writes `Usage = DEFAULT` (`desc + 0x1c = 0`, `CPUAccess`
/// 0) and reads `+0x14` only for its sRGB bind and mip rule, and `ffx_host::gfx` keeps a CPU shadow
/// copy only for `Usage >= 2`. A cube map made without data therefore keeps no copy already (lane
/// B209).
fn fast_create_tex_nodata(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let in_tex = TEX_SKIP.with(|c| c.get().in_textures);
    if !in_tex {
        return next.call(e, args);
    }
    let data = args.stack.first().copied().unwrap_or(0);
    let map = args.stack.get(3).copied().unwrap_or(0);
    if data == 0 || map != 0 {
        return next.call(e, args);
    }
    let mut mod_args = args.clone();
    mod_args.stack[0] = 0;
    next.call(e, &mod_args)
}

// ============================================================================
// Fix 4: MenuManager_SetUpAllMenuInstance (0x0067_e6c0)
// ============================================================================

fn fast_menu_setup_all(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !FAST_ENABLED.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    let this = args.ecx;
    if this != 0 && e.arena().is_mapped(this.wrapping_add(0x2ec30), 4) {
        e.mem().write(this.wrapping_add(0x2ec30), 0u32);
    }
    Ret::u64(0)
}

/// Whether `MenuManager_UpdateMenu(this)` would only call the fast `SetUpAll` above with nothing to
/// change: no swap pending (`+0x5b9c`), the scene's skip bytes (`+0xfa9c`, `+0xfa9d`) clear, so the
/// original jumps to `SetUpAll`, and the geometry count `+0x2ec30` already 0, so the fast `SetUpAll`
/// would write 0 over 0 and return 0.
fn menu_update_is_idle(e: &Exec, this: u32) -> bool {
    if this == 0
        || !e.arena().is_mapped(this.wrapping_add(0x5b9c), 1)
        || !e.arena().is_mapped(this.wrapping_add(0x2ec30), 4)
    {
        return false;
    }
    let scene_at = e.mem().rebase(PHYRE_SCENE_GLOBAL);
    if !e.arena().is_mapped(scene_at, 4) {
        return false;
    }
    let scene: u32 = e.mem().read(scene_at);
    if scene == 0 || !e.arena().is_mapped(scene.wrapping_add(0xfa9c), 2) {
        return false;
    }
    e.mem().read::<u8>(this.wrapping_add(0x5b9c)) == 0
        && e.mem().read::<u8>(scene.wrapping_add(0xfa9c)) == 0
        && e.mem().read::<u8>(scene.wrapping_add(0xfa9d)) == 0
        && e.mem().read::<u32>(this.wrapping_add(0x2ec30)) == 0
}

/// Fix 4b (lane B209): `MenuManager_UpdateMenu` (`0x0067faa0`) runs every update and, with Fix 4's
/// menus never set up, jumps to the hooked `SetUpAll` each time. Once a load's first call has reset
/// the geometry count, every later call would change nothing and return 0; this answers 0 itself
/// (a latch on the game's own state, so a load that rebuilds menus runs `SetUpAll` again). Under
/// verify the call goes through and its result is checked.
fn fast_menu_update(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !FAST_ENABLED.load(Ordering::Relaxed) || !menu_update_is_idle(e, args.ecx) {
        return next.call(e, args);
    }
    if VERIFY_ENABLED.load(Ordering::Relaxed) {
        let this = args.ecx;
        let ret = next.call(e, args);
        let count: u32 = e.mem().read(this.wrapping_add(0x2ec30));
        let ok = ret.eax == 0 && ret.edx.unwrap_or(0) == 0 && count == 0;
        verify_record(ok, || format!("UpdateMenu latch: eax {:#x}, count {count}", ret.eax));
        return ret;
    }
    C_MENU_LATCHED.fetch_add(1, Ordering::Relaxed);
    // the original jumps to `SetUpAll`, whose fast path returns `edx:eax` 0
    Ret::u64(0)
}

// ============================================================================
// Fix 5: zlib_uncompress (0x0040_5e20) via flate2::Decompress with reusable buffers
// ============================================================================

/// Pure zlib inflate matching `ffx_core::zlib::uncompress` error codes (`Z_OK`, `Z_DATA_ERROR`, `Z_BUF_ERROR`).
pub(crate) fn zlib_inflate_into(
    decomp: &mut Decompress,
    dst: &mut [u8],
    src: &[u8],
) -> Result<usize, i32> {
    decomp.reset(true);
    match decomp.decompress(src, dst, FlushDecompress::Finish) {
        Ok(Status::StreamEnd) => {
            #[allow(clippy::cast_possible_truncation)]
            Ok(decomp.total_out() as usize)
        }
        Ok(Status::Ok | Status::BufError) => {
            #[allow(clippy::cast_possible_truncation)]
            if decomp.total_in() as usize == src.len() {
                Err(Z_DATA_ERROR)
            } else {
                Err(Z_BUF_ERROR)
            }
        }
        Err(_) => Err(Z_DATA_ERROR),
    }
}

/// Lane B209: the inflate itself through `zlib-rs` (about twice miniz_oxide's speed on the VBF's
/// 64 KB blocks), straight from the arena's source bytes. A valid zlib stream inflates to the same
/// bytes whatever library does it; anything but a clean end (`Z_OK` with the stream ended) goes
/// back to the flate2 path above, which keeps the game's error codes.
///
/// Lane B219: over `inflate`, the thread's kept state (see [`uncompress_kept`]), which does what
/// `zlib_rs::decompress_slice` does without making a state per call.
fn inflate_fast(
    output: &mut [u8],
    input: &[u8],
    inflate: &mut Inflate,
    decomp: &mut Decompress,
) -> Result<usize, i32> {
    uncompress_kept(inflate, output, input)
        .or_else(|_| zlib_inflate_into(decomp, output, input))
}

/// `zlib_rs::inflate::uncompress2` (what `zlib_rs::decompress_slice` calls; the crate keeps that
/// module private) over the kept state: the same loop and the same code, and nothing allocated
/// (`Inflate::new` makes the state and its window once, `reset` only clears them).
///
/// Each turn hands inflate what is left of the input and the output; `uncompress2` hands it the
/// same bytes a `u32` of bytes at a time, which its `avail_in` and `avail_out` keep track of. A
/// turn that made no progress gets the `Z_BUF_ERROR` the turn after it would return.
fn uncompress_kept(
    state: &mut Inflate,
    output: &mut [u8],
    input: &[u8],
) -> Result<usize, ReturnCode> {
    state.reset(true);
    // `uncompress2` writes into a 1-byte stub when the output is empty, to tell an empty stream
    // from a truncated one
    let mut stub = [0u8];
    let empty = output.is_empty();
    let dest: &mut [u8] = if empty { &mut stub } else { output };
    let code = loop {
        let before = (state.total_in(), state.total_out());
        let turn = state.decompress(
            &input[before.0 as usize..],
            &mut dest[before.1 as usize..],
            InflateFlush::NoFlush,
        );
        match turn {
            Ok(zlib_rs::Status::Ok) if (state.total_in(), state.total_out()) != before => continue,
            Ok(zlib_rs::Status::Ok | zlib_rs::Status::BufError) => break ReturnCode::BufError,
            Ok(zlib_rs::Status::StreamEnd) => break ReturnCode::StreamEnd,
            Err(e) => break ReturnCode::from(e),
        }
    };
    let written = state.total_out();
    // `left + avail_out` of `uncompress2`: the output room the stream did not fill (it sets `left`
    // to 1 when bytes went into the stub: a stream without room is not an empty one)
    let mut unused = dest.len() as u64 - written;
    if empty && written != 0 && code == ReturnCode::BufError {
        unused = 1;
    }
    match code {
        ReturnCode::StreamEnd => Ok(written.min(output.len() as u64) as usize),
        ReturnCode::NeedDict => Err(ReturnCode::DataError),
        ReturnCode::BufError if unused != 0 => Err(ReturnCode::DataError),
        other => Err(other),
    }
}

/// Fix 5 under verify (lane B209): the fast inflate into scratch only, then the game's port, then
/// the bytes it wrote, its length word and `eax` compared with the fast result.
fn verify_zlib(e: &mut Exec, args: &Args, next: Next, dst: u32, dst_len_addr: u32) -> Ret {
    let src = args.stack.get(2).copied().unwrap_or(0);
    let src_len = args.stack.get(3).copied().unwrap_or(0) as usize;
    let cap = read_u32(e.arena(), dst_len_addr) as usize;
    let fast = ZLIB_SCRATCH.with(|cell| {
        let mut s = cell.borrow_mut();
        let ZlibScratch {
            decomp,
            inflate,
            input,
            output,
        } = &mut *s;
        input.resize(src_len, 0);
        output.resize(cap, 0);
        e.arena().read_bytes(src, input);
        inflate_fast(output, input, inflate, decomp).map(|n| output[..n].to_vec())
    });
    let ret = next.call(e, args);
    let game_code = ret.eax.cast_signed();
    let ok = match &fast {
        Ok(bytes) => {
            let n = read_u32(e.arena(), dst_len_addr) as usize;
            if game_code == Z_OK && n == bytes.len() {
                let mut game = vec![0u8; n];
                e.arena().read_bytes(dst, &mut game);
                game == *bytes
            } else {
                false
            }
        }
        Err(code) => game_code == *code,
    };
    verify_record(ok, || {
        format!(
            "zlib_uncompress src={src:#x}+{src_len:#x}: fast {:?} game eax {game_code}",
            fast.as_ref().map(Vec::len)
        )
    });
    ret
}

fn fast_zlib_uncompress(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !FAST_ENABLED.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    let dst = args.stack.first().copied().unwrap_or(0);
    let dst_len_addr = args.stack.get(1).copied().unwrap_or(0);
    let src = args.stack.get(2).copied().unwrap_or(0);
    let src_len = args.stack.get(3).copied().unwrap_or(0);
    let arena = e.arena();
    if dst == 0 || dst_len_addr == 0 || src == 0 || !arena.is_mapped(dst_len_addr, 4) {
        return next.call(e, args);
    }
    let capacity = read_u32(arena, dst_len_addr);
    let (Ok(src_usize), Ok(cap_usize)) = (usize::try_from(src_len), usize::try_from(capacity))
    else {
        return next.call(e, args);
    };
    if !arena.is_mapped(src, src_usize) || !arena.is_mapped(dst, cap_usize) {
        return next.call(e, args);
    }
    if VERIFY_ENABLED.load(Ordering::Relaxed) {
        return verify_zlib(e, args, next, dst, dst_len_addr);
    }
    let arena = e.arena();
    let res = ZLIB_SCRATCH.with(|cell| {
        let mut s = cell.borrow_mut();
        s.output.resize(cap_usize, 0);
        let ZlibScratch {
            decomp,
            inflate,
            input,
            output,
        } = &mut *s;
        // the source straight from the arena (mapped: checked above); a copy only if not
        let src_bytes = if let Some(b) = arena.slice(src, src_len) {
            b
        } else {
            input.resize(src_usize, 0);
            arena.read_bytes(src, input);
            &input[..]
        };
        match inflate_fast(output, src_bytes, inflate, decomp) {
            Ok(written) => {
                arena.write_bytes(dst, &output[..written]);
                let w32 = u32::try_from(written).unwrap_or(u32::MAX);
                arena.write_bytes(dst_len_addr, &w32.to_le_bytes());
                Z_OK
            }
            Err(code) => code,
        }
    });
    Ret::eax(res.cast_unsigned())
}

// ============================================================================
// Fix 6: PParameterBuffer_VisitChildren (0x004d_6c00) for PFindNestedClassVisitor
// ============================================================================

fn object_kind_desc(kind: u8) -> Option<u32> {
    OBJECT_KINDS
        .iter()
        .find_map(|&(k, desc)| (k == kind).then_some(desc))
}

fn fast_param_buf_visit_children(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !FAST_ENABLED.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    let buffer = args.stack.first().copied().unwrap_or(0);
    let visitor = args.stack.get(1).copied().unwrap_or(0);
    if buffer == 0 || visitor == 0 {
        return next.call(e, args);
    }
    let nested_vt = e.mem().rebase(NESTED_VISITOR_VFTABLE);
    if !e.arena().is_mapped(visitor, 0x20)
        || read_u32(e.arena(), visitor) != nested_vt
        || !e.arena().is_mapped(nested_vt.wrapping_add(12), 4)
        || !e.arena().is_mapped(buffer, 0x10)
    {
        return next.call(e, args);
    }
    // Check visitor slot 3 (stop?).
    let stop_fn = read_u32(e.arena(), nested_vt.wrapping_add(12));
    let stop = e
        .call(
            stop_fn,
            Conv::Thiscall,
            &Args {
                ecx: visitor,
                ..Args::default()
            },
        )
        .map_or(1, |r| r.eax);
    if stop & 0xff != 0 {
        return Ret::eax(stop);
    }

    let ctx = read_u32(e.arena(), visitor.wrapping_add(4));
    let count = read_u32(e.arena(), buffer.wrapping_add(8)) & 0x7fff_ffff;
    let data = read_u32(e.arena(), buffer.wrapping_add(0xc));
    let table = e
        .call(
            PARAMETER_TABLE,
            Conv::Thiscall,
            &Args {
                ecx: ctx,
                stack: vec![data],
                ..Args::default()
            },
        )
        .map_or(0, |r| r.eax);
    if count == 0 {
        return Ret::eax(table);
    }
    let Some(bytes_len) = count.checked_mul(16) else {
        return next.call(e, args);
    };
    let Ok(bytes_usize) = usize::try_from(bytes_len) else {
        return next.call(e, args);
    };
    if data == 0
        || !e.arena().is_mapped(data, bytes_usize)
        || (table != 0 && !e.arena().is_mapped(table, bytes_usize))
    {
        return next.call(e, args);
    }

    // Verify no unknown element type would need PhyrePrintf, and collect OBJECT_KINDS indices.
    let buf_size = read_u32(e.arena(), buffer);
    let mut obj_entries: Vec<(u32, u32)> = Vec::new();
    let valid = PARAM_SCRATCH.with(|cell| {
        let mut entries = cell.borrow_mut();
        entries.resize(bytes_usize, 0);
        e.arena().read_bytes(data, &mut entries);
        for i in 0..(count as usize) {
            let base = i * 16;
            let kind = entries[base + 2];
            if let Some(desc) = object_kind_desc(kind) {
                let offset = u32::from(u16::from_le_bytes([entries[base + 8], entries[base + 9]]));
                let sz_word =
                    u32::from(u16::from_le_bytes([entries[base + 10], entries[base + 11]]));
                let end = (sz_word & 0x1fff) + offset;
                let p = if table != 0 {
                    buffer.wrapping_add(offset)
                } else if end > buf_size || offset < 4 {
                    0
                } else {
                    buffer.wrapping_add(offset)
                };
                obj_entries.push((p, desc));
            } else {
                let element = usize::from(entries[base + 3]);
                if element >= ELEMENT_IS_PRIMITIVE.len() || !ELEMENT_IS_PRIMITIVE[element] {
                    return false;
                }
            }
        }
        true
    });
    if !valid {
        return next.call(e, args);
    }

    let orig_18 = read_u32(e.arena(), visitor.wrapping_add(0x18));
    let orig_1c = read_u32(e.arena(), visitor.wrapping_add(0x1c));

    for &(p, desc) in &obj_entries {
        if read_u32(e.arena(), visitor.wrapping_add(0x18)) != 0 {
            break;
        }
        let desc_rebased = e.mem().rebase(desc);
        let _ = e.call(
            NESTED_VISITOR_VISIT,
            Conv::Thiscall,
            &Args {
                ecx: visitor,
                stack: vec![p, 1, desc_rebased, 0],
                ..Args::default()
            },
        );
    }
    let fast_eax = bytes_len;

    if VERIFY_ENABLED.load(Ordering::Relaxed) {
        let fast_18 = read_u32(e.arena(), visitor.wrapping_add(0x18));
        let fast_1c = read_u32(e.arena(), visitor.wrapping_add(0x1c));
        e.mem().write(visitor.wrapping_add(0x18), orig_18);
        e.mem().write(visitor.wrapping_add(0x1c), orig_1c);
        let orig = next.call(e, args);
        let check_18 = read_u32(e.arena(), visitor.wrapping_add(0x18));
        let check_1c = read_u32(e.arena(), visitor.wrapping_add(0x1c));
        VERIFY_CALLS.fetch_add(1, Ordering::Relaxed);
        if orig.eax != fast_eax || check_18 != fast_18 || check_1c != fast_1c {
            VERIFY_MISMATCHES.fetch_add(1, Ordering::Relaxed);
            eprintln!(
                "ffxu load-stalls VERIFY MISMATCH visitChildren buf={buffer:#x} eax={fast_eax:#x}/{:#x} +18={fast_18:#x}/{check_18:#x} +1c={fast_1c:#x}/{check_1c:#x}",
                orig.eax
            );
        }
        return orig;
    }

    Ret::eax(fast_eax)
}

// ============================================================================
// Fix 7: Multi-entry cache for Fixup_FindMember (0x0057_a280)
// ============================================================================

struct FixupCacheGuard;

impl FixupCacheGuard {
    fn enter() -> Self {
        FIXUP_CACHE.with(|cell| {
            let mut st = cell.borrow_mut();
            if st.gen_stack.is_empty() {
                st.map.clear();
            }
            let g = st.next_gen;
            st.next_gen = st.next_gen.wrapping_add(1);
            st.gen_stack.push(g);
        });
        Self
    }
}

impl Drop for FixupCacheGuard {
    fn drop(&mut self) {
        FIXUP_CACHE.with(|cell| {
            let mut st = cell.borrow_mut();
            st.gen_stack.pop();
            if st.gen_stack.is_empty() {
                st.map.clear();
            }
        });
    }
}

fn scoped_fixup_cache(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !FAST_ENABLED.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    let _guard = FixupCacheGuard::enter();
    next.call(e, args)
}

/// Returns `true` iff `m` (the member returned by `Class_FindMemberByOffset` for `(b, offset)`)
/// is a direct, instance-independent leaf member of `b`'s class-view chain:
/// 1. `m`'s owning view (`d = [m + 0]`) appears in `b`'s parent chain (`v = [v]`) strictly before
///    any view whose range ends at or before `offset` (`start + offset >= end`, which would enter
///    instance-dependent `nested()` / `VisitChildren`).
/// 2. `m` has no nested sub-view (`[m + 0x14] == 0`), so `member_step` unconditionally returns 0
///    regardless of instance memory (e.g. `PSharray` inline-vs-heap count).
/// 3. `m`'s underlying data member (`[m + 4]`) does not set `flags & 0x40` (`PSharray` check).
///
/// Under (1)–(3), `Phyre_PClassView_findMember_0047d3e0` never reads `*object` or recurses into any
/// nested class, so `(m, element, step = 0)` is a pure function of immutable cluster metadata.
fn is_cacheable_direct_member(arena: &Arena, class_entry: u32, offset: u32, member: u32) -> bool {
    if member == 0 || !arena.is_mapped(member, 0x18) {
        return false;
    }
    // No nested sub-view => member_step always returns 0 without recursing.
    if read_u32(arena, member.wrapping_add(0x14)) != 0 {
        return false;
    }
    // Underlying PClassDataMember must not carry the PSharray count-check bit (0x40).
    let data_member = read_u32(arena, member.wrapping_add(4));
    if data_member == 0
        || !arena.is_mapped(data_member.wrapping_add(0x10), 4)
        || (read_u32(arena, data_member.wrapping_add(0x10)) & 0x40) != 0
    {
        return false;
    }
    let owner_view = read_u32(arena, member);
    if owner_view == 0 {
        return false;
    }
    let mut v = class_entry;
    for _ in 0..32 {
        if v == 0 {
            return false;
        }
        if !arena.is_mapped(v, 12) {
            return false;
        }
        let cls = read_u32(arena, v.wrapping_add(4));
        let members = read_u32(arena, v.wrapping_add(8));
        if members != 0 && cls != 0 {
            if !arena.is_mapped(cls, 0x20) {
                return false;
            }
            let start = read_u32(arena, cls.wrapping_add(0x18));
            let end = read_u32(arena, cls.wrapping_add(4)) & 0x0fff_ffff;
            if start.wrapping_add(offset) >= end {
                return false;
            }
        }
        if v == owner_view {
            return true;
        }
        v = read_u32(arena, v);
    }
    false
}

fn fast_fixup_find_member(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !FAST_ENABLED.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    let Some(cur_gen) = FIXUP_CACHE.with(|c| c.borrow().gen_stack.last().copied()) else {
        return next.call(e, args);
    };
    let this = args.ecx;
    let index = args.stack.first().copied().unwrap_or(0);
    let cursor = args.stack.get(1).copied().unwrap_or(0);
    let a = args.stack.get(2).copied().unwrap_or(0);
    let element = args.stack.get(3).copied().unwrap_or(0);
    let b = args.stack.get(4).copied().unwrap_or(0);
    let arena = e.arena();
    if this == 0
        || cursor == 0
        || element == 0
        || !arena.is_mapped(this, 0x24)
        || !arena.is_mapped(cursor, 4)
        || !arena.is_mapped(element, 4)
    {
        return next.call(e, args);
    }
    let view = read_u32(arena, this);
    if view == 0 || !arena.is_mapped(view, 0x1c) {
        return next.call(e, args);
    }
    let class = read_u32(arena, view);
    if class != 0 && arena.is_mapped(class.wrapping_add(0x10), 4) {
        let member_count = read_u32(arena, class.wrapping_add(0x10));
        if index < member_count {
            let members = read_u32(arena, view.wrapping_add(0x18));
            let m = (index << 5).wrapping_add(members);
            if m != 0 {
                return Ret::eax(m);
            }
        }
    }
    // Check game's 1-entry cache inline.
    if read_u32(arena, this.wrapping_add(4)) == b && read_u32(arena, this.wrapping_add(8)) == a {
        let elem = read_u32(arena, this.wrapping_add(0x18));
        let step = read_u32(arena, this.wrapping_add(0x14));
        let p = read_u32(arena, cursor);
        let hits = read_u32(arena, this.wrapping_add(0x1c));
        let m = read_u32(arena, this.wrapping_add(0x10));
        e.mem().write(element, elem);
        e.mem().write(cursor, p.wrapping_add(step));
        e.mem().write(this.wrapping_add(0x1c), hits.wrapping_add(1));
        return Ret::eax(m);
    }
    // Check multi-entry cache (only direct instance-independent leaf members are inserted).
    let cached = FIXUP_CACHE.with(|c| c.borrow().map.get(&(cur_gen, this, view, b, a)).copied());
    if let Some((m, elem, step)) = cached {
        let old_p = read_u32(arena, cursor);
        let old_elem = read_u32(arena, element);
        if VERIFY_ENABLED.load(Ordering::Relaxed) {
            let orig = next.call(e, args);
            let orig_p = read_u32(e.arena(), cursor);
            let orig_elem = read_u32(e.arena(), element);
            VERIFY_CALLS.fetch_add(1, Ordering::Relaxed);
            if orig.eax != m || orig_p != old_p.wrapping_add(step) || orig_elem != elem {
                VERIFY_MISMATCHES.fetch_add(1, Ordering::Relaxed);
                eprintln!(
                    "ffxu load-stalls VERIFY MISMATCH fixupFindMember b={b:#x} a={a:#x} m={m:#x}/{:#x} p={:#x}/{orig_p:#x} elem={elem:#x}/{orig_elem:#x} (old_elem={old_elem:#x})",
                    orig.eax,
                    old_p.wrapping_add(step),
                );
            }
            return orig;
        }
        let _ = old_elem;
        e.mem().write(element, elem);
        e.mem().write(cursor, old_p.wrapping_add(step));
        e.mem().write(this.wrapping_add(0x10), m);
        e.mem().write(this.wrapping_add(4), b);
        e.mem().write(this.wrapping_add(0x18), elem);
        e.mem().write(this.wrapping_add(8), a);
        e.mem().write(this.wrapping_add(0x14), step);
        let hits = read_u32(e.arena(), this.wrapping_add(0x1c));
        e.mem().write(this.wrapping_add(0x1c), hits.wrapping_add(1));
        return Ret::eax(m);
    }
    let old_p = read_u32(arena, cursor);
    let ret = next.call(e, args);
    if ret.eax != 0 {
        let new_p = read_u32(e.arena(), cursor);
        let step = new_p.wrapping_sub(old_p);
        if step == 0 && is_cacheable_direct_member(e.arena(), b, a, ret.eax) {
            let elem = read_u32(e.arena(), element);
            FIXUP_CACHE.with(|c| {
                c.borrow_mut()
                    .map
                    .insert((cur_gen, this, view, b, a), (ret.eax, elem, step));
            });
        }
    }
    ret
}

// ============================================================================
// Diagnostic tracing (opt-in via FFXU_LOAD_STALLS_TRACE=1)
// ============================================================================

fn read_cstr(e: &Exec, ptr: u32) -> String {
    if ptr == 0 {
        return String::new();
    }
    let arena = e.arena();
    let mem = e.mem();
    let mut out = Vec::with_capacity(64);
    for i in 0..256u32 {
        let a = ptr.wrapping_add(i);
        if !arena.is_mapped(a, 1) {
            break;
        }
        let b: u8 = mem.read(a);
        if b == 0 {
            break;
        }
        out.push(b);
    }
    String::from_utf8_lossy(&out).into_owned()
}

fn ns_since(t: Instant) -> u64 {
    #[allow(clippy::cast_possible_truncation)]
    {
        t.elapsed().as_nanos() as u64
    }
}

fn dump_trace(why: &str, took_ms: f64) {
    let fmt = |name: &str, c: &Counter| -> String {
        let (n, ms, mx) = c.take();
        if n == 0 {
            String::new()
        } else {
            format!(" {name}={n}({ms:.1}ms,max={mx:.1})")
        }
    };
    let bytes = C_READ_VFILE_BYTES.swap(0, Ordering::Relaxed);
    let skipped = C_SKIPPED_TEX_BYTES.swap(0, Ordering::Relaxed);
    let mut s = format!("ffxu load-trace [{why} {took_ms:.1}ms]:");
    for (name, c) in [
        ("menuSetup", &C_MENU_SETUP),
        ("cdSync", &C_CD_SYNC),
        ("cdLoop", &C_MOVIE_LOOP),
        ("loadScr", &C_LOAD_SCR),
        ("cacheChrs", &C_CACHE_CHRS),
        ("chAlloc2", &C_CH_ALLOC2),
        ("loadCluster", &C_LOAD_CLUSTER),
        ("dds", &C_LOAD_CLUSTER_DDS),
        ("dae", &C_LOAD_CLUSTER_DAE),
        ("loadTex", &C_LOAD_TEX),
        ("tex2d", &C_TEX2D),
        ("vfile", &C_READ_VFILE),
        ("applyDef", &C_APPLY_DEF),
        ("fixups", &C_FIXUPS),
        ("mutexLock", &C_MUTEX_LOCK),
        ("asyncCluster", &C_ASYNC_CLUSTER),
        ("asyncTask", &C_ASYNC_TASK),
    ] {
        s.push_str(&fmt(name, c));
    }
    for &(_, name, _, c) in ALLOC_PROBES {
        s.push_str(&fmt(name, c));
    }
    s.push_str(&fmt("chReadSync", &C_P_SYNC));
    let latched = C_MENU_LATCHED.swap(0, Ordering::Relaxed);
    if latched > 0 {
        s.push_str(&format!(" menuLatched={latched}"));
    }
    let (cloth_fast, cloth_direct, cloth_routed) = crate::cloth_bind::counts();
    if cloth_fast > 0 {
        s.push_str(&format!(" clothFast={cloth_fast}(direct={cloth_direct},routed={cloth_routed})"));
    }
    if bytes > 0 {
        s.push_str(&format!(" vfileMB={:.2}", bytes as f64 / (1024.0 * 1024.0)));
    }
    if skipped > 0 {
        s.push_str(&format!(
            " skipTexMB={:.2}",
            skipped as f64 / (1024.0 * 1024.0)
        ));
    }
    if VERIFY_ENABLED.load(Ordering::Relaxed) {
        s.push_str(&format!(
            " verify={}/{}",
            VERIFY_CALLS.load(Ordering::Relaxed),
            VERIFY_MISMATCHES.load(Ordering::Relaxed)
        ));
    }
    eprintln!("{s}");
}

fn t_menu_setup(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let t = Instant::now();
    let r = next.call(e, args);
    let ns = ns_since(t);
    C_MENU_SETUP.record(ns);
    if ns >= 1_000_000 {
        dump_trace("MenuManager_SetUpAllMenuInstance", ns as f64 / 1e6);
    }
    r
}

fn t_cd_sync(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let mode = args.stack.first().copied().unwrap_or(0);
    if mode == 1 {
        return next.call(e, args);
    }
    let t = Instant::now();
    let r = next.call(e, args);
    let ns = ns_since(t);
    C_CD_SYNC.record(ns);
    // `Ch_BlkGetHandle` (`ffx-chara/src/handle.rs:1393,1401`) calls `ch_read_sync` directly in
    // Rust, skipping table `0x0082a5e0` and jumping straight to `CdReadSync` (`0x0076c490`).
    // Count those inside `Ch_Allocate2` without double-counting table-routed `Ch_ReadSync` (lane B255).
    if IN_ALLOC2.with(Cell::get) > 0 && IN_READ_SYNC.with(Cell::get) == 0 {
        C_P_SYNC.record(ns);
    }
    if ns >= 20_000_000 {
        dump_trace("CdReadSync(0)", ns as f64 / 1e6);
    }
    r
}

fn t_movie_loop(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let t = Instant::now();
    let r = next.call(e, args);
    C_MOVIE_LOOP.record(ns_since(t));
    r
}

fn t_load_scr(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let t = Instant::now();
    let r = next.call(e, args);
    C_LOAD_SCR.record(ns_since(t));
    r
}

fn t_load_cluster(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let stream = args.stack.first().copied().unwrap_or(0);
    let name = if stream != 0 && e.arena().is_mapped(stream.wrapping_add(8), 4) {
        let word: u32 = e.mem().read(stream.wrapping_add(8));
        read_cstr(e, word & !1)
    } else {
        String::new()
    };
    let t = Instant::now();
    let r = next.call(e, args);
    let ns = ns_since(t);
    C_LOAD_CLUSTER.record(ns);
    let lower = name.to_ascii_lowercase();
    if lower.ends_with(".dds.phyre") {
        C_LOAD_CLUSTER_DDS.record(ns);
    } else if lower.ends_with(".dae.phyre") {
        C_LOAD_CLUSTER_DAE.record(ns);
    }
    r
}

fn t_load_tex(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let t = Instant::now();
    let r = next.call(e, args);
    C_LOAD_TEX.record(ns_since(t));
    r
}

fn t_read_vfile(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let len = args.stack.get(1).copied().unwrap_or(0);
    let t = Instant::now();
    let r = next.call(e, args);
    C_READ_VFILE.record(ns_since(t));
    C_READ_VFILE_BYTES.fetch_add(u64::from(len), Ordering::Relaxed);
    r
}

fn t_apply_def(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let t = Instant::now();
    let r = next.call(e, args);
    C_APPLY_DEF.record(ns_since(t));
    r
}

fn t_fixups(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let t = Instant::now();
    let r = next.call(e, args);
    C_FIXUPS.record(ns_since(t));
    r
}

fn t_mutex_lock(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let t = Instant::now();
    let r = next.call(e, args);
    let ns = ns_since(t);
    if ns >= 1_000_000 {
        C_MUTEX_LOCK.record(ns);
    }
    r
}

fn t_cache_chrs(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let t = Instant::now();
    let r = next.call(e, args);
    let ns = ns_since(t);
    C_CACHE_CHRS.record(ns);
    if ns >= 20_000_000 {
        dump_trace("Sg_EventjumpCacheChrs", ns as f64 / 1e6);
    }
    r
}


// Trace-only probes for the callees of `Ch_Allocate` (`0x00824f90`), counted only while a
// `Ch_Allocate2` is running on this thread (lane B209: where the actor-setup time goes).
const CH_READ_SYNC: u32 = 0x0082_a5e0;
static C_P_SYNC: Counter = Counter::new();

thread_local! {
    static IN_ALLOC2: Cell<u32> = const { Cell::new(0) };
    static IN_READ_SYNC: Cell<u32> = const { Cell::new(0) };
}

fn p_read_sync(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if IN_ALLOC2.with(Cell::get) == 0 {
        return next.call(e, args);
    }
    let t = Instant::now();
    IN_READ_SYNC.with(|d| d.set(d.get() + 1));
    let r = next.call(e, args);
    IN_READ_SYNC.with(|d| d.set(d.get() - 1));
    C_P_SYNC.record(ns_since(t));
    r
}

macro_rules! alloc_probes {
    ($( $f:ident, $c:ident, $addr:expr, $name:expr; )*) => {
        $( static $c: Counter = Counter::new(); )*
        $(
            fn $f(e: &mut Exec, args: &Args, next: Next) -> Ret {
                if IN_ALLOC2.with(Cell::get) == 0 {
                    return next.call(e, args);
                }
                let t = Instant::now();
                let r = next.call(e, args);
                $c.record(ns_since(t));
                r
            }
        )*
        const ALLOC_PROBES: &[(u32, &str, fn(&mut Exec, &Args, Next) -> Ret, &Counter)] =
            &[$( ($addr, $name, $f, &$c), )*];
    };
}

alloc_probes! {
    p_blk_get_handle, C_P_BLK, 0x0082_5a40, "blkGetHandle";
    p_init_bones, C_P_BONES, 0x0082_77f0, "initBones";
    p_monster_init, C_P_MONSTER, 0x007f_c780, "monsterInit";
    p_calc_element, C_P_ELEMENT, 0x0083_2760, "calcElement";
    p_neck_init, C_P_NECK, 0x0083_4e60, "neckInit";
    p_regist, C_P_REGIST, 0x0063_d370, "registInst";
    p_render_data, C_P_RENDER, 0x0084_0890, "existRender";
    p_shadow_data, C_P_SHADOW, 0x0084_08d0, "existShadow";
    p_set_lock, C_P_LOCK, 0x0084_0ac0, "cacheLock";
    p_mem_check, C_P_MEMCHK, 0x0083_c4d0, "memSetCheck";
    p_read_mgrp, C_P_MGRP, 0x0083_6870, "readSysMgrp";
    p_load_motion, C_P_LOADMOT, 0x0083_75f0, "loadMotionGrp";
    p_load_cluster, C_P_CLUSTER, 0x0057_bce0, "loadCluster";
    p_on_loaded, C_P_ONLOADED, 0x0082_7d10, "onInstLoaded";
    p_cloth_vb, C_P_CLOTHVB, 0x0063_a810, "clothVB";
    p_cloth_precalc, C_P_PRECALC, 0x0082_7e90, "clothPreCalc";
    p_cloth_mapping, C_P_MAPPING, 0x0082_6340, "clothMapping";
    p_cloth_entry, C_P_CENTRY, 0x0084_05b0, "clothEntry";
    p_cloth_exist, C_P_CEXIST, 0x0084_0850, "clothExist";
}

fn t_ch_alloc2(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let t = Instant::now();
    IN_ALLOC2.with(|d| d.set(d.get() + 1));
    let r = next.call(e, args);
    IN_ALLOC2.with(|d| d.set(d.get() - 1));
    let ns = ns_since(t);
    C_CH_ALLOC2.record(ns);
    if ns >= 20_000_000 {
        dump_trace("Ch_Allocate2", ns as f64 / 1e6);
    }
    r
}

fn t_tex2d(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let t = Instant::now();
    let r = next.call(e, args);
    C_TEX2D.record(ns_since(t));
    r
}

fn t_async_cluster(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let t = Instant::now();
    let r = next.call(e, args);
    C_ASYNC_CLUSTER.record(ns_since(t));
    r
}

fn t_async_task(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let t = Instant::now();
    let r = next.call(e, args);
    C_ASYNC_TASK.record(ns_since(t));
    r
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn merge_default_matches_scalar_formula_for_all_byte_triples() {
        let mut default = vec![0u8; 256];
        let mut mask = vec![0u8; 256];
        let mut inst = vec![0u8; 256 * 3];
        for i in 0..256 {
            default[i] = (i as u8).wrapping_mul(37).wrapping_add(11);
            mask[i] = (i as u8).wrapping_mul(73).wrapping_add(5);
        }
        for (idx, b) in inst.iter_mut().enumerate() {
            *b = (idx as u8).wrapping_mul(19).wrapping_add(3);
        }
        let mut expected = inst.clone();
        for chunk in expected.as_chunks_mut::<256>().0 {
            for i in 0..256 {
                chunk[i] = (default[i] & mask[i]) | (!mask[i] & chunk[i]);
            }
        }
        merge_default_instances(&default, &mask, &mut inst);
        assert_eq!(inst, expected);
    }

    #[test]
    fn ranges_overlap_boundary_cases() {
        assert!(!ranges_overlap(0x1000, 0x100, 0x1100, 0x100));
        assert!(!ranges_overlap(0x1100, 0x100, 0x1000, 0x100));
        assert!(ranges_overlap(0x1000, 0x101, 0x1100, 0x100));
        assert!(ranges_overlap(0x1000, 0x100, 0x1080, 0x10));
        assert!(!ranges_overlap(0x1000, 0, 0x1000, 0x10));
    }

    #[test]
    fn try_fast_apply_default_handles_flags_null_and_merge() {
        let arena = Arena::new().expect("arena");
        let base = 0x2000_0000u32;
        arena.map(base, 0x1000, "load_stalls_test").expect("map");
        let w32 = |addr: u32, v: u32| arena.write_bytes(addr, &v.to_le_bytes());
        let desc = base;
        let default = base + 0x100;
        let mask = base + 0x200;
        let inst = base + 0x300;

        // Bit 28 set -> returns (flags & !0xff) | 1 immediately.
        w32(desc + 0x90, 0x1000_ab00u32);
        assert_eq!(try_fast_apply_default(&arena, desc, inst, 2), Some(0x1000_ab01));

        // Bit 31 clear -> defers to original port (`None`).
        w32(desc + 0x90, 0x0000_ab00u32);
        assert_eq!(try_fast_apply_default(&arena, desc, inst, 2), None);

        // Bit 31 set, null p -> returns flags & !0xff.
        w32(desc + 0x90, 0x8000_abffu32);
        w32(desc + 0x64, default);
        w32(desc + 0x68, mask);
        assert_eq!(try_fast_apply_default(&arena, desc, 0, 2), Some(0x8000_ab00));

        // Bit 31 set, valid merge with offset = 4, size = 8, n = 2.
        w32(desc + 0x1c, 8u32);
        w32(desc + 0x8c, 4u32);
        let d = [0xAA, 0x55, 0xF0, 0x0F, 0x12, 0x34, 0x56, 0x78];
        let k = [0xFF, 0x00, 0x0F, 0xF0, 0xAA, 0x55, 0xFF, 0x00];
        let init = [
            0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, // inst 0
            0x91, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, // inst 1
        ];
        arena.write_bytes(default, &d);
        arena.write_bytes(mask, &k);
        arena.write_bytes(inst, &init);

        assert_eq!(try_fast_apply_default(&arena, desc, inst + 4, 2), Some(1));
        let mut got = [0u8; 16];
        arena.read_bytes(inst, &mut got);
        let mut expected = init;
        merge_default_instances(&d, &k, &mut expected);
        assert_eq!(got, expected);

        // Overlapping default/inst falls back to `None`.
        w32(desc + 0x64, inst + 4);
        assert_eq!(try_fast_apply_default(&arena, desc, inst + 4, 2), None);
    }

    #[test]
    fn zlib_rs_inflate_matches_flate2_and_keeps_error_codes() {
        use std::io::Write as _;
        // a 200 KB mix of runs and noise, like a VBF block run
        let mut plain = Vec::with_capacity(200_000);
        let mut x = 0x1234_5678u32;
        while plain.len() < 200_000 {
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            let run = (x % 40) as usize;
            plain.extend(std::iter::repeat_n((x >> 8) as u8, run));
            plain.extend_from_slice(&x.to_le_bytes());
        }
        let mut enc = flate2::write::ZlibEncoder::new(Vec::new(), flate2::Compression::new(6));
        enc.write_all(&plain).expect("compress");
        let packed = enc.finish().expect("compress");
        let mut decomp = Decompress::new(true);
        let mut inflate = Inflate::new(true, 15);
        let mut slow = vec![0u8; plain.len() + 16];
        let mut fast = vec![0u8; plain.len() + 16];
        let n_slow = zlib_inflate_into(&mut decomp, &mut slow, &packed).expect("flate2");
        let n_fast = inflate_fast(&mut fast, &packed, &mut inflate, &mut decomp).expect("zlib-rs");
        assert_eq!((n_fast, &fast[..n_fast]), (n_slow, &slow[..n_slow]));
        assert_eq!(&fast[..n_fast], &plain[..]);
        // the error cases give flate2's codes
        let mut small = vec![0u8; 1000];
        assert_eq!(inflate_fast(&mut small, &packed, &mut inflate, &mut decomp), Err(Z_BUF_ERROR));
        assert_eq!(
            inflate_fast(&mut fast, &packed[..packed.len() / 2], &mut inflate, &mut decomp),
            Err(Z_DATA_ERROR)
        );
        assert_eq!(
            inflate_fast(&mut fast, &[0xff, 0, 0x11, 0x22], &mut inflate, &mut decomp),
            Err(Z_DATA_ERROR)
        );
    }

    #[test]
    fn zlib_rs_inflate_edge_cases_match_flate2_and_stay_in_bounds() {
        use std::io::Write as _;
        let mut decomp = Decompress::new(true);
        let mut inflate = Inflate::new(true, 15);

        let compress = |data: &[u8]| {
            let mut enc =
                flate2::write::ZlibEncoder::new(Vec::new(), flate2::Compression::new(6));
            enc.write_all(data).expect("compress");
            enc.finish().expect("compress")
        };

        let plain = b"The quick brown fox jumps over the lazy dog. ".repeat(128);
        let packed = compress(&plain);
        let empty_packed = compress(&[]);

        // Helper comparing inflate_fast vs zlib_inflate_into and verifying sentinel bytes
        // immediately past `cap` are never written.
        let mut check = |cap: usize, input: &[u8]| -> Result<Vec<u8>, i32> {
            const SENTINEL: u8 = 0xa5;
            let mut fast_buf = vec![SENTINEL; cap + 32];
            let mut slow_buf = vec![SENTINEL; cap + 32];
            let r_fast = inflate_fast(&mut fast_buf[..cap], input, &mut inflate, &mut decomp);
            let r_slow = zlib_inflate_into(&mut decomp, &mut slow_buf[..cap], input);
            assert!(
                fast_buf[cap..].iter().all(|&b| b == SENTINEL),
                "inflate_fast wrote past destination cap={cap}"
            );
            assert_eq!(r_fast, r_slow, "code mismatch for cap={cap} input_len={}", input.len());
            if let Ok(n) = r_fast {
                assert!(n <= cap);
                assert_eq!(&fast_buf[..n], &slow_buf[..n]);
                Ok(fast_buf[..n].to_vec())
            } else {
                Err(r_fast.unwrap_err())
            }
        };

        // Exact-fit output buffer and 1-byte-short output buffer.
        assert_eq!(check(plain.len(), &packed).expect("exact fit"), plain);
        assert_eq!(check(plain.len() - 1, &packed), Err(Z_BUF_ERROR));
        assert_eq!(check(0, &packed), Err(Z_BUF_ERROR));

        // Valid 0-byte zlib stream into both 0-byte and non-empty buffers.
        assert_eq!(check(0, &empty_packed).expect("empty into 0"), b"");
        assert_eq!(check(16, &empty_packed).expect("empty into 16"), b"");

        // Empty input and truncated header / body / Adler-32 trailer.
        assert_eq!(check(64, &[]), Err(Z_DATA_ERROR));
        for cut in [1, 2, 3, packed.len() / 2, packed.len() - 3, packed.len() - 1] {
            assert_eq!(check(plain.len() + 16, &packed[..cut]), Err(Z_DATA_ERROR));
        }

        // Corrupt Adler-32 checksum.
        let mut bad_adler = packed.clone();
        *bad_adler.last_mut().unwrap() ^= 0x01;
        assert_eq!(check(plain.len() + 16, &bad_adler), Err(Z_DATA_ERROR));

        // Trailing bytes after a complete zlib stream match flate2.
        let mut trailing = packed.clone();
        trailing.extend_from_slice(&[0xde, 0xad, 0xbe, 0xef]);
        assert_eq!(check(plain.len() + 16, &trailing).expect("trailing"), plain);

        // Preset-dictionary (FDICT) zlib header (0x78 0xbb passes FCHECK, requests dict).
        let fdict = [0x78, 0xbb, 0x00, 0x00, 0x00, 0x01, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01];
        assert_eq!(check(64, &fdict), Err(Z_DATA_ERROR));

        // Invalid CINFO (> 7) and invalid FCHECK.
        assert_eq!(check(64, &[0x88, 0x00, 0x03, 0x00]), Err(Z_DATA_ERROR));
        assert_eq!(check(64, &[0x78, 0x9d, 0x03, 0x00]), Err(Z_DATA_ERROR));
    }

    /// `inflate_fast` as it was before lane B219: `zlib-rs` makes a state, its window included,
    /// per call.
    fn inflate_fresh(
        output: &mut [u8],
        input: &[u8],
        decomp: &mut Decompress,
    ) -> Result<usize, i32> {
        let (out, code) =
            zlib_rs::decompress_slice(output, input, zlib_rs::InflateConfig::default());
        if code == ReturnCode::Ok {
            return Ok(out.len());
        }
        zlib_inflate_into(decomp, output, input)
    }

    /// A small deterministic generator (xorshift), so every stream and every damage repeats.
    struct Rng(u64);

    impl Rng {
        fn next(&mut self) -> u64 {
            self.0 ^= self.0 << 13;
            self.0 ^= self.0 >> 7;
            self.0 ^= self.0 << 17;
            self.0
        }

        fn below(&mut self, n: usize) -> usize {
            #[allow(clippy::cast_possible_truncation)] // a remainder: below `n`
            {
                (self.next() % n as u64) as usize
            }
        }
    }

    /// Lane B219: the kept state against the path before (`decompress_slice`, then the flate2
    /// fallback) over many streams: random, run-like and real-looking data, empty, truncated,
    /// corrupt, with output buffers of every size. The result, the bytes written and every other
    /// byte of the output buffer (a failure's partial writes included) must be the old path's.
    #[test]
    fn kept_inflate_is_decompress_slice_byte_for_byte() {
        use std::io::Write as _;
        let mut rng = Rng(0x1234_5678_9abc_def0);
        // plain data as the VBF's blocks hold it: runs and noise, one byte repeated, text, noise
        let mut plains: Vec<Vec<u8>> = Vec::new();
        for len in [0usize, 1, 2, 999, 4096, 65_535, 65_536, 65_537, 70_000] {
            let mut plain = Vec::with_capacity(len);
            while plain.len() < len {
                let x = rng.next();
                let run = (x % 300) as usize;
                #[allow(clippy::cast_possible_truncation)] // a byte of the generated word
                let byte = (x >> 8) as u8;
                plain.extend(std::iter::repeat_n(byte, run).take(len - plain.len()));
                plain.extend(x.to_le_bytes().into_iter().take(len - plain.len()));
            }
            plains.push(plain);
        }
        for len in [0usize, 1, 1000, 65_536] {
            plains.push(vec![0u8; len]);
            plains.push(b"Final Fantasy X ".iter().cycle().take(len).copied().collect());
            plains.push((0..len).map(|_| rng.next() as u8).collect());
        }
        // whole streams from two deflaters and several levels (stored, fixed and dynamic blocks)
        let mut streams: Vec<(Vec<u8>, usize)> = Vec::new(); // (packed, plain length)
        for plain in &plains {
            for level in [0u32, 1, 6, 9] {
                let mut enc =
                    flate2::write::ZlibEncoder::new(Vec::new(), flate2::Compression::new(level));
                enc.write_all(plain).expect("compress");
                streams.push((enc.finish().expect("compress"), plain.len()));
            }
            // `zlib-rs`'s own deflate (level 6 by default), through its one-shot call
            let mut packed = vec![0u8; zlib_rs::compress_bound(plain.len())];
            let (out, code) =
                zlib_rs::compress_slice(&mut packed, plain, zlib_rs::DeflateConfig::default());
            assert_eq!(code, ReturnCode::Ok);
            streams.push((out.to_vec(), plain.len()));
        }
        // every stream cut short at fixed and random points, with a bit flipped, with trailing
        // bytes; then junk and hand-made headers (a dictionary asked for, an invalid CINFO, an
        // invalid FCHECK)
        let whole = streams.len();
        for i in 0..whole {
            let (packed, plain_len) = streams[i].clone();
            let len = packed.len();
            let mut cuts = vec![0, 1, 2, 3, 4, 5, len / 8, len / 2];
            cuts.extend([len.saturating_sub(4), len.saturating_sub(1)]);
            cuts.extend((0..6).map(|_| rng.below(len + 1)));
            for cut in cuts {
                streams.push((packed[..cut].to_vec(), plain_len));
            }
            for at in [0, 1, 2, len / 2, len.saturating_sub(5), len.saturating_sub(1)] {
                if at < len {
                    let mut bad = packed.clone();
                    bad[at] ^= 1u8 << rng.below(8);
                    streams.push((bad, plain_len));
                }
            }
            let mut trailing = packed.clone();
            trailing.extend_from_slice(&[0xde, 0xad, 0xbe, 0xef]);
            streams.push((trailing, plain_len));
        }
        for len in [0usize, 1, 2, 3, 4, 8, 40] {
            streams.push(((0..len).map(|_| rng.next() as u8).collect(), 0));
        }
        for (packed, plain_len) in [
            (vec![0x78, 0xbb, 0x00, 0x00, 0x00, 0x01, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01], 64),
            (vec![0x88, 0x00, 0x03, 0x00], 64),
            (vec![0x78, 0x9d, 0x03, 0x00], 64),
        ] {
            streams.push((packed, plain_len));
        }

        let mut decomp = Decompress::new(true);
        let mut inflate = Inflate::new(true, 15);
        let (mut cases, mut oks, mut buf_errors, mut data_errors) = (0usize, 0, 0, 0);
        for (packed, plain_len) in &streams {
            let mut caps = vec![0, 1, plain_len / 2, plain_len + 64];
            if *plain_len > 0 {
                caps.push(plain_len - 1);
            }
            caps.push(*plain_len);
            caps.dedup();
            for cap in caps {
                let tail = 64;
                let mut old = vec![0xa5u8; cap + tail];
                let mut new = vec![0xa5u8; cap + tail];
                let r_old = inflate_fresh(&mut old[..cap], packed, &mut decomp);
                let r_new = inflate_fast(&mut new[..cap], packed, &mut inflate, &mut decomp);
                assert_eq!(
                    (r_new, &new),
                    (r_old, &old),
                    "packed {} bytes, cap {cap}: the kept state differs from the old path",
                    packed.len()
                );
                assert!(old[cap..].iter().all(|&b| b == 0xa5), "a write past the output ({cap})");
                match r_new {
                    Ok(n) => {
                        oks += 1;
                        assert!(n <= *plain_len);
                    }
                    Err(Z_BUF_ERROR) => buf_errors += 1,
                    Err(Z_DATA_ERROR) => data_errors += 1,
                    Err(other) => unreachable!("no other code: {other}"),
                }
                cases += 1;
            }
        }
        // every kind of stream and answer took part
        eprintln!(
            "kept inflate: {cases} cases over {} streams: {oks} ok, {buf_errors} buffer, \
             {data_errors} data",
            streams.len()
        );
        assert!(streams.len() > 2000 && cases > 10_000, "{cases} cases");
        assert!(
            oks > 1000 && buf_errors > 100 && data_errors > 2000,
            "{oks} {buf_errors} {data_errors}"
        );
    }

    /// Lane B219: the inflate allocates nothing per block. Before, `zlib-rs` made a state (its
    /// 32 KiB window included) for every call; now one per thread is made with the scratch.
    #[test]
    fn kept_inflate_allocates_nothing_per_block() {
        use crate::message_text::tests::allocations_in;
        use std::io::Write as _;
        let compress = |data: &[u8]| -> Vec<u8> {
            let mut enc = flate2::write::ZlibEncoder::new(Vec::new(), flate2::Compression::new(6));
            enc.write_all(data).expect("compress");
            enc.finish().expect("compress")
        };
        let packed = compress(&(0..65_536u32).map(|i| (i * 7 + i / 251) as u8).collect::<Vec<_>>());
        let empty = compress(&[]);
        let corrupt = {
            let mut bad = packed.clone();
            *bad.last_mut().unwrap() ^= 0x01; // the Adler-32
            bad
        };
        let mut decomp = Decompress::new(true);
        let mut out = vec![0u8; 65_536 + 64];
        let mut old = out.clone();

        // before: one state per call, for a block that inflates and for one that fails
        let (allocs, r) = allocations_in(|| inflate_fresh(&mut out, &packed, &mut decomp));
        assert_eq!((allocs, r), (1, Ok(65_536)));
        let (allocs, r) = allocations_in(|| inflate_fresh(&mut out, &corrupt, &mut decomp));
        assert_eq!((allocs, r), (1, Err(Z_DATA_ERROR)));
        // the kept state is made once, the scratch with it (the flate2 state, this state, two
        // buffers)
        let (allocs, made) = allocations_in(|| Inflate::new(true, 15));
        assert_eq!(allocs, 1);
        drop(made);
        let (allocs, made) = allocations_in(ZlibScratch::new);
        assert_eq!(allocs, 4);
        drop(made);

        // now: warm, then nothing per block, through every kind of answer over the same state
        let mut inflate = Inflate::new(true, 15);
        assert_eq!(inflate_fast(&mut out, &packed, &mut inflate, &mut decomp), Ok(65_536));
        let blocks = [
            &packed[..],
            &packed[..1000],
            &packed[1000..],
            &empty,
            &corrupt,
            &packed[..packed.len() / 2],
            &[0xff, 0, 0x11, 0x22],
            &packed[..],
        ];
        let mut calls = 0usize;
        for input in blocks {
            for cap in [out.len(), 1000, 0] {
                out.fill(0xa5);
                old.fill(0xa5);
                let (allocs, r_new) = allocations_in(|| {
                    inflate_fast(&mut out[..cap], input, &mut inflate, &mut decomp)
                });
                let r_old = inflate_fresh(&mut old[..cap], input, &mut decomp);
                assert_eq!(
                    (allocs, r_new, &out),
                    (0, r_old, &old),
                    "input {} bytes into {cap}",
                    input.len()
                );
                calls += 1;
            }
        }
        assert_eq!(calls, 24);
    }

    #[test]
    fn zlib_inflate_matches_ffx_core_contract() {
        // zlib.compress(b"hello hello hello hello", 9)
        const HELLO: &[u8] = &[
            0x78, 0xda, 0xcb, 0x48, 0xcd, 0xc9, 0xc9, 0x57, 0xc8, 0x40, 0x27, 0x01, 0x68, 0x03,
            0x08, 0xb1,
        ];
        let mut decomp = Decompress::new(true);
        let mut out = [0u8; 64];
        let n = zlib_inflate_into(&mut decomp, &mut out, HELLO).expect("inflate");
        assert_eq!(&out[..n], b"hello hello hello hello");

        // Reuse the same Decompress instance across calls.
        let mut out2 = [0u8; 64];
        let n2 = zlib_inflate_into(&mut decomp, &mut out2, HELLO).expect("reused inflate");
        assert_eq!(&out2[..n2], b"hello hello hello hello");

        // Small buffer -> Z_BUF_ERROR (-5).
        let mut small = [0u8; 4];
        assert_eq!(zlib_inflate_into(&mut decomp, &mut small, HELLO), Err(Z_BUF_ERROR));

        // Truncated stream -> Z_DATA_ERROR (-3).
        assert_eq!(
            zlib_inflate_into(&mut decomp, &mut out, &HELLO[..6]),
            Err(Z_DATA_ERROR)
        );

        // Corrupt bytes -> Z_DATA_ERROR (-3).
        assert_eq!(
            zlib_inflate_into(&mut decomp, &mut out, &[0xff, 0x00, 0x11, 0x22]),
            Err(Z_DATA_ERROR)
        );
    }

    #[test]
    fn is_cacheable_direct_member_enforces_direct_leaf_invariants() {
        let arena = Arena::new().expect("arena");
        let base = 0x2100_0000u32;
        arena.map(base, 0x1000, "load_stalls_direct").expect("map");
        let w32 = |addr: u32, v: u32| arena.write_bytes(addr, &v.to_le_bytes());

        let view_child = base;
        let view_parent = base + 0x40;
        let cls_child = base + 0x100;
        let cls_parent = base + 0x200;
        let members_desc = base + 0x300;
        let member = base + 0x400;
        let data_member = base + 0x500;
        let foreign_view = base + 0x600;

        // Parent chain: view_child -> view_parent -> 0
        w32(view_child, view_parent);
        w32(view_child + 4, cls_child);
        w32(view_child + 8, members_desc);
        w32(view_parent, 0);
        w32(view_parent + 4, cls_parent);
        w32(view_parent + 8, members_desc);

        // Ranges: [start=0, end=0x100) for both views.
        w32(cls_child + 0x04, 0x100);
        w32(cls_child + 0x18, 0);
        w32(cls_parent + 0x04, 0x100);
        w32(cls_parent + 0x18, 0);

        // Direct leaf member owned by view_parent, no sub-view, no PSharray flag.
        w32(member, view_parent);
        w32(member + 4, data_member);
        w32(member + 0x14, 0);
        w32(data_member + 0x10, 0);
        assert!(is_cacheable_direct_member(&arena, view_child, 0x20, member));

        // 1. Out-of-range offset (start + offset >= end) could enter nested() -> rejected.
        assert!(!is_cacheable_direct_member(&arena, view_child, 0x100, member));

        // 2. Non-null nested sub-view (+0x14 != 0) -> rejected (PSharray or embedded sub-object).
        w32(member + 0x14, foreign_view);
        assert!(!is_cacheable_direct_member(&arena, view_child, 0x20, member));
        w32(member + 0x14, 0);

        // 3. PSharray count-check flag (bit 6 = 0x40) on data_member -> rejected.
        w32(data_member + 0x10, 0x40);
        assert!(!is_cacheable_direct_member(&arena, view_child, 0x20, member));
        w32(data_member + 0x10, 0);

        // 4. Member owned by a nested sub-view not in view_child's chain -> rejected.
        w32(member, foreign_view);
        assert!(!is_cacheable_direct_member(&arena, view_child, 0x20, member));
    }

    #[test]
    fn quit_summary_prints_once_per_session_and_resets() {
        let prev = VERIFY_ENABLED.swap(false, Ordering::Relaxed);
        reset_session_counters();
        assert_eq!(take_quit_summary(), None);

        VERIFY_ENABLED.store(true, Ordering::Relaxed);
        let first = take_quit_summary().expect("first quit summary");
        assert!(first.contains("verify=0/0"));
        assert_eq!(take_quit_summary(), None, "second call in same session must not repeat");

        // Starting a new session resets the latch so the next quit reports once again.
        reset_session_counters();
        assert!(take_quit_summary().is_some());
        assert_eq!(take_quit_summary(), None);
        VERIFY_ENABLED.store(prev, Ordering::Relaxed);
        reset_session_counters();
    }

    #[test]
    fn poll_step_guard_counts_only_polling_thread_and_restores_on_nested_or_drop() {
        let outer = PollStepGuard::enter();
        note_sound_loop_call();

        // A concurrent thread calling both probes must not affect this thread's poll counts.
        let other = std::thread::spawn(|| {
            note_sound_loop_call();
            note_loading_callback_call();
            POLL_STEP_CALLS.with(Cell::get)
        });
        assert_eq!(other.join().expect("thread"), (0, 0));

        // Nested poll step starts clean and restores the outer state on drop.
        {
            let inner = PollStepGuard::enter();
            note_loading_callback_call();
            assert_eq!(inner.finish(), (0, 1));
        }
        note_sound_loop_call();
        assert_eq!(outer.finish(), (2, 0));
        assert!(!IN_POLL_STEP.with(Cell::get));
    }

    #[test]
    fn direct_ch_read_sync_inside_alloc2_is_counted() {
        use ffx_host::table::{Entry, Port};

        fn noop(_: &mut Exec, _: &Args) -> Ret {
            Ret::eax(0)
        }
        fn ch_read_sync_stub(e: &mut Exec, _: &Args) -> Ret {
            let _ = e.call_cdecl(CD_READ_SYNC, &[0]);
            Ret::eax(0)
        }

        const CH_READ_SYNC: u32 = 0x0082_a5e0;
        let mut table = Table::new();
        table.register(
            CD_READ_SYNC,
            Entry {
                name: "CdReadSync_0076c490",
                conv: Conv::Cdecl,
                words: 1,
                port: Port::Exec(noop),
            },
        );
        table.register(
            CH_READ_SYNC,
            Entry {
                name: "Ch_ReadSync",
                conv: Conv::Cdecl,
                words: 0,
                port: Port::Exec(ch_read_sync_stub),
            },
        );
        assert!(table.chain(CD_READ_SYNC, Link::Rust(t_cd_sync)));
        assert!(table.chain(CH_READ_SYNC, Link::Rust(p_read_sync)));

        let mut exec = crate::test_support::test_exec(table);
        let _ = C_P_SYNC.take();

        // Simulate ffx-chara/src/handle.rs:1393 calling ch_read_sync directly in Rust
        // inside Ch_Allocate2 (goes to CdReadSync without entering table 0x0082_a5e0).
        IN_ALLOC2.with(|d| d.set(1));
        exec.call_cdecl(CD_READ_SYNC, &[0]).expect("CdReadSync");
        let (direct_count, _, _) = C_P_SYNC.take();
        assert_eq!(
            direct_count, 1,
            "direct Rust ch_read_sync inside Ch_Allocate2 must still count in C_P_SYNC"
        );

        // When Ch_ReadSync DOES go through table 0x0082_a5e0 (which then calls CdReadSync),
        // it must count exactly once (no double-counting).
        exec.call_cdecl(CH_READ_SYNC, &[]).expect("Ch_ReadSync");
        let (table_count, _, _) = C_P_SYNC.take();
        IN_ALLOC2.with(|d| d.set(0));
        assert_eq!(
            table_count, 1,
            "table-routed Ch_ReadSync must not be double-counted"
        );
    }
}
